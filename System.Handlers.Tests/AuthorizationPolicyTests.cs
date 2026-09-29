using System.Security.Authentication;
using System.Security.Claims;

namespace System.Handlers.Tests;

public sealed class AuthorizationPolicyTests
{
	private static readonly ClaimsPrincipal Admin =
		new(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")], "test"));

	private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

	[Fact]
	public async Task Unauthenticated_ThrowsAuthenticationException_ForEveryShape()
	{
		var accessor = new FakePrincipalAccessor(Anonymous);

		await Assert.ThrowsAsync<AuthenticationException>(() =>
			new AuthorizationBehavior<VoidPolicyCommand>(accessor).HandleAsync(new VoidPolicyCommand(null), () => ValueTask.CompletedTask).AsTask());
		await Assert.ThrowsAsync<AuthenticationException>(() =>
			new AuthorizationBehavior<PolicyQuery, string>(accessor).HandleAsync(new PolicyQuery(null), () => ValueTask.FromResult("ok")).AsTask());
		await Assert.ThrowsAsync<AuthenticationException>(() =>
			new StreamAuthorizationBehavior<PolicyStream, int>(accessor).HandleAsync(new PolicyStream(null), Items).ToListAsync().AsTask());
		await Assert.ThrowsAsync<AuthenticationException>(() =>
			new PagedAuthorizationBehavior<PolicyPaged, int>(accessor).HandleAsync(new PolicyPaged(null), PagedItems).ToListAsync().AsTask());
	}

	[Fact]
	public async Task PolicyWithoutEvaluator_IsDenied_ForEveryShape()
	{
		var accessor = new FakePrincipalAccessor(Admin);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new AuthorizationBehavior<VoidPolicyCommand>(accessor).HandleAsync(new VoidPolicyCommand("P"), () => ValueTask.CompletedTask).AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new AuthorizationBehavior<PolicyQuery, string>(accessor).HandleAsync(new PolicyQuery("P"), () => ValueTask.FromResult("ok")).AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new StreamAuthorizationBehavior<PolicyStream, int>(accessor).HandleAsync(new PolicyStream("P"), Items).ToListAsync().AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new PagedAuthorizationBehavior<PolicyPaged, int>(accessor).HandleAsync(new PolicyPaged("P"), PagedItems).ToListAsync().AsTask());
	}

	[Fact]
	public async Task PolicyEvaluatorFalse_IsDenied_ForEveryShape()
	{
		var accessor = new FakePrincipalAccessor(Admin);
		var evaluator = new FakePolicyEvaluator(result: false);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new AuthorizationBehavior<VoidPolicyCommand>(accessor, evaluator).HandleAsync(new VoidPolicyCommand("P"), () => ValueTask.CompletedTask).AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new AuthorizationBehavior<PolicyQuery, string>(accessor, evaluator).HandleAsync(new PolicyQuery("P"), () => ValueTask.FromResult("ok")).AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new StreamAuthorizationBehavior<PolicyStream, int>(accessor, evaluator).HandleAsync(new PolicyStream("P"), Items).ToListAsync().AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new PagedAuthorizationBehavior<PolicyPaged, int>(accessor, evaluator).HandleAsync(new PolicyPaged("P"), PagedItems).ToListAsync().AsTask());
	}

	[Fact]
	public async Task PolicyEvaluatorTrue_Passes_ForEveryShape()
	{
		var accessor = new FakePrincipalAccessor(Admin);
		var evaluator = new FakePolicyEvaluator(result: true);
		bool ran = false;

		await new AuthorizationBehavior<VoidPolicyCommand>(accessor, evaluator)
			.HandleAsync(new VoidPolicyCommand("P"), () => { ran = true; return ValueTask.CompletedTask; });
		string response = await new AuthorizationBehavior<PolicyQuery, string>(accessor, evaluator)
			.HandleAsync(new PolicyQuery("P"), () => ValueTask.FromResult("ok"));
		List<int> stream = await new StreamAuthorizationBehavior<PolicyStream, int>(accessor, evaluator)
			.HandleAsync(new PolicyStream("P"), Items).ToListAsync();
		IAsyncPagedEnumerable<int> paged = new PagedAuthorizationBehavior<PolicyPaged, int>(accessor, evaluator)
			.HandleAsync(new PolicyPaged("P"), PagedItems);

		Assert.True(ran);
		Assert.Equal("ok", response);
		Assert.Equal([1, 2], stream);
		Assert.Equal(2, (await paged.GetPaginationAsync()).TotalCount);
		Assert.Equal([1, 2], await paged.ToListAsync());
	}

	[Fact]
	public async Task PagedPolicyDenied_IsEvaluatedAgainOnTheNextUse()
	{
		var evaluator = new FakePolicyEvaluator(result: false);
		IAsyncPagedEnumerable<int> paged = new PagedAuthorizationBehavior<PolicyPaged, int>(new FakePrincipalAccessor(Admin), evaluator)
			.HandleAsync(new PolicyPaged("P"), PagedItems);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => paged.GetPaginationAsync());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => paged.ToListAsync().AsTask());

		Assert.Equal(2, evaluator.Calls);
	}

	[Fact]
	public async Task PagedPolicy_CancellingTheEnumeration_CancelsARunningEvaluation()
	{
		var evaluator = new BlockingPolicyEvaluator();
		IAsyncPagedEnumerable<int> paged = new PagedAuthorizationBehavior<PolicyPaged, int>(new FakePrincipalAccessor(Admin), evaluator)
			.HandleAsync(new PolicyPaged("P"), PagedItems);
		using var cancellation = new CancellationTokenSource();

		Task<Pagination> pagination = Task.Run(() => paged.GetPaginationAsync(cancellation.Token));
		await evaluator.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await cancellation.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pagination.WaitAsync(TimeSpan.FromSeconds(5)));
	}

	[Fact]
	public async Task EvaluatorReceivesPrincipalPolicyAndRequest()
	{
		var evaluator = new FakePolicyEvaluator(result: true);
		var request = new PolicyQuery("CanRead");

		_ = await new AuthorizationBehavior<PolicyQuery, string>(new FakePrincipalAccessor(Admin), evaluator)
			.HandleAsync(request, () => ValueTask.FromResult("ok"));

		Assert.Same(Admin, evaluator.Principal);
		Assert.Equal("CanRead", evaluator.PolicyName);
		Assert.Same(request, evaluator.Request);
	}

	[Fact]
	public async Task MissingRole_IsCheckedBeforeThePolicy()
	{
		var evaluator = new FakePolicyEvaluator(result: true);
		var viewer = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "viewer")], "test"));

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			new AuthorizationBehavior<PolicyQuery, string>(new FakePrincipalAccessor(viewer), evaluator)
				.HandleAsync(new PolicyQuery("P") { Roles = ["admin"] }, () => ValueTask.FromResult("ok")).AsTask());
		Assert.Null(evaluator.PolicyName);
	}

	[Fact]
	public async Task Guard_WithoutPolicy_AllocatesOnlyWhatClaimsPrincipalDoes()
	{
		var behavior = new AuthorizationBehavior<PolicyQuery, string>(new FakePrincipalAccessor(Admin));
		var request = new PolicyQuery(null) { Roles = PolicyQuery.AdminRole };
		RequestHandler<string> next = () => ValueTask.FromResult("ok");
		_ = await behavior.HandleAsync(request, next);

		long before = GC.GetAllocatedBytesForCurrentThread();
		ValueTask<string> pending = behavior.HandleAsync(request, next);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		// ClaimsPrincipal.Identity and IsInRole enumerate through interfaces: that is the whole cost of the check.
		before = GC.GetAllocatedBytesForCurrentThread();
		_ = Admin.Identity;
		_ = Admin.IsInRole("admin");
		long claimsPrincipal = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.True(pending.IsCompletedSuccessfully);
		Assert.Equal(claimsPrincipal, allocated);
	}

	private static async IAsyncEnumerable<int> Items()
	{
		await Task.Yield();
		yield return 1;
		yield return 2;
	}

	private static IAsyncPagedEnumerable<int> PagedItems() =>
		AsyncPagedEnumerable.Create(Items(), _ => ValueTask.FromResult(Pagination.FromTotalCount(2)));
}

public sealed record VoidPolicyCommand(string? Policy) : IRequest, IAuthorizedRequest
{
	public string? PolicyName => Policy;
}

public sealed record PolicyQuery(string? Policy) : IRequest<string>, IAuthorizedRequest
{
	public static readonly string[] AdminRole = ["admin"];

	public IReadOnlyCollection<string> Roles { get; init; } = [];

	public string? PolicyName => Policy;

	public IReadOnlyCollection<string> RequiredRoles => Roles;
}

public sealed record PolicyStream(string? Policy) : IStreamRequest<int>, IAuthorizedRequest
{
	public string? PolicyName => Policy;
}

public sealed record PolicyPaged(string? Policy) : IStreamPagedRequest<int>, IAuthorizedRequest
{
	public string? PolicyName => Policy;
}

/// <summary>Signals that it started, then waits until its token is cancelled.</summary>
public sealed class BlockingPolicyEvaluator : IPipelinePolicyEvaluator
{
	public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public async ValueTask<bool> EvaluateAsync(ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken)
	{
		Started.TrySetResult();
		await Task.Delay(Timeout.Infinite, cancellationToken);
		return true;
	}
}

public sealed class FakePolicyEvaluator(bool result) : IPipelinePolicyEvaluator
{
	public ClaimsPrincipal? Principal { get; private set; }

	public string? PolicyName { get; private set; }

	public object? Request { get; private set; }

	public int Calls { get; private set; }

	public ValueTask<bool> EvaluateAsync(ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken)
	{
		Calls++;
		Principal = principal;
		PolicyName = policyName;
		Request = request;
		return ValueTask.FromResult(result);
	}
}
