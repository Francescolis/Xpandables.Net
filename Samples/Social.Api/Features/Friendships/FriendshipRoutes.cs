using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;

namespace Social.Api.Features.Friendships;

internal sealed class FriendshipRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		RouteGroupBuilder users = app.MapGroup("/users/{id:guid}").RequireAuthorization().WithXResultSupport();

		users.MapPost("/friend-request", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Request), cancellationToken));
		users.MapDelete("/friend-request", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Cancel), cancellationToken));
		users.MapPost("/friend-request/accept", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Accept), cancellationToken));
		users.MapPost("/friend-request/decline", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Decline), cancellationToken));
		users.MapDelete("/friendship", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.End), cancellationToken));
		users.MapPut("/block", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Block), cancellationToken));
		users.MapDelete("/block", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
			mediator.SendAsync<FriendshipCommand, Result>(new FriendshipCommand(user.CallerId(), id, FriendshipAction.Unblock), cancellationToken));
	}
}
