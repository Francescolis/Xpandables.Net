using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListFriends : IStreamPagedRequest<FriendDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListFriendsHandler(IDataRepository<FriendshipRow> friendships) : IStreamPagedRequestHandler<ListFriends, FriendDto>
{
	private const string Friends = """
		FROM "Social"."Friendships" f
		JOIN "Social"."Users" u ON u."Id" = CASE WHEN f."UserLow" = @me THEN f."UserHigh" ELSE f."UserLow" END
		WHERE (f."UserLow" = @me OR f."UserHigh" = @me) AND f."Status" = 'friends'
		""";
	private const string PageSql = "SELECT u.\"Id\", u.\"Name\", f.\"UpdatedOn\" " + Friends + " AND u.\"Id\" > @after ORDER BY u.\"Id\" LIMIT @size";
	private const string CountSql = "SELECT count(*) " + Friends;

	public IAsyncPagedEnumerable<FriendDto> HandleAsync(ListFriends request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			List<FriendDto> items = await friendships.QueryRawAsync(PageSql,
				static (DbDataReader row) => new FriendDto(row.GetGuid(0), row.GetString(1), row.GetFieldValue<DateTimeOffset>(2)),
				[
					new SqlParameter { Name = "me", Value = request.Caller },
					new SqlParameter { Name = "after", Value = request.After ?? Guid.Empty },
					new SqlParameter { Name = "size", Value = request.PageSize },
				], ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await friendships.QueryRawAsync<long>(CountSql, [new SqlParameter { Name = "me", Value = request.Caller }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static friend => friend.Id);
		});
}
