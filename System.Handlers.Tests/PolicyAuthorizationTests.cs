using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// <see cref="IAuthorizedRequest.PolicyName"/> is evaluated by the registered
/// <see cref="IPipelinePolicyEvaluator"/>, and a request that declares a policy is refused when no
/// evaluator is registered — it used to run for any authenticated caller.
/// </summary>
public sealed class PolicyAuthorizationTests
{
	private static readonly ClaimsPrincipal s_user = new(new ClaimsIdentity("test"));

	[Fact]
	public async Task Request_PolicyDenied_IsRefused()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: false));

		await Assert.ThrowsAsync<ForbiddenAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<PolicyGuardedRequest, string>(new PolicyGuardedRequest()));
	}

	[Fact]
	public async Task Request_PolicyGranted_Runs()
	{
		FixedPolicyEvaluator evaluator = new(allow: true);
		using ServiceProvider provider = BuildProvider(evaluator);

		string result = await provider.GetRequiredService<IMediator>()
			.SendAsync<PolicyGuardedRequest, string>(new PolicyGuardedRequest());

		Assert.Equal("ran", result);
		(ClaimsPrincipal principal, string policy, object request) = Assert.Single(evaluator.Calls);
		Assert.Same(s_user, principal);
		Assert.Equal("Admins", policy);
		Assert.IsType<PolicyGuardedRequest>(request);
	}

	[Fact]
	public async Task Request_PolicyWithoutEvaluator_IsRefused()
	{
		using ServiceProvider provider = BuildProvider(evaluator: null);

		ForbiddenAccessException exception = await Assert.ThrowsAsync<ForbiddenAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<PolicyGuardedRequest, string>(new PolicyGuardedRequest()));

		Assert.Contains(nameof(IPipelinePolicyEvaluator), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task VoidRequest_PolicyDenied_IsRefused()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: false));

		await Assert.ThrowsAsync<ForbiddenAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync(new PolicyGuardedVoidRequest()));
	}

	[Fact]
	public async Task VoidRequest_PolicyGranted_Runs()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: true));

		await provider.GetRequiredService<IMediator>().SendAsync(new PolicyGuardedVoidRequest());
	}

	[Fact]
	public async Task Stream_PolicyDenied_IsRefusedBeforeTheHandlerRuns()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: false));
		PolicyGuardedStreamHandler.Invoked = false;

		await Assert.ThrowsAsync<ForbiddenAccessException>(async () =>
		{
			await foreach (int _ in provider.GetRequiredService<IMediator>()
				.CreateStreamAsync<PolicyGuardedStreamRequest, int>(new PolicyGuardedStreamRequest()))
			{
			}
		});

		Assert.False(PolicyGuardedStreamHandler.Invoked);
	}

	[Fact]
	public async Task Stream_PolicyGranted_Runs()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: true));

		List<int> items = [];
		await foreach (int item in provider.GetRequiredService<IMediator>()
			.CreateStreamAsync<PolicyGuardedStreamRequest, int>(new PolicyGuardedStreamRequest()))
		{
			items.Add(item);
		}

		Assert.Equal([1, 2], items);
	}

	[Fact]
	public async Task Paged_PolicyDenied_IsRefused()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: false));

		await Assert.ThrowsAsync<ForbiddenAccessException>(async () =>
		{
			await foreach (int _ in provider.GetRequiredService<IMediator>()
				.CreateStreamPagedAsync<PolicyGuardedPagedRequest, int>(new PolicyGuardedPagedRequest()))
			{
			}
		});
	}

	[Fact]
	public async Task Paged_PolicyDenied_RefusesThePaginationToo()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: false));

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<PolicyGuardedPagedRequest, int>(new PolicyGuardedPagedRequest());

		await Assert.ThrowsAsync<ForbiddenAccessException>(() => paged.GetPaginationAsync());
	}

	[Fact]
	public async Task Paged_PolicyGranted_Runs()
	{
		using ServiceProvider provider = BuildProvider(new FixedPolicyEvaluator(allow: true));

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<PolicyGuardedPagedRequest, int>(new PolicyGuardedPagedRequest());

		List<int> items = [];
		await foreach (int item in paged)
		{
			items.Add(item);
		}

		Assert.Equal([1, 2], items);
		Assert.Equal(2, (await paged.GetPaginationAsync()).TotalCount);
	}

	[Fact]
	public async Task Request_Unauthenticated_IsRefusedBeforeThePolicyIsEvaluated()
	{
		FixedPolicyEvaluator evaluator = new(allow: true);
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXAuthorizationBehavior();
		services.AddXRequestHandler<PolicyGuardedRequest, string, PolicyGuardedRequestHandler>();
		services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity())));
		services.AddSingleton<IPipelinePolicyEvaluator>(evaluator);
		using ServiceProvider provider = services.BuildServiceProvider();

		await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<PolicyGuardedRequest, string>(new PolicyGuardedRequest()));

		Assert.Empty(evaluator.Calls);
	}

	private static ServiceProvider BuildProvider(IPipelinePolicyEvaluator? evaluator)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXAuthorizationBehavior();
		services.AddXRequestHandler<PolicyGuardedRequest, string, PolicyGuardedRequestHandler>();
		services.AddXRequestHandler<PolicyGuardedVoidRequest, PolicyGuardedVoidRequestHandler>();
		services.AddXStreamRequestHandler<PolicyGuardedStreamRequest, int, PolicyGuardedStreamHandler>();
		services.AddXStreamPagedRequestHandler<PolicyGuardedPagedRequest, int, PolicyGuardedPagedHandler>();
		services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(s_user));

		if (evaluator is not null)
		{
			services.AddSingleton(evaluator);
		}

		return services.BuildServiceProvider();
	}
}

public sealed class FixedPolicyEvaluator(bool allow) : IPipelinePolicyEvaluator
{
	private readonly List<(ClaimsPrincipal, string, object)> _calls = [];

	public IReadOnlyList<(ClaimsPrincipal Principal, string Policy, object Request)> Calls
	{
		get
		{
			lock (_calls)
			{
				return [.. _calls];
			}
		}
	}

	public ValueTask<bool> AuthorizeAsync(
		ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken = default)
	{
		lock (_calls)
		{
			_calls.Add((principal, policyName, request));
		}

		return ValueTask.FromResult(allow);
	}
}

public sealed record PolicyGuardedRequest : IRequest<string>, IAuthorizedRequest
{
	public string? PolicyName => "Admins";
}

public sealed class PolicyGuardedRequestHandler : IRequestHandler<PolicyGuardedRequest, string>
{
	public ValueTask<string> HandleAsync(PolicyGuardedRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("ran");
}

public sealed record PolicyGuardedVoidRequest : IRequest, IAuthorizedRequest
{
	public string? PolicyName => "Admins";
}

public sealed class PolicyGuardedVoidRequestHandler : IRequestHandler<PolicyGuardedVoidRequest>
{
	public ValueTask HandleAsync(PolicyGuardedVoidRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.CompletedTask;
}

public sealed record PolicyGuardedStreamRequest : IStreamRequest<int>, IAuthorizedRequest
{
	public string? PolicyName => "Admins";
}

public sealed class PolicyGuardedStreamHandler : IStreamRequestHandler<PolicyGuardedStreamRequest, int>
{
	public static bool Invoked;

	public IAsyncEnumerable<int> HandleAsync(PolicyGuardedStreamRequest request, CancellationToken cancellationToken = default)
	{
		Invoked = true;
		return new[] { 1, 2 }.ToAsyncEnumerable();
	}
}

public sealed record PolicyGuardedPagedRequest : IStreamPagedRequest<int>, IAuthorizedRequest
{
	public string? PolicyName => "Admins";
}

public sealed class PolicyGuardedPagedHandler : IStreamPagedRequestHandler<PolicyGuardedPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(PolicyGuardedPagedRequest request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(
			new[] { 1, 2 }.ToAsyncEnumerable(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(2)));
}
