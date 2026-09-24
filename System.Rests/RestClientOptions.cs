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
using System.Collections.Immutable;

namespace System.Rests;

/// <summary>
/// Configuration options for the REST client including timeout, retry, and circuit breaker policies.
/// </summary>
public sealed class RestClientOptions
{
    /// <summary>
    /// Gets or sets the total budget for an HTTP request, covering every retry attempt.
    /// Default is 30 seconds.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the timeout applied to each individual attempt.
    /// </summary>
    /// <remarks>
    /// Must be shorter than <see cref="Timeout"/> for retries to be reachable: the total budget is
    /// enforced independently, so an attempt allowed to run for the whole budget leaves no time for a
    /// second one. When unset, it is derived from <see cref="Timeout"/> and the configured attempt count.
    /// </remarks>
    public TimeSpan? PerAttemptTimeout { get; set; }

    /// <summary>
    /// Gets the effective per-attempt timeout: <see cref="PerAttemptTimeout"/> when set, otherwise
    /// <see cref="Timeout"/> divided across the attempts the retry policy allows.
    /// </summary>
    public TimeSpan AttemptTimeout
    {
        get
        {
            if (PerAttemptTimeout is { } configured && configured > TimeSpan.Zero)
            {
                return configured;
            }

            int attempts = Retry is { MaxRetryAttempts: > 0 } retry ? retry.MaxRetryAttempts + 1 : 1;

            // Never below one second: an aggressive retry count should not make each attempt so short
            // that none can succeed.
            TimeSpan derived = Timeout / attempts;

            return derived < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : derived;
        }
    }

    /// <summary>
    /// Gets or sets the retry policy options.
    /// Set to <c>null</c> to disable retry behavior.
    /// </summary>
    public RestRetryOptions? Retry { get; set; }

    /// <summary>
    /// Gets or sets the circuit breaker policy options.
    /// Set to <c>null</c> to disable circuit breaker behavior.
    /// </summary>
    public RestCircuitBreakerOptions? CircuitBreaker { get; set; }

    /// <summary>
    /// Gets or sets whether the client emits per-request log entries.
    /// Default is <c>true</c>.
    /// </summary>
    /// <remarks>Defaults to <c>true</c> because the client logged unconditionally before this setting was
    /// wired up; <c>false</c> would otherwise have silently turned existing logging off.</remarks>
    public bool EnableLogging { get; set; } = true;

    /// <summary>
    /// Gets or sets the severity at which request and response entries are written.
    /// Default is <see cref="RestLogLevel.Information"/>.
    /// </summary>
    /// <remarks>Applies to the normal request/response entries only. Failures and timeouts keep their own
    /// severities so that lowering this cannot hide errors.</remarks>
    public RestLogLevel LogLevel { get; set; } = RestLogLevel.Information;

    /// <summary>
    /// Gets or sets whether request bodies are logged.
    /// Default is <c>false</c> for security and performance reasons.
    /// </summary>
    /// <remarks>Bodies frequently carry credentials or personal data, and logging them buffers content
    /// that would otherwise stream. Enable only for diagnostics. Content longer than
    /// <see cref="MaxLoggedBodyLength"/> is truncated.</remarks>
    public bool LogRequestBody { get; set; }

    /// <summary>
    /// Gets or sets whether response bodies are logged.
    /// Default is <c>false</c> for security and performance reasons.
    /// </summary>
    /// <remarks>Never applies to streaming requests: reading the body to log it would consume the stream
    /// the caller is about to enumerate.</remarks>
    public bool LogResponseBody { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of characters logged from a body.
    /// Default is 4096.
    /// </summary>
    public int MaxLoggedBodyLength { get; set; } = 4096;
}

/// <summary>
/// Severities available for REST client request and response logging.
/// </summary>
public enum RestLogLevel
{
    /// <summary>Most detailed messages.</summary>
    Trace,

    /// <summary>Messages useful when debugging.</summary>
    Debug,

    /// <summary>Messages that track the general flow of the application.</summary>
    Information,

    /// <summary>Messages that highlight an abnormal or unexpected event.</summary>
    Warning,

    /// <summary>Messages that highlight a failure in the current activity.</summary>
    Error,

    /// <summary>Messages describing an unrecoverable failure.</summary>
    Critical,

    /// <summary>Writes no messages.</summary>
    None
}

/// <summary>
/// Configuration options for retry behavior.
/// </summary>
public sealed class RestRetryOptions
{
    /// <summary>
    /// Gets or sets the maximum number of retry attempts.
    /// Default is 3.
    /// </summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>
    /// Gets or sets the delay between retry attempts.
    /// Default is 1 second.
    /// </summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets the maximum delay between retry attempts when using exponential backoff.
    /// Default is 30 seconds.
    /// </summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets whether to use exponential backoff for delays.
    /// Default is <c>true</c>.
    /// </summary>
    public bool UseExponentialBackoff { get; set; } = true;

    /// <summary>
    /// Gets or sets how much retry delays are randomized, from 0.0 (none) to 1.0 (up to ±100%).
    /// Default is 0.2, meaning each delay varies by up to ±20%.
    /// </summary>
    /// <remarks>
    /// The resilience pipeline's own <c>UseJitter</c> flag is only on/off, so this magnitude is applied
    /// through a delay generator instead. It was previously collapsed to <c>JitterFactor &gt; 0</c>,
    /// which meant every non-zero value behaved identically.
    /// </remarks>
    public double JitterFactor { get; set; } = 0.2;

    /// <summary>
    /// Gets the HTTP methods whose requests may be retried.
    /// Default: the idempotent methods — GET, HEAD, OPTIONS, TRACE, PUT and DELETE.
    /// </summary>
    /// <remarks>A request with any other method (POST, PATCH, CONNECT) is sent once: retrying it after a
    /// timeout or a <c>503</c> can apply it twice, because the first attempt may have reached the server. Add a
    /// method here only for endpoints known to be idempotent (for example with an idempotency key).</remarks>
    public ImmutableArray<string> RetryableMethods { get; init; } =
    [
        "GET",
        "HEAD",
        "OPTIONS",
        "TRACE",
        "PUT",
        "DELETE"
    ];

    /// <summary>
    /// Gets the HTTP status codes that should trigger a retry.
    /// Default includes 408 (Request Timeout), 429 (Too Many Requests), 500, 502, 503, 504.
    /// </summary>
    public ImmutableArray<int> RetryableStatusCodes { get; init; } =
    [
        408, // Request Timeout
        429, // Too Many Requests
        500, // Internal Server Error
        502, // Bad Gateway
        503, // Service Unavailable
        504  // Gateway Timeout
    ];
}

/// <summary>
/// Configuration options for circuit breaker behavior.
/// </summary>
public sealed class RestCircuitBreakerOptions
{
    /// <summary>
    /// Gets or sets the failure ratio threshold (0.0 to 1.0) that triggers the circuit to open.
    /// Default is 0.1 (10%).
    /// </summary>
    public double FailureRatio { get; set; } = 0.1;

    /// <summary>
    /// Gets or sets the duration the circuit stays open before transitioning to half-open.
    /// Default is 30 seconds.
    /// </summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the sampling duration for calculating failure rate.
    /// Default is 30 seconds.
    /// </summary>
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the minimum throughput required in the sampling duration
    /// before the circuit breaker can open.
    /// Default is 10.
    /// </summary>
    public int MinimumThroughput { get; set; } = 10;
}

