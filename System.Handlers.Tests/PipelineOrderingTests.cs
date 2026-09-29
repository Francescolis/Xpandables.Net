using System.Runtime.CompilerServices;
using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class PipelineOrderingTests
{
	[Fact]
	public async Task CachedResponse_IsNotServedToAnUnauthorizedCaller()
	{
		var principal = new SwitchablePrincipalAccessor { Principal = SwitchablePrincipalAccessor.Admin };
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton<IPipelinePrincipalAccessor>(principal);
		services.AddXExceptionBehavior<SecretQuery, string>();
		services.AddXCachingBehavior<SecretQuery, string>();
		services.AddXAuthorizationBehavior<SecretQuery, string>();
		services.AddXRequestHandler<SecretQuery, string, SecretQueryHandler>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		string first = await provider.GetRequiredService<IMediator>().SendAsync<SecretQuery, string>(new SecretQuery());
		principal.Principal = null;
		string? leaked = null;
		await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(async () =>
			leaked = await provider.GetRequiredService<IMediator>().SendAsync<SecretQuery, string>(new SecretQuery()));

		Assert.Equal("SECRET", first);
		Assert.Null(leaked);
	}

	[Fact]
	public async Task CustomOptions_WithoutBuiltInEntries_StillAuthorizeBeforeCaching()
	{
		var principal = new SwitchablePrincipalAccessor { Principal = SwitchablePrincipalAccessor.Admin };
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXHandlerOptions(new HandlerOptions { BehaviorOrders = [new() { PipelineName = "Unrelated", Order = 1 }] });
		services.AddSingleton<IPipelinePrincipalAccessor>(principal);
		services.AddXCachingBehavior<SecretQuery, string>();
		services.AddXAuthorizationBehavior<SecretQuery, string>();
		services.AddXRequestHandler<SecretQuery, string, SecretQueryHandler>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		string first = await provider.GetRequiredService<IMediator>().SendAsync<SecretQuery, string>(new SecretQuery());
		principal.Principal = null;

		Assert.Equal("SECRET", first);
		await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<SecretQuery, string>(new SecretQuery()));
	}

	[Fact]
	public async Task StreamBuiltIns_AreOrderedExceptionFirst()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton<IPipelinePrincipalAccessor>(new SwitchablePrincipalAccessor());
		services.AddXStreamAuthorizationBehavior<SecretStream, int>();
		services.AddXStreamExceptionBehavior<SecretStream, int>();
		services.AddXStreamRequestHandler<SecretStream, int, SecretStreamHandler>();
		services.AddScoped<IRequestHandlerException<SecretStream, int>, SecretStreamFallback>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		List<int> items = await provider.GetRequiredService<IMediator>()
			.CreateStreamAsync<SecretStream, int>(new SecretStream()).ToListAsync();

		Assert.Equal([-1], items);
	}

	[Fact]
	public async Task Order_ByBehaviorType_DoesNotCollideAcrossNamespaces()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXHandlerOptions(new HandlerOptions
		{
			BehaviorOrders = [new() { BehaviorType = typeof(NsA.Logging<,>), Order = 0 }]
		});
		services.AddXRequestHandler<OrderedQuery, string, OrderedQueryHandler>();
		services.AddXPipelineBehavior<OrderedQuery, string, NsB.Logging<OrderedQuery, string>>();
		services.AddXPipelineBehavior<OrderedQuery, string, NsA.Logging<OrderedQuery, string>>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		string result = await provider.GetRequiredService<IMediator>().SendAsync<OrderedQuery, string>(new OrderedQuery());

		// The outermost behavior appends last: NsA runs first, then NsB (unlisted, registration order).
		Assert.Equal("handler|B|A", result);
	}

	[Fact]
	public void HandlerOptions_CanSetOneOrderCollectionOnly()
	{
		var options = new HandlerOptions { BehaviorOrders = [new() { PipelineName = "X", Order = 1 }] };

		Assert.Single(options.BehaviorOrders);
		Assert.Empty(options.PreBehaviorOrders);
		Assert.Empty(options.PostBehaviorOrders);
	}
}

public sealed class SwitchablePrincipalAccessor : IPipelinePrincipalAccessor
{
	public static ClaimsPrincipal Admin { get; } =
		new(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")], "test"));

	public ClaimsPrincipal? Principal { get; set; }
}

public sealed record SecretQuery : IRequest<string>, IAuthorizedRequest, ICacheableRequest
{
	public IReadOnlyCollection<string> RequiredRoles => ["admin"];

	public string CacheKey => "secret";
}

public sealed class SecretQueryHandler : IRequestHandler<SecretQuery, string>
{
	public ValueTask<string> HandleAsync(SecretQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("SECRET");
}

public sealed record SecretStream : IStreamRequest<int>, IAuthorizedRequest;

public sealed class SecretStreamHandler : IStreamRequestHandler<SecretStream, int>
{
	public async IAsyncEnumerable<int> HandleAsync(SecretStream request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		await Task.Yield();
		yield return 42;
	}
}

public sealed class SecretStreamFallback : IRequestHandlerException<SecretStream, int>
{
	public ValueTask<int> HandleAsync(SecretStream request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(-1);
}

public sealed record OrderedQuery : IRequest<string>;

public sealed class OrderedQueryHandler : IRequestHandler<OrderedQuery, string>
{
	public ValueTask<string> HandleAsync(OrderedQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("handler");
}
