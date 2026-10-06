using Social.Contracts;
using Social.LoadTest;

namespace Social.LoadTest.Tests;

public sealed class LedgerTests
{
	[Fact]
	public void EndedFriendship_ExpectsBoth_DeletedAccount_ExpectsItsFriends_SkipsTheDeleted()
	{
		Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
		var ledger = new Ledger();
		ledger.Ended(a, b);
		ledger.Deleted(c, friends: [a, d]);
		ledger.Deleted(d, friends: []);

		(Guid Recipient, string Kind, Guid Other)[] expected = [.. ledger.ExpectedNotifications()];

		Assert.Contains((a, NotificationKinds.FriendshipEnded, b), expected);
		Assert.Contains((b, NotificationKinds.FriendshipEnded, a), expected);
		Assert.Contains((a, NotificationKinds.FriendAccountDeleted, c), expected);
		Assert.DoesNotContain(expected, e => e.Recipient == d);
		Assert.Equal(1, ledger.EndCount(b, a));
	}
}
