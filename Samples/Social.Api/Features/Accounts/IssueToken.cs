using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;
using System.Results;

using Social.Api.Persistence;
using Social.Api.Security;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

/// <summary>The body of <c>POST /auth/token</c>.</summary>
public sealed record IssueToken : IRequest<Result<TokenDto>>, IRequiresValidation
{
	[Required, EmailAddress]
	public string Email { get; init; } = string.Empty;

	[Required]
	public string Password { get; init; } = string.Empty;
}

/// <summary>Reads the account on a connection of its own, released before the password is verified: a verification
/// waits for a free core and must not hold a connection meanwhile.</summary>
public sealed class IssueTokenHandler(
	IDataConnectionScopeFactory scopes,
	IDataSqlServiceAccessor sql,
	PasswordHasher hasher,
	TokenService tokens) : IRequestHandler<IssueToken, Result<TokenDto>>
{
	public async ValueTask<Result<TokenDto>> HandleAsync(IssueToken request, CancellationToken cancellationToken = default)
	{
		string email = Emails.Normalize(request.Email);
		UserRow? user;
		await using (IDataConnectionScope scope = await scopes.CreateScopeAsync(cancellationToken).ConfigureAwait(false))
		{
			using var users = new DataRepository<UserRow>(scope, sql);
			user = await users.QuerySingleOrDefaultAsync(
				DataQuery.For<UserRow>().Where(row => row.Email == email).Build(), cancellationToken).ConfigureAwait(false);
		}

		return user is not null && await hasher.VerifyAsync(request.Password, user.PasswordHash, cancellationToken).ConfigureAwait(false)
			? Result.Success(tokens.Issue(user.Id))
			: Result.Unauthorized<TokenDto>();
	}
}
