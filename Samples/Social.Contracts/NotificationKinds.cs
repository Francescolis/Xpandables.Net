namespace Social.Contracts;

/// <summary>The kinds of <see cref="NotificationDto"/>.</summary>
public static class NotificationKinds
{
	public const string FriendRequestReceived = "friend-request-received";
	public const string FriendRequestAccepted = "friend-request-accepted";
	public const string FriendshipEnded = "friendship-ended";
	public const string FriendAccountDeleted = "friend-account-deleted";
}
