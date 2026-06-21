using System.Security.Claims;

namespace System.Handlers.UnitTests;

public sealed class AuthorizationBehaviorTests
{
	[Fact]
	public async Task HandleAsync_WhenPrincipalIsNull_ThrowsUnauthorizedAccessException()
	{
		var accessor = new FakePrincipalAccessor(null);
		var behavior = new AuthorizationBehavior<AuthTestRequest, string>(accessor);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			behavior.HandleAsync(new AuthTestRequest(), () => ValueTask.FromResult("ok")).AsTask());
	}

	[Fact]
	public async Task HandleAsync_WhenPrincipalNotAuthenticated_ThrowsUnauthorizedAccessException()
	{
		var identity = new ClaimsIdentity();
		var principal = new ClaimsPrincipal(identity);
		var accessor = new FakePrincipalAccessor(principal);
		var behavior = new AuthorizationBehavior<AuthTestRequest, string>(accessor);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			behavior.HandleAsync(new AuthTestRequest(), () => ValueTask.FromResult("ok")).AsTask());
	}

	[Fact]
	public async Task HandleAsync_WhenRequiredRoleMissing_ThrowsUnauthorizedAccessException()
	{
		var identity = new ClaimsIdentity("test");
		var principal = new ClaimsPrincipal(identity);
		var accessor = new FakePrincipalAccessor(principal);
		var behavior = new AuthorizationBehavior<RoleTestRequest, string>(accessor);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			behavior.HandleAsync(new RoleTestRequest(), () => ValueTask.FromResult("ok")).AsTask());
	}

	[Fact]
	public async Task HandleAsync_WhenUserHasRequiredRole_CallsNextHandler()
	{
		var identity = new ClaimsIdentity("test");
		identity.AddClaim(new Claim(identity.RoleClaimType, "admin"));
		var principal = new ClaimsPrincipal(identity);
		var accessor = new FakePrincipalAccessor(principal);
		var behavior = new AuthorizationBehavior<RoleTestRequest, string>(accessor);

		var result = await behavior.HandleAsync(new RoleTestRequest(), () => ValueTask.FromResult("success"));

		Assert.Equal("success", result);
	}

	[Fact]
	public async Task HandleAsync_WhenNoRolesRequired_CallsNextHandler()
	{
		var identity = new ClaimsIdentity("test");
		var principal = new ClaimsPrincipal(identity);
		var accessor = new FakePrincipalAccessor(principal);
		var behavior = new AuthorizationBehavior<AuthTestRequest, string>(accessor);

		var result = await behavior.HandleAsync(new AuthTestRequest(), () => ValueTask.FromResult("success"));

		Assert.Equal("success", result);
	}

	[Fact]
	public async Task HandleAsync_NullRequest_ThrowsArgumentNullException()
	{
		var accessor = new FakePrincipalAccessor(null);
		var behavior = new AuthorizationBehavior<AuthTestRequest, string>(accessor);

		await Assert.ThrowsAsync<ArgumentNullException>(() =>
			behavior.HandleAsync(null!, () => ValueTask.FromResult("ok")).AsTask());
	}

	[Fact]
	public async Task HandleAsync_NullNextHandler_ThrowsArgumentNullException()
	{
		var accessor = new FakePrincipalAccessor(null);
		var behavior = new AuthorizationBehavior<AuthTestRequest, string>(accessor);

		await Assert.ThrowsAsync<ArgumentNullException>(() =>
			behavior.HandleAsync(new AuthTestRequest(), null!).AsTask());
	}
}

public sealed record AuthTestRequest : IRequest<string>, IAuthorizedRequest;

public sealed record RoleTestRequest : IRequest<string>, IAuthorizedRequest
{
	public IReadOnlyCollection<string> RequiredRoles => ["admin"];
}

public sealed class FakePrincipalAccessor : IPipelinePrincipalAccessor
{
	public ClaimsPrincipal? Principal { get; }
	public FakePrincipalAccessor(ClaimsPrincipal? principal) => Principal = principal;
}
