namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Routing;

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
    public void ImplementsIMinimalEndpointRoute()
    {
        var sut = new TestMinimalEndpointRoute();

        Assert.IsAssignableFrom<IMinimalEndpointRoute>(sut);
    }

    private sealed class TestMinimalEndpointRoute : MinimalEndpointRoute
    {
        public override void AddRoutes(IEndpointRouteBuilder app) =>
            throw new NotImplementedException("AddRoutes");
    }
}
