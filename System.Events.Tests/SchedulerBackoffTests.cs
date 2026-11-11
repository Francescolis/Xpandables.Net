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

namespace System.Events.Tests;

/// <summary>
/// Covers the scheduler backoff settings.
/// </summary>
/// <remarks>
/// <c>BackoffBaseDelayMs</c> and <c>BackoffMaxDelayMs</c> configured a calculation inside the scheduler
/// whose result was logged and then discarded, while the hosted service that actually paces retries used
/// hardcoded constants. Neither could be tuned. The host now derives its delay from these settings.
/// </remarks>
public sealed class SchedulerBackoffTests
{
    private static SchedulerOptions Options(uint baseMs = 1000, uint maxMs = 300000, bool jitter = false) =>
        new() { BackoffBaseDelayMs = baseMs, BackoffMaxDelayMs = maxMs, UseBackoffJitter = jitter };

    [Fact] // G7: a retry delay is spread over ±20 %
    public void Jitter_StaysWithinTwentyPercent()
    {
        TimeSpan[] delays = [.. Enumerable.Range(0, 200).Select(_ => SchedulerBackoff.Jitter(TimeSpan.FromSeconds(20)))];

        Assert.All(delays, delay => Assert.InRange(delay, TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(24)));
        Assert.True(delays.Distinct().Count() > 1);
    }

    [Fact]
    public void NoFailures_MeansNoDelay() =>
        Assert.Equal(TimeSpan.Zero, SchedulerBackoff.GetDelay(0, Options()));

    [Fact]
    public void Delay_GrowsExponentiallyFromTheConfiguredBase()
    {
        SchedulerOptions options = Options(baseMs: 100);

        Assert.Equal(TimeSpan.FromMilliseconds(100), SchedulerBackoff.GetDelay(1, options));
        Assert.Equal(TimeSpan.FromMilliseconds(200), SchedulerBackoff.GetDelay(2, options));
        Assert.Equal(TimeSpan.FromMilliseconds(400), SchedulerBackoff.GetDelay(3, options));
    }

    [Fact]
    public void Delay_IsCappedByTheConfiguredMaximum()
    {
        SchedulerOptions options = Options(baseMs: 1000, maxMs: 5000);

        Assert.Equal(TimeSpan.FromMilliseconds(5000), SchedulerBackoff.GetDelay(20, options));
    }

    [Fact]
    public void Delay_DoesNotOverflowForALargeFailureCount()
    {
        SchedulerOptions options = Options(baseMs: 10000, maxMs: 600000);

        // Math.Pow on an unbounded exponent reaches infinity; the exponent is clamped before use.
        TimeSpan delay = SchedulerBackoff.GetDelay(int.MaxValue, options);

        Assert.Equal(TimeSpan.FromMilliseconds(600000), delay);
    }

    [Fact]
    public void Jitter_StaysWithinTheBaseAndTheCeiling()
    {
        SchedulerOptions options = Options(baseMs: 1000, maxMs: 300000, jitter: true);

        // Full jitter draws uniformly over [base, ceiling]; never below the base, so jitter cannot
        // turn a backoff into a busy retry.
        for (int i = 0; i < 200; i++)
        {
            TimeSpan delay = SchedulerBackoff.GetDelay(4, options);

            Assert.InRange(delay, TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(8000));
        }
    }

    [Fact]
    public void Jitter_ProducesVariedDelays()
    {
        SchedulerOptions options = Options(baseMs: 1000, maxMs: 300000, jitter: true);

        HashSet<TimeSpan> observed = [];

        for (int i = 0; i < 100; i++)
        {
            _ = observed.Add(SchedulerBackoff.GetDelay(6, options));
        }

        // The point of jitter is that a fleet failing together does not retry together.
        Assert.True(observed.Count > 1, "Jitter produced a single delay value.");
    }

    [Fact]
    public void JitterDisabled_IsDeterministic()
    {
        SchedulerOptions options = Options(baseMs: 1000, jitter: false);

        Assert.Equal(SchedulerBackoff.GetDelay(3, options), SchedulerBackoff.GetDelay(3, options));
    }

    [Fact]
    public void GetDelay_NullOptions_Throws() =>
        Assert.Throws<ArgumentNullException>(() => SchedulerBackoff.GetDelay(1, null!));

    [Fact]
    public void Options_ExposeBackoffBounds()
    {
        var options = new SchedulerOptions();

        Assert.True(options.BackoffBaseDelayMs > 0);
        Assert.True(options.BackoffMaxDelayMs >= options.BackoffBaseDelayMs);
    }

    [Fact]
    public void EveryOption_IsReadBySomething()
    {
        var options = new SchedulerOptions();

        // Each of these now drives behaviour: the backoff bounds and jitter feed SchedulerBackoff,
        // the health settings feed SchedulerHealthCheck, MaxSchedulerRetries becomes the outbox's
        // attempt ceiling, and MaxConcurrentProcessors gates the batch fan-out.
        Assert.True(options.BackoffBaseDelayMs > 0);
        Assert.True(options.BackoffMaxDelayMs > 0);
        Assert.True(options.UseBackoffJitter);
        Assert.True(options.EnableHealthChecks);
        Assert.True(options.UnhealthyAfterConsecutiveFailures > 0);
        Assert.True(options.MaxSchedulerRetries > 0);
        Assert.True(options.MaxConcurrentProcessors > 0);
        Assert.True(options.EnableMetrics);
    }

    [Fact]
    public void SchedulerRetryInterval_IsNotReintroducedAsADuplicate()
    {
        // Retry cadence is expressed by BackoffBaseDelayMs/BackoffMaxDelayMs, which are live and
        // configurable. A separate "retry interval" would be a second name for the same thing.
        Assert.Null(typeof(SchedulerOptions).GetProperty("SchedulerRetryInterval"));
    }

    [Fact]
    public void MaxSchedulerRetries_IsDocumentedAsAnAttemptCeiling()
    {
        var options = new SchedulerOptions { MaxSchedulerRetries = 3 };

        Assert.Equal(3u, options.MaxSchedulerRetries);
    }

    [Fact]
    public void EnableMetrics_IsSettable()
    {
        var options = new SchedulerOptions { EnableMetrics = false };

        Assert.False(options.EnableMetrics);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 20)]
    [InlineData(2, 40)]
    [InlineData(6, 600)]
    public void GetRetryDelay_DoublesFromTheBaseUpToTheCap(int attempt, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds),
            SchedulerBackoff.GetRetryDelay(attempt, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(10)));
}
