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
using System.Diagnostics;
using System.Events.IntegrationEvents;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Events.Integration;

/// <summary>
/// High-performance scheduled service that implements the <see cref="IScheduler"/> interface.
/// Provides optimized event processing with parallel execution, circuit breaker pattern, 
/// and comprehensive error handling for production environments.
/// </summary>
/// <remarks>
/// This implementation features:
/// <list type="bullet">
/// <item>Parallel delivery up to <see cref="SchedulerOptions.MaxConcurrentProcessors"/>, the events of one partition key one
/// after another</item>
/// <item>Circuit breaker pattern for fault tolerance</item>
/// <item>Failed events retried after an exponential delay; <see cref="ConsecutiveFailures"/> lets the host pace failed
/// runs with <see cref="SchedulerBackoff"/></item>
/// <item>One claim per run, fenced by its claim id, with a lease covering the whole batch</item>
/// <item>One DI scope and a hard timeout per event; events that reach the retry limit are parked</item>
/// <item>High-performance logging with <see cref="LoggerMessageAttribute"/> source generators</item>
/// <item>Memory-efficient processing with proper resource management</item>
/// </list>
/// </remarks>
public sealed partial class Scheduler : IDisposable, IScheduler
{
	private readonly ILogger<Scheduler> _logger;
	private readonly IDisposable? _optionsMonitor;
	private readonly IServiceScopeFactory _serviceScopeFactory;
	private readonly SchedulerMetrics _metrics;
	private readonly TimeProvider _clock;

	private volatile SchedulerOptions _options;

	// Held as an int so state transitions can be a single Interlocked.CompareExchange.
	private int _circuitBreakerStateValue = (int)CircuitBreakerState.Closed;
	private int _circuitBreakerFailureCount;
	private int _consecutiveFailures;
	private long _parkedEvents;

	// When the events that failed in the last run are due again (UTC ticks, 0 when none): an empty poll before then is no
	// sign of recovery; after it, the retries were delivered (by this or another instance) or parked.
	private long _retriesDueTicks;

	// When the next event waiting for its NotBefore is due (UTC ticks, 0 when unknown), as the last run found it.
	private long _nextDueTicks;

	// The outbox rows are counted at most this often, and only while the xpandables.events.outbox.rows gauge is observed.
	private static readonly TimeSpan OutboxRowsRefresh = TimeSpan.FromSeconds(30);

	// When the outbox rows may be counted again (UTC ticks).
	private long _outboxRowsDueTicks;

	// The empty contended claims run again at once in a row: at most MaxContendedReclaims, then the next tick.
	private const int MaxContendedReclaims = 3;
	private int _contendedReclaims;

	// Ticks rather than a captured closure: a 'volatile Func<DateTime>' would allocate a
	// delegate per failure to carry a single timestamp.
	private long _circuitBreakerLastFailureTicks = DateTime.MinValue.Ticks;

	private CircuitBreakerState _circuitBreakerState
	{
		get => (CircuitBreakerState)Volatile.Read(ref _circuitBreakerStateValue);
		set => Volatile.Write(ref _circuitBreakerStateValue, (int)value);
	}

	/// <summary>
	/// Initializes a new instance of the Scheduler class with the specified service scope factory, options monitor, and
	/// logger.
	/// </summary>
	/// <remarks>The scheduler subscribes to changes in the provided options monitor and reads them at the start of each
	/// run, so concurrency and the other settings change without restarting the application.</remarks>
	/// <param name="serviceScopeFactory">The factory used to create service scopes for dependency injection within scheduled tasks. Cannot be null.</param>
	/// <param name="options">The options monitor that provides configuration settings for the scheduler and notifies of changes at runtime.
	/// Cannot be null.</param>
	/// <param name="logger">The logger used to record scheduler events and diagnostic information. Cannot be null.</param>
	/// <param name="timeProvider">The clock for the per-event timeout and the circuit breaker; <see cref="TimeProvider.System"/>
	/// when <see langword="null"/>.</param>
	/// <exception cref="ArgumentNullException">Thrown if serviceScopeFactory, options, or logger is null.</exception>
	public Scheduler(
		IServiceScopeFactory serviceScopeFactory,
		IOptionsMonitor<SchedulerOptions> options,
		ILogger<Scheduler> logger,
		TimeProvider? timeProvider = null)
	{
		_serviceScopeFactory = serviceScopeFactory ?? throw new ArgumentNullException(nameof(serviceScopeFactory));
		_logger = logger ?? throw new ArgumentNullException(nameof(logger));
		_options = options?.CurrentValue ?? throw new ArgumentNullException(nameof(options));
		_clock = timeProvider ?? TimeProvider.System;
		_metrics = new SchedulerMetrics();

		// Nothing is resized here: each run reads MaxConcurrentProcessors, so a change can never fail the listener
		// chain (which would keep the listeners registered after this one from seeing it).
		_optionsMonitor = options.OnChange(newOptions =>
		{
			_options = newOptions;
			LogOptionsUpdated(_logger, newOptions.MaxConcurrentProcessors, newOptions.BatchSize,
					newOptions.CircuitBreakerFailureThreshold);
		});

		LogSchedulerInitialized(_logger, _options.MaxConcurrentProcessors, _options.BatchSize,
			(int)_options.SchedulerFrequency);
	}

	/// <inheritdoc />
	public int ConsecutiveFailures => Volatile.Read(ref _consecutiveFailures);

	/// <summary>
	/// Gets the number of events this scheduler parked: they failed <see cref="SchedulerOptions.MaxSchedulerRetries"/>
	/// times and are no longer retried.
	/// </summary>
	public long ParkedEvents => Interlocked.Read(ref _parkedEvents);

	/// <inheritdoc />
	public DateTimeOffset? NextDueOn => Interlocked.Read(ref _nextDueTicks) is var ticks and > 0
		? new DateTimeOffset(ticks, TimeSpan.Zero)
		: null;

	/// <inheritdoc />
	public async Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
	{
		// Snapshot once. _options is replaced wholesale by the options monitor, so re-reading the
		// field through a single run could mix values from two different configurations.
		SchedulerOptions options = _options;

		// Only a run that read it tells the next due time: a disabled run, an open breaker or a failed run must not leave
		// an old one for the host to wake up on.
		Interlocked.Exchange(ref _nextDueTicks, 0);

		// Stopping began before the claim: nothing is claimed, so nothing has to be released.
		if (stoppingToken.IsCancellationRequested)
		{
			return false;
		}

		if (!options.IsEventSchedulerEnabled)
		{
			LogSchedulerDisabled(_logger);
			return false;
		}

		if (_circuitBreakerState == CircuitBreakerState.Open)
		{
			// A single atomic transition. Testing the state and then assigning it would leave a window in
			// which two concurrent callers both saw Open, both decided to probe, and both moved to
			// HalfOpen — defeating the point of a half-open state, which is to admit exactly one
			// trial request.
			if (!ShouldAttemptCircuitBreakerReset()
				|| Interlocked.CompareExchange(
					ref _circuitBreakerStateValue,
					(int)CircuitBreakerState.HalfOpen,
					(int)CircuitBreakerState.Open) != (int)CircuitBreakerState.Open)
			{
				LogCircuitBreakerOpen(_logger);
				return false;
			}

			LogCircuitBreakerHalfOpen(_logger);
		}

		var stopwatch = Stopwatch.StartNew();

		try
		{
			await RefreshOutboxRowsAsync(options, cancellationToken).ConfigureAwait(false);

			// The claim has its own scope, disposed before delivering: its connection is not held for the whole run.
			int batchSize = Math.Min((int)options.BatchSize, SchedulerOptions.MaxBatchSize);
			TimeSpan lease = GetClaimLease(options);
			DateTimeOffset claimedAt = _clock.GetUtcNow();
			OutboxClaim claim;
			AsyncServiceScope claimScope = _serviceScopeFactory.CreateAsyncScope();
			await using (claimScope.ConfigureAwait(false))
			{
				claim = await claimScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.ClaimAsync(batchSize, lease, (int)options.MaxSchedulerRetries, cancellationToken)
					.ConfigureAwait(false);
			}

			if (claim.Events.Count == 0)
			{
				LogNoEventsToSchedule(_logger);

				// Rows another worker's claim held: claim again at once rather than at the next tick, a few times in a row
				// only, so that a claim holding them longer is not spun on.
				if (claim.Contended && Interlocked.Increment(ref _contendedReclaims) <= MaxContendedReclaims)
				{
					return true;
				}

				Interlocked.Exchange(ref _contendedReclaims, 0);

				// Failed events waiting for their retry are not a recovery: the count stays until they were due.
				if (_clock.GetUtcNow().UtcTicks >= Interlocked.Read(ref _retriesDueTicks))
				{
					ResetBackoffDelay();
					HandleCircuitBreakerSuccess();
				}

				await ReadNextDueOnAsync(options, cancellationToken).ConfigureAwait(false);
				return false;
			}

			Interlocked.Exchange(ref _contendedReclaims, 0);
			Activity? relayBatch = EventsTelemetry.StartRelayBatch(claim.Events.Count);
			try
			{
				var outcomes = new Outcome[claim.Events.Count];
				string?[] errors = new string?[claim.Events.Count];
				DateTime?[] retryAfters = new DateTime?[claim.Events.Count];

				// A key's later events start only while they can still end, and the run be completed, within the claim's lease
				// (a span, not a time: a lease as long as TimeSpan.MaxValue does not overflow).
				TimeSpan timeout = TimeSpan.FromMilliseconds(options.EventProcessingTimeout);
				TimeSpan startWithin = lease - timeout - timeout;
				try
				{
					await Parallel.ForEachAsync(
						Units(claim.Events),
						new ParallelOptions
						{
							MaxDegreeOfParallelism = Math.Max(1, options.MaxConcurrentProcessors),
							CancellationToken = cancellationToken
						},
						async (unit, token) =>
						{
							for (int position = 0; position < unit.Length; position++)
							{
								// No event starts once stopping began (a new unit included: Parallel.ForEachAsync still hands them
								// out, on the run's token only, so that the events in flight are not cancelled) or once the run is
								// cancelled; nor a key's next event once it could outlast the lease. It stays unattempted, and the
								// end of the run releases it.
								if (stoppingToken.IsCancellationRequested || token.IsCancellationRequested)
								{
									return;
								}

								if (position > 0 && _clock.GetUtcNow() - claimedAt > startWithin)
								{
									LogKeyTailReleasedAtLeaseMargin(_logger, unit.Length - position);
									return;
								}

								int index = unit[position];

								// Marked before delivering: an exception escaping the delivery records the event failed; a
								// cancellation releases it (below).
								outcomes[index] = Outcome.Failed;
								errors[index] = "Event processing did not complete";
								try
								{
									(outcomes[index], errors[index], retryAfters[index]) = await ProcessEventAsync(claim.Events[index], options, token)
										.ConfigureAwait(false);
								}
								catch (OperationCanceledException) when (token.IsCancellationRequested)
								{
									// Cancelled in flight (shutdown past the drain timeout): released without counting an attempt.
									outcomes[index] = Outcome.NotAttempted;
									throw;
								}

								// A failed event holds its key back: the key's later events wait for its retry.
								if (outcomes[index] != Outcome.Published)
								{
									return;
								}
							}
						})
						.ConfigureAwait(false);
				}
				catch
				{
					// Cancelled, or failed outside an event's own handling: what was delivered is completed, what failed is
					// recorded and what was never attempted is released, instead of all waiting for the lease to expire.
					await CompletePublishedAsync(claim, outcomes).ConfigureAwait(false);
					await RecordFailuresAsync(claim, outcomes, errors, options).ConfigureAwait(false);
					await RecordDeferralsAsync(claim, outcomes, errors, retryAfters, options).ConfigureAwait(false);
					await ReleaseUnattemptedAsync(claim, outcomes).ConfigureAwait(false);

					// The recorded failures wait for their retry: an empty poll before then is no recovery.
					ExtendRetriesDue(RetriesDueTicks(claim, outcomes, options));
					throw;
				}

				await CompletePublishedAsync(claim, outcomes).ConfigureAwait(false);
				await RecordFailuresAsync(claim, outcomes, errors, options).ConfigureAwait(false);
				await RecordDeferralsAsync(claim, outcomes, errors, retryAfters, options).ConfigureAwait(false);

				// The key's events not started (behind a failure, or past the lease's margin) go back without an attempt.
				await ReleaseUnattemptedAsync(claim, outcomes).ConfigureAwait(false);
				RecordRun(claim, outcomes, options, stopwatch);

				// A full batch, or a claim another worker cut short, runs again at once. Otherwise the next due time is read now,
				// after the consumers ran: it covers the next occurrence a consumer of this run has just written.
				if (claim.Events.Count >= batchSize || claim.Contended)
				{
					return true;
				}

				await ReadNextDueOnAsync(options, cancellationToken).ConfigureAwait(false);
				return false;
			}
			catch (Exception exception)
			{
				EventsTelemetry.Stop(relayBatch, exception);
				relayBatch = null;
				throw;
			}
			finally
			{
				EventsTelemetry.Stop(relayBatch, failure: null);
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			HandleSchedulerException(exception);
			throw;
		}
	}

	/// <summary>
	/// The lease of a claim: <see cref="SchedulerOptions.ClaimLease"/>, else long enough for the whole batch to be
	/// published one timeout per event per processor and then completed (one more timeout), and at least five minutes.
	/// </summary>
	internal static TimeSpan GetClaimLease(SchedulerOptions options)
	{
		if (options.ClaimLease is { } lease)
		{
			return lease;
		}

		int batch = Math.Min((int)options.BatchSize, SchedulerOptions.MaxBatchSize);
		long rounds = (long)Math.Ceiling(batch / (double)Math.Max(1, options.MaxConcurrentProcessors));
		long ticks = (rounds + 1) * TimeSpan.FromMilliseconds(options.EventProcessingTimeout).Ticks;
		return TimeSpan.FromTicks(Math.Max(TimeSpan.FromMinutes(5).Ticks, ticks));
	}

	// The claim's events in the units that run one after another: the events of one partition key, in claim (sequence)
	// order, form one unit; an event without a key is a unit of its own. The units keep the order of their first event.
	private static List<int[]> Units(IReadOnlyList<IntegrationEventEnvelope> events)
	{
		var units = new List<List<int>>();
		// Keys equal on SQL Server's default collation (case and trailing spaces ignored) are one key for the claim there: they
		// are grouped the same way here. On a database that tells them apart this only runs them in sequence.
		var byKey = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
		for (int index = 0; index < events.Count; index++)
		{
			if (events[index].PartitionKey is not { } key)
			{
				units.Add([index]);
				continue;
			}

			key = key.TrimEnd(' ');
			if (!byKey.TryGetValue(key, out List<int>? unit))
			{
				unit = [];
				byKey[key] = unit;
				units.Add(unit);
			}

			unit.Add(index);
		}

		return units.ConvertAll(static unit => unit.ToArray());
	}

	// Delivers one event to its one target: the registered IEventBus, else the in-process receiver. Its completion, or its
	// failure, is recorded with the run's others in one call.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing event is recorded in the outbox and must not stop the others.")]
	private async Task<(Outcome Outcome, string? Error, DateTime? RetryAfter)> ProcessEventAsync(
		IntegrationEventEnvelope envelope,
		SchedulerOptions options,
		CancellationToken cancellationToken)
	{
		// One scope per event: consumers (and the connection they use) are resolved from it and disposed with it, and a
		// transaction one consumer leaves open cannot capture another event's work, nor the run's completion.
		AsyncServiceScope eventScope = _serviceScopeFactory.CreateAsyncScope();
		await using (eventScope.ConfigureAwait(false))
		{
			using IDisposable ambientScope = RequestScopeAccessor.BeginScope(eventScope.ServiceProvider);
			IEventBus? bus = eventScope.ServiceProvider.GetService<IEventBus>();
			IIntegrationEventReceiver? receiver = bus is null
				? eventScope.ServiceProvider.GetRequiredService<IIntegrationEventReceiver>()
				: null;

			// Traced as `publish {EventName}` under the trace the event was enqueued with: the target gets the envelope with the
			// publish span's context, so that its consumers continue the trace.
			Activity? publish = EventsTelemetry.StartPublish(envelope.EventName, envelope.EventId, envelope.TraceParent, envelope.TraceState);
			IntegrationEventEnvelope delivered = publish is null
				? envelope
				: envelope with { TraceParent = publish.Id, TraceState = publish.TraceStateString };

			TimeSpan timeout = TimeSpan.FromMilliseconds(options.EventProcessingTimeout);

			try
			{
				using var timeoutSource = new CancellationTokenSource(timeout, _clock);
				using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

				// WaitAsync bounds a consumer, or a bus, that ignores its token as well.
				Task delivery = bus is not null
					? bus.PublishAsync(delivered, linked.Token)
					: receiver!.ReceiveAsync(delivered, linked.Token);
				await delivery.WaitAsync(timeout, _clock, cancellationToken).ConfigureAwait(false);

				EventsTelemetry.Stop(publish, failure: null);
				EventsTelemetry.Count(EventsTelemetry.OutboxDelivered, EventsTelemetry.EventNameTag, envelope.EventName);
				EventsTelemetry.RecordLag(envelope.EventName, _clock.GetUtcNow().UtcDateTime - envelope.OccurredOn);
				return (Outcome.Published, null, null);
			}
			catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
			{
				using IDisposable? failureScope = EventScopes.Failure(_logger, envelope.CorrelationId, envelope.EventId, envelope.EventName);
				EventsTelemetry.Stop(publish, exception);
				LogEventCancelled(_logger, envelope.EventId);
				throw;
			}
			catch (InboxEventDeferredException deferred)
			{
				// A consumer asked for later: neither delivered nor failed.
				EventsTelemetry.Stop(publish, failure: null);
				LogEventDeferred(_logger, envelope.EventId, envelope.EventName, deferred.Status);
				return (Outcome.Deferred, deferred.Message, deferred.RetryAfter);
			}
			catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
			{
				using IDisposable? failureScope = EventScopes.Failure(_logger, envelope.CorrelationId, envelope.EventId, envelope.EventName);
				EventsTelemetry.Stop(publish, exception);
				EventsTelemetry.Count(EventsTelemetry.OutboxFailed, EventsTelemetry.EventNameTag, envelope.EventName);
				LogEventProcessingFailed(_logger, exception, envelope.EventId, envelope.EventName);
				return (Outcome.Failed, "Event processing timeout exceeded" + Environment.NewLine + EventErrors.Describe(exception), null);
			}
			catch (Exception exception)
			{
				using IDisposable? failureScope = EventScopes.Failure(_logger, envelope.CorrelationId, envelope.EventId, envelope.EventName);
				EventsTelemetry.Stop(publish, exception);
				EventsTelemetry.Count(EventsTelemetry.OutboxFailed, EventsTelemetry.EventNameTag, envelope.EventName);
				LogEventProcessingFailed(_logger, exception, envelope.EventId, envelope.EventName);
				return (Outcome.Failed, EventErrors.Describe(exception), null);
			}
		}
	}

	// Completes the run's published events in one call, in a scope of its own. Not cancellable: the events are published,
	// and leaving them claimed would publish them again when the lease expires (the inbox of each consumer would absorb
	// it). A completion that fails is logged: the lease expiry recovers the events.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed completion is logged; the lease expiry recovers the events.")]
	private async Task CompletePublishedAsync(OutboxClaim claim, Outcome[] outcomes)
	{
		var published = new List<CompletedOutboxEvent>(outcomes.Length);
		for (int index = 0; index < outcomes.Length; index++)
		{
			if (outcomes[index] == Outcome.Published)
			{
				published.Add(new CompletedOutboxEvent(claim.Events[index].EventId) { ClaimId = claim.ClaimId });
			}
		}

		if (published.Count == 0)
		{
			return;
		}

		try
		{
			AsyncServiceScope completeScope = _serviceScopeFactory.CreateAsyncScope();
			await using (completeScope.ConfigureAwait(false))
			{
				await completeScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.CompleteAsync(published, CancellationToken.None)
					.ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			LogCompletionsNotRecorded(_logger, exception, published.Count);
		}
	}

	// Records the run's failures in one call. An event is parked only when its failure matched its row: a worker whose
	// lease expired no longer holds it, and the event is the new owner's.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed status update is logged; the lease expiry recovers the events.")]
	private async Task RecordFailuresAsync(OutboxClaim claim, Outcome[] outcomes, string?[] errors, SchedulerOptions options)
	{
		var failures = new List<FailedOutboxEvent>();
		for (int index = 0; index < outcomes.Length; index++)
		{
			if (outcomes[index] == Outcome.Failed)
			{
				failures.Add(new FailedOutboxEvent(claim.Events[index].EventId, errors[index] ?? "Event processing failed")
				{
					ClaimId = claim.ClaimId
				});
			}
		}

		if (failures.Count == 0)
		{
			return;
		}

		HashSet<Guid> matched;
		try
		{
			AsyncServiceScope failScope = _serviceScopeFactory.CreateAsyncScope();
			await using (failScope.ConfigureAwait(false))
			{
				matched = [.. await failScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.FailAsync(failures, CancellationToken.None)
					.ConfigureAwait(false)];
			}
		}
		catch (Exception exception)
		{
			LogFailuresNotRecorded(_logger, exception, failures.Count);
			return;
		}

		for (int index = 0; index < outcomes.Length; index++)
		{
			IntegrationEventEnvelope @event = claim.Events[index];
			if (outcomes[index] == Outcome.Failed
				&& matched.Contains(@event.EventId)
				&& claim.AttemptCounts.TryGetValue(@event.EventId, out int attempts)
				&& attempts >= options.MaxSchedulerRetries)
			{
				outcomes[index] = Outcome.Parked;
				_ = Interlocked.Increment(ref _parkedEvents);
				using (EventScopes.Failure(_logger, @event.CorrelationId, @event.EventId, @event.EventName))
				{
					LogEventParked(_logger, @event.EventId, @event.EventName, attempts);
				}

				EventsTelemetry.Count(EventsTelemetry.OutboxParked, EventsTelemetry.EventNameTag, @event.EventName);
			}
		}
	}

	// Records the run's deferrals in one call; a failing recording is logged, the lease expiry recovers the events.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed status update is logged; the lease expiry recovers the events.")]
	private async Task RecordDeferralsAsync(OutboxClaim claim, Outcome[] outcomes, string?[] errors, DateTime?[] retryAfters, SchedulerOptions options)
	{
		var deferrals = new List<DeferredOutboxEvent>();
		for (int index = 0; index < outcomes.Length; index++)
		{
			if (outcomes[index] == Outcome.Deferred)
			{
				deferrals.Add(new DeferredOutboxEvent(claim.Events[index].EventId, retryAfters[index], errors[index] ?? "Deferred by a consumer")
				{
					ClaimId = claim.ClaimId
				});
			}
		}

		if (deferrals.Count == 0)
		{
			return;
		}

		IReadOnlyCollection<Guid> counted;
		try
		{
			AsyncServiceScope deferScope = _serviceScopeFactory.CreateAsyncScope();
			await using (deferScope.ConfigureAwait(false))
			{
				counted = await deferScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.DeferAsync(deferrals, CancellationToken.None)
					.ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			LogDeferralsNotRecorded(_logger, exception, deferrals.Count);
			return;
		}

		// A deferral past MaxDeferrals counts as an attempt: one that reached the attempt limit parks its event, reported as a
		// failure that parks it is.
		foreach (IntegrationEventEnvelope @event in claim.Events)
		{
			if (counted.Contains(@event.EventId)
				&& claim.AttemptCounts.TryGetValue(@event.EventId, out int attempts)
				&& attempts >= options.MaxSchedulerRetries)
			{
				_ = Interlocked.Increment(ref _parkedEvents);
				using (EventScopes.Failure(_logger, @event.CorrelationId, @event.EventId, @event.EventName))
				{
					LogEventParked(_logger, @event.EventId, @event.EventName, attempts);
				}

				EventsTelemetry.Count(EventsTelemetry.OutboxParked, EventsTelemetry.EventNameTag, @event.EventName);
			}
		}
	}

	// The next event waiting for its NotBefore, in a scope of its own. A failing read is logged: the run itself succeeded, and
	// the events are claimed at the next tick.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Logged: the scheduled events are claimed at the next tick.")]
	private async Task ReadNextDueOnAsync(SchedulerOptions options, CancellationToken cancellationToken)
	{
		try
		{
			AsyncServiceScope scope = _serviceScopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				DateTimeOffset? nextDueOn = await scope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.GetNextDueOnAsync((int)options.MaxSchedulerRetries, cancellationToken)
					.ConfigureAwait(false);
				Interlocked.Exchange(ref _nextDueTicks, nextDueOn?.UtcTicks ?? 0);
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			LogNextDueOnNotRead(_logger, exception);
		}
	}

	// The pending and parked rows behind the xpandables.events.outbox.rows gauge: counted only while the gauge is observed,
	// at most every 30 seconds. A failing count is logged; the last counts stay.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Logged: a telemetry count must not fail the run.")]
	private async Task RefreshOutboxRowsAsync(SchedulerOptions options, CancellationToken cancellationToken)
	{
		long now = _clock.GetUtcNow().UtcTicks;
		if (!EventsTelemetry.OutboxRows.Enabled || now < Interlocked.Read(ref _outboxRowsDueTicks))
		{
			return;
		}

		Interlocked.Exchange(ref _outboxRowsDueTicks, now + OutboxRowsRefresh.Ticks);
		try
		{
			AsyncServiceScope scope = _serviceScopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
				long pending = await outbox.CountPendingAsync((int)options.MaxSchedulerRetries, cancellationToken).ConfigureAwait(false);
				long parked = await outbox.CountParkedAsync((int)options.MaxSchedulerRetries, cancellationToken).ConfigureAwait(false);
				EventsTelemetry.SetOutboxRows(pending, parked);
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			LogOutboxRowsNotCounted(_logger, exception);
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Shutdown must not fail on a release: unreleased events are reclaimed when their lease expires.")]
	private async Task ReleaseUnattemptedAsync(OutboxClaim claim, Outcome[] outcomes)
	{
		Guid[] unattempted = [.. claim.Events
			.Where((_, index) => outcomes[index] == Outcome.NotAttempted)
			.Select(static @event => @event.EventId)];
		if (unattempted.Length == 0)
		{
			return;
		}

		try
		{
			AsyncServiceScope releaseScope = _serviceScopeFactory.CreateAsyncScope();
			await using (releaseScope.ConfigureAwait(false))
			{
				await releaseScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.ReleaseAsync(claim.ClaimId, unattempted, CancellationToken.None)
					.ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			LogReleaseFailed(_logger, exception, unattempted.Length);
		}
	}

	private void RecordRun(OutboxClaim claim, Outcome[] outcomes, SchedulerOptions options, Stopwatch stopwatch)
	{
		int total = outcomes.Length;
		int published = outcomes.Count(static outcome => outcome == Outcome.Published);
		int failed = outcomes.Count(static outcome => outcome is Outcome.Failed or Outcome.Parked);

		ExtendRetriesDue(RetriesDueTicks(claim, outcomes, options));

		if (options.EnableMetrics)
		{
			UpdateMetrics(published, failed, stopwatch.Elapsed);
		}

		// A half-open probe settles the breaker: closed when anything published, open again when something failed and
		// nothing published.
		if (_circuitBreakerState == CircuitBreakerState.HalfOpen)
		{
			if (published > 0)
			{
				HandleCircuitBreakerSuccess();
			}
			else if (failed > 0)
			{
				RecordCircuitBreakerFailure();
			}

			// A probe whose events were all deferred settles nothing: the next run probes again.
		}

		// Health is judged on first attempts: a retry of an event that already failed says nothing new about the broker, and
		// a poison event is reported through parking. Measured against what was claimed, not BatchSize.
		int firstAttempts = 0;
		int failedFirstAttempts = 0;
		for (int index = 0; index < total; index++)
		{
			// An event released, or deferred by its consumer, says nothing about the broker.
			if (outcomes[index] is Outcome.NotAttempted or Outcome.Deferred)
			{
				continue;
			}

			if (!claim.AttemptCounts.TryGetValue(claim.Events[index].EventId, out int attempts) || attempts <= 1)
			{
				firstAttempts++;
				if (outcomes[index] != Outcome.Published)
				{
					failedFirstAttempts++;
				}
			}
		}

		if (firstAttempts > 0 && failedFirstAttempts * 2 > firstAttempts)
		{
			_ = Interlocked.Increment(ref _consecutiveFailures);

			// Nothing got through (a broker outage caught per event): the breaker counts it like a throwing run. A run in
			// which retries published says the broker is up, even if every new event failed.
			if (failedFirstAttempts == firstAttempts && published == 0)
			{
				RecordCircuitBreakerFailure();
			}

			LogProcessingWithErrors(_logger, published, failed, stopwatch.ElapsedMilliseconds);
			return;
		}

		// A run of failed retries only neither fails nor clears the count (a half-open probe was settled above).
		if (published > 0)
		{
			ResetBackoffDelay();
			HandleCircuitBreakerSuccess();
		}

		if (failed == 0)
		{
			LogSuccessfulProcessing(_logger, published, stopwatch.ElapsedMilliseconds);
		}
		else
		{
			LogProcessingWithErrors(_logger, published, failed, stopwatch.ElapsedMilliseconds);
		}
	}

	// The latest time a failed (not parked) event of the run is due again, plus one polling period to claim it.
	// The failures recorded so far wait until the latest of their retries: a run of deferrals only, or of events never
	// attempted, does not bring that time forward, so an empty poll before then is still no recovery.
	private void ExtendRetriesDue(long ticks)
	{
		long current = Interlocked.Read(ref _retriesDueTicks);
		while (ticks > current)
		{
			long seen = Interlocked.CompareExchange(ref _retriesDueTicks, ticks, current);
			if (seen == current)
			{
				return;
			}

			current = seen;
		}
	}

	private long RetriesDueTicks(OutboxClaim claim, Outcome[] outcomes, SchedulerOptions options)
	{
		TimeSpan latest = TimeSpan.Zero;
		for (int index = 0; index < outcomes.Length; index++)
		{
			if (outcomes[index] == Outcome.Failed)
			{
				int attempts = claim.AttemptCounts.TryGetValue(claim.Events[index].EventId, out int count) ? count : 1;
				TimeSpan delay = SchedulerBackoff.GetRetryDelay(attempts, options.EventRetryBaseDelay, options.EventRetryMaxDelay);

				// With jitter the store sets the retry up to 20 % later (SchedulerBackoff.Jitter).
				if (options.UseBackoffJitter)
				{
					delay += delay / 5;
				}

				latest = delay > latest ? delay : latest;
			}
		}

		return latest == TimeSpan.Zero
			? 0
			: (_clock.GetUtcNow() + latest + TimeSpan.FromMilliseconds(options.SchedulerFrequency)).UtcTicks;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void HandleSchedulerException(Exception exception)
	{
		int failures = Interlocked.Increment(ref _consecutiveFailures);
		_metrics.IncrementError();

		LogSchedulerExecutionFailed(_logger, exception, failures);
		RecordCircuitBreakerFailure();

		// The delay itself is not computed here. The scheduler cannot apply one — it returns to its
		// host, which owns the loop. The host reads ConsecutiveFailures and paces itself through SchedulerBackoff.
	}

	private void RecordCircuitBreakerFailure()
	{
		if (_circuitBreakerState == CircuitBreakerState.Open)
		{
			return;
		}

		int failureCount = Interlocked.Increment(ref _circuitBreakerFailureCount);
		if (failureCount >= _options.CircuitBreakerFailureThreshold)
		{
			Volatile.Write(ref _circuitBreakerLastFailureTicks, _clock.GetUtcNow().UtcTicks);
			_circuitBreakerState = CircuitBreakerState.Open;
			LogCircuitBreakerOpened(_logger, failureCount);
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void HandleCircuitBreakerSuccess()
	{
		if (_circuitBreakerState == CircuitBreakerState.HalfOpen)
		{
			_circuitBreakerState = CircuitBreakerState.Closed;
			Interlocked.Exchange(ref _circuitBreakerFailureCount, 0);
			LogCircuitBreakerClosed(_logger);
		}
		else if (_circuitBreakerState == CircuitBreakerState.Closed)
		{
			if (Interlocked.Exchange(ref _circuitBreakerFailureCount, 0) > 0)
			{
				LogCircuitBreakerFailureCountReset(_logger);
			}
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private bool ShouldAttemptCircuitBreakerReset() =>
		_clock.GetUtcNow().UtcDateTime - new DateTime(Volatile.Read(ref _circuitBreakerLastFailureTicks), DateTimeKind.Utc)
			>= _options.CircuitBreakerTimeout;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void ResetBackoffDelay() =>
		Interlocked.Exchange(ref _consecutiveFailures, 0);

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void UpdateMetrics(int processedCount, int errorCount, TimeSpan elapsed) =>
		_metrics.UpdateMetrics(processedCount, errorCount, elapsed);

	/// <inheritdoc/>
	public void Dispose()
	{
		_optionsMonitor?.Dispose();

		LogSchedulerDisposed(_logger, _metrics.TotalProcessedEvents, _metrics.TotalErrors,
				_metrics.AverageProcessingTime.TotalMilliseconds);
	}

	private enum Outcome
	{
		NotAttempted,
		Published,
		Failed,
		Parked,
		Deferred
	}

	private enum CircuitBreakerState
	{
		Closed,
		Open,
		HalfOpen
	}


	private sealed class SchedulerMetrics
	{
		private long _totalProcessedEvents;
		private long _totalErrors;
		private long _totalExecutions;
		private long _totalProcessingTimeTicks;

		public long TotalProcessedEvents => Interlocked.Read(ref _totalProcessedEvents);
		public long TotalErrors => Interlocked.Read(ref _totalErrors);
		public TimeSpan AverageProcessingTime
		{
			get
			{
				long executions = Interlocked.Read(ref _totalExecutions);
				return executions > 0
					? TimeSpan.FromTicks(Interlocked.Read(ref _totalProcessingTimeTicks) / executions)
					: TimeSpan.Zero;
			}
		}

		public void UpdateMetrics(int processedCount, int errorCount, TimeSpan elapsed)
		{
			Interlocked.Add(ref _totalProcessedEvents, processedCount);
			Interlocked.Add(ref _totalErrors, errorCount);
			Interlocked.Increment(ref _totalExecutions);
			Interlocked.Add(ref _totalProcessingTimeTicks, elapsed.Ticks);
		}

		public void IncrementError() => Interlocked.Increment(ref _totalErrors);
	}
}
