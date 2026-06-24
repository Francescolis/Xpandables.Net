using System.Security.Claims;

namespace System.Handlers.Tests;

public sealed class AuthorizationBehaviorTests
{
    [Fact]
    public async Task HandleAsync_NullRequest_ThrowsArgumentNullException()
    {
        var accessor = new FakePrincipalAccessor(null);
        var behavior = new AuthorizationBehavior<AuthRequest, string>(accessor);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(null!, () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NullNextHandler_ThrowsArgumentNullException()
    {
        var accessor = new FakePrincipalAccessor(null);
        var behavior = new AuthorizationBehavior<AuthRequest, string>(accessor);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(new AuthRequest(), null!).AsTask());
    }

    [Fact]
    public async Task HandleAsync_PrincipalIsNull_ThrowsUnauthorizedAccessException()
    {
        var accessor = new FakePrincipalAccessor(null);
        var behavior = new AuthorizationBehavior<AuthRequest, string>(accessor);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            behavior.HandleAsync(new AuthRequest(), () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_PrincipalNotAuthenticated_ThrowsUnauthorizedAccessException()
    {
        var identity = new ClaimsIdentity();
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<AuthRequest, string>(accessor);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            behavior.HandleAsync(new AuthRequest(), () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_PrincipalAuthenticatedNoRolesRequired_CallsNextHandler()
    {
        var identity = new ClaimsIdentity("test");
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<AuthRequest, string>(accessor);

        string result = await behavior.HandleAsync(new AuthRequest(), () => ValueTask.FromResult("success"));

        Assert.Equal("success", result);
    }

    [Fact]
    public async Task HandleAsync_RequiredRoleMissing_ThrowsUnauthorizedAccessException()
    {
        var identity = new ClaimsIdentity("test");
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<RoleRequest, string>(accessor);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            behavior.HandleAsync(new RoleRequest(), () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_UserHasRequiredRole_CallsNextHandler()
    {
        var identity = new ClaimsIdentity("test");
        identity.AddClaim(new Claim(identity.RoleClaimType, "admin"));
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<RoleRequest, string>(accessor);

        string result = await behavior.HandleAsync(new RoleRequest(), () => ValueTask.FromResult("success"));

        Assert.Equal("success", result);
    }

    [Fact]
    public async Task HandleAsync_UserHasOneOfMultipleRequiredRoles_CallsNextHandler()
    {
        var identity = new ClaimsIdentity("test");
        identity.AddClaim(new Claim(identity.RoleClaimType, "editor"));
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<MultiRoleRequest, string>(accessor);

        string result = await behavior.HandleAsync(new MultiRoleRequest(), () => ValueTask.FromResult("success"));

        Assert.Equal("success", result);
    }

    [Fact]
    public async Task HandleAsync_UserHasNoneOfMultipleRequiredRoles_ThrowsUnauthorizedAccessException()
    {
        var identity = new ClaimsIdentity("test");
        identity.AddClaim(new Claim(identity.RoleClaimType, "viewer"));
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<MultiRoleRequest, string>(accessor);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            behavior.HandleAsync(new MultiRoleRequest(), () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_ForgeryToken_ForwardsCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        var identity = new ClaimsIdentity("test");
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<AuthRequest, string>(accessor);

        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            behavior.HandleAsync(new AuthRequest(), () =>
            {
                cts.Token.ThrowIfCancellationRequested();
                return ValueTask.FromResult("ok");
            }, cts.Token).AsTask());
    }

    [Fact]
    public async Task HandleAsync_WithPolicyName_DoesNotAffectAuthorization()
    {
        var identity = new ClaimsIdentity("test");
        var principal = new ClaimsPrincipal(identity);
        var accessor = new FakePrincipalAccessor(principal);
        var behavior = new AuthorizationBehavior<PolicyRequest, string>(accessor);

        string result = await behavior.HandleAsync(new PolicyRequest(), () => ValueTask.FromResult("with_policy"));

        Assert.Equal("with_policy", result);
    }
}

public sealed record AuthRequest : IRequest<string>, IAuthorizedRequest;

public sealed record RoleRequest : IRequest<string>, IAuthorizedRequest
{
    public IReadOnlyCollection<string> RequiredRoles => ["admin"];
}

public sealed record MultiRoleRequest : IRequest<string>, IAuthorizedRequest
{
    public IReadOnlyCollection<string> RequiredRoles => ["admin", "editor"];
}

public sealed record PolicyRequest : IRequest<string>, IAuthorizedRequest
{
    public string? PolicyName => "MyPolicy";
}

public sealed class FakePrincipalAccessor : IPipelinePrincipalAccessor
{
    public ClaimsPrincipal? Principal { get; }
    public FakePrincipalAccessor(ClaimsPrincipal? principal) => Principal = principal;
}
