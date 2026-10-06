using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Handlers;
using System.Results;

using Npgsql;

using Social.Api.Domain;
using Social.Api.Persistence;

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

public sealed class FriendshipCommandHandler(IAggregateStore<Friendship> pairs, IDataRepository<UserRow> users)
	: IRequestHandler<FriendshipCommand, Result>
{
	public async ValueTask<Result> HandleAsync(FriendshipCommand request, CancellationToken cancellationToken = default)
	{
		(Guid caller, Guid other) = (request.Caller, request.Other);
		if (caller != other
			&& !await users.ExistsAsync(DataQuery.For<UserRow>().Where(row => row.Id == other).Build(), cancellationToken).ConfigureAwait(false))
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
			FriendshipAction.End => caller == other ? FriendshipError.Self : pair.End(caller),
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
		catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
		{
			return FriendshipResults.Concurrency();
		}

		return Result.NoContent();
	}

	private async Task<Friendship> LoadAsync(Guid a, Guid b, CancellationToken cancellationToken)
	{
		if (a == b)
		{
			return Friendship.Create(CreateArgs.Empty);
		}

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
