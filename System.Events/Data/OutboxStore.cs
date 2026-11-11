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
using System.Events.IntegrationEvents;
using System.Linq.Expressions;
using System.Text;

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
	private readonly IDataUnitOfWork _unitOfWork;
	private readonly IDataRepository<TDataEventOutbox> _outboxRepository;
	private readonly IIntegrationEventEnricher _eventEnricher;
	private readonly IEventConverter<TDataEventOutbox, IIntegrationEvent> _converter;
	private readonly IOptionsMonitor<SchedulerOptions>? _options;
	private readonly TimeProvider _clock;

	/// <summary>
	/// The most events one claim returns, the largest scheduler batch.
	/// </summary>
	public const int MaxClaimBatch = SchedulerOptions.MaxBatchSize;

	// The width of the PartitionKey column.
	private const int MaxPartitionKeyLength = 100;

	/// <summary>
	/// Initializes a new instance of the OutboxStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work.</param>
	/// <param name="converterFactory">The factory used to obtain event converters.</param>
	/// <param name="eventEnricher">The enricher used to enrich integration events before processing.</param>
	/// <param name="schedulerOptions">The scheduler options supplying the retry delays; the defaults when
	/// <see langword="null"/>.</param>
	/// <param name="timeProvider">The clock for the <c>CreatedOn</c> and <c>UpdatedOn</c> stamps (leases and retry times are
	/// the database's); <see cref="TimeProvider.System"/> when <see langword="null"/>.</param>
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

		_unitOfWork = unitOfWork;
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
		DateTime now = UtcNow;
		EventsTelemetry.CurrentTraceContext(out string? traceParent, out string? traceState);

		foreach (IIntegrationEvent? @event in enriched)
		{
			if (@event.PartitionKey is { Length: > MaxPartitionKeyLength } key)
			{
				throw new ArgumentException(
					$"The partition key of event {@event.EventId} has {key.Length} characters; at most {MaxPartitionKeyLength} are stored.",
					nameof(events));
			}

			TDataEventOutbox entity = _converter.ConvertEventToData(@event);
			entity.SetStatus(nameof(EventStatus.PENDING), now);
			entity.CreatedOn = now;
			entity.TraceParent = traceParent;
			entity.TraceState = traceState;

			// A pending row is claimable once NextAttemptOn is reached, on the database's clock: every NotBefore is stored (one
			// already past is no wait), so that an instance whose clock runs ahead does not deliver early. Always UTC: SQLite
			// compares the stored text.
			entity.NextAttemptOn = @event.NotBefore is { } notBefore && notBefore != default ? notBefore.UtcDateTime : null;
			list.Add(entity);
		}

		await _outboxRepository
			.InsertAsync(list, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	/// <remarks>One statement per database (SQL Server, PostgreSQL, SQLite) on the database's clock, in a transaction of its
	/// own unless the caller's is open: the candidates are read in sequence order without waiting for the rows another claim
	/// holds (<c>UPDLOCK, READPAST</c>; <c>FOR UPDATE SKIP LOCKED</c>), those behind an unfinished event of their key outside
	/// the claim are left, and the others are marked claimed at once. At most <see cref="MaxClaimBatch"/> events are claimed.
	/// The attempt counts at claim time, so an event that crashes or hangs its worker still reaches
	/// <paramref name="maxAttempts"/>. A parked event holds its key back unless
	/// <see cref="SchedulerOptions.SkipParkedInOrdering"/>. In a transaction of its own, a deadlock or a serialization failure
	/// runs the claim again (<see cref="IDataUnitOfWork.ExecuteInTransactionAsync"/>).</remarks>
	public async Task<OutboxClaim> ClaimAsync(
		int maxEvents,
		TimeSpan lease,
		int? maxAttempts = null,
		CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEvents);

		int take = Math.Min(maxEvents, MaxClaimBatch);
		var claimId = Guid.NewGuid();
		// Quoted as the database's repositories write (a definition of your own, an attached SQLite schema), and bound in the
		// order of the placeholders.
		OutboxSql sql = OutboxSql.For<TDataEventOutbox>(_unitOfWork.ConnectionScope.Definition);
		int leaseMs = (int)Math.Min(int.MaxValue, Math.Ceiling(lease.TotalMilliseconds));
		int ceiling = maxAttempts ?? int.MaxValue;
		int skipParked = (_options?.CurrentValue.SkipParkedInOrdering ?? false) ? 1 : 0;
		DateTime now = UtcNow;
		SqlParameter[] Bind(IReadOnlyList<string> names) =>
		[
			.. names.Select(name => new SqlParameter
			{
				Name = name,
				Value = name switch
				{
					"take" => take,
					"claim" => claimId,
					"leaseMs" => leaseMs,
					"maxAttempts" => ceiling,
					"skipParked" => skipParked,
					"now" => now,
					_ => throw new Diagnostics.UnreachableException($"The outbox claim has no parameter '{name}'."),
				},
			}),
		];
		SqlParameter[] parameters = Bind(sql.ClaimParameters);

		// SQL Server keeps the candidates' locks until the update only inside a transaction: the claim runs in one of its own
		// (or the caller's), and a deadlock or a serialization failure runs it again in a new one.
		bool ownTransaction = _unitOfWork.CurrentTransaction is not { IsCompleted: false };
		List<ClaimedRow> rows = await _unitOfWork.ExecuteInTransactionAsync(
			(Repository: _outboxRepository, Sql: sql.Claim, Parameters: parameters, Take: take),
			static async (state, cancellation) =>
			{
				var claimed = new List<ClaimedRow>(state.Take);
				await foreach (ClaimedRow row in state.Repository
					.QueryRawAsync(state.Sql, ReadClaimedRow, state.Parameters, cancellation).ConfigureAwait(false))
				{
					claimed.Add(row);
				}

				return claimed;
			},
			cancellationToken: cancellationToken).ConfigureAwait(false);

		rows.Sort(static (left, right) => left.Sequence.CompareTo(right.Sequence));
		var events = new List<IntegrationEventEnvelope>(rows.Count);
		var attempts = new Dictionary<Guid, int>(rows.Count);
		foreach (ClaimedRow row in rows)
		{
			events.Add(row.ToEnvelope());
			attempts[row.KeyId] = row.AttemptCount;
		}

		// Fewer than asked while a claimable event no other claim holds remains: another worker's claim cut this one short.
		bool contended = ownTransaction
			&& rows.Count < take
			&& await AnyClaimableAsync(sql.AnyClaimable, Bind(sql.AnyClaimableParameters), cancellationToken).ConfigureAwait(false);

		return new OutboxClaim(claimId, events) { AttemptCounts = attempts, Contended = contended };
	}

	/// <inheritdoc />
	/// <remarks>One seek on the <c>(Status, NextAttemptOn)</c> index, on the database's clock.</remarks>
	public async Task<DateTimeOffset?> GetNextDueOnAsync(int? maxAttempts = null, CancellationToken cancellationToken = default)
	{
		int attemptCeiling = maxAttempts ?? int.MaxValue;
		DataQuery<TDataEventOutbox, DateTime?> query = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.Status == nameof(EventStatus.PENDING)
				&& e.NextAttemptOn != null
				&& e.NextAttemptOn > DataFunctions.UtcNow()
				&& e.ClaimId == null
				&& e.AttemptCount < attemptCeiling)
			.OrderBy(e => e.NextAttemptOn)
			.Take(1)
			.Select(e => e.NextAttemptOn);

		await foreach (DateTime? due in _outboxRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			return due is { } value ? StoredTime.ToOffset(value) : null;
		}

		return null;
	}

	/// <inheritdoc />
	/// <remarks>The first pending, unclaimed and due row in enqueue order, on the database's clock.</remarks>
	public async Task<DateTimeOffset?> GetOldestPendingDueOnAsync(int maxAttempts, CancellationToken cancellationToken = default)
	{
		DataQuery<TDataEventOutbox, TDataEventOutbox> query = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.Status == nameof(EventStatus.PENDING)
				&& e.ClaimId == null
				&& e.AttemptCount < maxAttempts
				&& (e.NextAttemptOn == null || e.NextAttemptOn <= DataFunctions.UtcNow()))
			.OrderBy(e => e.Sequence)
			.Take(1)
			.Build();

		TDataEventOutbox? row = await _outboxRepository.QueryFirstOrDefaultAsync(query, cancellationToken).ConfigureAwait(false);
		// Waiting since its due time, or since it was enqueued when its NotBefore was already past.
		return row is null ? null : StoredTime.ToOffset(row.NextAttemptOn is { } due && due > row.CreatedOn ? due : row.CreatedOn);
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
	public async Task<IReadOnlyCollection<Guid>> FailAsync(
		IEnumerable<FailedOutboxEvent> failures,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(failures);
		List<FailedOutboxEvent> failuresList = [.. failures];
		ArgumentOutOfRangeException.ThrowIfEqual(failuresList.Count, 0);

		DateTime now = UtcNow;
		SchedulerOptions options = _options?.CurrentValue ?? new SchedulerOptions();

		// One read for all the failures' attempt counts; a row whose claim changed (another worker holds it) is skipped.
		var eventIds = failuresList.ConvertAll(static failure => failure.EventId);
		DataQuery<TDataEventOutbox, TDataEventOutbox> rowsQuery = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => eventIds.Contains(e.KeyId))
			.Build();
		var rows = new Dictionary<Guid, (Guid? ClaimId, int AttemptCount)>();
		await foreach (TDataEventOutbox row in _outboxRepository
			.QueryAsync(rowsQuery, cancellationToken).ConfigureAwait(false))
		{
			rows[row.KeyId] = (row.ClaimId, row.AttemptCount);
		}

		var matched = new List<Guid>(failuresList.Count);
		foreach (FailedOutboxEvent failure in failuresList)
		{
			if (!rows.TryGetValue(failure.EventId, out (Guid? ClaimId, int AttemptCount) row)
				|| (failure.ClaimId is { } claim && claim != Guid.Empty && row.ClaimId != claim))
			{
				continue;
			}

			TimeSpan delay = SchedulerBackoff.GetRetryDelay(
				Math.Max(row.AttemptCount, 1),
				options.EventRetryBaseDelay,
				options.EventRetryMaxDelay);
			double delayMs = Milliseconds(options.UseBackoffJitter ? SchedulerBackoff.Jitter(delay) : delay);

			// Due on the database's clock, as the claim compares it.
			DataUpdater<TDataEventOutbox> updater = DataUpdater
				.For<TDataEventOutbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
				.SetProperty(e => e.ErrorMessage, failure.Error)
				.SetProperty(e => e.NextAttemptOn, e => (DateTime?)DataFunctions.UtcNow().AddMilliseconds(delayMs))
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			// Still fenced: the claim can change between the read and this update.
			if (await _outboxRepository
				.UpdateAsync(Fenced([failure.EventId], failure.ClaimId), updater, cancellationToken)
				.ConfigureAwait(false) > 0)
			{
				matched.Add(failure.EventId);
			}
		}

		return matched;
	}

	/// <inheritdoc />
	/// <remarks>A <see cref="DeferredOutboxEvent.RetryAfter"/> already past, or none, waits the retry delay of the event's
	/// deferral count (<see cref="SchedulerOptions.EventRetryBaseDelay"/> doubled per deferral up to
	/// <see cref="SchedulerOptions.EventRetryMaxDelay"/>, ±20 % with <see cref="SchedulerOptions.UseBackoffJitter"/>); one
	/// later than <see cref="SchedulerOptions.EventRetryMaxDelay"/> from now waits that delay instead, so that a far time
	/// neither hides the event nor holds its key back indefinitely.</remarks>
	public async Task<IReadOnlyCollection<Guid>> DeferAsync(IEnumerable<DeferredOutboxEvent> deferrals, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(deferrals);
		List<DeferredOutboxEvent> deferralList = [.. deferrals];
		ArgumentOutOfRangeException.ThrowIfEqual(deferralList.Count, 0);

		SchedulerOptions options = _options?.CurrentValue ?? new SchedulerOptions();
		int maxDeferrals = options.MaxDeferrals;
		DateTime now = UtcNow;

		// The deferral counts so far: the retry delay grows with them.
		List<Guid> ids = [.. deferralList.Select(static deferral => deferral.EventId).Distinct()];
		var deferralCounts = new Dictionary<Guid, int>(ids.Count);
		await foreach (TDataEventOutbox row in _outboxRepository
			.QueryAsync(DataQuery.For<TDataEventOutbox>().Where(e => ids.Contains(e.KeyId)).Build(), cancellationToken).ConfigureAwait(false))
		{
			deferralCounts[row.KeyId] = row.DeferralCount;
		}

		var counted = new List<Guid>();
		foreach (DeferredOutboxEvent deferral in deferralList)
		{
			TimeSpan delay = SchedulerBackoff.GetRetryDelay(
				deferralCounts.GetValueOrDefault(deferral.EventId) + 1,
				options.EventRetryBaseDelay,
				options.EventRetryMaxDelay);
			double fallbackMs = Milliseconds(options.UseBackoffJitter ? SchedulerBackoff.Jitter(delay) : delay);
			DateTime? retryAfter = deferral.RetryAfter is { } requested && StoredTime.AsUtc(requested) > now
				? (StoredTime.AsUtc(requested) - now > options.EventRetryMaxDelay ? now + options.EventRetryMaxDelay : StoredTime.AsUtc(requested))
				: null;

			// Under the bound the claim's attempt is taken back; at the bound the deferral counts. Only a row being processed
			// is deferred: without a claim id the update is not fenced, and must not touch a delivered or released row.
			int updated = await _outboxRepository
				.UpdateAsync(
					Fenced([deferral.EventId], deferral.ClaimId, e => e.Status == nameof(EventStatus.PROCESSING) && e.DeferralCount < maxDeferrals),
					Deferred(deferral.Reason, retryAfter, fallbackMs, now, takeBackTheAttempt: true),
					cancellationToken)
				.ConfigureAwait(false);
			if (updated == 0
				&& await _outboxRepository
					.UpdateAsync(
						Fenced([deferral.EventId], deferral.ClaimId, e => e.Status == nameof(EventStatus.PROCESSING) && e.DeferralCount >= maxDeferrals),
						Deferred(deferral.Reason, retryAfter, fallbackMs, now, takeBackTheAttempt: false),
						cancellationToken)
					.ConfigureAwait(false) > 0)
			{
				counted.Add(deferral.EventId);
			}
		}

		return counted;
	}

	// A delay in whole milliseconds, at most int.MaxValue (about 24.8 days): SQL Server's DATEADD takes an int.
	private static double Milliseconds(TimeSpan delay) => Math.Min(int.MaxValue, Math.Ceiling(delay.TotalMilliseconds));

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
	/// <remarks>Seeks the <c>(Status, AttemptCount)</c> prefix of the retry index, on the database's clock.</remarks>
	public async Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
		await _outboxRepository
			.CountAsync(DataQuery.For<TDataEventOutbox>().Where(Parked(maxAttempts)).Build(), cancellationToken)
			.ConfigureAwait(false);

	/// <inheritdoc />
	/// <remarks>The active rows that are not parked (<see cref="CountParkedAsync"/>), on the database's clock.</remarks>
	public async Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
		await _outboxRepository
			.CountAsync(DataQuery.For<TDataEventOutbox>().Where(e =>
				(e.Status == nameof(EventStatus.PENDING) || e.Status == nameof(EventStatus.ONERROR) || e.Status == nameof(EventStatus.PROCESSING))
				&& (e.AttemptCount < maxAttempts
					|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn > DataFunctions.UtcNow())))
				.Build(), cancellationToken)
			.ConfigureAwait(false);

	/// <inheritdoc />
	/// <remarks>Parked against the scheduler's <see cref="SchedulerOptions.MaxSchedulerRetries"/>, on the database's clock: an
	/// event held under a live lease is not listed.</remarks>
	public async Task<IReadOnlyList<ParkedOutboxEvent>> ListParkedAsync(int skip, int take, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(skip);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

		DataQuery<TDataEventOutbox, TDataEventOutbox> query = DataQuery
			.For<TDataEventOutbox>()
			.Where(Parked(MaxAttempts))
			.OrderBy(e => e.Sequence)
			.Skip(skip)
			.Take(take)
			.Build();

		var parked = new List<ParkedOutboxEvent>();
		await foreach (TDataEventOutbox row in _outboxRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			parked.Add(new ParkedOutboxEvent(row.KeyId, row.EventName, row.PartitionKey, row.AttemptCount, row.ErrorMessage,
				StoredTime.AsUtc(row.CreatedOn), StoredTime.AsUtc(row.UpdatedOn)));
		}

		return parked;
	}

	/// <inheritdoc />
	/// <remarks>The update is fenced on the parked predicate, so an event another worker claimed meanwhile (held under a
	/// live lease) is left alone. The requeued event keeps its place in its partition key's order.</remarks>
	public async Task<bool> RequeueAsync(Guid eventId, CancellationToken cancellationToken = default) =>
		await _outboxRepository
			.UpdateAsync(DataQuery.For<TDataEventOutbox>().Where(e => e.KeyId == eventId).Where(Parked(MaxAttempts)).Build(), Requeued(), cancellationToken)
			.ConfigureAwait(false) > 0;

	/// <inheritdoc />
	public Task<int> RequeueAllParkedAsync(CancellationToken cancellationToken = default) =>
		_outboxRepository.UpdateAsync(DataQuery.For<TDataEventOutbox>().Where(Parked(MaxAttempts)).Build(), Requeued(), cancellationToken);

	/// <inheritdoc />
	public Task<int> PurgeParkedAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
	{
		DateTime cutoff = olderThan.UtcDateTime;
		return _outboxRepository.DeleteAsync(
			DataQuery.For<TDataEventOutbox>().Where(Parked(MaxAttempts)).Where(e => e.UpdatedOn != null && e.UpdatedOn < cutoff).Build(),
			cancellationToken);
	}

	// The attempt limit parked events reached: the scheduler's.
	private int MaxAttempts => (int)Math.Min(int.MaxValue, (_options?.CurrentValue ?? new SchedulerOptions()).MaxSchedulerRetries);

	// Pending again, as a new event: attempts, deferrals, error, due time and claim reset.
	private DataUpdater<TDataEventOutbox> Requeued() => DataUpdater
		.For<TDataEventOutbox>()
		.SetProperty(e => e.Status, nameof(EventStatus.PENDING))
		.SetProperty(e => e.AttemptCount, 0)
		.SetProperty(e => e.DeferralCount, 0)
		.SetProperty(e => e.ErrorMessage, (string?)null)
		.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
		.SetProperty(e => e.ClaimId, (Guid?)null)
		.SetProperty(e => e.UpdatedOn, UtcNow);

	private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

	// Failing with the deferral's reason, due at its (bounded) RetryAfter, else after the fallback delay on the database's
	// clock.
	private static DataUpdater<TDataEventOutbox> Deferred(string reason, DateTime? retryAfter, double fallbackMs, DateTime now, bool takeBackTheAttempt)
	{
		DataUpdater<TDataEventOutbox> updater = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
			.SetProperty(e => e.ErrorMessage, reason)
			.SetProperty(e => e.ClaimId, (Guid?)null)
			.SetProperty(e => e.DeferralCount, e => e.DeferralCount + 1)
			.SetProperty(e => e.UpdatedOn, now);

		updater = retryAfter is { } due
			? updater.SetProperty(e => e.NextAttemptOn, (DateTime?)due)
			: updater.SetProperty(e => e.NextAttemptOn, e => (DateTime?)DataFunctions.UtcNow().AddMilliseconds(fallbackMs));

		return takeBackTheAttempt ? updater.SetProperty(e => e.AttemptCount, e => e.AttemptCount - 1) : updater;
	}

	private async Task<bool> AnyClaimableAsync(string sql, SqlParameter[] parameters, CancellationToken cancellationToken)
	{
		await foreach (int _ in _outboxRepository
			.QueryRawAsync(sql, static (DbDataReader _) => 1, parameters, cancellationToken).ConfigureAwait(false))
		{
			return true;
		}

		return false;
	}

	private static ClaimedRow ReadClaimedRow(DbDataReader reader) => new(
		reader.GetGuid(0),
		reader.GetString(1),
		reader.GetInt32(2),
		reader.IsDBNull(3) ? null : reader.GetString(3),
		reader.IsDBNull(4) ? null : reader.GetString(4),
		reader.IsDBNull(5) ? null : reader.GetString(5),
		reader.GetString(6),
		reader.GetDateTime(7),
		reader.GetInt32(8),
		reader.GetInt64(9),
		reader.IsDBNull(10) ? null : reader.GetString(10),
		reader.IsDBNull(11) ? null : reader.GetString(11));

	// A row the claim statement returned.
	private readonly record struct ClaimedRow(
		Guid KeyId,
		string EventName,
		int EventVersion,
		string? PartitionKey,
		string? CorrelationId,
		string? CausationId,
		string EventData,
		DateTime CreatedOn,
		int AttemptCount,
		long Sequence,
		string? TraceParent,
		string? TraceState)
	{
		// The row as the relay delivers it: the payload stays the stored JSON, read by the receiver or the bus's consumers.
		public IntegrationEventEnvelope ToEnvelope() => new()
		{
			EventId = KeyId,
			EventName = EventName,
			EventVersion = EventVersion,
			PartitionKey = PartitionKey,
			CorrelationId = CorrelationId,
			CausationId = CausationId,
			TraceParent = TraceParent,
			TraceState = TraceState,
			Payload = Encoding.UTF8.GetBytes(EventData),
			OccurredOn = StoredTime.AsUtc(CreatedOn),
		};
	}

	// At or over the attempt limit and neither delivered nor held under a live lease: failed rows, rows of a worker that died
	// on their last attempt, and rows released after the limit was lowered.
	private static Expression<Func<TDataEventOutbox, bool>> Parked(int maxAttempts) =>
		e => (e.Status == nameof(EventStatus.PENDING)
				|| e.Status == nameof(EventStatus.ONERROR)
				|| (e.Status == nameof(EventStatus.PROCESSING) && (e.NextAttemptOn == null || e.NextAttemptOn <= DataFunctions.UtcNow())))
			&& e.AttemptCount >= maxAttempts;

	// The rows of the events, restricted to those still holding the claim when one is given (Guid.Empty is no claim: no row
	// ever holds it), and to those matching the extra predicate when one is given.
	private static DataQuery<TDataEventOutbox, TDataEventOutbox> Fenced(
		List<Guid> eventIds,
		Guid? claimId,
		Expression<Func<TDataEventOutbox, bool>>? and = null)
	{
		DataQueryBuilder<TDataEventOutbox> builder = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => eventIds.Contains(e.KeyId));

		if (claimId is { } claim && claim != Guid.Empty)
		{
			builder = builder.Where(e => e.ClaimId == claim);
		}

		if (and is not null)
		{
			builder = builder.Where(and);
		}

		return builder.Build();
	}
}
