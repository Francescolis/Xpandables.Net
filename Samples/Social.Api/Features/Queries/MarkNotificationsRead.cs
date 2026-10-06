using System.Data;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;

namespace Social.Api.Features.Queries;

public sealed record MarkNotificationsRead(Guid Caller) : IRequest<Result>, IRequiresDataUnitOfWork;

public sealed class MarkNotificationsReadHandler(IDataRepository<NotificationRow> notifications, TimeProvider clock)
	: IRequestHandler<MarkNotificationsRead, Result>
{
	public async ValueTask<Result> HandleAsync(MarkNotificationsRead request, CancellationToken cancellationToken = default)
	{
		Guid me = request.Caller;
		_ = await notifications.UpdateAsync(
			DataQuery.For<NotificationRow>().Where(row => row.UserId == me && row.ReadOn == null).Build(),
			DataUpdater.For<NotificationRow>().SetProperty(row => row.ReadOn, (DateTimeOffset?)clock.GetUtcNow()),
			cancellationToken).ConfigureAwait(false);
		return Result.NoContent();
	}
}
