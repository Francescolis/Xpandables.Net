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
public sealed record SchedulerOptions : IValidatableObject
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
	/// Gets the frequency of the scheduler execution in milliseconds.
	/// </summary>
	[Range(1000, 300000)]
	public uint SchedulerFrequency { get; set; } = 15000;

	/// <summary>
	/// Gets the maximum number of events per batch for the scheduler.
	/// This replaces the previous MaxSchedulerEventPerThread for clarity.
	/// </summary>
	[Range(1, 10000)]
	public ushort BatchSize { get; set; } = 100;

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
	/// Gets how long, in milliseconds, claimed events are reserved for this scheduler before another
	/// worker may take them over.
	/// </summary>
	/// <remarks>
	/// Must exceed <see cref="EventProcessingTimeout"/>. The scheduler does not start an event that could
	/// still be running when the claim expires: the rest of the batch is handed back and claimed again
	/// with a fresh lease. A claim too short for a batch therefore costs throughput, not duplicates; a
	/// warning is logged when it happens.
	/// </remarks>
	[Range(10000, 3600000)]
	public uint ClaimTimeoutMs { get; set; } = 300000;

	/// <summary>
	/// Gets the claim duration as a <see cref="TimeSpan"/>.
	/// </summary>
	public TimeSpan ClaimTimeout => TimeSpan.FromMilliseconds(ClaimTimeoutMs);

	/// <summary>
	/// Gets how long, in milliseconds, a deferred event waits before it is delivered again.
	/// </summary>
	/// <remarks>An event is deferred when a consumer's inbox reports it in progress on another worker or
	/// waiting for its retry. A deferral does not count as an attempt nor as a failure.</remarks>
	[Range(0, 600000)]
	public uint DeferredRetryDelayMs { get; set; } = 5000;

	/// <summary>
	/// Gets the deferral delay as a <see cref="TimeSpan"/>.
	/// </summary>
	public TimeSpan DeferredRetryDelay => TimeSpan.FromMilliseconds(DeferredRetryDelayMs);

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
	/// <remarks>Full jitter is applied when enabled, spreading the delay uniformly between the base delay
	/// and the computed ceiling. Disable it only when reproducible timing matters more than avoiding
	/// synchronized retries across workers.</remarks>
	public bool UseBackoffJitter { get; set; } = true;

	/// <summary>
	/// Gets a value indicating whether to enable detailed performance metrics collection.
	/// </summary>
	public bool EnableMetrics { get; set; } = true;

	/// <summary>
	/// Gets a value indicating whether the scheduler reports its state for health checks.
	/// </summary>
	/// <remarks>When enabled, <c>AddXSchedulerHealthCheck</c> reports the scheduler as unhealthy once its
	/// circuit breaker has opened, and degraded while it is retrying. When disabled the check always
	/// reports healthy, so a deployment can keep the endpoint registered without letting scheduler state
	/// affect readiness.</remarks>
	public bool EnableHealthChecks { get; set; } = true;

	/// <summary>
	/// Gets the number of consecutive failures tolerated before the scheduler is reported unhealthy.
	/// </summary>
	[Range(1, 100)]
	public int UnhealthyAfterConsecutiveFailures { get; set; } = 3;

	/// <inheritdoc />
	public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
	{
		if (ClaimTimeoutMs <= EventProcessingTimeout)
		{
			yield return new ValidationResult(
				$"{nameof(ClaimTimeoutMs)} ({ClaimTimeoutMs} ms) must exceed {nameof(EventProcessingTimeout)} ({EventProcessingTimeout} ms): no event could be delivered before its claim expires.",
				[nameof(ClaimTimeoutMs), nameof(EventProcessingTimeout)]);
		}
	}
}
