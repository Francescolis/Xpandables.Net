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
/// Thrown when a stream's history has a hole: an event's version is not the one after the version reached (the events
/// after a snapshot, or from version 0). The aggregate would be rebuilt from part of its events.
/// </summary>
/// <remarks>A stream truncated past what its snapshots cover, or read without its snapshot, shows such a hole.</remarks>
public sealed class EventStreamCorruptedException : InvalidOperationException
{
	/// <summary>Initializes a new instance of the <see cref="EventStreamCorruptedException"/> class.</summary>
	/// <param name="streamId">The stream.</param>
	/// <param name="expectedVersion">The version the next event should have had.</param>
	/// <param name="actualVersion">The version it had.</param>
	public EventStreamCorruptedException(Guid streamId, long expectedVersion, long actualVersion)
		: base(string.Create(CultureInfo.InvariantCulture,
			$"Stream {streamId} is not contiguous: the next event should have version {expectedVersion}, it has version {actualVersion}."))
	{
		StreamId = streamId;
		ExpectedVersion = expectedVersion;
		ActualVersion = actualVersion;
	}

	/// <summary>Initializes a new instance of the <see cref="EventStreamCorruptedException"/> class.</summary>
	public EventStreamCorruptedException()
	{
	}

	/// <summary>Initializes a new instance of the <see cref="EventStreamCorruptedException"/> class with a message.</summary>
	/// <param name="message">The message.</param>
	public EventStreamCorruptedException(string message)
		: base(message)
	{
	}

	/// <summary>Initializes a new instance of the <see cref="EventStreamCorruptedException"/> class with a message and an
	/// inner exception.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The inner exception.</param>
	public EventStreamCorruptedException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>Gets the stream.</summary>
	public Guid StreamId { get; }

	/// <summary>Gets the version the next event should have had.</summary>
	public long ExpectedVersion { get; }

	/// <summary>Gets the version it had.</summary>
	public long ActualVersion { get; }
}
