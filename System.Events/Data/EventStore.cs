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
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Events.DomainEvents;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Events.Data;

/// <summary>
/// Provides an ADO.NET implementation of a domain store that persists domain events and snapshots.
/// </summary>
/// <remarks>
/// <para>
/// This class enables appending, reading, and managing event streams and snapshots in an event-sourced
/// system using raw ADO.NET (not Entity Framework Core).
/// </para>
/// <para>
/// All operations are asynchronous and support cancellation via CancellationToken.
/// This class is not thread-safe; concurrent usage should be managed externally if required.
/// </para>
/// </remarks>
public sealed partial class EventStore<
	TDataEventDomain,
	TDataEventSnapshot> : IEventStore
	where TDataEventDomain : class, IDataEventDomain
	where TDataEventSnapshot : class, IDataEventSnapshot
{
	private readonly IDataRepository<TDataEventDomain> _domainRepository;
	private readonly IDataRepository<TDataEventSnapshot> _snapshotRepository;
	private readonly IEventConverter<TDataEventDomain, IDomainEvent> _domainConverter;
	private readonly IEventConverter<TDataEventSnapshot, ISnapshotEvent> _snapshotConverter;
	private readonly IDataUnitOfWork _unitOfWork;
	private readonly IServiceScopeFactory? _scopeFactory;
	private readonly IEventConverterProvider _converterProvider;
	private readonly ILogger _logger;
	// Stamps CreatedOn and DeletedOn.
	private readonly TimeProvider _clock;
	private const string DeletedStatus = nameof(EventStatus.DELETED);

	// A global read is paged: each page is one statement.
	private const int ReadAllPageSize = 1000;

	// The quoted names of the domain record's table, per dialect definition the store's databases are written with: a
	// definition set with DataBuilder.UseSqlDialect qualifies them as the repositories do.
	private static readonly ConditionalWeakTable<SqlDialectDefinition, EventTable> Tables = new();

	// The statements of a fixed shape are compiled once: their SQL is built once per builder, only the arguments change.

	// The head of a stream (its last row, deleted or not): the version and the status, not the event.
	private static readonly CompiledDataQuery<TDataEventDomain, Guid, StreamHead> HeadOfStream =
		DataQuery.Compile<TDataEventDomain, Guid, StreamHead>(args => DataQuery.For<TDataEventDomain>()
			.Where(e => e.StreamId == args.Value)
			.OrderByDescending(e => e.StreamVersion)
			.Take(1)
			.Select(e => new StreamHead(e.StreamVersion, e.Status)));

	private static readonly CompiledDataQuery<TDataEventDomain, Guid, StreamHead> HeadOfLiveStream =
		DataQuery.Compile<TDataEventDomain, Guid, StreamHead>(args => DataQuery.For<TDataEventDomain>()
			.Where(e => e.StreamId == args.Value && e.Status != DeletedStatus)
			.OrderByDescending(e => e.StreamVersion)
			.Take(1)
			.Select(e => new StreamHead(e.StreamVersion, e.Status)));

	private static readonly CompiledDataQuery<TDataEventDomain, Guid, long, TDataEventDomain> StreamFrom =
		DataQuery.Compile<TDataEventDomain, Guid, long, TDataEventDomain>(args => DataQuery.For<TDataEventDomain>()
			.Where(e => e.StreamId == args.Value1 && e.StreamVersion >= args.Value2 && e.Status != DeletedStatus)
			.OrderBy(e => e.StreamVersion)
			.Build());

	private static readonly CompiledDataQuery<TDataEventDomain, Guid, long, int, TDataEventDomain> StreamPage =
		DataQuery.Compile<TDataEventDomain, Guid, long, int, TDataEventDomain>(args => DataQuery.For<TDataEventDomain>()
			.Where(e => e.StreamId == args.Value1 && e.StreamVersion >= args.Value2 && e.Status != DeletedStatus)
			.OrderBy(e => e.StreamVersion)
			.Take(args.Value3)
			.Build());

	private static readonly CompiledDataQuery<TDataEventDomain, Guid, long, TDataEventDomain> StreamPoll =
		DataQuery.Compile<TDataEventDomain, Guid, long, TDataEventDomain>(args => DataQuery.For<TDataEventDomain>()
			.Where(e => e.StreamId == args.Value1 && e.StreamVersion > args.Value2 && e.Status != DeletedStatus)
			.OrderBy(e => e.StreamVersion)
			.Take(100)
			.Build());

	// The latest snapshot by stream version, and the events after that version: compiled, so a read binds them.
	private static readonly CompiledDataQuery<TDataEventSnapshot, Guid, TDataEventSnapshot> LatestSnapshotByVersion =
		DataQuery.Compile<TDataEventSnapshot, Guid, TDataEventSnapshot>(args => DataQuery.For<TDataEventSnapshot>()
			.Where(s => s.OwnerId == args.Value && s.Status != DeletedStatus)
			.OrderByDescending(s => s.StreamVersion)
			.ThenByDescending(s => s.Sequence)
			.Take(1)
			.Build());

	private static readonly CompiledDataQuery<TDataEventDomain, Guid, TDataEventDomain> TailAfterLatestSnapshot =
		DataQuery.Compile<TDataEventDomain, Guid, TDataEventDomain>(args =>
		{
			IDataQuery<TDataEventSnapshot, long> latestVersion = DataQuery.For<TDataEventSnapshot>()
				.Where(s => s.OwnerId == args.Value && s.Status != DeletedStatus)
				.Select(s => SqlFunctions.Max(s.StreamVersion));
			return DataQuery.For<TDataEventDomain>()
				.Where(e => e.StreamId == args.Value && e.Status != DeletedStatus && e.StreamVersion > SqlFunctions.Scalar(latestVersion, -1L))
				.OrderBy(e => e.StreamVersion)
				.Build();
		});

	// The oldest live snapshot a prune keeps: the one after the given number of newer ones, without its payload.
	private static readonly CompiledDataQuery<TDataEventSnapshot, Guid, int, SnapshotMark> OldestSnapshotKept =
		DataQuery.Compile<TDataEventSnapshot, Guid, int, SnapshotMark>(args => DataQuery.For<TDataEventSnapshot>()
			.Where(s => s.OwnerId == args.Value1 && s.Status != DeletedStatus)
			.OrderByDescending(s => s.StreamVersion)
			.ThenByDescending(s => s.Sequence)
			.Skip(args.Value2)
			.Take(1)
			.Select(s => new SnapshotMark(s.StreamVersion, s.Sequence)));

	// The latest snapshot of a snapshot type that does not store its stream version: by insertion order.
	private static readonly CompiledDataQuery<TDataEventSnapshot, Guid, TDataEventSnapshot> LatestSnapshot =
		DataQuery.Compile<TDataEventSnapshot, Guid, TDataEventSnapshot>(args => DataQuery.For<TDataEventSnapshot>()
			.Where(e => e.OwnerId == args.Value && e.Status != DeletedStatus)
			.OrderByDescending(e => e.Sequence)
			.Take(1)
			.Build());

	/// <summary>
	/// Initializes a new instance of the EventStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work used to manage repositories and transactions.</param>
	/// <param name="converterProvider">The provider used to obtain event converters for domain and snapshot events.</param>
	/// <param name="scopeFactory">The factory for the scope each subscription poll runs in; without it, subscriptions use
	/// this store's unit of work (and end with its scope).</param>
	/// <param name="logger">The logger for subscription failures; none when <see langword="null"/>.</param>
	/// <param name="timeProvider">The clock that stamps <c>CreatedOn</c> and <c>DeletedOn</c>; <see cref="TimeProvider.System"/>
	/// when <see langword="null"/>.</param>
	public EventStore(
		[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
		IEventConverterProvider converterProvider,
		IServiceScopeFactory? scopeFactory = null,
		ILogger<EventStore<TDataEventDomain, TDataEventSnapshot>>? logger = null,
		TimeProvider? timeProvider = null)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(converterProvider);

		_unitOfWork = unitOfWork;
		_converterProvider = converterProvider;
		_scopeFactory = scopeFactory;
		_logger = (ILogger?)logger ?? NullLogger.Instance;
		_clock = timeProvider ?? TimeProvider.System;

		_domainRepository = unitOfWork.GetRepository<TDataEventDomain>();
		_snapshotRepository = unitOfWork.GetRepository<TDataEventSnapshot>();

		_domainConverter = converterProvider.GetEventConverter<TDataEventDomain, IDomainEvent>();
		_snapshotConverter = converterProvider.GetEventConverter<TDataEventSnapshot, ISnapshotEvent>();
	}

	/// <inheritdoc/>
	/// <remarks>Traced as the span <c>append {StreamName}</c> (source <c>Xpandables.Events</c>) when something listens;
	/// the stream name is the first event's.</remarks>
	public Task<AppendResult> AppendToStreamAsync(
		AppendRequest request,
		CancellationToken cancellationToken = default) =>
		EventsTelemetry.Source.HasListeners()
			? AppendTracedAsync(request, cancellationToken)
			: AppendCoreAsync(request, events: null, cancellationToken);

	private async Task<AppendResult> AppendTracedAsync(AppendRequest request, CancellationToken cancellationToken)
	{
		// Materialized once: the span reads the first event, the append the whole batch.
		IEvent[] events = [.. request.Events];
		string streamName = events is [IDomainEvent { StreamName.Length: > 0 } first, ..] ? first.StreamName : "stream";
		Activity? activity = EventsTelemetry.StartAppend(streamName, request.StreamId, events.Length);
		AppendResult result;
		try
		{
			result = await AppendCoreAsync(request, events, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			EventsTelemetry.Stop(activity, exception);
			throw;
		}

		EventsTelemetry.Stop(activity, failure: null);
		return result;
	}

	private async Task<AppendResult> AppendCoreAsync(AppendRequest request, IEvent[]? events, CancellationToken cancellationToken)
	{
		events ??= [.. request.Events];
		if (Array.Exists(events, static @event => @event is not IDomainEvent))
		{
			throw new ArgumentException("Only domain events can be appended to a stream.", nameof(request));
		}

		IDomainEvent[] batch = [.. events.Cast<IDomainEvent>()];

		// Soft-deleted rows keep their versions (the unique (StreamId, StreamVersion) index), so the latest row, deleted or
		// not, gives the stream's version; a deleted latest row means the stream is a tombstone.
		StreamHead? latest = await HeadAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
		long current = latest?.Version ?? -1;
		if (latest?.Status == DeletedStatus)
		{
			throw new EventStreamDeletedException(request.StreamId);
		}

		if (request.ExpectedVersion is { } expectedVersion && current != expectedVersion)
		{
			throw new EventStreamConcurrencyException(request.StreamId, expectedVersion, current);
		}

		// An empty batch appends nothing, after the checks of any append.
		if (batch.Length == 0)
		{
			return AppendResult.Create(current + 1, current);
		}

		var entities = new List<TDataEventDomain>(capacity: batch.Length);
		DateTime now = UtcNow;
		EventsTelemetry.CurrentTraceContext(out string? traceParent, out string? traceState);
		long first = (request.ExpectedVersion ?? current) + 1;
		long next = first - 1;

		foreach (IDomainEvent? @event in batch)
		{
			next++;

			// One copy stamps the stream and the version; an event that carries them already is stored as it is.
			IDomainEvent nextEvent = @event.StreamId == request.StreamId && @event.StreamVersion == next
				? @event
				: @event.WithStream(request.StreamId, @event.StreamName, next);

			TDataEventDomain entity = _domainConverter.ConvertEventToData(nextEvent);
			entity.CreatedOn = now;
			entity.TraceParent = traceParent;
			entity.TraceState = traceState;
			entities.Add(entity);
		}

		// The unique (StreamId, StreamVersion) index raises 2601 on SQL Server.
		if (await Savepoints.TryInsertAsync(_unitOfWork, _logger, _domainRepository, entities, "2601", cancellationToken).ConfigureAwait(false)
			is { } failure)
		{
			await ThrowLostRaceAsync(request.StreamId, request.ExpectedVersion ?? current, current, failure, cancellationToken).ConfigureAwait(false);
		}

		Guid[] guids = [.. entities.ConvertAll(e => e.KeyId)];
		return AppendResult.Create(guids, first, next);
	}

	/// <inheritdoc/>
	public async Task AppendSnapshotAsync(
		ISnapshotEvent @event,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		TDataEventSnapshot entity = _snapshotConverter.ConvertEventToData(@event);
		entity.CreatedOn = UtcNow;
		await _snapshotRepository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public async Task DeleteStreamAsync(
		DeleteStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		// One transaction, the store's own when none is active: the delete is all or nothing.
		IDataTransaction transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
		await using (transaction.ConfigureAwait(false))
		{
			try
			{
				if (request.HardDelete)
				{
					await HardDeleteAsync(request, cancellationToken).ConfigureAwait(false);
				}
				else
				{
					await SoftDeleteAsync(request, cancellationToken).ConfigureAwait(false);
				}

				await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
			}
			catch
			{
				// A cancelled delete must still roll back; a failing rollback must not hide the failure that caused it.
				await Savepoints.RollbackKeepingTheFailureAsync(transaction, failure => LogRollbackFailed(_logger, failure)).ConfigureAwait(false);
				throw;
			}
		}
	}

	private async Task HardDeleteAsync(DeleteStreamRequest request, CancellationToken cancellationToken)
	{
		if (request.ExpectedVersion is not null)
		{
			StreamHead? head = await CheckedHeadAsync(request, cancellationToken).ConfigureAwait(false);

			// Nothing at the expected version: a DELETE now could take the first events of a concurrent append.
			if (head is null)
			{
				return;
			}

			// The delete claims the next version first, as the soft delete does: an append that took it since the check
			// wins, and nothing is deleted. The claim goes with the stream's other rows.
			_ = await ClaimNextVersionAsync(request, head, UtcNow, cancellationToken).ConfigureAwait(false);
		}

		await _domainRepository
			.DeleteAsync(DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == request.StreamId).Build(), cancellationToken)
			.ConfigureAwait(false);

		// A snapshot left behind would restore the deleted aggregate.
		await _snapshotRepository
			.DeleteAsync(DataQuery.For<TDataEventSnapshot>().Where(e => e.OwnerId == request.StreamId).Build(), cancellationToken)
			.ConfigureAwait(false);
	}

	private async Task SoftDeleteAsync(DeleteStreamRequest request, CancellationToken cancellationToken)
	{
		StreamHead? head = await CheckedHeadAsync(request, cancellationToken).ConfigureAwait(false);

		// Nothing to delete, or a tombstone already.
		if (head is null || head.Status == DeletedStatus)
		{
			return;
		}

		DateTime now = UtcNow;

		// Another soft delete took the version first: the stream is deleted, as asked.
		if (!await ClaimNextVersionAsync(request, head, now, cancellationToken).ConfigureAwait(false))
		{
			return;
		}

		int hidden = await _domainRepository
			.UpdateAsync(
				DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == request.StreamId && e.Status != DeletedStatus).Build(),
				DataUpdater.For<TDataEventDomain>().SetProperty(e => e.Status, DeletedStatus).SetProperty(e => e.DeletedOn, now),
				cancellationToken)
			.ConfigureAwait(false);

		// The events went away since the head was read (a hard delete that did not wait for the tombstone, as PostgreSQL's
		// does not): the tombstone alone would keep the id the hard delete freed.
		if (hidden == 0)
		{
			throw new EventStreamConcurrencyException(request.StreamId, request.ExpectedVersion ?? head.Version, actualVersion: null);
		}

		// A visible snapshot would restore the deleted aggregate.
		await _snapshotRepository
			.UpdateAsync(
				DataQuery.For<TDataEventSnapshot>().Where(e => e.OwnerId == request.StreamId).Build(),
				DataUpdater.For<TDataEventSnapshot>().SetProperty(e => e.Status, DeletedStatus).SetProperty(e => e.DeletedOn, now),
				cancellationToken)
			.ConfigureAwait(false);
	}

	// The stream's head row, deleted or not, once ExpectedVersion matches the stream's version as GetStreamVersionAsync
	// reports it: -1 for a missing or soft-deleted stream.
	private async Task<StreamHead?> CheckedHeadAsync(DeleteStreamRequest request, CancellationToken cancellationToken)
	{
		StreamHead? head = await HeadAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
		long version = head is null || head.Status == DeletedStatus ? -1 : head.Version;
		if (request.ExpectedVersion is { } expected && expected != version)
		{
			throw new EventStreamConcurrencyException(request.StreamId, expected, version);
		}

		return head;
	}

	// A tombstone takes the version after the head row through the unique (StreamId, StreamVersion) index, as an append
	// does: of the delete and a concurrent append, one fails. A soft delete without an expected version that loses to
	// another soft delete finds the stream deleted, as it asked: it claims nothing and returns false.
	private async Task<bool> ClaimNextVersionAsync(DeleteStreamRequest request, StreamHead head, DateTime now, CancellationToken cancellationToken)
	{
		long expected = request.ExpectedVersion ?? head.Version;
		if (await Savepoints.TryInsertAsync(_unitOfWork, _logger, token => InsertTombstoneAsync(request.StreamId, head.Version, expected, now, token), "2601", cancellationToken)
			.ConfigureAwait(false) is not { } failure)
		{
			return true;
		}

		if (!request.HardDelete && request.ExpectedVersion is null && !failure.TransactionAborted
			&& await HeadAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false) is { Status: DeletedStatus })
		{
			return false;
		}

		await ThrowLostRaceAsync(request.StreamId, expected, head.Version, failure, cancellationToken).ConfigureAwait(false);
		throw new Diagnostics.UnreachableException();
	}

	// The name of a delete's tombstone row (never read: its status is DELETED).
	private const string TombstoneName = "$StreamDeleted";

	private async Task InsertTombstoneAsync(Guid streamId, long head, long expected, DateTime now, CancellationToken cancellationToken)
	{
		EventTable table = Table;
		Guid key = Guid.CreateVersion7();

		// In the order of the placeholders: a provider that binds by position (Oracle) takes them in that order.
		var parameters = new SqlParameter[table.TombstoneParameters.Count];
		for (int i = 0; i < parameters.Length; i++)
		{
			string name = table.TombstoneParameters[i];
			parameters[i] = new SqlParameter
			{
				Name = name,
				Value = name switch
				{
					EventTable.TombstoneKey => key,
					EventTable.TombstoneVersion => head + 1,
					EventTable.TombstoneStatus => DeletedStatus,
					EventTable.TombstoneName => TombstoneName,
					EventTable.TombstoneData => "{}",
					EventTable.TombstoneCreated or EventTable.TombstoneDeleted => now,
					EventTable.TombstoneStream => streamId,
					EventTable.TombstoneHead => head,
					_ => throw new Diagnostics.UnreachableException($"The tombstone has no parameter '{name}'."),
				},
			};
		}

		int inserted = await _domainRepository.ExecuteAsync(table.Tombstone, parameters, cancellationToken).ConfigureAwait(false);

		// The head row went away since it was read (a hard delete).
		if (inserted != 1)
		{
			throw new EventStreamConcurrencyException(streamId, expected, actualVersion: null);
		}
	}

	// A refused insert of a stream's next version: a lost race is the concurrency exception, anything else is rethrown as
	// it is. Never returns.
	private async Task ThrowLostRaceAsync(Guid streamId, long expected, long current, InsertFailure failure, CancellationToken cancellationToken)
	{
		// The database already rolled back the whole transaction: the version cannot be read any more.
		if (failure.TransactionAborted)
		{
			throw new EventStreamConcurrencyException(streamId, expected, actualVersion: null, failure.Exception);
		}

		// The winner's version is compared as stored, and reported as GetStreamVersionAsync reports it: -1 once the stream
		// is soft-deleted (the version a retry is checked against).
		StreamHead? winner = await HeadAsync(streamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
		long actual = winner?.Version ?? -1;
		if (actual != current)
		{
			throw new EventStreamConcurrencyException(streamId, expected, winner?.Status == DeletedStatus ? -1 : actual, failure.Exception);
		}

		// A re-read sees the winner, except under a snapshot or while the winner still holds SQLite's write lock (see
		// LostRace): then the error itself says the version moved, to a version the re-read cannot show.
		if ((LostRace.ReadsASnapshot(_unitOfWork) || LostRace.IsBusy(failure.Exception))
			&& LostRace.IsReportedBy(failure.Exception, "2601"))
		{
			throw new EventStreamConcurrencyException(streamId, expected, actualVersion: null, failure.Exception);
		}

		ExceptionDispatchInfo.Throw(failure.Exception);
	}

	[LoggerMessage(Level = LogLevel.Error, Message = "Rolling back a failed stream delete failed; the delete's own failure is rethrown")]
	private static partial void LogRollbackFailed(ILogger logger, Exception exception);

	/// <inheritdoc/>
	public async Task<EnvelopeResult?> GetLatestSnapshotAsync(
		Guid ownerId,
		CancellationToken cancellationToken = default)
	{
		TDataEventSnapshot? last = await _snapshotRepository
			.QueryFirstOrDefaultAsync((SnapshotsStoreTheirVersion ? LatestSnapshotByVersion : LatestSnapshot).Bind(ownerId), cancellationToken)
			.ConfigureAwait(false);

		return last is null ? null : ToEnvelope(last);
	}

	private EnvelopeResult ToEnvelope(TDataEventSnapshot snapshot) => new()
	{
		Event = _snapshotConverter.ConvertDataToEvent(snapshot),
		EventId = snapshot.KeyId,
		EventName = snapshot.EventName,
		GlobalPosition = snapshot.Sequence,
		OccurredOn = StoredTime.ToOffset(snapshot.CreatedOn),
		StreamId = snapshot.OwnerId,
		StreamName = null,
		StreamVersion = snapshot.StreamVersion
	};

	/// <inheritdoc/>
	/// <remarks>The latest snapshot and the events after its stream version are two queries read at once (one round trip
	/// where the provider batches commands); when a newer snapshot is committed between the two, the events after the
	/// snapshot read are read again. A snapshot type that does not store its stream version reads them one after
	/// the other. A latest snapshot that cannot be read (an unknown memento name, a payload that no longer deserializes) is
	/// logged (Warning) and the whole stream is returned without it.</remarks>
	/// <exception cref="InvalidOperationException">The latest snapshot cannot be read and the stream was truncated: it
	/// cannot be rebuilt without that snapshot. The inner exception is the snapshot's read failure.</exception>
	public async Task<StreamFromSnapshot> ReadFromLatestSnapshotAsync(Guid streamId, CancellationToken cancellationToken = default)
	{
		if (!SnapshotsStoreTheirVersion)
		{
			TDataEventSnapshot? latest = await _snapshotRepository
				.QueryFirstOrDefaultAsync(LatestSnapshot.Bind(streamId), cancellationToken)
				.ConfigureAwait(false);
			EnvelopeResult? readable = null;
			if (latest is not null)
			{
				if (!TryToEnvelope(latest, out EnvelopeResult envelope, out Exception? failure))
				{
					return await ReadWithoutSnapshotAsync(latest, failure, cancellationToken).ConfigureAwait(false);
				}

				readable = envelope;
			}

			long from = readable is { Event: ISnapshotEvent { StreamVersion: >= 0 } taken } ? taken.StreamVersion + 1 : 0;
			return new StreamFromSnapshot(readable, await ReadEventsAsync(streamId, from, cancellationToken).ConfigureAwait(false));
		}

		IDataQuery<TDataEventSnapshot, TDataEventSnapshot> snapshotQuery = LatestSnapshotByVersion.Bind(streamId);
		IDataQuery<TDataEventDomain, TDataEventDomain> tailQuery = TailAfterLatestSnapshot.Bind(streamId);

		DataResults results = await _domainRepository
			.QueryAsync(cancellationToken, snapshotQuery, tailQuery)
			.ConfigureAwait(false);

		IReadOnlyList<TDataEventSnapshot> snapshots = results.Of(snapshotQuery);
		EnvelopeResult? snapshot = null;
		if (snapshots.Count > 0)
		{
			if (!TryToEnvelope(snapshots[0], out EnvelopeResult envelope, out Exception? failure))
			{
				return await ReadWithoutSnapshotAsync(snapshots[0], failure, cancellationToken).ConfigureAwait(false);
			}

			snapshot = envelope;
		}

		// The tail query reads the latest snapshot's version again: a newer snapshot committed between the two queries moves
		// it past the snapshot read, and the events after the snapshot read are then read again.
		long first = snapshots.Count > 0 && snapshots[0].StreamVersion >= 0 ? snapshots[0].StreamVersion + 1 : 0;
		IReadOnlyList<TDataEventDomain> tail = results.Of(tailQuery);
		if (tail.Count > 0 && tail[0].StreamVersion > first)
		{
			return new StreamFromSnapshot(snapshot, await ReadEventsAsync(streamId, first, cancellationToken).ConfigureAwait(false));
		}

		var events = new List<EnvelopeResult>(tail.Count);
		foreach (TDataEventDomain entity in tail)
		{
			events.Add(ToEnvelope(entity));
		}

		return new StreamFromSnapshot(snapshot, events);
	}

	/// <summary>
	/// The whole stream, read without its unreadable latest snapshot. A truncated stream (its first event after version 0)
	/// cannot be rebuilt without it: that is reported as the snapshot's failure, not as a hole in the stream.
	/// </summary>
	private async Task<StreamFromSnapshot> ReadWithoutSnapshotAsync(
		TDataEventSnapshot unreadable,
		Exception failure,
		CancellationToken cancellationToken)
	{
		List<EnvelopeResult> events = [];
		await foreach (EnvelopeResult envelope in ReadStreamAsync(
			new ReadStreamRequest { StreamId = unreadable.OwnerId, FromVersion = 0, MaxCount = 0 }, cancellationToken).ConfigureAwait(false))
		{
			// Known at the first event: the rest is not read.
			if (events.Count == 0 && envelope.StreamVersion is > 0 and long first)
			{
				throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
					$"The latest snapshot of stream {unreadable.OwnerId} ({unreadable.EventName}) cannot be read, and the stream was truncated before version {first}: it cannot be rebuilt without that snapshot. Make the snapshot readable again (register its memento type, keep its JSON shape)."),
					failure);
			}

			events.Add(envelope);
		}

		LogSnapshotUnreadable(_logger, failure, unreadable.OwnerId, unreadable.EventName);
		return new StreamFromSnapshot(null, events);
	}

	private async Task<List<EnvelopeResult>> ReadEventsAsync(Guid streamId, long fromVersion, CancellationToken cancellationToken)
	{
		List<EnvelopeResult> events = [];
		await foreach (EnvelopeResult envelope in ReadStreamAsync(
			new ReadStreamRequest { StreamId = streamId, FromVersion = fromVersion, MaxCount = 0 }, cancellationToken).ConfigureAwait(false))
		{
			events.Add(envelope);
		}

		return events;
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Any failure to read a snapshot falls back to a full replay, where it is logged or reported.")]
	private bool TryToEnvelope(
		TDataEventSnapshot snapshot,
		out EnvelopeResult envelope,
		[Diagnostics.CodeAnalysis.NotNullWhen(false)] out Exception? failure)
	{
		try
		{
			envelope = ToEnvelope(snapshot);
			failure = null;
			return true;
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			envelope = default;
			failure = exception;
			return false;
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "The latest snapshot of stream {StreamId} ({EventName}) cannot be read; the stream is replayed in full")]
	private static partial void LogSnapshotUnreadable(ILogger logger, Exception exception, Guid streamId, string eventName);

	/// <inheritdoc/>
	/// <remarks>A snapshot type that does not store its stream version is not pruned. One statement finds the oldest
	/// snapshot kept, one deletes those before it, in the active transaction when there is one.</remarks>
	public async Task PruneSnapshotsAsync(Guid ownerId, int keep, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
		if (!SnapshotsStoreTheirVersion)
		{
			return;
		}

		SnapshotMark? oldestKept = await _snapshotRepository
			.QueryFirstOrDefaultAsync(OldestSnapshotKept.Bind(ownerId, keep - 1), cancellationToken)
			.ConfigureAwait(false);
		if (oldestKept is null)
		{
			return;
		}

		long version = oldestKept.Version;
		long sequence = oldestKept.Sequence;
		await _snapshotRepository
			.DeleteAsync(
				DataQuery.For<TDataEventSnapshot>()
					.Where(s => s.OwnerId == ownerId
						&& s.Status != DeletedStatus
						&& (s.StreamVersion < version || (s.StreamVersion == version && s.Sequence < sequence)))
					.Build(),
				cancellationToken)
			.ConfigureAwait(false);
	}

	// Whether the snapshot rows have a StreamVersion column (IDataEventSnapshot.StreamVersion is -1 by default): the tail
	// after the latest snapshot can then be read with it.
	private static readonly bool SnapshotsStoreTheirVersion =
		DataRecords.TryGet(typeof(TDataEventSnapshot), out DataRecordMetadata? metadata)
		&& metadata.Columns.Any(column => column.PropertyName == nameof(IDataEventSnapshot.StreamVersion));

	/// <inheritdoc/>
	public async Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default) =>
		await GetStreamVersionCoreAsync(streamId, includeDeleted: false, cancellationToken).ConfigureAwait(false);

	/// <inheritdoc/>
	/// <remarks><inheritdoc path="/remarks"/> Reads in pages of at most 1 000 rows, one statement each.</remarks>
	/// <exception cref="NotSupportedException">The database is not SQL Server, PostgreSQL or SQLite.</exception>
	public async IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(
		ReadAllStreamsRequest request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		// MaxCount 0 or less means no limit.
		long remaining = request.MaxCount > 0 ? request.MaxCount : long.MaxValue;
		EventPosition after = request.After;
		while (remaining > 0)
		{
			int take = (int)Math.Min(remaining, ReadAllPageSize);
			List<GlobalRow<TDataEventDomain>> page = await ReadAllPageAsync(after, take, cancellationToken).ConfigureAwait(false);
			foreach (GlobalRow<TDataEventDomain> row in page)
			{
				yield return ToEnvelope(row.Entity) with { Position = row.Position };
			}

			if (page.Count < take)
			{
				yield break;
			}

			remaining -= page.Count;
			after = page[^1].Position;
		}
	}

	/// <summary>The quoted names of the domain record's table on the store's database.</summary>
	internal EventTable Table =>
		Tables.GetValue(_unitOfWork.ConnectionScope.Definition, static sql => EventTable.Of(DataRecords.Get<TDataEventDomain>(), sql));

	/// <summary>One page of the global read: the committed rows after <paramref name="after"/>, in commit order.</summary>
	internal async Task<List<GlobalRow<TDataEventDomain>>> ReadAllPageAsync(EventPosition after, int take, CancellationToken cancellationToken)
	{
		IEventStoreDialect sql = IEventStoreDialect.For(_unitOfWork.ConnectionScope.Dialect);
		DataRecordMetadata<TDataEventDomain> metadata = DataRecords.Get<TDataEventDomain>();
		DataRecordPlan? plan = null;

		var rows = new List<GlobalRow<TDataEventDomain>>(take);
		await foreach (GlobalRow<TDataEventDomain> row in _domainRepository
			.QueryRawAsync(
				sql.ReadAll(Table),
				reader =>
				{
					// The plan is built on the first row; the commit position is the last column.
					int last = reader.FieldCount - 1;
					plan ??= DataRecordPlan.Create(metadata, reader, 0, last);
					TDataEventDomain entity = metadata.Read(reader, plan);
					return new GlobalRow<TDataEventDomain>(entity, new EventPosition(reader.GetInt64(last), entity.Sequence));
				},
				sql.ReadAllParameters(after, take, DeletedStatus),
				cancellationToken)
			.ConfigureAwait(false))
		{
			rows.Add(row);
		}

		return rows;
	}

	/// <inheritdoc/>
	public async IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(
		ReadStreamRequest request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		IDataQuery<TDataEventDomain, TDataEventDomain> query = request.MaxCount > 0
			? StreamPage.Bind(request.StreamId, request.FromVersion, request.MaxCount)
			: StreamFrom.Bind(request.StreamId, request.FromVersion);

		await foreach (TDataEventDomain? entity in _domainRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			yield return ToEnvelope(entity);
		}
	}

	private EnvelopeResult ToEnvelope(TDataEventDomain entity) => new()
	{
		Event = _domainConverter.ConvertDataToEvent(entity),
		EventId = entity.KeyId,
		EventName = entity.EventName,
		GlobalPosition = entity.Sequence,
		OccurredOn = StoredTime.ToOffset(entity.CreatedOn),
		StreamId = entity.StreamId,
		StreamName = entity.StreamName,
		StreamVersion = entity.StreamVersion,
		CausationId = entity.CausationId,
		CorrelationId = entity.CorrelationId
	};

	/// <inheritdoc/>
	public async Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default)
	{
		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == streamId && e.Status != DeletedStatus)
			.Build();

		return await _domainRepository
			.ExistsAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks><inheritdoc path="/remarks"/> One statement deletes the events, in the active transaction when there is
	/// one: the store opens none. The clamp is read before that statement, so a stream hard-deleted and recreated in
	/// between would lose the new stream's first events: do not truncate a stream that may be recreated meanwhile.</remarks>
	/// <exception cref="InvalidOperationException">The stream has events and its latest snapshot is missing or cannot be restored
	/// (an unknown stream version or business version).</exception>
	public async Task TruncateStreamAsync(
		TruncateStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		// A soft-deleted stream (its tombstone and events DELETED) reads as missing: nothing to truncate.
		long currentVersion = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: false, cancellationToken)
			.ConfigureAwait(false);

		if (currentVersion == -1 || request.TruncateBeforeVersion <= 0)
		{
			return;
		}

		// Only events a snapshot covers can go: the aggregate is then rebuilt from the snapshot and the events after it. The
		// aggregate store restores the latest snapshot only when it is restorable; otherwise it replays the stream in full.
		TDataEventSnapshot? snapshot = SnapshotsStoreTheirVersion
			? await _snapshotRepository.QueryFirstOrDefaultAsync(LatestSnapshotByVersion.Bind(request.StreamId), cancellationToken).ConfigureAwait(false)
			: null;
		if (snapshot is null || !SnapshotRestore.IsRestorable(snapshot.StreamVersion, snapshot.BusinessVersion))
		{
			throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
				$"Stream {request.StreamId} has no restorable snapshot (a known stream version and business version): truncating it would leave a stream that cannot be read back."));
		}

		// The head row stays: it is the stream's version, the one the next append is checked against. The clamp is not
		// computed inside the DELETE: the head's would be a subquery on the table the DELETE writes, which MySQL refuses
		// (error 1093).
		long before = Math.Min(Math.Min(request.TruncateBeforeVersion, snapshot.StreamVersion + 1), currentVersion);
		await _domainRepository
			.DeleteAsync(
				DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == request.StreamId && e.StreamVersion < before).Build(),
				cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks><inheritdoc path="/remarks"/> The subscription polls; each poll runs in its own scope and unit of work
	/// when a scope factory is available, so the subscription outlives the scope that created it. Failures are logged
	/// and retried.</remarks>
	/// <exception cref="ArgumentOutOfRangeException">The polling interval is above <c>uint.MaxValue - 1</c> milliseconds
	/// (about 49.7 days, the longest <see cref="Task.Delay(TimeSpan)"/>).</exception>
	public IAsyncDisposable SubscribeToStream(
		SubscribeToStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		ThrowIfBeyondTaskDelay(request.PollingInterval);
		Guid streamId = request.StreamId;
		return new PollingSubscription<TDataEventDomain>(
			request.FromVersion - 1,
			(last, token) => PollAsync(StreamPoll.Bind(streamId, last), token),
			static e => e.StreamVersion,
			request.OnEvent,
			_domainConverter,
			request.PollingInterval,
			_logger,
			cancellationToken);
	}

	/// <inheritdoc/>
	/// <remarks><inheritdoc path="/remarks"/> Each poll runs in its own scope and unit of work when a scope factory is
	/// available, so the subscription outlives the scope that created it. Without one the polls use this store's unit of
	/// work, whose scope must then run nothing else while subscribed: a scope runs one operation at a time. Failures are
	/// logged.</remarks>
	/// <exception cref="ArgumentException">The name is empty, longer than 200 characters or starts with <c>$</c>, or the
	/// callback is missing.</exception>
	/// <exception cref="ArgumentNullException"><see cref="SubscriptionOptions.OnError"/> is <see langword="null"/>.
	/// </exception>
	/// <exception cref="ArgumentOutOfRangeException">The polling interval is above <c>uint.MaxValue - 1</c> milliseconds
	/// (about 49.7 days, the longest <see cref="Task.Delay(TimeSpan)"/>), <see cref="SubscriptionOptions.BatchSize"/> is
	/// below 1, or <see cref="SubscriptionOptions.LeaseDuration"/> is below 1 second or above <see cref="int.MaxValue"/>
	/// seconds.</exception>
	/// <exception cref="NotSupportedException">The database is not SQL Server, PostgreSQL or SQLite.</exception>
	public IAsyncDisposable SubscribeToAllStreams(
		SubscribeToAllStreamsRequest request,
		CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(request.Name, nameof(request));
		if (request.Name.Length > 200 || request.Name[0] == '$')
		{
			throw new ArgumentException("A subscription name has at most 200 characters and does not start with '$' (reserved).", nameof(request));
		}

		if (request.OnEvent is null)
		{
			throw new ArgumentException("The subscription needs its OnEvent callback.", nameof(request));
		}

		ThrowIfBeyondTaskDelay(request.PollingInterval);
		_ = IEventStoreDialect.For(_unitOfWork.ConnectionScope.Dialect);
		return new AllStreamsSubscription<TDataEventDomain, TDataEventSnapshot>(this, request, _logger, cancellationToken);
	}

	// A subscription waits its polling interval with Task.Delay, which takes at most uint.MaxValue - 1 milliseconds: a
	// longer wait would fault its loop.
	private static void ThrowIfBeyondTaskDelay(TimeSpan pollingInterval) =>
		ArgumentOutOfRangeException.ThrowIfGreaterThan(pollingInterval, TimeSpan.FromMilliseconds(uint.MaxValue - 1d), "request");

	// Each poll runs in its own scope and unit of work when a scope factory is available: the subscription outlives the
	// scope that created it, and does not share its connection with that scope's other commands.
	private Task<List<TDataEventDomain>> PollAsync(IDataQuery<TDataEventDomain, TDataEventDomain> query, CancellationToken cancellationToken) =>
		InScopeAsync((store, token) => ToListAsync(store._domainRepository, query, token), cancellationToken);

	private static async Task<List<TDataEventDomain>> ToListAsync(
		IDataRepository<TDataEventDomain> repository,
		IDataQuery<TDataEventDomain, TDataEventDomain> query,
		CancellationToken cancellationToken)
	{
		var entities = new List<TDataEventDomain>();
		await foreach (TDataEventDomain entity in repository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			entities.Add(entity);
		}

		return entities;
	}

	/// <summary>The events unit of work.</summary>
	internal IDataUnitOfWork UnitOfWork => _unitOfWork;

	/// <summary>The store's clock.</summary>
	internal TimeProvider Clock => _clock;

	/// <summary>The converter of the domain rows.</summary>
	internal IEventConverter<TDataEventDomain, IDomainEvent> DomainConverter => _domainConverter;

	/// <summary>
	/// Runs <paramref name="work"/> with the store of a fresh scope (or this store without a scope factory). The scope's
	/// store is resolved as this one was; a decorated or custom store falls back to a store over the events unit of work
	/// (AddXEventUnitOfWork), then the default one.
	/// </summary>
	internal async Task<T> InScopeAsync<T>(
		Func<EventStore<TDataEventDomain, TDataEventSnapshot>, CancellationToken, Task<T>> work,
		CancellationToken cancellationToken)
	{
		if (_scopeFactory is null)
		{
			return await work(this, cancellationToken).ConfigureAwait(false);
		}

		AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			EventStore<TDataEventDomain, TDataEventSnapshot> store =
				scope.ServiceProvider.GetService<IEventStore>() as EventStore<TDataEventDomain, TDataEventSnapshot>
				?? new EventStore<TDataEventDomain, TDataEventSnapshot>(
					scope.ServiceProvider.GetKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
						?? scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>(),
					_converterProvider,
					scopeFactory: null,
					logger: null,
					_clock);
			return await work(store, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>The position of the last committed event; <see cref="EventPosition.Start"/> on an empty store.</summary>
	internal async Task<EventPosition> ReadHeadAsync(CancellationToken cancellationToken)
	{
		IEventStoreDialect sql = IEventStoreDialect.For(_unitOfWork.ConnectionScope.Dialect);
		await foreach (EventPosition head in _domainRepository
			.QueryRawAsync(sql.Head(Table), static (DbDataReader reader) => new EventPosition(reader.GetInt64(0), reader.GetInt64(1)), parameters: null, cancellationToken)
			.ConfigureAwait(false))
		{
			return head;
		}

		return EventPosition.Start;
	}

	private async Task<long> GetStreamVersionCoreAsync(Guid streamId, bool includeDeleted, CancellationToken cancellationToken) =>
		(await HeadAsync(streamId, includeDeleted, cancellationToken).ConfigureAwait(false))?.Version ?? -1;

	private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

	private Task<StreamHead?> HeadAsync(Guid streamId, bool includeDeleted, CancellationToken cancellationToken) =>
		_domainRepository.QueryFirstOrDefaultAsync((includeDeleted ? HeadOfStream : HeadOfLiveStream).Bind(streamId), cancellationToken);

	/// <summary>The version and the status of a stream's last row.</summary>
	private sealed record StreamHead(long Version, string Status);

	/// <summary>A snapshot's place among its owner's snapshots.</summary>
	private sealed record SnapshotMark(long Version, long Sequence);
}
