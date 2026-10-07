using System.Data;
using System.Data.Common;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Queries;

public sealed record GetUser(Guid Caller, Guid Id) : IRequest<Result<UserDto>>;

public sealed class GetUserHandler(IDataRepository<UserRow> users) : IRequestHandler<GetUser, Result<UserDto>>
{
	private const string Sql = """
		SELECT u."Id", u."Name" FROM "Social"."Users" u
		WHERE u."Id" = @id
		AND NOT EXISTS (SELECT 1 FROM "Social"."Blocks" b WHERE b."BlockerId" = u."Id" AND b."BlockedId" = @me)
		""";

	public async ValueTask<Result<UserDto>> HandleAsync(GetUser request, CancellationToken cancellationToken = default)
	{
		UserDto? user = await users.QueryRawAsync(Sql, static (DbDataReader row) => new UserDto(row.GetGuid(0), row.GetString(1)),
			[new SqlParameter { Name = "id", Value = request.Id }, new SqlParameter { Name = "me", Value = request.Caller }],
			cancellationToken).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
		return user is null ? Result.NotFound<UserDto>("id", "No such user.") : Result.Success(user);
	}
}
