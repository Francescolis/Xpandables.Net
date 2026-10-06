using System.States;

namespace Social.Api.Domain;

/// <summary>A state of <see cref="Friendship"/>.</summary>
public abstract class FriendshipState : State<Friendship>
{
	public abstract FriendshipStatus Status { get; }
}

public sealed class NoneState : FriendshipState
{
	public override FriendshipStatus Status => FriendshipStatus.None;
}

public sealed class RequestedState : FriendshipState
{
	public override FriendshipStatus Status => FriendshipStatus.Requested;
}

public sealed class FriendsState : FriendshipState
{
	public override FriendshipStatus Status => FriendshipStatus.Friends;
}
