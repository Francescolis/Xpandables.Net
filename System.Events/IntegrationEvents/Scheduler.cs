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
using System.Security.Cryptography;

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
/// <item>Exponential backoff retry strategy with secure random jitter</item>
/// <item>Batched event processing for improved throughput</item>
/// <item>Per-event outbox state updates to prevent stuck PROCESSING events</item>
/// <item>High-performance logging with <see cref="LoggerMessageAttribute"/> source generators</item>
/// <item>Memory-efficient processing with proper resource management</item>
/// </list>
/// </remarks>
public sealed partial class Scheduler : IDisposable, IScheduler
{
	private readonly ILogger<Scheduler> _logger;
	private readonly IDisposable? _optionsMonitor;
	private readonly IServiceScopeFactory _serviceScopeFactory;
	private readonly SemaphoreSlim _concurrencyLimiter;
	private readonly SchedulerMetrics _metrics;
	private readonly Lock _optionsLock = new();

	// Permits owed after MaxConcurrentProcessors was lowered while they were in use: the next releases
	// pay the debt instead of returning the permit to the limiter.
	private int _permitDebt;

	private volatile SchedulerOptions _options;

	// Held as an int so state transitions can be a single Interlocked.CompareExchange.
	private int _circuitBreakerStateValue = (int)CircuitBreakerState.Closed;
	private int _circuitBreakerFailureCount;
	private int _consecutiveFailures;

	// Ticks rather than a captured closure: the previous 'volatile Func<DateTime>' allocated a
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
	/// <remarks>The scheduler subscribes to changes in the provided options monitor and updates its
	/// configuration dynamically when options change. This allows runtime adjustment of concurrency and other
	/// scheduling parameters without restarting the application.</remarks>
	/// <param name="serviceScopeFactory">The factory used to create service scopes for dependency injection within scheduled tasks. Cannot be null.</param>
	/// <param name="options">The options monitor that provides configuration settings for the scheduler and notifies of changes at runtime.
	/// Cannot be null.</param>
	/// <param name="logger">The logger used to record scheduler events and diagnostic information. Cannot be null.</param>
	/// <exception cref="ArgumentNullException">Thrown if serviceScopeFactory, options, or logger is null.</exception>
	public Scheduler(
		IServiceScopeFactory serviceScopeFactory,
		IOptionsMonitor<SchedulerOptions> options,
		ILogger<Scheduler> logger)
	{
		_serviceScopeFactory = serviceScopeFactory ?? throw new ArgumentNullException(nameof(serviceScopeFactory));
		_logger = logger ?? throw new ArgumentNullException(nameof(logger));
		_options = options?.CurrentValue ?? throw new ArgumentNullException(nameof(options));

		// No ceiling: raising MaxConcurrentProcessors at run time releases permits beyond the initial
		// count, which a ceiling equal to it turned into a SemaphoreFullException.
		_concurrencyLimiter = new SemaphoreSlim(_options.MaxConcurrentProcessors, int.MaxValue);
		_metrics = new SchedulerMetrics();

		_optionsMonitor = options.OnChange(newOptions =>
		{
			// Serialized: two overlapping notifications would otherwise both compute their adjustment from
			// the same previous value.
			lock (_optionsLock)
			{
				int oldMaxConcurrency = _options.MaxConcurrentProcessors;
				_options = newOptions;

				AdjustConcurrencyLimiter(oldMaxConcurrency, newOptions.MaxConcurrentProcessors);
			}

			LogOptionsUpdated(_logger, newOptions.MaxConcurrentProcessors, newOptions.BatchSize,
					newOptions.CircuitBreakerFailureThreshold);
		});

		LogSchedulerInitialized(_logger, _options.MaxConcurrentProcessors, _options.BatchSize,
			(int)_options.SchedulerFrequency);
	}

	/// <inheritdoc />
	public async Task ScheduleAsync(CancellationToken cancellationToken = default)
	{
		// Snapshot once. _options is replaced wholesale by the options monitor, so re-reading the
		// field through a single run could mix values from two different configurations.
		SchedulerOptions options = _options;

		if (!options.IsEventSchedulerEnabled)
		{
			LogSchedulerDisabled(_logger);
			return;
		}

		if (_circuitBreakerState == CircuitBreakerState.Open)
		{
			// A single atomic transition. Testing the state and then assigning it left a window in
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
				return;
			}

			LogCircuitBreakerHalfOpen(_logger);
		}

		var stopwatch = Stopwatch.StartNew();

		try
		{
			AsyncServiceScope serviceScope = _serviceScopeFactory.CreateAsyncScope();
			await using (serviceScope.ConfigureAwait(false))
			{
				IOutboxStore outbox = serviceScope.ServiceProvider.GetRequiredService<IOutboxStore>();

				long claimedAt = Stopwatch.GetTimestamp();
				OutboxClaim claim = await outbox
					.ClaimAsync(
						options.BatchSize,
						options.ClaimTimeout,
						(int)options.MaxSchedulerRetries,
						cancellationToken)
					.ConfigureAwait(false);

				IReadOnlyList<IIntegrationEvent> claimed = claim.Events;

				if (claimed.Count == 0)
				{
					LogNoEventsToSchedule(_logger);
					ResetBackoffDelay();
					HandleCircuitBreakerSuccess();
					return;
				}

				List<List<IIntegrationEvent>> eventBatches = CreateBatches(claimed, options.MaxConcurrentProcessors);
				LogProcessingBatches(_logger, claimed.Count, eventBatches.Count);

				var context = new ClaimContext(
					claim.ClaimId == Guid.Empty ? null : claim.ClaimId,
					claimedAt,
					options);

				IEnumerable<Task<BatchResult>> processingTasks = eventBatches
					.Select(batch => ProcessEventBatchAsync(batch, context, cancellationToken));

				BatchResult[] batchResults = await Task.WhenAll(processingTasks).ConfigureAwait(false);

				int processedCount = batchResults.Sum(static r => r.ProcessedCount);
				int errorCount = batchResults.Sum(static r => r.ErrorCount);
				int deferredCount = batchResults.Sum(static r => r.DeferredCount);
				int releasedCount = batchResults.Sum(static r => r.ReleasedCount);

				if (deferredCount + releasedCount > 0)
				{
					LogEventsHandedBack(_logger, deferredCount, releasedCount);
				}

				if (options.EnableMetrics)
				{
					UpdateMetrics(processedCount, errorCount, stopwatch.Elapsed);
				}

				if (errorCount == 0)
				{
					ResetBackoffDelay();
					HandleCircuitBreakerSuccess();
					LogSuccessfulProcessing(_logger, processedCount, stopwatch.ElapsedMilliseconds);
				}
				else
				{
					LogProcessingWithErrors(_logger, processedCount, errorCount, stopwatch.ElapsedMilliseconds);
					HandlePartialFailure(errorCount);
				}
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			HandleSchedulerException(exception);
			throw;
		}
	}

	/// <summary>
	/// Splits the claimed events into at most <paramref name="maxConcurrency"/> batches, keeping the events
	/// that share an <see cref="IIntegrationEvent.OrderingKey"/> together and in outbox order.
	/// </summary>
	/// <remarks>
	/// Batches run concurrently and each one runs its events one after another, so putting a key's events
	/// in one batch is what delivers them in order. Splitting the claim by position alone let two events
	/// of the same aggregate run at the same time, in either order.
	/// </remarks>
	private static List<List<IIntegrationEvent>> CreateBatches(IReadOnlyList<IIntegrationEvent> events, int maxConcurrency)
	{
		// Split across the configured concurrency, not Environment.ProcessorCount: the number of
		// batches determines the fan-out.
		maxConcurrency = Math.Max(1, maxConcurrency);

		bool anyKey = false;
		for (int i = 0; i < events.Count && !anyKey; i++)
		{
			anyKey = events[i].OrderingKey is not null;
		}

		return anyKey
			? CreateKeyedBatches(events, maxConcurrency)
			: CreateContiguousBatches(events, maxConcurrency);
	}

	private static List<List<IIntegrationEvent>> CreateContiguousBatches(IReadOnlyList<IIntegrationEvent> events, int maxConcurrency)
	{
		int batchCount = Math.Min(maxConcurrency, events.Count);
		int batchSize = (events.Count + batchCount - 1) / batchCount;
		var batches = new List<List<IIntegrationEvent>>(batchCount);

		for (int i = 0; i < events.Count; i += batchSize)
		{
			int count = Math.Min(batchSize, events.Count - i);
			var batch = new List<IIntegrationEvent>(count);
			for (int j = i; j < i + count; j++)
			{
				batch.Add(events[j]);
			}
			batches.Add(batch);
		}

		return batches;
	}

	private static List<List<IIntegrationEvent>> CreateKeyedBatches(IReadOnlyList<IIntegrationEvent> events, int maxConcurrency)
	{
		// A unit is what must stay in one batch: all the events of a key, or a single unkeyed event.
		var units = new List<List<IIntegrationEvent>>();
		var unitsByKey = new Dictionary<string, List<IIntegrationEvent>>(StringComparer.Ordinal);

		foreach (IIntegrationEvent @event in events)
		{
			if (@event.OrderingKey is not { } key)
			{
				units.Add([@event]);
			}
			else if (unitsByKey.TryGetValue(key, out List<IIntegrationEvent>? unit))
			{
				unit.Add(@event);
			}
			else
			{
				unit = [@event];
				unitsByKey.Add(key, unit);
				units.Add(unit);
			}
		}

		int batchCount = Math.Min(maxConcurrency, units.Count);
		var batches = new List<List<IIntegrationEvent>>(batchCount);
		for (int i = 0; i < batchCount; i++)
		{
			batches.Add([]);
		}

		// Largest units first, each into the lightest batch, so that one busy key does not queue up
		// behind others. The sort is stable: equal units keep their outbox order.
		foreach (List<IIntegrationEvent> unit in units.OrderByDescending(static u => u.Count))
		{
			List<IIntegrationEvent> lightest = batches[0];
			for (int i = 1; i < batches.Count; i++)
			{
				if (batches[i].Count < lightest.Count)
				{
					lightest = batches[i];
				}
			}

			lightest.AddRange(unit);
		}

		return batches;
	}

	/// <summary>
	/// Processes a batch of events, publishing each one and immediately updating the outbox
	/// so that no event remains stuck in PROCESSING status on crash or cancellation.
	/// </summary>
	private async Task<BatchResult> ProcessEventBatchAsync(
		List<IIntegrationEvent> events,
		ClaimContext claim,
		CancellationToken cancellationToken)
	{
		// MaxConcurrentProcessors is enforced here. The limiter was constructed, resized on options
		// change, and disposed — but never waited on, so batches fanned out without any bound and the
		// setting read as a safety limit that did not exist.
		try
		{
			await _concurrencyLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// Stopped while waiting for a slot: none of these events was started.
			AsyncServiceScope scope = _serviceScopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
				await ReleaseSafeAsync(outbox, events, 0, TimeSpan.Zero, claim.ClaimId).ConfigureAwait(false);
			}

			LogEventsReleasedOnStop(_logger, events.Count);
			throw;
		}

		try
		{
			return await ProcessEventBatchCoreAsync(events, claim, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			ReleasePermit();
		}
	}

	private async Task<BatchResult> ProcessEventBatchCoreAsync(
		List<IIntegrationEvent> events,
		ClaimContext claim,
		CancellationToken cancellationToken)
	{
		int processedCount = 0;
		int errorCount = 0;
		int deferredCount = 0;
		int releasedCount = 0;

		// Keys whose event failed or was deferred in this batch: their later events must not overtake it.
		HashSet<string>? heldBackKeys = null;

		AsyncServiceScope batchScope = _serviceScopeFactory.CreateAsyncScope();
		await using (batchScope.ConfigureAwait(false))
		{
			// Publish the events with the batch scope as the ambient provider. Event consumers — and
			// any per-resolution IDataRepository they depend on — are resolved through
			// EventConsumerRegistry / EventConsumerWrapper, which use RequestScopeAccessor.Current and
			// fall back to the ROOT provider when it is null. On this background thread it is null, so
			// without this line every consumer (and its connection scope) would be resolved from root
			// and only disposed at application shutdown — the same connection leak the request path
			// suffered, one per processed event. Binding the ambient scope here means those services
			// resolve from batchScope and are disposed when it ends below.
			using IDisposable ambientScope = RequestScopeAccessor.BeginScope(batchScope.ServiceProvider);

			IEventPublisher eventPublisher = batchScope.ServiceProvider.GetRequiredService<IEventPublisher>();
			IOutboxStore outbox = batchScope.ServiceProvider.GetRequiredService<IOutboxStore>();

			for (int eventIndex = 0; eventIndex < events.Count; eventIndex++)
			{
				IIntegrationEvent @event = events[eventIndex];

				if (cancellationToken.IsCancellationRequested)
				{
					// The host is stopping: nothing was attempted, so the events go back without an
					// attempt spent. They used to be failed, and a few restarts exhausted their retries.
					await ReleaseSafeAsync(outbox, events, eventIndex, TimeSpan.Zero, claim.ClaimId).ConfigureAwait(false);
					LogEventsReleasedOnStop(_logger, events.Count - eventIndex);
					cancellationToken.ThrowIfCancellationRequested();
				}

				if (claim.IsExpiring)
				{
					// Another worker may take the events over once the lease expires; delivering them now
					// would race it. They go back unprocessed and are claimed again with a fresh lease.
					int remaining = events.Count - eventIndex;
					await ReleaseSafeAsync(outbox, events, eventIndex, TimeSpan.Zero, claim.ClaimId).ConfigureAwait(false);
					LogClaimExpiring(_logger, remaining, (long)claim.Elapsed.TotalMilliseconds);
					releasedCount += remaining;
					break;
				}

				if (@event.OrderingKey is { } heldKey && heldBackKeys?.Contains(heldKey) == true)
				{
					// Handed back without an attempt spent; the outbox keeps it behind the earlier event.
					await ReleaseSafeAsync(outbox, events, eventIndex, eventIndex + 1, TimeSpan.Zero, claim.ClaimId).ConfigureAwait(false);
					releasedCount++;
					continue;
				}

				try
				{
					using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
					timeoutCts.CancelAfter(claim.ProcessingTimeout);

					await eventPublisher.PublishAsync(@event, timeoutCts.Token).ConfigureAwait(false);

					// The event has been delivered: recording it must not be abandoned half-way because the
					// host started stopping, or it would be delivered again.
					await outbox
						.CompleteAsync([new(@event.EventId) { ClaimId = claim.ClaimId }], CancellationToken.None)
						.ConfigureAwait(false);
					processedCount++;
				}
				catch (Exception exception) when (IsDeferral(exception))
				{
					// A consumer's inbox reports the event in progress elsewhere or waiting for its retry.
					// Neither a success nor a failure: it comes back after a short delay, without an
					// attempt spent and without weighing on the circuit breaker.
					deferredCount++;
					HoldBack(ref heldBackKeys, @event);
					await ReleaseSafeAsync(outbox, events, eventIndex, eventIndex + 1, claim.Options.DeferredRetryDelay, claim.ClaimId)
						.ConfigureAwait(false);
					LogEventDeferred(_logger, @event.EventId, (long)claim.Options.DeferredRetryDelay.TotalMilliseconds);
				}
				catch (OperationCanceledException oce) when (!cancellationToken.IsCancellationRequested)
				{
					// Per-event timeout: mark current event as failed and continue to the next
					errorCount++;
					HoldBack(ref heldBackKeys, @event);
					await MarkEventAsErrorSafeAsync(outbox, @event, "Event processing timeout exceeded", claim.ClaimId).ConfigureAwait(false);
					LogEventProcessingFailed(_logger, oce, @event.EventId, @event.GetType().Name);
				}
#pragma warning disable CA1031 // Rethrown as the cancellation below.
				catch (Exception) when (cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
				{
					// External cancellation — whatever a consumer threw while the host was stopping: hand the
					// current and the remaining events back, then propagate the cancellation. A consumer
					// failing with another exception during shutdown used to be recorded as a failed attempt.
					await ReleaseSafeAsync(outbox, events, eventIndex, TimeSpan.Zero, claim.ClaimId).ConfigureAwait(false);
					LogEventCancelled(_logger, @event.EventId, events.Count - eventIndex);
					cancellationToken.ThrowIfCancellationRequested();
				}
#pragma warning disable CA1031
				catch (Exception exception)
#pragma warning restore CA1031
				{
					errorCount++;
					HoldBack(ref heldBackKeys, @event);
					string errorMessage = exception is TimeoutException
						? "Event processing timeout exceeded"
						: exception.ToString();

					await MarkEventAsErrorSafeAsync(outbox, @event, errorMessage, claim.ClaimId).ConfigureAwait(false);
					LogEventProcessingFailed(_logger, exception, @event.EventId, @event.GetType().Name);
				}
			}
		}

		return new BatchResult(processedCount, errorCount, deferredCount, releasedCount);
	}

	private static void HoldBack(ref HashSet<string>? heldBackKeys, IIntegrationEvent @event)
	{
		if (@event.OrderingKey is { } key)
		{
			(heldBackKeys ??= new HashSet<string>(StringComparer.Ordinal)).Add(key);
		}
	}

	/// <summary>
	/// Whether a delivery failed only because a consumer asked for it to be delivered again later.
	/// </summary>
	private static bool IsDeferral(Exception exception) => exception switch
	{
		EventDeferredException => true,
		AggregateException aggregate => aggregate.Flatten().InnerExceptions is { Count: > 0 } inner
			&& inner.All(static e => e is EventDeferredException),
		_ => false
	};

	/// <summary>
	/// Best-effort attempt to mark an event as failed in the outbox.
	/// Swallows exceptions to avoid masking the original error.
	/// </summary>
	private async Task MarkEventAsErrorSafeAsync(
		IOutboxStore outbox,
		IIntegrationEvent @event,
		string errorMessage,
		Guid? claimId)
	{
		try
		{
			await outbox
				.FailAsync([new(@event.EventId, errorMessage) { ClaimId = claimId }], CancellationToken.None)
				.ConfigureAwait(false);
		}
#pragma warning disable CA1031
		catch (Exception exception)
#pragma warning restore CA1031
		{
			LogOutboxUpdateFailed(_logger, exception, @event.EventId);
		}
	}

	private Task ReleaseSafeAsync(
		IOutboxStore outbox,
		List<IIntegrationEvent> events,
		int from,
		TimeSpan delay,
		Guid? claimId) =>
		ReleaseSafeAsync(outbox, events, from, events.Count, delay, claimId);

	/// <summary>
	/// Best-effort attempt to hand events <paramref name="from"/> to <paramref name="to"/> (exclusive) back
	/// to the outbox unprocessed. A failure leaves them to the lease expiry.
	/// </summary>
	private async Task ReleaseSafeAsync(
		IOutboxStore outbox,
		List<IIntegrationEvent> events,
		int from,
		int to,
		TimeSpan delay,
		Guid? claimId)
	{
		if (from >= to)
		{
			return;
		}

		var released = new List<ReleasedOutboxEvent>(to - from);
		for (int i = from; i < to; i++)
		{
			released.Add(new ReleasedOutboxEvent(events[i].EventId, delay) { ClaimId = claimId });
		}

		try
		{
			await outbox.ReleaseAsync(released, CancellationToken.None).ConfigureAwait(false);
		}
#pragma warning disable CA1031
		catch (Exception exception)
#pragma warning restore CA1031
		{
			LogOutboxUpdateFailed(_logger, exception, events[from].EventId);
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void HandleSchedulerException(Exception exception)
	{
		int failures = Interlocked.Increment(ref _consecutiveFailures);
		_metrics.IncrementError();

		LogSchedulerExecutionFailed(_logger, exception, failures);

		if (_circuitBreakerState != CircuitBreakerState.Open)
		{
			int failureCount = Interlocked.Increment(ref _circuitBreakerFailureCount);

			if (failureCount >= _options.CircuitBreakerFailureThreshold)
			{
				Volatile.Write(ref _circuitBreakerLastFailureTicks, DateTime.UtcNow.Ticks);
				_circuitBreakerState = CircuitBreakerState.Open;

				LogCircuitBreakerOpened(_logger, failureCount);
			}
		}

		// The delay itself is not computed here. The scheduler cannot apply one — it returns to its
		// host, which owns the loop — so computing a value here only ever produced a log line. The
		// host reads ConsecutiveFailures and paces itself through SchedulerBackoff.
	}

	private void HandlePartialFailure(int errorCount)
	{
		if (errorCount > _options.BatchSize * 0.5)
		{
			// Raising the failure count is what makes a partial failure slow the loop down. It
			// previously incremented a counter that fed a discarded calculation, so a run where most
			// of the batch failed — but nothing threw — paced exactly like a clean one.
			_ = Interlocked.Increment(ref _consecutiveFailures);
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
		DateTime.UtcNow - new DateTime(Volatile.Read(ref _circuitBreakerLastFailureTicks), DateTimeKind.Utc)
			>= _options.CircuitBreakerTimeout;

	/// <inheritdoc />
	public int ConsecutiveFailures => Volatile.Read(ref _consecutiveFailures);

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void ResetBackoffDelay() =>
		Interlocked.Exchange(ref _consecutiveFailures, 0);

	private void AdjustConcurrencyLimiter(int oldMaxConcurrency, int newMaxConcurrency)
	{
		if (oldMaxConcurrency == newMaxConcurrency)
		{
			return;
		}

		int difference = newMaxConcurrency - oldMaxConcurrency;

		if (difference > 0)
		{
			// Permits still owed from an earlier reduction are cancelled first; only the rest is added.
			int toRelease = difference;
			while (toRelease > 0)
			{
				int debt = Volatile.Read(ref _permitDebt);
				if (debt <= 0)
				{
					break;
				}

				int paid = Math.Min(debt, toRelease);
				if (Interlocked.CompareExchange(ref _permitDebt, debt - paid, debt) == debt)
				{
					toRelease -= paid;
				}
			}

			if (toRelease > 0)
			{
				_ = _concurrencyLimiter.Release(toRelease);
			}

			return;
		}

		// Reclaiming permits must never block. Free permits are taken now; the ones in use become a debt
		// that their holders pay on release. They used to be released back regardless, so a reduction
		// made while the scheduler was busy never took effect.
		int toReclaim = -difference;
		int reclaimed = 0;

		while (reclaimed < toReclaim && _concurrencyLimiter.Wait(0))
		{
			reclaimed++;
		}

		if (reclaimed < toReclaim)
		{
			_ = Interlocked.Add(ref _permitDebt, toReclaim - reclaimed);
			LogConcurrencyReduced(_logger, newMaxConcurrency, toReclaim - reclaimed);
		}
	}

	/// <summary>
	/// Returns a permit to the limiter, unless one is owed after a reduction of the concurrency.
	/// </summary>
	private void ReleasePermit()
	{
		while (true)
		{
			int debt = Volatile.Read(ref _permitDebt);
			if (debt <= 0)
			{
				_ = _concurrencyLimiter.Release();
				return;
			}

			if (Interlocked.CompareExchange(ref _permitDebt, debt - 1, debt) == debt)
			{
				return;
			}
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void UpdateMetrics(int processedCount, int errorCount, TimeSpan elapsed) =>
		_metrics.UpdateMetrics(processedCount, errorCount, elapsed);

	/// <inheritdoc/>
	public void Dispose()
	{
		_optionsMonitor?.Dispose();
		_concurrencyLimiter?.Dispose();

		LogSchedulerDisposed(_logger, _metrics.TotalProcessedEvents, _metrics.TotalErrors,
				_metrics.AverageProcessingTime.TotalMilliseconds);
	}

	private enum CircuitBreakerState
	{
		Closed,
		Open,
		HalfOpen
	}

	private readonly record struct BatchResult(int ProcessedCount, int ErrorCount, int DeferredCount, int ReleasedCount);

	/// <summary>
	/// The claim a run processes its events under, and the time left on its lease.
	/// </summary>
	private sealed class ClaimContext(Guid? claimId, long claimedAt, SchedulerOptions options)
	{
		public Guid? ClaimId { get; } = claimId;

		public SchedulerOptions Options { get; } = options;

		public TimeSpan ProcessingTimeout { get; } = TimeSpan.FromMilliseconds(options.EventProcessingTimeout);

		public TimeSpan Elapsed => Stopwatch.GetElapsedTime(claimedAt);

		/// <summary>
		/// Whether an event started now could still be running when the lease expires, given the time one
		/// event is allowed to take.
		/// </summary>
		public bool IsExpiring => Elapsed + ProcessingTimeout > Options.ClaimTimeout;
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
