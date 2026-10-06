using System.Data;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

public sealed record GetMe(Guid Caller) : IRequest<Result<AccountDto>>;

public sealed class GetMeHandler(IDataRepository<UserRow> users) : IRequestHandler<GetMe, Result<AccountDto>>
{
	public async ValueTask<Result<AccountDto>> HandleAsync(GetMe request, CancellationToken cancellationToken = default)
	{
		Guid id = request.Caller;
		UserRow? user = await users.QuerySingleOrDefaultAsync(
			DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);

		return user is null
			? Result.Unauthorized<AccountDto>()
			: Result.Success(new AccountDto(user.Id, user.Name, user.Email, user.BirthDate));
	}
}
