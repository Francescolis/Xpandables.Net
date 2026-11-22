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
using System.Events.IntegrationEvents;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Sagas;

/// <summary>
/// Runs a saga without a database, broker or host: the events given to it are correlated, decided and applied as the
/// engine does, in memory; the messages the saga sends are collected; time is advanced by hand and delivers the due
/// timeouts and scheduled messages. For unit tests of saga definitions.
/// </summary>
/// <typeparam name="TSaga">The saga.</typeparam>
/// <typeparam name="TData">The saga's data.</typeparam>
public sealed class SagaTestHarness<TSaga, TData>
	where TSaga : Saga<TData>, new()
	where TData : class, new()
{
	private readonly SagaDefinitionCore _definition;
	private readonly JsonTypeInfo<TData> _typeInfo;
	private readonly ISagaFailurePolicy _failurePolicy;
	private readonly Dictionary<Guid, SagaInstance> _instances = [];
	private readonly Dictionary<string, (Guid SagaId, string? Step)> _keys = new(StringComparer.Ordinal);
	private readonly List<IIntegrationEvent> _scheduled = [];
	private readonly List<IIntegrationEvent> _sent = [];
	private readonly List<SagaHistoryRecord> _history = [];
	private Guid? _last;

	/// <summary>Initializes the harness.</summary>
	/// <param name="resolver">The JSON metadata of the saga's data (the application's JSON context).</param>
	/// <param name="start">The time the harness starts at (UTC); 2026-01-01 by default.</param>
	/// <param name="failurePolicy">The failure policy; <see cref="SagaFailurePolicy"/> without jitter by default, so that
	/// the retry times are exact.</param>
	public SagaTestHarness(IJsonTypeInfoResolver resolver, DateTimeOffset? start = null, ISagaFailurePolicy? failurePolicy = null)
	{
		ArgumentNullException.ThrowIfNull(resolver);
		_definition = (SagaDefinitionCore)new TSaga().Build<TSaga>(services: null);
		_typeInfo = new JsonSerializerOptions { TypeInfoResolver = resolver }.GetTypeInfo<TData>();
		_definition.Bind(_typeInfo);
		_failurePolicy = failurePolicy ?? new ExactFailurePolicy();
		Now = start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
	}

	/// <summary>Gets the saga's definition.</summary>
	public ISagaDefinition Definition => _definition;

	/// <summary>Gets the harness's current time.</summary>
	public DateTimeOffset Now { get; private set; }

	/// <summary>Gets every instance.</summary>
	public IReadOnlyCollection<SagaInstance> Instances => _instances.Values;

	/// <summary>Gets the instance the last message concerned.</summary>
	/// <exception cref="InvalidOperationException">No message concerned an instance yet.</exception>
	public SagaInstance Instance => _last is { } id ? _instances[id] : throw new InvalidOperationException("No saga instance yet.");

	/// <summary>Gets the data of <see cref="Instance"/>.</summary>
	public TData Data => JsonSerializer.Deserialize(Instance.Data, _typeInfo)!;

	/// <summary>Gets the messages the saga sent or published, due now, in order (commands, events, never its own timeouts).</summary>
	public IReadOnlyList<IIntegrationEvent> Sent => _sent;

	/// <summary>Gets the messages scheduled for later (timeouts included).</summary>
	public IReadOnlyList<IIntegrationEvent> Scheduled => _scheduled;

	/// <summary>Gets the history of every instance, in order.</summary>
	public IReadOnlyList<SagaHistoryRecord> History => _history;

	/// <summary>Gets the outcome of the last message ("started", "step completed", "compensating", "ignored", …).</summary>
	public string? LastOutcome { get; private set; }

	/// <summary>Delivers an event as its inbox consumer would.</summary>
	/// <typeparam name="TEvent">The event's contract, as the saga declares it.</typeparam>
	/// <param name="event">The event.</param>
	/// <returns>The harness.</returns>
	/// <exception cref="SagaEventDeferredException">The saga defers the event (<see cref="UnexpectedEventPolicy.Defer"/>).</exception>
	public SagaTestHarness<TSaga, TData> Publish<TEvent>(TEvent @event)
		where TEvent : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(@event);
		Deliver(typeof(TEvent), @event);
		return this;
	}

	/// <summary>Delivers the reply of a participant to a command the saga sent: it carries the command's id as its causation
	/// id, as a reply enqueued by the command's consumer does.</summary>
	/// <typeparam name="TReply">The reply's contract.</typeparam>
	/// <param name="command">The command.</param>
	/// <param name="reply">The reply.</param>
	/// <returns>The harness.</returns>
	public SagaTestHarness<TSaga, TData> Reply<TReply>(IIntegrationEvent command, TReply reply)
		where TReply : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(command);
		ArgumentNullException.ThrowIfNull(reply);
		return Publish((TReply)reply.WithCausation(command.EventId.ToString()));
	}

	/// <summary>Returns the last message of type <typeparamref name="T"/> the saga sent.</summary>
	/// <typeparam name="T">The message's type.</typeparam>
	/// <returns>The message.</returns>
	/// <exception cref="InvalidOperationException">The saga sent none.</exception>
	public T LastSent<T>()
		where T : class, IIntegrationEvent =>
		_sent.OfType<T>().LastOrDefault() ?? throw new InvalidOperationException($"The saga sent no {typeof(T).Name}.");

	/// <summary>Advances the time and delivers the scheduled messages that fall due, in order: the saga's timeouts and
	/// deadlines to the saga, the other messages to <see cref="Sent"/> (and to the saga when it handles them).</summary>
	/// <param name="by">The delay.</param>
	/// <returns>The harness.</returns>
	public SagaTestHarness<TSaga, TData> AdvanceTime(TimeSpan by)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
		Now += by;
		while (_scheduled.Where(message => message.NotBefore <= Now).OrderBy(message => message.NotBefore).FirstOrDefault() is { } due)
		{
			_ = _scheduled.Remove(due);
			if (due is ISagaMessage)
			{
				Deliver(due.GetType(), due);
				continue;
			}

			_sent.Add(due);
			if (_definition.HandledEvents.FirstOrDefault(type => type.IsInstanceOfType(due)) is { } contract)
			{
				Deliver(contract, due);
			}
		}

		return this;
	}

	/// <summary>Asks the instance to cancel, as <see cref="ISagaManager.CancelAsync"/> does.</summary>
	/// <param name="reason">The reason.</param>
	/// <returns>The harness.</returns>
	public SagaTestHarness<TSaga, TData> Cancel(string reason) =>
		Publish(new SagaCancellationRequested { SagaId = Instance.Id, SagaName = _definition.Name, Reason = reason });

	/// <summary>Asks the failed instance to resume, as <see cref="ISagaManager.RetryAsync"/> does.</summary>
	/// <returns>The harness.</returns>
	public SagaTestHarness<TSaga, TData> Retry() =>
		Publish(new SagaRetryRequested { SagaId = Instance.Id, SagaName = _definition.Name });

	private void Deliver(Type contract, IIntegrationEvent @event)
	{
		SagaInstance? instance = null;
		string? step = null;
		if (@event is ISagaMessage message)
		{
			_ = _instances.TryGetValue(message.SagaId, out instance);
		}
		else if (@event.TryGetCausationGuidId(out Guid causation) && _keys.TryGetValue(SagaDefinitionCore.CausationKey(causation), out var byCausation))
		{
			instance = _instances[byCausation.SagaId];
			step = byCausation.Step;
		}
		else if (_definition.TryGetBusinessKey(contract, @event, out string key) && _keys.TryGetValue(SagaDefinitionCore.BusinessKey(key), out var byKey))
		{
			instance = _instances[byKey.SagaId];
		}

		SagaDecision decision = _definition.Decide(new SagaDecisionInput(instance, step, contract, @event, Now, _failurePolicy));
		LastOutcome = decision.Outcome;
		if (decision.Kind == SagaDecisionKind.Defer)
		{
			throw new SagaEventDeferredException($"Saga '{_definition.Name}' defers '{contract.Name}': {decision.Detail}.") { SagaName = _definition.Name };
		}

		if (decision.Kind == SagaDecisionKind.Nothing || decision.Instance is null)
		{
			return;
		}

		SagaInstance updated = decision.Instance;
		if (decision.Kind is SagaDecisionKind.Insert or SagaDecisionKind.Update)
		{
			_instances[updated.Id] = updated;
		}

		foreach (SagaCorrelationKey correlationKey in decision.Keys)
		{
			if (!_keys.TryAdd(correlationKey.Key, (updated.Id, correlationKey.Step)))
			{
				throw new SagaConcurrencyException(string.Create(CultureInfo.InvariantCulture, $"The key '{correlationKey.Key}' belongs to another instance."));
			}
		}

		_history.AddRange(decision.History);
		_last = updated.Id;
		foreach (IIntegrationEvent outgoing in decision.Outgoing)
		{
			if (outgoing.NotBefore is { } notBefore && notBefore > Now)
			{
				_scheduled.Add(outgoing);
			}
			else if (outgoing is ISagaMessage)
			{
				_scheduled.Add(outgoing);
			}
			else
			{
				_sent.Add(outgoing);
			}
		}
	}

	private sealed class ExactFailurePolicy : ISagaFailurePolicy
	{
		private readonly SagaFailurePolicy _inner = new();

		public SagaFailureDecision Decide(SagaFailureContext context)
		{
			ArgumentNullException.ThrowIfNull(context);
			return _inner.Decide(context with { RetryPolicy = context.RetryPolicy with { Jitter = false } });
		}
	}
}
