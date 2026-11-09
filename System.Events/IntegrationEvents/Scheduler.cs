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
/// <item>Parallel event processing with configurable concurrency</item>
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
	public async Task<bool> ScheduleAsync(CancellationToken cancellationToken = default)
	{
		// Snapshot once. _options is replaced wholesale by the options monitor, so re-reading the
		// field through a single run could mix values from two different configurations.
		SchedulerOptions options = _options;

		// Only a run that claimed tells the next due time: a disabled run or an open breaker must not leave an old one
		// for the host to wake up on.
		Interlocked.Exchange(ref _nextDueTicks, 0);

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
			// The claim has its own scope, disposed before publishing: its connection is not held for the whole run.
			int batchSize = Math.Min((int)options.BatchSize, SchedulerOptions.MaxBatchSize);
			OutboxClaim claim;
			AsyncServiceScope claimScope = _serviceScopeFactory.CreateAsyncScope();
			await using (claimScope.ConfigureAwait(false))
			{
				claim = await claimScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.ClaimAsync(
						batchSize,
						GetClaimLease(options),
						(int)options.MaxSchedulerRetries,
						cancellationToken)
					.ConfigureAwait(false);
			}

			claim = await ReleaseNotYetDueAsync(claim).ConfigureAwait(false);
			Interlocked.Exchange(ref _nextDueTicks, claim.NextDueOn?.UtcTicks ?? 0);

			if (claim.Events.Count == 0)
			{
				LogNoEventsToSchedule(_logger);

				// Failed events waiting for their retry are not a recovery: the count stays until they were due.
				if (_clock.GetUtcNow().UtcTicks >= Interlocked.Read(ref _retriesDueTicks))
				{
					ResetBackoffDelay();
					HandleCircuitBreakerSuccess();
				}

				return false;
			}

			var outcomes = new Outcome[claim.Events.Count];
			string?[] errors = new string?[claim.Events.Count];
			try
			{
				await Parallel.ForEachAsync(
					Enumerable.Range(0, claim.Events.Count),
					new ParallelOptions
					{
						MaxDegreeOfParallelism = Math.Max(1, options.MaxConcurrentProcessors),
						CancellationToken = cancellationToken
					},
					async (index, token) =>
					{
						// Marked before publishing: an event cancelled in flight has been attempted and is not released.
						outcomes[index] = Outcome.Failed;
						errors[index] = "Event processing did not complete";
						(outcomes[index], errors[index]) = await ProcessEventAsync(claim, claim.Events[index], options, token)
							.ConfigureAwait(false);
					})
					.ConfigureAwait(false);
			}
			catch
			{
				// Cancelled, or failed outside an event's own handling: what was published is completed, what failed is
				// recorded and what was never attempted is released, instead of all waiting for the lease to expire.
				await CompletePublishedAsync(claim, outcomes).ConfigureAwait(false);
				await RecordFailuresAsync(claim, outcomes, errors, options).ConfigureAwait(false);
				await ReleaseUnattemptedAsync(claim, outcomes).ConfigureAwait(false);

				// The recorded failures wait for their retry: an empty poll before then is no recovery.
				Interlocked.Exchange(ref _retriesDueTicks, RetriesDueTicks(claim, outcomes, options));
				throw;
			}

			await CompletePublishedAsync(claim, outcomes).ConfigureAwait(false);
			await RecordFailuresAsync(claim, outcomes, errors, options).ConfigureAwait(false);
			RecordRun(claim, outcomes, options, stopwatch);
			return claim.Events.Count >= batchSize;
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

	// Publishes one event; its completion, or its failure, is recorded with the run's others in one call.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing event is recorded in the outbox and must not stop the others.")]
	private async Task<(Outcome Outcome, string? Error)> ProcessEventAsync(
		OutboxClaim claim,
		IIntegrationEvent @event,
		SchedulerOptions options,
		CancellationToken cancellationToken)
	{
		// One scope per event: consumers (and the connection they use) are resolved from it and disposed with it, and a
		// transaction one consumer leaves open cannot capture another event's work, nor the run's completion.
		AsyncServiceScope eventScope = _serviceScopeFactory.CreateAsyncScope();
		await using (eventScope.ConfigureAwait(false))
		{
			using IDisposable ambientScope = RequestScopeAccessor.BeginScope(eventScope.ServiceProvider);
			IEventPublisher eventPublisher = eventScope.ServiceProvider.GetRequiredService<IEventPublisher>();
			TimeSpan timeout = TimeSpan.FromMilliseconds(options.EventProcessingTimeout);

			try
			{
				using var timeoutSource = new CancellationTokenSource(timeout, _clock);
				using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

				// WaitAsync bounds a consumer that ignores its token as well.
				await eventPublisher
					.PublishAsync(@event, linked.Token)
					.WaitAsync(timeout, _clock, cancellationToken)
					.ConfigureAwait(false);

				return (Outcome.Published, null);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				LogEventCancelled(_logger, @event.EventId);
				throw;
			}
			catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
			{
				LogEventProcessingFailed(_logger, exception, @event.EventId, @event.GetType().Name);
				return (Outcome.Failed, "Event processing timeout exceeded");
			}
			catch (Exception exception)
			{
				LogEventProcessingFailed(_logger, exception, @event.EventId, @event.GetType().Name);
				return (Outcome.Failed, exception.ToString());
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
			IIntegrationEvent @event = claim.Events[index];
			if (outcomes[index] == Outcome.Failed
				&& matched.Contains(@event.EventId)
				&& claim.AttemptCounts.TryGetValue(@event.EventId, out int attempts)
				&& attempts >= options.MaxSchedulerRetries)
			{
				outcomes[index] = Outcome.Parked;
				_ = Interlocked.Increment(ref _parkedEvents);
				LogEventParked(_logger, @event.EventId, @event.GetType().Name, attempts);
			}
		}
	}

	// An event is never published before its NotBefore, whatever the store: one that claims it early (a store that ignores
	// the rule) gets it back, and the next due time covers it.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed release is logged: the events are reclaimed when their lease expires, and still not published early.")]
	private async Task<OutboxClaim> ReleaseNotYetDueAsync(OutboxClaim claim)
	{
		DateTimeOffset now = _clock.GetUtcNow();
		List<IIntegrationEvent>? due = null;
		List<Guid>? early = null;
		DateTimeOffset? nextDueOn = claim.NextDueOn;
		for (int index = 0; index < claim.Events.Count; index++)
		{
			IIntegrationEvent @event = claim.Events[index];
			if (@event.NotBefore is { } notBefore && notBefore > now)
			{
				early ??= [];
				early.Add(@event.EventId);
				nextDueOn = nextDueOn is { } known && known <= notBefore ? known : notBefore;
				if (due is null)
				{
					due = new List<IIntegrationEvent>(claim.Events.Count);
					for (int before = 0; before < index; before++)
					{
						due.Add(claim.Events[before]);
					}
				}
			}
			else
			{
				due?.Add(@event);
			}
		}

		if (early is null)
		{
			return claim;
		}

		LogEventsClaimedBeforeDue(_logger, early.Count);
		try
		{
			AsyncServiceScope releaseScope = _serviceScopeFactory.CreateAsyncScope();
			await using (releaseScope.ConfigureAwait(false))
			{
				await releaseScope.ServiceProvider
					.GetRequiredService<IOutboxStore>()
					.ReleaseAsync(claim.ClaimId, early, CancellationToken.None)
					.ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			LogReleaseFailed(_logger, exception, early.Count);
		}

		return claim with { Events = due!, NextDueOn = nextDueOn };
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
		int failed = total - published;

		Interlocked.Exchange(ref _retriesDueTicks, RetriesDueTicks(claim, outcomes, options));

		if (options.EnableMetrics)
		{
			UpdateMetrics(published, failed, stopwatch.Elapsed);
		}

		// A half-open probe settles the breaker: closed when anything published, open again otherwise.
		if (_circuitBreakerState == CircuitBreakerState.HalfOpen)
		{
			if (published > 0)
			{
				HandleCircuitBreakerSuccess();
			}
			else
			{
				RecordCircuitBreakerFailure();
			}
		}

		// Health is judged on first attempts: a retry of an event that already failed says nothing new about the broker, and
		// a poison event is reported through parking. Measured against what was claimed, not BatchSize.
		int firstAttempts = 0;
		int failedFirstAttempts = 0;
		for (int index = 0; index < total; index++)
		{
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
	private long RetriesDueTicks(OutboxClaim claim, Outcome[] outcomes, SchedulerOptions options)
	{
		TimeSpan latest = TimeSpan.Zero;
		for (int index = 0; index < outcomes.Length; index++)
		{
			if (outcomes[index] == Outcome.Failed)
			{
				int attempts = claim.AttemptCounts.TryGetValue(claim.Events[index].EventId, out int count) ? count : 1;
				TimeSpan delay = SchedulerBackoff.GetRetryDelay(attempts, options.EventRetryBaseDelay, options.EventRetryMaxDelay);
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
		Parked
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
