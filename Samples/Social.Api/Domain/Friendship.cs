using System.Events.Domain;
using System.States;

namespace Social.Api.Domain;

/// <summary>The relationship of a pair of users, one stream per pair: a pending request, a friendship, and the blocks
/// each user set on the other. The state follows the events, so a replay rebuilds it.</summary>
public sealed class Friendship : AggregateStateContext<FriendshipState>, IAggregateFactory<Friendship>, IOriginator
{
	private readonly HashSet<Guid> _blockers = [];

	public Friendship() : base(new NoneState())
	{
		On<FriendRequested>(@event =>
		{
			Pair(@event);
			RequestedBy = @event.From;
			TransitionToState(new RequestedState());
		});
		On<FriendRequestAccepted>(@event => Settle(@event, new FriendsState()));
		On<FriendRequestDeclined>(@event => Settle(@event, new NoneState()));
		On<FriendRequestCancelled>(@event => Settle(@event, new NoneState()));
		On<FriendshipEnded>(@event => Settle(@event, new NoneState()));
		On<UserBlocked>(@event =>
		{
			_ = _blockers.Add(@event.Blocker);
			Settle(@event, new NoneState());
		});
		On<UserUnblocked>(@event =>
		{
			Pair(@event);
			_ = _blockers.Remove(@event.Blocker);
		});
		On<PairDissolved>(@event =>
		{
			_blockers.Clear();
			Settle(@event, new NoneState());
		});
	}

	public Guid UserLow { get; private set; }
	public Guid UserHigh { get; private set; }
	public Guid? RequestedBy { get; private set; }
	public FriendshipStatus Status => CurrentState.Status;

	public static Friendship Create(CreateArgs args) => new();

	public bool Involves(Guid user) => user == UserLow || user == UserHigh;

	public bool IsBlocking(Guid blocker, Guid blocked) =>
		blocker != blocked && _blockers.Contains(blocker) && Involves(blocked);

	public FriendshipError Request(Guid from, Guid to)
	{
		if (from == to)
		{
			return FriendshipError.Self;
		}

		Assign(from, to);
		if (_blockers.Contains(to))
		{
			return FriendshipError.BlockedByOther;
		}

		if (_blockers.Contains(from))
		{
			return FriendshipError.YouBlocked;
		}

		switch (Status)
		{
			case FriendshipStatus.Friends:
				return FriendshipError.AlreadyFriends;
			case FriendshipStatus.Requested:
				return RequestedBy == from ? FriendshipError.AlreadyRequested : FriendshipError.ReversePending;
			default:
				AppendEvent(new FriendRequested { StreamId = Id(), UserLow = UserLow, UserHigh = UserHigh, From = from, To = to });
				return FriendshipError.None;
		}
	}

	public FriendshipError Accept(Guid by) => Respond(by, recipient: true, static (pair, by) =>
		new FriendRequestAccepted { StreamId = pair.Id(), UserLow = pair.UserLow, UserHigh = pair.UserHigh, By = by });

	public FriendshipError Decline(Guid by) => Respond(by, recipient: true, static (pair, by) =>
		new FriendRequestDeclined { StreamId = pair.Id(), UserLow = pair.UserLow, UserHigh = pair.UserHigh, By = by });

	public FriendshipError Cancel(Guid by) => Respond(by, recipient: false, static (pair, by) =>
		new FriendRequestCancelled { StreamId = pair.Id(), UserLow = pair.UserLow, UserHigh = pair.UserHigh, By = by });

	public FriendshipError End(Guid by)
	{
		if (Status != FriendshipStatus.Friends)
		{
			return FriendshipError.NotFriends;
		}

		AppendEvent(new FriendshipEnded { StreamId = Id(), UserLow = UserLow, UserHigh = UserHigh, By = by });
		return FriendshipError.None;
	}

	public FriendshipError Block(Guid blocker, Guid blocked)
	{
		if (blocker == blocked)
		{
			return FriendshipError.Self;
		}

		Assign(blocker, blocked);
		if (_blockers.Contains(blocker))
		{
			return FriendshipError.AlreadyBlocked;
		}

		AppendEvent(new UserBlocked
		{
			StreamId = Id(),
			UserLow = UserLow,
			UserHigh = UserHigh,
			Blocker = blocker,
			Blocked = blocked,
			EndedFriendship = Status == FriendshipStatus.Friends,
			CancelledRequest = Status == FriendshipStatus.Requested,
		});
		return FriendshipError.None;
	}

	public FriendshipError Unblock(Guid blocker, Guid blocked)
	{
		if (blocker == blocked)
		{
			return FriendshipError.Self;
		}

		if (!_blockers.Contains(blocker))
		{
			return FriendshipError.NotBlocked;
		}

		AppendEvent(new UserUnblocked { StreamId = Id(), UserLow = UserLow, UserHigh = UserHigh, Blocker = blocker, Blocked = blocked });
		return FriendshipError.None;
	}

	/// <summary>Ends whatever the pair holds because <paramref name="deletedUser"/> deleted the account;
	/// <see langword="false"/> when there is nothing to end.</summary>
	public bool Dissolve(Guid deletedUser)
	{
		if (Status == FriendshipStatus.None && _blockers.Count == 0)
		{
			return false;
		}

		AppendEvent(new PairDissolved
		{
			StreamId = Id(),
			UserLow = UserLow,
			UserHigh = UserHigh,
			DeletedUser = deletedUser,
			WereFriends = Status == FriendshipStatus.Friends,
		});
		return true;
	}

	public IMemento Save() =>
		new FriendshipMemento(UserLow, UserHigh, Status, RequestedBy, [.. _blockers]);

	public void Restore(IMemento memento)
	{
		var state = (FriendshipMemento)memento;
		(UserLow, UserHigh, RequestedBy) = (state.UserLow, state.UserHigh, state.RequestedBy);
		_blockers.Clear();
		_blockers.UnionWith(state.BlockedBy);
		TransitionToState(state.Status switch
		{
			FriendshipStatus.Requested => new RequestedState(),
			FriendshipStatus.Friends => new FriendsState(),
			_ => new NoneState(),
		});
	}

	private Guid Id() => IsEmpty ? PairId.For(UserLow, UserHigh) : StreamId;

	private void Assign(Guid a, Guid b)
	{
		if (UserLow == Guid.Empty)
		{
			(UserLow, UserHigh) = PairId.Order(a, b);
		}
	}

	private void Pair(FriendshipEvent @event) => (UserLow, UserHigh) = (@event.UserLow, @event.UserHigh);

	private void Settle(FriendshipEvent @event, FriendshipState next)
	{
		Pair(@event);
		RequestedBy = null;
		TransitionToState(next);
	}

	private FriendshipError Respond(Guid by, bool recipient, Func<Friendship, Guid, FriendshipEvent> create)
	{
		if (Status != FriendshipStatus.Requested)
		{
			return FriendshipError.NoPendingRequest;
		}

		bool isSender = RequestedBy == by;
		if (recipient == isSender)
		{
			return recipient ? FriendshipError.NotRecipient : FriendshipError.NotSender;
		}

		AppendEvent(create(this, by));
		return FriendshipError.None;
	}
}

/// <summary>A snapshot of <see cref="Friendship"/>.</summary>
[System.CacheType("Social.FriendshipMemento")]
public sealed record FriendshipMemento(Guid UserLow, Guid UserHigh, FriendshipStatus Status, Guid? RequestedBy, Guid[] BlockedBy)
	: IMemento;
