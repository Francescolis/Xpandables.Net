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
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Runtime.CompilerServices;
using System.States;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

namespace System.Events.Domain;

/// <summary>
/// Provides an implementation of an aggregate store that loads and saves aggregates using an event store and manages
/// pending domain events, snapshots, integration events, and domain event publishing in a single transactional
/// operation.
/// </summary>
/// <remarks>This class is typically used in domain-driven design architectures to manage the persistence and
/// reconstruction of aggregates from event streams. It ensures that aggregates are loaded from their event history,
/// that uncommitted domain events are properly tracked, and that snapshots and integration events are persisted
/// atomically. Domain events are published before commit — any exception during publishing rolls back the entire
/// operation.</remarks>
/// <typeparam name="TAggregate">The type of aggregate managed by the store. Must implement <see cref="IAggregate"/> and have a parameterless
/// constructor.</typeparam>
public sealed partial class AggregateStore<TAggregate>(
	IEventStore eventStore,
	IDomainEventEnricher eventEnricher,
	IOptions<SnapshotOptions> options,
	IOutboxStore outboxStore,
	IEventPublisher publisher,
	IDataUnitOfWork unitOfWork,
	IPendingIntegrationEvents pendingIntegrationEvents,
	IEventSchedulerTrigger schedulerTrigger) : IAggregateStore<TAggregate>
	where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
{
	private readonly IEventStore _eventStore = eventStore;
	private readonly IDomainEventEnricher _eventEnricher = eventEnricher;
	private readonly SnapshotOptions _options = options.Value;
	private readonly IOutboxStore _outboxStore = outboxStore;
	private readonly IEventPublisher _publisher = publisher;
	private readonly IDataUnitOfWork _unitOfWork = unitOfWork;
	private readonly IPendingIntegrationEvents _pendingIntegrationEvents = pendingIntegrationEvents;
	private readonly IEventSchedulerTrigger _schedulerTrigger = schedulerTrigger;

	/// <inheritdoc />
	public async Task<TAggregate> ReadAsync(
		Guid streamId,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfEqual(streamId, Guid.Empty);

		if (!_options.IsSnapshotEnabled)
		{
			return await ReadFullStreamAsync(streamId, cancellationToken)
				.ConfigureAwait(false);
		}

		return await ResolveFromSnapshotAsync(streamId, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<AppendResult> AppendAsync(
		TAggregate aggregate,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(aggregate);

		IReadOnlyCollection<IDomainEvent> pending = aggregate.DequeueUncommittedEvents();
		if (pending.Count == 0)
		{
			return AppendResult.Empty;
		}

		IDomainEvent[] enriched = [.. pending.Select(_eventEnricher.Enrich)];

		long expectedVersion = aggregate.StreamVersion - pending.Count;

		AppendRequest request = new()
		{
			StreamId = aggregate.StreamId,
			Events = enriched,
			ExpectedVersion = expectedVersion
		};

		// Inside an outer transaction the rows become visible when its owner commits: the next poll delivers them.
		bool joined = _unitOfWork.HasActiveTransaction;

		IDataTransaction transaction = await _unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			try
			{
				AppendResult result = await _eventStore
					.AppendToStreamAsync(request, cancellationToken)
					.ConfigureAwait(false);

				if (_options.IsSnapshotEnabled
					&& aggregate.StreamVersion > 0
					&& aggregate.StreamVersion % _options.SnapshotFrequency == 0
					&& aggregate is IOriginator originator)
				{
					IMemento memento = originator.Save();

					var snapshotEvent = new SnapshotEvent
					{
						EventId = Guid.CreateVersion7(),
						Memento = memento,
						OwnerId = aggregate.StreamId
					};

					await _eventStore
						.AppendSnapshotAsync(snapshotEvent, cancellationToken)
						.ConfigureAwait(false);
				}

				foreach (IDomainEvent enrichedEvent in enriched)
				{
					await _publisher
						.PublishAsync(enrichedEvent, cancellationToken)
						.ConfigureAwait(false);
				}

				IReadOnlyCollection<IIntegrationEvent> pendingIntegrationEventsList = [.. _pendingIntegrationEvents.Drain()];
				if (pendingIntegrationEventsList.Count > 0)
				{
					await _outboxStore
						.EnqueueAsync(pendingIntegrationEventsList, cancellationToken)
						.ConfigureAwait(false);
				}

				await transaction
					.CommitAsync(cancellationToken)
					.ConfigureAwait(false);

				aggregate.MarkEventsAsCommitted();

				if (!joined && pendingIntegrationEventsList.Count > 0)
				{
					_schedulerTrigger.Signal();
				}

				return result;
			}
			catch
			{
				// A cancelled operation must still roll back.
				await transaction
					.RollbackAsync(CancellationToken.None)
					.ConfigureAwait(false);

				throw;
			}
		}
	}

	/// <summary>
	/// Asynchronously appends the specified aggregate to the underlying data store and enqueues the specified
	/// integration events atomically within the same transaction.
	/// </summary>
	/// <param name="aggregate">The aggregate instance to be appended. Cannot be null.</param>
	/// <param name="integrationEvents">The integration events to enqueue atomically with the aggregate append. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the append operation.</param>
	/// <returns>A task that represents the asynchronous append operation. The task result contains the result of the append operation.</returns>
	public async Task<AppendResult> AppendAsync(
		TAggregate aggregate,
		IEnumerable<IIntegrationEvent> integrationEvents,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(aggregate);
		ArgumentNullException.ThrowIfNull(integrationEvents);

		IReadOnlyCollection<IDomainEvent> pending = aggregate.DequeueUncommittedEvents();
		if (pending.Count == 0)
		{
			return AppendResult.Empty;
		}

		IDomainEvent[] enriched = [.. pending.Select(_eventEnricher.Enrich)];

		long expectedVersion = aggregate.StreamVersion - pending.Count;

		AppendRequest request = new()
		{
			StreamId = aggregate.StreamId,
			Events = enriched,
			ExpectedVersion = expectedVersion
		};

		// Inside an outer transaction the rows become visible when its owner commits: the next poll delivers them.
		bool joined = _unitOfWork.HasActiveTransaction;

		IDataTransaction transaction = await _unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			try
			{
				AppendResult result = await _eventStore
					.AppendToStreamAsync(request, cancellationToken)
					.ConfigureAwait(false);

				if (_options.IsSnapshotEnabled
					&& aggregate.StreamVersion > 0
					&& aggregate.StreamVersion % _options.SnapshotFrequency == 0
					&& aggregate is IOriginator originator)
				{
					IMemento memento = originator.Save();

					var snapshotEvent = new SnapshotEvent
					{
						EventId = Guid.CreateVersion7(),
						Memento = memento,
						OwnerId = aggregate.StreamId
					};

					await _eventStore
						.AppendSnapshotAsync(snapshotEvent, cancellationToken)
						.ConfigureAwait(false);
				}

				IReadOnlyCollection<IIntegrationEvent> pendingIntegrationEventsList = [.. _pendingIntegrationEvents.Drain()];
				IEnumerable<IIntegrationEvent> merged = pendingIntegrationEventsList.Count > 0
					? integrationEvents.Concat(pendingIntegrationEventsList)
					: integrationEvents;

				await _outboxStore
					.EnqueueAsync(merged, cancellationToken)
					.ConfigureAwait(false);

				foreach (IDomainEvent enrichedEvent in enriched)
				{
					await _publisher
						.PublishAsync(enrichedEvent, cancellationToken)
						.ConfigureAwait(false);
				}

				await transaction
					.CommitAsync(cancellationToken)
					.ConfigureAwait(false);

				aggregate.MarkEventsAsCommitted();

				if (!joined)
				{
					_schedulerTrigger.Signal();
				}

				return result;
			}
			catch
			{
				// A cancelled operation must still roll back.
				await transaction
					.RollbackAsync(CancellationToken.None)
					.ConfigureAwait(false);

				throw;
			}
		}
	}

	private async Task<TAggregate> ReadFullStreamAsync(
		Guid streamId,
		CancellationToken cancellationToken)
	{
		ReadStreamRequest request = new()
		{
			StreamId = streamId,
			FromVersion = -1,
			MaxCount = int.MaxValue
		};

		List<IDomainEvent> history = await _eventStore
			.ReadStreamAsync(request, cancellationToken)
			.Select(e => e.Event)
			.OfType<IDomainEvent>()
			.ToListAsync(cancellationToken)
			.ConfigureAwait(false);

		TAggregate aggregate = TAggregate.Create(CreateArgs.Empty);

		aggregate.Replay(history);

		if (aggregate.IsEmpty)
		{
			throw new ValidationException(new ValidationResult(
				$"The {SplitTypeName(typeof(TAggregate).Name)} was not found.",
				[nameof(streamId)]), null, streamId);
		}

		return aggregate;
	}

	private async Task<TAggregate> ResolveFromSnapshotAsync(
		Guid streamId,
		CancellationToken cancellationToken)
	{
		EnvelopeResult? envelope = await _eventStore
			.GetLatestSnapshotAsync(streamId, cancellationToken)
			.ConfigureAwait(false);

		if (!envelope.HasValue)
		{
			return await ReadFullStreamAsync(streamId, cancellationToken)
				.ConfigureAwait(false);
		}

		if (envelope.Value.Event is not ISnapshotEvent snapshot)
		{
			throw new InvalidOperationException(
				$"Latest snapshot for aggregate '{streamId}' is not an ISnapshotEvent.");
		}

		TAggregate aggregate = TAggregate.Create(CreateArgs.Empty);

		if (aggregate is IOriginator originator)
		{
			originator.Restore(snapshot.Memento);
		}
		else
		{
			return await ReadFullStreamAsync(streamId, cancellationToken)
				.ConfigureAwait(false);
		}

		ReadStreamRequest request = new()
		{
			FromVersion = aggregate.StreamVersion,
			MaxCount = int.MaxValue,
			StreamId = streamId
		};

		await foreach (EnvelopeResult env in _eventStore
			.ReadStreamAsync(request, cancellationToken: cancellationToken)
			.ConfigureAwait(false))
		{
			if (env.Event is IDomainEvent domainEvent)
			{
				aggregate.LoadFromHistory(domainEvent);
			}
		}

		if (aggregate.IsEmpty)
		{
			throw new ValidationException(
				new ValidationResult(
					$"The aggregate with ID '{streamId}' was not found.",
					[nameof(streamId)]),
				null,
				streamId);
		}

		return aggregate;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private bool ShouldCreateSnapshot(IAggregate aggregate) =>
		_options.IsSnapshotEnabled
		&& aggregate.StreamVersion > 0
		&& aggregate.StreamVersion % _options.SnapshotFrequency == 0;

	internal static string SplitTypeName(string value)
	{
		ArgumentNullException.ThrowIfNull(value);

		MatchCollection parts = TypeNameFormaterRegex().Matches(value)
						 ?? throw new InvalidOperationException("Regex failed");

		return string.Join(" ", parts);
	}

	[GeneratedRegex(@"([A-Z]+(?=$|[A-Z][a-z0-9])|[A-Z]?[a-z0-9]+)")]
	private static partial Regex TypeNameFormaterRegex();
}
