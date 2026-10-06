using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Handlers;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record ListUsers : IStreamPagedRequest<UserDto>, IRequiresValidation
{
	public Guid Caller { get; init; }

	[Range(1, Paging.MaxSize)]
	public int PageSize { get; init; } = Paging.DefaultSize;

	public Guid? After { get; init; }
}

public sealed class ListUsersHandler(IDataRepository<UserRow> users) : IStreamPagedRequestHandler<ListUsers, UserDto>
{
	private const string Visible = """
		FROM "Social"."Users" u
		WHERE u."Id" <> @me
		AND NOT EXISTS (SELECT 1 FROM "Social"."Blocks" b WHERE b."BlockerId" = u."Id" AND b."BlockedId" = @me)
		""";
	private const string PageSql = "SELECT u.\"Id\", u.\"Name\" " + Visible + " AND u.\"Id\" > @after ORDER BY u.\"Id\" LIMIT @size";
	private const string CountSql = "SELECT count(*) " + Visible;

	public IAsyncPagedEnumerable<UserDto> HandleAsync(ListUsers request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(async ct =>
		{
			List<UserDto> items = await users.QueryRawAsync(PageSql, static (DbDataReader row) => new UserDto(row.GetGuid(0), row.GetString(1)),
				[
					new SqlParameter { Name = "me", Value = request.Caller },
					new SqlParameter { Name = "after", Value = request.After ?? Guid.Empty },
					new SqlParameter { Name = "size", Value = request.PageSize },
				], ct).ToListAsync(ct).ConfigureAwait(false);
			long total = await users.QueryRawAsync<long>(CountSql, [new SqlParameter { Name = "me", Value = request.Caller }], ct)
				.FirstAsync(ct).ConfigureAwait(false);
			return Paging.Page(items, request.PageSize, total, static user => user.Id);
		});
}
