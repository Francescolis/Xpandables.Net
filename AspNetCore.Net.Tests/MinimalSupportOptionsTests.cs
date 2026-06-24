namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

public sealed class MinimalSupportOptionsTests
{
    [Fact]
    public void DefaultEndpointPredicate_IsNull()
    {
        var options = new MinimalSupportOptions();

        Assert.Null(options.EndpointPredicate);
    }

    [Fact]
    public void DefaultConfigureEndpoint_IsNull()
    {
        var options = new MinimalSupportOptions();

        Assert.Null(options.ConfigureEndpoint);
    }

    [Fact]
    public void CanSetEndpointPredicate()
    {
        Func<RouteEndpoint, bool> predicate = _ => true;
        var options = new MinimalSupportOptions { EndpointPredicate = predicate };

        Assert.Same(predicate, options.EndpointPredicate);
    }

    [Fact]
    public void CanSetConfigureEndpoint()
    {
        Action<IEndpointConventionBuilder> configure = _ => { };
        var options = new MinimalSupportOptions { ConfigureEndpoint = configure };

        Assert.Same(configure, options.ConfigureEndpoint);
    }
}
