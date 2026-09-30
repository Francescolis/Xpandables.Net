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
using System.Events.IntegrationEvents;
using System.Linq.Expressions;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Data;

/// <summary>
/// Provides an ADO.NET implementation of an outbox pattern for managing integration events.
/// </summary>
/// <typeparam name="TDataEventOutbox">The type of the data outbox event.</typeparam>
/// <remarks>
/// <para>
/// The <see cref="OutboxStore{TDataEventOutbox}"/> class implements the outbox pattern using
/// raw ADO.NET (not Entity Framework Core). It ensures that integration events are stored, claimed,
/// and processed in a consistent and fault-tolerant manner.
/// </para>
/// <para>
/// This class supports operations such as enqueuing events, claiming pending events for processing,
/// marking events as completed, and handling event failures.
/// </para>
/// </remarks>
public sealed class OutboxStore<
	TDataEventOutbox> : IOutboxStore
	where TDataEventOutbox : class, IDataEventOutbox
{
	private readonly IDataRepository<TDataEventOutbox> _outboxRepository;
	private readonly IIntegrationEventEnricher _eventEnricher;
	private readonly IEventConverter<TDataEventOutbox, IIntegrationEvent> _converter;
	private readonly IOptionsMonitor<SchedulerOptions>? _options;
	private readonly TimeProvider _clock;

	/// <summary>
	/// The most events one claim returns: the claim passes one query parameter per claimed event id.
	/// </summary>
	public const int MaxClaimBatch = SchedulerOptions.MaxBatchSize;

	/// <summary>
	/// Initializes a new instance of the OutboxStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work.</param>
	/// <param name="converterFactory">The factory used to obtain event converters.</param>
	/// <param name="eventEnricher">The enricher used to enrich integration events before processing.</param>
	/// <param name="schedulerOptions">The scheduler options supplying the retry delays; the defaults when
	/// <see langword="null"/>.</param>
	/// <param name="timeProvider">The clock for leases and retry times; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	public OutboxStore(
		[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
		IEventConverterProvider converterFactory,
		IIntegrationEventEnricher eventEnricher,
		IOptionsMonitor<SchedulerOptions>? schedulerOptions = null,
		TimeProvider? timeProvider = null)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(converterFactory);
		ArgumentNullException.ThrowIfNull(eventEnricher);

		_outboxRepository = unitOfWork.GetRepository<TDataEventOutbox>();
		_eventEnricher = eventEnricher;
		_converter = converterFactory.GetOutboxEventConverter<TDataEventOutbox>();
		_options = schedulerOptions;
		_clock = timeProvider ?? TimeProvider.System;
	}

	/// <inheritdoc />
	public async Task EnqueueAsync(
		IEnumerable<IIntegrationEvent> events,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(events);
		var countEvents = events.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(countEvents.Count, 0);

		var list = new List<TDataEventOutbox>(countEvents.Count);
		IIntegrationEvent[] enriched = [.. countEvents.Select(_eventEnricher.Enrich)];

		foreach (IIntegrationEvent? @event in enriched)
		{
			TDataEventOutbox entity = _converter.ConvertEventToData(@event);
			entity.SetStatus(nameof(EventStatus.PENDING));
			list.Add(entity);
		}

		await _outboxRepository
			.InsertAsync(list, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<IReadOnlyList<IIntegrationEvent>> DequeueAsync(
		int maxEvents = 10,
		TimeSpan? visibilityTimeout = default,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default) =>
		(await ClaimAsync(maxEvents, visibilityTimeout ?? TimeSpan.FromMinutes(5), maxAttempts, cancellationToken)
			.ConfigureAwait(false))
			.Events;

	/// <inheritdoc />
	/// <remarks>At most <see cref="MaxClaimBatch"/> events are claimed. The attempt counts at claim time, so an event that
	/// crashes or hangs its worker still reaches <paramref name="maxAttempts"/>.</remarks>
	public async Task<OutboxClaim> ClaimAsync(
		int maxEvents,
		TimeSpan lease,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEvents);

		DateTime now = UtcNow;
		var claimId = Guid.NewGuid();
		Expression<Func<TDataEventOutbox, bool>> claimable = Claimable(now, maxAttempts ?? int.MaxValue);

		DataQuery<TDataEventOutbox, Guid> candidatesQuery = DataQuery
			.For<TDataEventOutbox>()
			.Where(claimable)
			.OrderBy(e => e.Sequence)
			.Take(Math.Min(maxEvents, MaxClaimBatch))
			.Select(e => e.KeyId);

		var candidates = new List<Guid>();
		await foreach (Guid candidate in _outboxRepository
			.QueryAsync(candidatesQuery, cancellationToken).ConfigureAwait(false))
		{
			candidates.Add(candidate);
		}

		if (candidates.Count == 0)
		{
			return new OutboxClaim(claimId, []);
		}

		// The claim tests the eligibility again: a row another worker completed, failed or claimed since the read above
		// is no longer claimable and stays with that worker.
		DataQuery<TDataEventOutbox, TDataEventOutbox> claimQuery = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => candidates.Contains(e.KeyId))
			.Where(claimable)
			.Build();

		DataUpdater<TDataEventOutbox> claim = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSING))
			.SetProperty(e => e.ClaimId, claimId)
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.NextAttemptOn, now.Add(lease))
			.SetProperty(e => e.AttemptCount, e => e.AttemptCount + 1)
			.SetProperty(e => e.UpdatedOn, now);

		if (await _outboxRepository.UpdateAsync(claimQuery, claim, cancellationToken).ConfigureAwait(false) == 0)
		{
			return new OutboxClaim(claimId, []);
		}

		DataQuery<TDataEventOutbox, TDataEventOutbox> claimedQuery = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.ClaimId == claimId)
			.OrderBy(e => e.Sequence)
			.Build();

		var events = new List<IIntegrationEvent>();
		var attempts = new Dictionary<Guid, int>();
		var conversionFailures = new List<FailedOutboxEvent>();
		await foreach (TDataEventOutbox entity in _outboxRepository
			.QueryAsync(claimedQuery, cancellationToken).ConfigureAwait(false))
		{
			try
			{
				if (_converter.ConvertDataToEvent(entity) is IIntegrationEvent @event)
				{
					events.Add(@event);
					attempts[entity.KeyId] = entity.AttemptCount;
				}
			}
			catch (Exception exception)
				when (exception is InvalidOperationException or ValidationException)
			{
				conversionFailures.Add(new FailedOutboxEvent(entity.KeyId, exception.Message) { ClaimId = claimId });
			}
		}

		// Events that cannot be read back are failed now, so that they are retried and eventually parked.
		if (conversionFailures.Count > 0)
		{
			await FailAsync(conversionFailures, cancellationToken)
				.ConfigureAwait(false);
		}

		return new OutboxClaim(claimId, events) { AttemptCounts = attempts };
	}

	/// <inheritdoc />
	public async Task CompleteAsync(
		IEnumerable<CompletedOutboxEvent> successes,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(successes);
		var countSuccesses = successes.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(countSuccesses.Count, 0);

		DateTime now = UtcNow;

		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSED))
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
			.SetProperty(e => e.ClaimId, (Guid?)null)
			.SetProperty(e => e.UpdatedOn, now);

		foreach (IGrouping<Guid?, CompletedOutboxEvent> group in countSuccesses.GroupBy(static e => e.ClaimId))
		{
			var eventIds = group.Select(static e => e.EventId).ToList();
			await _outboxRepository
				.UpdateAsync(Fenced(eventIds, group.Key), updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	/// <remarks>The attempt was counted when the event was claimed: this schedules the retry after
	/// <see cref="SchedulerOptions.EventRetryBaseDelay"/>, doubled per attempt up to
	/// <see cref="SchedulerOptions.EventRetryMaxDelay"/>.</remarks>
	public async Task FailAsync(
		IEnumerable<FailedOutboxEvent> failures,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(failures);
		var failuresList = failures.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(failuresList.Count, 0);

		DateTime now = UtcNow;
		SchedulerOptions options = _options?.CurrentValue ?? new SchedulerOptions();

		foreach (FailedOutboxEvent failure in failuresList)
		{
			DataQuery<TDataEventOutbox, TDataEventOutbox> query = Fenced([failure.EventId], failure.ClaimId);

			// No row: the event is not (or no longer) held under this claim.
			TDataEventOutbox? row = await _outboxRepository
				.QueryFirstOrDefaultAsync(query, cancellationToken)
				.ConfigureAwait(false);
			if (row is null)
			{
				continue;
			}

			TimeSpan delay = SchedulerBackoff.GetRetryDelay(
				Math.Max(row.AttemptCount, 1),
				options.EventRetryBaseDelay,
				options.EventRetryMaxDelay);

			DataUpdater<TDataEventOutbox> updater = DataUpdater
				.For<TDataEventOutbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
				.SetProperty(e => e.ErrorMessage, failure.Error)
				.SetProperty(e => e.NextAttemptOn, now.Add(delay))
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _outboxRepository
				.UpdateAsync(query, updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	public async Task ReleaseAsync(
		Guid claimId,
		IReadOnlyCollection<Guid> eventIds,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(eventIds);
		if (eventIds.Count == 0)
		{
			return;
		}

		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PENDING))
			.SetProperty(e => e.ClaimId, (Guid?)null)
			.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
			.SetProperty(e => e.AttemptCount, e => e.AttemptCount - 1)
			.SetProperty(e => e.UpdatedOn, UtcNow);

		await _outboxRepository
			.UpdateAsync(Fenced([.. eventIds], claimId), updater, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<long?> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default)
	{
		DateTime now = UtcNow;
		DataQuery<TDataEventOutbox, TDataEventOutbox> query = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.AttemptCount >= maxAttempts
				&& (e.Status == nameof(EventStatus.ONERROR)
					|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= now)))
			.Build();

		return await _outboxRepository
			.CountAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

	// Claimable: pending and unclaimed; failed and due; or claimed by a worker whose lease expired (it died or hung).
	private static Expression<Func<TDataEventOutbox, bool>> Claimable(DateTime now, int attemptCeiling) =>
		e => e.AttemptCount < attemptCeiling
			&& ((e.Status == nameof(EventStatus.PENDING) && e.ClaimId == null)
				|| (e.Status == nameof(EventStatus.ONERROR) && e.ClaimId == null && (e.NextAttemptOn == null || e.NextAttemptOn <= now))
				|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= now));

	// The rows of the events, restricted to those still holding the claim when one is given. Guid.Empty is no claim: it
	// is what the default IOutboxStore.ClaimAsync of a decorator returns, and no row ever holds it.
	private static DataQuery<TDataEventOutbox, TDataEventOutbox> Fenced(List<Guid> eventIds, Guid? claimId)
	{
		DataQueryBuilder<TDataEventOutbox> builder = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => eventIds.Contains(e.KeyId));

		if (claimId is { } claim && claim != Guid.Empty)
		{
			builder = builder.Where(e => e.ClaimId == claim);
		}

		return builder.Build();
	}
}
