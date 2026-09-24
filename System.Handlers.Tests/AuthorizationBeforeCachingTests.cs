using System.Security.Claims;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// A cached response must never reach a caller the authorization behavior would have refused.
/// </summary>
/// <remarks>
/// The default order used to place the caching behavior outside the authorization behavior. A cache
/// hit returns without calling the rest of the pipeline, so once an authorized caller had filled the
/// cache, any later caller — anonymous or lacking the required role — received that response without
/// being checked.
/// </remarks>
public sealed class AuthorizationBeforeCachingTests
{
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task CachedResponse_IsNotServedToAnAnonymousCaller(bool authorizationRegisteredFirst)
	{
		SwitchablePrincipalAccessor accessor = new();
		using ServiceProvider provider = BuildProvider(accessor, authorizationRegisteredFirst);

		accessor.Principal = new ClaimsPrincipal(
			new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test"));
		string first = await SendAsync(provider);
		Assert.Equal("secret", first);

		accessor.Principal = new ClaimsPrincipal(new ClaimsIdentity());

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SendAsync(provider));
	}

	[Fact]
	public async Task CachedResponse_IsNotServedToACallerWithoutTheRequiredRole()
	{
		SwitchablePrincipalAccessor accessor = new();
		using ServiceProvider provider = BuildProvider(accessor, authorizationRegisteredFirst: false);

		accessor.Principal = new ClaimsPrincipal(
			new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test"));
		Assert.Equal("secret", await SendAsync(provider));

		accessor.Principal = new ClaimsPrincipal(new ClaimsIdentity("test"));

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SendAsync(provider));
	}

	[Fact]
	public async Task AuthorizedCaller_StillGetsTheCachedResponse()
	{
		SwitchablePrincipalAccessor accessor = new()
		{
			Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test"))
		};
		using ServiceProvider provider = BuildProvider(accessor, authorizationRegisteredFirst: false);
		SecretHandler.CallCount = 0;

		Assert.Equal("secret", await SendAsync(provider));
		Assert.Equal("secret", await SendAsync(provider));

		Assert.Equal(1, SecretHandler.CallCount);
	}

	private static async Task<string> SendAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		return await mediator.SendAsync<SecretRequest, string>(new SecretRequest());
	}

	private static ServiceProvider BuildProvider(
		SwitchablePrincipalAccessor accessor, bool authorizationRegisteredFirst)
	{
		var services = new ServiceCollection();

		services.AddXMediator();
		services.AddXRequestHandler<SecretRequest, string, SecretHandler>();

		if (authorizationRegisteredFirst)
		{
			services.AddXAuthorizationBehavior();
			services.AddXCachingBehavior();
		}
		else
		{
			services.AddXCachingBehavior();
			services.AddXAuthorizationBehavior();
		}

		services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
		services.AddSingleton<IPipelinePrincipalAccessor>(accessor);

		return services.BuildServiceProvider();
	}

	private sealed class SwitchablePrincipalAccessor : IPipelinePrincipalAccessor
	{
		public ClaimsPrincipal? Principal { get; set; }
	}
}

public sealed record SecretRequest : IRequest<string>, IAuthorizedRequest, ICacheableRequest
{
	public IReadOnlyCollection<string> RequiredRoles => ["Admin"];

	public string CacheKey => "secret-request";
}

public sealed class SecretHandler : IRequestHandler<SecretRequest, string>
{
	public static int CallCount;

	public ValueTask<string> HandleAsync(SecretRequest request, CancellationToken cancellationToken = default)
	{
		Interlocked.Increment(ref CallCount);
		return ValueTask.FromResult("secret");
	}
}
