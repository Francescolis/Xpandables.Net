namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Routing;

public sealed class MinimalEndpointRouteTests
{
	[Fact]
	public void MinimalEndpointRoute_IsAnAbstractRoute()
	{
		Assert.True(typeof(MinimalEndpointRoute).IsAbstract);
		Assert.True(typeof(MinimalEndpointRoute).GetMethod(nameof(MinimalEndpointRoute.AddRoutes))!.IsAbstract);
		Assert.True(typeof(IMinimalEndpointRoute).IsAssignableFrom(typeof(MinimalEndpointRoute)));
	}
}
