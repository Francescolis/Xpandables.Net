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
using System.Data.Common;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Runtime.ExceptionServices;
using System.States;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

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
/// <typeparam name="TAggregate">The type of aggregate managed by the store. Must implement <see cref="IAggregate"/> and
/// <see cref="IAggregateFactory{TAggregate}"/>, whose <c>Create</c> builds the empty aggregate a read starts from.</typeparam>
public sealed partial class AggregateStore<TAggregate>(
	IEventStore eventStore,
	IDomainEventEnricher eventEnricher,
	IOptions<SnapshotOptions> options,
	IOutboxStore outboxStore,
	IEventPublisher publisher,
	[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
	IPendingIntegrationEvents pendingIntegrationEvents,
	IEventSchedulerTrigger schedulerTrigger,
	IServiceProvider? serviceProvider = null,
	ILogger<AggregateStore<TAggregate>>? logger = null) : IAggregateStore<TAggregate>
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
	private readonly IServiceProvider? _serviceProvider = serviceProvider;
	private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

	/// <inheritdoc />
	public async Task<TAggregate> ReadAsync(
		Guid streamId,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfEqual(streamId, Guid.Empty);

		if (!IsSnapshotting)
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
		return AppendCoreAsync(aggregate, [], cancellationToken);
	}

	/// <summary>
	/// Asynchronously appends the specified aggregate to the underlying data store and enqueues the specified
	/// integration events atomically within the same transaction.
	/// </summary>
	/// <param name="aggregate">The aggregate instance to be appended. Cannot be null.</param>
	/// <param name="integrationEvents">The integration events to enqueue atomically with the aggregate append. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the append operation.</param>
	/// <returns>A task that represents the asynchronous append operation. The task result contains the result of the append operation.</returns>
	public Task<AppendResult> AppendAsync(
		TAggregate aggregate,
		IEnumerable<IIntegrationEvent> integrationEvents,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(aggregate);
		ArgumentNullException.ThrowIfNull(integrationEvents);
		return AppendCoreAsync(aggregate, [.. integrationEvents], cancellationToken);
	}

	/// <summary>
	/// Appends the aggregate's uncommitted events, a snapshot when due, and the integration events in one transaction; the
	/// aggregate's events are marked committed only after the commit, and drained integration events are put back when it
	/// fails, so that a retry resends everything.
	/// </summary>
	private async Task<AppendResult> AppendCoreAsync(
		TAggregate aggregate,
		IIntegrationEvent[] integrationEvents,
		CancellationToken cancellationToken)
	{
		IReadOnlyCollection<IDomainEvent> pending = aggregate.GetUncommittedEvents();

		// The integration events queued before this append are carried by it; those the domain consumers add while it
		// publishes are recreated by a retry, so a failed attempt discards them and puts back only the carried ones.
		IIntegrationEvent[] carried = [.. _pendingIntegrationEvents.Drain()];
		if (pending.Count == 0 && integrationEvents.Length == 0 && carried.Length == 0)
		{
			return AppendResult.Empty;
		}

		IDataTransaction? transaction = null;
		AppendResult result = AppendResult.Empty;
		IIntegrationEvent[] outgoing;
		try
		{
			IDomainEvent[] enriched = [.. pending.Select(_eventEnricher.Enrich)];
			long expectedVersion = aggregate.ExpectedStreamVersion;

			transaction = await _unitOfWork
				.BeginTransactionAsync(cancellationToken: cancellationToken)
				.ConfigureAwait(false);

			if (enriched.Length > 0)
			{
				result = await _eventStore
					.AppendToStreamAsync(
						new AppendRequest { StreamId = aggregate.StreamId, Events = enriched, ExpectedVersion = expectedVersion },
						cancellationToken)
					.ConfigureAwait(false);

				await AppendSnapshotIfDueAsync(aggregate, expectedVersion, cancellationToken).ConfigureAwait(false);

				// The consumers run in this store's scope, so that what they queue lands in this transaction; without an
				// ambient request scope they would get a scope of their own.
				using (RequestScopeAccessor.Current is null && _serviceProvider is not null
					? RequestScopeAccessor.BeginScope(_serviceProvider)
					: null)
				{
					foreach (IDomainEvent enrichedEvent in enriched)
					{
						await _publisher
							.PublishAsync(enrichedEvent, cancellationToken)
							.ConfigureAwait(false);
					}
				}
			}

			// Drained after publishing: integration events added by domain consumers belong to this transaction.
			outgoing = [.. integrationEvents, .. carried, .. _pendingIntegrationEvents.Drain()];
			if (outgoing.Length > 0)
			{
				await _outboxStore
					.EnqueueAsync(outgoing, cancellationToken)
					.ConfigureAwait(false);
			}

			await transaction
				.CommitAsync(cancellationToken)
				.ConfigureAwait(false);
		}
		catch
		{
			// The aggregate keeps its uncommitted events and the carried integration events go back, whatever failed (the
			// enricher and the transaction's start included); those the consumers added are dropped, a retry publishes again
			// and they add them again.
			_ = _pendingIntegrationEvents.Drain().Count();
			if (carried.Length > 0)
			{
				_pendingIntegrationEvents.AddRange(carried);
			}

			// A cancelled operation must still roll back; a failing rollback must not hide the failure that caused it.
			if (transaction is not null)
			{
				await RollbackKeepingTheFailureAsync(transaction).ConfigureAwait(false);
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

		// Committed: nothing below may roll back or re-queue. A custom aggregate's failure here surfaces as it is, with the
		// append already stored. The events are marked at once, even when joined to a caller's transaction: a second append
		// in that transaction must not write them again.
		aggregate.MarkEventsAsCommitted();

		// The scheduler is woken once the rows are visible: now, or after the caller's transaction commits (never if it
		// rolls back).
		if (outgoing.Length > 0)
		{
			transaction.OnCommitted(SignalScheduler);
		}

		return result;
	}

	// The signal only wakes the scheduler early, its next poll delivers the events anyway: a failing custom trigger is
	// logged, never reported as a failure of the stored append.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The append is committed; the scheduler polls without the signal.")]
	private void SignalScheduler()
	{
		try
		{
			_schedulerTrigger.Signal();
		}
		catch (Exception exception)
		{
			LogSignalFailed(_logger, exception);
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "The scheduler signal failed after a committed append; its next poll delivers the integration events")]
	private static partial void LogSignalFailed(ILogger logger, Exception exception);

	/// <summary>
	/// Rolls back after a failed append without letting a failing rollback replace the failure: the caller rethrows the
	/// original exception, and the rollback's is logged.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "The original failure is rethrown by the caller; a failing rollback must not hide it.")]
	private async Task RollbackKeepingTheFailureAsync(IDataTransaction transaction)
	{
		try
		{
			await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception rollbackFailure)
		{
			LogRollbackFailed(_logger, rollbackFailure);
		}
	}

	[LoggerMessage(Level = LogLevel.Error, Message = "Rolling back a failed append failed; the append's own failure is rethrown")]
	private static partial void LogRollbackFailed(ILogger logger, Exception exception);

	/// <summary>
	/// Appends a snapshot when the append crosses a multiple of <see cref="SnapshotOptions.SnapshotFrequency"/> events
	/// (the aggregate's event count, not the last version alone, so batches of any size are caught), then prunes the older
	/// snapshots down to <see cref="SnapshotOptions.Keep"/>. A snapshot is an optimisation: in a local transaction it runs
	/// under a savepoint, and a failure is undone alone and logged — the append goes on, and the aggregate is read from an
	/// older snapshot or replayed. In an ambient transaction (no savepoint) only a failure before the database (the memento
	/// cannot be written) is logged; a database failure fails the append, whose transaction it may have aborted.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A snapshot is an optimisation: its failure must not abort the append.")]
	private async Task AppendSnapshotIfDueAsync(TAggregate aggregate, long expectedVersion, CancellationToken cancellationToken)
	{
		if (!IsSnapshotting || aggregate is not IOriginator originator)
		{
			return;
		}

		long frequency = _options.SnapshotFrequency;
		if ((expectedVersion + 1) / frequency == (aggregate.StreamVersion + 1) / frequency)
		{
			return;
		}

		IDataTransaction? savepoint = _unitOfWork.CurrentTransaction is { IsCompleted: false }
			? await _unitOfWork.ConnectionScope.BeginSavepointAsync(cancellationToken: cancellationToken).ConfigureAwait(false)
			: null;
		try
		{
			var snapshotEvent = new SnapshotEvent
			{
				EventId = Guid.CreateVersion7(),
				Memento = originator.Save(),
				OwnerId = aggregate.StreamId,
				StreamVersion = aggregate.StreamVersion,
				BusinessVersion = aggregate.BusinessVersion
			};

			await _eventStore.AppendSnapshotAsync(snapshotEvent, cancellationToken).ConfigureAwait(false);
			if (_options.Keep > 0)
			{
				await _eventStore.PruneSnapshotsAsync(aggregate.StreamId, _options.Keep, cancellationToken).ConfigureAwait(false);
			}

			if (savepoint is not null)
			{
				await savepoint.CommitAsync(cancellationToken).ConfigureAwait(false);
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException
			&& (savepoint is not null || exception is not DbException))
		{
			if (savepoint is not null)
			{
				try
				{
					await savepoint.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
				}
				catch (Exception rollbackFailure)
				{
					// The database ended the whole transaction with the snapshot (a deadlock victim, XACT_ABORT): the append
					// cannot commit either. The snapshot's own failure is rethrown as is, so a retry still recognises it.
					LogSnapshotRollbackFailed(_logger, rollbackFailure);
					ExceptionDispatchInfo.Throw(exception);
				}
			}

			LogSnapshotFailed(_logger, exception, aggregate.StreamId, aggregate.StreamVersion);
		}
		finally
		{
			if (savepoint is not null)
			{
				await savepoint.DisposeAsync().ConfigureAwait(false);
			}
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "The snapshot of stream {StreamId} at version {StreamVersion} failed; the append goes on without it")]
	private static partial void LogSnapshotFailed(ILogger logger, Exception exception, Guid streamId, long streamVersion);

	[LoggerMessage(Level = LogLevel.Error, Message = "Rolling back a failed snapshot's savepoint failed; the snapshot's own failure is rethrown")]
	private static partial void LogSnapshotRollbackFailed(ILogger logger, Exception exception);

	/// <summary>Whether snapshots are enabled, with a positive frequency, for an aggregate that is an originator.</summary>
	private bool IsSnapshotting =>
		_options.IsSnapshotEnabled
		&& _options.SnapshotFrequency > 0
		&& typeof(IOriginator).IsAssignableFrom(typeof(TAggregate));

	private async Task<TAggregate> ReadFullStreamAsync(
		Guid streamId,
		CancellationToken cancellationToken)
	{
		TAggregate aggregate = TAggregate.Create(CreateArgs.Empty);
		await ReplayAsync(aggregate, new ReadStreamRequest { StreamId = streamId, FromVersion = 0, MaxCount = 0 }, cancellationToken)
			.ConfigureAwait(false);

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
		// The latest snapshot and the events after it, in one read.
		StreamFromSnapshot read = await _eventStore
			.ReadFromLatestSnapshotAsync(streamId, cancellationToken)
			.ConfigureAwait(false);

		if (read.Snapshot is { } envelope && envelope.Event is not ISnapshotEvent)
		{
			throw new InvalidOperationException(
				$"Latest snapshot for aggregate '{streamId}' is not an ISnapshotEvent.");
		}

		TAggregate aggregate = TAggregate.Create(CreateArgs.Empty);

		// Without a snapshot, or with one whose stream version is unknown (-1), the events read are the whole stream. A
		// snapshot whose business version is unknown (0) cannot be restored: the stream is replayed in full.
		if (read.Snapshot is { Event: ISnapshotEvent { StreamVersion: >= 0 } snapshot })
		{
			if (!SnapshotRestore.IsRestorable(snapshot.StreamVersion, snapshot.BusinessVersion) || aggregate is not IOriginator originator)
			{
				return await ReadFullStreamAsync(streamId, cancellationToken)
					.ConfigureAwait(false);
			}

			originator.Restore(snapshot.Memento);

			// The store restores identity and version itself: Restore only rebuilds the state.
			if (aggregate is Aggregate concrete)
			{
				concrete.RestoreStreamPosition(snapshot.OwnerId, snapshot.StreamVersion, snapshot.BusinessVersion);
			}
		}

		foreach (EnvelopeResult tailEnvelope in read.Events)
		{
			if (tailEnvelope.Event is IDomainEvent domainEvent)
			{
				aggregate.LoadFromHistory(domainEvent);
			}
		}

		if (aggregate.IsEmpty && read.Snapshot is null)
		{
			throw new ValidationException(new ValidationResult(
				$"The {SplitTypeName(typeof(TAggregate).Name)} was not found.",
				[nameof(streamId)]), null, streamId);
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

	// The store reads a stream in version order: each event is applied as it is read, without collecting the stream first.
	private async Task ReplayAsync(TAggregate aggregate, ReadStreamRequest request, CancellationToken cancellationToken)
	{
		await foreach (EnvelopeResult envelope in _eventStore.ReadStreamAsync(request, cancellationToken).ConfigureAwait(false))
		{
			if (envelope.Event is IDomainEvent domainEvent)
			{
				aggregate.LoadFromHistory(domainEvent);
			}
		}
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
