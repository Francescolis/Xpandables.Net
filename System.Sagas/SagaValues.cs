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
using System.Collections.Immutable;

namespace System.Sagas;

/// <summary>The lifecycle status of a saga instance.</summary>
public enum SagaStatus
{
	/// <summary>The saga runs its steps or waits for their replies.</summary>
	Running,

	/// <summary>The saga undoes its completed steps, in reverse order.</summary>
	Compensating,

	/// <summary>The saga completed its last step (terminal).</summary>
	Completed,

	/// <summary>Every completed step was compensated (terminal).</summary>
	Compensated,

	/// <summary>The saga needs an operator: a failure after the pivot, or a compensation that exhausted its retries.
	/// Not terminal: <see cref="ISagaManager.RetryAsync"/> resumes it.</summary>
	Failed,
}

/// <summary>Why a saga ended, or why it started compensating.</summary>
public enum SagaEndReason
{
	/// <summary>The saga completed.</summary>
	Completed,

	/// <summary>A step failed and had no retry left.</summary>
	StepFailed,

	/// <summary>A step timed out and had no retry left.</summary>
	TimedOut,

	/// <summary>The saga's deadline elapsed.</summary>
	DeadlineExceeded,

	/// <summary>An operator or the application cancelled the saga.</summary>
	Cancelled,

	/// <summary>A compensation exhausted its retries.</summary>
	CompensationFailed,

	/// <summary>An event the saga does not expect arrived, under <see cref="UnexpectedEventPolicy.Fail"/>.</summary>
	UnexpectedEvent,
}

/// <summary>Whether an active step runs its command or its compensation.</summary>
public enum SagaStepPhase
{
	/// <summary>The step's command was sent; its reply is awaited.</summary>
	Executing,

	/// <summary>The step's compensation was sent; its confirmation is awaited.</summary>
	Compensating,
}

/// <summary>What the engine does with an event the saga does not expect in its current state.</summary>
public enum UnexpectedEventPolicy
{
	/// <summary>Records it in the history and completes its inbox receipt (the default).</summary>
	Ignore,

	/// <summary>Throws <see cref="SagaEventDeferredException"/>: the inbox retries the event later, when the state that
	/// expects it may have been reached.</summary>
	Defer,

	/// <summary>The saga goes <see cref="SagaStatus.Failed"/>.</summary>
	Fail,
}

/// <summary>The kinds of saga audit records.</summary>
public enum SagaHistoryKind
{
	/// <summary>An instance was created by a start event.</summary>
	Created,

	/// <summary>The instance entered its first state.</summary>
	Started,

	/// <summary>A step's command was sent.</summary>
	StepStarted,

	/// <summary>A step's success reply was applied.</summary>
	StepCompleted,

	/// <summary>A step failed (failure reply, or timeout with no retry left).</summary>
	StepFailed,

	/// <summary>A step's retry was scheduled.</summary>
	StepRetried,

	/// <summary>A step's timeout elapsed.</summary>
	StepTimedOut,

	/// <summary>The saga entered <see cref="SagaStatus.Compensating"/>.</summary>
	CompensationStarted,

	/// <summary>A step's compensation was sent.</summary>
	StepCompensated,

	/// <summary>A step's compensation was confirmed.</summary>
	CompensationConfirmed,

	/// <summary>The saga is <see cref="SagaStatus.Compensated"/>.</summary>
	Compensated,

	/// <summary>The saga is <see cref="SagaStatus.Completed"/>.</summary>
	Completed,

	/// <summary>A cancellation was applied.</summary>
	Cancelled,

	/// <summary>A cancellation was refused: the saga is past its pivot.</summary>
	CancellationRefused,

	/// <summary>The saga's deadline elapsed.</summary>
	DeadlineExceeded,

	/// <summary>The saga is <see cref="SagaStatus.Failed"/>.</summary>
	Failed,

	/// <summary>An operator resumed a failed saga.</summary>
	Retried,

	/// <summary>A declared transition was applied.</summary>
	Transitioned,

	/// <summary>An observed event was applied.</summary>
	Observed,

	/// <summary>A message was ignored: unexpected, late, or for a terminal instance.</summary>
	MessageIgnored,

	/// <summary>A late success reply of an abandoned step: its compensation was sent again.</summary>
	LateReplyCompensated,
}

/// <summary>A business failure of a step.</summary>
/// <param name="Reason">The reason, recorded in the history.</param>
/// <param name="IsTransient">Whether the step may succeed if retried.</param>
public sealed record SagaFailure(string Reason, bool IsTransient = false);

/// <summary>How a saga ended, or why it compensates.</summary>
/// <param name="Reason">The reason.</param>
/// <param name="Detail">A detail (the failure's reason, the operator's text).</param>
public sealed record SagaEnd(SagaEndReason Reason, string? Detail = null);

/// <summary>The retry policy of a step: attempts and the delay between them, computed by
/// <see cref="Events.IntegrationEvents.SchedulerBackoff.GetRetryDelay"/>.</summary>
/// <param name="MaxAttempts">The attempts, the first included (1: no retry).</param>
/// <param name="BaseDelay">The delay before the second attempt, doubled for each later one.</param>
/// <param name="MaxDelay">The longest delay.</param>
/// <param name="Jitter">Whether the delay is spread over ±20 %.</param>
public sealed record SagaRetryPolicy(int MaxAttempts, TimeSpan BaseDelay, TimeSpan MaxDelay, bool Jitter = true)
{
	/// <summary>Gets the policy without retry.</summary>
	public static SagaRetryPolicy None { get; } = new(1, TimeSpan.Zero, TimeSpan.Zero, Jitter: false);

	/// <summary>Gets a policy that retries until the step succeeds: one minute, doubled up to one hour.</summary>
	public static SagaRetryPolicy Unbounded { get; } = new(int.MaxValue, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
}

/// <summary>A step awaiting a reply.</summary>
/// <param name="Step">The step's name.</param>
/// <param name="Phase">Whether its command or its compensation is awaited.</param>
/// <param name="Attempt">The attempt in progress, from 1.</param>
/// <param name="TimeoutToken">The token of its armed timeout (or retry): a timeout carrying another token is stale.</param>
/// <param name="StartedOn">When the step (or its compensation) was first sent (UTC).</param>
public sealed record SagaActiveStep(string Step, SagaStepPhase Phase, int Attempt, Guid TimeoutToken, DateTimeOffset StartedOn);

/// <summary>The persisted state of a saga instance.</summary>
public sealed record SagaInstance
{
	/// <summary>Gets the instance's id (a version 7 GUID).</summary>
	public required Guid Id { get; init; }

	/// <summary>Gets the saga's name (<see cref="SagaNameAttribute.Name"/>).</summary>
	public required string Name { get; init; }

	/// <summary>Gets the version of the definition the instance runs on (<see cref="SagaNameAttribute.Version"/>).</summary>
	public required int DefinitionVersion { get; init; }

	/// <summary>Gets the correlation id of the flow that started the saga (tracing, logs).</summary>
	public required string CorrelationId { get; init; }

	/// <summary>Gets the status.</summary>
	public required SagaStatus Status { get; init; }

	/// <summary>Gets the current state's name.</summary>
	public required string CurrentState { get; init; }

	/// <summary>Gets the steps awaiting a reply (several in a parallel group).</summary>
	public IReadOnlyList<SagaActiveStep> ActiveSteps { get; init; } = [];

	/// <summary>Gets the completed steps still to compensate on failure, oldest first (the compensation stack).</summary>
	public IReadOnlyList<string> CompletedSteps { get; init; } = [];

	/// <summary>Gets whether the pivot step completed: the saga can only go forward.</summary>
	public bool PastPivot { get; init; }

	/// <summary>Gets the saga's data, as JSON.</summary>
	public required string Data { get; init; }

	/// <summary>Gets the version, incremented by each update (optimistic concurrency).</summary>
	public required long Version { get; init; }

	/// <summary>Gets when the instance was created (UTC).</summary>
	public required DateTimeOffset CreatedOn { get; init; }

	/// <summary>Gets when the instance was last changed (UTC).</summary>
	public required DateTimeOffset ModifiedOn { get; init; }

	/// <summary>Gets when the instance reached a terminal status (UTC).</summary>
	public DateTimeOffset? CompletedOn { get; init; }

	/// <summary>Gets when the saga's deadline elapses (UTC), when it has one.</summary>
	public DateTimeOffset? DeadlineOn { get; init; }

	/// <summary>Gets how the saga ended, or why it compensates or failed.</summary>
	public SagaEnd? End { get; init; }

	/// <summary>Gets the application's metadata (<see cref="ISagaContext{TData}.SetMetadata"/>).</summary>
	public IReadOnlyDictionary<string, string?> Metadata { get; init; } = ImmutableDictionary<string, string?>.Empty;

	/// <summary>Gets whether the status is terminal (<see cref="SagaStatus.Completed"/> or
	/// <see cref="SagaStatus.Compensated"/>).</summary>
	public bool IsTerminal => Status is SagaStatus.Completed or SagaStatus.Compensated;
}

/// <summary>An audit record of a saga instance, written in the transaction of the change it describes.</summary>
public sealed record SagaHistoryRecord
{
	/// <summary>Gets the instance's id.</summary>
	public required Guid SagaId { get; init; }

	/// <summary>Gets the saga's name.</summary>
	public required string SagaName { get; init; }

	/// <summary>Gets the kind of record.</summary>
	public required SagaHistoryKind Kind { get; init; }

	/// <summary>Gets the state before the change.</summary>
	public string? FromState { get; init; }

	/// <summary>Gets the state after the change.</summary>
	public string? ToState { get; init; }

	/// <summary>Gets the step concerned.</summary>
	public string? Step { get; init; }

	/// <summary>Gets the id of the message that caused the change.</summary>
	public Guid? EventId { get; init; }

	/// <summary>Gets the CLR name of the message that caused the change.</summary>
	public string? EventName { get; init; }

	/// <summary>Gets the correlation id of the message that caused the change.</summary>
	public string? CorrelationId { get; init; }

	/// <summary>Gets a detail (a reason, an operator, the id of a message sent).</summary>
	public string? Detail { get; init; }

	/// <summary>Gets when the change happened (UTC).</summary>
	public required DateTimeOffset OccurredOn { get; init; }
}

/// <summary>A query on saga instances (monitoring, operations).</summary>
public sealed record SagaQuery
{
	/// <summary>Gets the saga's name, or <see langword="null"/> for every saga.</summary>
	public string? Name { get; init; }

	/// <summary>Gets the status, or <see langword="null"/> for every status.</summary>
	public SagaStatus? Status { get; init; }

	/// <summary>Gets an upper bound of <see cref="SagaInstance.DeadlineOn"/>: the instances whose deadline elapses before it.</summary>
	public DateTimeOffset? DeadlineBefore { get; init; }

	/// <summary>Gets the instances to skip (in creation order, newest first).</summary>
	public int Skip { get; init; }

	/// <summary>Gets the most instances to return (1 to 1000).</summary>
	public int Take { get; init; } = 100;
}
