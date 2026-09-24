using System.Net;
using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// An authenticated caller who is refused gets a 403 (<see cref="ForbiddenAccessException"/>); only an
/// unauthenticated caller gets a 401 (<see cref="UnauthorizedAccessException"/>).
/// </summary>
public sealed class ForbiddenAuthorizationTests
{
	[Fact]
	public async Task AuthenticatedCallerWithoutTheRole_IsForbidden()
	{
		AuthorizationBehavior<RoleGuardedRequest, string> behavior = new(
			new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity("test"))));

		UnauthorizedAccessException exception = await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() =>
			behavior.HandleAsync(new RoleGuardedRequest(), () => ValueTask.FromResult("ok")).AsTask());

		Assert.IsType<ForbiddenAccessException>(exception);
		Assert.Equal(HttpStatusCode.Forbidden, exception.GetHttpStatusCode());
	}

	[Fact]
	public async Task AnonymousCaller_IsUnauthorized()
	{
		AuthorizationBehavior<RoleGuardedRequest, string> behavior = new(
			new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity())));

		UnauthorizedAccessException exception = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
			behavior.HandleAsync(new RoleGuardedRequest(), () => ValueTask.FromResult("ok")).AsTask());

		Assert.Equal(HttpStatusCode.Unauthorized, exception.GetHttpStatusCode());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AuthenticatedCallerRefusedByThePolicy_IsForbidden(bool withEvaluator)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXAuthorizationBehavior();
		services.AddXRequestHandler<PolicyGuardedRequest, string, PolicyGuardedRequestHandler>();
		services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity("test"))));
		if (withEvaluator)
		{
			services.AddSingleton<IPipelinePolicyEvaluator>(new FixedPolicyEvaluator(allow: false));
		}

		using ServiceProvider provider = services.BuildServiceProvider();

		await Assert.ThrowsAsync<ForbiddenAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<PolicyGuardedRequest, string>(new PolicyGuardedRequest()));
	}
}

public sealed record RoleGuardedRequest : IRequest<string>, IAuthorizedRequest
{
	public IReadOnlyCollection<string> RequiredRoles => ["admin"];
}
