namespace Social.Contracts;

/// <summary>A user as other users see it.</summary>
public sealed record UserDto(Guid Id, string Name);

/// <summary>A friend and since when.</summary>
public sealed record FriendDto(Guid Id, string Name, DateTimeOffset Since);

/// <summary>A pending friend request, sent or received.</summary>
public sealed record FriendRequestDto(Guid UserId, string Name, string Direction, DateTimeOffset RequestedOn);

/// <summary>The directions of a friend request.</summary>
public static class FriendRequestDirections
{
	public const string Incoming = "incoming";
	public const string Outgoing = "outgoing";
}

/// <summary>A notification of something another user did.</summary>
public sealed record NotificationDto(
	Guid Id, string Kind, Guid OtherUserId, string OtherUserName, DateTimeOffset OccurredOn, DateTimeOffset? ReadOn);
