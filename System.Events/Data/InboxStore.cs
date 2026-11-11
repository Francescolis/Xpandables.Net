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
using System.Runtime.ExceptionServices;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Data;

/// <summary>
/// ADO.NET implementation of <see cref="IInboxStore"/> enabling idempotent consumption.
/// </summary>
/// <typeparam name="TDataEventInbox">Inbox data type.</typeparam>
/// <remarks>
/// <para>
/// This class implements the inbox pattern using raw ADO.NET (not Entity Framework Core): an event is processed once
/// per consumer once it is completed. An event whose receiver fails, or does not complete it before its lease expires,
/// is received again, so a consumer can run more than once for one event.
/// </para>
/// </remarks>
public sealed partial class InboxStore<
	TDataEventInbox> : IInboxStore
	where TDataEventInbox : class, IDataEventInbox
{
	// The row of an event for a consumer: compiled once, only the arguments change.
	private static readonly CompiledDataQuery<TDataEventInbox, Guid, string, TDataEventInbox> RowOf =
		DataQuery.Compile<TDataEventInbox, Guid, string, TDataEventInbox>(args => DataQuery.For<TDataEventInbox>()
			.Where(e => e.KeyId == args.Value1 && e.Consumer == args.Value2)
			.Build());

	private readonly IDataUnitOfWork _unitOfWork;
	private readonly IDataRepository<TDataEventInbox> _inboxRepository;
	private readonly IEventConverter<TDataEventInbox, IIntegrationEvent> _converter;
	private readonly IOptionsMonitor<InboxOptions>? _inboxOptions;
	private readonly IOptionsMonitor<SchedulerOptions>? _schedulerOptions;
	private readonly TimeProvider _clock;
	private readonly ILogger _logger;

	/// <summary>
	/// Initializes a new instance of the InboxStore class.
	/// </summary>
	/// <param name="unitOfWork">The ADO.NET unit of work.</param>
	/// <param name="converterFactory">The event converter factory.</param>
	/// <param name="inboxOptions">The inbox options (the attempt limit); the defaults when <see langword="null"/>.</param>
	/// <param name="schedulerOptions">The options supplying the retry delays
	/// (<see cref="SchedulerOptions.EventRetryBaseDelay"/>, <see cref="SchedulerOptions.EventRetryMaxDelay"/>); the defaults
	/// when <see langword="null"/>.</param>
	/// <param name="timeProvider">The clock of the <c>CreatedOn</c> and <c>UpdatedOn</c> stamps (and of a first receipt's
	/// provisional lease); leases and retry times are on the database's clock. <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	/// <param name="logger">The logger reporting suspended events; none when <see langword="null"/>.</param>
	public InboxStore(
		[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
		IEventConverterProvider converterFactory,
		IOptionsMonitor<InboxOptions>? inboxOptions = null,
		IOptionsMonitor<SchedulerOptions>? schedulerOptions = null,
		TimeProvider? timeProvider = null,
		ILogger<InboxStore<TDataEventInbox>>? logger = null)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(converterFactory);

		_unitOfWork = unitOfWork;
		_inboxRepository = unitOfWork.GetRepository<TDataEventInbox>();
		_converter = converterFactory.GetInboxEventConverter<TDataEventInbox>();
		_inboxOptions = inboxOptions;
		_schedulerOptions = schedulerOptions;
		_clock = timeProvider ?? TimeProvider.System;
		_logger = (ILogger?)logger ?? NullLogger.Instance;
	}

	/// <inheritdoc />
	public async Task<InboxReceiveResult> ReceiveAsync(
		IIntegrationEvent @event,
		string consumer,
		TimeSpan? visibilityTimeout = default,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);
		ArgumentException.ThrowIfNullOrWhiteSpace(consumer);

		DateTime now = UtcNow;
		TimeSpan lease = visibilityTimeout ?? Options.Lease;
		int leaseMs = LeaseMs(lease);
		Guid eventId = @event.EventId;

		IDataQuery<TDataEventInbox, TDataEventInbox> query = RowOf.Bind(eventId, consumer);

		TDataEventInbox? existing = await _inboxRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);

		if (existing is null)
		{
			return await InsertAsync(@event, consumer, now, lease, query, cancellationToken).ConfigureAwait(false);
		}

		// Settled rows answer at once; a held or failed row is tried below, on the database's clock.
		if (Settled(existing, eventId) is { } settled)
		{
			return settled;
		}

		// Due: a failed event whose retry time has come, or one whose receiver's lease expired (it died or hung).
		DataQuery<TDataEventInbox, TDataEventInbox> dueQuery = DataQuery
			.For<TDataEventInbox>()
			.Where(e => e.KeyId == eventId && e.Consumer == consumer)
			.Where(Due())
			.Build();

		int maxAttempts = MaxAttempts;
		if (existing.AttemptCount >= maxAttempts)
		{
			// The receiver of the last attempt did not report back: the event is suspended like one that failed.
			DataUpdater<TDataEventInbox> suspend = DataUpdater
				.For<TDataEventInbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.SUSPENDED))
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
				.SetProperty(e => e.UpdatedOn, now);
			if (await _inboxRepository.UpdateAsync(dueQuery, suspend, cancellationToken).ConfigureAwait(false) == 0)
			{
				// Not due on the database's clock, or the row changed since it was read (its holder completed or failed
				// it): report it as it is now.
				return await StateAsync(query, eventId, cancellationToken).ConfigureAwait(false);
			}

			LogSuspended(_logger, eventId, consumer, existing.AttemptCount);
			EventsTelemetry.Count(EventsTelemetry.InboxSuspended, EventsTelemetry.ConsumerTag, consumer);
			return new InboxReceiveResult(eventId, EventStatus.SUSPENDED);
		}

		// One conditional update: of two receivers retrying the same row, only the one whose update matched runs it.
		var claimId = Guid.NewGuid();
		DataUpdater<TDataEventInbox> claim = DataUpdater
			.For<TDataEventInbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSING))
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.ClaimId, claimId)
			.SetProperty(e => e.NextAttemptOn, e => (DateTime?)DataFunctions.UtcNow().AddMilliseconds(leaseMs))
			.SetProperty(e => e.AttemptCount, e => e.AttemptCount + 1)
			.SetProperty(e => e.UpdatedOn, now);

		int claimed = await _inboxRepository
			.UpdateAsync(dueQuery, claim, cancellationToken)
			.ConfigureAwait(false);

		return claimed == 1
			? new InboxReceiveResult(eventId, EventStatus.ACCEPTED) { ClaimId = claimId }
			: await StateAsync(query, eventId, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task CompleteAsync(
		CancellationToken cancellationToken,
		params CompletedInboxEvent[] events)
	{
		ArgumentNullException.ThrowIfNull(events);
		ArgumentOutOfRangeException.ThrowIfEqual(events.Length, 0);

		DateTime now = UtcNow;

		foreach (CompletedInboxEvent evt in events)
		{
			DataQuery<TDataEventInbox, TDataEventInbox> query = Fenced(evt.EventId, evt.Consumer, evt.ClaimId);

			DataUpdater<TDataEventInbox> updater = DataUpdater
				.For<TDataEventInbox>()
				.SetProperty(e => e.Status, nameof(EventStatus.PROCESSED))
				.SetProperty(e => e.ErrorMessage, (string?)null)
				.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);

			await _inboxRepository
				.UpdateAsync(query, updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	/// <remarks>The attempt was counted when the event was received. Past <see cref="InboxOptions.MaxAttempts"/> the event
	/// is suspended (a warning is logged); otherwise its retry is scheduled after
	/// <see cref="SchedulerOptions.EventRetryBaseDelay"/>, doubled per attempt up to
	/// <see cref="SchedulerOptions.EventRetryMaxDelay"/>. The retry time is on the database's clock.</remarks>
	public async Task FailAsync(
		CancellationToken cancellationToken,
		params FailedInboxEvent[] failures)
	{
		ArgumentNullException.ThrowIfNull(failures);
		ArgumentOutOfRangeException.ThrowIfEqual(failures.Length, 0);

		DateTime now = UtcNow;
		int maxAttempts = MaxAttempts;
		SchedulerOptions retry = _schedulerOptions?.CurrentValue ?? new SchedulerOptions();

		foreach (FailedInboxEvent failure in failures)
		{
			DataQuery<TDataEventInbox, TDataEventInbox> query = Fenced(failure.EventId, failure.Consumer, failure.ClaimId);

			// No row: the event is not (or no longer) held under this claim.
			TDataEventInbox? row = await _inboxRepository
				.QueryFirstOrDefaultAsync(query, cancellationToken)
				.ConfigureAwait(false);
			if (row is null)
			{
				continue;
			}

			int attempts = row.AttemptCount;

			bool suspended = attempts >= maxAttempts;
			DataUpdater<TDataEventInbox> updater = DataUpdater
				.For<TDataEventInbox>()
				.SetProperty(e => e.Status, suspended ? nameof(EventStatus.SUSPENDED) : nameof(EventStatus.ONERROR))
				.SetProperty(e => e.ErrorMessage, failure.Error)
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.UpdatedOn, now);
			double delayMs = Math.Min(int.MaxValue, Math.Ceiling(RetryDelay(attempts, retry).TotalMilliseconds));   // SQL Server's DATEADD takes an int
			updater = suspended
				? updater.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
				: updater.SetProperty(e => e.NextAttemptOn, e => (DateTime?)DataFunctions.UtcNow().AddMilliseconds(delayMs));

			await _inboxRepository
				.UpdateAsync(query, updater, cancellationToken)
				.ConfigureAwait(false);

			if (suspended)
			{
				LogSuspended(_logger, failure.EventId, failure.Consumer, attempts);
				EventsTelemetry.Count(EventsTelemetry.InboxSuspended, EventsTelemetry.ConsumerTag, failure.Consumer);
			}
		}
	}

	/// <inheritdoc />
	/// <remarks>The row stays held with its lease expired now, on the database's clock, so the next receive claims it;
	/// the attempt counted when it was received is taken back. A release without a claim (<see cref="Guid.Empty"/>), or
	/// under a claim the row no longer holds, changes nothing.</remarks>
	public async Task ReleaseAsync(
		CancellationToken cancellationToken,
		params ReleasedInboxEvent[] events)
	{
		ArgumentNullException.ThrowIfNull(events);
		ArgumentOutOfRangeException.ThrowIfEqual(events.Length, 0);

		DateTime now = UtcNow;

		foreach (ReleasedInboxEvent released in events)
		{
			// Fenced does not fence on Guid.Empty: a release always needs the row's claim.
			if (released.ClaimId == Guid.Empty)
			{
				continue;
			}

			DataUpdater<TDataEventInbox> updater = DataUpdater
				.For<TDataEventInbox>()
				.SetProperty(e => e.ClaimId, (Guid?)null)
				.SetProperty(e => e.NextAttemptOn, e => (DateTime?)DataFunctions.UtcNow())
				.SetProperty(e => e.AttemptCount, e => e.AttemptCount - 1)
				.SetProperty(e => e.UpdatedOn, now);

			await _inboxRepository
				.UpdateAsync(Fenced(released.EventId, released.Consumer, released.ClaimId), updater, cancellationToken)
				.ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	public async Task<IReadOnlyList<SuspendedInboxEvent>> ListSuspendedAsync(string? consumer, int skip, int take, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(skip);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

		DataQuery<TDataEventInbox, TDataEventInbox> query = DataQuery
			.For<TDataEventInbox>()
			.Where(Suspended(consumer))
			.OrderBy(e => e.Sequence)
			.Skip(skip)
			.Take(take)
			.Build();

		var suspended = new List<SuspendedInboxEvent>();
		await foreach (TDataEventInbox row in _inboxRepository.QueryAsync(query, cancellationToken).ConfigureAwait(false))
		{
			suspended.Add(new SuspendedInboxEvent(row.KeyId, row.Consumer, row.EventName, row.AttemptCount, row.ErrorMessage,
				StoredTime.AsUtc(row.CreatedOn), StoredTime.AsUtc(row.UpdatedOn)));
		}

		return suspended;
	}

	/// <inheritdoc />
	/// <remarks>Only a <see cref="EventStatus.SUSPENDED"/> receipt changes: no receiver holds one (suspending clears the
	/// claim), so the update races no consumer.</remarks>
	public async Task<bool> RequeueAsync(Guid eventId, string consumer, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(consumer);

		return await _inboxRepository
			.UpdateAsync(DataQuery.For<TDataEventInbox>().Where(e => e.KeyId == eventId).Where(Suspended(consumer)).Build(), Requeued(), cancellationToken)
			.ConfigureAwait(false) > 0;
	}

	/// <inheritdoc />
	public Task<int> RequeueAllSuspendedAsync(string? consumer, CancellationToken cancellationToken = default) =>
		_inboxRepository.UpdateAsync(DataQuery.For<TDataEventInbox>().Where(Suspended(consumer)).Build(), Requeued(), cancellationToken);

	/// <inheritdoc />
	public Task<int> PurgeSuspendedAsync(DateTimeOffset olderThan, string? consumer, CancellationToken cancellationToken = default)
	{
		DateTime cutoff = olderThan.UtcDateTime;
		return _inboxRepository.DeleteAsync(
			DataQuery.For<TDataEventInbox>().Where(Suspended(consumer)).Where(e => e.UpdatedOn != null && e.UpdatedOn < cutoff).Build(),
			cancellationToken);
	}

	private static Expression<Func<TDataEventInbox, bool>> Suspended(string? consumer) =>
		consumer is null
			? e => e.Status == nameof(EventStatus.SUSPENDED)
			: e => e.Status == nameof(EventStatus.SUSPENDED) && e.Consumer == consumer;

	// Failed with its retry due and no attempt counted: the next receive claims it.
	private DataUpdater<TDataEventInbox> Requeued() => DataUpdater
		.For<TDataEventInbox>()
		.SetProperty(e => e.Status, nameof(EventStatus.ONERROR))
		.SetProperty(e => e.AttemptCount, 0)
		.SetProperty(e => e.ErrorMessage, (string?)null)
		.SetProperty(e => e.NextAttemptOn, (DateTime?)null)
		.SetProperty(e => e.ClaimId, (Guid?)null)
		.SetProperty(e => e.UpdatedOn, UtcNow);

	private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

	// Doubled per attempt from the base delay, capped, then spread over ±20 % unless jitter is off.
	private static TimeSpan RetryDelay(int attempts, SchedulerOptions retry)
	{
		TimeSpan delay = SchedulerBackoff.GetRetryDelay(Math.Max(attempts, 1), retry.EventRetryBaseDelay, retry.EventRetryMaxDelay);
		return retry.UseBackoffJitter ? SchedulerBackoff.Jitter(delay) : delay;
	}

	// A lease in whole milliseconds, at most int.MaxValue (about 24.8 days): SQL Server's DATEADD takes an int.
	private static int LeaseMs(TimeSpan lease) => (int)Math.Min(int.MaxValue, Math.Ceiling(lease.TotalMilliseconds));

	// The row of the event for the consumer, restricted to the one still holding the claim when one is given.
	private static DataQuery<TDataEventInbox, TDataEventInbox> Fenced(Guid eventId, string consumer, Guid? claimId)
	{
		DataQueryBuilder<TDataEventInbox> builder = DataQuery
			.For<TDataEventInbox>()
			.Where(e => e.KeyId == eventId && e.Consumer == consumer);

		if (claimId is { } claim && claim != Guid.Empty)
		{
			builder = builder.Where(e => e.ClaimId == claim);
		}

		return builder.Build();
	}

	// The result for a settled row: processed, suspended, or an unrecognized status (treated as processed rather than run
	// again). Null for a held or failed row, which the receive tries to claim.
	private static InboxReceiveResult? Settled(TDataEventInbox row, Guid eventId) =>
		row.Status switch
		{
			nameof(EventStatus.PROCESSING) or nameof(EventStatus.ONERROR) => null,
			nameof(EventStatus.SUSPENDED) => new InboxReceiveResult(eventId, EventStatus.SUSPENDED),
			_ => new InboxReceiveResult(eventId, EventStatus.DUPLICATE),
		};

	// The row as it is: settled, or held or failed until its NextAttemptOn (the retry time to report).
	private static InboxReceiveResult StateOf(TDataEventInbox row, Guid eventId) =>
		Settled(row, eventId)
			?? new InboxReceiveResult(eventId, row.Status == nameof(EventStatus.ONERROR) ? EventStatus.ONERROR : EventStatus.PROCESSING)
			{
				RetryAfter = StoredTime.AsUtc(row.NextAttemptOn),
			};

	// A conditional update matched no row: not due on the database's clock, or another receiver changed the row. Read again,
	// it says which (a row gone is another receiver's).
	private async Task<InboxReceiveResult> StateAsync(IDataQuery<TDataEventInbox, TDataEventInbox> query, Guid eventId, CancellationToken cancellationToken) =>
		await _inboxRepository.QueryFirstOrDefaultAsync(query, cancellationToken).ConfigureAwait(false) is { } row
			? StateOf(row, eventId)
			: new InboxReceiveResult(eventId, EventStatus.PROCESSING);

	private int MaxAttempts => Math.Max(1, Options.MaxAttempts);

	// Without an options monitor, the defaults: one instance for every call.
	private static readonly InboxOptions DefaultOptions = new();

	private InboxOptions Options => _inboxOptions?.CurrentValue ?? DefaultOptions;

	// Due for a new attempt: failed with its retry time reached (or unknown: a null NextAttemptOn), or processing
	// with an expired lease, on the database's clock.
	private static Expression<Func<TDataEventInbox, bool>> Due() =>
		e => (e.Status == nameof(EventStatus.ONERROR) && (e.NextAttemptOn == null || e.NextAttemptOn <= DataFunctions.UtcNow()))
			|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= DataFunctions.UtcNow());

	private async Task<InboxReceiveResult> InsertAsync(
		IIntegrationEvent @event,
		string consumer,
		DateTime now,
		TimeSpan lease,
		IDataQuery<TDataEventInbox, TDataEventInbox> query,
		CancellationToken cancellationToken)
	{
		TDataEventInbox entity = _converter.ConvertEventToData(@event);
		entity.SetStatus(nameof(EventStatus.PROCESSING), now);
		entity.CreatedOn = now;
		entity.Consumer = consumer;
		var claimId = Guid.NewGuid();
		entity.ClaimId = claimId;
		entity.NextAttemptOn = now.Add(lease);
		entity.AttemptCount = 1;

		// The (KeyId, Consumer) primary key raises 2627 on SQL Server.
		InsertFailure? failure = await Savepoints
			.TryInsertAsync(_unitOfWork, _logger, _inboxRepository, [entity], "2627", cancellationToken)
			.ConfigureAwait(false);

		if (failure is null)
		{
			// The lease on the database's clock. The instance's own clock wrote a provisional one with the row: it stands only
			// when this update does not run (the receiver died in between), so the row still expires. Not cancellable: the
			// row is inserted, and a cancellation now would leave the provisional lease, its attempt counted and no claim
			// returned to release it.
			int leaseMs = LeaseMs(lease);
			_ = await _inboxRepository
				.UpdateAsync(
					Fenced(@event.EventId, consumer, claimId),
					DataUpdater.For<TDataEventInbox>().SetProperty(e => e.NextAttemptOn, e => (DateTime?)DataFunctions.UtcNow().AddMilliseconds(leaseMs)),
					CancellationToken.None)
				.ConfigureAwait(false);
			return new InboxReceiveResult(@event.EventId, EventStatus.ACCEPTED) { ClaimId = claimId };
		}

		// Another receiver of the same event and consumer inserted first (a unique-key violation): it is processing it.
		// The database already rolled back the whole transaction: the winner cannot be read, so its retry time is unknown.
		if (failure.TransactionAborted)
		{
			return new InboxReceiveResult(@event.EventId, EventStatus.PROCESSING);
		}

		TDataEventInbox? winner = await _inboxRepository
			.QueryFirstOrDefaultAsync(query, cancellationToken)
			.ConfigureAwait(false);

		if (winner is not null)
		{
			// The winner's state, as a receive that reads the row reports it (a settled event is no redelivery); a row
			// that is already due again is the winner's to claim.
			return StateOf(winner, @event.EventId);
		}

		// Under a snapshot the re-read cannot see the winner (see LostRace): the error itself says it.
		if (LostRace.ReadsASnapshot(_unitOfWork) && LostRace.IsReportedBy(failure.Exception, "2627"))
		{
			return new InboxReceiveResult(@event.EventId, EventStatus.PROCESSING);
		}

		ExceptionDispatchInfo.Throw(failure.Exception);
		return default!;
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Inbox event {EventId} for consumer {Consumer} is suspended after {Attempts} attempts; it will not be processed again")]
	private static partial void LogSuspended(ILogger logger, Guid eventId, string consumer, int attempts);
}
