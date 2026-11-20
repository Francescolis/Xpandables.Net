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

/// <summary>Builds the definition of <typeparamref name="TSaga"/>; each generic method that names an event registers the
/// saga's inbox consumer of that event, closed at a compile-time-known type (Native AOT).</summary>
internal sealed class SagaBuilder<TSaga, TData>(Type sagaType, IServiceCollection? services) : ISagaBuilder<TData>
	where TSaga : Saga, new()
	where TData : class, new()
{
	private readonly HashSet<Type> _registered = [];

	internal List<StageModel<TData>> Stages { get; } = [];
	internal List<string> ExplicitStates { get; } = [];
	internal List<TransitionModel<TData>> Transitions { get; } = [];
	internal List<StartModel<TData>> Starts { get; } = [];
	internal Dictionary<Type, Func<object, string>> Correlations { get; } = [];
	internal Dictionary<Type, Action<ISagaContext<TData>, object>?> Observes { get; } = [];
	internal TimeSpan? DeadlineValue { get; private set; }
	internal string? Initial { get; private set; }
	internal Func<TData, IIntegrationEvent>? Completed { get; private set; }
	internal Func<TData, SagaEnd, IIntegrationEvent>? Compensated { get; private set; }
	internal Func<TData, SagaEnd, IIntegrationEvent>? Failed { get; private set; }
	internal UnexpectedEventPolicy Unexpected { get; private set; } = UnexpectedEventPolicy.Ignore;

	internal void Register<TEvent>()
		where TEvent : class, IIntegrationEvent
	{
		if (_registered.Add(typeof(TEvent)) && services is not null)
		{
			_ = services.AddXIntegrationEventConsumer<TEvent, SagaEventConsumer<TSaga, TEvent>>();
		}
	}

	public ISagaBuilder<TData> StartWith<TEvent>(Func<TEvent, string> correlateBy, Action<ISagaContext<TData>, TEvent>? start = null)
		where TEvent : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(correlateBy);
		if (Starts.Exists(model => model.Event == typeof(TEvent)))
		{
			throw new SagaDefinitionException($"Saga '{sagaType}': '{typeof(TEvent)}' is declared twice as a start event.");
		}

		Starts.Add(new StartModel<TData>(
			typeof(TEvent),
			@event => correlateBy((TEvent)@event),
			start is null ? null : (context, @event) => start(context, (TEvent)@event)));
		Register<TEvent>();
		return this;
	}

	public ISagaBuilder<TData> CorrelateBy<TEvent>(Func<TEvent, string> key)
		where TEvent : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(key);
		Correlations[typeof(TEvent)] = @event => key((TEvent)@event);
		Register<TEvent>();
		return this;
	}

	public ISagaStepBuilder<TData> Step(string name)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		var stage = new StageModel<TData>(name, isParallel: false);
		var step = new StepModel<TData>(name, name);
		stage.Steps.Add(step);
		Stages.Add(stage);
		return new SagaStepBuilder<TSaga, TData>(this, step);
	}

	public ISagaBuilder<TData> Step<TStep>()
		where TStep : SagaStep<TData>, new()
	{
		var definition = new TStep();
		definition.Configure(Step(definition.Name));
		return this;
	}

	public ISagaBuilder<TData> Parallel(string name, Action<ISagaParallelBuilder<TData>> branches)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ArgumentNullException.ThrowIfNull(branches);
		var stage = new StageModel<TData>(name, isParallel: true);
		Stages.Add(stage);
		branches(new SagaParallelBuilder<TSaga, TData>(this, stage));
		return this;
	}

	public ISagaStateBuilder<TData> During(string state)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(state);
		if (!ExplicitStates.Contains(state))
		{
			ExplicitStates.Add(state);
		}

		return new SagaStateBuilder<TSaga, TData>(this, state);
	}

	public ISagaBuilder<TData> InitialState(string state)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(state);
		Initial = state;
		return this;
	}

	public ISagaBuilder<TData> Observe<TEvent>(Action<ISagaContext<TData>, TEvent>? then = null)
		where TEvent : class, IIntegrationEvent
	{
		Observes[typeof(TEvent)] = then is null ? null : (context, @event) => then(context, (TEvent)@event);
		Register<TEvent>();
		return this;
	}

	public ISagaBuilder<TData> Deadline(TimeSpan afterStart)
	{
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(afterStart, TimeSpan.Zero);
		DeadlineValue = afterStart;
		return this;
	}

	public ISagaBuilder<TData> OnCompleted(Func<TData, IIntegrationEvent> publish)
	{
		Completed = publish ?? throw new ArgumentNullException(nameof(publish));
		return this;
	}

	public ISagaBuilder<TData> OnCompensated(Func<TData, SagaEnd, IIntegrationEvent> publish)
	{
		Compensated = publish ?? throw new ArgumentNullException(nameof(publish));
		return this;
	}

	public ISagaBuilder<TData> OnFailed(Func<TData, SagaEnd, IIntegrationEvent> publish)
	{
		Failed = publish ?? throw new ArgumentNullException(nameof(publish));
		return this;
	}

	public ISagaBuilder<TData> WhenUnexpected(UnexpectedEventPolicy policy)
	{
		Unexpected = policy;
		return this;
	}

	internal SagaDefinition<TData> Build()
	{
		var attribute = (SagaNameAttribute?)Attribute.GetCustomAttribute(sagaType, typeof(SagaNameAttribute), inherit: false)
			?? throw new SagaDefinitionException($"Saga '{sagaType}' has no [SagaName]: its persisted name must be explicit.");
		if (string.IsNullOrWhiteSpace(attribute.Name) || attribute.Name.Length > 200)
		{
			throw new SagaDefinitionException($"Saga '{sagaType}': the [SagaName] must be 1 to 200 characters.");
		}

		if (attribute.Version < 1)
		{
			throw new SagaDefinitionException($"Saga '{sagaType}': the [SagaName] version must be 1 or more.");
		}

		return SagaDefinition<TData>.Create(attribute.Name, attribute.Version, sagaType, this);
	}
}

internal sealed class SagaParallelBuilder<TSaga, TData>(SagaBuilder<TSaga, TData> saga, StageModel<TData> stage) : ISagaParallelBuilder<TData>
	where TSaga : Saga, new()
	where TData : class, new()
{
	public ISagaStepBuilder<TData> Step(string name)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		var step = new StepModel<TData>(name, stage.Name);
		stage.Steps.Add(step);
		return new SagaStepBuilder<TSaga, TData>(saga, step);
	}

	public ISagaParallelBuilder<TData> Step<TStep>()
		where TStep : SagaStep<TData>, new()
	{
		var definition = new TStep();
		definition.Configure(Step(definition.Name));
		return this;
	}
}

internal sealed class SagaStepBuilder<TSaga, TData>(SagaBuilder<TSaga, TData> saga, StepModel<TData> step) : ISagaStepBuilder<TData>
	where TSaga : Saga, new()
	where TData : class, new()
{
	public ISagaStepBuilder<TData> Send(Func<TData, IntegrationEvent> command)
	{
		step.Command = command ?? throw new ArgumentNullException(nameof(command));
		return this;
	}

	public ISagaStepBuilder<TData> On<TReply>(Action<TData, TReply>? apply = null)
		where TReply : class, IIntegrationEvent
	{
		step.Successes[typeof(TReply)] = apply is null ? null : (data, reply) => apply(data, (TReply)reply);
		saga.Register<TReply>();
		return this;
	}

	public ISagaStepBuilder<TData> FailOn<TReply>(Func<TReply, SagaFailure> failure)
		where TReply : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(failure);
		step.Failures[typeof(TReply)] = reply => failure((TReply)reply);
		saga.Register<TReply>();
		return this;
	}

	public ISagaStepBuilder<TData> ExtendedBy<TProgress>()
		where TProgress : class, IIntegrationEvent
	{
		_ = step.Progress.Add(typeof(TProgress));
		saga.Register<TProgress>();
		return this;
	}

	public ISagaStepBuilder<TData> Timeout(TimeSpan timeout)
	{
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
		step.Timeout = timeout;
		return this;
	}

	public ISagaStepBuilder<TData> Retry(SagaRetryPolicy policy)
	{
		ArgumentNullException.ThrowIfNull(policy);
		ArgumentOutOfRangeException.ThrowIfLessThan(policy.MaxAttempts, 1);
		step.Retry = policy;
		return this;
	}

	public ISagaStepBuilder<TData> CompensateWith(Func<TData, IntegrationEvent> command)
	{
		step.Compensation = command ?? throw new ArgumentNullException(nameof(command));
		return this;
	}

	public ISagaStepBuilder<TData> CompensationConfirmedBy<TReply>()
		where TReply : class, IIntegrationEvent
	{
		step.CompensationConfirmation = typeof(TReply);
		saga.Register<TReply>();
		return this;
	}

	public ISagaStepBuilder<TData> Pivot()
	{
		step.IsPivot = true;
		return this;
	}

	public ISagaStepBuilder<TData> Retriable()
	{
		step.IsRetriable = true;
		return this;
	}

	public ISagaStepBuilder<TData> Publish(Func<TData, IIntegrationEvent> @event)
	{
		ArgumentNullException.ThrowIfNull(@event);
		step.Publishes.Add(@event);
		return this;
	}
}

internal sealed class SagaStateBuilder<TSaga, TData>(SagaBuilder<TSaga, TData> saga, string state) : ISagaStateBuilder<TData>
	where TSaga : Saga, new()
	where TData : class, new()
{
	public ISagaTransitionBuilder<TData, TEvent> On<TEvent>()
		where TEvent : class, IIntegrationEvent
	{
		var transition = new TransitionModel<TData>(state, typeof(TEvent));
		saga.Transitions.Add(transition);
		saga.Register<TEvent>();
		return new SagaTransitionBuilder<TSaga, TData, TEvent>(this, transition);
	}
}

internal sealed class SagaTransitionBuilder<TSaga, TData, TEvent>(SagaStateBuilder<TSaga, TData> state, TransitionModel<TData> transition)
	: ISagaTransitionBuilder<TData, TEvent>
	where TSaga : Saga, new()
	where TData : class, new()
	where TEvent : class, IIntegrationEvent
{
	public ISagaTransitionBuilder<TData, TEvent> When(Func<TData, TEvent, bool> guard)
	{
		ArgumentNullException.ThrowIfNull(guard);
		Func<TData, object, bool>? previous = transition.Guard;
		transition.Guard = previous is null
			? (data, @event) => guard(data, (TEvent)@event)
			: (data, @event) => previous(data, @event) && guard(data, (TEvent)@event);
		return this;
	}

	public ISagaTransitionBuilder<TData, TEvent> Then(Action<ISagaContext<TData>, TEvent> action)
	{
		ArgumentNullException.ThrowIfNull(action);
		transition.Actions.Add((context, @event) => action(context, (TEvent)@event));
		return this;
	}

	public ISagaStateBuilder<TData> TransitionTo(string target)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(target);
		transition.Kind = TransitionKind.To;
		transition.Target = target;
		return state;
	}

	public ISagaStateBuilder<TData> Stay()
	{
		transition.Kind = TransitionKind.Stay;
		return state;
	}

	public ISagaStateBuilder<TData> Complete()
	{
		transition.Kind = TransitionKind.Complete;
		return state;
	}

	public ISagaStateBuilder<TData> Compensate(Func<TEvent, string> reason)
	{
		ArgumentNullException.ThrowIfNull(reason);
		transition.Kind = TransitionKind.Compensate;
		transition.Reason = @event => reason((TEvent)@event);
		return state;
	}
}
