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

namespace System.Events.IntegrationEvents;

/// <summary>
/// Represents an outbox event that has failed, including its unique identifier and an associated error message.
/// </summary>
/// <param name="EventId">The unique identifier of the event that failed.</param>
/// <param name="Error">A message describing the error that caused the event to fail. Cannot be null.</param>
public readonly record struct FailedOutboxEvent(Guid EventId, string Error)
{
	/// <summary>
	/// Gets the claim the event was processed under. When set, only a row still holding that claim is updated: a worker
	/// whose lease expired cannot overwrite the row another worker now owns.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// Represents an event that indicates the completion of an outbox operation, identified by a unique event ID.
/// </summary>
/// <param name="EventId">The unique identifier for the completed outbox event.</param>
public readonly record struct CompletedOutboxEvent(Guid EventId)
{
	/// <summary>
	/// Gets the claim the event was processed under. When set, only a row still holding that claim is updated: a worker
	/// whose lease expired cannot overwrite the row another worker now owns.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// Represents an outbox event a consumer deferred (<see cref="InboxEventDeferredException"/>): it is delivered again later,
/// without counting the attempt until <see cref="SchedulerOptions.MaxDeferrals"/>.
/// </summary>
/// <param name="EventId">The deferred event.</param>
/// <param name="RetryAfter">When to deliver it again (UTC); <see langword="null"/> waits
/// <see cref="SchedulerOptions.EventRetryBaseDelay"/>.</param>
/// <param name="Reason">Why it was deferred, stored as the row's error.</param>
public readonly record struct DeferredOutboxEvent(Guid EventId, DateTime? RetryAfter, string Reason)
{
	/// <summary>
	/// Gets the claim the event was processed under; only a row still holding it is updated.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// Represents a batch of outbox events claimed by one worker.
/// </summary>
/// <param name="ClaimId">The claim id, carried to <see cref="IOutboxStore.CompleteAsync"/> and
/// <see cref="IOutboxStore.FailAsync"/>.</param>
/// <param name="Events">The claimed events as the relay delivers them (their stored JSON, name and version), in enqueue
/// order.</param>
public sealed record OutboxClaim(Guid ClaimId, IReadOnlyList<IntegrationEventEnvelope> Events)
{
	/// <summary>
	/// Gets the attempt count of each claimed event, this claim included.
	/// </summary>
	public IReadOnlyDictionary<Guid, int> AttemptCounts { get; init; } = new Dictionary<Guid, int>();

	/// <summary>
	/// Gets whether the claim returned fewer events than asked while claimable events remain, held by another worker's claim
	/// in progress or waiting behind an event of their key that one holds: the scheduler claims again at once instead of
	/// waiting for its next tick.
	/// </summary>
	public bool Contended { get; init; }
}

/// <summary>
/// An outbox event that failed the scheduler's attempt limit (<see cref="SchedulerOptions.MaxSchedulerRetries"/>) and is
/// no longer retried.
/// </summary>
/// <param name="EventId">The event's id.</param>
/// <param name="EventName">The event's stored name.</param>
/// <param name="PartitionKey">The event's partition key: a parked event holds its key back
/// (<see cref="SchedulerOptions.SkipParkedInOrdering"/>).</param>
/// <param name="AttemptCount">The attempts made.</param>
/// <param name="ErrorMessage">The last failure: the exception's type and message, then the first 4 000 characters of its
/// details.</param>
/// <param name="CreatedOn">When the event was enqueued (UTC).</param>
/// <param name="UpdatedOn">When it last failed (UTC).</param>
public sealed record ParkedOutboxEvent(
	Guid EventId,
	string EventName,
	string? PartitionKey,
	int AttemptCount,
	string? ErrorMessage,
	DateTime CreatedOn,
	DateTime? UpdatedOn);

/// <summary>
/// Defines a contract for an outbox store that manages the reliable enqueueing, retrieval, and state tracking of
/// integration events for eventual processing.
/// </summary>
/// <remarks>Implementations of this interface provide durable storage and coordination for integration events,
/// supporting patterns such as the transactional outbox. The interface enables asynchronous operations for enqueuing
/// events, retrieving them with visibility timeouts to prevent duplicate processing, and marking events as completed or
/// failed. This abstraction is intended for use in distributed systems to ensure reliable event delivery and processing
/// across service boundaries.</remarks>
public interface IOutboxStore
{
	/// <summary>
	/// Asynchronously enqueues one or more integration events for processing.
	/// </summary>
	/// <remarks>An event whose <see cref="IIntegrationEvent.NotBefore"/> is in the future is not claimed before that time
	/// (see <see cref="ClaimAsync"/>).</remarks>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the enqueue operation.</param>
	/// <param name="events">An array of integration events to enqueue. Cannot be null or contain null elements.</param>
	/// <returns>A task that represents the asynchronous enqueue operation.</returns>
	Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default);

	/// <summary>
	/// Marks the specified <see cref="IIntegrationEvent"/>s as completed asynchronously.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <param name="successes">An array of event identifiers to mark as completed. Cannot be null or empty.</param>
	/// <returns>A task that represents the asynchronous completion operation.</returns>
	Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default);

	/// <summary>
	/// Records the failures and schedules their retry.
	/// </summary>
	/// <param name="failures">The failed events. Must not be empty.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The ids of the events whose row was updated: a failure fenced by a claim the row no longer holds (another
	/// worker reclaimed it) updates nothing.</returns>
	Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reschedules deferred events at their <see cref="DeferredOutboxEvent.RetryAfter"/> (else after the retry delay of their
	/// deferral count, on the database's clock): the claim's attempt is taken back while the event was deferred fewer than
	/// <see cref="SchedulerOptions.MaxDeferrals"/> times, then each deferral counts.
	/// </summary>
	/// <param name="deferrals">The deferred events. Must not be empty.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The ids of the events whose deferral counted as an attempt: once one of them reaches
	/// <see cref="SchedulerOptions.MaxSchedulerRetries"/> attempts it is parked.</returns>
	/// <remarks>A store of your own that does not implement it records the deferrals as failures
	/// (<see cref="FailAsync"/>): each counts as an attempt.</remarks>
	Task<IReadOnlyCollection<Guid>> DeferAsync(IEnumerable<DeferredOutboxEvent> deferrals, CancellationToken cancellationToken = default) =>
		FailAsync(
			[.. deferrals.Select(static deferral => new FailedOutboxEvent(deferral.EventId, deferral.Reason) { ClaimId = deferral.ClaimId })],
			cancellationToken);

	/// <summary>
	/// Claims up to <paramref name="maxEvents"/> events for <paramref name="lease"/>, in enqueue order and on the database's
	/// clock: pending events whose <see cref="IIntegrationEvent.NotBefore"/> is reached, failed events whose retry is due, and
	/// events whose previous claim's lease expired. An event with a <see cref="IIntegrationEvent.PartitionKey"/> is claimed
	/// only when no earlier event of its key is unfinished (pending, failing, claimed or parked) outside this claim. Rows
	/// another worker's claim holds are skipped, not waited for. The claim counts as an attempt.
	/// </summary>
	/// <param name="maxEvents">The maximum number of events to claim. Must be greater than zero.</param>
	/// <param name="lease">How long the claimed events stay owned by the caller before another worker may reclaim them.</param>
	/// <param name="maxAttempts">The number of attempts after which an event is no longer claimed; <see langword="null"/>
	/// for no limit.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The claim: its id, the claimed events as envelopes and their attempt counts.</returns>
	Task<OutboxClaim> ClaimAsync(
		int maxEvents,
		TimeSpan lease,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Returns claimed events that were never attempted: they are pending again, their claim is cleared and the claim's
	/// attempt is taken back.
	/// </summary>
	/// <param name="claimId">The claim the events were claimed under; only rows still holding it are released.</param>
	/// <param name="eventIds">The events to release.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default);

	/// <summary>
	/// Counts the events that failed <paramref name="maxAttempts"/> times and are no longer retried.
	/// </summary>
	/// <param name="maxAttempts">The attempt limit the events are measured against.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of parked events.</returns>
	Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default);

	/// <summary>
	/// Counts the events waiting for delivery: pending, failed and due for a retry, or held by a claim, and not parked
	/// against <paramref name="maxAttempts"/>. The relay reads it for the <c>xpandables.events.outbox.rows</c> gauge, only
	/// while something observes the gauge.
	/// </summary>
	/// <param name="maxAttempts">The attempt limit; an event at or over it is parked, not pending, unless a claim holds it.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of events waiting for delivery.</returns>
	Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default);

	/// <summary>
	/// Lists the parked events (<see cref="SchedulerOptions.MaxSchedulerRetries"/> attempts reached), in enqueue order.
	/// </summary>
	/// <param name="skip">The parked events to skip.</param>
	/// <param name="take">The most events to return. Must be greater than zero.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The parked events.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<IReadOnlyList<ParkedOutboxEvent>> ListParkedAsync(int skip, int take, CancellationToken cancellationToken = default) =>
		Task.FromException<IReadOnlyList<ParkedOutboxEvent>>(new NotSupportedException($"{GetType().Name} does not list parked events."));

	/// <summary>
	/// Requeues a parked event: pending again, its attempts, deferrals, error and due time reset. An event held under a
	/// live lease is not parked and is not requeued.
	/// </summary>
	/// <param name="eventId">The parked event.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns><see langword="true"/> when the event was parked and is requeued.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<bool> RequeueAsync(Guid eventId, CancellationToken cancellationToken = default) =>
		Task.FromException<bool>(new NotSupportedException($"{GetType().Name} does not requeue parked events."));

	/// <summary>
	/// Requeues every parked event (see <see cref="RequeueAsync"/>).
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of events requeued.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<int> RequeueAllParkedAsync(CancellationToken cancellationToken = default) =>
		Task.FromException<int>(new NotSupportedException($"{GetType().Name} does not requeue parked events."));

	/// <summary>
	/// Deletes the parked events that last failed before <paramref name="olderThan"/>; they are never delivered.
	/// </summary>
	/// <param name="olderThan">The cutoff.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of events deleted.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<int> PurgeParkedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default) =>
		Task.FromException<int>(new NotSupportedException($"{GetType().Name} does not purge parked events."));

	/// <summary>
	/// Gets the earliest time a pending event waiting for its <see cref="IIntegrationEvent.NotBefore"/> becomes claimable:
	/// the scheduler runs then instead of at its next tick.
	/// </summary>
	/// <param name="maxAttempts">The attempt limit of the claims; <see langword="null"/> for no limit.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The time, or <see langword="null"/> when no event waits; a store that does not tell returns
	/// <see langword="null"/>, and its scheduled events are claimed at the scheduler's ticks.</returns>
	Task<DateTimeOffset?> GetNextDueOnAsync(int? maxAttempts = null, CancellationToken cancellationToken = default) =>
		Task.FromResult<DateTimeOffset?>(null);

	/// <summary>
	/// Gets the time since which the oldest deliverable pending event waits: its due time
	/// (<see cref="IIntegrationEvent.NotBefore"/> or retry time), else its enqueue time.
	/// </summary>
	/// <param name="maxAttempts">The attempt limit: a parked event is not counted.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The time, or <see langword="null"/> when no event waits, or when the store does not tell.</returns>
	Task<DateTimeOffset?> GetOldestPendingDueOnAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
		Task.FromResult<DateTimeOffset?>(null);

}
