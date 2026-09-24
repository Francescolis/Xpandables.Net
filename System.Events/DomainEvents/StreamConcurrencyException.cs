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
namespace System.Events.DomainEvents;

/// <summary>
/// The exception thrown when events are appended to a stream whose version is not the one the writer
/// expected: another writer appended first.
/// </summary>
/// <remarks>
/// <para>
/// Derives from <see cref="InvalidOperationException"/>, which the event store threw for the same
/// condition before this type existed, so existing handlers keep catching it. Catch this type to tell
/// an optimistic-concurrency conflict — typically mapped to HTTP 409, and safe to retry after reloading
/// the aggregate — from any other failure.
/// </para>
/// <para>
/// A conflict is detected either before writing, when the stream's current version differs from the
/// expected one, or while writing, when two writers race and the store's unique index on
/// (stream, version) rejects the second.
/// </para>
/// </remarks>
public sealed class StreamConcurrencyException : InvalidOperationException
{
	/// <summary>
	/// Initializes a new instance of the <see cref="StreamConcurrencyException"/> class.
	/// </summary>
	public StreamConcurrencyException()
		: base("The stream was modified by another writer.")
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="StreamConcurrencyException"/> class with a message.
	/// </summary>
	/// <param name="message">The message that describes the conflict.</param>
	public StreamConcurrencyException(string message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="StreamConcurrencyException"/> class with a message and
	/// the exception that revealed the conflict.
	/// </summary>
	/// <param name="message">The message that describes the conflict.</param>
	/// <param name="innerException">The provider exception, typically a unique-key violation.</param>
	public StreamConcurrencyException(string message, Exception? innerException)
		: base(message, innerException)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="StreamConcurrencyException"/> class for a stream.
	/// </summary>
	/// <param name="streamId">The stream written to.</param>
	/// <param name="expectedVersion">The version the writer expected the stream to be at.</param>
	/// <param name="actualVersion">The version found, when known.</param>
	/// <param name="innerException">The provider exception that revealed the conflict, if any.</param>
	public StreamConcurrencyException(Guid streamId, long expectedVersion, long? actualVersion, Exception? innerException = null)
		: base(
			actualVersion is { } actual
				? $"Concurrency violation for stream {streamId}. Expected version {expectedVersion} but found {actual}."
				: $"Concurrency violation for stream {streamId}. Another writer appended after version {expectedVersion}.",
			innerException)
	{
		StreamId = streamId;
		ExpectedVersion = expectedVersion;
		ActualVersion = actualVersion;
	}

	/// <summary>
	/// Gets the stream the append targeted.
	/// </summary>
	public Guid StreamId { get; }

	/// <summary>
	/// Gets the version the writer expected the stream to be at.
	/// </summary>
	public long ExpectedVersion { get; }

	/// <summary>
	/// Gets the version the stream was found at, or <see langword="null"/> when the conflict was detected
	/// by the store rejecting the write.
	/// </summary>
	public long? ActualVersion { get; }
}
