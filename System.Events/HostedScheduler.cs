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

using System.Events.IntegrationEvents;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Events;

/// <summary>
/// High-performance hosted background service that implements the <see cref="IHostedScheduler"/> interface.
/// Provides optimized event processing with parallel execution using an underlying <see cref="IScheduler"/> implementation.
/// </summary>
/// <remarks>
/// This implementation features:
/// - Periodic timer-based scheduling for predictable execution intervals
/// - Delegates core scheduling logic to the injected <see cref="IScheduler"/> dependency
/// - Exponential backoff retry strategy with secure random jitter for error handling
/// - High-performance logging with LoggerMessage delegates
/// - Graceful shutdown: no new event starts; the events in flight end within SchedulerOptions.DrainTimeout, then are cancelled
/// </remarks>
public sealed class HostedScheduler : BackgroundService, IHostedScheduler
{
	#region Private Fields

	private readonly IScheduler _scheduler;
	private readonly IEventSchedulerTrigger _schedulerTrigger;
	private readonly ILogger<HostedScheduler> _logger;
	private readonly IDisposable? _optionsMonitor;
	private volatile SchedulerOptions _options;
	private readonly TimeProvider _clock;

	// Cancels the run in flight: at the drain timeout or the host's shutdown timeout, whichever comes first (StopAsync).
	private CancellationTokenSource _runCancellation;

	// Set by StopAsync: the run token's cancellation is scheduled (at the drain timeout), fired or not.
	private bool _stopped;

	// Set by Dispose. A host stopped twice, or stopped after its services were disposed, calls StopAsync on a disposed
	// scheduler: the run token source is then disposed, and is no longer touched. Guards _runCancellation and _stopped.
	private bool _disposed;
	private readonly Lock _runGate = new();

	#endregion

	#region LoggerMessage Delegates (High-Performance Logging)

	private static readonly Action<ILogger, int, Exception?> s_logOptionsUpdated =
		LoggerMessage.Define<int>(
			LogLevel.Information,
			new EventId(1002, nameof(s_logOptionsUpdated)),
			"HostedScheduler options updated. Frequency: {Frequency}ms");

	private static readonly Action<ILogger, Exception> s_logBackgroundServiceError =
		LoggerMessage.Define(
			LogLevel.Error,
			new EventId(1012, nameof(s_logBackgroundServiceError)),
			"Background service execution error. Will retry with backoff");

	private static readonly Action<ILogger, Exception?> s_logBackgroundServiceStarting =
		LoggerMessage.Define(
			LogLevel.Information,
			new EventId(1020, nameof(s_logBackgroundServiceStarting)),
			"HostedScheduler background service starting");

	private static readonly Action<ILogger, Exception?> s_logBackgroundServiceStopping =
		LoggerMessage.Define(
			LogLevel.Information,
			new EventId(1021, nameof(s_logBackgroundServiceStopping)),
			"HostedScheduler background service stopping");

	private static readonly Action<ILogger, Exception?> s_logSchedulerDisposed =
		LoggerMessage.Define(
			LogLevel.Information,
			new EventId(1022, nameof(s_logSchedulerDisposed)),
			"HostedScheduler disposed");

	private static readonly Action<ILogger, int, Exception?> s_logBackoffActive =
		LoggerMessage.Define<int>(
			LogLevel.Warning,
			new EventId(1013, nameof(s_logBackoffActive)),
			"Error occurred. Backing off for {Delay}ms before next retry");

	private static readonly Action<ILogger, Exception?> s_logWokenBySignal =
		LoggerMessage.Define(
			LogLevel.Debug,
			new EventId(1030, nameof(s_logWokenBySignal)),
			"HostedScheduler woken by immediate signal (ahead of the next timer tick)");

	private static readonly Action<ILogger, Exception?> s_logWokenByTimer =
		LoggerMessage.Define(
			LogLevel.Debug,
			new EventId(1031, nameof(s_logWokenByTimer)),
			"HostedScheduler woken by periodic timer tick");
	#endregion

	#region Constructor and Initialization

	/// <summary>
	/// Initializes a new instance of the HostedScheduler class with the specified scheduler, options monitor, and logger.
	/// </summary>
	/// <remarks>The hosted scheduler subscribes to changes in the provided options monitor and updates its
	/// configuration dynamically when options change. This allows runtime adjustment of scheduling frequency
	/// without restarting the application.</remarks>
	/// <param name="scheduler">The scheduler instance that performs the actual event processing. Cannot be null.</param>
	/// <param name="schedulerTrigger">Wake signal that lets a writer (e.g. <see cref="System.Events.Domain.AggregateStore{TAggregate}"/>) shortcut the
	/// polling interval by requesting immediate processing right after committing new outbox rows. Cannot be null.</param>
	/// <param name="options">The options monitor that provides configuration settings for the scheduler and notifies of changes at runtime.
	/// Cannot be null.</param>
	/// <param name="logger">The logger used to record scheduler events and diagnostic information. Cannot be null.</param>
	/// <param name="timeProvider">The clock for the polling timer and the backoff; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	/// <exception cref="ArgumentNullException">Thrown if scheduler, schedulerTrigger, options, or logger is null.</exception>
	public HostedScheduler(
		IScheduler scheduler,
		IEventSchedulerTrigger schedulerTrigger,
		IOptionsMonitor<SchedulerOptions> options,
		ILogger<HostedScheduler> logger,
		TimeProvider? timeProvider = null)
	{
		_clock = timeProvider ?? TimeProvider.System;
		_runCancellation = new CancellationTokenSource(Timeout.InfiniteTimeSpan, _clock);
		_scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
		_schedulerTrigger = schedulerTrigger ?? throw new ArgumentNullException(nameof(schedulerTrigger));
		_logger = logger ?? throw new ArgumentNullException(nameof(logger));
		_options = options?.CurrentValue ?? throw new ArgumentNullException(nameof(options));

		_optionsMonitor = options.OnChange(newOptions =>
		{
			_options = newOptions;
			s_logOptionsUpdated(_logger, (int)newOptions.SchedulerFrequency, null);
		});
	}
	#endregion

	#region Public Interface Implementation

	/// <inheritdoc />
	public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default) =>
		_scheduler.ScheduleAsync(cancellationToken, stoppingToken);

	/// <inheritdoc />
	public int ConsecutiveFailures => _scheduler.ConsecutiveFailures;
	#endregion

	#region Background Service Implementation

	/// <inheritdoc />
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing run is logged and backed off: the loop runs until the host stops it.")]
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		s_logBackgroundServiceStarting(_logger, null);

		// The run token of this start (StartAsync renews the source before the loop starts): read once, the loop never reads
		// the source, which Dispose disposes.
		CancellationToken runToken;
		lock (_runGate)
		{
			runToken = _disposed ? new CancellationToken(canceled: true) : _runCancellation.Token;
		}

		// Set when the last run claimed a full batch or a wake-up signal cut a backoff short: the loop runs at once
		// instead of waiting for the next tick.
		bool runNow = false;

		// Kept across both inner- and outer-loop iterations (including timer recreation on a
		// frequency change): SemaphoreSlim.WaitAsync has no "one outstanding call" restriction like
		// PeriodicTimer does, but abandoning a losing wait here would leave it registered as a queued
		// waiter forever. The next Signal() would then satisfy that orphaned wait instead of waking
		// the loop, silently discarding the signal. Reusing the same pending task everywhere avoids
		// ever having more than one outstanding wait on the trigger at a time.
		Task? pendingTriggerTask = null;

		// Outer loop handles Timer recreation when configuration changes
		while (!stoppingToken.IsCancellationRequested)
		{
			uint currentFrequency = _options.SchedulerFrequency;
			var period = TimeSpan.FromMilliseconds(currentFrequency);

			// We wrap the timer in a scope. If frequency changes, we break the inner loop,
			// dispose this timer, and create a new one in the next outer iteration.
			try
			{
				using var timer = new PeriodicTimer(period, _clock);

				// Kept across iterations: PeriodicTimer supports only one outstanding
				// WaitForNextTickAsync call at a time, so when the trigger wins the race below we must
				// keep awaiting this same task next iteration rather than starting a new one.
				Task<bool>? pendingTimerTask = null;

				// Waits for the next tick or a wake-up signal: true when signaled, false on a tick, null when the timer stopped.
				async Task<bool?> WaitForTickOrSignalAsync()
				{
					pendingTimerTask ??= timer.WaitForNextTickAsync(stoppingToken).AsTask();
					pendingTriggerTask ??= _schedulerTrigger.WaitAsync(stoppingToken);

					Task winner = await Task.WhenAny(pendingTimerTask, pendingTriggerTask).ConfigureAwait(false);

					if (winner == pendingTimerTask)
					{
						bool tickReceived = await pendingTimerTask.ConfigureAwait(false);
						pendingTimerTask = null;
						return tickReceived ? false : null;
					}

					// Signaled ahead of the timer — observe the task (propagates cancellation) and clear it so a fresh wait is
					// registered next time. pendingTimerTask is deliberately left outstanding so the pending tick isn't lost.
					await pendingTriggerTask.ConfigureAwait(false);
					pendingTriggerTask = null;
					return true;
				}

				while (!stoppingToken.IsCancellationRequested)
				{
					// A new frequency: the outer loop recreates the timer.
					if (_options.SchedulerFrequency != currentFrequency)
					{
						break;
					}

					try
					{
						if (runNow)
						{
							runNow = false;
						}
						else if (await WaitForTickOrSignalAsync().ConfigureAwait(false) is not { } signaled)
						{
							break;
						}
						else if (signaled)
						{
							s_logWokenBySignal(_logger, null);
						}
						else
						{
							s_logWokenByTimer(_logger, null);
						}

						// Stopping started while the loop waited for this run: no new claim.
						if (stoppingToken.IsCancellationRequested)
						{
							break;
						}

						// A full batch leaves more waiting, or a contended claim left rows to other claims: the next run starts
						// at once instead of at the next tick.
						// Stopping (stoppingToken) starts no further event; the events in flight end, until the drain timeout
						// cancels the run (StopAsync).
						runNow = await _scheduler.ScheduleAsync(runToken, stoppingToken).ConfigureAwait(false);

						// A run can fail without throwing: if most of the batch errored, the
						// scheduler records it but returns normally. Pacing on exceptions alone would
						// let that case spin at full frequency.
						TimeSpan partialFailureDelay = SchedulerBackoff.GetDelay(
							_scheduler.ConsecutiveFailures,
							_options);

						if (partialFailureDelay > TimeSpan.Zero)
						{
							s_logBackoffActive(_logger, (int)partialFailureDelay.TotalMilliseconds, null);

							runNow = await DelayOrSignalAsync(partialFailureDelay, stoppingToken).ConfigureAwait(false);
						}
						else if (!runNow
							&& _scheduler.NextDueOn is { } nextDueOn
							&& nextDueOn - _clock.GetUtcNow() is var untilDue
							&& untilDue < period)
						{
							// An event waiting for its NotBefore falls due before the next tick: the run is at that time.
							_ = await DelayOrSignalAsync(untilDue, stoppingToken).ConfigureAwait(false);
							runNow = true;
						}
					}
					catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested || runToken.IsCancellationRequested)
					{
						break;
					}
					catch (Exception exception)
					{
						s_logBackgroundServiceError(_logger, exception);

						// Backoff, through the one policy and the one failure count shared with the scheduler
						// (at least one step: a throwing run always backs off).
						TimeSpan backoffDelay = SchedulerBackoff.GetDelay(Math.Max(1, _scheduler.ConsecutiveFailures), _options);

						s_logBackoffActive(_logger, (int)backoffDelay.TotalMilliseconds, null);

						runNow = await DelayOrSignalAsync(backoffDelay, stoppingToken).ConfigureAwait(false);
					}
				}
			}
			catch (OperationCanceledException)
			{
				// Graceful shutdown
				break;
			}
		}

		// The trigger wait still pending ends with the stopping token; it is awaited so that it is no longer queued on the
		// trigger when the service starts again (the next signal would go to this dead wait), and a signal it took during the
		// stop is given back for the next start.
		if (pendingTriggerTask is not null && stoppingToken.IsCancellationRequested)
		{
			await pendingTriggerTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
			if (pendingTriggerTask.IsCompletedSuccessfully)
			{
				_schedulerTrigger.Signal();
			}
		}

		s_logBackgroundServiceStopping(_logger, null);

		// Waits out a backoff, but lets a wake-up signal cut it short: a writer that has just
		// committed should not sit through a long backoff caused by an unrelated earlier failure.
		// The trigger wait is preserved when it loses the race, so no signal is ever dropped; when it wins, the signal
		// is consumed here and the method returns true so that the loop runs at once instead of waiting for it again.
		async Task<bool> DelayOrSignalAsync(TimeSpan delay, CancellationToken cancellationToken)
		{
			if (delay <= TimeSpan.Zero)
			{
				return false;
			}

			pendingTriggerTask ??= _schedulerTrigger.WaitAsync(cancellationToken);

			Task winner = await Task
				.WhenAny(Task.Delay(delay, _clock, cancellationToken), pendingTriggerTask)
				.ConfigureAwait(false);

			if (winner != pendingTriggerTask)
			{
				return false;
			}

			await pendingTriggerTask.ConfigureAwait(false);
			pendingTriggerTask = null;
			return true;
		}
	}

	/// <summary>
	/// Starts the loop. A scheduler started again after <see cref="StopAsync"/> runs with a new run token: the stop scheduled
	/// the cancellation of the old one at the drain timeout, which would end a run of the new start, at once or later.
	/// </summary>
	/// <param name="cancellationToken">Signals that the start is aborted.</param>
	/// <returns>A task completed when the loop started.</returns>
	/// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
	public override Task StartAsync(CancellationToken cancellationToken)
	{
		lock (_runGate)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			if (_stopped)
			{
				_stopped = false;
				CancellationTokenSource stopped = _runCancellation;
				_runCancellation = new CancellationTokenSource(Timeout.InfiniteTimeSpan, _clock);
				stopped.Dispose();   // drops its pending cancellation too
			}
		}

		return base.StartAsync(cancellationToken);
	}

	/// <summary>
	/// Stops the loop: a run in flight starts no further event and lets its events in flight end, for up to
	/// <see cref="SchedulerOptions.DrainTimeout"/> (or until the host's shutdown timeout), then is cancelled; the events it did
	/// not start, and those it cancels, are released without counting an attempt.
	/// </summary>
	/// <param name="cancellationToken">Signals that the host's shutdown timeout passed: the run is cancelled at once.</param>
	/// <returns>A task completed when the loop stopped, after the run recorded what it delivered and released what it
	/// cancelled.</returns>
	/// <remarks>Stopping again, or after <see cref="Dispose"/> (a host stopped twice), only awaits the end of the loop: a
	/// disposed scheduler already cancelled its run.</remarks>
	public override async Task StopAsync(CancellationToken cancellationToken)
	{
		lock (_runGate)
		{
			if (!_disposed)
			{
				_stopped = true;
				_runCancellation.CancelAfter(_options.DrainTimeout);
			}
		}

		using CancellationTokenRegistration onHostTimeout = cancellationToken.Register(
			static state => ((HostedScheduler)state!).CancelRun(),
			this);

		// Not the host's token: past its timeout the run is cancelled (above), and the end of the run, which completes what it
		// delivered and releases what it cancelled (store calls made with CancellationToken.None), is still awaited; returning
		// at the host's token would let the host dispose the services under it, and the events would wait for their lease.
		await base.StopAsync(CancellationToken.None).ConfigureAwait(false);
	}

	// The host's shutdown timeout passed: the run is cancelled at once, unless the scheduler is disposed (its run is).
	private void CancelRun()
	{
		lock (_runGate)
		{
			if (!_disposed)
			{
				_runCancellation.Cancel();
			}
		}
	}

	#endregion

	#region Disposal

	/// <summary>
	/// Releases all resources used by the hosted scheduler, including the options monitor.
	/// </summary>
	/// <remarks>Call this method when the scheduler is no longer needed to free unmanaged and managed
	/// resources. After calling <see cref="Dispose"/>, the scheduler instance should not be used; disposing again does
	/// nothing, and <see cref="StopAsync"/> only awaits the end of the loop.</remarks>
	public sealed override void Dispose()
	{
		CancellationTokenSource runCancellation;
		lock (_runGate)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			runCancellation = _runCancellation;
		}

		_optionsMonitor?.Dispose();

		// Disposed without a stop: the run in flight is cancelled, not left to run on disposed services. Cancelled outside
		// the gate (its callbacks run inline), disposed once the loop is told to stop: the loop holds its token, not the
		// source.
		runCancellation.Cancel();
		base.Dispose();
		runCancellation.Dispose();

		s_logSchedulerDisposed(_logger, null);
	}
	#endregion
}
