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
using System.Diagnostics.CodeAnalysis;
using System.Events.DomainEvents;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

using Microsoft.Extensions.DependencyInjection;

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
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class EventStore<
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventDomain,
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventSnapshot> : IEventStore
	where TDataEventDomain : class, IDataEventDomain
	where TDataEventSnapshot : class, IDataEventSnapshot
{
	private readonly IDataRepository<TDataEventDomain> _domainRepository;
	private readonly IDataRepository<TDataEventSnapshot> _snapshotRepository;
	private readonly IEventConverter<TDataEventDomain, IDomainEvent> _domainConverter;
	private readonly IEventConverter<TDataEventSnapshot, ISnapshotEvent> _snapshotConverter;
	private readonly IServiceScopeFactory? _scopeFactory;

	/// <summary>
	/// Initializes a new instance of the EventStore class.
	/// </summary>
	/// <remarks>A store built this way cannot subscribe: a subscription reads through scopes of its own, and
	/// needs an <see cref="IServiceScopeFactory"/> to create them.</remarks>
	/// <param name="unitOfWork">The ADO.NET unit of work used to manage repositories and transactions.</param>
	/// <param name="converterProvider">The provider used to obtain event converters for domain and snapshot events.</param>
	public EventStore(IDataUnitOfWork unitOfWork, IEventConverterProvider converterProvider)
		: this(unitOfWork, converterProvider, null)
	{
	}

	/// <summary>
	/// Initializes a new instance of the EventStore class able to subscribe.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work used to manage repositories and transactions.</param>
	/// <param name="converterProvider">The provider used to obtain event converters for domain and snapshot events.</param>
	/// <param name="scopeFactory">Creates the scopes subscriptions read through, each with its own connection.</param>
	[ActivatorUtilitiesConstructor]
	public EventStore(IDataUnitOfWork unitOfWork, IEventConverterProvider converterProvider, IServiceScopeFactory? scopeFactory)
	{
		_scopeFactory = scopeFactory;
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(converterProvider);

		_domainRepository = unitOfWork.GetRepository<TDataEventDomain>();
		_snapshotRepository = unitOfWork.GetRepository<TDataEventSnapshot>();

		_domainConverter = converterProvider.GetEventConverter<TDataEventDomain, IDomainEvent>();
		_snapshotConverter = converterProvider.GetEventConverter<TDataEventSnapshot, ISnapshotEvent>();
	}

	/// <inheritdoc/>
	public async Task<AppendResult> AppendToStreamAsync(
		AppendRequest request,
		CancellationToken cancellationToken = default)
	{
		IDomainEvent[] batch = [.. request.Events.OfType<IDomainEvent>()];
		if (batch.Length == 0)
		{
			return AppendResult.Create(
				request.ExpectedVersion.GetValueOrDefault() + 1,
				request.ExpectedVersion.GetValueOrDefault());
		}

		// The current version is still read even though the unique index on (stream, version) rejects
		// a racing writer: an expected version *above* the current one would otherwise insert behind a
		// gap that no index detects. The read selects the version column of one row only.
		long current = await GetStreamVersionCoreAsync(request.StreamId, cancellationToken).ConfigureAwait(false);

		// No expected version means "append after whatever is there". Numbering from the expected
		// version's default (0) instead collided with the existing events of any non-empty stream.
		long expected = request.ExpectedVersion ?? current;
		if (current != expected)
		{
			throw new StreamConcurrencyException(request.StreamId, expected, current);
		}

		var entities = new List<TDataEventDomain>(capacity: batch.Length);
		long next = expected;

		foreach (IDomainEvent? @event in batch)
		{
			next++;

			IDomainEvent nextEvent = @event
				.WithStreamId(request.StreamId)
				.WithStreamVersion(next)
				.WithStreamName(@event.StreamName);

			TDataEventDomain entity = _domainConverter.ConvertEventToData(nextEvent);
			entities.Add(entity);
		}

		try
		{
			await _domainRepository.InsertAsync(entities, cancellationToken).ConfigureAwait(false);
		}
		catch (DbException exception)
		{
			if (await IsConcurrentAppendAsync(exception, request.StreamId, expected).ConfigureAwait(false))
			{
				throw new StreamConcurrencyException(request.StreamId, expected, actualVersion: null, exception);
			}

			throw;
		}

		Guid[] guids = [.. entities.ConvertAll(e => e.KeyId)];

		// First and last assigned versions. The arguments were passed as (last, expected), so every
		// caller read the last version as the first and the expected version as the last.
		return AppendResult.Create(guids, expected + 1, next);
	}

	/// <summary>
	/// Determines whether a failed insert was a concurrent append: another writer took the versions
	/// between the version read and the insert, and the unique index on (stream, version) rejected ours.
	/// </summary>
	/// <remarks>
	/// The SQLSTATE of a unique violation is recognised directly (PostgreSQL <c>23505</c>, the SQL
	/// standard integrity class <c>23000</c> used by MySQL). Providers that do not report one (SQL Server,
	/// SQLite) are answered by reading the version again; both keep a transaction usable after a
	/// constraint violation. PostgreSQL, which does not, always reports its SQLSTATE; any other failure of
	/// the check leaves the original exception to surface.
	/// </remarks>
	private async Task<bool> IsConcurrentAppendAsync(DbException exception, Guid streamId, long expected)
	{
		if (exception.SqlState is "23505" or "23000")
		{
			return true;
		}

		try
		{
			return await GetStreamVersionCoreAsync(streamId, CancellationToken.None).ConfigureAwait(false) != expected;
		}
#pragma warning disable CA1031 // A failed check must not replace the original exception.
		catch
#pragma warning restore CA1031
		{
			return false;
		}
	}

	/// <inheritdoc/>
	public async Task AppendSnapshotAsync(
		ISnapshotEvent @event,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		TDataEventSnapshot entity = _snapshotConverter.ConvertEventToData(@event);
		await _snapshotRepository.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <para>The stream's snapshots are deleted with it. They used to be left behind, and the aggregate was
	/// restored from its last snapshot as though the stream still existed.</para>
	/// <para>A soft-deleted stream is hidden from every read — <see cref="ReadStreamAsync"/>,
	/// <see cref="ReadAllStreamsAsync"/>, <see cref="StreamExistsAsync"/>, the subscriptions and the snapshot
	/// lookup — while its rows stay in the store. Its version is kept: appending to it again continues after
	/// the deleted events, which remain hidden. Soft deletion used to change the status only, and every read
	/// still returned the stream.</para>
	/// </remarks>
	public async Task DeleteStreamAsync(
		DeleteStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		Guid streamId = request.StreamId;

		if (request.HardDelete)
		{
			await _domainRepository
				.DeleteAsync(DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == streamId).Build(), cancellationToken)
				.ConfigureAwait(false);

			await _snapshotRepository
				.DeleteAsync(DataQuery.For<TDataEventSnapshot>().Where(e => e.OwnerId == streamId).Build(), cancellationToken)
				.ConfigureAwait(false);

			return;
		}

		DateTime now = DateTime.UtcNow;

		// Rows deleted earlier keep the time they were deleted.
		await _domainRepository
			.UpdateAsync(
				DataQuery.For<TDataEventDomain>()
					.Where(e => e.StreamId == streamId && e.Status != nameof(EventStatus.DELETED))
					.Build(),
				DataUpdater.For<TDataEventDomain>()
					.SetProperty(e => e.Status, nameof(EventStatus.DELETED))
					.SetProperty(e => e.DeletedOn, now)
					.SetProperty(e => e.UpdatedOn, now),
				cancellationToken)
			.ConfigureAwait(false);

		await _snapshotRepository
			.UpdateAsync(
				DataQuery.For<TDataEventSnapshot>()
					.Where(e => e.OwnerId == streamId && e.Status != nameof(EventStatus.DELETED))
					.Build(),
				DataUpdater.For<TDataEventSnapshot>()
					.SetProperty(e => e.Status, nameof(EventStatus.DELETED))
					.SetProperty(e => e.DeletedOn, now)
					.SetProperty(e => e.UpdatedOn, now),
				cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <para>A snapshot is a cache of the stream: one that cannot be read — written before 10.1, or whose memento
	/// type can no longer be resolved or deserialized — is treated as absent, so that the aggregate is rebuilt
	/// from its events and the next snapshot replaces it.</para>
	/// <para><see cref="EnvelopeResult.StreamVersion"/> is the version of the stream the snapshot was taken at.
	/// It used to hold the snapshot's own table position.</para>
	/// </remarks>
	public async Task<EnvelopeResult?> GetLatestSnapshotAsync(
		Guid ownerId,
		CancellationToken cancellationToken = default)
	{
		DataQuery<TDataEventSnapshot, TDataEventSnapshot> query = DataQuery
			.For<TDataEventSnapshot>()
			.Where(e => e.OwnerId == ownerId && e.Status != nameof(EventStatus.DELETED) && e.StreamVersion != null)
			.OrderByDescending(e => e.Sequence)
			.Take(1)
			.Build();

		TDataEventSnapshot? last = await _snapshotRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);

		if (last == null)
		{
			return null;
		}

		ISnapshotEvent snapshot;
		try
		{
			snapshot = _snapshotConverter.ConvertDataToEvent(last);
		}
		catch (InvalidOperationException)
		{
			return null;
		}

		return new EnvelopeResult
		{
			Event = snapshot,
			EventId = last.KeyId,
			EventName = last.EventName,
			GlobalPosition = last.Sequence,
			OccurredOn = last.CreatedOn,
			StreamId = last.OwnerId,
			StreamName = null,
			StreamVersion = snapshot.StreamVersion,
			CausationId = last.CausationId,
			CorrelationId = last.CorrelationId
		};
	}

	/// <inheritdoc/>
	public async Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default) =>
		await GetStreamVersionCoreAsync(streamId, cancellationToken).ConfigureAwait(false);

	/// <inheritdoc/>
	/// <remarks>
	/// <para>Events are returned in position order as committed when the query runs. A transaction that
	/// committed after a later position was read fills a gap behind the reader; to follow the log as it
	/// grows, use <see cref="SubscribeToAllStreams"/>, which waits for such gaps.</para>
	/// <para>A <see cref="ReadAllStreamsRequest.MaxCount"/> of zero reads without limit, as documented; it used
	/// to read nothing.</para>
	/// </remarks>
	public async IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(
		ReadAllStreamsRequest request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		long fromPosition = request.FromPosition;
		DataQueryBuilder<TDataEventDomain> builder = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.Sequence > fromPosition && e.Status != nameof(EventStatus.DELETED))
			.OrderBy(e => e.Sequence);

		if (request.MaxCount > 0)
		{
			builder = builder.Take(request.MaxCount);
		}

		await foreach (TDataEventDomain? entity in _domainRepository.QueryAsync(builder.Build(), cancellationToken).ConfigureAwait(false))
		{
			yield return ToEnvelope(entity);
		}
	}

	/// <summary>
	/// Reads the log after <paramref name="afterPosition"/>, soft-deleted events included — without their
	/// payload converted — so that a subscription can tell a deleted event from a gap left by a transaction
	/// not yet committed.
	/// </summary>
	internal async Task<List<LogEntry>> ReadLogAsync(long afterPosition, int maxCount, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.Sequence > afterPosition)
			.OrderBy(e => e.Sequence)
			.Take(maxCount)
			.Build();

		var entries = new List<LogEntry>();
		await foreach (TDataEventDomain entity in _domainRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			entries.Add(entity.Status == nameof(EventStatus.DELETED)
				? new LogEntry(entity.Sequence, entity.CreatedOn, null)
				: new LogEntry(entity.Sequence, entity.CreatedOn, (IDomainEvent)ToEnvelope(entity).Event));
		}

		return entries;
	}

	private EnvelopeResult ToEnvelope(TDataEventDomain entity) => new()
	{
		Event = _domainConverter.ConvertDataToEvent(entity),
		EventId = entity.KeyId,
		EventName = entity.EventName,
		GlobalPosition = entity.Sequence,
		OccurredOn = entity.CreatedOn,
		StreamId = entity.StreamId,
		StreamName = entity.StreamName,
		StreamVersion = entity.StreamVersion,
		CausationId = entity.CausationId,
		CorrelationId = entity.CorrelationId
	};

	/// <inheritdoc/>
	public async IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(
		ReadStreamRequest request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		Guid streamId = request.StreamId;
		long fromVersion = request.FromVersion;
		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == streamId && e.StreamVersion > fromVersion && e.Status != nameof(EventStatus.DELETED))
			.OrderBy(e => e.StreamVersion)
			.Take(request.MaxCount)
			.Build();

		await foreach (TDataEventDomain? entity in _domainRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			yield return ToEnvelope(entity);
		}
	}

	/// <inheritdoc/>
	public async Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default)
	{
		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == streamId && e.Status != nameof(EventStatus.DELETED))
			.Build();

		return await _domainRepository
			.ExistsAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	public async Task TruncateStreamAsync(
		TruncateStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		// No version pre-read: deleting from an empty stream deletes nothing.
		Guid streamId = request.StreamId;
		long truncateBefore = request.TruncateBeforeVersion;
		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == streamId && e.StreamVersion < truncateBefore)
			.Build();

		await _domainRepository
			.DeleteAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks>ADO.NET has no change notification: the subscription polls, through scopes of its own. See
	/// <see cref="SubscribeToStreamRequest.OnError"/> for how failures are reported.</remarks>
	/// <exception cref="InvalidOperationException">The store was built without an <see cref="IServiceScopeFactory"/>.</exception>
	public IAsyncDisposable SubscribeToStream(
		SubscribeToStreamRequest request,
		CancellationToken cancellationToken = default) =>
		new StreamSubscription(RequireScopeFactory(), request, cancellationToken);

	/// <inheritdoc/>
	/// <remarks>ADO.NET has no change notification: the subscription polls, through scopes of its own, and waits
	/// for positions left behind by transactions not yet committed (see
	/// <see cref="SubscribeToAllStreamsRequest.GapTimeout"/>).</remarks>
	/// <exception cref="InvalidOperationException">The store was built without an <see cref="IServiceScopeFactory"/>.</exception>
	public IAsyncDisposable SubscribeToAllStreams(
		SubscribeToAllStreamsRequest request,
		CancellationToken cancellationToken = default) =>
		new AllStreamsSubscription<TDataEventDomain, TDataEventSnapshot>(RequireScopeFactory(), request, cancellationToken);

	private IServiceScopeFactory RequireScopeFactory() =>
		_scopeFactory ?? throw new InvalidOperationException(
			"This event store was built without an IServiceScopeFactory, which subscriptions need to read through " +
			"scopes of their own. Resolve it from the container, or pass one to the constructor.");

	/// <summary>
	/// Returns the version of the last event of the stream, or <c>-1</c> for an empty stream.
	/// </summary>
	/// <remarks>
	/// One row, one column. The previous query had no limit and selected every column: each append
	/// transferred the whole stream, event payloads included, to read a single number.
	/// </remarks>
	private async Task<long> GetStreamVersionCoreAsync(Guid streamId, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventDomain, long> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == streamId)
			.OrderByDescending(e => e.StreamVersion)
			.Take(1)
			.Select(e => e.StreamVersion);

		await foreach (long version in _domainRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			return version;
		}

		return -1;
	}
}

/// <summary>
/// An entry of the event log as a subscription reads it: its position, when it was written, and its event —
/// <see langword="null"/> when the event belongs to a soft-deleted stream.
/// </summary>
internal readonly record struct LogEntry(long Position, DateTime CreatedOn, IDomainEvent? Event);

/// <summary>
/// The polling loop shared by the subscriptions.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Each poll reads through its own service scope — its own unit of work and connection — resolving the
/// event store as the application registered it. The subscriptions used to poll through the repository of the
/// store that created them: the request's connection, used from a background task after the request had moved
/// on or ended.</item>
/// <item>The loop starts on the thread pool, not synchronously on the caller's thread.</item>
/// <item>A transient database failure is retried at the next poll. Any other failure stops the subscription and
/// is reported to the request's <c>OnError</c> callback, or rethrown by <see cref="DisposeAsync"/> when there is
/// none. It used to end the loop silently.</item>
/// <item>Disposing twice is harmless; the second disposal used to throw.</item>
/// </list>
/// </remarks>
internal abstract class PollingSubscription : IAsyncDisposable
{
	private readonly CancellationTokenSource _cts;
	private readonly Func<Exception, ValueTask>? _onError;
	private Task _loop = Task.CompletedTask;
	private Exception? _failure;
	private int _disposed;

	protected PollingSubscription(
		IServiceScopeFactory scopeFactory,
		TimeSpan pollingInterval,
		Func<Exception, ValueTask>? onError,
		CancellationToken cancellationToken)
	{
		ScopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pollingInterval, TimeSpan.Zero);
		PollingInterval = pollingInterval;
		_onError = onError;
		_cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
	}

	protected IServiceScopeFactory ScopeFactory { get; }

	protected TimeSpan PollingInterval { get; }

	/// <summary>
	/// Starts the loop. Called once, at the end of the derived constructor.
	/// </summary>
	protected void Start() => _loop = Task.Run(RunAsync);

	/// <summary>
	/// Delivers what is available and returns whether it made progress; the loop waits
	/// <see cref="PollingInterval"/> before the next poll when it did not.
	/// </summary>
	protected abstract Task<bool> PollAsync(CancellationToken cancellationToken);

	private async Task RunAsync()
	{
		CancellationToken token = _cts.Token;

		try
		{
			while (!token.IsCancellationRequested)
			{
				bool progressed;
				try
				{
					progressed = await PollAsync(token).ConfigureAwait(false);
				}
				catch (DbException exception) when (exception.IsTransientFailure())
				{
					progressed = false;
				}

				if (!progressed)
				{
					await Task.Delay(PollingInterval, token).ConfigureAwait(false);
				}
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			// Disposed or cancelled.
		}
#pragma warning disable CA1031 // Reported to OnError, or rethrown by DisposeAsync.
		catch (Exception exception)
#pragma warning restore CA1031
		{
			await ReportAsync(exception).ConfigureAwait(false);
		}
	}

	private async Task ReportAsync(Exception exception)
	{
		if (_onError is null)
		{
			_failure = exception;
			return;
		}

		try
		{
			await _onError(exception).ConfigureAwait(false);
		}
#pragma warning disable CA1031 // A failing error callback must not hide the original failure.
		catch (Exception callbackFailure)
#pragma warning restore CA1031
		{
			_failure = new AggregateException(exception, callbackFailure);
		}
	}

	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		try
		{
			await _cts.CancelAsync().ConfigureAwait(false);
			await _loop.ConfigureAwait(false);
		}
		finally
		{
			_cts.Dispose();
		}

		if (_failure is not null)
		{
			ExceptionDispatchInfo.Throw(_failure);
		}
	}
}

/// <summary>
/// Polling-based stream subscription for ADO.NET.
/// </summary>
/// <remarks>Stream versions are contiguous and committed in order (appending one requires the previous), so
/// the stream is followed by version.</remarks>
internal sealed class StreamSubscription : PollingSubscription
{
	private const int BatchSize = 100;

	private readonly SubscribeToStreamRequest _request;
	private long _lastVersion;

	public StreamSubscription(IServiceScopeFactory scopeFactory, SubscribeToStreamRequest request, CancellationToken cancellationToken)
		: base(scopeFactory, request.PollingInterval, request.OnError, cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request.OnEvent);
		_request = request;
		_lastVersion = request.FromVersion - 1;
		Start();
	}

	protected override async Task<bool> PollAsync(CancellationToken cancellationToken)
	{
		var batch = new List<EnvelopeResult>(BatchSize);

		// The scope — and its connection — is released before the events are handed out.
		AsyncServiceScope scope = ScopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
			var read = new ReadStreamRequest { StreamId = _request.StreamId, FromVersion = _lastVersion, MaxCount = BatchSize };

			await foreach (EnvelopeResult envelope in store.ReadStreamAsync(read, cancellationToken).ConfigureAwait(false))
			{
				batch.Add(envelope);
			}
		}

		foreach (EnvelopeResult envelope in batch)
		{
			await _request.OnEvent((IDomainEvent)envelope.Event).ConfigureAwait(false);
			_lastVersion = envelope.StreamVersion ?? _lastVersion + 1;
		}

		return batch.Count > 0;
	}
}

/// <summary>
/// Polling-based all-streams subscription for ADO.NET.
/// </summary>
/// <remarks>
/// <para>Positions are allocated when a row is inserted, and a transaction may commit after a later position
/// has been read: following the log by position alone skipped that event for good. The subscription stops at
/// a gap and waits until the missing position appears, or until the gap is older than
/// <see cref="SubscribeToAllStreamsRequest.GapTimeout"/> — measured both from when the gap was first seen and
/// from when the event after it was written — and is then taken as a rolled-back transaction.</para>
/// <para>Events of soft-deleted streams are skipped without waiting: they are read, not delivered.</para>
/// </remarks>
internal sealed class AllStreamsSubscription<
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventDomain,
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventSnapshot>
	: PollingSubscription
	where TDataEventDomain : class, IDataEventDomain
	where TDataEventSnapshot : class, IDataEventSnapshot
{
	private const int BatchSize = 100;

	private readonly SubscribeToAllStreamsRequest _request;
	private long _lastPosition;
	private long _gapSince;

	public AllStreamsSubscription(IServiceScopeFactory scopeFactory, SubscribeToAllStreamsRequest request, CancellationToken cancellationToken)
		: base(scopeFactory, request.PollingInterval, request.OnError, cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request.OnEvent);
		ArgumentOutOfRangeException.ThrowIfLessThan(request.GapTimeout, TimeSpan.Zero);
		_request = request;

		// Positions start at 1: reading from the beginning must not wait for a position 0 that never comes.
		_lastPosition = Math.Max(request.FromPosition, 1) - 1;
		Start();
	}

	[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The event store type is annotated RequiresDynamicCode.")]
	protected override async Task<bool> PollAsync(CancellationToken cancellationToken)
	{
		List<LogEntry> batch;

		AsyncServiceScope scope = ScopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
			batch = store is EventStore<TDataEventDomain, TDataEventSnapshot> eventStore
				? await eventStore.ReadLogAsync(_lastPosition, BatchSize, cancellationToken).ConfigureAwait(false)
				: await ReadThroughContractAsync(store, cancellationToken).ConfigureAwait(false);
		}

		bool progressed = false;

		foreach (LogEntry entry in batch)
		{
			if (entry.Position > _lastPosition + 1 && !GapSettled(entry))
			{
				break;
			}

			_gapSince = 0;

			if (entry.Event is { } domainEvent)
			{
				await _request.OnEvent(domainEvent).ConfigureAwait(false);
			}

			_lastPosition = entry.Position;
			progressed = true;
		}

		return progressed;
	}

	/// <summary>
	/// Reads through the public contract when the registered store is not this implementation (a decorator,
	/// say): events of soft-deleted streams are then invisible, and their positions wait out the gap timeout.
	/// </summary>
	private async Task<List<LogEntry>> ReadThroughContractAsync(IEventStore store, CancellationToken cancellationToken)
	{
		var entries = new List<LogEntry>(BatchSize);
		var read = new ReadAllStreamsRequest { FromPosition = _lastPosition, MaxCount = BatchSize };

		await foreach (EnvelopeResult envelope in store.ReadAllStreamsAsync(read, cancellationToken).ConfigureAwait(false))
		{
			entries.Add(new LogEntry(envelope.GlobalPosition, envelope.OccurredOn.UtcDateTime, (IDomainEvent)envelope.Event));
		}

		return entries;
	}

	private bool GapSettled(LogEntry next)
	{
		long now = Stopwatch.GetTimestamp();
		if (_gapSince == 0)
		{
			_gapSince = now;
		}

		DateTime writtenOn = next.CreatedOn.Kind == DateTimeKind.Unspecified
			? DateTime.SpecifyKind(next.CreatedOn, DateTimeKind.Utc)
			: next.CreatedOn.ToUniversalTime();

		return Stopwatch.GetElapsedTime(_gapSince, now) >= _request.GapTimeout
			|| DateTime.UtcNow - writtenOn >= _request.GapTimeout;
	}
}
