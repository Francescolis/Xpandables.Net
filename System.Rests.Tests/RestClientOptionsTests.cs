using Microsoft.Extensions.Logging;

using System.Rests;

namespace System.Rests.Tests;

public sealed class RestClientOptionsTests
{
    [Fact]
    public void RestClientOptions_Defaults_ShouldBeCorrect()
    {
        var options = new RestClientOptions();
        Assert.Equal(TimeSpan.FromSeconds(30), options.Timeout);
        Assert.Null(options.Retry);
        Assert.Null(options.CircuitBreaker);
        Assert.Null(options.PerAttemptTimeout);

        // Logging is on unless turned off.
        Assert.True(options.Logging.EnableLogging);
        Assert.Equal(LogLevel.Information, options.Logging.LogLevel);

        // Bodies and queries stay out by default: they routinely carry credentials or personal data, and logging
        // bodies buffers content that would otherwise stream.
        Assert.False(options.Logging.LogRequestBody);
        Assert.False(options.Logging.LogResponseBody);
        Assert.Equal(4096, options.Logging.MaxLoggedBodyLength);
        Assert.False(options.Logging.LogQueryString);
    }

    [Fact]
    public void LoggingOptions_AreSettable()
    {
        var options = new RestClientOptions
        {
            Logging =
            {
                LogLevel = LogLevel.Debug,
                LogRequestBody = true,
                LogResponseBody = true,
                MaxLoggedBodyLength = 128,
                LogQueryString = true
            }
        };

        Assert.Equal(LogLevel.Debug, options.Logging.LogLevel);
        Assert.True(options.Logging.LogRequestBody);
        Assert.True(options.Logging.LogResponseBody);
        Assert.Equal(128, options.Logging.MaxLoggedBodyLength);
        Assert.True(options.Logging.LogQueryString);
    }

    [Fact]
    public void AttemptTimeout_WithoutRetry_IsTheWholeBudget()
    {
        var options = new RestClientOptions { Timeout = TimeSpan.FromSeconds(30) };

        Assert.Equal(TimeSpan.FromSeconds(30), options.AttemptTimeout);
    }

    [Fact]
    public void AttemptTimeout_WithRetry_DividesTheBudgetAcrossAttempts()
    {
        var options = new RestClientOptions
        {
            Timeout = TimeSpan.FromSeconds(30),
            Retry = new RestRetryOptions { MaxRetryAttempts = 2 }
        };

        // Three attempts share the budget, so no single attempt can consume it and strand the retries.
        Assert.Equal(TimeSpan.FromSeconds(10), options.AttemptTimeout);
    }

    [Fact]
    public void AttemptTimeout_ExplicitValue_Wins()
    {
        var options = new RestClientOptions
        {
            Timeout = TimeSpan.FromSeconds(30),
            PerAttemptTimeout = TimeSpan.FromSeconds(4),
            Retry = new RestRetryOptions { MaxRetryAttempts = 2 }
        };

        Assert.Equal(TimeSpan.FromSeconds(4), options.AttemptTimeout);
    }

    [Fact]
    public void AttemptTimeout_NeverDropsBelowOneSecond()
    {
        var options = new RestClientOptions
        {
            Timeout = TimeSpan.FromSeconds(2),
            Retry = new RestRetryOptions { MaxRetryAttempts = 50 }
        };

        Assert.Equal(TimeSpan.FromSeconds(1), options.AttemptTimeout);
    }

    [Fact]
    public void Timeout_Infinite_IsAccepted()
    {
        var options = new RestClientOptions { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

        Assert.Equal(System.Threading.Timeout.InfiniteTimeSpan, options.Timeout);
        Assert.Equal(System.Threading.Timeout.InfiniteTimeSpan, options.AttemptTimeout);
    }

    [Fact]
    public void Timeout_Infinite_WithAnExplicitAttemptTimeout_KeepsIt()
    {
        var options = new RestClientOptions
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
            PerAttemptTimeout = TimeSpan.FromMinutes(2),
            Retry = new RestRetryOptions()
        };

        Assert.Equal(TimeSpan.FromMinutes(2), options.AttemptTimeout);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Timeout_ZeroOrNegative_Throws(int seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { Timeout = TimeSpan.FromSeconds(seconds) });

    [Fact]
    public void RestClientOptions_ShouldBeSettable()
    {
        var retry = new RestRetryOptions();
        var circuitBreaker = new RestCircuitBreakerOptions();
        var options = new RestClientOptions
        {
            Timeout = TimeSpan.FromSeconds(60),
            Retry = retry,
            CircuitBreaker = circuitBreaker,
            Logging = { EnableLogging = false }
        };

        Assert.Equal(TimeSpan.FromSeconds(60), options.Timeout);
        Assert.Same(retry, options.Retry);
        Assert.Same(circuitBreaker, options.CircuitBreaker);
        Assert.False(options.Logging.EnableLogging);
    }

    [Fact]
    public void RestRetryOptions_Defaults_ShouldBeCorrect()
    {
        var retry = new RestRetryOptions();
        Assert.Equal(3, retry.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromSeconds(1), retry.Delay);
        Assert.Equal(TimeSpan.FromSeconds(30), retry.MaxDelay);
        Assert.True(retry.UseExponentialBackoff);
        Assert.Equal(0.2, retry.JitterFactor);
    }

    [Fact]
    public void RestRetryOptions_ShouldBeSettable()
    {
        var retry = new RestRetryOptions
        {
            MaxRetryAttempts = 5,
            Delay = TimeSpan.FromSeconds(2),
            MaxDelay = TimeSpan.FromSeconds(60),
            UseExponentialBackoff = false,
            JitterFactor = 0.5,
        };

        Assert.Equal(5, retry.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromSeconds(2), retry.Delay);
        Assert.Equal(TimeSpan.FromSeconds(60), retry.MaxDelay);
        Assert.False(retry.UseExponentialBackoff);
        Assert.Equal(0.5, retry.JitterFactor);
    }

    [Fact]
    public void RestRetryOptions_RetryableStatusCodes_ShouldContainDefault()
    {
        var retry = new RestRetryOptions();
        Assert.Contains(408, retry.RetryableStatusCodes);
        Assert.Contains(429, retry.RetryableStatusCodes);
        Assert.Contains(500, retry.RetryableStatusCodes);
        Assert.Contains(502, retry.RetryableStatusCodes);
        Assert.Contains(503, retry.RetryableStatusCodes);
        Assert.Contains(504, retry.RetryableStatusCodes);
        Assert.Equal(6, retry.RetryableStatusCodes.Length);
    }

    [Fact]
    public void RestRetryOptions_RetryableStatusCodes_ShouldBeSettable()
    {
        var retry = new RestRetryOptions
        {
            RetryableStatusCodes = [429, 503]
        };
        Assert.Equal(2, retry.RetryableStatusCodes.Length);
        Assert.Contains(429, retry.RetryableStatusCodes);
        Assert.Contains(503, retry.RetryableStatusCodes);
    }

    [Fact]
    public void RestCircuitBreakerOptions_Defaults_ShouldBeCorrect()
    {
        var cb = new RestCircuitBreakerOptions();
        Assert.Equal(0.1, cb.FailureRatio);
        Assert.Equal(TimeSpan.FromSeconds(30), cb.BreakDuration);
        Assert.Equal(TimeSpan.FromSeconds(30), cb.SamplingDuration);
        Assert.Equal(10, cb.MinimumThroughput);
    }

    [Fact]
    public void RestCircuitBreakerOptions_ShouldBeSettable()
    {
        var cb = new RestCircuitBreakerOptions
        {
            FailureRatio = 0.5,
            BreakDuration = TimeSpan.FromSeconds(60),
            SamplingDuration = TimeSpan.FromSeconds(15),
            MinimumThroughput = 5
        };

        Assert.Equal(0.5, cb.FailureRatio);
        Assert.Equal(TimeSpan.FromSeconds(60), cb.BreakDuration);
        Assert.Equal(TimeSpan.FromSeconds(15), cb.SamplingDuration);
        Assert.Equal(5, cb.MinimumThroughput);
    }
}
