using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListNotifications : IStreamPagedRequest<NotificationDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListNotificationsHandler(IDataRepository<NotificationRow> notifications)
	: IStreamPagedRequestHandler<ListNotifications, NotificationDto>
{
	private const string PageSql = """
		SELECT "Id", "Kind", "OtherUserId", "OtherUserName", "OccurredOn", "ReadOn" FROM "Social"."Notifications"
		WHERE "UserId" = @me AND "Id" > @after ORDER BY "Id" LIMIT @size
		""";
	private const string CountSql = """SELECT count(*) FROM "Social"."Notifications" WHERE "UserId" = @me""";

	public IAsyncPagedEnumerable<NotificationDto> HandleAsync(ListNotifications request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			SqlParameter[] page =
			[
				new() { Name = "me", Value = request.Caller },
				new() { Name = "after", Value = request.After ?? Guid.Empty },
				new() { Name = "size", Value = request.PageSize },
			];
			List<NotificationDto> items = await notifications.QueryRawAsync(PageSql, static (DbDataReader row) => new NotificationDto(
				row.GetGuid(0), row.GetString(1), row.GetGuid(2), row.GetString(3),
				row.GetFieldValue<DateTimeOffset>(4), row.IsDBNull(5) ? null : row.GetFieldValue<DateTimeOffset>(5)),
				page, ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await notifications.QueryRawAsync<long>(CountSql, [new SqlParameter { Name = "me", Value = request.Caller }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static item => item.Id);
		});
}
