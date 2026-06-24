using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.AsyncPaged.Tests;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void WithXAsyncPagedSupport_Generic_ReturnsSameBuilder()
    {
        var builder = new FakeEndpointConventionBuilder();

		FakeEndpointConventionBuilder result = builder.WithXAsyncPagedSupport<FakeEndpointConventionBuilder, string>();

        Assert.Same(builder, result);
    }

    [Fact]
    public void WithXAsyncPagedSupport_Generic_AddsConvention()
    {
        var builder = new FakeEndpointConventionBuilder();

        builder.WithXAsyncPagedSupport<FakeEndpointConventionBuilder, string>();

        Assert.Single(builder.Conventions);
    }
}

file sealed class FakeEndpointConventionBuilder : IEndpointConventionBuilder
{
    public List<Action<EndpointBuilder>> Conventions { get; } = [];

    public void Add(Action<EndpointBuilder> convention) => Conventions.Add(convention);
}
