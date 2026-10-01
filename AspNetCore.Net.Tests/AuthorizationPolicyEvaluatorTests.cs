namespace AspNetCore.Net.Tests;

using System.Handlers;
using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// <see cref="IAuthorizedRequest.PolicyName"/> evaluated with the application's ASP.NET Core policies.
/// </summary>
public sealed class AuthorizationPolicyEvaluatorTests
{
	[Fact]
	public async Task Request_CallerSatisfyingThePolicy_Runs()
	{
		using ServiceProvider provider = BuildProvider(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")], "test"));

		string result = await provider.GetRequiredService<IMediator>()
			.SendAsync<AdminOnlyRequest, string>(new AdminOnlyRequest("x"));

		Assert.Equal("ran:x", result);
	}

	[Fact]
	public async Task Request_CallerNotSatisfyingThePolicy_IsRefused()
	{
		using ServiceProvider provider = BuildProvider(new ClaimsIdentity("test"));

		await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<AdminOnlyRequest, string>(new AdminOnlyRequest("x")));
	}

	[Fact]
	public async Task ResourceBasedHandler_ReceivesTheRequest()
	{
		using ServiceProvider provider = BuildProvider(new ClaimsIdentity("test"));

		string result = await provider.GetRequiredService<IMediator>()
			.SendAsync<OwnDocumentRequest, string>(new OwnDocumentRequest("mine"));

		Assert.Equal("ran:mine", result);
		await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
			await provider.GetRequiredService<IMediator>().SendAsync<OwnDocumentRequest, string>(new OwnDocumentRequest("theirs")));
	}

	[Fact]
	public void AddXAuthorizationPolicyEvaluator_KeepsAnEvaluatorRegisteredEarlier()
	{
		ServiceCollection services = new();
		services.AddScoped<IPipelinePolicyEvaluator, DenyAllEvaluator>();

		services.AddXAuthorizationPolicyEvaluator();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelinePolicyEvaluator));
		Assert.Equal(typeof(DenyAllEvaluator), descriptor.ImplementationType);
	}

	private static ServiceProvider BuildProvider(ClaimsIdentity identity)
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddAuthorizationBuilder()
			.AddPolicy("Admins", policy => policy.RequireRole("admin"))
			.AddPolicy("Owner", policy => policy.AddRequirements(new OwnerRequirement()));
		services.AddSingleton<IAuthorizationHandler, OwnerHandler>();
		services.AddXMediator();
		services.AddXAuthorizationBehavior<AdminOnlyRequest, string>();
		services.AddXAuthorizationBehavior<OwnDocumentRequest, string>();
		services.AddXAuthorizationPolicyEvaluator();
		services.AddXRequestHandler<AdminOnlyRequest, string, AdminOnlyHandler>();
		services.AddXRequestHandler<OwnDocumentRequest, string, OwnDocumentHandler>();
		services.AddSingleton<IPipelinePrincipalAccessor>(new FixedPrincipalAccessor(new ClaimsPrincipal(identity)));

		return services.BuildServiceProvider();
	}

	private sealed class FixedPrincipalAccessor(ClaimsPrincipal principal) : IPipelinePrincipalAccessor
	{
		public ClaimsPrincipal? Principal => principal;
	}

	private sealed class DenyAllEvaluator : IPipelinePolicyEvaluator
	{
		public ValueTask<bool> EvaluateAsync(
			ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken) =>
			ValueTask.FromResult(false);
	}

	private sealed class OwnerRequirement : IAuthorizationRequirement;

	private sealed class OwnerHandler : AuthorizationHandler<OwnerRequirement, OwnDocumentRequest>
	{
		protected override Task HandleRequirementAsync(
			AuthorizationHandlerContext context, OwnerRequirement requirement, OwnDocumentRequest resource)
		{
			if (resource.Owner == "mine")
			{
				context.Succeed(requirement);
			}

			return Task.CompletedTask;
		}
	}
}

public sealed record AdminOnlyRequest(string Value) : IRequest<string>, IAuthorizedRequest
{
	public string? PolicyName => "Admins";
}

public sealed class AdminOnlyHandler : IRequestHandler<AdminOnlyRequest, string>
{
	public ValueTask<string> HandleAsync(AdminOnlyRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult($"ran:{request.Value}");
}

public sealed record OwnDocumentRequest(string Owner) : IRequest<string>, IAuthorizedRequest
{
	public string? PolicyName => "Owner";
}

public sealed class OwnDocumentHandler : IRequestHandler<OwnDocumentRequest, string>
{
	public ValueTask<string> HandleAsync(OwnDocumentRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult($"ran:{request.Owner}");
}
