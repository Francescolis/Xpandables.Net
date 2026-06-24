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
        Assert.False(options.EnableLogging);
        Assert.Equal(RestLogLevel.Information, options.LogLevel);
        Assert.False(options.LogRequestBody);
        Assert.False(options.LogResponseBody);
    }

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
            EnableLogging = true,
            LogLevel = RestLogLevel.Debug,
            LogRequestBody = true,
            LogResponseBody = true
        };

        Assert.Equal(TimeSpan.FromSeconds(60), options.Timeout);
        Assert.Same(retry, options.Retry);
        Assert.Same(circuitBreaker, options.CircuitBreaker);
        Assert.True(options.EnableLogging);
        Assert.Equal(RestLogLevel.Debug, options.LogLevel);
        Assert.True(options.LogRequestBody);
        Assert.True(options.LogResponseBody);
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

    [Fact]
    public void RestLogLevel_ShouldHaveAllValues()
    {
        Assert.Equal(0, (int)RestLogLevel.Trace);
        Assert.Equal(1, (int)RestLogLevel.Debug);
        Assert.Equal(2, (int)RestLogLevel.Information);
        Assert.Equal(3, (int)RestLogLevel.Warning);
        Assert.Equal(4, (int)RestLogLevel.Error);
        Assert.Equal(5, (int)RestLogLevel.Critical);
        Assert.Equal(6, (int)RestLogLevel.None);
    }
}
