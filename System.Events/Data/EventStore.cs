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
	private const string DeletedStatus = nameof(EventStatus.DELETED);

	/// <summary>
	/// Initializes a new instance of the EventStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work used to manage repositories and transactions.</param>
	/// <param name="converterProvider">The provider used to obtain event converters for domain and snapshot events.</param>
	public EventStore(IDataUnitOfWork unitOfWork, IEventConverterProvider converterProvider)
	{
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
		IEvent[] events = [.. request.Events];
		if (Array.Exists(events, static @event => @event is not IDomainEvent))
		{
			throw new ArgumentException("Only domain events can be appended to a stream.", nameof(request));
		}

		IDomainEvent[] batch = [.. events.Cast<IDomainEvent>()];

		// Numbering continues after soft-deleted events: their rows keep their versions.
		long current = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
		if (batch.Length == 0)
		{
			long unchanged = request.ExpectedVersion ?? current;
			return AppendResult.Create(unchanged + 1, unchanged);
		}

		if (request.ExpectedVersion.HasValue && current != request.ExpectedVersion)
		{
			throw new InvalidOperationException(
				$"Concurrency violation for aggregate {request.StreamId}. " +
				$"Expected version {request.ExpectedVersion} but found {current}.");
		}

		var entities = new List<TDataEventDomain>(capacity: batch.Length);
		long first = (request.ExpectedVersion ?? current) + 1;
		long next = first - 1;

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

		await _domainRepository.InsertAsync(entities, cancellationToken).ConfigureAwait(false);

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
			DataUpdater<TDataEventDomain> updater = DataUpdater
				.For<TDataEventDomain>()
				.SetProperty(e => e.Status, DeletedStatus)
				.SetProperty(e => e.DeletedOn, DateTime.UtcNow);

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
				.SetProperty(e => e.DeletedOn, DateTime.UtcNow);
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
			OccurredOn = last.CreatedOn,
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
				OccurredOn = entity.CreatedOn,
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
				OccurredOn = entity.CreatedOn,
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
	public IAsyncDisposable SubscribeToStream(
		SubscribeToStreamRequest request,
		CancellationToken cancellationToken = default)
	{
		// ADO.NET doesn't support change notifications natively
		// Return a polling-based subscription
		return new StreamSubscription<TDataEventDomain>(
			_domainRepository,
			request,
			_domainConverter,
			cancellationToken);
	}

	/// <inheritdoc/>
	public IAsyncDisposable SubscribeToAllStreams(
		SubscribeToAllStreamsRequest request,
		CancellationToken cancellationToken = default)
	{
		return new AllStreamsSubscription<TDataEventDomain>(
			_domainRepository,
			request,
			_domainConverter,
			cancellationToken);
	}

	private async Task<long> GetStreamVersionCoreAsync(Guid streamId, bool includeDeleted, CancellationToken cancellationToken)
	{
		DataQueryBuilder<TDataEventDomain> builder = includeDeleted
			? DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == streamId)
			: DataQuery.For<TDataEventDomain>().Where(e => e.StreamId == streamId && e.Status != DeletedStatus);
		DataQuery<TDataEventDomain, TDataEventDomain> query = builder
			.OrderByDescending(e => e.StreamVersion)
			.Build();

		TDataEventDomain? @event = await _domainRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);

		return @event?.StreamVersion ?? -1;
	}
}

/// <summary>
/// Polling-based stream subscription for ADO.NET.
/// </summary>
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class StreamSubscription<
	TEntityEventDomain>
	: IAsyncDisposable
	where TEntityEventDomain : class, IDataEventDomain
#pragma warning restore CA1812
{
	private readonly IDataRepository<TEntityEventDomain> _domainRepository;
	private readonly SubscribeToStreamRequest _request;
	private readonly IEventConverter<TEntityEventDomain, IDomainEvent> _domainConverter;
	private readonly CancellationTokenSource _cts;
	private readonly Task _subscriptionTask;

	public StreamSubscription(
		IDataRepository<TEntityEventDomain> repository,
		SubscribeToStreamRequest request,
		IEventConverter<TEntityEventDomain, IDomainEvent> converter,
		CancellationToken cancellationToken)
	{
		_domainRepository = repository ?? throw new ArgumentNullException(nameof(repository));
		_request = request;
		_domainConverter = converter ?? throw new ArgumentNullException(nameof(converter));
		_cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		_subscriptionTask = RunSubscriptionAsync();
	}

	private async Task RunSubscriptionAsync()
	{
		long lastProcessedVersion = _request.FromVersion - 1;

		try
		{
			while (!_cts.Token.IsCancellationRequested)
			{
				DataQuery<TEntityEventDomain, TEntityEventDomain> query = DataQuery
					.For<TEntityEventDomain>()
					.Where(e => e.StreamId == _request.StreamId && e.StreamVersion > lastProcessedVersion && e.Status != nameof(EventStatus.DELETED))
					.OrderBy(e => e.StreamVersion)
					.Take(100)
					.Build();

				var events = new List<TEntityEventDomain>();
				await foreach (TEntityEventDomain? entity in _domainRepository.QueryAsync(query, _cts.Token).ConfigureAwait(false))
				{
					events.Add(entity);
				}

				foreach (TEntityEventDomain entity in events)
				{
					IDomainEvent domainEvent = _domainConverter.ConvertDataToEvent(entity);
					await _request.OnEvent(domainEvent).ConfigureAwait(false);
					lastProcessedVersion = entity.StreamVersion;
				}

				if (events.Count == 0)
				{
					await Task.Delay(_request.PollingInterval, _cts.Token).ConfigureAwait(false);
				}
			}
		}
		catch (OperationCanceledException)
		{
			// Expected when disposed
		}
	}

	public async ValueTask DisposeAsync()
	{
		await _cts.CancelAsync().ConfigureAwait(false);
		try
		{
			await _subscriptionTask.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// Expected
		}
		_cts.Dispose();
	}
}

/// <summary>
/// Polling-based all-streams subscription for ADO.NET.
/// </summary>
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class AllStreamsSubscription<
	TEntityEventDomain>
	: IAsyncDisposable
	where TEntityEventDomain : class, IDataEventDomain
#pragma warning restore CA1812
{
	private readonly IDataRepository<TEntityEventDomain> _domainRepository;
	private readonly SubscribeToAllStreamsRequest _request;
	private readonly IEventConverter<TEntityEventDomain, IDomainEvent> _domainConverter;
	private readonly CancellationTokenSource _cts;
	private readonly Task _subscriptionTask;

	public AllStreamsSubscription(
		IDataRepository<TEntityEventDomain> repository,
		SubscribeToAllStreamsRequest request,
		IEventConverter<TEntityEventDomain, IDomainEvent> converter,
		CancellationToken cancellationToken)
	{
		_domainRepository = repository ?? throw new ArgumentNullException(nameof(repository));
		_request = request;
		_domainConverter = converter ?? throw new ArgumentNullException(nameof(converter));
		_cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		_subscriptionTask = RunSubscriptionAsync();
	}

	private async Task RunSubscriptionAsync()
	{
		long lastProcessedSequence = _request.FromPosition - 1;

		try
		{
			while (!_cts.Token.IsCancellationRequested)
			{
				DataQuery<TEntityEventDomain, TEntityEventDomain> query = DataQuery
					.For<TEntityEventDomain>()
					.Where(e => e.Sequence > lastProcessedSequence && e.Status != nameof(EventStatus.DELETED))
					.OrderBy(e => e.Sequence)
					.Take(100)
					.Build();

				var events = new List<TEntityEventDomain>();
				await foreach (TEntityEventDomain? entity in _domainRepository.QueryAsync(query, _cts.Token).ConfigureAwait(false))
				{
					events.Add(entity);
				}

				foreach (TEntityEventDomain entity in events)
				{
					IDomainEvent domainEvent = _domainConverter.ConvertDataToEvent(entity);
					await _request.OnEvent(domainEvent).ConfigureAwait(false);
					lastProcessedSequence = entity.Sequence;
				}

				if (events.Count == 0)
				{
					await Task.Delay(_request.PollingInterval, _cts.Token).ConfigureAwait(false);
				}
			}
		}
		catch (OperationCanceledException)
		{
			// Expected when disposed
		}
	}

	public async ValueTask DisposeAsync()
	{
		await _cts.CancelAsync().ConfigureAwait(false);
		try
		{
			await _subscriptionTask.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// Expected
		}
		_cts.Dispose();
	}
}
