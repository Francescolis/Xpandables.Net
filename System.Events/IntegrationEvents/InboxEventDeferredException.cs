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
using System.Globalization;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Thrown by <see cref="InboxEventConsumerBehavior{TEvent, TEventConsumer}"/> for an event it must not process now: another
/// receiver is processing it, it failed and waits for its retry, or it is suspended.
/// </summary>
/// <remarks>The event is not processed and must not be acknowledged: let the broker redeliver it later (after
/// <see cref="RetryAfter"/> when known). A suspended event needs intervention.</remarks>
public sealed class InboxEventDeferredException : Exception
{
	/// <summary>
	/// Initializes a new instance of the <see cref="InboxEventDeferredException"/> class.
	/// </summary>
	/// <param name="eventId">The deferred event.</param>
	/// <param name="consumer">The consumer the event was deferred for.</param>
	/// <param name="status">The inbox status of the event.</param>
	/// <param name="retryAfter">When the event can be received again, when known.</param>
	public InboxEventDeferredException(Guid eventId, string consumer, EventStatus status, DateTime? retryAfter)
		: base(string.Create(CultureInfo.InvariantCulture,
			$"Integration event {eventId} is not processed by {consumer} now ({status}); retry {(retryAfter is { } at ? $"after {at:o}" : "later")}."))
	{
		EventId = eventId;
		Consumer = consumer;
		Status = status;
		RetryAfter = retryAfter;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="InboxEventDeferredException"/> class.
	/// </summary>
	public InboxEventDeferredException()
	{
		Consumer = string.Empty;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="InboxEventDeferredException"/> class with a message.
	/// </summary>
	/// <param name="message">The message.</param>
	public InboxEventDeferredException(string message)
		: base(message)
	{
		Consumer = string.Empty;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="InboxEventDeferredException"/> class with a message and an inner
	/// exception.
	/// </summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The inner exception.</param>
	public InboxEventDeferredException(string message, Exception innerException)
		: base(message, innerException)
	{
		Consumer = string.Empty;
	}

	/// <summary>Gets the deferred event.</summary>
	public Guid EventId { get; }

	/// <summary>Gets the consumer the event was deferred for.</summary>
	public string Consumer { get; }

	/// <summary>Gets the inbox status of the event: <see cref="EventStatus.PROCESSING"/>,
	/// <see cref="EventStatus.ONERROR"/> or <see cref="EventStatus.SUSPENDED"/>.</summary>
	public EventStatus Status { get; }

	/// <summary>Gets when the event can be received again (UTC, on the inbox database's clock), when known.</summary>
	public DateTime? RetryAfter { get; }
}
