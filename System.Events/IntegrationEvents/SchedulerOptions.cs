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

namespace System.Events.IntegrationEvents;

/// <summary>
/// Represents the configuration options for the high-performance scheduler.
/// This configuration provides comprehensive control over scheduler behavior,
/// including concurrency, batching, circuit breaker, and performance tuning parameters.
/// </summary>
public sealed record SchedulerOptions
{
	/// <summary>
	/// Gets a value indicating whether the event scheduler is enabled.
	/// </summary>
	public bool IsEventSchedulerEnabled { get; set; } = true;

	/// <summary>
	/// Gets the number of delivery attempts after which an event is no longer dequeued.
	/// </summary>
	/// <remarks>An event that keeps failing is retried this many times and then left in its failed state
	/// for inspection, instead of consuming a slot in every subsequent batch forever.</remarks>
	[Range(1, 100)]
	public uint MaxSchedulerRetries { get; set; } = 5;

	/// <summary>
	/// Gets or sets whether a parked event lets the later events of its partition key pass. By default it holds them back
	/// until it is requeued or purged, so that the key's order is kept.
	/// </summary>
	public bool SkipParkedInOrdering { get; set; }

	/// <summary>
	/// Gets the frequency of the scheduler execution in milliseconds.
	/// </summary>
	[Range(1000, 300000)]
	public uint SchedulerFrequency { get; set; } = 15000;

	/// <summary>
	/// The most events one claim returns, a bound on the claim's batch and on the run's memory.
	/// </summary>
	public const int MaxBatchSize = 1000;

	/// <summary>
	/// Gets the maximum number of events per batch for the scheduler, at most <see cref="MaxBatchSize"/>.
	/// </summary>
	[Range(1, MaxBatchSize)]
	public ushort BatchSize { get; set; } = 100;

	/// <summary>
	/// Gets or sets how long a claimed batch stays owned by this worker before another worker may reclaim it. When
	/// <see langword="null"/>, it is <c>max(5 min, (ceil(BatchSize / MaxConcurrentProcessors) + 1) × EventProcessingTimeout)</c>:
	/// long enough for the whole batch to be published, then completed in one call at the end of the run. A value set here
	/// must leave that time too: a completion that comes after the lease matches no row, and the batch is published again.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is zero or negative: another worker could reclaim the batch
	/// at once and publish it again.</exception>
	public TimeSpan? ClaimLease
	{
		get;
		set => field = value is { } lease && lease <= TimeSpan.Zero
			? throw new ArgumentOutOfRangeException(nameof(value), lease, "The claim lease must be positive.")
			: value;
	}

	/// <summary>
	/// Gets or sets the delay before the first retry of a failed event; it doubles with each attempt, up to
	/// <see cref="EventRetryMaxDelay"/>. The default is 20 seconds.
	/// </summary>
	public TimeSpan EventRetryBaseDelay { get; set; } = TimeSpan.FromSeconds(20);

	/// <summary>
	/// Gets or sets the longest delay between two retries of a failed event, before the ±20 % of
	/// <see cref="UseBackoffJitter"/> (a retry may come up to 20 % later). The default is 10 minutes.
	/// </summary>
	public TimeSpan EventRetryMaxDelay { get; set; } = TimeSpan.FromMinutes(10);

	/// <summary>
	/// Gets or sets how many times a consumer may defer an event before the deferrals count: an event a consumer defers
	/// (<see cref="InboxEventDeferredException"/>: another receiver holds it, it waits for its retry, or it is suspended for
	/// that consumer) is rescheduled at its
	/// <see cref="InboxEventDeferredException.RetryAfter"/> without counting the attempt, up to this many times; then each
	/// deferral counts as an attempt. The default is 100.
	/// </summary>
	[Range(1, 10_000)]
	public int MaxDeferrals { get; set; } = 100;

	/// <summary>
	/// Gets or sets how long stopping the hosted scheduler waits for the events in flight before it cancels them. Once stopping
	/// begins no event starts; the events not started, and those cancelled, are released without counting an attempt. The
	/// host's shutdown timeout cancels them sooner. Zero cancels at once; <see cref="Timeout.InfiniteTimeSpan"/> waits for the
	/// host's shutdown timeout only. The default is 20 seconds: about 10 seconds under the usual 30-second host and
	/// orchestrator kill, to release what was cut.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is negative (other than <see cref="Timeout.InfiniteTimeSpan"/>)
	/// or longer than 4,294,967,294 milliseconds (the longest <see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/>
	/// accepts).</exception>
	public TimeSpan DrainTimeout
	{
		get;
		set => field = value == Timeout.InfiniteTimeSpan || (value >= TimeSpan.Zero && value.TotalMilliseconds <= uint.MaxValue - 1)
			? value
			: throw new ArgumentOutOfRangeException(nameof(value), value, "The drain timeout must be zero or positive, at most 4,294,967,294 ms, or Timeout.InfiniteTimeSpan.");
	} = TimeSpan.FromSeconds(20);

	/// <summary>
	/// Gets the maximum number of concurrent processors for parallel event processing.
	/// </summary>
	[Range(1, 50)]
	public int MaxConcurrentProcessors { get; set; } = Environment.ProcessorCount;

	/// <summary>
	/// Gets the timeout for individual event processing in milliseconds.
	/// </summary>
	[Range(1000, 300000)]
	public uint EventProcessingTimeout { get; set; } = 30000;

	/// <summary>
	/// Gets the circuit breaker failure threshold.
	/// When this number of consecutive failures is reached, the circuit breaker opens.
	/// </summary>
	[Range(1, 100)]
	public int CircuitBreakerFailureThreshold { get; set; } = 10;

	/// <summary>
	/// Gets the circuit breaker timeout duration in milliseconds.
	/// After this duration, the circuit breaker will attempt to close.
	/// </summary>
	[Range(5000, 600000)]
	public uint CircuitBreakerTimeoutMs { get; set; } = 60000;

	/// <summary>
	/// Gets the circuit breaker timeout as a TimeSpan.
	/// </summary>
	public TimeSpan CircuitBreakerTimeout => TimeSpan.FromMilliseconds(CircuitBreakerTimeoutMs);

	/// <summary>
	/// Gets the base delay for exponential backoff in milliseconds.
	/// </summary>
	[Range(100, 10000)]
	public uint BackoffBaseDelayMs { get; set; } = 1000;

	/// <summary>
	/// Gets the maximum delay for exponential backoff in milliseconds.
	/// </summary>
	[Range(5000, 600000)]
	public uint BackoffMaxDelayMs { get; set; } = 300000;

	/// <summary>
	/// Gets a value indicating whether backoff delays are randomized.
	/// </summary>
	/// <remarks>When enabled, the delay is spread uniformly between the base delay
	/// and the computed ceiling. Disable it only when reproducible timing matters more than avoiding
	/// synchronized retries across workers.
	/// The retry delay of a failed event (outbox and inbox) is spread over ±20 % as well.</remarks>
	public bool UseBackoffJitter { get; set; } = true;

	/// <summary>
	/// Gets a value indicating whether to enable detailed performance metrics collection.
	/// </summary>
	public bool EnableMetrics { get; set; } = true;

	/// <summary>
	/// Gets a value indicating whether the scheduler reports its state for health checks.
	/// </summary>
	/// <remarks>When enabled, <c>AddXSchedulerHealthCheck</c> reports the scheduler as degraded once a run
	/// fails or while the outbox holds parked events, and unhealthy after
	/// <see cref="UnhealthyAfterConsecutiveFailures"/> consecutive failed runs. When disabled the check always
	/// reports healthy, so a deployment can keep the endpoint registered without letting scheduler state
	/// affect readiness.</remarks>
	public bool EnableHealthChecks { get; set; } = true;

	/// <summary>
	/// Gets the number of consecutive failures tolerated before the scheduler is reported unhealthy.
	/// </summary>
	[Range(1, 100)]
	public int UnhealthyAfterConsecutiveFailures { get; set; } = 3;
}
