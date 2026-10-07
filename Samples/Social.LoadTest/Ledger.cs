using System.Collections.Concurrent;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>What the client saw succeed, and the exact notifications it implies.</summary>
public sealed class Ledger
{
	private readonly ConcurrentBag<(Guid From, Guid To)> _requested = [];
	private readonly ConcurrentBag<(Guid Accepter, Guid Requester)> _accepted = [];
	private readonly ConcurrentDictionary<(Guid Low, Guid High), byte> _ended = new();
	private readonly ConcurrentDictionary<Guid, Guid[]> _deleted = new();
	private readonly ConcurrentBag<(Guid Blocker, Guid Blocked)> _blocks = [];

	public IReadOnlyCollection<Guid> DeletedUsers => [.. _deleted.Keys];
	public IReadOnlyCollection<(Guid Blocker, Guid Blocked)> Blocks => [.. _blocks];
	public IReadOnlyCollection<(Guid Low, Guid High)> EndedPairs => [.. _ended.Keys];

	public void Requested(Guid from, Guid to) => _requested.Add((from, to));

	public void Accepted(Guid accepter, Guid requester) => _accepted.Add((accepter, requester));

	/// <summary>The friendship of the pair ended (a pair ends at most once: no friendship forms after the answers).</summary>
	public void Ended(Guid a, Guid b) => _ended[Pair(a, b)] = 0;

	public void Blocked(Guid blocker, Guid blocked, bool endedFriendship)
	{
		_blocks.Add((blocker, blocked));
		if (endedFriendship)
		{
			Ended(blocker, blocked);
		}
	}

	public void Deleted(Guid user, IReadOnlyCollection<Guid> friends) => _deleted[user] = [.. friends];

	public bool IsEnded(Guid a, Guid b) => _ended.ContainsKey(Pair(a, b));

	/// <summary>Every notification each living user must have, with its exact count: a request received, a request
	/// accepted, both parties of an ended friendship, every friend of a deleted account. A deleted user's own
	/// notifications are gone with the account.</summary>
	public IReadOnlyDictionary<(Guid Recipient, string Kind, Guid Other), int> ExpectedNotifications()
	{
		var expected = new Dictionary<(Guid Recipient, string Kind, Guid Other), int>();
		void Add(Guid recipient, string kind, Guid other)
		{
			if (!_deleted.ContainsKey(recipient))
			{
				expected[(recipient, kind, other)] = expected.GetValueOrDefault((recipient, kind, other)) + 1;
			}
		}

		foreach ((Guid from, Guid to) in _requested)
		{
			Add(to, NotificationKinds.FriendRequestReceived, from);
		}

		foreach ((Guid accepter, Guid requester) in _accepted)
		{
			Add(requester, NotificationKinds.FriendRequestAccepted, accepter);
		}

		foreach ((Guid low, Guid high) in _ended.Keys)
		{
			Add(low, NotificationKinds.FriendshipEnded, high);
			Add(high, NotificationKinds.FriendshipEnded, low);
		}

		foreach ((Guid user, Guid[] friends) in _deleted)
		{
			foreach (Guid friend in friends)
			{
				Add(friend, NotificationKinds.FriendAccountDeleted, user);
			}
		}

		return expected;
	}

	private static (Guid Low, Guid High) Pair(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);
}
