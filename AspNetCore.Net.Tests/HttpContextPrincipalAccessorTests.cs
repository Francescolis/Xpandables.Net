namespace AspNetCore.Net.Tests;

using System.Handlers;
using System.Security.Claims;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

public sealed class HttpContextPrincipalAccessorTests
{
	[Fact]
	public void Principal_IsTheUserOfTheCurrentRequest()
	{
		ClaimsPrincipal user = new(new ClaimsIdentity("test"));
		HttpContextAccessor httpContextAccessor = new() { HttpContext = new DefaultHttpContext { User = user } };

		HttpContextPrincipalAccessor accessor = new(httpContextAccessor);

		Assert.Same(user, accessor.Principal);
	}

	[Fact]
	public void Principal_OutsideARequest_IsNull()
	{
		HttpContextPrincipalAccessor accessor = new(new HttpContextAccessor());

		Assert.Null(accessor.Principal);
	}

	[Fact]
	public void AddXHttpContextPrincipalAccessor_RegistersTheAccessorAndKeepsAnEarlierOne()
	{
		ServiceCollection services = new();
		services.AddXHttpContextPrincipalAccessor();
		using (ServiceProvider provider = services.BuildServiceProvider())
		{
			Assert.IsType<HttpContextPrincipalAccessor>(provider.GetRequiredService<IPipelinePrincipalAccessor>());
		}

		ServiceCollection custom = new();
		custom.AddSingleton<IPipelinePrincipalAccessor, NoUserAccessor>();
		custom.AddXHttpContextPrincipalAccessor();
		Assert.Single(custom, d => d.ServiceType == typeof(IPipelinePrincipalAccessor));
	}

	private sealed class NoUserAccessor : IPipelinePrincipalAccessor
	{
		public ClaimsPrincipal? Principal => null;
	}
}
