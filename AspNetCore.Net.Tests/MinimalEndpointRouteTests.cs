namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public sealed class MinimalEndpointRouteTests
{
    [Fact]
    public void AddRoutes_IsAbstract_AndThrowsNotImplementedException()
    {
        var sut = new TestMinimalEndpointRoute();

		NotImplementedException exception = Assert.Throws<NotImplementedException>(() =>
            sut.AddRoutes(null!));
        Assert.Contains("AddRoutes", exception.Message);
    }

    [Fact]
    public void AddServices_DoesNothing_ByDefault()
    {
        var sut = new TestMinimalEndpointRoute();
        var services = new ServiceCollection();

        sut.AddServices(services);

        Assert.Empty(services);
    }

    [Fact]
    public void AddServices_WithConfiguration_CallsAddServices()
    {
        var sut = new TestMinimalEndpointRoute();
        var services = new ServiceCollection();
		IConfigurationRoot configuration = new ConfigurationBuilder().Build();
        bool addServicesCalled = false;

        sut.AddServicesCallback = () => addServicesCalled = true;
        sut.AddServices(services, configuration);

        Assert.True(addServicesCalled);
    }

    [Fact]
    public void UseServices_DoesNothing_ByDefault()
    {
        var sut = new TestMinimalEndpointRoute();

        sut.UseServices(null!);
    }

    [Fact]
    public void ImplementsIMinimalEndpointRoute()
    {
        var sut = new TestMinimalEndpointRoute();

        Assert.IsAssignableFrom<IMinimalEndpointRoute>(sut);
    }

    private sealed class TestMinimalEndpointRoute : MinimalEndpointRoute
    {
        public Action? AddServicesCallback { get; set; }

        public override void AddRoutes(IEndpointRouteBuilder app) =>
            throw new NotImplementedException("AddRoutes");

        public override void AddServices(IServiceCollection services) =>
            AddServicesCallback?.Invoke();
    }
}
