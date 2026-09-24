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

	// Known statically: an aggregate that cannot restore a memento never pays for a snapshot lookup.
	private static readonly bool s_isOriginator = typeof(IOriginator).IsAssignableFrom(typeof(TAggregate));

	/// <inheritdoc />
	public async Task<TAggregate> ReadAsync(
		Guid streamId,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfEqual(streamId, Guid.Empty);

		if (!_options.IsSnapshotEnabled || !s_isOriginator)
		{
			return await ReadFullStreamAsync(streamId, cancellationToken)
				.ConfigureAwait(false);
		}

		return await ResolveFromSnapshotAsync(streamId, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public Task<AppendResult> AppendAsync(
		TAggregate aggregate,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(aggregate);
		return AppendCoreAsync(aggregate, integrationEvents: null, cancellationToken);
	}

	/// <summary>
	/// Asynchronously appends the specified aggregate to the underlying data store and enqueues the specified
	/// integration events atomically within the same transaction.
	/// </summary>
	/// <param name="aggregate">The aggregate instance to be appended. Cannot be null.</param>
	/// <param name="integrationEvents">The integration events to enqueue atomically with the aggregate append. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the append operation.</param>
	/// <returns>A task that represents the asynchronous append operation. The task result contains the result of the append operation.</returns>
	/// <remarks>The integration events added to <see cref="IPendingIntegrationEvents"/> by the domain event
	/// handlers are written together with <paramref name="integrationEvents"/>.</remarks>
	public Task<AppendResult> AppendAsync(
		TAggregate aggregate,
		IEnumerable<IIntegrationEvent> integrationEvents,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(aggregate);
		ArgumentNullException.ThrowIfNull(integrationEvents);
		return AppendCoreAsync(aggregate, integrationEvents, cancellationToken);
	}

	/// <summary>
	/// Appends the uncommitted events of <paramref name="aggregate"/>, publishes them, and writes the
	/// integration events — the explicit ones and those the domain handlers added — in one transaction.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The uncommitted events stay on the aggregate until the transaction commits. Removing them before
	/// (as a dequeue did) meant an append that failed — a concurrency conflict, a deadlock, a timeout —
	/// and was retried on the same aggregate reported success with nothing written.
	/// </para>
	/// <para>
	/// Domain events are published before the pending integration events are drained, so that the
	/// integration events their handlers add are part of the same write.
	/// </para>
	/// <para>
	/// When the caller already opened a transaction on the unit of work (a unit-of-work pipeline
	/// behavior, for instance), the append joins it and leaves commit and rollback to its owner.
	/// Otherwise the store owns its transaction; a rollback never uses the caller's token, so that a
	/// cancelled request does not replace the original exception with a cancellation.
	/// </para>
	/// </remarks>
	private async Task<AppendResult> AppendCoreAsync(
		TAggregate aggregate,
		IEnumerable<IIntegrationEvent>? integrationEvents,
		CancellationToken cancellationToken)
	{
		IReadOnlyCollection<IDomainEvent> pending = aggregate.GetUncommittedEvents();
		if (pending.Count == 0)
		{
			return AppendResult.Empty;
		}

		IDomainEvent[] enriched = [.. pending.Select(_eventEnricher.Enrich)];

		AppendRequest request = new()
		{
			StreamId = aggregate.StreamId,
			Events = enriched,
			ExpectedVersion = aggregate.StreamVersion - pending.Count
		};

		bool ownsTransaction = !_unitOfWork.HasActiveTransaction;
		IDataTransaction? transaction = ownsTransaction
			? await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false)
			: null;

		AppendResult result;
		bool enqueued;

		try
		{
			result = await _eventStore
				.AppendToStreamAsync(request, cancellationToken)
				.ConfigureAwait(false);

			if (ShouldCreateSnapshot(request.ExpectedVersion ?? -1, aggregate.StreamVersion) && aggregate is IOriginator originator)
			{
				IMemento memento = originator.Save();

				var snapshotEvent = new SnapshotEvent
				{
					EventId = Guid.CreateVersion7(),
					Memento = memento,
					OwnerId = aggregate.StreamId,
					StreamVersion = aggregate.StreamVersion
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

			// Drained after publishing: the domain handlers above may have added some.
			IIntegrationEvent[] toEnqueue = integrationEvents is null
				? [.. _pendingIntegrationEvents.Drain()]
				: [.. integrationEvents, .. _pendingIntegrationEvents.Drain()];

			enqueued = toEnqueue.Length > 0;
			if (enqueued)
			{
				await _outboxStore
					.EnqueueAsync(toEnqueue, cancellationToken)
					.ConfigureAwait(false);
			}

			if (transaction is not null)
			{
				await transaction
					.CommitAsync(cancellationToken)
					.ConfigureAwait(false);
			}
		}
		catch
		{
			if (transaction is not null)
			{
				try
				{
					await transaction
						.RollbackAsync(CancellationToken.None)
						.ConfigureAwait(false);
				}
#pragma warning disable CA1031 // The original exception is the one to surface.
				catch
#pragma warning restore CA1031
				{
					// A failed rollback (a broken connection, typically) must not replace the exception
					// that caused it; disposing the uncommitted transaction below rolls it back anyway.
				}
			}

			throw;
		}
		finally
		{
			if (transaction is not null)
			{
				await transaction.DisposeAsync().ConfigureAwait(false);
			}
		}

		aggregate.MarkEventsAsCommitted();

		// With a joined transaction the rows are visible once its owner commits; a scheduler run that
		// comes earlier finds nothing and the next one picks them up.
		if (enqueued)
		{
			_schedulerTrigger.Signal();
		}

		return result;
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

		if (envelope.Value.Event is not ISnapshotEvent snapshot
			|| TryRestore(snapshot, streamId) is not { } aggregate)
		{
			// A snapshot is a cache: one this aggregate cannot use is ignored, and the stream replayed.
			return await ReadFullStreamAsync(streamId, cancellationToken)
				.ConfigureAwait(false);
		}

		ReadStreamRequest request = new()
		{
			FromVersion = snapshot.StreamVersion,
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

	/// <summary>
	/// Restores a new aggregate from <paramref name="snapshot"/>, or returns <see langword="null"/> when its
	/// memento is not one the aggregate restores.
	/// </summary>
	/// <remarks>The aggregate is positioned at the snapshot's version by the store. An aggregate that does not
	/// derive from <see cref="Aggregate"/> must position itself in <see cref="IOriginator.Restore"/>; if it
	/// does not, the snapshot is not used.</remarks>
	private static TAggregate? TryRestore(ISnapshotEvent snapshot, Guid streamId)
	{
		TAggregate aggregate = TAggregate.Create(CreateArgs.Empty);
		if (aggregate is not IOriginator originator)
		{
			return null;
		}

		try
		{
			originator.Restore(snapshot.Memento);
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidCastException)
		{
			// The memento type changed since the snapshot was written.
			return null;
		}

		if (aggregate is Aggregate positioned)
		{
			positioned.RestorePosition(streamId, snapshot.StreamVersion);
		}

		return aggregate.StreamId == streamId && aggregate.StreamVersion == snapshot.StreamVersion
			? aggregate
			: null;
	}

	/// <summary>
	/// Whether an append that took the stream from <paramref name="previousVersion"/> to
	/// <paramref name="currentVersion"/> crossed a multiple of the snapshot frequency.
	/// </summary>
	/// <remarks>The version used to have to land exactly on a multiple, so an append of several events that
	/// stepped over it — from 48 to 52 with a frequency of 50 — took no snapshot, and a stream written in
	/// batches might never get one.</remarks>
	private bool ShouldCreateSnapshot(long previousVersion, long currentVersion)
	{
		long frequency = _options.SnapshotFrequency;
		if (!_options.IsSnapshotEnabled || !s_isOriginator || frequency < 1)
		{
			return false;
		}

		// Event counts: version n means n + 1 events.
		return (currentVersion + 1) / frequency > (previousVersion + 1) / frequency;
	}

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
