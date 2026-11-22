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
using System.Events.IntegrationEvents;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization.Metadata;

namespace System.Sagas;

/// <summary>What the engine needs from a definition: correlation and the pure decision.</summary>
internal abstract class SagaDefinitionCore : ISagaDefinition
{
	internal const string CompensatingState = "Compensating";

	/// <summary>The correlation key of a business key.</summary>
	internal static string BusinessKey(string key) =>
		string.IsNullOrEmpty(key) || key.Length > 198
			? throw new InvalidOperationException("A saga's business key must be 1 to 198 characters.")
			: "k:" + key;

	/// <summary>The correlation key of a command the saga sent: its replies carry its id as their causation id.</summary>
	internal static string CausationKey(Guid eventId) => "c:" + eventId.ToString("N", CultureInfo.InvariantCulture);

	public abstract string Name { get; }
	public abstract int Version { get; }
	public abstract Type SagaType { get; }
	public abstract Type DataType { get; }
	public abstract IReadOnlyList<string> States { get; }
	public abstract IReadOnlyList<string> Steps { get; }
	public abstract IReadOnlyCollection<Type> HandledEvents { get; }
	public abstract TimeSpan? Deadline { get; }
	public abstract string ToMermaid();

	/// <summary>Resolves the data's JSON metadata; called once by the registry.</summary>
	internal abstract void Bind(JsonTypeInfo dataTypeInfo);

	/// <summary>The business key an event carries, when the saga declares one for its type.</summary>
	internal abstract bool TryGetBusinessKey(Type contract, IIntegrationEvent @event, out string key);

	/// <summary>Decides what a message changes: pure, no I/O, no clock but <see cref="SagaDecisionInput.Now"/>.</summary>
	internal abstract SagaDecision Decide(SagaDecisionInput input);
}

internal sealed record SagaDecisionInput(
	SagaInstance? Instance,
	string? CorrelatedStep,
	Type Contract,
	IIntegrationEvent Event,
	DateTimeOffset Now,
	ISagaFailurePolicy FailurePolicy);

internal enum SagaDecisionKind
{
	Nothing,
	Insert,
	Update,
	HistoryOnly,
	Defer,
}

internal enum SagaMetric
{
	Started,
	Completed,
	Compensated,
	Failed,
	TimedOut,
	StepCompleted,
	StepFailed,
	StepRetried,
	StepCompensated,
	Ignored,
}

internal sealed class SagaDecision
{
	public SagaDecisionKind Kind { get; init; }
	public SagaInstance? Instance { get; init; }
	public long ExpectedVersion { get; init; }
	public IReadOnlyList<SagaCorrelationKey> Keys { get; init; } = [];
	public IReadOnlyList<SagaHistoryRecord> History { get; init; } = [];
	public IReadOnlyList<IIntegrationEvent> Outgoing { get; init; } = [];
	public IReadOnlyList<(SagaMetric Metric, string? Step)> Metrics { get; init; } = [];
	public IReadOnlyList<(string Step, TimeSpan Duration)> StepDurations { get; init; } = [];
	public string Outcome { get; init; } = "ignored";
	public string? Detail { get; init; }
}

internal sealed class SagaDefinition<TData> : SagaDefinitionCore
	where TData : class, new()
{
	private readonly List<StageModel<TData>> _stages;
	private readonly FrozenDictionary<string, StepModel<TData>> _steps;
	private readonly FrozenDictionary<string, StageModel<TData>> _stagesByName;
	private readonly FrozenSet<string> _explicitStates;
	private readonly List<TransitionModel<TData>> _transitions;
	private readonly FrozenDictionary<Type, StartModel<TData>> _starts;
	private readonly FrozenDictionary<Type, Func<object, string>> _correlations;
	private readonly FrozenDictionary<Type, Action<ISagaContext<TData>, object>?> _observes;
	private readonly string _initial;
	private readonly Func<TData, IIntegrationEvent>? _onCompleted;
	private readonly Func<TData, SagaEnd, IIntegrationEvent>? _onCompensated;
	private readonly Func<TData, SagaEnd, IIntegrationEvent>? _onFailed;
	private readonly UnexpectedEventPolicy _unexpected;
	private JsonTypeInfo<TData>? _dataTypeInfo;

	private SagaDefinition(string name, int version, Type sagaType, ISagaBuilderModel<TData> model)
	{
		Name = name;
		Version = version;
		SagaType = sagaType;
		_stages = model.Stages;
		_steps = model.Stages.SelectMany(stage => stage.Steps).ToFrozenDictionary(step => step.Name, StringComparer.Ordinal);
		_stagesByName = model.Stages.ToFrozenDictionary(stage => stage.Name, StringComparer.Ordinal);
		_explicitStates = model.ExplicitStates.ToFrozenSet(StringComparer.Ordinal);
		_transitions = model.Transitions;
		_starts = model.Starts.ToFrozenDictionary(start => start.Event);
		_correlations = model.Correlations.ToFrozenDictionary();
		_observes = model.Observes.ToFrozenDictionary();
		_initial = model.Initial ?? (model.Stages.Count > 0 ? model.Stages[0].Name : model.ExplicitStates.FirstOrDefault() ?? string.Empty);
		_onCompleted = model.Completed;
		_onCompensated = model.Compensated;
		_onFailed = model.Failed;
		_unexpected = model.Unexpected;
		Deadline = model.DeadlineValue;
		States = [.. model.Stages.Select(stage => stage.Name), .. model.ExplicitStates.Where(state => !_stagesByName.ContainsKey(state))];
		Steps = [.. _steps.Keys.OrderBy(name => model.Stages.FindIndex(stage => stage.Steps.Exists(step => step.Name == name)))];
		HandledEvents = [.. model.Starts.Select(start => start.Event)
			.Concat(model.Correlations.Keys)
			.Concat(model.Observes.Keys)
			.Concat(model.Transitions.Select(transition => transition.Event))
			.Concat(_steps.Values.SelectMany(step => step.Successes.Keys.Concat(step.Failures.Keys).Concat(step.Progress)))
			.Concat(_steps.Values.Where(step => step.CompensationConfirmation is not null).Select(step => step.CompensationConfirmation!))
			.Distinct()];
	}

	public override string Name { get; }
	public override int Version { get; }
	public override Type SagaType { get; }
	public override Type DataType => typeof(TData);
	public override IReadOnlyList<string> States { get; }
	public override IReadOnlyList<string> Steps { get; }
	public override IReadOnlyCollection<Type> HandledEvents { get; }
	public override TimeSpan? Deadline { get; }

	internal static SagaDefinition<TData> Create<TSaga>(string name, int version, Type sagaType, SagaBuilder<TSaga, TData> builder)
		where TSaga : Saga, new()
	{
		var model = new BuilderModel(builder.Stages, builder.ExplicitStates, builder.Transitions, builder.Starts, builder.Correlations,
			builder.Observes, builder.DeadlineValue, builder.Initial, builder.Completed, builder.Compensated, builder.Failed, builder.Unexpected);
		Validate(name, sagaType, model);
		return new SagaDefinition<TData>(name, version, sagaType, model);
	}

	internal override void Bind(JsonTypeInfo dataTypeInfo) =>
		_dataTypeInfo = dataTypeInfo as JsonTypeInfo<TData>
			?? throw new InvalidOperationException($"Saga '{Name}': the JSON metadata of '{typeof(TData)}' is not a JsonTypeInfo<{typeof(TData).Name}>.");

	internal override bool TryGetBusinessKey(Type contract, IIntegrationEvent @event, out string key)
	{
		if (_starts.TryGetValue(contract, out StartModel<TData>? start))
		{
			key = start.Key(@event);
			return true;
		}

		if (_correlations.TryGetValue(contract, out Func<object, string>? correlate))
		{
			key = correlate(@event);
			return true;
		}

		key = string.Empty;
		return false;
	}

	internal override SagaDecision Decide(SagaDecisionInput input)
	{
		ArgumentNullException.ThrowIfNull(input);
		JsonTypeInfo<TData> typeInfo = _dataTypeInfo
			?? throw new InvalidOperationException($"Saga '{Name}' is not bound to its JSON metadata: register it with AddXSaga and resolve it through the ISagaRegistry.");

		if (input.Instance is null)
		{
			if (input.Event is not ISagaMessage && _starts.TryGetValue(input.Contract, out StartModel<TData>? start))
			{
				var created = SagaRun<TData>.Create(this, input, typeInfo);
				Start(created, start);
				return created.Finish(SagaDecisionKind.Insert, "started");
			}

			return _unexpected == UnexpectedEventPolicy.Defer && input.Event is not ISagaMessage
				? new SagaDecision { Kind = SagaDecisionKind.Defer, Outcome = "deferred", Detail = "no instance" }
				: new SagaDecision { Kind = SagaDecisionKind.Nothing, Outcome = "ignored", Detail = "no instance" };
		}

		var run = SagaRun<TData>.Load(this, input, typeInfo);
		if (input.Event is ISagaMessage message)
		{
			HandleSagaMessage(run, message);
		}
		else if (input.Instance.IsTerminal)
		{
			if (!TryLateReply(run))
			{
				run.Ignore("the saga has ended");
			}
		}
		else if (!TryTransition(run) && !TryStepReply(run) && !TryObserve(run))
		{
			if (_starts.ContainsKey(input.Contract))
			{
				run.Ignore("already started");
			}
			else
			{
				switch (_unexpected)
				{
					case UnexpectedEventPolicy.Defer:
						return new SagaDecision { Kind = SagaDecisionKind.Defer, Outcome = "deferred", Detail = $"unexpected in state '{run.State}'" };
					case UnexpectedEventPolicy.Fail:
						FailSaga(run, new SagaEnd(SagaEndReason.UnexpectedEvent, input.Contract.Name));
						break;
					default:
						run.Ignore($"unexpected in state '{run.State}'");
						break;
				}
			}
		}

		return run.Finish(run.Changed ? SagaDecisionKind.Update : SagaDecisionKind.HistoryOnly, run.Outcome);
	}

	// ---- Start -------------------------------------------------------------------------------------------------------

	private void Start(SagaRun<TData> run, StartModel<TData> start)
	{
		run.AddKey(BusinessKey(start.Key(run.Input.Event)), step: null);
		run.Record(SagaHistoryKind.Created, from: null, to: null, step: null, detail: null);
		start.Start?.Invoke(run, run.Input.Event);
		if (Deadline is { } deadline)
		{
			run.DeadlineOn = run.Now + deadline;
			run.Schedule(new SagaDeadlineElapsed { SagaId = run.Id, SagaName = Name }, run.DeadlineOn.Value);
		}

		run.Metric(SagaMetric.Started, null);
		EnterState(run, _initial, SagaHistoryKind.Started);
	}

	// ---- Saga messages -------------------------------------------------------------------------------------------------

	private void HandleSagaMessage(SagaRun<TData> run, ISagaMessage message)
	{
		switch (message)
		{
			case SagaTimeoutElapsed timeout:
				HandleTimeout(run, timeout);
				break;
			case SagaDeadlineElapsed:
				if (run.Status == SagaStatus.Running)
				{
					run.Record(SagaHistoryKind.DeadlineExceeded, run.State, run.State, null, null);
					run.Metric(SagaMetric.TimedOut, null);
					BeginCompensation(run, new SagaEnd(SagaEndReason.DeadlineExceeded), abandonInFlight: true);
				}
				else
				{
					run.Ignore("deadline: the saga is not running");
				}

				break;
			case SagaCancellationRequested cancel:
				if (run.Status != SagaStatus.Running)
				{
					run.Ignore("cancellation: the saga is not running");
				}
				else if (run.PastPivot)
				{
					run.Record(SagaHistoryKind.CancellationRefused, run.State, run.State, null, cancel.RequestedBy);
					run.Outcome = "cancellation refused";
				}
				else
				{
					run.Record(SagaHistoryKind.Cancelled, run.State, run.State, null, Join(cancel.Reason, cancel.RequestedBy));
					BeginCompensation(run, new SagaEnd(SagaEndReason.Cancelled, cancel.Reason), abandonInFlight: true);
				}

				break;
			case SagaRetryRequested retry:
				Resume(run, retry.RequestedBy);
				break;
			default:
				run.Ignore("unknown saga message");
				break;
		}
	}

	private static string? Join(string? first, string? second) =>
		second is null ? first : $"{first} ({second})";

	private void HandleTimeout(SagaRun<TData> run, SagaTimeoutElapsed timeout)
	{
		int index = run.Active.FindIndex(active => active.Step == timeout.Step && active.TimeoutToken == timeout.Token);
		if (index < 0 || run.IsTerminal || !_steps.TryGetValue(timeout.Step, out StepModel<TData>? step))
		{
			run.Ignore("stale timeout");
			return;
		}

		SagaActiveStep active = run.Active[index];
		if (timeout.IsRetry)
		{
			run.Active.RemoveAt(index);
			if (active.Phase == SagaStepPhase.Executing)
			{
				SendStep(run, step, active.Attempt);
			}
			else
			{
				SendCompensation(run, step, active.Attempt);
			}

			return;
		}

		run.Record(SagaHistoryKind.StepTimedOut, run.State, run.State, step.Name, $"attempt {active.Attempt}");
		FailStep(run, step, active, new SagaFailure("timeout", IsTransient: true), uncertain: active.Phase == SagaStepPhase.Executing);
	}

	private void Resume(SagaRun<TData> run, string? requestedBy)
	{
		if (run.Status != SagaStatus.Failed)
		{
			run.Ignore("retry: the saga has not failed");
			return;
		}

		run.Record(SagaHistoryKind.Retried, run.State, run.State, null, requestedBy);
		List<SagaActiveStep> waiting = [.. run.Active];
		run.Active.Clear();
		bool compensating = run.End?.Reason is SagaEndReason.CompensationFailed
			|| waiting.Exists(active => active.Phase == SagaStepPhase.Compensating);
		run.Status = compensating ? SagaStatus.Compensating : SagaStatus.Running;
		run.Outcome = "retried";
		if (!compensating)
		{
			run.End = null;
		}

		foreach (SagaActiveStep active in waiting)
		{
			StepModel<TData> step = _steps[active.Step];
			if (active.Phase == SagaStepPhase.Executing)
			{
				SendStep(run, step, attempt: 1);
			}
			else
			{
				SendCompensation(run, step, attempt: 1);
			}
		}

		if (compensating && !run.Active.Exists(active => active.Phase == SagaStepPhase.Compensating))
		{
			ContinueCompensation(run);
		}
	}

	// ---- Transitions, replies, observation ------------------------------------------------------------------------------

	private bool TryTransition(SagaRun<TData> run)
	{
		if (run.Status != SagaStatus.Running)
		{
			return false;
		}

		foreach (TransitionModel<TData> transition in _transitions)
		{
			if (transition.State != run.State || transition.Event != run.Input.Contract
				|| (transition.Guard is not null && !transition.Guard(run.Data, run.Input.Event)))
			{
				continue;
			}

			foreach (Action<ISagaContext<TData>, object> action in transition.Actions)
			{
				action(run, run.Input.Event);
			}

			run.Changed = true;
			switch (transition.Kind)
			{
				case TransitionKind.To:
					EnterState(run, transition.Target!, SagaHistoryKind.Transitioned);
					break;
				case TransitionKind.Complete:
					Complete(run);
					break;
				case TransitionKind.Compensate:
					BeginCompensation(run, new SagaEnd(SagaEndReason.StepFailed, transition.Reason!(run.Input.Event)), abandonInFlight: true);
					break;
				default:
					run.Record(SagaHistoryKind.Transitioned, run.State, run.State, null, null);
					run.Outcome = "transitioned";
					break;
			}

			return true;
		}

		return false;
	}

	private bool TryStepReply(SagaRun<TData> run)
	{
		Type contract = run.Input.Contract;
		int index = run.Active.FindIndex(active =>
			(run.Input.CorrelatedStep is null || active.Step == run.Input.CorrelatedStep) && Accepts(_steps[active.Step], active.Phase, contract));
		if (index < 0)
		{
			return TryLateReply(run);
		}

		SagaActiveStep active = run.Active[index];
		StepModel<TData> step = _steps[active.Step];
		if (active.Phase == SagaStepPhase.Compensating)
		{
			run.Active.RemoveAt(index);
			run.Record(SagaHistoryKind.CompensationConfirmed, run.State, run.State, step.Name, null);
			ContinueCompensation(run);
		}
		else if (step.Successes.TryGetValue(contract, out Action<TData, object>? apply))
		{
			run.Active.RemoveAt(index);
			apply?.Invoke(run.Data, run.Input.Event);
			run.StepDuration(step.Name, run.Now - active.StartedOn);
			CompleteStep(run, step);
		}
		else if (step.Failures.TryGetValue(contract, out Func<object, SagaFailure>? failure))
		{
			FailStep(run, step, active, failure(run.Input.Event), uncertain: false);
		}
		else
		{
			// A heartbeat: the timeout is armed again with a new token.
			var renewed = active with { TimeoutToken = Guid.CreateVersion7() };
			run.Active[index] = renewed;
			if (step.Timeout is { } timeout)
			{
				run.ArmTimeout(step.Name, renewed.TimeoutToken, timeout, isRetry: false);
			}

			run.Record(SagaHistoryKind.Observed, run.State, run.State, step.Name, "progress");
			run.Outcome = "extended";
		}

		run.Changed = true;
		return true;
	}

	private static bool Accepts(StepModel<TData> step, SagaStepPhase phase, Type contract) =>
		phase == SagaStepPhase.Compensating
			? step.CompensationConfirmation == contract
			: step.Successes.ContainsKey(contract) || step.Failures.ContainsKey(contract) || step.Progress.Contains(contract);

	// A success reply of a step no longer active: compensated again when the saga undoes its work (an abandoned step).
	private bool TryLateReply(SagaRun<TData> run)
	{
		StepModel<TData>? step = run.Input.CorrelatedStep is { } name && _steps.TryGetValue(name, out StepModel<TData>? correlated)
			? correlated
			: _steps.Values.SingleOrDefault(candidate => candidate.Successes.ContainsKey(run.Input.Contract));
		if (step is null || !step.Successes.ContainsKey(run.Input.Contract))
		{
			return false;
		}

		if (step.Compensation is not null
			&& run.Status is SagaStatus.Compensating or SagaStatus.Compensated
			&& !run.Completed.Contains(step.Name)
			&& !run.Active.Exists(active => active.Step == step.Name))
		{
			run.Send(step.Compensation(run.Data), step.Name);
			run.Record(SagaHistoryKind.LateReplyCompensated, run.State, run.State, step.Name, null);
			run.Metric(SagaMetric.StepCompensated, step.Name);
			run.Outcome = "late reply compensated";
			run.Changed = true;
			return true;
		}

		run.Ignore($"late reply of step '{step.Name}'");
		return true;
	}

	private bool TryObserve(SagaRun<TData> run)
	{
		if (run.Status is not (SagaStatus.Running or SagaStatus.Failed)
			|| !_observes.TryGetValue(run.Input.Contract, out Action<ISagaContext<TData>, object>? observe))
		{
			return false;
		}

		observe?.Invoke(run, run.Input.Event);
		run.Record(SagaHistoryKind.Observed, run.State, run.State, null, null);
		run.Outcome = "observed";
		run.Changed = true;
		return true;
	}

	// ---- Steps -----------------------------------------------------------------------------------------------------------

	private void EnterState(SagaRun<TData> run, string state, SagaHistoryKind kind)
	{
		string from = run.State;
		run.State = state;
		run.Changed = true;
		run.Record(kind, from.Length == 0 ? null : from, state, null, null);
		run.Outcome = kind == SagaHistoryKind.Started ? "started" : "transitioned";
		if (_stagesByName.TryGetValue(state, out StageModel<TData>? stage))
		{
			foreach (StepModel<TData> step in stage.Steps)
			{
				SendStep(run, step, attempt: 1);
			}
		}
	}

	private static void SendStep(SagaRun<TData> run, StepModel<TData> step, int attempt)
	{
		if (step.Command is not null)
		{
			run.Send(step.Command(run.Data), step.Name);
		}

		Guid token = Guid.CreateVersion7();
		run.Active.Add(new SagaActiveStep(step.Name, SagaStepPhase.Executing, attempt, token, run.Now));
		if (step.Timeout is { } timeout)
		{
			run.ArmTimeout(step.Name, token, timeout, isRetry: false);
		}

		run.Record(SagaHistoryKind.StepStarted, run.State, run.State, step.Name, attempt > 1 ? $"attempt {attempt}" : null);
		run.Changed = true;
	}

	private void CompleteStep(SagaRun<TData> run, StepModel<TData> step)
	{
		run.Record(SagaHistoryKind.StepCompleted, run.State, run.State, step.Name, null);
		run.Metric(SagaMetric.StepCompleted, step.Name);
		run.Outcome = "step completed";
		if (run.Status == SagaStatus.Compensating)
		{
			// A branch that completed after another failed: it is undone with the rest.
			if (step.Compensation is not null)
			{
				run.Completed.Add(step.Name);
			}

			if (!run.Active.Exists(active => active.Phase == SagaStepPhase.Executing))
			{
				ContinueCompensation(run);
			}

			return;
		}

		run.Status = SagaStatus.Running;
		if (step.IsPivot)
		{
			run.Completed.Clear();
			run.PastPivot = true;
		}
		else if (step.Compensation is not null && !run.PastPivot)
		{
			run.Completed.Add(step.Name);
		}

		foreach (Func<TData, IIntegrationEvent> publish in step.Publishes)
		{
			run.Publish(publish(run.Data));
		}

		StageModel<TData> stage = _stagesByName[step.Stage];
		if (run.State != stage.Name || run.Active.Exists(active => stage.Steps.Exists(s => s.Name == active.Step)))
		{
			return;
		}

		int next = _stages.IndexOf(stage) + 1;
		if (next < _stages.Count)
		{
			EnterState(run, _stages[next].Name, SagaHistoryKind.Transitioned);
		}
		else
		{
			Complete(run);
		}
	}

	private void FailStep(SagaRun<TData> run, StepModel<TData> step, SagaActiveStep active, SagaFailure failure, bool uncertain)
	{
		bool compensation = active.Phase == SagaStepPhase.Compensating;
		SagaFailureDecision decision = run.Input.FailurePolicy.Decide(new SagaFailureContext
		{
			SagaName = Name,
			Step = step.Name,
			Failure = failure,
			Attempt = active.Attempt,
			RetryPolicy = step.Retry,
			IsRetriable = step.IsRetriable,
			IsCompensation = compensation,
			PastPivot = run.PastPivot,
		});
		int index = run.Active.IndexOf(active);
		run.Changed = true;
		switch (decision.Action)
		{
			case SagaFailureAction.Retry:
				var retry = active with { Attempt = active.Attempt + 1, TimeoutToken = Guid.CreateVersion7() };
				run.Active[index] = retry;
				run.ArmTimeout(step.Name, retry.TimeoutToken, decision.RetryAfter, isRetry: true);
				run.Record(SagaHistoryKind.StepRetried, run.State, run.State, step.Name, $"{failure.Reason}; attempt {retry.Attempt}");
				run.Metric(SagaMetric.StepRetried, step.Name);
				run.Outcome = "step retried";
				break;
			case SagaFailureAction.Compensate:
				run.Active.RemoveAt(index);
				run.Record(SagaHistoryKind.StepFailed, run.State, run.State, step.Name, failure.Reason);
				run.Metric(SagaMetric.StepFailed, step.Name);
				if (uncertain && step.Compensation is not null)
				{
					run.Completed.Add(step.Name);
				}

				BeginCompensation(run, new SagaEnd(uncertain ? SagaEndReason.TimedOut : SagaEndReason.StepFailed, failure.Reason), abandonInFlight: false);
				break;
			default:
				// Kept active, with a token no timeout carries, for the operator's retry.
				run.Active[index] = active with { TimeoutToken = Guid.CreateVersion7() };
				run.Record(SagaHistoryKind.StepFailed, run.State, run.State, step.Name, failure.Reason);
				run.Metric(SagaMetric.StepFailed, step.Name);
				FailSaga(run, new SagaEnd(
					compensation ? SagaEndReason.CompensationFailed : uncertain ? SagaEndReason.TimedOut : SagaEndReason.StepFailed,
					failure.Reason));
				break;
		}
	}

	private void BeginCompensation(SagaRun<TData> run, SagaEnd end, bool abandonInFlight)
	{
		if (run.PastPivot)
		{
			FailSaga(run, end);
			return;
		}

		string from = run.State;
		run.Status = SagaStatus.Compensating;
		run.End = end;
		run.State = CompensatingState;
		run.Changed = true;
		run.Record(SagaHistoryKind.CompensationStarted, from, CompensatingState, null, Join(end.Reason.ToString(), end.Detail));
		run.Outcome = "compensating";
		if (abandonInFlight)
		{
			// Their outcome is unknown: undone too (a compensation succeeds when there is nothing to undo).
			foreach (SagaActiveStep active in run.Active.Where(active => active.Phase == SagaStepPhase.Executing).ToList())
			{
				run.Active.Remove(active);
				if (_steps[active.Step].Compensation is not null)
				{
					run.Completed.Add(active.Step);
				}
			}
		}

		if (!run.Active.Exists(active => active.Phase == SagaStepPhase.Executing))
		{
			ContinueCompensation(run);
		}
	}

	private void ContinueCompensation(SagaRun<TData> run)
	{
		while (run.Completed.Count > 0)
		{
			string name = run.Completed[^1];
			run.Completed.RemoveAt(run.Completed.Count - 1);
			StepModel<TData> step = _steps[name];
			if (step.Compensation is null)
			{
				continue;
			}

			SendCompensation(run, step, attempt: 1);
			if (step.CompensationConfirmation is not null)
			{
				return;
			}
		}

		run.Status = SagaStatus.Compensated;
		run.CompletedOn = run.Now;
		run.Active.Clear();
		run.Record(SagaHistoryKind.Compensated, run.State, run.State, null, null);
		run.Metric(SagaMetric.Compensated, null);
		run.Outcome = "compensated";
		if (_onCompensated is not null)
		{
			run.Publish(_onCompensated(run.Data, run.End ?? new SagaEnd(SagaEndReason.StepFailed)));
		}
	}

	private static void SendCompensation(SagaRun<TData> run, StepModel<TData> step, int attempt)
	{
		run.Send(step.Compensation!(run.Data), step.Name);
		run.Record(SagaHistoryKind.StepCompensated, run.State, run.State, step.Name, attempt > 1 ? $"attempt {attempt}" : null);
		run.Metric(SagaMetric.StepCompensated, step.Name);
		run.Changed = true;
		if (step.CompensationConfirmation is null)
		{
			return;
		}

		Guid token = Guid.CreateVersion7();
		run.Active.Add(new SagaActiveStep(step.Name, SagaStepPhase.Compensating, attempt, token, run.Now));
		if (step.Timeout is { } timeout)
		{
			run.ArmTimeout(step.Name, token, timeout, isRetry: false);
		}
	}

	private void Complete(SagaRun<TData> run)
	{
		run.Status = SagaStatus.Completed;
		run.End = new SagaEnd(SagaEndReason.Completed);
		run.CompletedOn = run.Now;
		run.Active.Clear();
		run.Completed.Clear();
		run.Changed = true;
		run.Record(SagaHistoryKind.Completed, run.State, run.State, null, null);
		run.Metric(SagaMetric.Completed, null);
		run.Outcome = "completed";
		if (_onCompleted is not null)
		{
			run.Publish(_onCompleted(run.Data));
		}
	}

	private void FailSaga(SagaRun<TData> run, SagaEnd end)
	{
		run.Status = SagaStatus.Failed;
		run.End = end;
		run.Changed = true;
		run.Record(SagaHistoryKind.Failed, run.State, run.State, null, Join(end.Reason.ToString(), end.Detail));
		run.Metric(SagaMetric.Failed, null);
		run.Outcome = "failed";
		if (_onFailed is not null)
		{
			run.Publish(_onFailed(run.Data, end));
		}
	}

	// ---- Validation and diagram ------------------------------------------------------------------------------------------

	private static readonly FrozenSet<string> Reserved = new[] { CompensatingState, "Completed", "Compensated", "Failed" }.ToFrozenSet(StringComparer.Ordinal);

	private static void Validate(string name, Type sagaType, ISagaBuilderModel<TData> model)
	{
		void Fail(string message) => throw new SagaDefinitionException($"Saga '{name}' ({sagaType}): {message}");

		if (model.Starts.Count == 0)
		{
			Fail("it declares no start event (StartWith).");
		}

		if (model.Stages.Count == 0 && model.ExplicitStates.Count == 0)
		{
			Fail("it declares no step and no state.");
		}

		var names = new HashSet<string>(StringComparer.Ordinal);
		foreach (StageModel<TData> stage in model.Stages)
		{
			if (stage.IsParallel && !names.Add(stage.Name))
			{
				Fail($"the name '{stage.Name}' is used twice.");
			}

			if (stage.Steps.Count == 0)
			{
				Fail($"the parallel group '{stage.Name}' has no branch.");
			}

			var groupReplies = new HashSet<Type>();
			foreach (StepModel<TData> step in stage.Steps)
			{
				if (!names.Add(step.Name))
				{
					Fail($"the name '{step.Name}' is used twice.");
				}

				if (Reserved.Contains(step.Name) || Reserved.Contains(stage.Name))
				{
					Fail($"'{step.Name}' is a reserved state name.");
				}

				if (step.Successes.Count == 0)
				{
					Fail($"the step '{step.Name}' declares no success reply (On<TReply>).");
				}

				if (step.CompensationConfirmation is not null && step.Compensation is null)
				{
					Fail($"the step '{step.Name}' waits for a compensation confirmation but declares no compensation.");
				}

				if (stage.IsParallel && step.IsPivot)
				{
					Fail($"the step '{step.Name}' is a pivot inside the parallel group '{stage.Name}'.");
				}

				if (stage.IsParallel)
				{
					foreach (Type reply in step.Successes.Keys.Concat(step.Failures.Keys).Concat(step.Progress))
					{
						if (!groupReplies.Add(reply))
						{
							Fail($"the reply '{reply}' is awaited by two branches of the parallel group '{stage.Name}'.");
						}
					}
				}
			}
		}

		foreach (string state in model.ExplicitStates)
		{
			if (Reserved.Contains(state))
			{
				Fail($"'{state}' is a reserved state name.");
			}
		}

		bool Known(string state) => model.Stages.Exists(stage => stage.Name == state) || model.ExplicitStates.Contains(state);

		foreach (TransitionModel<TData> transition in model.Transitions)
		{
			if (transition.Kind == TransitionKind.To && !Known(transition.Target!))
			{
				Fail($"the transition from '{transition.State}' on '{transition.Event.Name}' goes to the unknown state '{transition.Target}'.");
			}
		}

		if (model.Initial is { } initial && !Known(initial))
		{
			Fail($"the initial state '{initial}' is not declared.");
		}
	}

	public override string ToMermaid()
	{
		var diagram = new StringBuilder("stateDiagram-v2").AppendLine();
		string initial = _initial;
		foreach (StartModel<TData> start in _starts.Values)
		{
			_ = diagram.AppendLine(CultureInfo.InvariantCulture, $"    [*] --> {Id(initial)} : {start.Event.Name}");
		}

		for (int index = 0; index < _stages.Count; index++)
		{
			StageModel<TData> stage = _stages[index];
			string next = index + 1 < _stages.Count ? Id(_stages[index + 1].Name) : "Completed";
			string replies = string.Join(", ", stage.Steps.SelectMany(step => step.Successes.Keys).Select(type => type.Name));
			_ = diagram.AppendLine(CultureInfo.InvariantCulture, $"    {Id(stage.Name)} --> {next} : {replies}");
			string failures = string.Join(", ", stage.Steps.SelectMany(step => step.Failures.Keys).Select(type => type.Name)
				.Concat(stage.Steps.Where(step => step.Timeout is not null).Select(_ => "timeout")).Distinct());
			if (failures.Length > 0)
			{
				bool pastPivot = _stages.Take(index).Any(previous => previous.Steps.Exists(step => step.IsPivot));
				_ = diagram.AppendLine(CultureInfo.InvariantCulture, $"    {Id(stage.Name)} --> {(pastPivot ? "Failed" : CompensatingState)} : {failures}");
			}
		}

		foreach (TransitionModel<TData> transition in _transitions)
		{
			string target = transition.Kind switch
			{
				TransitionKind.To => Id(transition.Target!),
				TransitionKind.Complete => "Completed",
				TransitionKind.Compensate => CompensatingState,
				_ => Id(transition.State),
			};
			_ = diagram.AppendLine(CultureInfo.InvariantCulture, $"    {Id(transition.State)} --> {target} : {transition.Event.Name}");
		}

		if (Deadline is not null || _stages.Exists(stage => stage.Steps.Exists(step => step.Compensation is not null)))
		{
			_ = diagram.AppendLine(CultureInfo.InvariantCulture, $"    {CompensatingState} --> Compensated");
		}

		_ = diagram.AppendLine("    Completed --> [*]").AppendLine("    Compensated --> [*]");
		return diagram.ToString();

		static string Id(string state) => state.Replace(' ', '_').Replace('-', '_').Replace('.', '_');
	}

	private interface ISagaBuilderModel<T>
		where T : class, new()
	{
		List<StageModel<T>> Stages { get; }
		List<string> ExplicitStates { get; }
		List<TransitionModel<T>> Transitions { get; }
		List<StartModel<T>> Starts { get; }
		Dictionary<Type, Func<object, string>> Correlations { get; }
		Dictionary<Type, Action<ISagaContext<T>, object>?> Observes { get; }
		TimeSpan? DeadlineValue { get; }
		string? Initial { get; }
		Func<T, IIntegrationEvent>? Completed { get; }
		Func<T, SagaEnd, IIntegrationEvent>? Compensated { get; }
		Func<T, SagaEnd, IIntegrationEvent>? Failed { get; }
		UnexpectedEventPolicy Unexpected { get; }
	}

	private sealed record BuilderModel(
		List<StageModel<TData>> Stages,
		List<string> ExplicitStates,
		List<TransitionModel<TData>> Transitions,
		List<StartModel<TData>> Starts,
		Dictionary<Type, Func<object, string>> Correlations,
		Dictionary<Type, Action<ISagaContext<TData>, object>?> Observes,
		TimeSpan? DeadlineValue,
		string? Initial,
		Func<TData, IIntegrationEvent>? Completed,
		Func<TData, SagaEnd, IIntegrationEvent>? Compensated,
		Func<TData, SagaEnd, IIntegrationEvent>? Failed,
		UnexpectedEventPolicy Unexpected) : ISagaBuilderModel<TData>;
}
