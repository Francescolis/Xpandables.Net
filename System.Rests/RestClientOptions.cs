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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Rests;

/// <summary>
/// Configuration options for the REST client including timeout, retry, and circuit breaker policies.
/// </summary>
public sealed class RestClientOptions
{
    // The longest delay CancellationTokenSource.CancelAfter accepts.
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // The options of a client built without registered options.
    private static readonly RestClientOptions s_defaults = new();

    /// <summary>The registered options, or the defaults when none are registered.</summary>
    internal static RestClientOptions From(IOptions<RestClientOptions>? options) => options?.Value ?? s_defaults;

    /// <summary>
    /// Gets or sets the total budget for an HTTP request, covering every retry attempt.
    /// Default is 30 seconds.
    /// </summary>
    /// <remarks>Enforced by <see cref="RestClient"/>, which returns a <c>408</c> failure when it elapses. The
    /// <see cref="HttpClient.Timeout"/> of the underlying client (100 seconds by default) still applies.
    /// A <see cref="Timeout"/> of <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> removes the client's own budget; set <see cref="HttpClient.Timeout"/> as well for a long-running client.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is neither positive nor <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>, or longer than a timer waits
    /// (<see cref="uint.MaxValue"/> - 1 milliseconds, about 49.7 days).</exception>
    public TimeSpan Timeout
    {
        get;
        set
        {
            // InfiniteTimeSpan: no budget of the client's own (HttpClient.Timeout still applies).
            if (value != System.Threading.Timeout.InfiniteTimeSpan)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxTimeout);
            }

            field = value;
        }
    } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets how long a read of a streamed or binary response body may wait for data before it fails with a
    /// <see cref="TimeoutException"/>. Default is 30 seconds.
    /// </summary>
    /// <remarks>Such a body is read by the caller after <see cref="RestClient.SendAsync{TRestRequest}"/> returned,
    /// outside <see cref="Timeout"/>: a server that stops sending would otherwise hold the read for ever. Each read
    /// restarts the wait. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> removes it.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is neither positive nor
    /// <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>, or longer than a timer waits (about 49.7
    /// days).</exception>
    public TimeSpan ReadIdleTimeout
    {
        get;
        set
        {
            if (value != System.Threading.Timeout.InfiniteTimeSpan)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxTimeout);
            }

            field = value;
        }
    } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the timeout applied to each individual attempt.
    /// </summary>
    /// <remarks>
    /// Must be shorter than <see cref="Timeout"/> for retries to be reachable: the total budget is
    /// enforced independently, so an attempt allowed to run for the whole budget leaves no time for a
    /// second one. When set, it applies to every method, a method that is not retried (POST, PATCH) included.
    /// When unset, a method in <see cref="RestRetryOptions.RetryableMethods"/> gets <see cref="AttemptTimeout"/> when
    /// <see cref="Retry"/> is set, and any other method gets no attempt timeout (it keeps the whole <see cref="Timeout"/> budget).
    /// </remarks>
    public TimeSpan? PerAttemptTimeout { get; set; }

    /// <summary>
    /// Gets the effective per-attempt timeout: <see cref="PerAttemptTimeout"/> when set to a positive value, otherwise
    /// <see cref="Timeout"/> divided across the attempts the retry policy allows, never below one second.
    /// It is <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> when <see cref="Timeout"/> is infinite and <see cref="PerAttemptTimeout"/> is not set.
    /// </summary>
    /// <remarks>It is the timeout of an attempt of a method in <see cref="RestRetryOptions.RetryableMethods"/> when
    /// <see cref="Retry"/> is set; <see cref="PerAttemptTimeout"/>, when set, applies to every method.</remarks>
    public TimeSpan AttemptTimeout
    {
        get
        {
            if (PerAttemptTimeout is { } configured && configured > TimeSpan.Zero)
            {
                return configured;
            }

            // No overall budget to divide: one attempt is as long as the whole request.
            if (Timeout == System.Threading.Timeout.InfiniteTimeSpan)
            {
                return System.Threading.Timeout.InfiniteTimeSpan;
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
    /// Gets or sets the names of the response headers copied into <c>Result.Headers</c> besides the built-in ones
    /// (<c>Location</c>, <c>Retry-After</c>, <c>ETag</c>, <c>Last-Modified</c>, <c>Content-Language</c>,
    /// <c>Content-Disposition</c>, <c>WWW-Authenticate</c>, <c>Link</c>). Default is empty.
    /// </summary>
    /// <remarks>A result's headers can be written to an HTTP response of the application: only the headers a caller
    /// acts on, and those named here, travel that far. Every header received stays readable on
    /// <see cref="Response.Headers"/>.</remarks>
    public ImmutableArray<string> ForwardedResponseHeaders { get; set; } = [];

    /// <summary>
    /// Gets the logging options: whether <see cref="RestClient"/> writes entries, at which level, and what they show.
    /// </summary>
    public RestLoggingOptions Logging { get; private init; } = new();

    /// <summary>A copy whose own members, and those of its retry and circuit breaker options, can be set without
    /// touching this instance.</summary>
    // Every settable member is copied: a member added to the class is added here.
    internal RestClientOptions Copy() => new()
    {
        Timeout = Timeout,
        PerAttemptTimeout = PerAttemptTimeout,
        ReadIdleTimeout = ReadIdleTimeout,
        Retry = Retry?.Copy(),
        CircuitBreaker = CircuitBreaker?.Copy(),
        ForwardedResponseHeaders = ForwardedResponseHeaders,
        Logging = Logging.Copy(),
    };
}

/// <summary>
/// Configuration options for the entries <see cref="RestClient"/> writes.
/// </summary>
public sealed class RestLoggingOptions
{
    /// <summary>
    /// Gets or sets whether the client emits per-request log entries.
    /// Default is <c>true</c>.
    /// </summary>
    /// <remarks>When <c>false</c>, <see cref="RestClient"/> writes no entries at all, failures and timeouts
    /// included.</remarks>
    public bool EnableLogging { get; set; } = true;

    /// <summary>
    /// Gets or sets the severity at which request and response entries are written.
    /// Default is <see cref="LogLevel.Information"/>.
    /// </summary>
    /// <remarks>Applies to the normal request/response entries only. Failures and timeouts keep their own
    /// severities so that lowering this cannot hide errors.</remarks>
    public LogLevel LogLevel { get; set; } = LogLevel.Information;

    /// <summary>
    /// Gets or sets whether request bodies are logged.
    /// Default is <c>false</c> for security and performance reasons.
    /// </summary>
    /// <remarks>Bodies frequently carry credentials or personal data. Enable only for diagnostics. A body of unknown
    /// length, or one that cannot be rewound, is never read for a log. Content longer than
    /// <see cref="MaxLoggedBodyLength"/> is truncated.</remarks>
    public bool LogRequestBody { get; set; }

    /// <summary>
    /// Gets or sets whether response bodies are logged.
    /// Default is <c>false</c> for security and performance reasons.
    /// </summary>
    /// <remarks>Never applies to streaming requests nor to a binary success body: reading the body to log it would
    /// consume the stream the caller is about to read.</remarks>
    public bool LogResponseBody { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of characters logged from a body, and copied from an error body into the
    /// message of the failure's <see cref="HttpRequestException"/>.
    /// Default is 4096.
    /// </summary>
    public int MaxLoggedBodyLength { get; set; } = 4096;

    /// <summary>
    /// Gets or sets whether the request URI is logged with its query string.
    /// Default is <c>false</c>.
    /// </summary>
    /// <remarks>A query often carries identifiers, search terms or keys: by default the URI is logged up to its
    /// path.</remarks>
    public bool LogQueryString { get; set; }

    // Every settable member is copied: a member added to the class is added here.
    internal RestLoggingOptions Copy() => new()
    {
        EnableLogging = EnableLogging,
        LogLevel = LogLevel,
        LogRequestBody = LogRequestBody,
        LogResponseBody = LogResponseBody,
        MaxLoggedBodyLength = MaxLoggedBodyLength,
        LogQueryString = LogQueryString,
    };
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
    /// Gets or sets the upper bound of every retry delay, a server's <c>Retry-After</c> included.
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
    /// through a delay generator: every value between 0.0 and 1.0 sets its own spread. Jitter applies to
    /// the computed back-off only, never to a delay the server asked for with <c>Retry-After</c>.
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

    /// <summary>
    /// Gets or sets the name of the idempotency key header, for example <c>Idempotency-Key</c>.
    /// Default is <c>null</c>: no key is sent.
    /// </summary>
    /// <remarks>When set, a POST or PATCH whose body can be sent again gets this header with a new GUID, the same on
    /// every attempt, and is retried as the methods of <see cref="RetryableMethods"/> are: the server recognizes a
    /// repeated attempt by its key and applies the request once. A request that already carries the header keeps its
    /// value and is retried too.</remarks>
    public string? IdempotencyKeyHeader { get; set; }

    // Every settable member is copied: a member added to the class is added here.
    internal RestRetryOptions Copy() => new()
    {
        MaxRetryAttempts = MaxRetryAttempts,
        Delay = Delay,
        MaxDelay = MaxDelay,
        UseExponentialBackoff = UseExponentialBackoff,
        JitterFactor = JitterFactor,
        RetryableMethods = RetryableMethods,
        RetryableStatusCodes = RetryableStatusCodes,
        IdempotencyKeyHeader = IdempotencyKeyHeader,
    };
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

    // Every settable member is copied: a member added to the class is added here.
    internal RestCircuitBreakerOptions Copy() => new()
    {
        FailureRatio = FailureRatio,
        BreakDuration = BreakDuration,
        SamplingDuration = SamplingDuration,
        MinimumThroughput = MinimumThroughput,
    };
}

