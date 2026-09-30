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

namespace System.Events.DomainEvents;

/// <summary>
/// Thrown when events are appended to a soft-deleted stream. A soft delete keeps the stream's id taken, like a tombstone:
/// use another id, or hard-delete the stream to reuse its id.
/// </summary>
public sealed class EventStreamDeletedException : InvalidOperationException
{
	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamDeletedException"/> class.
	/// </summary>
	/// <param name="streamId">The deleted stream.</param>
	public EventStreamDeletedException(Guid streamId)
		: base(string.Create(CultureInfo.InvariantCulture,
			$"Stream {streamId} was deleted: use another id, or hard-delete the stream to reuse its id."))
	{
		StreamId = streamId;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamDeletedException"/> class.
	/// </summary>
	public EventStreamDeletedException()
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamDeletedException"/> class with a message.
	/// </summary>
	/// <param name="message">The message.</param>
	public EventStreamDeletedException(string message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamDeletedException"/> class with a message and an inner
	/// exception.
	/// </summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The inner exception.</param>
	public EventStreamDeletedException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>Gets the deleted stream.</summary>
	public Guid StreamId { get; }
}
