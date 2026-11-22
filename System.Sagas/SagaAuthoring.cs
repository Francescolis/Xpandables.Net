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

using Microsoft.Extensions.DependencyInjection;

namespace System.Sagas;

/// <summary>
/// The base of every saga definition; derive from <see cref="Saga{TData}"/>.
/// </summary>
public abstract class Saga
{
	private protected Saga() { }

	/// <summary>Builds the definition of <typeparamref name="TSaga"/> and, when <paramref name="services"/> is given,
	/// registers the inbox consumers of the events it handles (closed at compile-time-known types).</summary>
	internal abstract ISagaDefinition Build<TSaga>(IServiceCollection? services)
		where TSaga : Saga, new();
}

/// <summary>
/// The base class of a saga definition. <typeparamref name="TData"/> is the saga's business data, persisted as JSON
/// through the registered <c>IJsonSerializerContext</c>: it must be in the application's JSON context.
/// </summary>
/// <typeparam name="TData">The saga's data.</typeparam>
/// <remarks>Name the saga with <see cref="SagaNameAttribute"/>. <see cref="Configure"/> runs once, when the saga is
/// registered: it declares, it does not run business code.</remarks>
public abstract class Saga<TData> : Saga
	where TData : class, new()
{
	/// <summary>Declares the saga: start events, steps or states, transitions, timeouts and policies.</summary>
	/// <param name="saga">The builder.</param>
	protected abstract void Configure(ISagaBuilder<TData> saga);

	internal override ISagaDefinition Build<TSaga>(IServiceCollection? services)
	{
		var builder = new SagaBuilder<TSaga, TData>(typeof(TSaga), services);
		Configure(builder);
		return builder.Build();
	}
}

/// <summary>
/// A reusable step: a step shared by several sagas, or too large to declare inline
/// (<see cref="ISagaBuilder{TData}.Step{TStep}"/>).
/// </summary>
/// <typeparam name="TData">The saga's data.</typeparam>
public abstract class SagaStep<TData>
	where TData : class, new()
{
	/// <summary>Gets the step's name, unique in the saga and persisted with its instances.</summary>
	public abstract string Name { get; }

	/// <summary>Declares the step.</summary>
	/// <param name="step">The step builder.</param>
	protected internal abstract void Configure(ISagaStepBuilder<TData> step);
}

/// <summary>Declares a saga.</summary>
/// <typeparam name="TData">The saga's data.</typeparam>
public interface ISagaBuilder<TData>
	where TData : class, new()
{
	/// <summary>Declares an event that starts an instance. Its key identifies the instance: a second event with the same
	/// key does not start another one.</summary>
	/// <typeparam name="TEvent">The start event.</typeparam>
	/// <param name="correlateBy">The business key of the instance (at most 200 characters).</param>
	/// <param name="start">Initializes the data from the event; may send, publish or schedule.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> StartWith<TEvent>(Func<TEvent, string> correlateBy, Action<ISagaContext<TData>, TEvent>? start = null)
		where TEvent : class, IIntegrationEvent;

	/// <summary>Routes an event to the instance whose business key it carries: for replies produced outside the
	/// consumer of the saga's command (a webhook arriving later), and for observed events.</summary>
	/// <typeparam name="TEvent">The event.</typeparam>
	/// <param name="key">The business key the event carries.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> CorrelateBy<TEvent>(Func<TEvent, string> key)
		where TEvent : class, IIntegrationEvent;

	/// <summary>Declares a step, run after the previous one.</summary>
	/// <param name="name">The step's name, unique in the saga.</param>
	/// <returns>The step builder.</returns>
	ISagaStepBuilder<TData> Step(string name);

	/// <summary>Declares a reusable step, run after the previous one.</summary>
	/// <typeparam name="TStep">The step.</typeparam>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> Step<TStep>()
		where TStep : SagaStep<TData>, new();

	/// <summary>Declares steps run in parallel after the previous one; the saga goes on once every branch completed.</summary>
	/// <param name="name">The group's name (its state's name).</param>
	/// <param name="branches">Declares the branches.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> Parallel(string name, Action<ISagaParallelBuilder<TData>> branches);

	/// <summary>Declares the transitions of a state of an explicit state machine (or extra transitions of a step's state).</summary>
	/// <param name="state">The state's name.</param>
	/// <returns>The state builder.</returns>
	ISagaStateBuilder<TData> During(string state);

	/// <summary>Sets the state entered at start: the first step or parallel group by default, else the first state
	/// declared with <see cref="During"/>.</summary>
	/// <param name="state">The state's name.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> InitialState(string state);

	/// <summary>Observes an event of a choreography: applied in any running state, without changing it.</summary>
	/// <typeparam name="TEvent">The event; route it with <see cref="CorrelateBy{TEvent}"/>.</typeparam>
	/// <param name="then">What the event changes; may publish or schedule.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> Observe<TEvent>(Action<ISagaContext<TData>, TEvent>? then = null)
		where TEvent : class, IIntegrationEvent;

	/// <summary>Sets the saga's deadline: past it, a running saga compensates (or fails, past its pivot).</summary>
	/// <param name="afterStart">The delay from the start.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> Deadline(TimeSpan afterStart);

	/// <summary>Publishes an event when the saga completes.</summary>
	/// <param name="publish">The event.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> OnCompleted(Func<TData, IIntegrationEvent> publish);

	/// <summary>Publishes an event when the saga is compensated.</summary>
	/// <param name="publish">The event.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> OnCompensated(Func<TData, SagaEnd, IIntegrationEvent> publish);

	/// <summary>Publishes an event when the saga fails (needs an operator).</summary>
	/// <param name="publish">The event.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> OnFailed(Func<TData, SagaEnd, IIntegrationEvent> publish);

	/// <summary>Sets what happens to an event the saga does not expect in its current state (default:
	/// <see cref="UnexpectedEventPolicy.Ignore"/>).</summary>
	/// <param name="policy">The policy.</param>
	/// <returns>The builder.</returns>
	ISagaBuilder<TData> WhenUnexpected(UnexpectedEventPolicy policy);
}

/// <summary>Declares the branches of a parallel group.</summary>
/// <typeparam name="TData">The saga's data.</typeparam>
public interface ISagaParallelBuilder<TData>
	where TData : class, new()
{
	/// <summary>Declares a branch.</summary>
	/// <param name="name">The step's name, unique in the saga.</param>
	/// <returns>The step builder.</returns>
	ISagaStepBuilder<TData> Step(string name);

	/// <summary>Declares a reusable step as a branch.</summary>
	/// <typeparam name="TStep">The step.</typeparam>
	/// <returns>The builder.</returns>
	ISagaParallelBuilder<TData> Step<TStep>()
		where TStep : SagaStep<TData>, new();
}

/// <summary>Declares a step: the command it sends, the replies it awaits, its timeout, retries and compensation.</summary>
/// <typeparam name="TData">The saga's data.</typeparam>
public interface ISagaStepBuilder<TData>
	where TData : class, new()
{
	/// <summary>Sets the command the step sends. A command must derive from <see cref="IntegrationEvent"/>: a retry is
	/// sent again later, and the command identifies itself to its participant (carry a business idempotency key).</summary>
	/// <param name="command">Builds the command from the data.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> Send(Func<TData, IntegrationEvent> command);

	/// <summary>Declares a success reply of the step.</summary>
	/// <typeparam name="TReply">The reply.</typeparam>
	/// <param name="apply">What the reply changes in the data.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> On<TReply>(Action<TData, TReply>? apply = null)
		where TReply : class, IIntegrationEvent;

	/// <summary>Declares a failure reply of the step.</summary>
	/// <typeparam name="TReply">The reply.</typeparam>
	/// <param name="failure">The failure it reports.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> FailOn<TReply>(Func<TReply, SagaFailure> failure)
		where TReply : class, IIntegrationEvent;

	/// <summary>Declares a progress event: each one re-arms the step's timeout (a heartbeat).</summary>
	/// <typeparam name="TProgress">The progress event.</typeparam>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> ExtendedBy<TProgress>()
		where TProgress : class, IIntegrationEvent;

	/// <summary>Sets the time the step waits for its reply; elapsed, the step is retried or fails, its outcome unknown.</summary>
	/// <param name="timeout">The timeout.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> Timeout(TimeSpan timeout);

	/// <summary>Sets the retry policy of transient failures and timeouts (none by default).</summary>
	/// <param name="policy">The policy.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> Retry(SagaRetryPolicy policy);

	/// <summary>Sets the command that undoes the step. It must be idempotent, succeed when there is nothing to undo, and
	/// fail only for technical reasons.</summary>
	/// <param name="command">Builds the compensation from the data.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> CompensateWith(Func<TData, IntegrationEvent> command);

	/// <summary>Waits for a confirmation of the compensation before compensating the previous step.</summary>
	/// <typeparam name="TReply">The confirmation.</typeparam>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> CompensationConfirmedBy<TReply>()
		where TReply : class, IIntegrationEvent;

	/// <summary>Makes the step the pivot: once it completed, nothing before it is compensated.</summary>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> Pivot();

	/// <summary>Makes every failure of the step transient: it is retried until its policy is exhausted (use
	/// <see cref="SagaRetryPolicy.Unbounded"/> for a step after the pivot that must eventually succeed).</summary>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> Retriable();

	/// <summary>Publishes an event when the step completes (choreographed fan-out of a hybrid saga).</summary>
	/// <param name="event">The event.</param>
	/// <returns>The builder.</returns>
	ISagaStepBuilder<TData> Publish(Func<TData, IIntegrationEvent> @event);
}

/// <summary>Declares the transitions of a state.</summary>
/// <typeparam name="TData">The saga's data.</typeparam>
public interface ISagaStateBuilder<TData>
	where TData : class, new()
{
	/// <summary>Declares a transition on an event.</summary>
	/// <typeparam name="TEvent">The event.</typeparam>
	/// <returns>The transition builder.</returns>
	ISagaTransitionBuilder<TData, TEvent> On<TEvent>()
		where TEvent : class, IIntegrationEvent;
}

/// <summary>Declares a transition: its guard, its actions and its target.</summary>
/// <typeparam name="TData">The saga's data.</typeparam>
/// <typeparam name="TEvent">The event.</typeparam>
public interface ISagaTransitionBuilder<TData, TEvent>
	where TData : class, new()
	where TEvent : class, IIntegrationEvent
{
	/// <summary>Applies the transition only when the guard holds; the first transition whose guard holds wins.</summary>
	/// <param name="guard">The guard (deterministic: reads the data and the event only).</param>
	/// <returns>The builder.</returns>
	ISagaTransitionBuilder<TData, TEvent> When(Func<TData, TEvent, bool> guard);

	/// <summary>Adds an action.</summary>
	/// <param name="action">The action; changes the data, sends, publishes or schedules.</param>
	/// <returns>The builder.</returns>
	ISagaTransitionBuilder<TData, TEvent> Then(Action<ISagaContext<TData>, TEvent> action);

	/// <summary>Goes to a state (entering a step's or a group's state sends its commands).</summary>
	/// <param name="state">The state.</param>
	/// <returns>The state builder, to declare more transitions of the same state.</returns>
	ISagaStateBuilder<TData> TransitionTo(string state);

	/// <summary>Stays in the state.</summary>
	/// <returns>The state builder.</returns>
	ISagaStateBuilder<TData> Stay();

	/// <summary>Completes the saga.</summary>
	/// <returns>The state builder.</returns>
	ISagaStateBuilder<TData> Complete();

	/// <summary>Compensates the saga (or fails it, past its pivot).</summary>
	/// <param name="reason">The reason.</param>
	/// <returns>The state builder.</returns>
	ISagaStateBuilder<TData> Compensate(Func<TEvent, string> reason);
}

/// <summary>What an action sees while the engine handles one message. Its writes are applied in the transaction of the
/// change, with the new state.</summary>
/// <typeparam name="TData">The saga's data.</typeparam>
public interface ISagaContext<TData>
	where TData : class, new()
{
	/// <summary>Gets the instance's id.</summary>
	Guid SagaId { get; }

	/// <summary>Gets the saga's name.</summary>
	string SagaName { get; }

	/// <summary>Gets the current state.</summary>
	string State { get; }

	/// <summary>Gets the data, which the action may change.</summary>
	TData Data { get; }

	/// <summary>Gets the message being handled.</summary>
	IIntegrationEvent Message { get; }

	/// <summary>Gets the time of the handling (the registered <see cref="TimeProvider"/>): the only clock an action reads.</summary>
	DateTimeOffset Now { get; }

	/// <summary>Sends a command; its replies are routed back to this instance by causation.</summary>
	/// <param name="command">The command.</param>
	void Send(IIntegrationEvent command);

	/// <summary>Publishes an event (choreographed fan-out).</summary>
	/// <param name="event">The event.</param>
	void Publish(IIntegrationEvent @event);

	/// <summary>Schedules a message, delivered once <paramref name="notBefore"/> is reached.</summary>
	/// <param name="message">The message.</param>
	/// <param name="notBefore">When it is due.</param>
	void Schedule(IntegrationEvent message, DateTimeOffset notBefore);

	/// <summary>Sets a metadata entry of the instance (<see langword="null"/> removes it).</summary>
	/// <param name="key">The key.</param>
	/// <param name="value">The value.</param>
	void SetMetadata(string key, string? value);
}
