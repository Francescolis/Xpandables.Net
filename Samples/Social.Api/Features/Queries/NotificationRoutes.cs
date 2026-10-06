using System.Handlers;
using System.Results;
using System.Security.Claims;

using Microsoft.AspNetCore.Routing;

using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Queries;

internal sealed class NotificationRoutes : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapGet("/me/notifications", (int? pageSize, Guid? after, ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.CreateStreamPagedAsync<ListNotifications, NotificationDto>(
					new ListNotifications { Caller = user.CallerId(), PageSize = pageSize ?? Paging.DefaultSize, After = after }, cancellationToken))
			.RequireAuthorization()
			.WithXAsyncPagedSupport<NotificationDto>();

		app.MapPost("/me/notifications/read", (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
				mediator.SendAsync<MarkNotificationsRead, Result>(new MarkNotificationsRead(user.CallerId()), cancellationToken))
			.RequireAuthorization()
			.WithXResultSupport();
	}
}
