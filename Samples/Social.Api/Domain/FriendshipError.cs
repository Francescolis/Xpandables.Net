namespace Social.Api.Domain;

/// <summary>The outcome of a friendship rule.</summary>
public enum FriendshipError
{
	None,
	Self,
	AlreadyRequested,
	ReversePending,
	AlreadyFriends,
	YouBlocked,
	BlockedByOther,
	NoPendingRequest,
	NotRecipient,
	NotSender,
	NotFriends,
	AlreadyBlocked,
	NotBlocked,
}

/// <summary>The state of a pair, apart from its blocks.</summary>
public enum FriendshipStatus
{
	None,
	Requested,
	Friends,
}
