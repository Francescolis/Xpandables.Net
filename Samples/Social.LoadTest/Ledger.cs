using System.Collections.Concurrent;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>What the client saw succeed, and the notifications it implies.</summary>
public sealed class Ledger
{
	private readonly ConcurrentBag<(Guid A, Guid B)> _ended = [];
	private readonly ConcurrentDictionary<Guid, Guid[]> _deleted = new();
	private readonly ConcurrentBag<(Guid Blocker, Guid Blocked)> _blocks = [];

	public IReadOnlyCollection<Guid> DeletedUsers => [.. _deleted.Keys];
	public IReadOnlyCollection<(Guid Blocker, Guid Blocked)> Blocks => [.. _blocks];

	public void Ended(Guid a, Guid b) => _ended.Add((a, b));

	public void Blocked(Guid blocker, Guid blocked, bool endedFriendship)
	{
		_blocks.Add((blocker, blocked));
		if (endedFriendship)
		{
			Ended(blocker, blocked);
		}
	}

	public void Deleted(Guid user, IReadOnlyCollection<Guid> friends) => _deleted[user] = [.. friends];

	/// <summary>How many times the client ended the friendship between the two users (either way).</summary>
	public int EndCount(Guid a, Guid b) => _ended.Count(pair => (pair.A == a && pair.B == b) || (pair.A == b && pair.B == a));

	/// <summary>Every notification a living user must have: both parties of an ended friendship, every friend of a
	/// deleted account. A deleted user's own notifications cannot be read, so they are not expected.</summary>
	public IEnumerable<(Guid Recipient, string Kind, Guid Other)> ExpectedNotifications() =>
		AllNotifications().Where(expected => !_deleted.ContainsKey(expected.Recipient));

	private IEnumerable<(Guid Recipient, string Kind, Guid Other)> AllNotifications()
	{
		foreach ((Guid a, Guid b) in _ended)
		{
			yield return (a, NotificationKinds.FriendshipEnded, b);
			yield return (b, NotificationKinds.FriendshipEnded, a);
		}

		foreach ((Guid user, Guid[] friends) in _deleted)
		{
			foreach (Guid friend in friends)
			{
				yield return (friend, NotificationKinds.FriendAccountDeleted, user);
			}
		}
	}
}
