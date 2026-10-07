using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Social.Api.Domain;
using Social.Api.Persistence;
using Social.Api.Projections;

namespace Social.Api.Features.Friendships;

public enum FriendshipAction
{
	Request,
	Accept,
	Decline,
	Cancel,
	End,
	Block,
	Unblock,
}

/// <summary>What <see cref="Caller"/> does to the pair it forms with <see cref="Other"/>.</summary>
public sealed record FriendshipCommand(Guid Caller, Guid Other, FriendshipAction Action) : IRequest<Result>, IRequiresDataUnitOfWork;

public sealed class FriendshipCommandHandler(IAggregateStore<Friendship> pairs, IDataRepository<UserRow> users, UserNames names)
	: IRequestHandler<FriendshipCommand, Result>
{
	// Both accounts locked for share until the commit: a deletion (which locks its account for update) waits for this
	// command, or this command finds the account gone. Their names are kept for the notifications.
	private const string LockBoth = """SELECT "Id", "Name" FROM "Social"."Users" WHERE "Id" = @caller OR "Id" = @other FOR SHARE""";

	public async ValueTask<Result> HandleAsync(FriendshipCommand request, CancellationToken cancellationToken = default)
	{
		(Guid caller, Guid other) = (request.Caller, request.Other);
		if (caller == other)
		{
			return FriendshipResults.From(FriendshipError.Self);
		}

		List<(Guid Id, string Name)> locked = await users.QueryRawAsync(LockBoth, static (DbDataReader row) => (row.GetGuid(0), row.GetString(1)),
			[new SqlParameter { Name = "caller", Value = caller }, new SqlParameter { Name = "other", Value = other }],
			cancellationToken).ToListAsync(cancellationToken).ConfigureAwait(false);
		List<Guid> present = [];
		foreach ((Guid id, string name) in locked)
		{
			names.Remember(id, name);
			present.Add(id);
		}

		if (!present.Contains(caller))
		{
			return Result.Unauthorized();
		}

		if (!present.Contains(other))
		{
			return FriendshipResults.UnknownUser();
		}

		Friendship pair = await LoadAsync(caller, other, cancellationToken).ConfigureAwait(false);
		FriendshipError error = request.Action switch
		{
			FriendshipAction.Request => pair.Request(caller, other),
			FriendshipAction.Accept => pair.Accept(caller),
			FriendshipAction.Decline => pair.Decline(caller),
			FriendshipAction.Cancel => pair.Cancel(caller),
			FriendshipAction.End => pair.End(caller),
			FriendshipAction.Block => pair.Block(caller, other),
			FriendshipAction.Unblock => pair.Unblock(caller, other),
			_ => throw new ArgumentOutOfRangeException(nameof(request), request.Action, null),
		};

		if (error != FriendshipError.None)
		{
			return FriendshipResults.From(error);
		}

		try
		{
			_ = await pairs.AppendAsync(pair, cancellationToken).ConfigureAwait(false);
		}
		catch (EventStreamConcurrencyException)
		{
			return FriendshipResults.Concurrency();
		}

		return Result.NoContent();
	}

	private async Task<Friendship> LoadAsync(Guid a, Guid b, CancellationToken cancellationToken)
	{
		try
		{
			return await pairs.ReadAsync(PairId.For(a, b), cancellationToken).ConfigureAwait(false);
		}
		catch (ValidationException)
		{
			return Friendship.Create(CreateArgs.Empty);
		}
	}
}
