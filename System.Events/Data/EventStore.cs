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
using System.Events.DomainEvents;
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
public sealed class EventStore<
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
	private readonly ILogger _logger;
	// Stamps CreatedOn and DeletedOn, and computes the all-streams commit lag: one clock for both.
	private readonly TimeProvider _clock;
	private const string DeletedStatus = nameof(EventStatus.DELETED);

	/// <summary>
	/// Initializes a new instance of the EventStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work used to manage repositories and transactions.</param>
	/// <param name="converterProvider">The provider used to obtain event converters for domain and snapshot events.</param>
	/// <param name="scopeFactory">The factory for the scope each subscription poll runs in; without it, subscriptions use
	/// this store's unit of work (and end with its scope).</param>
	/// <param name="logger">The logger for subscription failures; none when <see langword="null"/>.</param>
	/// <param name="timeProvider">The clock that stamps <c>CreatedOn</c> and <c>DeletedOn</c>, and that the all-streams
	/// commit lag compares them with; <see cref="TimeProvider.System"/> when <see langword="null"/>.</param>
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
		_scopeFactory = scopeFactory;
		_logger = (ILogger?)logger ?? NullLogger.Instance;
		_clock = timeProvider ?? TimeProvider.System;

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
		IEvent[] events = [.. request.Events];
		if (Array.Exists(events, static @event => @event is not IDomainEvent))
		{
			throw new ArgumentException("Only domain events can be appended to a stream.", nameof(request));
		}

		IDomainEvent[] batch = [.. events.Cast<IDomainEvent>()];

		// Soft-deleted rows keep their versions (the unique (StreamId, StreamVersion) index), so the latest row, deleted or
		// not, gives the stream's version; a deleted latest row means the stream is a tombstone.
		TDataEventDomain? latest = await LatestRowAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
		long current = latest?.StreamVersion ?? -1;
		if (batch.Length == 0)
		{
			long unchanged = request.ExpectedVersion ?? current;
			return AppendResult.Create(unchanged + 1, unchanged);
		}

		if (latest?.Status == DeletedStatus)
		{
			throw new EventStreamDeletedException(request.StreamId);
		}

		if (request.ExpectedVersion is { } expectedVersion && current != expectedVersion)
		{
			throw new EventStreamConcurrencyException(request.StreamId, expectedVersion, current);
		}

		var entities = new List<TDataEventDomain>(capacity: batch.Length);
		DateTime now = UtcNow;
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
			entities.Add(entity);
		}

		// The unique (StreamId, StreamVersion) index raises 2601 on SQL Server.
		if (await SavepointInsert.TryInsertAsync(_unitOfWork, _domainRepository, entities, "2601", cancellationToken).ConfigureAwait(false)
			is { } failure)
		{
			// A lost race: another writer appended since the version was read, and the unique (StreamId, StreamVersion)
			// index refused this batch. Any other failure is rethrown as it is. The database already rolled back the whole
			// transaction: the version cannot be read any more.
			if (failure.TransactionAborted)
			{
				throw new EventStreamConcurrencyException(request.StreamId, request.ExpectedVersion ?? current, actualVersion: null, failure.Exception);
			}

			long actual = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);

			if (actual != current)
			{
				throw new EventStreamConcurrencyException(request.StreamId, request.ExpectedVersion ?? current, actual, failure.Exception);
			}

			// A re-read sees the winner, except under a snapshot (see LostRace): then the error itself says the version moved,
			// to a version the snapshot cannot show.
			if (LostRace.ReadsASnapshot(_unitOfWork) && LostRace.IsReportedBy(failure.Exception, "2601"))
			{
				throw new EventStreamConcurrencyException(request.StreamId, request.ExpectedVersion ?? current, actualVersion: null, failure.Exception);
			}

			ExceptionDispatchInfo.Throw(failure.Exception);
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
		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == request.StreamId)
			.Build();

		if (request.HardDelete)
		{
			await _domainRepository
				.DeleteAsync(query, cancellationToken)
				.ConfigureAwait(false);

			// A snapshot left behind would restore the deleted aggregate.
			DataQuery<TDataEventSnapshot, TDataEventSnapshot> snapshots = DataQuery
				.For<TDataEventSnapshot>()
				.Where(e => e.OwnerId == request.StreamId)
				.Build();
			await _snapshotRepository
				.DeleteAsync(snapshots, cancellationToken)
				.ConfigureAwait(false);
		}
		else
		{
			DateTime now = UtcNow;
			DataUpdater<TDataEventDomain> updater = DataUpdater
				.For<TDataEventDomain>()
				.SetProperty(e => e.Status, DeletedStatus)
				.SetProperty(e => e.DeletedOn, now);

			await _domainRepository
				.UpdateAsync(query, updater, cancellationToken)
				.ConfigureAwait(false);

			// A visible snapshot would restore the deleted aggregate.
			DataQuery<TDataEventSnapshot, TDataEventSnapshot> snapshots = DataQuery
				.For<TDataEventSnapshot>()
				.Where(e => e.OwnerId == request.StreamId)
				.Build();
			DataUpdater<TDataEventSnapshot> hideSnapshots = DataUpdater
				.For<TDataEventSnapshot>()
				.SetProperty(e => e.Status, DeletedStatus)
				.SetProperty(e => e.DeletedOn, now);
			await _snapshotRepository
				.UpdateAsync(snapshots, hideSnapshots, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc/>
	public async Task<EnvelopeResult?> GetLatestSnapshotAsync(
		Guid ownerId,
		CancellationToken cancellationToken = default)
	{
		DataQuery<TDataEventSnapshot, TDataEventSnapshot> query = DataQuery
			.For<TDataEventSnapshot>()
			.Where(e => e.OwnerId == ownerId && e.Status != DeletedStatus)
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

		return new EnvelopeResult
		{
			Event = _snapshotConverter.ConvertDataToEvent(last),
			EventId = last.KeyId,
			EventName = last.EventName,
			GlobalPosition = last.Sequence,
			OccurredOn = StoredTime.ToOffset(last.CreatedOn),
			StreamId = last.OwnerId,
			StreamName = null,
			StreamVersion = last.StreamVersion
		};
	}

	/// <inheritdoc/>
	public async Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default) =>
		await GetStreamVersionCoreAsync(streamId, includeDeleted: false, cancellationToken).ConfigureAwait(false);

	/// <inheritdoc/>
	public async IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(
		ReadAllStreamsRequest request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		DataQueryBuilder<TDataEventDomain> builder = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.Sequence >= request.FromPosition && e.Status != DeletedStatus)
			.OrderBy(e => e.Sequence);

		// MaxCount 0 means no limit.
		DataQuery<TDataEventDomain, TDataEventDomain> query = (request.MaxCount > 0 ? builder.Take(request.MaxCount) : builder).Build();

		await foreach (TDataEventDomain? entity in _domainRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			yield return new EnvelopeResult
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
		}
	}

	/// <inheritdoc/>
	public async IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(
		ReadStreamRequest request,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		DataQueryBuilder<TDataEventDomain> builder = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == request.StreamId && e.StreamVersion >= request.FromVersion && e.Status != DeletedStatus)
			.OrderBy(e => e.StreamVersion);
		DataQuery<TDataEventDomain, TDataEventDomain> query = (request.MaxCount > 0 ? builder.Take(request.MaxCount) : builder).Build();

		await foreach (TDataEventDomain? entity in _domainRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			yield return new EnvelopeResult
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
		}
	}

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
	public async Task TruncateStreamAsync(
		TruncateStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		long currentVersion = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: false, cancellationToken)
			.ConfigureAwait(false);

		if (currentVersion == -1)
		{
			return;
		}

		DataQuery<TDataEventDomain, TDataEventDomain> query = DataQuery
			.For<TDataEventDomain>()
			.Where(e => e.StreamId == request.StreamId && e.StreamVersion < request.TruncateBeforeVersion)
			.Build();

		await _domainRepository
			.DeleteAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks>The subscription polls; each poll runs in its own scope and unit of work when a scope factory is
	/// available, so the subscription outlives the scope that created it. Failures are logged and retried.</remarks>
	public IAsyncDisposable SubscribeToStream(
		SubscribeToStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		Guid streamId = request.StreamId;
		return new PollingSubscription<TDataEventDomain>(
			request.FromVersion - 1,
			(last, token) => PollAsync(
				DataQuery
					.For<TDataEventDomain>()
					.Where(e => e.StreamId == streamId && e.StreamVersion > last && e.Status != DeletedStatus)
					.OrderBy(e => e.StreamVersion)
					.Take(100)
					.Build(),
				token),
			static e => e.StreamVersion,
			request.OnEvent,
			_domainConverter,
			request.PollingInterval,
			_logger,
			cancellationToken);
	}

	/// <inheritdoc/>
	/// <remarks>As <see cref="SubscribeToStream"/>; an event is delivered only
	/// <see cref="SubscribeToAllStreamsRequest.CommitLag"/> after it was stored.</remarks>
	public IAsyncDisposable SubscribeToAllStreams(
		SubscribeToAllStreamsRequest request,
		CancellationToken cancellationToken = default)
	{
		TimeSpan commitLag = request.CommitLag;
		return new PollingSubscription<TDataEventDomain>(
			request.FromPosition - 1,
			(last, token) =>
			{
				DateTime cutoff = _clock.GetUtcNow().UtcDateTime - commitLag;
				return PollAsync(
					DataQuery
						.For<TDataEventDomain>()
						.Where(e => e.Sequence > last && e.Status != DeletedStatus && e.CreatedOn <= cutoff)
						.OrderBy(e => e.Sequence)
						.Take(100)
						.Build(),
					token);
			},
			static e => e.Sequence,
			request.OnEvent,
			_domainConverter,
			request.PollingInterval,
			_logger,
			cancellationToken);
	}

	// Each poll runs in its own scope and unit of work when a scope factory is available: the subscription outlives the
	// scope that created it, and does not share its connection with that scope's other commands. The poll's store is
	// resolved as this one was, so it reads through the unit of work the store is registered with; a decorated or custom
	// store falls back to the events unit of work (AddXEventUnitOfWork), then to the default one.
	private async Task<List<TDataEventDomain>> PollAsync(
		DataQuery<TDataEventDomain, TDataEventDomain> query,
		CancellationToken cancellationToken)
	{
		if (_scopeFactory is null)
		{
			return await ToListAsync(_domainRepository, query, cancellationToken).ConfigureAwait(false);
		}

		AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			IDataRepository<TDataEventDomain> repository =
				scope.ServiceProvider.GetService<IEventStore>() is EventStore<TDataEventDomain, TDataEventSnapshot> store
					? store._domainRepository
					: (scope.ServiceProvider.GetKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
						?? scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>()).GetRepository<TDataEventDomain>();
			return await ToListAsync(repository, query, cancellationToken).ConfigureAwait(false);
		}

		static async Task<List<TDataEventDomain>> ToListAsync(
			IDataRepository<TDataEventDomain> repository,
			DataQuery<TDataEventDomain, TDataEventDomain> query,
			CancellationToken cancellationToken)
		{
			var entities = new List<TDataEventDomain>();
			await foreach (TDataEventDomain entity in repository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
			{
				entities.Add(entity);
			}

			return entities;
		}
	}

	private async Task<long> GetStreamVersionCoreAsync(Guid streamId, bool includeDeleted, CancellationToken cancellationToken) =>
		(await LatestRowAsync(streamId, includeDeleted, cancellationToken).ConfigureAwait(false))?.StreamVersion ?? -1;

	private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

	private async Task<TDataEventDomain?> LatestRowAsync(Guid streamId, bool includeDeleted, CancellationToken cancellationToken)
	{
		DataQueryBuilder<TDataEventDomain> builder = includeDeleted
			? DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == streamId)
			: DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == streamId && e.Status != DeletedStatus);
		DataQuery<TDataEventDomain, TDataEventDomain> query = builder
			.OrderByDescending(e => e.StreamVersion)
			.Build();

		return await _domainRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}
}
