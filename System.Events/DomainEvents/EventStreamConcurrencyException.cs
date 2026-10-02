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
/// Thrown when an append to an event stream was based on a stale version: the stream is not at the expected version, or
/// another writer appended to it concurrently. Reload the aggregate and retry.
/// </summary>
/// <remarks>Derives from <see cref="InvalidOperationException"/>, which appends threw before; converter failures still
/// throw <see cref="InvalidOperationException"/> itself.</remarks>
public sealed class EventStreamConcurrencyException : InvalidOperationException
{
	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamConcurrencyException"/> class.
	/// </summary>
	/// <param name="streamId">The stream appended to.</param>
	/// <param name="expectedVersion">The version the append was based on.</param>
	/// <param name="actualVersion">The version the stream is at; <see langword="null"/> when it could not be read (a
	/// snapshot hides the winner, or the database rolled the transaction back with the lost race).</param>
	/// <param name="innerException">The provider exception of a lost race, if any.</param>
	public EventStreamConcurrencyException(Guid streamId, long expectedVersion, long? actualVersion, Exception? innerException = null)
		: base(string.Create(CultureInfo.InvariantCulture,
			$"Concurrency conflict on stream {streamId}: expected version {expectedVersion}, found {(actualVersion is { } actual ? actual.ToString(CultureInfo.InvariantCulture) : "a later one")}."), innerException)
	{
		StreamId = streamId;
		ExpectedVersion = expectedVersion;
		ActualVersion = actualVersion;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamConcurrencyException"/> class.
	/// </summary>
	public EventStreamConcurrencyException()
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamConcurrencyException"/> class with a message.
	/// </summary>
	/// <param name="message">The message.</param>
	public EventStreamConcurrencyException(string message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="EventStreamConcurrencyException"/> class with a message and an inner
	/// exception.
	/// </summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The inner exception.</param>
	public EventStreamConcurrencyException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>Gets the stream appended to.</summary>
	public Guid StreamId { get; }

	/// <summary>Gets the version the append was based on.</summary>
	public long ExpectedVersion { get; }

	/// <summary>Gets the version the stream is at; <see langword="null"/> when it could not be read: the transaction reads a
	/// snapshot that hides the winner, or the database rolled the transaction back with the lost race.</summary>
	public long? ActualVersion { get; }
}
