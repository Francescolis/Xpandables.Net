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
/// Represents a batch of outbox events claimed by one worker.
/// </summary>
/// <param name="ClaimId">The claim id, carried to <see cref="IOutboxStore.CompleteAsync"/> and
/// <see cref="IOutboxStore.FailAsync"/>; <see cref="Guid.Empty"/> when the store does not fence by claim.</param>
/// <param name="Events">The claimed events, in enqueue order.</param>
public sealed record OutboxClaim(Guid ClaimId, IReadOnlyList<IIntegrationEvent> Events)
{
	/// <summary>
	/// Gets the attempt count of each claimed event, this claim included; empty when the store does not report it.
	/// </summary>
	public IReadOnlyDictionary<Guid, int> AttemptCounts { get; init; } = new Dictionary<Guid, int>();
}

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
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the enqueue operation.</param>
	/// <param name="events">An array of integration events to enqueue. Cannot be null or contain null elements.</param>
	/// <returns>A task that represents the asynchronous enqueue operation.</returns>
	Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously removes and returns up to a specified number of integration events from the queue, making them
	/// temporarily invisible to other consumers.
	/// </summary>
	/// <remarks>If the operation is cancelled via the provided cancellation token, the returned task is
	/// canceled. The visibility timeout ensures that dequeued events are not processed by other consumers for the
	/// specified duration, after which they may become available again if not acknowledged.</remarks>
	/// <param name="maxEvents">The maximum number of events to dequeue in a single operation. Must be greater than zero. The default is 10.</param>
	/// <param name="visibilityTimeout">An optional duration specifying how long the dequeued events remain invisible to other consumers. If not
	/// specified, a default timeout is used.</param>
	/// <param name="maxAttempts">The number of delivery attempts after which an event is no longer dequeued. Events that
	/// reach this bound stay in their failed state for inspection rather than being retried forever. Pass
	/// <see langword="null"/> for unbounded retries.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the dequeue operation.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains a read-only list of integration
	/// events that were dequeued. The list will be empty if no events are available.</returns>
	Task<IReadOnlyList<IIntegrationEvent>> DequeueAsync(
		int maxEvents = 10,
		TimeSpan? visibilityTimeout = default,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Marks the specified <see cref="IIntegrationEvent"/>s as completed asynchronously.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <param name="successes">An array of event identifiers to mark as completed. Cannot be null or empty.</param>
	/// <returns>A task that represents the asynchronous completion operation.</returns>
	Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default);

	/// <summary>
	/// Marks the specified <see cref="IIntegrationEvent"/> id as failure with the error message.
	/// </summary>
	/// <param name="failures">A read-only span containing the failed events to be recorded. The span must not be empty.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	Task FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default);

	/// <summary>
	/// Claims up to <paramref name="maxEvents"/> events for <paramref name="lease"/>: pending events, failed events whose
	/// retry is due, and events whose previous claim's lease expired. The claim counts as an attempt.
	/// </summary>
	/// <remarks>The default implementation calls <see cref="DequeueAsync"/> and returns <see cref="Guid.Empty"/> as the
	/// claim id (no fencing).</remarks>
	/// <param name="maxEvents">The maximum number of events to claim. Must be greater than zero.</param>
	/// <param name="lease">How long the claimed events stay owned by the caller before another worker may reclaim them.</param>
	/// <param name="maxAttempts">The number of attempts after which an event is no longer claimed; <see langword="null"/>
	/// for no limit.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The claim: its id, the claimed events and their attempt counts.</returns>
	Task<OutboxClaim> ClaimAsync(
		int maxEvents,
		TimeSpan lease,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default) =>
		ClaimByDequeueAsync(maxEvents, lease, maxAttempts, cancellationToken);

	/// <summary>
	/// Returns claimed events that were never attempted: they are pending again, their claim is cleared and the claim's
	/// attempt is taken back.
	/// </summary>
	/// <remarks>The default implementation does nothing: the events are reclaimed when their lease expires.</remarks>
	/// <param name="claimId">The claim the events were claimed under; only rows still holding it are released.</param>
	/// <param name="eventIds">The events to release.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

	/// <summary>
	/// Counts the events that failed <paramref name="maxAttempts"/> times and are no longer retried.
	/// </summary>
	/// <remarks>The default implementation returns <see langword="null"/>.</remarks>
	/// <param name="maxAttempts">The attempt limit the events are measured against.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of parked events, or <see langword="null"/> when the store cannot tell.</returns>
	Task<long?> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
		Task.FromResult<long?>(null);

	private async Task<OutboxClaim> ClaimByDequeueAsync(
		int maxEvents,
		TimeSpan lease,
		int? maxAttempts,
		CancellationToken cancellationToken) =>
		new(Guid.Empty, await DequeueAsync(maxEvents, lease, maxAttempts, cancellationToken).ConfigureAwait(false));
}
