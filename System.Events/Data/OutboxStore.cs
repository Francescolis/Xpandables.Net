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
using System.Diagnostics.CodeAnalysis;
using System.Events.IntegrationEvents;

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
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class OutboxStore<
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventOutbox> : IOutboxStore
	where TDataEventOutbox : class, IDataEventOutbox
{
	private readonly IDataRepository<TDataEventOutbox> _outboxRepository;
	private readonly IIntegrationEventEnricher _eventEnricher;
	private readonly IEventConverter<TDataEventOutbox, IIntegrationEvent> _converter;

	/// <summary>
	/// Initializes a new instance of the OutboxStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work.</param>
	/// <param name="converterFactory">The factory used to obtain event converters.</param>
	/// <param name="eventEnricher">The enricher used to enrich integration events before processing.</param>
	public OutboxStore(
		IDataUnitOfWork unitOfWork,
		IEventConverterProvider converterFactory,
		IIntegrationEventEnricher eventEnricher)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(converterFactory);
		ArgumentNullException.ThrowIfNull(eventEnricher);

		_outboxRepository = unitOfWork.GetRepository<TDataEventOutbox>();
		_eventEnricher = eventEnricher;
		_converter = converterFactory.GetOutboxEventConverter<TDataEventOutbox>();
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
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEvents);

		DateTime now = DateTime.UtcNow;
		TimeSpan lease = visibilityTimeout ?? TimeSpan.FromMinutes(5);
		var claimId = Guid.NewGuid();

		// AttemptCount is incremented on every failure but was never compared against anything, so a
		// permanently failing event was re-selected forever, consuming a slot in every batch. Beyond
		// this bound it stays put for inspection.
		int attemptCeiling = maxAttempts ?? int.MaxValue;

		// Step 1: Find candidate events.
		// Unclaimed PENDING and due ONERROR rows, plus PROCESSING rows whose visibility lease has
		// expired. That last branch is the recovery path: a worker that dies mid-processing leaves a
		// claimed PROCESSING row behind, and the lease expiry is the only evidence it was abandoned.
		// Without it such rows are stranded permanently, since every other branch requires ClaimId to
		// be null.
		DataSpecification<TDataEventOutbox, TDataEventOutbox> specification = DataSpecification
			.For<TDataEventOutbox>()
			.Where(e => e.AttemptCount < attemptCeiling)
			.Where(e =>
				(e.Status == nameof(EventStatus.PENDING) && e.ClaimId == null) ||
				(e.Status == nameof(EventStatus.ONERROR) && e.ClaimId == null && (e.NextAttemptOn == null || e.NextAttemptOn <= now)) ||
				(e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= now))
			.OrderBy(e => e.Sequence)
			.Take(Math.Max(1, maxEvents))
			.Build();

		var candidates = new List<Guid>();
		await foreach (TDataEventOutbox? entity in _outboxRepository
			.QueryAsync(specification, cancellationToken).ConfigureAwait(false))
		{
			candidates.Add(entity.KeyId);
		}

		if (candidates.Count == 0)
		{
			return [];
		}

		// Step 2: Claim the events atomically
		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSING))
			.SetProperty(e => e.ClaimId, claimId)
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.NextAttemptOn, now.Add(lease))
			.SetProperty(e => e.UpdatedOn, now);

		// The claim stays atomic for reclaimed rows too: a competing worker that won the race has
		// already pushed NextAttemptOn into the future, so the expiry test fails and the row is not
		// stolen from it.
		DataSpecification<TDataEventOutbox, TDataEventOutbox> updateSpec = DataSpecification
			.For<TDataEventOutbox>()
			.Where(e => candidates.Contains(e.KeyId)
				&& (e.ClaimId == null
					|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= now)))
			.Build();

		int updated = await _outboxRepository
			.UpdateAsync(updateSpec, updater, cancellationToken)
			.ConfigureAwait(false);

		if (updated == 0)
		{
			return [];
		}

		// Step 3: Fetch the claimed events and convert them individually
		DataSpecification<TDataEventOutbox, TDataEventOutbox> selectSpec = DataSpecification
			.For<TDataEventOutbox>()
			.Where(e => e.ClaimId == claimId)
			.OrderBy(e => e.Sequence)
			.Build();

		var list = new List<IIntegrationEvent>();
		var conversionFailures = new List<FailedOutboxEvent>();

		await foreach (TDataEventOutbox? entity in _outboxRepository.QueryAsync(selectSpec, cancellationToken).ConfigureAwait(false))
		{
			try
			{
				if (_converter.ConvertDataToEvent(entity) is IIntegrationEvent ie)
				{
					list.Add(ie);
				}
			}
			catch (Exception ex)
				when (ex is InvalidOperationException or ValidationException)
			{
				conversionFailures.Add(new FailedOutboxEvent(entity.KeyId, ex.Message));
			}
		}

		// Step 4: Restore state for events that failed conversion
		if (conversionFailures.Count > 0)
		{
			await FailAsync(conversionFailures, cancellationToken)
				.ConfigureAwait(false);
		}

		return list;
	}

	/// <inheritdoc />
	public async Task CompleteAsync(
		IEnumerable<CompletedOutboxEvent> successes,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(successes);
		var countSuccesses = successes.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(countSuccesses.Count, 0);

		var eventIds = countSuccesses.Select(e => e.EventId).ToList();
		DateTime now = DateTime.UtcNow;
		DataSpecification<TDataEventOutbox, TDataEventOutbox> specification = DataSpecification
			.For<TDataEventOutbox>()
			.Where(e => eventIds.Contains(e.KeyId))
			.Build();

		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSED))
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
			.SetProperty(e => e.ClaimId, (Guid?)null)
			.SetProperty(e => e.UpdatedOn, now);

		await _outboxRepository
			.UpdateAsync(specification, updater, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task FailAsync(
		IEnumerable<FailedOutboxEvent> failures,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(failures);
		var failuresList = failures.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(failuresList.Count, 0);

		DateTime now = DateTime.UtcNow;

		foreach (FailedOutboxEvent failure in failuresList)
		{
			// Get current attempt count
			DataSpecification<TDataEventOutbox, int> getSpec = DataSpecification
				.For<TDataEventOutbox>()
				.Where(e => e.KeyId == failure.EventId)
				.Select(e => e.AttemptCount);

			int currentAttempt = await _outboxRepository
				.QueryFirstOrDefaultAsync(getSpec, cancellationToken)
				.ConfigureAwait(false);

			int nextAttempt = currentAttempt + 1;
			int backoffSeconds = nextAttempt < 1 ? 10 :
								 nextAttempt < 2 ? 20 :
								 nextAttempt < 3 ? 40 :
								 nextAttempt < 4 ? 80 :
								 nextAttempt < 5 ? 160 : 320;

			DataSpecification<TDataEventOutbox, TDataEventOutbox> specification = DataSpecification
				.For<TDataEventOutbox>()
				.Where(e => e.KeyId == failure.EventId)
				.Build();

			DataUpdater<TDataEventOutbox> updater = DataUpdater
				.For<TDataEventOutbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
				.SetProperty(e => e.ErrorMessage, failure.Error)
				.SetProperty(e => e.AttemptCount, nextAttempt)
				.SetProperty(e => e.NextAttemptOn, now.AddSeconds(backoffSeconds))
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _outboxRepository
				.UpdateAsync(specification, updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}
}
