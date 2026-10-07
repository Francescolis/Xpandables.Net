using System.Events;
using System.Events.DomainEvents;

namespace Social.Api.Domain;

/// <summary>An event of the stream of a pair of users.</summary>
public abstract record FriendshipEvent : DomainEvent
{
	public required Guid UserLow { get; init; }
	public required Guid UserHigh { get; init; }
}

[EventName("Social.FriendRequested.v1")]
public sealed record FriendRequested : FriendshipEvent
{
	public required Guid From { get; init; }
	public required Guid To { get; init; }
}

[EventName("Social.FriendRequestAccepted.v1")]
public sealed record FriendRequestAccepted : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.FriendRequestDeclined.v1")]
public sealed record FriendRequestDeclined : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.FriendRequestCancelled.v1")]
public sealed record FriendRequestCancelled : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.FriendshipEnded.v1")]
public sealed record FriendshipEnded : FriendshipEvent
{
	public required Guid By { get; init; }
}

[EventName("Social.UserBlocked.v1")]
public sealed record UserBlocked : FriendshipEvent
{
	public required Guid Blocker { get; init; }
	public required Guid Blocked { get; init; }
	public bool EndedFriendship { get; init; }
	public bool CancelledRequest { get; init; }
}

[EventName("Social.UserUnblocked.v1")]
public sealed record UserUnblocked : FriendshipEvent
{
	public required Guid Blocker { get; init; }
	public required Guid Blocked { get; init; }
}

[EventName("Social.PairDissolved.v1")]
public sealed record PairDissolved : FriendshipEvent
{
	public required Guid DeletedUser { get; init; }
	public bool WereFriends { get; init; }
}
