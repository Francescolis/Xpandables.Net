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
/// The exception thrown when an integration event cannot be consumed now and must be delivered again
/// later: another worker holds a live claim on it for this consumer, or a failed attempt is waiting for
/// its retry.
/// </summary>
/// <remarks>
/// The inbox used to report this situation as a skipped event, and the outbox then marked the event
/// as processed although this consumer had not run. Throwing makes the delivery fail, so the outbox
/// keeps the event and delivers it again; by then the other worker has completed it (and the inbox
/// answers <see cref="EventStatus.DUPLICATE"/>) or its claim has expired and is taken over.
/// </remarks>
public sealed class EventDeferredException : Exception
{
	/// <summary>
	/// Initializes a new instance of the <see cref="EventDeferredException"/> class.
	/// </summary>
	public EventDeferredException()
		: base("The event cannot be consumed now and must be delivered again later.")
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventDeferredException"/> class with a message.
	/// </summary>
	/// <param name="message">The message that describes the deferral.</param>
	public EventDeferredException(string message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventDeferredException"/> class with a message and an
	/// inner exception.
	/// </summary>
	/// <param name="message">The message that describes the deferral.</param>
	/// <param name="innerException">The exception that caused the deferral, if any.</param>
	public EventDeferredException(string message, Exception? innerException)
		: base(message, innerException)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventDeferredException"/> class for an event and a
	/// consumer.
	/// </summary>
	/// <param name="eventId">The deferred event.</param>
	/// <param name="consumer">The consumer that could not process it now.</param>
	public EventDeferredException(Guid eventId, string consumer)
		: base($"Event {eventId} is being processed by another worker for consumer '{consumer}', or is waiting for its retry; it will be delivered again.")
	{
		EventId = eventId;
		Consumer = consumer;
	}

	/// <summary>
	/// Gets the deferred event.
	/// </summary>
	public Guid EventId { get; }

	/// <summary>
	/// Gets the consumer that could not process the event now.
	/// </summary>
	public string? Consumer { get; }
}
