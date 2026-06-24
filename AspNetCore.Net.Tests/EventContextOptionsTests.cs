namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore;

public sealed class EventContextOptionsTests
{
    [Fact]
    public void DefaultCorrelationIdHeaderName_IsTraceParent()
    {
        var options = new EventContextOptions();

        Assert.Equal("traceparent", options.CorrelationIdHeaderName);
    }

    [Fact]
    public void DefaultCausationIdHeaderName_IsXCausationId()
    {
        var options = new EventContextOptions();

        Assert.Equal("X-Causation-Id", options.CausationIdHeaderName);
    }

    [Fact]
    public void CanSetCorrelationIdHeaderName()
    {
        var options = new EventContextOptions { CorrelationIdHeaderName = "X-Correlation-Id" };

        Assert.Equal("X-Correlation-Id", options.CorrelationIdHeaderName);
    }

    [Fact]
    public void CanSetCausationIdHeaderName()
    {
        var options = new EventContextOptions { CausationIdHeaderName = "X-Causation" };

        Assert.Equal("X-Causation", options.CausationIdHeaderName);
    }

    [Fact]
    public void OptionsAreEqual_WhenPropertiesMatch()
    {
        var options1 = new EventContextOptions { CorrelationIdHeaderName = "x", CausationIdHeaderName = "y" };
        var options2 = new EventContextOptions { CorrelationIdHeaderName = "x", CausationIdHeaderName = "y" };

        Assert.Equal(options1, options2);
    }

    [Fact]
    public void OptionsAreNotEqual_WhenPropertiesDiffer()
    {
        var options1 = new EventContextOptions { CorrelationIdHeaderName = "a" };
        var options2 = new EventContextOptions { CorrelationIdHeaderName = "b" };

        Assert.NotEqual(options1, options2);
    }
}
