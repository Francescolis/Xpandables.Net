using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Queries;

internal sealed class UserRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapGet("/users", (int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListUsers, UserDto>(
					new ListUsers { Caller = user.CallerId(), PageSize = pageSize ?? Paging.DefaultSize, After = after }, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<UserDto>();

		app.MapGet("/users/{id:guid}", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<GetUser, Result<UserDto>>(new GetUser(user.CallerId(), id), cancellationToken))
			.RequireAuthorization()
			.WithXResultSupport();

		app.MapGet("/me/friends", (int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListFriends, FriendDto>(
					new ListFriends { Caller = user.CallerId(), PageSize = pageSize ?? Paging.DefaultSize, After = after }, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<FriendDto>();

		app.MapGet("/me/friend-requests", (string? direction, int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListFriendRequests, FriendRequestDto>(
					new ListFriendRequests
					{
						Caller = user.CallerId(),
						Direction = direction ?? FriendRequestDirections.Incoming,
						PageSize = pageSize ?? Paging.DefaultSize,
						After = after,
					}, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<FriendRequestDto>();
	}
}
