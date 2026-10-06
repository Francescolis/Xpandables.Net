using System.Data;
using System.Data.Common;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Social.Api.Domain;
using Social.Api.Features.Friendships;
using Social.Api.Persistence;

namespace Social.Api.Features.Accounts;

public sealed record DeleteAccount(Guid Caller) : IRequest<Result>, IRequiresDataUnitOfWork;

/// <summary>Dissolves every pair of the account (each friend is notified), then deletes the account, in one
/// transaction.</summary>
public sealed class DeleteAccountHandler(
	IAggregateStore<UserAccount> accounts,
	IAggregateStore<Friendship> pairs,
	IDataRepository<FriendshipRow> friendships) : IRequestHandler<DeleteAccount, Result>
{
	private const string Partners = """
		SELECT CASE WHEN "UserLow" = @me THEN "UserHigh" ELSE "UserLow" END FROM "Social"."Friendships" WHERE "UserLow" = @me OR "UserHigh" = @me
		UNION
		SELECT CASE WHEN "BlockerId" = @me THEN "BlockedId" ELSE "BlockerId" END FROM "Social"."Blocks" WHERE "BlockerId" = @me OR "BlockedId" = @me
		""";

	public async ValueTask<Result> HandleAsync(DeleteAccount request, CancellationToken cancellationToken = default)
	{
		Guid me = request.Caller;
		List<Guid> partners = await friendships.QueryRawAsync(Partners, static (DbDataReader row) => row.GetGuid(0),
			[new SqlParameter { Name = "me", Value = me }], cancellationToken).ToListAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			foreach (Guid partner in partners)
			{
				Friendship pair = await pairs.ReadAsync(PairId.For(me, partner), cancellationToken).ConfigureAwait(false);
				if (pair.Dissolve(me))
				{
					_ = await pairs.AppendAsync(pair, cancellationToken).ConfigureAwait(false);
				}
			}

			UserAccount account = await accounts.ReadAsync(me, cancellationToken).ConfigureAwait(false);
			if (!account.Delete())
			{
				return Result.Unauthorized();
			}

			_ = await accounts.AppendAsync(account, cancellationToken).ConfigureAwait(false);
		}
		catch (EventStreamConcurrencyException)
		{
			return FriendshipResults.Concurrency();
		}

		return Result.NoContent();
	}
}
