using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListFriendRequests : IStreamPagedRequest<FriendRequestDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Required, AllowedValues(FriendRequestDirections.Incoming, FriendRequestDirections.Outgoing)]
	public string Direction { get; init; } = FriendRequestDirections.Incoming;

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListFriendRequestsHandler(IDataRepository<FriendshipRow> friendships)
	: IStreamPagedRequestHandler<ListFriendRequests, FriendRequestDto>
{
	// Incoming: requested by the other user; outgoing: requested by me.
	private const string Pending = """
		FROM "Social"."Friendships" f
		JOIN "Social"."Users" u ON u."Id" = CASE WHEN f."UserLow" = @me THEN f."UserHigh" ELSE f."UserLow" END
		WHERE (f."UserLow" = @me OR f."UserHigh" = @me) AND f."Status" = 'requested'
		AND ((@incoming AND f."RequestedBy" <> @me) OR (NOT @incoming AND f."RequestedBy" = @me))
		""";
	private const string PageSql = "SELECT u.\"Id\", u.\"Name\", f.\"UpdatedOn\" " + Pending + " AND u.\"Id\" > @after ORDER BY u.\"Id\" LIMIT @size";
	private const string CountSql = "SELECT count(*) " + Pending;

	public IAsyncPagedEnumerable<FriendRequestDto> HandleAsync(ListFriendRequests request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			bool incoming = request.Direction == FriendRequestDirections.Incoming;
			string direction = request.Direction;
			List<FriendRequestDto> items = await friendships.QueryRawAsync(PageSql,
				(DbDataReader row) => new FriendRequestDto(row.GetGuid(0), row.GetString(1), direction, row.GetFieldValue<DateTimeOffset>(2)),
				[
					new SqlParameter { Name = "me", Value = request.Caller },
					new SqlParameter { Name = "incoming", Value = incoming },
					new SqlParameter { Name = "after", Value = request.After ?? Guid.Empty },
					new SqlParameter { Name = "size", Value = request.PageSize },
				], ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await friendships.QueryRawAsync<long>(CountSql,
				[new SqlParameter { Name = "me", Value = request.Caller }, new SqlParameter { Name = "incoming", Value = incoming }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static item => item.UserId);
		});
}
