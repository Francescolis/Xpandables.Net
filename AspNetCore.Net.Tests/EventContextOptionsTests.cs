namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

public sealed class EventContextOptionsTests
{
    [Fact]
    public void DefaultCorrelationIdHeaderName_IsXCorrelationId()
    {
        var options = new EventContextOptions();

        Assert.Equal("X-Correlation-Id", options.CorrelationIdHeaderName);
    }

    [Theory] // defect: traceparent, the trace context, was the default correlation header
    [InlineData("traceparent")]
    [InlineData("TraceParent")]
    [InlineData(" ")]
    [InlineData(null)]
    public void CorrelationIdHeaderName_TraceParentOrBlank_IsRefused(string? name) =>
        Assert.ThrowsAny<ArgumentException>(() => new EventContextOptions { CorrelationIdHeaderName = name! });

    [Fact] // the options route (Configure) refuses it too, when the options are resolved
    public void ConfiguredTraceParent_IsRefusedWhenTheOptionsAreResolved()
    {
        ServiceProvider provider = new ServiceCollection()
            .Configure<EventContextOptions>(options => options.CorrelationIdHeaderName = "traceparent")
            .BuildServiceProvider();

        IOptions<EventContextOptions> options = provider.GetRequiredService<IOptions<EventContextOptions>>();

        Assert.Throws<ArgumentException>(() => options.Value);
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
