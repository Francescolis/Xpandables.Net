using System.Collections.Concurrent;
using System.Net;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>The invariants after a step, once the outbox is drained: each living user's notifications are exactly the
/// ones the ledger implies; blocked and ended pairs are neither friends nor pending; no list shows a deleted account;
/// a blocker is invisible to the blocked user; a deleted account's token is refused.</summary>
internal sealed class Verifier(SocialClient client)
{
	public async Task<List<string>> VerifyAsync(VirtualUser[] users, Ledger ledger, CancellationToken cancellationToken)
	{
		var violations = new ConcurrentBag<string>();
		HashSet<Guid> deleted = [.. ledger.DeletedUsers];
		VirtualUser[] living = [.. users.Where(user => !deleted.Contains(user.Id))];
		Dictionary<Guid, VirtualUser> byId = users.ToDictionary(user => user.Id);
		var options = new ParallelOptions { MaxDegreeOfParallelism = 128, CancellationToken = cancellationToken };
		IReadOnlyDictionary<(Guid Recipient, string Kind, Guid Other), int> expected = ledger.ExpectedNotifications();

		var friends = new ConcurrentDictionary<Guid, HashSet<Guid>>();
		var pending = new ConcurrentDictionary<Guid, HashSet<Guid>>();
		await Parallel.ForEachAsync(living, options, async (user, ct) =>
		{
			List<NotificationDto> notes = await client.AllPagesAsync("GET /me/notifications",
				after => new ListNotificationsRequest(user.Token, 100, after), 100, ct);
			Dictionary<(string Kind, Guid Other), int> actual = notes.GroupBy(n => (n.Kind, n.OtherUserId)).ToDictionary(g => g.Key, g => g.Count());
			foreach (((Guid recipient, string kind, Guid other), int count) in expected.Where(e => e.Key.Recipient == user.Id))
			{
				if (actual.GetValueOrDefault((kind, other)) != count)
				{
					violations.Add($"user {user.Index} has {actual.GetValueOrDefault((kind, other))} {kind} from {Index(other)}, expects {count}");
				}
			}

			foreach (((string kind, Guid other), int count) in actual.Where(a => !expected.ContainsKey((user.Id, a.Key.Kind, a.Key.Other))))
			{
				violations.Add($"user {user.Index} has {count} unexpected {kind} from {Index(other)}");
			}

			List<FriendDto> list = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 100, ct);
			List<FriendRequestDto> incoming = await client.AllPagesAsync("GET /me/friend-requests",
				after => new ListFriendRequestsRequest(user.Token, FriendRequestDirections.Incoming, 100, after), 100, ct);
			List<FriendRequestDto> outgoing = await client.AllPagesAsync("GET /me/friend-requests",
				after => new ListFriendRequestsRequest(user.Token, FriendRequestDirections.Outgoing, 100, after), 100, ct);
			friends[user.Id] = [.. list.Select(f => f.Id)];
			pending[user.Id] = [.. incoming.Concat(outgoing).Select(r => r.UserId)];
		});

		foreach (VirtualUser user in living)
		{
			if (friends[user.Id].Overlaps(deleted) || pending[user.Id].Overlaps(deleted))
			{
				violations.Add($"user {user.Index} still lists a deleted account");
			}
		}

		// A block ends a friendship or a pending request; an ended friendship stays ended (none forms after the answers).
		foreach ((Guid blocker, Guid blocked) in ledger.Blocks.Where(b => !deleted.Contains(b.Blocker) && !deleted.Contains(b.Blocked)))
		{
			if (friends[blocker].Contains(blocked) || friends[blocked].Contains(blocker) || pending[blocker].Contains(blocked) || pending[blocked].Contains(blocker))
			{
				violations.Add($"block {Index(blocker)}->{Index(blocked)} left a friendship or a request");
			}
		}

		foreach ((Guid low, Guid high) in ledger.EndedPairs.Where(p => !deleted.Contains(p.Low) && !deleted.Contains(p.High)))
		{
			if (friends[low].Contains(high) || friends[high].Contains(low))
			{
				violations.Add($"ended friendship {Index(low)}-{Index(high)} is still listed");
			}
		}

		// Blocks: the blocker is invisible to the blocked user (direct read for every block, the full list for 50).
		(Guid Blocker, Guid Blocked)[] blocks = [.. ledger.Blocks.Where(b => !deleted.Contains(b.Blocker) && !deleted.Contains(b.Blocked))];
		await Parallel.ForEachAsync(blocks, options, async (block, ct) =>
		{
			(HttpStatusCode status, _) = await client.SendAsync("GET /users/{id}", () => new GetUserRequest(block.Blocker, byId[block.Blocked].Token), ct);
			if (status != HttpStatusCode.NotFound)
			{
				violations.Add($"user {Index(block.Blocked)} sees its blocker {Index(block.Blocker)} ({(int)status})");
			}
		});

		await Parallel.ForEachAsync(blocks.Take(50), options, async (block, ct) =>
		{
			List<UserDto> visible = await client.AllPagesAsync("GET /users", after => new ListUsersRequest(byId[block.Blocked].Token, 100, after), 1000, ct);
			if (visible.Any(user => user.Id == block.Blocker))
			{
				violations.Add($"user {Index(block.Blocked)} lists its blocker {Index(block.Blocker)}");
			}
		});

		// Deleted accounts: tokens refused, invisible to others.
		VirtualUser? observer = living.FirstOrDefault();
		await Parallel.ForEachAsync(deleted, options, async (gone, ct) =>
		{
			(HttpStatusCode me, _) = await client.SendAsync("GET /me", () => new GetMeRequest(byId[gone].Token), ct);
			if (me != HttpStatusCode.Unauthorized)
			{
				violations.Add($"deleted user {Index(gone)} still authenticates ({(int)me})");
			}

			if (observer is not null)
			{
				(HttpStatusCode seen, _) = await client.SendAsync("GET /users/{id}", () => new GetUserRequest(gone, observer.Token), ct);
				if (seen != HttpStatusCode.NotFound)
				{
					violations.Add($"deleted user {Index(gone)} is still visible ({(int)seen})");
				}
			}
		});

		return [.. violations];

		string Index(Guid id) => byId.TryGetValue(id, out VirtualUser? user) ? user.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) : id.ToString();
	}
}
