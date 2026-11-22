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

namespace System.Sagas;

/// <summary>The compiled, immutable model of a saga, built once from its <see cref="Saga{TData}"/> class.</summary>
public interface ISagaDefinition
{
	/// <summary>Gets the saga's name (<see cref="SagaNameAttribute.Name"/>).</summary>
	string Name { get; }

	/// <summary>Gets the definition's version (<see cref="SagaNameAttribute.Version"/>).</summary>
	int Version { get; }

	/// <summary>Gets the saga's class.</summary>
	Type SagaType { get; }

	/// <summary>Gets the saga's data type.</summary>
	Type DataType { get; }

	/// <summary>Gets the states, in declaration order (the states of the steps and groups first).</summary>
	IReadOnlyList<string> States { get; }

	/// <summary>Gets the steps, in declaration order.</summary>
	IReadOnlyList<string> Steps { get; }

	/// <summary>Gets the events the saga handles (start events, replies, transitions, observed events).</summary>
	IReadOnlyCollection<Type> HandledEvents { get; }

	/// <summary>Gets the saga's deadline from its start, when it has one.</summary>
	TimeSpan? Deadline { get; }

	/// <summary>Returns the saga's state machine as a Mermaid state diagram.</summary>
	/// <returns>The diagram's source.</returns>
	string ToMermaid();
}

/// <summary>Every saga definition of the process.</summary>
public interface ISagaRegistry
{
	/// <summary>Gets the definitions.</summary>
	IReadOnlyCollection<ISagaDefinition> Definitions { get; }

	/// <summary>Returns the definition of a saga class.</summary>
	/// <param name="sagaType">The saga's class.</param>
	/// <returns>The definition.</returns>
	/// <exception cref="InvalidOperationException">The saga is not registered.</exception>
	ISagaDefinition Get(Type sagaType);

	/// <summary>Tries to find the definition of a saga by its name and version.</summary>
	/// <param name="name">The saga's name.</param>
	/// <param name="version">The definition's version.</param>
	/// <param name="definition">The definition, when found.</param>
	/// <returns><see langword="true"/> when found.</returns>
	bool TryGet(string name, int version, [Diagnostics.CodeAnalysis.NotNullWhen(true)] out ISagaDefinition? definition);
}

/// <summary>Applies integration events to the saga instances they concern, in the ambient events unit of work.</summary>
public interface ISagaEngine
{
	/// <summary>Applies an event handled by a saga: correlates it, decides, persists the instance, its history and the
	/// outgoing messages in the current transaction.</summary>
	/// <typeparam name="TEvent">The event's contract, as registered by the saga.</typeparam>
	/// <param name="sagaType">The saga's class.</param>
	/// <param name="event">The event.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task that completes when the change is written (not committed).</returns>
	Task HandleAsync<TEvent>(Type sagaType, TEvent @event, CancellationToken cancellationToken = default)
		where TEvent : class, IIntegrationEvent;

	/// <summary>Applies a message addressed to one instance (timeout, deadline, cancellation, retry).</summary>
	/// <param name="message">The message.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task that completes when the change is written (not committed).</returns>
	Task HandleAsync(ISagaMessage message, CancellationToken cancellationToken = default);
}

/// <summary>A correlation key of an instance: a business key, or the id of a command it sent.</summary>
/// <param name="Key">The key (at most 200 characters).</param>
/// <param name="Step">The step whose command the key identifies; <see langword="null"/> for a business key.</param>
public sealed record SagaCorrelationKey(string Key, string? Step = null);

/// <summary>An instance found by one of its correlation keys.</summary>
/// <param name="Instance">The instance.</param>
/// <param name="Step">The step of the key (a command's causation key), else <see langword="null"/>.</param>
public sealed record SagaLookup(SagaInstance Instance, string? Step);

/// <summary>A write of an instance: its new state, the keys it adds and the history of the change.</summary>
public sealed record SagaWrite
{
	/// <summary>Gets the instance's new state (its <see cref="SagaInstance.Version"/> is the new version).</summary>
	public required SagaInstance Instance { get; init; }

	/// <summary>Gets the version the update expects in the store (ignored by an insert).</summary>
	public long ExpectedVersion { get; init; }

	/// <summary>Gets the correlation keys to add.</summary>
	public IReadOnlyList<SagaCorrelationKey> NewKeys { get; init; } = [];

	/// <summary>Gets the history records of the change.</summary>
	public IReadOnlyList<SagaHistoryRecord> History { get; init; } = [];
}

/// <summary>The number of running (not terminal) instances of one definition version.</summary>
/// <param name="Name">The saga's name.</param>
/// <param name="Version">The definition's version.</param>
/// <param name="Count">The instances.</param>
public sealed record SagaVersionCount(string Name, int Version, long Count);

/// <summary>
/// Persists saga instances, their correlation keys and their history. Every write joins the transaction of the events
/// unit of work (<c>EventStoreServiceKeys.UnitOfWork</c>), with the outbox and the inbox.
/// </summary>
public interface ISagaStore
{
	/// <summary>Finds an instance by one of its correlation keys.</summary>
	/// <param name="sagaName">The saga's name.</param>
	/// <param name="correlationKey">The key.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The instance and the key's step, or <see langword="null"/>.</returns>
	Task<SagaLookup?> FindAsync(string sagaName, string correlationKey, CancellationToken cancellationToken = default);

	/// <summary>Reads an instance by its id.</summary>
	/// <param name="sagaId">The id.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The instance, or <see langword="null"/>.</returns>
	Task<SagaInstance?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default);

	/// <summary>Inserts a new instance, its keys and its history.</summary>
	/// <param name="write">The write.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task.</returns>
	/// <exception cref="SagaConcurrencyException">One of the keys belongs to another instance (a concurrent start).</exception>
	Task InsertAsync(SagaWrite write, CancellationToken cancellationToken = default);

	/// <summary>Updates an instance whose stored version is <see cref="SagaWrite.ExpectedVersion"/>, adds its keys and history.</summary>
	/// <param name="write">The write.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task.</returns>
	/// <exception cref="SagaConcurrencyException">The stored version is another one.</exception>
	Task UpdateAsync(SagaWrite write, CancellationToken cancellationToken = default);

	/// <summary>Appends history records without changing the instance (a message ignored).</summary>
	/// <param name="version">The instance's current version.</param>
	/// <param name="records">The records.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task.</returns>
	Task AppendHistoryAsync(long version, IReadOnlyList<SagaHistoryRecord> records, CancellationToken cancellationToken = default);

	/// <summary>Queries instances, newest first.</summary>
	/// <param name="query">The query.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A page of instances.</returns>
	IAsyncPagedEnumerable<SagaInstance> QueryAsync(SagaQuery query, CancellationToken cancellationToken = default);

	/// <summary>Reads the history of an instance, oldest first.</summary>
	/// <param name="sagaId">The id.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The records.</returns>
	Task<IReadOnlyList<SagaHistoryRecord>> ReadHistoryAsync(Guid sagaId, CancellationToken cancellationToken = default);

	/// <summary>Counts the instances by status.</summary>
	/// <param name="sagaName">The saga's name, or <see langword="null"/> for every saga.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The counts (a status without instance is absent).</returns>
	Task<IReadOnlyDictionary<SagaStatus, long>> CountByStatusAsync(string? sagaName, CancellationToken cancellationToken = default);

	/// <summary>Counts the running or compensating instances whose deadline elapsed before <paramref name="before"/>.</summary>
	/// <param name="before">The bound.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The count.</returns>
	Task<long> CountOverdueAsync(DateTimeOffset before, CancellationToken cancellationToken = default);

	/// <summary>Counts the instances not terminal, by saga and definition version.</summary>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The counts.</returns>
	Task<IReadOnlyList<SagaVersionCount>> CountActiveByVersionAsync(CancellationToken cancellationToken = default);

	/// <summary>Deletes at most <paramref name="batchSize"/> terminal instances completed before <paramref name="before"/>,
	/// with their keys and history.</summary>
	/// <param name="before">The bound.</param>
	/// <param name="batchSize">The most instances to delete.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The instances deleted.</returns>
	Task<int> PurgeAsync(DateTimeOffset before, int batchSize, CancellationToken cancellationToken = default);

	/// <summary>Deletes at most <paramref name="batchSize"/> history records written before <paramref name="before"/>, the
	/// creation records kept (the history horizon of long-lived sagas).</summary>
	/// <param name="before">The bound.</param>
	/// <param name="batchSize">The most records to delete.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The records deleted.</returns>
	Task<int> PruneHistoryAsync(DateTimeOffset before, int batchSize, CancellationToken cancellationToken = default);
}

/// <summary>The context of a business failure, for <see cref="ISagaFailurePolicy"/>.</summary>
public sealed record SagaFailureContext
{
	/// <summary>Gets the saga's name.</summary>
	public required string SagaName { get; init; }

	/// <summary>Gets the step.</summary>
	public required string Step { get; init; }

	/// <summary>Gets the failure (a timeout is a transient failure).</summary>
	public required SagaFailure Failure { get; init; }

	/// <summary>Gets the attempt that failed, from 1.</summary>
	public required int Attempt { get; init; }

	/// <summary>Gets the step's retry policy.</summary>
	public required SagaRetryPolicy RetryPolicy { get; init; }

	/// <summary>Gets whether the step is <see cref="ISagaStepBuilder{TData}.Retriable"/>.</summary>
	public bool IsRetriable { get; init; }

	/// <summary>Gets whether the failure is the step's compensation's.</summary>
	public bool IsCompensation { get; init; }

	/// <summary>Gets whether the saga is past its pivot.</summary>
	public bool PastPivot { get; init; }
}

/// <summary>What a business failure leads to.</summary>
public enum SagaFailureAction
{
	/// <summary>The step (or its compensation) is sent again after <see cref="SagaFailureDecision.RetryAfter"/>.</summary>
	Retry,

	/// <summary>The saga compensates its completed steps.</summary>
	Compensate,

	/// <summary>The saga goes <see cref="SagaStatus.Failed"/>, for an operator.</summary>
	Fail,
}

/// <summary>The decision of <see cref="ISagaFailurePolicy"/>.</summary>
/// <param name="Action">The action.</param>
/// <param name="RetryAfter">The delay before the retry (<see cref="SagaFailureAction.Retry"/>).</param>
public sealed record SagaFailureDecision(SagaFailureAction Action, TimeSpan RetryAfter = default);

/// <summary>Decides what a business failure of a step leads to.</summary>
public interface ISagaFailurePolicy
{
	/// <summary>Decides.</summary>
	/// <param name="context">The failure.</param>
	/// <returns>The decision.</returns>
	SagaFailureDecision Decide(SagaFailureContext context);
}

/// <summary>Receives the audit records of committed changes (after the commit), to forward them elsewhere.</summary>
/// <remarks>A sink that fails is logged and does not affect the saga; the history table remains the source of truth.</remarks>
public interface ISagaAuditSink
{
	/// <summary>Writes the records of one committed change.</summary>
	/// <param name="records">The records.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>A task.</returns>
	ValueTask WriteAsync(IReadOnlyList<SagaHistoryRecord> records, CancellationToken cancellationToken = default);
}

/// <summary>Reads the audit trail of saga instances.</summary>
public interface ISagaAuditStore
{
	/// <summary>Reads the history of an instance, oldest first.</summary>
	/// <param name="sagaId">The instance's id.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The records.</returns>
	Task<IReadOnlyList<SagaHistoryRecord>> ReadAsync(Guid sagaId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Operations on saga instances. Cancel and retry are messages to the saga, through the outbox: they are serialized
/// with the messages in flight by the instance's version, instead of racing them.
/// </summary>
public interface ISagaManager
{
	/// <summary>Asks a saga to cancel: it compensates (refused past its pivot).</summary>
	/// <param name="sagaId">The instance's id.</param>
	/// <param name="reason">The reason.</param>
	/// <param name="requestedBy">Who asks (recorded in the history).</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns><see langword="false"/> when no such instance exists.</returns>
	Task<bool> CancelAsync(Guid sagaId, string reason, string? requestedBy = null, CancellationToken cancellationToken = default);

	/// <summary>Asks a failed saga to resume: its active steps or compensations are sent again.</summary>
	/// <param name="sagaId">The instance's id.</param>
	/// <param name="requestedBy">Who asks (recorded in the history).</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns><see langword="false"/> when no such instance exists.</returns>
	Task<bool> RetryAsync(Guid sagaId, string? requestedBy = null, CancellationToken cancellationToken = default);

	/// <summary>Reads an instance.</summary>
	/// <param name="sagaId">The instance's id.</param>
	/// <param name="cancellationToken">A cancellation token.</param>
	/// <returns>The instance, or <see langword="null"/>.</returns>
	Task<SagaInstance?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default);
}

/// <summary>The default failure policy: transient failures and timeouts (every failure of a retriable step) are retried
/// while the step's policy allows, with <see cref="SchedulerBackoff"/>; then a compensation or a failure past the pivot
/// fails the saga, and anything else compensates it.</summary>
public sealed class SagaFailurePolicy : ISagaFailurePolicy
{
	/// <inheritdoc/>
	public SagaFailureDecision Decide(SagaFailureContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		SagaRetryPolicy policy = context.RetryPolicy;
		if ((context.Failure.IsTransient || context.IsRetriable || context.IsCompensation) && context.Attempt < policy.MaxAttempts)
		{
			TimeSpan delay = SchedulerBackoff.GetRetryDelay(context.Attempt, policy.BaseDelay, policy.MaxDelay);
			return new SagaFailureDecision(SagaFailureAction.Retry, policy.Jitter ? SchedulerBackoff.Jitter(delay) : delay);
		}

		return context.IsCompensation || context.PastPivot || context.IsRetriable
			? new SagaFailureDecision(SagaFailureAction.Fail)
			: new SagaFailureDecision(SagaFailureAction.Compensate);
	}
}
