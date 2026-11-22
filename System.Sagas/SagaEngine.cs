/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Data;
using System.Diagnostics;
using System.Events;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Sagas;

/// <summary>
/// The default engine: correlates a message to its instance, runs the definition's pure decision, and writes the instance,
/// its keys, its history and the outgoing messages through the events unit of work, in the current transaction. After the
/// commit it wakes the relay, records the metrics and feeds the audit sinks.
/// </summary>
internal sealed partial class SagaEngine(
	ISagaRegistry registry,
	ISagaStore store,
	IOutboxStore outbox,
	ISagaFailurePolicy failurePolicy,
	IEnumerable<ISagaAuditSink> auditSinks,
	ILogger<SagaEngine> logger,
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
	IEventSchedulerTrigger? trigger = null,
	TimeProvider? timeProvider = null) : ISagaEngine
{
	private readonly ISagaAuditSink[] _sinks = [.. auditSinks];
	private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

	public async Task HandleAsync<TEvent>(Type sagaType, TEvent @event, CancellationToken cancellationToken = default)
		where TEvent : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(sagaType);
		ArgumentNullException.ThrowIfNull(@event);

		var definition = (SagaDefinitionCore)registry.Get(sagaType);
		SagaLookup? lookup = await CorrelateAsync(definition, typeof(TEvent), @event, cancellationToken).ConfigureAwait(false);
		if (lookup is not null)
		{
			definition = DefinitionOf(lookup.Instance);
		}

		await ApplyAsync(definition, lookup, typeof(TEvent), @event, cancellationToken).ConfigureAwait(false);
	}

	public async Task HandleAsync(ISagaMessage message, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(message);

		SagaInstance? instance = await store.GetAsync(message.SagaId, cancellationToken).ConfigureAwait(false);
		if (instance is null || instance.Name != message.SagaName)
		{
			LogUnknownInstance(logger, message.SagaName, message.SagaId, message.GetType().Name);
			return;
		}

		await ApplyAsync(DefinitionOf(instance), new SagaLookup(instance, null), message.GetType(), message, cancellationToken)
			.ConfigureAwait(false);
	}

	private async Task<SagaLookup?> CorrelateAsync(SagaDefinitionCore definition, Type contract, IIntegrationEvent @event, CancellationToken cancellationToken)
	{
		// A reply enqueued by the consumer of the saga's command carries that command's id as its causation id.
		if (@event.TryGetCausationGuidId(out Guid causation)
			&& await store.FindAsync(definition.Name, SagaDefinitionCore.CausationKey(causation), cancellationToken).ConfigureAwait(false) is { } byCausation)
		{
			return byCausation;
		}

		return definition.TryGetBusinessKey(contract, @event, out string key)
			? await store.FindAsync(definition.Name, SagaDefinitionCore.BusinessKey(key), cancellationToken).ConfigureAwait(false)
			: null;
	}

	// An instance runs on the definition version it started on; one whose version is no longer registered is an orphan.
	private SagaDefinitionCore DefinitionOf(SagaInstance instance)
	{
		if (registry.TryGet(instance.Name, instance.DefinitionVersion, out ISagaDefinition? definition))
		{
			return (SagaDefinitionCore)definition;
		}

		LogOrphan(logger, instance.Name, instance.DefinitionVersion, instance.Id);
		throw new InvalidOperationException(
			$"The saga instance '{instance.Id}' runs on version {instance.DefinitionVersion} of '{instance.Name}', which is not registered: " +
			"keep the class of every version that still has running instances registered.");
	}

	private async Task ApplyAsync(SagaDefinitionCore definition, SagaLookup? lookup, Type contract, IIntegrationEvent @event, CancellationToken cancellationToken)
	{
		using Activity? activity = SagasTelemetry.StartHandle(definition.Name, contract.Name);
		try
		{
			SagaDecision decision = definition.Decide(new SagaDecisionInput(
				lookup?.Instance, lookup?.Step, contract, @event, _clock.GetUtcNow(), failurePolicy));
			SagasTelemetry.Complete(activity, decision);

			switch (decision.Kind)
			{
				case SagaDecisionKind.Nothing:
					LogIgnored(logger, definition.Name, @event.EventId, contract.Name, decision.Detail);
					return;
				case SagaDecisionKind.Defer:
					throw new SagaEventDeferredException($"Saga '{definition.Name}' defers '{contract.Name}': {decision.Detail}.")
					{
						SagaName = definition.Name,
						SagaId = lookup?.Instance.Id,
					};
				case SagaDecisionKind.HistoryOnly:
					await store.AppendHistoryAsync(decision.Instance!.Version, decision.History, cancellationToken).ConfigureAwait(false);
					break;
				case SagaDecisionKind.Insert:
					await store.InsertAsync(Write(decision), cancellationToken).ConfigureAwait(false);
					break;
				default:
					await store.UpdateAsync(Write(decision), cancellationToken).ConfigureAwait(false);
					break;
			}

			if (decision.Outgoing.Count > 0)
			{
				await outbox.EnqueueAsync(decision.Outgoing, cancellationToken).ConfigureAwait(false);
			}

			AfterCommit(definition.Name, decision);
			LogHandled(logger, definition.Name, decision.Instance!.Id, contract.Name, decision.Outcome, decision.Instance.CurrentState);
		}
		catch (SagaConcurrencyException exception)
		{
			SagasTelemetry.ConcurrencyConflicts.Add(1, new KeyValuePair<string, object?>(SagasTelemetry.SagaNameTag, definition.Name));
			SagasTelemetry.Fail(activity, exception);
			LogConflict(logger, definition.Name, exception.SagaId, contract.Name);
			throw;
		}
		catch (Exception exception) when (exception is not SagaEventDeferredException)
		{
			SagasTelemetry.Fail(activity, exception);
			throw;
		}
	}

	private static SagaWrite Write(SagaDecision decision) => new()
	{
		Instance = decision.Instance!,
		ExpectedVersion = decision.ExpectedVersion,
		NewKeys = decision.Keys,
		History = decision.History,
	};

	// What follows the commit: the relay's wake-up, the metrics and the audit sinks. Registered on the unit of work's
	// transaction, they run after the outermost commit and never after a rollback (a savepoint rollback drops them).
	private void AfterCommit(string sagaName, SagaDecision decision)
	{
		if (unitOfWork.CurrentTransaction is { IsCompleted: false } transaction)
		{
			transaction.OnCommitted(cancellationToken => CommittedAsync(sagaName, decision, cancellationToken));
		}
		else
		{
			_ = CommittedAsync(sagaName, decision, CancellationToken.None).AsTask();
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The change is committed: a failing signal or sink is logged.")]
	private async ValueTask CommittedAsync(string sagaName, SagaDecision decision, CancellationToken cancellationToken)
	{
		if (decision.Outgoing.Count > 0 && trigger is not null)
		{
			try
			{
				trigger.Signal();
			}
			catch (Exception exception)
			{
				LogSignalFailed(logger, exception);
			}
		}

		SagasTelemetry.Record(sagaName, decision);
		if (_sinks.Length == 0 || decision.History.Count == 0)
		{
			return;
		}

		foreach (ISagaAuditSink sink in _sinks)
		{
			try
			{
				await sink.WriteAsync(decision.History, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				LogSinkFailed(logger, exception, sink.GetType().Name, sagaName);
			}
		}
	}

	[LoggerMessage(EventId = 2000, Level = LogLevel.Debug, Message = "Saga {SagaName} handled {EventName} on instance {SagaId}: {Outcome}, state {State}.")]
	private static partial void LogHandled(ILogger logger, string sagaName, Guid sagaId, string eventName, string outcome, string state);

	[LoggerMessage(EventId = 2001, Level = LogLevel.Debug, Message = "Saga {SagaName} ignored {EventName} ({EventId}): {Detail}.")]
	private static partial void LogIgnored(ILogger logger, string sagaName, Guid eventId, string eventName, string? detail);

	[LoggerMessage(EventId = 2002, Level = LogLevel.Debug, Message = "Saga {SagaName} instance {SagaId} was changed by another message; {EventName} is retried.")]
	private static partial void LogConflict(ILogger logger, string sagaName, Guid sagaId, string eventName);

	[LoggerMessage(EventId = 2003, Level = LogLevel.Error, Message = "Saga {SagaName} instance {SagaId} runs on version {Version}, which is not registered.")]
	private static partial void LogOrphan(ILogger logger, string sagaName, int version, Guid sagaId);

	[LoggerMessage(EventId = 2004, Level = LogLevel.Warning, Message = "The scheduler could not be signalled after a saga change; the next poll delivers its messages.")]
	private static partial void LogSignalFailed(ILogger logger, Exception exception);

	[LoggerMessage(EventId = 2005, Level = LogLevel.Error, Message = "The audit sink {Sink} failed for saga {SagaName}.")]
	private static partial void LogSinkFailed(ILogger logger, Exception exception, string sink, string sagaName);

	[LoggerMessage(EventId = 2006, Level = LogLevel.Debug, Message = "No instance {SagaId} of saga {SagaName} for {MessageName}: ignored.")]
	private static partial void LogUnknownInstance(ILogger logger, string sagaName, Guid sagaId, string messageName);
}
