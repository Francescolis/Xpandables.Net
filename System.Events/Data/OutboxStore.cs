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
using System.Diagnostics.CodeAnalysis;
using System.Events.IntegrationEvents;
using System.Linq.Expressions;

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
/// Events are claimed under a claim identifier and a lease. Completing, failing and releasing an
/// event only take effect while it is still held under the claim it was processed with: a worker
/// whose lease expired cannot overwrite the outcome recorded by the worker that took the event over.
/// </para>
/// <para>
/// A delivery attempt is counted when the event is claimed, not when it fails, so that an event whose
/// processing brings the process down — and which is therefore never failed — still reaches the attempt
/// ceiling instead of being retried forever.
/// </para>
/// <para>
/// Events sharing an <see cref="IIntegrationEvent.OrderingKey"/> are delivered strictly in outbox order:
/// an event is not claimed while an earlier event with the same key is still to be delivered — pending,
/// in progress or waiting for its retry. An earlier event that exhausted its attempts no longer holds the
/// others back; it stays failed, for inspection.
/// </para>
/// </remarks>
[RequiresDynamicCode("Claiming events filters over a joined outbox row (an event queued behind an earlier one of its key); a predicate over joined entities builds its delegate type at run time.")]
public sealed class OutboxStore<
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventOutbox> : IOutboxStore
	where TDataEventOutbox : class, IDataEventOutbox
{
	/// <summary>
	/// The claim duration used when the caller does not specify one.
	/// </summary>
	private static readonly TimeSpan DefaultVisibilityTimeout = TimeSpan.FromMinutes(5);

	/// <summary>
	/// How many times a claim is attempted when the database picks it as a deadlock victim.
	/// </summary>
	private const int MaxClaimAttempts = 3;

	private readonly IDataUnitOfWork _unitOfWork;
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

		_unitOfWork = unitOfWork;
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
			string? orderingKey = @event.OrderingKey;
			if (orderingKey is { Length: > IDataEventOutbox.OrderingKeyMaxLength })
			{
				throw new ArgumentException(
					$"The ordering key of event {@event.EventId} is {orderingKey.Length} characters long; at most {IDataEventOutbox.OrderingKeyMaxLength} are stored.",
					nameof(events));
			}

			TDataEventOutbox entity = _converter.ConvertEventToData(@event);
			entity.SetStatus(nameof(EventStatus.PENDING));
			entity.OrderingKey = orderingKey;
			list.Add(entity);
		}

		await _outboxRepository
			.InsertAsync(list, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	/// <remarks>Prefer <see cref="ClaimAsync"/>: the claim it returns is what makes completing, failing and
	/// releasing the events safe against a worker whose lease expired.</remarks>
	public async Task<IReadOnlyList<IIntegrationEvent>> DequeueAsync(
		int maxEvents = 10,
		TimeSpan? visibilityTimeout = default,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default) =>
		(await ClaimAsync(maxEvents, visibilityTimeout, maxAttempts, cancellationToken).ConfigureAwait(false)).Events;

	/// <inheritdoc />
	/// <remarks>
	/// Workers claiming at the same time contend for the same rows, and the database may resolve the
	/// contention by aborting one of them as a deadlock victim (observed on SQL Server). Outside a caller's
	/// transaction such a claim is attempted again, a few times, after a short random pause; whatever it had
	/// claimed was handed back first.
	/// </remarks>
	public async Task<OutboxClaim> ClaimAsync(
		int maxEvents = 10,
		TimeSpan? visibilityTimeout = default,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEvents);

		TimeSpan lease = visibilityTimeout ?? DefaultVisibilityTimeout;
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero, nameof(visibilityTimeout));

		for (int attempt = 1; ; attempt++)
		{
			try
			{
				return await ClaimOnceAsync(maxEvents, lease, maxAttempts, cancellationToken).ConfigureAwait(false);
			}
			catch (DbException exception)
				when (attempt < MaxClaimAttempts && exception.IsTransientFailure() && !_unitOfWork.HasActiveTransaction)
			{
				// A deadlock victim was rolled back; within a caller's transaction the whole transaction was,
				// and only the caller can decide to run it again.
#pragma warning disable CA5394 // Jitter, not security.
				await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(10, 50) * attempt), cancellationToken).ConfigureAwait(false);
#pragma warning restore CA5394
			}
		}
	}

	private async Task<OutboxClaim> ClaimOnceAsync(
		int maxEvents,
		TimeSpan lease,
		int? maxAttempts,
		CancellationToken cancellationToken)
	{
		DateTime now = DateTime.UtcNow;
		var claimId = Guid.NewGuid();

		// AttemptCount used to be compared against nothing, so a permanently failing event was
		// re-selected forever, consuming a slot in every batch. Beyond this bound it stays put for
		// inspection.
		int attemptCeiling = maxAttempts ?? int.MaxValue;

		if (maxAttempts is not null)
		{
			await CloseExhaustedClaimsAsync(now, attemptCeiling, cancellationToken).ConfigureAwait(false);
		}

		// Step 1: find candidates. Only their keys are read: the payload of events another worker wins
		// in the race below would be read for nothing. An event queued behind an earlier one of its key
		// that cannot be claimed now is left out (anti-join: no such earlier event may exist).
		DataQuery<TDataEventOutbox, Guid> candidateQuery = DataQuery
			.For<TDataEventOutbox>()
			.LeftJoin(QueuedBehindUnclaimable(now, attemptCeiling), "p")
			.Where(Claimable(now, attemptCeiling))
			.Where<TDataEventOutbox>(static (e, p) => p.OrderingKey == null)
			.OrderBy(e => e.Sequence)
			.Take(maxEvents)
			.Select(e => e.KeyId);

		var candidates = new List<Guid>(maxEvents);
		await foreach (Guid keyId in _outboxRepository
			.QueryAsync(candidateQuery, cancellationToken).ConfigureAwait(false))
		{
			candidates.Add(keyId);
		}

		if (candidates.Count == 0)
		{
			return OutboxClaim.Empty;
		}

		// Step 2: claim them. The update repeats the whole selection predicate, so a candidate another
		// worker claimed, failed or completed since step 1 no longer matches and is not taken.
		DataQuery<TDataEventOutbox, TDataEventOutbox> claimSpec = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => candidates.Contains(e.KeyId))
			.Where(Claimable(now, attemptCeiling))
			.Build();

		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSING))
			.SetProperty(e => e.ClaimId, claimId)
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.NextAttemptOn, now.Add(lease))
			.SetProperty(e => e.AttemptCount, e => e.AttemptCount + 1)
			.SetProperty(e => e.UpdatedOn, now);

		int claimed = await _outboxRepository
			.UpdateAsync(claimSpec, updater, cancellationToken)
			.ConfigureAwait(false);

		if (claimed == 0)
		{
			return OutboxClaim.Empty;
		}

		try
		{
			// The selection ran on a snapshot: another worker may have claimed an earlier event of the same
			// key meanwhile. Anything held behind an event this claim does not hold goes back at once.
			await ReleaseOutOfOrderAsync(claimId, now, attemptCeiling, cancellationToken).ConfigureAwait(false);

			return new OutboxClaim(claimId, await ReadClaimAsync(claimId, cancellationToken).ConfigureAwait(false));
		}
		catch
		{
			// The events are claimed but will never reach the caller: hand them back now rather than
			// leaving them stranded until the lease expires, with an attempt spent for nothing.
			await ReleaseClaimSafeAsync(claimId).ConfigureAwait(false);
			throw;
		}
	}

	/// <inheritdoc />
	/// <remarks>When <see cref="CompletedOutboxEvent.ClaimId"/> is set, an event is only completed if it is
	/// still held under that claim.</remarks>
	public async Task CompleteAsync(
		IEnumerable<CompletedOutboxEvent> successes,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(successes);
		var countSuccesses = successes.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(countSuccesses.Count, 0);

		DateTime now = DateTime.UtcNow;

		foreach (IGrouping<Guid?, CompletedOutboxEvent> claim in countSuccesses.GroupBy(static e => e.ClaimId))
		{
			DataUpdater<TDataEventOutbox> updater = DataUpdater
				.For<TDataEventOutbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.PROCESSED))
				.SetProperty(e => e.ErrorMessage, (string?)null)
				.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _outboxRepository
				.UpdateAsync(Held([.. claim.Select(static e => e.EventId)], claim.Key), updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	/// <remarks>
	/// <para>
	/// When <see cref="FailedOutboxEvent.ClaimId"/> is set, the failure is only recorded if the event is
	/// still held under that claim: a worker whose lease expired must not turn an event another worker has
	/// since completed back into an error.
	/// </para>
	/// <para>
	/// The attempt was counted when the event was claimed; failing it only schedules the retry, with a
	/// delay that grows with the number of attempts made.
	/// </para>
	/// </remarks>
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
			// Read under the same claim as the update: only the holder reaches the row.
			int attempts = await ReadAttemptCountAsync(failure.EventId, failure.ClaimId, cancellationToken)
				.ConfigureAwait(false);

			DataUpdater<TDataEventOutbox> updater = DataUpdater
				.For<TDataEventOutbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
				.SetProperty(e => e.ErrorMessage, failure.Error)
				.SetProperty(e => e.NextAttemptOn, now.Add(Backoff(attempts)))
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _outboxRepository
				.UpdateAsync(Held([failure.EventId], failure.ClaimId), updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	/// <remarks>
	/// Released events return to <see cref="EventStatus.PENDING"/>, due after their delay, and the attempt
	/// counted by their claim is given back. Only events still held — under the given claim when there is
	/// one — are released.
	/// </remarks>
	public async Task ReleaseAsync(
		IEnumerable<ReleasedOutboxEvent> events,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(events);
		var releases = events.ToList();
		ArgumentOutOfRangeException.ThrowIfEqual(releases.Count, 0);

		DateTime now = DateTime.UtcNow;

		foreach (IGrouping<(Guid? ClaimId, TimeSpan Delay), ReleasedOutboxEvent> group in
			releases.GroupBy(static e => (e.ClaimId, e.Delay)))
		{
			(Guid? claimId, TimeSpan delay) = group.Key;
			List<Guid> eventIds = [.. group.Select(static e => e.EventId)];

			DataQuery<TDataEventOutbox, TDataEventOutbox> held = claimId is { } claim
				? DataQuery.For<TDataEventOutbox>()
					.Where(e => eventIds.Contains(e.KeyId) && e.ClaimId == claim && e.Status == nameof(EventStatus.PROCESSING))
					.Build()
				: DataQuery.For<TDataEventOutbox>()
					.Where(e => eventIds.Contains(e.KeyId) && e.Status == nameof(EventStatus.PROCESSING))
					.Build();

			await _outboxRepository
				.UpdateAsync(held, Release(now, delay), cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <summary>
	/// The events that may be claimed at <paramref name="now"/>: unclaimed pending or failed events that
	/// are due, and claimed events whose lease has expired.
	/// </summary>
	/// <remarks>
	/// The expired-lease branch is the recovery path: a worker that dies mid-processing leaves a claimed
	/// row behind, and the lease expiry is the only evidence it was abandoned. A pending event is due
	/// once its release delay, if any, has passed.
	/// </remarks>
	private static Expression<Func<TDataEventOutbox, bool>> Claimable(DateTime now, int attemptCeiling) =>
		e => e.AttemptCount < attemptCeiling
			&& ((e.ClaimId == null
					&& (e.Status == nameof(EventStatus.PENDING) || e.Status == nameof(EventStatus.ONERROR))
					&& (e.NextAttemptOn == null || e.NextAttemptOn <= now))
				|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= now));

	/// <summary>
	/// Joins an event to the earlier events of its key that are still to be delivered and cannot be
	/// claimed now: in progress under a live claim, or waiting for their retry or release delay.
	/// </summary>
	/// <remarks>Earlier events that can be claimed now do not hold the event back: they come first in
	/// outbox order and are claimed with it, or the post-claim check releases it.</remarks>
	private static Expression<Func<TDataEventOutbox, TDataEventOutbox, bool>> QueuedBehindUnclaimable(DateTime now, int attemptCeiling) =>
		(e, p) => p.OrderingKey == e.OrderingKey
			&& p.Sequence < e.Sequence
			&& p.Status != nameof(EventStatus.PROCESSED)
			&& !(p.Status == nameof(EventStatus.ONERROR) && p.AttemptCount >= attemptCeiling)
			&& !(p.AttemptCount < attemptCeiling
				&& ((p.ClaimId == null
						&& (p.Status == nameof(EventStatus.PENDING) || p.Status == nameof(EventStatus.ONERROR))
						&& (p.NextAttemptOn == null || p.NextAttemptOn <= now))
					|| (p.Status == nameof(EventStatus.PROCESSING) && p.NextAttemptOn != null && p.NextAttemptOn <= now)));

	/// <summary>
	/// Releases the events of <paramref name="claimId"/> that an earlier event of their key, not held by
	/// this claim, still has to precede.
	/// </summary>
	private async Task ReleaseOutOfOrderAsync(Guid claimId, DateTime now, int attemptCeiling, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventOutbox, Guid> outOfOrder = DataQuery
			.For<TDataEventOutbox>()
			.InnerJoin<TDataEventOutbox>((e, p) => p.OrderingKey == e.OrderingKey
				&& p.Sequence < e.Sequence
				&& p.Status != nameof(EventStatus.PROCESSED)
				&& !(p.Status == nameof(EventStatus.ONERROR) && p.AttemptCount >= attemptCeiling)
				&& (p.ClaimId == null || p.ClaimId != claimId), "p")
			.Where(e => e.ClaimId == claimId)
			.Select(e => e.KeyId);

		var blocked = new HashSet<Guid>();
		await foreach (Guid keyId in _outboxRepository.QueryAsync(outOfOrder, cancellationToken).ConfigureAwait(false))
		{
			_ = blocked.Add(keyId);
		}

		if (blocked.Count == 0)
		{
			return;
		}

		List<Guid> eventIds = [.. blocked];
		DataQuery<TDataEventOutbox, TDataEventOutbox> held = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => eventIds.Contains(e.KeyId) && e.ClaimId == claimId)
			.Build();

		_ = await _outboxRepository
			.UpdateAsync(held, Release(now, TimeSpan.Zero), cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// The given events, restricted to the given claim when there is one.
	/// </summary>
	private static DataQuery<TDataEventOutbox, TDataEventOutbox> Held(List<Guid> eventIds, Guid? claimId) =>
		claimId is { } claim
			? DataQuery.For<TDataEventOutbox>()
				.Where(e => eventIds.Contains(e.KeyId) && e.ClaimId == claim)
				.Build()
			: DataQuery.For<TDataEventOutbox>()
				.Where(e => eventIds.Contains(e.KeyId))
				.Build();

	private static DataUpdater<TDataEventOutbox> Release(DateTime now, TimeSpan delay) => DataUpdater
		.For<TDataEventOutbox>()
		.SetProperty(e => e.Status, nameof(EventStatus.PENDING))
		.SetProperty(e => e.ClaimId, (Guid?)null)
		.SetProperty(e => e.NextAttemptOn, delay > TimeSpan.Zero ? now.Add(delay) : null)
		.SetProperty(e => e.AttemptCount, e => e.AttemptCount - 1)
		.SetProperty(e => e.UpdatedOn, now);

	private static TimeSpan Backoff(int attempts) => TimeSpan.FromSeconds(attempts switch
	{
		< 2 => 20,
		2 => 40,
		3 => 80,
		4 => 160,
		_ => 320
	});

	/// <summary>
	/// Reads the events held under <paramref name="claimId"/>, failing those that cannot be converted.
	/// </summary>
	private async Task<IReadOnlyList<IIntegrationEvent>> ReadClaimAsync(Guid claimId, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventOutbox, TDataEventOutbox> selectSpec = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.ClaimId == claimId)
			.OrderBy(e => e.Sequence)
			.Build();

		var list = new List<IIntegrationEvent>();
		var conversionFailures = new List<FailedOutboxEvent>();

		await foreach (TDataEventOutbox entity in _outboxRepository.QueryAsync(selectSpec, cancellationToken).ConfigureAwait(false))
		{
			try
			{
				list.Add(_converter.ConvertDataToEvent(entity));
			}
			catch (Exception ex)
				when (ex is InvalidOperationException or ValidationException)
			{
				conversionFailures.Add(new FailedOutboxEvent(entity.KeyId, ex.Message) { ClaimId = claimId });
			}
		}

		if (conversionFailures.Count > 0)
		{
			await FailAsync(conversionFailures, cancellationToken).ConfigureAwait(false);
		}

		return list;
	}

	/// <summary>
	/// Closes the claims that expired on the last allowed attempt.
	/// </summary>
	/// <remarks>
	/// Such an event can no longer be claimed, and its worker stopped or crashed before failing it: it
	/// would otherwise read as in progress forever. It is recorded as failed, for inspection.
	/// </remarks>
	private async Task CloseExhaustedClaimsAsync(DateTime now, int attemptCeiling, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventOutbox, TDataEventOutbox> abandoned = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.Status == nameof(EventStatus.PROCESSING)
				&& e.NextAttemptOn != null
				&& e.NextAttemptOn <= now
				&& e.AttemptCount >= attemptCeiling)
			.Build();

		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
			.SetProperty(e => e.ErrorMessage, "The claim on the last allowed attempt expired before the event was completed or failed.")
			.SetProperty(e => e.ClaimId, (Guid?)null)
			.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
			.SetProperty(e => e.UpdatedOn, now);

		_ = await _outboxRepository
			.UpdateAsync(abandoned, updater, cancellationToken)
			.ConfigureAwait(false);
	}

	private async Task<int> ReadAttemptCountAsync(Guid eventId, Guid? claimId, CancellationToken cancellationToken)
	{
		DataQuery<TDataEventOutbox, int> query = claimId is { } claim
			? DataQuery.For<TDataEventOutbox>()
				.Where(e => e.KeyId == eventId && e.ClaimId == claim)
				.Take(1)
				.Select(e => e.AttemptCount)
			: DataQuery.For<TDataEventOutbox>()
				.Where(e => e.KeyId == eventId)
				.Take(1)
				.Select(e => e.AttemptCount);

		return await _outboxRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	/// Best-effort release of every event held under <paramref name="claimId"/>, used when a claim cannot
	/// be handed to the caller. A failure leaves the events to the lease expiry.
	/// </summary>
	private async Task ReleaseClaimSafeAsync(Guid claimId)
	{
		DataQuery<TDataEventOutbox, TDataEventOutbox> held = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.ClaimId == claimId && e.Status == nameof(EventStatus.PROCESSING))
			.Build();

		try
		{
			_ = await _outboxRepository
				.UpdateAsync(held, Release(DateTime.UtcNow, TimeSpan.Zero), CancellationToken.None)
				.ConfigureAwait(false);
		}
#pragma warning disable CA1031 // The original failure is the one to surface.
		catch (Exception)
#pragma warning restore CA1031
		{
		}
	}
}
