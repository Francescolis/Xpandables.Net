using System.Events.Domain;
using System.Events.DomainEvents;

using Social.Api.Domain;

namespace Social.Api.Tests.Domain;

public sealed class FriendshipTests
{
	private readonly Guid _a = Guid.CreateVersion7();
	private readonly Guid _b = Guid.CreateVersion7();

	private static Friendship New() => Friendship.Create(CreateArgs.Empty);

	private Friendship Requested()
	{
		Friendship friendship = New();
		Assert.Equal(FriendshipError.None, friendship.Request(_a, _b));
		return friendship;
	}

	private Friendship Friends()
	{
		Friendship friendship = Requested();
		Assert.Equal(FriendshipError.None, friendship.Accept(_b));
		return friendship;
	}

	[Fact]
	public void Request_StartsThePairStream_Pending()
	{
		Friendship friendship = Requested();

		Assert.Equal(PairId.For(_a, _b), friendship.StreamId);
		Assert.Equal(FriendshipStatus.Requested, friendship.Status);
		Assert.Equal(_a, friendship.RequestedBy);
		Assert.IsType<FriendRequested>(Assert.Single(friendship.GetUncommittedEvents()));
	}

	[Fact]
	public void Request_Yourself_IsRefused() =>
		Assert.Equal(FriendshipError.Self, New().Request(_a, _a));

	[Fact]
	public void Request_Twice_IsAlreadyRequested() =>
		Assert.Equal(FriendshipError.AlreadyRequested, Requested().Request(_a, _b));

	[Fact]
	public void Request_WhileTheReverseIsPending_IsRefused() =>
		Assert.Equal(FriendshipError.ReversePending, Requested().Request(_b, _a));

	[Fact]
	public void Accept_ByTheRecipient_MakesFriends()
	{
		Friendship friendship = Friends();

		Assert.Equal(FriendshipStatus.Friends, friendship.Status);
		Assert.Null(friendship.RequestedBy);
	}

	[Fact]
	public void Accept_ByTheSender_IsRefused() =>
		Assert.Equal(FriendshipError.NotRecipient, Requested().Accept(_a));

	[Fact]
	public void Accept_WithoutRequest_IsRefused() =>
		Assert.Equal(FriendshipError.NoPendingRequest, New().Accept(_b));

	[Fact]
	public void Decline_ByTheRecipient_ClearsTheRequest()
	{
		Friendship friendship = Requested();

		Assert.Equal(FriendshipError.None, friendship.Decline(_b));
		Assert.Equal(FriendshipStatus.None, friendship.Status);
	}

	[Fact]
	public void Cancel_OnlyByTheSender()
	{
		Friendship friendship = Requested();

		Assert.Equal(FriendshipError.NotSender, friendship.Cancel(_b));
		Assert.Equal(FriendshipError.None, friendship.Cancel(_a));
		Assert.Equal(FriendshipStatus.None, friendship.Status);
	}

	[Fact]
	public void Request_BetweenFriends_IsAlreadyFriends() =>
		Assert.Equal(FriendshipError.AlreadyFriends, Friends().Request(_b, _a));

	[Fact]
	public void End_EitherParty_EndsTheFriendship()
	{
		Friendship friendship = Friends();

		Assert.Equal(FriendshipError.None, friendship.End(_b));
		Assert.Equal(FriendshipStatus.None, friendship.Status);
		Assert.Equal(FriendshipError.NotFriends, friendship.End(_a));
	}

	[Fact]
	public void Block_EndsTheFriendship_AndSaysSo()
	{
		Friendship friendship = Friends();

		Assert.Equal(FriendshipError.None, friendship.Block(_a, _b));

		UserBlocked blocked = Assert.IsType<UserBlocked>(friendship.GetUncommittedEvents().Last());
		Assert.True(blocked.EndedFriendship);
		Assert.Equal(FriendshipStatus.None, friendship.Status);
		Assert.True(friendship.IsBlocking(_a, _b));
		Assert.False(friendship.IsBlocking(_b, _a));
	}

	[Fact]
	public void Blocked_CannotRequest_BlockerMustUnblock()
	{
		Friendship friendship = New();
		Assert.Equal(FriendshipError.None, friendship.Block(_a, _b));

		Assert.Equal(FriendshipError.BlockedByOther, friendship.Request(_b, _a));
		Assert.Equal(FriendshipError.YouBlocked, friendship.Request(_a, _b));
		Assert.Equal(FriendshipError.AlreadyBlocked, friendship.Block(_a, _b));
		Assert.Equal(FriendshipError.None, friendship.Unblock(_a, _b));
		Assert.Equal(FriendshipError.NotBlocked, friendship.Unblock(_a, _b));
		Assert.Equal(FriendshipError.None, friendship.Request(_a, _b));
	}

	[Fact]
	public void Block_Yourself_IsRefused() =>
		Assert.Equal(FriendshipError.Self, New().Block(_a, _a));

	[Fact]
	public void Dissolve_ClearsEverything_AndRemembersFriends()
	{
		Friendship friendship = Friends();
		Assert.Equal(FriendshipError.None, friendship.Block(_b, _a));
		Assert.Equal(FriendshipError.None, friendship.Unblock(_b, _a));
		Assert.Equal(FriendshipError.None, friendship.Request(_a, _b));
		Assert.Equal(FriendshipError.None, friendship.Accept(_b));

		Assert.True(friendship.Dissolve(_a));

		PairDissolved dissolved = Assert.IsType<PairDissolved>(friendship.GetUncommittedEvents().Last());
		Assert.True(dissolved.WereFriends);
		Assert.Equal(FriendshipStatus.None, friendship.Status);
		Assert.False(friendship.Dissolve(_a));
	}

	[Fact]
	public void Replay_RebuildsStateAndBlocks()
	{
		Friendship original = Friends();
		Assert.Equal(FriendshipError.None, original.Block(_b, _a));
		IDomainEvent[] history = [.. original.GetUncommittedEvents()];

		Friendship replayed = New();
		replayed.LoadFromHistory(history);

		Assert.Equal(FriendshipStatus.None, replayed.Status);
		Assert.True(replayed.IsBlocking(_b, _a));
	}

	[Fact]
	public void Memento_RestoresActiveBlocks()
	{
		Friendship original = Friends();
		Assert.Equal(FriendshipError.None, original.Block(_b, _a));

		Friendship restored = New();
		restored.Restore(original.Save());

		Assert.True(restored.IsBlocking(_b, _a));
		Assert.Equal(FriendshipError.BlockedByOther, restored.Request(_a, _b));
	}

	[Fact]
	public void Memento_RestoresStateAndBlocks()
	{
		Friendship original = Requested();
		Assert.Equal(FriendshipError.None, original.Block(_b, _a));
		Assert.Equal(FriendshipError.None, original.Unblock(_b, _a));
		Assert.Equal(FriendshipError.None, original.Request(_a, _b));

		Friendship restored = New();
		restored.Restore(original.Save());

		Assert.Equal(FriendshipStatus.Requested, restored.Status);
		Assert.Equal(_a, restored.RequestedBy);
		Assert.True(restored.Involves(_b));
	}
}
