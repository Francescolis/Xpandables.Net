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
/// Defines the contract for an event store that supports appending, reading, deleting, truncating, subscribing to
/// domain streams, and managing snapshot events.
/// </summary>
/// <remarks>The event store interface provides core operations for working with domain streams, including
/// optimistic concurrency control, streaming reads, live event subscriptions, and snapshot management.
/// All operations are asynchronous and support cancellation via a cancellation token.</remarks>
public interface IEventStore
{
	/// <summary>
	/// Appends events to a stream as specified by the provided <see cref="AppendRequest"/>.
	/// </summary>
	/// <param name="request">An <see cref="AppendRequest"/> object that specifies the data and options for the append operation. Cannot be
	/// null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the append operation.</param>
	/// <returns>A task that represents the asynchronous append operation. The task result contains an <see cref="AppendResult"/>
	/// describing the outcome of the operation.</returns>
	Task<AppendResult> AppendToStreamAsync(AppendRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously reads events from a stream according to the specified request parameters.
	/// </summary>
	/// <remarks>The returned sequence is evaluated lazily; events are read from the stream as the sequence is
	/// iterated. The caller is responsible for enumerating the sequence to initiate the read operation.</remarks>
	/// <param name="request">The request that specifies the stream to read from and the parameters controlling the read operation. Cannot be
	/// null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous read operation.</param>
	/// <returns>An asynchronous sequence of <see cref="EnvelopeResult"/> objects representing the events read from the stream.
	/// The sequence may be empty if no events are available.</returns>
	IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(ReadStreamRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously reads the events of every stream in commit order, after <see cref="ReadAllStreamsRequest.After"/>.
	/// </summary>
	/// <remarks>A row is returned only once no transaction that could still commit a lower position is open (the database's
	/// low-water mark), so a reader that continues from the last <see cref="EnvelopeResult.Position"/> never skips a row that
	/// committed late. A transaction left open anywhere holds back every row written after it began, not only one of the
	/// event store: on SQL Server any open transaction that wrote a <c>rowversion</c> in the database, on PostgreSQL any
	/// transaction that holds a transaction id in the cluster, prepared transactions included. On SQL Server the read
	/// refuses to run inside a SNAPSHOT transaction (its snapshot could predate rows below the mark): run it outside one.
	/// Soft-deleted events are not returned. The built-in store supports SQL Server, PostgreSQL and SQLite.</remarks>
	/// <param name="request">The position to read after and the maximum count.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
	/// <returns>The events, each with its <see cref="EnvelopeResult.Position"/>.</returns>
	IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(ReadAllStreamsRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously retrieves the current version number of the specified stream.
	/// </summary>
	/// <param name="streamId">The unique identifier of the stream whose version is to be retrieved. Cannot be null or empty.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the current version number of the
	/// stream, or -1 if the stream does not exist or is soft-deleted.</returns>
	Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously determines whether a stream with the specified identifier exists.
	/// </summary>
	/// <param name="streamId">The unique identifier of the stream to check for existence.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains <see langword="true"/> if the stream
	/// exists and is not soft-deleted; otherwise, <see langword="false"/>.</returns>
	Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously deletes a stream as specified by the request parameters.
	/// </summary>
	/// <remarks>Both deletes run in one transaction, the store's own when none is active. A soft delete appends a tombstone
	/// at the stream's next version (as an append, so a concurrent append makes one of them fail with
	/// <see cref="EventStreamConcurrencyException"/>), then hides the earlier events and the snapshots; the stream's id stays
	/// taken: a later append throws <see cref="EventStreamDeletedException"/>. A hard delete removes the events and the
	/// snapshots, and frees the id. <see cref="DeleteStreamRequest.ExpectedVersion"/> is enforced by both:
	/// a hard delete at an expected version first claims the next version as a soft delete does.
	/// <para>Inside a caller's transaction a delete joins it, and a delete that fails (a stale expected version included)
	/// marks it rollback-only: the caller's commit then fails too. Of two soft deletes without an expected version, the
	/// one that finds the other's tombstone does nothing (on PostgreSQL inside an ambient System.Transactions transaction,
	/// which cannot be read after the refused tombstone, it throws <see cref="EventStreamConcurrencyException"/>). A hard
	/// delete at <c>-1</c> of a missing stream leaves everything as it is, its leftover snapshots included. An append
	/// blocked by a hard delete's claim goes on once the delete commits: the stream then restarts at that version with no
	/// events below it, and reading its aggregate throws <see cref="EventStreamCorruptedException"/>. The tombstone and
	/// the claim copy the head row: a custom record with a unique constraint on another copied column makes both deletes
	/// fail with the database's own exception.</para>
	/// <para>A hard delete's events are gone from <see cref="ReadAllStreamsAsync"/> and every all-streams subscription
	/// too: a subscription behind them, or one rebuilt from the beginning, never receives them.</para>
	/// </remarks>
	/// <param name="request">The request containing the details of the stream to delete. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the delete operation.</param>
	/// <returns>A task that represents the asynchronous delete operation.</returns>
	Task DeleteStreamAsync(DeleteStreamRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously truncates a stream, removing the events before <c>TruncateBeforeVersion</c>.
	/// </summary>
	/// <remarks>Truncating a stream is an irreversible operation that permanently removes the events before the specified
	/// version (typically once a snapshot covers them). Truncated events cannot be recovered. Events with a version less than
	/// <see cref="TruncateStreamRequest.TruncateBeforeVersion"/> are removed, but never past the latest snapshot: the value
	/// is clamped to that snapshot's stream version + 1, and a stream whose latest snapshot is missing or cannot be restored
	/// (its <see cref="ISnapshotEvent.StreamVersion"/> below 0 or its <see cref="ISnapshotEvent.BusinessVersion"/> below 1:
	/// the aggregate store would replay the stream in full) is refused (<see cref="InvalidOperationException"/>).
	/// The stream's last event is always kept: it carries the stream's version.
	/// Truncating a missing or soft-deleted stream, or before version 0 or less, does nothing.
	/// <para>A truncated stream is read back only through its latest snapshot: an aggregate store with snapshots disabled,
	/// or a latest snapshot that cannot be restored (one appended with <see cref="ISnapshotEvent.BusinessVersion"/> 0, for
	/// instance), replays it from its first event and throws <see cref="EventStreamCorruptedException"/>.</para>
	/// <para>Truncated events are gone from <see cref="ReadAllStreamsAsync"/> and every all-streams subscription too:
	/// truncate only below the checkpoint of every subscription that needs them; a projection rebuilt from the beginning
	/// sees the truncated part of the stream only through the aggregate's snapshot, never as events.</para></remarks>
	/// <param name="request">The request containing the stream identifier and the position at which to truncate. Cannot be null.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests. The default value is None.</param>
	/// <returns>A task that represents the asynchronous truncate operation.</returns>
	Task TruncateStreamAsync(TruncateStreamRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Subscribes to a stream and returns an asynchronous disposable that manages the subscription lifecycle.
	/// </summary>
	/// <remarks>The subscription remains active until the returned <see cref="IAsyncDisposable"/> is disposed
	/// or the cancellation token is triggered. Multiple concurrent subscriptions to the same stream are supported
	/// unless otherwise specified by the implementation. Its position is kept in memory (see
	/// <see cref="SubscribeToStreamRequest"/>).</remarks>
	/// <param name="request">The subscription request specifying the stream to subscribe to and any additional options. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the subscription operation.</param>
	/// <returns>An object that implements <see cref="IAsyncDisposable"/>. Disposing this object will terminate the subscription.</returns>
	IAsyncDisposable SubscribeToStream(SubscribeToStreamRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Subscribes, under a name, to the events of every stream in commit order (see <see cref="ReadAllStreamsAsync"/>).
	/// </summary>
	/// <remarks>The checkpoint is durable and saved after each batch (at-least-once delivery); one instance per name
	/// delivers, the holder of a lease taken on database time; a failing event follows
	/// <see cref="SubscriptionOptions.OnError"/>. See <see cref="SubscribeToAllStreamsRequest"/>.</remarks>
	/// <param name="request">The name, the start position, the options and the callback.</param>
	/// <param name="cancellationToken">Ends the subscription, which then releases its lease.</param>
	/// <returns>The subscription: disposing it ends it and releases its lease.</returns>
	IAsyncDisposable SubscribeToAllStreams(SubscribeToAllStreamsRequest request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Asynchronously retrieves the latest snapshot event for the specified owner: by stream version, then by insertion
	/// order, as reads, truncation and pruning take it.
	/// </summary>
	/// <remarks>A snapshot type that does not store its stream version is taken by insertion order only.</remarks>
	/// <param name="ownerId">The unique identifier of the owner whose snapshot event is to be retrieved. Cannot be null or empty.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the <see cref="EnvelopeResult"/> of
	/// the latest snapshot event that is not soft-deleted, or <see langword="null"/> when there is none.</returns>
	Task<EnvelopeResult?> GetLatestSnapshotAsync(Guid ownerId, CancellationToken cancellationToken = default);

	/// <summary>
	/// Reads a stream from its latest snapshot: the snapshot, when there is one, and the events after its stream version.
	/// </summary>
	/// <param name="streamId">The stream, and the owner of its snapshots.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the read.</param>
	/// <returns>The snapshot and the events after it; without a snapshot (or one whose stream version is unknown), the whole
	/// stream.</returns>
	/// <remarks>This implementation reads the snapshot, then the events; a store may read both at once. The built-in store
	/// logs a latest snapshot it cannot read (Warning) and returns the whole stream without it; when the stream was
	/// truncated, it cannot be rebuilt without that snapshot, and the read throws <see cref="InvalidOperationException"/>.</remarks>
	async Task<StreamFromSnapshot> ReadFromLatestSnapshotAsync(Guid streamId, CancellationToken cancellationToken = default)
	{
		EnvelopeResult? snapshot = await GetLatestSnapshotAsync(streamId, cancellationToken).ConfigureAwait(false);
		long from = snapshot is { Event: ISnapshotEvent { StreamVersion: >= 0 } taken } ? taken.StreamVersion + 1 : 0;
		List<EnvelopeResult> events = [];
		await foreach (EnvelopeResult envelope in ReadStreamAsync(
			new ReadStreamRequest { StreamId = streamId, FromVersion = from, MaxCount = 0 }, cancellationToken).ConfigureAwait(false))
		{
			events.Add(envelope);
		}

		return new StreamFromSnapshot(snapshot, events);
	}

	/// <summary>
	/// Asynchronously appends a snapshot event to the store.
	/// </summary>
	/// <remarks>Reads use the latest snapshot by stream version only. A snapshot whose
	/// <see cref="ISnapshotEvent.BusinessVersion"/> is 0 (unknown) is never restored: appended at or above the version of
	/// a restorable one, it hides it, and on a truncated stream it makes the aggregate unreadable.</remarks>
	/// <param name="event">The snapshot event to be saved. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous save operation.</param>
	/// <returns>A task that represents the asynchronous save operation.</returns>
	Task AppendSnapshotAsync(ISnapshotEvent @event, CancellationToken cancellationToken = default);

	/// <summary>
	/// Deletes the snapshots of <paramref name="ownerId"/> older than its <paramref name="keep"/> newest (by stream version,
	/// then by insertion order).
	/// </summary>
	/// <remarks>A snapshot type that does not store its stream version is not pruned.</remarks>
	/// <param name="ownerId">The owner of the snapshots.</param>
	/// <param name="keep">How many of the newest snapshots are kept; 1 or more.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the operation.</param>
	/// <returns>A task that represents the asynchronous operation.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="keep"/> is less than 1.</exception>
	Task PruneSnapshotsAsync(Guid ownerId, int keep, CancellationToken cancellationToken = default);
}
