using Social.Contracts;
using Social.LoadTest;

namespace Social.LoadTest.Tests;

public sealed class LedgerTests
{
	[Fact]
	public void ExpectedNotifications_CountEveryKind_EndOncePerPair_SkipTheDeleted()
	{
		Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
		var ledger = new Ledger();
		ledger.Requested(a, b);
		ledger.Accepted(b, a);
		ledger.Ended(a, b);
		ledger.Blocked(b, a, endedFriendship: true);
		ledger.Requested(c, a);
		ledger.Deleted(c, friends: [a, d]);
		ledger.Deleted(d, friends: []);

		IReadOnlyDictionary<(Guid Recipient, string Kind, Guid Other), int> expected = ledger.ExpectedNotifications();

		Assert.Equal(1, expected[(b, NotificationKinds.FriendRequestReceived, a)]);
		Assert.Equal(1, expected[(a, NotificationKinds.FriendRequestAccepted, b)]);
		Assert.Equal(1, expected[(a, NotificationKinds.FriendshipEnded, b)]);
		Assert.Equal(1, expected[(b, NotificationKinds.FriendshipEnded, a)]);
		Assert.Equal(1, expected[(a, NotificationKinds.FriendAccountDeleted, c)]);
		Assert.DoesNotContain(expected.Keys, key => key.Recipient == c || key.Recipient == d);
		Assert.True(ledger.IsEnded(b, a));
		Assert.Equal([(b, a)], ledger.Blocks);
	}
}
