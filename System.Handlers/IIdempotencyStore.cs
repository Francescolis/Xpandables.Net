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
namespace System.Handlers;

/// <summary>The stored outcome of an idempotent request.</summary>
public sealed record IdempotencyEntry
{
	/// <summary>Gets the request's idempotency key.</summary>
	public required string Key { get; init; }

	/// <summary>Gets the name of the request type, its <see cref="Type.ToString"/> (the full name, generic arguments by
	/// their full names): one key may be used by several request types.</summary>
	public required string RequestName { get; init; }

	/// <summary>Gets the request's <see cref="IIdempotentRequest.IdempotencyScope"/>: <see langword="null"/> when the
	/// key answers every caller.</summary>
	public string? Scope { get; init; }

	/// <summary>Gets the HTTP status of the stored response: the status of a <c>Result</c>, 200 otherwise.</summary>
	public required int StatusCode { get; init; }

	/// <summary>Gets the response as JSON, written with its <c>JsonTypeInfo</c>; <see langword="null"/> for a request
	/// without a response.</summary>
	public string? ResponseJson { get; init; }

	/// <summary>Gets when the response was stored (UTC).</summary>
	public required DateTime CreatedOn { get; init; }

	/// <summary>Gets when the entry expires (UTC): from then on the key runs the handler again, and the entry may be
	/// purged.</summary>
	public required DateTime ExpiresOn { get; init; }
}

/// <summary>Stores the responses of <see cref="IIdempotentRequest"/> commands.</summary>
/// <remarks>Xpandables.AspNetCore.Net provides <c>DataIdempotencyStore</c>, over Xpandables.Data.</remarks>
public interface IIdempotencyStore
{
	/// <summary>Returns the live entry of <paramref name="key"/> for <paramref name="requestName"/> in
	/// <paramref name="scope"/>, or <see langword="null"/> when there is none or it has expired.</summary>
	/// <remarks>An expired entry is never returned: finding it frees its key, which <see cref="SaveAsync"/> can then
	/// save again.</remarks>
	/// <param name="key">The idempotency key.</param>
	/// <param name="requestName">The name of the request type (<see cref="IdempotencyEntry.RequestName"/>).</param>
	/// <param name="scope">The scope of the key (<see cref="IdempotencyEntry.Scope"/>); <see langword="null"/> for a
	/// key that answers every caller.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The entry, or <see langword="null"/>.</returns>
	ValueTask<IdempotencyEntry?> FindAsync(
		string key,
		string requestName,
		string? scope,
		CancellationToken cancellationToken);

	/// <summary>Saves <paramref name="entry"/>, in the caller's transaction when it has one.</summary>
	/// <remarks>When the key is already saved for the request and scope, the store throws whatever its storage throws
	/// (a unique-key violation): the idempotency behavior reads the key again to tell a concurrent duplicate from
	/// another failure. An expired entry blocks the save until <see cref="FindAsync"/> has found it, as the idempotency
	/// behavior does first, or <see cref="PurgeExpiredAsync"/> has removed it.</remarks>
	/// <param name="entry">The entry.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the entry is saved.</returns>
	ValueTask SaveAsync(IdempotencyEntry entry, CancellationToken cancellationToken);

	/// <summary>Deletes expired entries, oldest expiry first: about <paramref name="batchSize"/> of them (the entries
	/// sharing the last expiry time of the batch go with it).</summary>
	/// <param name="batchSize">The number of entries to delete, at least 1.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of entries deleted; 0 when none has expired.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> is 0 or negative.</exception>
	ValueTask<int> PurgeExpiredAsync(int batchSize, CancellationToken cancellationToken);
}
