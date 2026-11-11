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
/// Represents an event that failed to be processed in the inbox, including its identifier, the consumer that attempted
/// processing, and the associated error message.
/// </summary>
/// <param name="EventId">The unique identifier of the event that failed.</param>
/// <param name="Consumer">The name of the consumer that attempted to process the event.</param>
/// <param name="Error">A description of the error that occurred during event processing.</param>
public readonly record struct FailedInboxEvent(Guid EventId, string Consumer, string Error)
{
	/// <summary>
	/// Gets the claim the event was received under (<see cref="InboxReceiveResult.ClaimId"/>). When set, only a row still
	/// holding that claim is updated: a receiver whose lease expired cannot overwrite the row another receiver now owns.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// Represents an event indicating that an inbox operation has been completed by a specific consumer.
/// </summary>
/// <param name="EventId">The unique identifier for the completed event.</param>
/// <param name="Consumer">The name of the consumer that completed the inbox event. Cannot be null.</param>
public readonly record struct CompletedInboxEvent(Guid EventId, string Consumer)
{
	/// <summary>
	/// Gets the claim the event was received under (<see cref="InboxReceiveResult.ClaimId"/>). When set, only a row still
	/// holding that claim is updated: a receiver whose lease expired cannot overwrite the row another receiver now owns.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// Represents an inbox event whose receipt is given back without processing it, because its consumer was cancelled.
/// </summary>
/// <param name="EventId">The unique identifier of the released event.</param>
/// <param name="Consumer">The name of the consumer that received it.</param>
/// <param name="ClaimId">The claim it was received under (<see cref="InboxReceiveResult.ClaimId"/>): only a row still
/// holding that claim is released; <see cref="Guid.Empty"/> releases nothing.</param>
public readonly record struct ReleasedInboxEvent(Guid EventId, string Consumer, Guid ClaimId);

/// <summary>
/// Represents the result of an inbox event, including its unique identifier and current processing state.
/// </summary>
/// <param name="EventId">The unique identifier of the event associated with this status.</param>
/// <param name="Status">The current processing status of the event.</param>
public readonly record struct InboxReceiveResult(Guid EventId, EventStatus Status)
{
	/// <summary>
	/// Gets when the event can be received again (UTC, on the database's clock): the lease expiry for <see cref="EventStatus.PROCESSING"/>, the retry
	/// time for <see cref="EventStatus.ONERROR"/>; <see langword="null"/> otherwise or when unknown.
	/// </summary>
	public DateTime? RetryAfter { get; init; }

	/// <summary>
	/// Gets the claim of an <see cref="EventStatus.ACCEPTED"/> event: pass it to <see cref="CompletedInboxEvent.ClaimId"/>
	/// or <see cref="FailedInboxEvent.ClaimId"/>. <see langword="null"/> for other statuses.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// An inbox receipt suspended after <see cref="InboxOptions.MaxAttempts"/> failed attempts of its consumer.
/// </summary>
/// <param name="EventId">The event's id.</param>
/// <param name="Consumer">The consumer the event is suspended for.</param>
/// <param name="EventName">The event's stored name.</param>
/// <param name="AttemptCount">The attempts made.</param>
/// <param name="ErrorMessage">The last failure: the exception's type and message, then the first 4 000 characters of its
/// details.</param>
/// <param name="CreatedOn">When the event was first received (UTC).</param>
/// <param name="UpdatedOn">When it last failed (UTC).</param>
public sealed record SuspendedInboxEvent(
	Guid EventId,
	string Consumer,
	string EventName,
	int AttemptCount,
	string? ErrorMessage,
	DateTime CreatedOn,
	DateTime? UpdatedOn);

/// <summary>
/// Represents a contract for storing and retrieving inbox messages.
/// </summary>
/// <remarks>Implementations of this interface provide mechanisms for persisting and accessing messages in an
/// inbox. The specific storage medium and retrieval strategies depend on the concrete implementation.</remarks>
public interface IInboxStore
{
	/// <summary>
	/// Attempts to register the specified integration event for processing by the given consumer.
	/// </summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <param name="consumer">Logical consumer/handler name (part of the idempotency key).</param>
	/// <param name="event">The integration event to record.</param>
	/// <param name="visibilityTimeout">How long the receiver owns the event before another receiver may reclaim it
	/// (<see cref="InboxOptions.Lease"/> when <see langword="null"/>).</param>
	/// <returns>An <see cref="InboxReceiveResult"/>: <see cref="EventStatus.ACCEPTED"/> (process it),
	/// <see cref="EventStatus.DUPLICATE"/> (already processed), <see cref="EventStatus.PROCESSING"/> (another receiver
	/// holds it), <see cref="EventStatus.ONERROR"/> (failed, waiting for its retry) or <see cref="EventStatus.SUSPENDED"/>
	/// (failed <see cref="InboxOptions.MaxAttempts"/> times).</returns>
	Task<InboxReceiveResult> ReceiveAsync(
		IIntegrationEvent @event,
		string consumer,
		TimeSpan? visibilityTimeout = default,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Marks the specified inbox events as completed asynchronously.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <param name="events">An array of inbox events to mark as completed. Cannot be null or contain null elements.</param>
	/// <returns>A task that represents the asynchronous completion operation.</returns>
	Task CompleteAsync(CancellationToken cancellationToken, params CompletedInboxEvent[] events);

	/// <summary>
	/// Marks the specified inbox events as failed asynchronously.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <param name="failures">An array of failed inbox events to be marked as failed. Cannot be null or empty.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	Task FailAsync(CancellationToken cancellationToken, params FailedInboxEvent[] failures);

	/// <summary>
	/// Gives back the receipts of events whose consumers were cancelled before they ended, without counting the attempt:
	/// each event can be received again at once.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <param name="events">The released events. Cannot be null or empty.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	Task ReleaseAsync(CancellationToken cancellationToken, params ReleasedInboxEvent[] events);

	/// <summary>
	/// Lists the suspended receipts, of one consumer or of all, in receipt order.
	/// </summary>
	/// <param name="consumer">The consumer; <see langword="null"/> for every consumer.</param>
	/// <param name="skip">The receipts to skip.</param>
	/// <param name="take">The most receipts to return. Must be greater than zero.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The suspended receipts.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<IReadOnlyList<SuspendedInboxEvent>> ListSuspendedAsync(string? consumer, int skip, int take, CancellationToken cancellationToken = default) =>
		Task.FromException<IReadOnlyList<SuspendedInboxEvent>>(new NotSupportedException($"{GetType().Name} does not list suspended events."));

	/// <summary>
	/// Requeues a suspended receipt: its attempts, error and due time reset, so that the event's next delivery runs the
	/// consumer again.
	/// </summary>
	/// <param name="eventId">The event.</param>
	/// <param name="consumer">The consumer it is suspended for.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns><see langword="true"/> when the receipt was suspended and is requeued.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<bool> RequeueAsync(Guid eventId, string consumer, CancellationToken cancellationToken = default) =>
		Task.FromException<bool>(new NotSupportedException($"{GetType().Name} does not requeue suspended events."));

	/// <summary>
	/// Requeues every suspended receipt, of one consumer or of all (see <see cref="RequeueAsync"/>).
	/// </summary>
	/// <param name="consumer">The consumer; <see langword="null"/> for every consumer.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of receipts requeued.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<int> RequeueAllSuspendedAsync(string? consumer, CancellationToken cancellationToken = default) =>
		Task.FromException<int>(new NotSupportedException($"{GetType().Name} does not requeue suspended events."));

	/// <summary>
	/// Deletes the suspended receipts, of one consumer or of all, that last failed before <paramref name="olderThan"/>: a
	/// later delivery of the event runs the consumer as a first receipt.
	/// </summary>
	/// <param name="olderThan">The cutoff.</param>
	/// <param name="consumer">The consumer; <see langword="null"/> for every consumer.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>The number of receipts deleted.</returns>
	/// <exception cref="NotSupportedException">The store does not support it (the default of a store of your own).</exception>
	Task<int> PurgeSuspendedAsync(DateTimeOffset olderThan, string? consumer, CancellationToken cancellationToken = default) =>
		Task.FromException<int>(new NotSupportedException($"{GetType().Name} does not purge suspended events."));
}
