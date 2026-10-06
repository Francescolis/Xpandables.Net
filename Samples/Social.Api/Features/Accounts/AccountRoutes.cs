using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

internal sealed class AccountRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapPost("/accounts", (RegisterAccount request, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<RegisterAccount, Result<AccountDto>>(request, cancellationToken))
			.WithXResultSupport();

		app.MapPost("/auth/token", (IssueToken request, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<IssueToken, Result<TokenDto>>(request, cancellationToken))
			.WithXResultSupport();

		RouteGroupBuilder me = app.MapGroup("/me").RequireAuthorization().WithXResultSupport();

		me.MapGet("/", (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<GetMe, Result<AccountDto>>(new GetMe(user.CallerId()), cancellationToken));

		me.MapDelete("/", (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<DeleteAccount, Result>(new DeleteAccount(user.CallerId()), cancellationToken));
	}
}
