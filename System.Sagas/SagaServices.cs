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
using System.Collections.Frozen;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Events;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Sagas;

/// <summary>The inbox consumer of one event for one saga: its inbox name is <c>saga:{SagaName}</c>, so a redelivered event
/// is a duplicate for that saga while the other consumers of the event keep their own receipts.</summary>
[ExcludeFromRegistration]
internal sealed class SagaEventConsumer<TSaga, TEvent>(ISagaEngine engine, ISagaRegistry registry) : IEventConsumer<TEvent>, IInboxConsumer
	where TSaga : Saga, new()
	where TEvent : class, IIntegrationEvent
{
	public string Consumer => "saga:" + registry.Get(typeof(TSaga)).Name;

	public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken) =>
		engine.HandleAsync(typeof(TSaga), @event, cancellationToken);
}

/// <summary>The inbox consumer of the messages addressed to one instance (timeouts, deadlines, operator requests): one
/// consumer, <c>saga:messages</c>, for every saga, since each message names its instance.</summary>
[ExcludeFromRegistration]
internal sealed class SagaMessageConsumer<TMessage>(ISagaEngine engine) : IEventConsumer<TMessage>, IInboxConsumer
	where TMessage : class, ISagaMessage
{
	public string Consumer => "saga:messages";

	public Task ConsumeAsync(TMessage @event, CancellationToken cancellationToken) => engine.HandleAsync(@event, cancellationToken);
}

/// <summary>A saga definition registered by <c>AddXSaga</c>.</summary>
internal sealed class SagaRegistration(ISagaDefinition definition)
{
	public ISagaDefinition Definition { get; } = definition;
}

/// <summary>The default registry: binds every definition to its data's JSON metadata and checks, once, that the saga
/// messages can be written and read (JSON context, event names).</summary>
internal sealed class SagaRegistry : ISagaRegistry
{
	private readonly FrozenDictionary<Type, ISagaDefinition> _byType;
	private readonly FrozenDictionary<(string, int), ISagaDefinition> _byVersion;

	public SagaRegistry(IEnumerable<SagaRegistration> registrations, IJsonSerializerContext json, EventTypeRegistry eventTypes)
	{
		ArgumentNullException.ThrowIfNull(registrations);
		ArgumentNullException.ThrowIfNull(json);
		ArgumentNullException.ThrowIfNull(eventTypes);

		foreach (Type message in (Type[])[typeof(SagaTimeoutElapsed), typeof(SagaDeadlineElapsed), typeof(SagaCancellationRequested), typeof(SagaRetryRequested)])
		{
			Require(() => json.ResolveJsonTypeInfo(message), $"the JSON metadata of '{message.Name}': add SagaJsonContext.Default to the resolvers of the registered JsonSerializerOptions");
			Require(() => eventTypes.GetInfo(message), $"the event name of '{message.Name}': AddXSagas() registers it; a registry built by hand must list it");
		}

		var byType = new Dictionary<Type, ISagaDefinition>();
		var byVersion = new Dictionary<(string, int), ISagaDefinition>();
		foreach (ISagaDefinition definition in registrations.Select(registration => registration.Definition))
		{
			if (!byVersion.TryAdd((definition.Name, definition.Version), definition) && byVersion[(definition.Name, definition.Version)].SagaType != definition.SagaType)
			{
				throw new SagaDefinitionException($"Two sagas are registered as '{definition.Name}' version {definition.Version}.");
			}

			byType[definition.SagaType] = definition;
			var core = (SagaDefinitionCore)definition;
			core.Bind(Require(() => json.ResolveJsonTypeInfo(definition.DataType), $"the JSON metadata of the data '{definition.DataType}' of saga '{definition.Name}': add it to the application's JSON context"));
		}

		_byType = byType.ToFrozenDictionary();
		_byVersion = byVersion.ToFrozenDictionary();
	}

	public IReadOnlyCollection<ISagaDefinition> Definitions => _byType.Values;

	public ISagaDefinition Get(Type sagaType)
	{
		ArgumentNullException.ThrowIfNull(sagaType);
		return _byType.TryGetValue(sagaType, out ISagaDefinition? definition)
			? definition
			: throw new InvalidOperationException($"The saga '{sagaType}' is not registered: call AddXSaga<{sagaType.Name}>().");
	}

	public bool TryGet(string name, int version, [NotNullWhen(true)] out ISagaDefinition? definition) =>
		_byVersion.TryGetValue((name, version), out definition);

	private static T Require<T>(Func<T> resolve, string what)
	{
		try
		{
			return resolve();
		}
		catch (InvalidOperationException exception)
		{
			throw new SagaDefinitionException($"Xpandables.Sagas cannot resolve {what}.", exception);
		}
	}
}

/// <summary>Builds the registry when the host starts, so that an invalid saga registration fails at startup rather than
/// at the first message.</summary>
internal sealed class SagaRegistryValidator(ISagaRegistry registry) : IHostedService
{
	public Task StartAsync(CancellationToken cancellationToken)
	{
		_ = registry.Definitions;
		return Task.CompletedTask;
	}

	public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>The default manager: operator requests are messages to the saga, enqueued in the outbox.</summary>
internal sealed class SagaManager(
	ISagaStore store,
	IOutboxStore outbox,
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
	IEventSchedulerTrigger? trigger = null) : ISagaManager
{
	public async Task<bool> CancelAsync(Guid sagaId, string reason, string? requestedBy = null, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(reason);
		SagaInstance? instance = await store.GetAsync(sagaId, cancellationToken).ConfigureAwait(false);
		if (instance is null)
		{
			return false;
		}

		await EnqueueAsync(new SagaCancellationRequested { SagaId = sagaId, SagaName = instance.Name, Reason = reason, RequestedBy = requestedBy }, cancellationToken)
			.ConfigureAwait(false);
		return true;
	}

	public async Task<bool> RetryAsync(Guid sagaId, string? requestedBy = null, CancellationToken cancellationToken = default)
	{
		SagaInstance? instance = await store.GetAsync(sagaId, cancellationToken).ConfigureAwait(false);
		if (instance is null)
		{
			return false;
		}

		await EnqueueAsync(new SagaRetryRequested { SagaId = sagaId, SagaName = instance.Name, RequestedBy = requestedBy }, cancellationToken)
			.ConfigureAwait(false);
		return true;
	}

	public Task<SagaInstance?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default) =>
		store.GetAsync(sagaId, cancellationToken);

	private async Task EnqueueAsync(IIntegrationEvent message, CancellationToken cancellationToken)
	{
		IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
		await using (transaction.ConfigureAwait(false))
		{
			await outbox.EnqueueAsync([message], cancellationToken).ConfigureAwait(false);
			if (trigger is not null)
			{
				transaction.OnCommitted(trigger.Signal);
			}

			await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
		}
	}
}

/// <summary>The default audit store: the history table of the saga store.</summary>
internal sealed class SagaAuditStore(ISagaStore store) : ISagaAuditStore
{
	public Task<IReadOnlyList<SagaHistoryRecord>> ReadAsync(Guid sagaId, CancellationToken cancellationToken = default) =>
		store.ReadHistoryAsync(sagaId, cancellationToken);
}

/// <summary>The options of <see cref="SagaHealthCheck"/>.</summary>
public sealed record SagaHealthOptions
{
	/// <summary>Gets or sets how long past its deadline a running instance is overdue (its deadline message did not apply:
	/// parked or suspended). 5 minutes by default.</summary>
	public TimeSpan OverdueGrace { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>
/// Reports <see cref="HealthStatus.Degraded"/> while failed instances exist (<c>failedSagas</c>), while instances are
/// overdue (<c>overdueSagas</c>), or while instances run on an unregistered definition version (<c>orphanSagas</c>), and
/// when the store cannot be read; <see cref="HealthStatus.Healthy"/> otherwise.
/// </summary>
public sealed partial class SagaHealthCheck(
	IServiceScopeFactory scopeFactory,
	ISagaRegistry registry,
	IOptionsMonitor<SagaHealthOptions> options,
	ILogger<SagaHealthCheck> logger,
	TimeProvider? timeProvider = null) : IHealthCheck
{
	private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

	/// <inheritdoc/>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An unreadable store is reported as degraded.")]
	public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
	{
		try
		{
			AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
				IReadOnlyDictionary<SagaStatus, long> counts = await store.CountByStatusAsync(null, cancellationToken).ConfigureAwait(false);
				SagasTelemetry.ReportCounts(counts);
				long failed = counts.TryGetValue(SagaStatus.Failed, out long count) ? count : 0;
				long overdue = await store.CountOverdueAsync(_clock.GetUtcNow() - options.CurrentValue.OverdueGrace, cancellationToken).ConfigureAwait(false);
				long orphans = (await store.CountActiveByVersionAsync(cancellationToken).ConfigureAwait(false))
					.Where(version => !registry.TryGet(version.Name, version.Version, out _))
					.Sum(version => version.Count);
				SagasTelemetry.ReportAttention(overdue, orphans);

				var data = new Dictionary<string, object>
				{
					["failedSagas"] = failed,
					["overdueSagas"] = overdue,
					["orphanSagas"] = orphans,
				};
				return failed + overdue + orphans == 0
					? HealthCheckResult.Healthy("Sagas are healthy.", data)
					: HealthCheckResult.Degraded($"Sagas need attention: {failed} failed, {overdue} overdue, {orphans} on an unregistered version.", data: data);
			}
		}
		catch (Exception exception)
		{
			LogUnreadable(logger, exception);
			return HealthCheckResult.Degraded("The saga store cannot be read.", exception);
		}
	}

	[LoggerMessage(EventId = 2010, Level = LogLevel.Warning, Message = "The saga health check cannot read the saga store.")]
	private static partial void LogUnreadable(ILogger logger, Exception exception);
}

/// <summary>The retention of saga instances, run by the Xpandables.Events retention service.</summary>
public sealed record SagaRetentionOptions
{
	/// <summary>Gets or sets how long completed and compensated instances (with their keys and history) are kept; 30 days by
	/// default; <see langword="null"/> keeps them. Failed instances are never purged.</summary>
	public TimeSpan? Ended { get; set; } = TimeSpan.FromDays(30);

	/// <summary>Gets or sets the age past which the history records of any instance are pruned, its creation record kept
	/// (for long-lived sagas); <see langword="null"/> (the default) keeps them.</summary>
	public TimeSpan? HistoryHorizon { get; set; }
}

/// <summary>Purges ended instances and pruned history on the schedule and lease of <c>EventRetentionService</c>.</summary>
internal sealed class SagaRetentionPurge(ISagaStore store, IOptions<SagaRetentionOptions> options, TimeProvider? timeProvider = null) : IRetentionPurge
{
	private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

	public string Name => "saga instances";

	public async Task<int> PurgeAsync(int batchSize, CancellationToken cancellationToken = default)
	{
		SagaRetentionOptions retention = options.Value;
		DateTimeOffset now = _clock.GetUtcNow();
		int purged = 0;
		if (retention.Ended is { } ended)
		{
			purged += await store.PurgeAsync(now - ended, batchSize, cancellationToken).ConfigureAwait(false);
		}

		if (retention.HistoryHorizon is { } horizon && purged < batchSize)
		{
			purged += await store.PruneHistoryAsync(now - horizon, batchSize - purged, cancellationToken).ConfigureAwait(false);
		}

		return purged;
	}
}

/// <summary>Refreshes the counts of the <c>xpandables.sagas.instances</c>, <c>xpandables.sagas.overdue</c> and
/// <c>xpandables.sagas.orphans</c> gauges every 30 seconds while they are observed.</summary>
internal sealed partial class SagaMonitorService(
	IServiceScopeFactory scopeFactory,
	ISagaRegistry registry,
	IOptionsMonitor<SagaHealthOptions> options,
	ILogger<SagaMonitorService> logger,
	TimeProvider? timeProvider = null)
	: BackgroundService
{
	private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Monitoring never stops the host: a failure is logged and retried.")]
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), _clock);
		while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
		{
			if (!SagasTelemetry.IsInstancesGaugeObserved(_clock))
			{
				continue;
			}

			try
			{
				AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
				await using (scope.ConfigureAwait(false))
				{
					ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
					SagasTelemetry.ReportCounts(await store.CountByStatusAsync(null, stoppingToken).ConfigureAwait(false));
					long overdue = await store.CountOverdueAsync(_clock.GetUtcNow() - options.CurrentValue.OverdueGrace, stoppingToken).ConfigureAwait(false);
					long orphans = (await store.CountActiveByVersionAsync(stoppingToken).ConfigureAwait(false))
						.Where(version => !registry.TryGet(version.Name, version.Version, out _))
						.Sum(version => version.Count);
					SagasTelemetry.ReportAttention(overdue, orphans);
				}
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				LogCountFailed(logger, exception);
			}
		}
	}

	[LoggerMessage(EventId = 2011, Level = LogLevel.Warning, Message = "The saga instances could not be counted for the instances gauge.")]
	private static partial void LogCountFailed(ILogger logger, Exception exception);
}
