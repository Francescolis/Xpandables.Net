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
	/// Gets the claim returned by <see cref="IInboxStore.ReceiveAsync"/>. When set, the failure is only
	/// recorded if the entry is still held under this claim: a worker whose lease expired and was taken
	/// over must not overwrite the new holder's state.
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
	/// Gets the claim returned by <see cref="IInboxStore.ReceiveAsync"/>. When set, the completion is only
	/// recorded if the entry is still held under this claim.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>
/// Represents the result of an inbox event, including its unique identifier and current processing state.
/// </summary>
/// <param name="EventId">The unique identifier of the event associated with this status.</param>
/// <param name="Status">The current processing status of the event.</param>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="EventStatus.ACCEPTED"/>: process the event now, under <see cref="ClaimId"/>.</item>
/// <item><see cref="EventStatus.DUPLICATE"/>: already processed by this consumer; nothing to do.</item>
/// <item><see cref="EventStatus.PROCESSING"/>: not now — another worker holds a live claim, or a failed
/// attempt is waiting for its retry. The event is <em>not</em> processed and must be delivered again
/// later; treating this result as success loses the event.</item>
/// </list>
/// </remarks>
public readonly record struct InboxReceiveResult(Guid EventId, EventStatus Status)
{
	/// <summary>
	/// Gets the claim under which the event must be processed, when <see cref="Status"/> is
	/// <see cref="EventStatus.ACCEPTED"/>. Pass it to <see cref="CompletedInboxEvent"/> and
	/// <see cref="FailedInboxEvent"/>.
	/// </summary>
	public Guid? ClaimId { get; init; }
}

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
	/// <param name="visibilityTimeout">Optional lease duration used when reclaiming failed events via dequeue.</param>
	/// <returns>An <see cref="InboxReceiveResult"/> indicating whether processing should proceed.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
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
}
