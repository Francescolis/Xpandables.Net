using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Npgsql;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Api.Security;
using Social.Api.Validation;
using Social.Contracts;

namespace Social.Api.Features.Accounts;

/// <summary>The body of <c>POST /accounts</c>, sent through the mediator.</summary>
/// <remarks>Not <see cref="IRequiresDataUnitOfWork"/>: the password is hashed before any database access (a hash waits
/// for a free core and must not hold a connection meanwhile), and the append opens its own transaction.</remarks>
public sealed record RegisterAccount : IRequest<Result<AccountDto>>, IRequiresValidation
{
	[Required, StringLength(100, MinimumLength = 1)]
	public string Name { get; init; } = string.Empty;

	[Required, EmailAddress, StringLength(254)]
	public string Email { get; init; } = string.Empty;

	[Required, MinimumAge(18)]
	public DateOnly? BirthDate { get; init; }

	[Required, StringLength(200, MinimumLength = 8)]
	public string Password { get; init; } = string.Empty;
}

public sealed class RegisterAccountHandler(
	IAggregateStore<UserAccount> accounts,
	IDataRepository<UserRow> users,
	PasswordHasher hasher) : IRequestHandler<RegisterAccount, Result<AccountDto>>
{
	public async ValueTask<Result<AccountDto>> HandleAsync(RegisterAccount request, CancellationToken cancellationToken = default)
	{
		string hash = await hasher.HashAsync(request.Password, cancellationToken).ConfigureAwait(false);
		string email = Emails.Normalize(request.Email);
		if (await users.ExistsAsync(DataQuery.For<UserRow>().Where(row => row.Email == email).Build(), cancellationToken).ConfigureAwait(false))
		{
			return EmailTaken();
		}

		UserAccount account = UserAccount.Register(Guid.CreateVersion7(), request.Name.Trim(), email, request.BirthDate!.Value, hash);
		try
		{
			_ = await accounts.AppendAsync(account, cancellationToken).ConfigureAwait(false);
		}
		catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
		{
			return EmailTaken();
		}
		catch (EventStreamConcurrencyException)
		{
			return EmailTaken();
		}

		Result<AccountDto> created = Result.Created(new AccountDto(account.StreamId, account.Name, account.Email, account.BirthDate));
		_ = created.WithLocation(new Uri($"/accounts/{account.StreamId}", UriKind.Relative));
		return created;
	}

	private static Result<AccountDto> EmailTaken() =>
		Result.Conflict<AccountDto>(nameof(RegisterAccount.Email), "The e-mail is already registered.");
}
