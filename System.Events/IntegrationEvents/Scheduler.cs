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

		_concurrencyLimiter = new SemaphoreSlim(_options.MaxConcurrentProcessors, _options.MaxConcurrentProcessors);
		_metrics = new SchedulerMetrics();

		_optionsMonitor = options.OnChange(newOptions =>
		{
			int oldMaxConcurrency = _options.MaxConcurrentProcessors;
			_options = newOptions;

			AdjustConcurrencyLimiter(oldMaxConcurrency, newOptions.MaxConcurrentProcessors);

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

				IReadOnlyList<IIntegrationEvent> claimed = await outbox
					.DequeueAsync(
						options.BatchSize,
						visibilityTimeout: null,
						maxAttempts: (int)options.MaxSchedulerRetries,
						cancellationToken: cancellationToken)
					.ConfigureAwait(false);

				if (claimed.Count == 0)
				{
					LogNoEventsToSchedule(_logger);
					ResetBackoffDelay();
					HandleCircuitBreakerSuccess();
					return;
				}

				List<List<IIntegrationEvent>> eventBatches = CreateBatches(claimed, options.MaxConcurrentProcessors);
				LogProcessingBatches(_logger, claimed.Count, eventBatches.Count);

				IEnumerable<Task<BatchResult>> processingTasks = eventBatches
					.Select(batch => ProcessEventBatchAsync(batch, cancellationToken));

				BatchResult[] batchResults = await Task.WhenAll(processingTasks).ConfigureAwait(false);

				int processedCount = batchResults.Sum(static r => r.ProcessedCount);
				int errorCount = batchResults.Sum(static r => r.ErrorCount);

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

	private static List<List<IIntegrationEvent>> CreateBatches(IReadOnlyList<IIntegrationEvent> events, int maxConcurrency)
	{
		// Split across the configured concurrency, not Environment.ProcessorCount: the number of
		// batches determines the fan-out, so ignoring MaxConcurrentProcessors here made the setting
		// half-inert even once the limiter was enforced.
		int batchSize = Math.Max(1, events.Count / Math.Max(1, maxConcurrency));
		var batches = new List<List<IIntegrationEvent>>(
			(events.Count + batchSize - 1) / batchSize);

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

	/// <summary>
	/// Processes a batch of events, publishing each one and immediately updating the outbox
	/// so that no event remains stuck in PROCESSING status on crash or cancellation.
	/// </summary>
	private async Task<BatchResult> ProcessEventBatchAsync(
		List<IIntegrationEvent> events,
		CancellationToken cancellationToken)
	{
		int processedCount = 0;
		int errorCount = 0;

		// MaxConcurrentProcessors is enforced here. The limiter was constructed, resized on options
		// change, and disposed — but never waited on, so batches fanned out without any bound and the
		// setting read as a safety limit that did not exist.
		await _concurrencyLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			return await ProcessEventBatchCoreAsync(events, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_ = _concurrencyLimiter.Release();
		}

		async Task<BatchResult> ProcessEventBatchCoreAsync(
			List<IIntegrationEvent> events,
			CancellationToken cancellationToken)
		{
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
					for (int remaining = eventIndex; remaining < events.Count; remaining++)
					{
						await MarkEventAsErrorSafeAsync(outbox, events[remaining], "Operation was cancelled").ConfigureAwait(false);
						errorCount++;
					}
					cancellationToken.ThrowIfCancellationRequested();
				}

				try
				{
					using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
					timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(_options.EventProcessingTimeout));

					await eventPublisher.PublishAsync(@event, timeoutCts.Token).ConfigureAwait(false);
					await outbox.CompleteAsync([new(@event.EventId)], cancellationToken).ConfigureAwait(false);
					processedCount++;
				}
				catch (OperationCanceledException oce) when (!cancellationToken.IsCancellationRequested)
				{
					// Per-event timeout: mark current event as failed and continue to the next
					errorCount++;
					await MarkEventAsErrorSafeAsync(outbox, @event, "Event processing timeout exceeded").ConfigureAwait(false);
					LogEventProcessingFailed(_logger, oce, @event.EventId, @event.GetType().Name);
				}
				catch (OperationCanceledException)
				{
					// External cancellation: mark current and all remaining events, then propagate
					errorCount++;
					await MarkEventAsErrorSafeAsync(outbox, @event, "Operation was cancelled during processing").ConfigureAwait(false);
					for (int remaining = eventIndex + 1; remaining < events.Count; remaining++)
					{
						await MarkEventAsErrorSafeAsync(outbox, events[remaining], "Operation was cancelled").ConfigureAwait(false);
						errorCount++;
					}
					LogEventCancelled(_logger, @event.EventId);
					throw;
				}
#pragma warning disable CA1031
				catch (Exception exception)
#pragma warning restore CA1031
				{
					errorCount++;
					string errorMessage = exception is TimeoutException
						? "Event processing timeout exceeded"
						: exception.ToString();

					await MarkEventAsErrorSafeAsync(outbox, @event, errorMessage).ConfigureAwait(false);
					LogEventProcessingFailed(_logger, exception, @event.EventId, @event.GetType().Name);
				}
			}
		}

		return new BatchResult(processedCount, errorCount);
		}
	}

	/// <summary>
	/// Best-effort attempt to mark an event as failed in the outbox.
	/// Swallows exceptions to avoid masking the original error.
	/// </summary>
	private async Task MarkEventAsErrorSafeAsync(
		IOutboxStore outbox,
		IIntegrationEvent @event,
		string errorMessage)
	{
		try
		{
			await outbox.FailAsync([new(@event.EventId, errorMessage)], CancellationToken.None).ConfigureAwait(false);
		}
#pragma warning disable CA1031
		catch (Exception exception)
#pragma warning restore CA1031
		{
			LogOutboxUpdateFailed(_logger, exception, @event.EventId);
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
			_ = _concurrencyLimiter.Release(difference);
			return;
		}

		// Reclaiming permits is best-effort and must never block. The previous implementation fired an
		// unobserved Task.Run whose WaitAsync had no token and no timeout, so a shrink issued while the
		// scheduler was saturated left a background task waiting indefinitely — and any exception in it
		// went unobserved.
		int toReclaim = -difference;

		for (int i = 0; i < toReclaim; i++)
		{
			if (!_concurrencyLimiter.Wait(0))
			{
				// The remaining permits are in use. They are not re-issued on release beyond the new
				// ceiling only if we reclaim them, so log the shortfall rather than block.
				LogConcurrencyReduced(_logger, newMaxConcurrency, toReclaim - i);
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

	private readonly record struct BatchResult(int ProcessedCount, int ErrorCount);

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
