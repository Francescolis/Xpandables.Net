using System.Collections.Concurrent;
using System.Net;

using Social.Contracts;

namespace Social.LoadTest;

/// <summary>The invariants after a step, once the outbox is delivered.</summary>
internal sealed class Verifier(SocialClient client)
{
	private static readonly ParallelOptions s_parallel = new() { MaxDegreeOfParallelism = 128 };

	public async Task<(List<string> Violations, double DeliveryP50, double DeliveryP95)> VerifyAsync(
		VirtualUser[] users, Ledger ledger, CancellationToken cancellationToken)
	{
		var violations = new ConcurrentBag<string>();
		HashSet<Guid> deleted = [.. ledger.DeletedUsers];
		VirtualUser[] living = [.. users.Where(user => !deleted.Contains(user.Id))];
		Dictionary<Guid, VirtualUser> byId = users.ToDictionary(user => user.Id);
		var options = new ParallelOptions { MaxDegreeOfParallelism = s_parallel.MaxDegreeOfParallelism, CancellationToken = cancellationToken };

		// Notifications: poll until every expected one is there, 60 seconds at most; record how late each arrived.
		var missing = new ConcurrentDictionary<Guid, List<(string Kind, Guid Other)>>(ledger.ExpectedNotifications()
			.GroupBy(e => e.Recipient)
			.ToDictionary(g => g.Key, g => g.Select(e => (e.Kind, e.Other)).ToList()));
		var delays = new ConcurrentBag<double>();
		var duplicated = new ConcurrentDictionary<Guid, byte>();
		DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(60);
		while (!missing.IsEmpty && DateTimeOffset.UtcNow < deadline)
		{
			await Parallel.ForEachAsync(missing.ToArray(), options, async (entry, ct) =>
			{
				(Guid recipient, List<(string Kind, Guid Other)> wanted) = entry;
				List<NotificationDto> notes = await client.AllPagesAsync("GET /me/notifications",
					after => new ListNotificationsRequest(byId[recipient].Token, 100, after), 20, ct);
				if (notes.GroupBy(n => (n.Kind, n.OtherUserId)).Any(g => g.Key.Kind == NotificationKinds.FriendshipEnded && g.Count() > ledger.EndCount(recipient, g.Key.OtherUserId)))
				{
					duplicated[recipient] = 0;
				}

				if (wanted.All(w => notes.Any(n => n.Kind == w.Kind && n.OtherUserId == w.Other)))
				{
					DateTimeOffset now = DateTimeOffset.UtcNow;
					foreach (NotificationDto note in notes)
					{
						delays.Add((now - note.OccurredOn).TotalMilliseconds);
					}

					_ = missing.TryRemove(recipient, out _);
				}
			});

			if (!missing.IsEmpty)
			{
				await Task.Delay(1000, cancellationToken);
			}
		}

		foreach ((Guid recipient, List<(string Kind, Guid Other)> wanted) in missing)
		{
			violations.Add($"user {byId[recipient].Index} misses {string.Join(", ", wanted.Select(w => w.Kind))}");
		}

		foreach (Guid recipient in duplicated.Keys)
		{
			violations.Add($"duplicate friendship-ended notification for user {byId[recipient].Index}");
		}

		// Friendships symmetric; no pair pending both ways.
		var friends = new ConcurrentDictionary<Guid, HashSet<Guid>>();
		var outgoing = new ConcurrentDictionary<Guid, HashSet<Guid>>();
		await Parallel.ForEachAsync(living, options, async (user, ct) =>
		{
			List<FriendDto> list = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 100, ct);
			List<FriendRequestDto> sent = await client.AllPagesAsync("GET /me/friend-requests",
				after => new ListFriendRequestsRequest(user.Token, FriendRequestDirections.Outgoing, 100, after), 100, ct);
			friends[user.Id] = [.. list.Select(f => f.Id)];
			outgoing[user.Id] = [.. sent.Select(r => r.UserId)];
		});

		foreach ((Guid user, HashSet<Guid> theirs) in friends)
		{
			foreach (Guid friend in theirs.Where(friend => friends.TryGetValue(friend, out HashSet<Guid>? back) && !back.Contains(user)))
			{
				violations.Add($"friendship {byId[user].Index}-{byId[friend].Index} is one-sided");
			}

			if (theirs.Overlaps(deleted))
			{
				violations.Add($"user {byId[user].Index} still lists a deleted friend");
			}
		}

		foreach ((Guid user, HashSet<Guid> sent) in outgoing)
		{
			foreach (Guid other in sent.Where(other => outgoing.TryGetValue(other, out HashSet<Guid>? back) && back.Contains(user)))
			{
				violations.Add($"requests pending both ways between {byId[user].Index} and {byId[other].Index}");
			}
		}

		// Blocks: the blocker is invisible to the blocked user (direct read for every block, the full list for 50).
		(Guid Blocker, Guid Blocked)[] blocks = [.. ledger.Blocks.Where(b => !deleted.Contains(b.Blocker) && !deleted.Contains(b.Blocked))];
		await Parallel.ForEachAsync(blocks, options, async (block, ct) =>
		{
			(HttpStatusCode status, _) = await client.SendAsync("GET /users/{id}", () => new GetUserRequest(block.Blocker, byId[block.Blocked].Token), ct);
			if (status != HttpStatusCode.NotFound)
			{
				violations.Add($"user {byId[block.Blocked].Index} sees its blocker {byId[block.Blocker].Index} ({(int)status})");
			}
		});

		await Parallel.ForEachAsync(blocks.Take(50), options, async (block, ct) =>
		{
			List<UserDto> visible = await client.AllPagesAsync("GET /users", after => new ListUsersRequest(byId[block.Blocked].Token, 100, after), 1000, ct);
			if (visible.Any(user => user.Id == block.Blocker))
			{
				violations.Add($"user {byId[block.Blocked].Index} lists its blocker {byId[block.Blocker].Index}");
			}
		});

		// Deleted accounts: tokens refused, invisible to others.
		VirtualUser? observer = living.FirstOrDefault();
		await Parallel.ForEachAsync(deleted, options, async (gone, ct) =>
		{
			(HttpStatusCode me, _) = await client.SendAsync("GET /me", () => new GetMeRequest(byId[gone].Token), ct);
			if (me != HttpStatusCode.Unauthorized)
			{
				violations.Add($"deleted user {byId[gone].Index} still authenticates ({(int)me})");
			}

			if (observer is not null)
			{
				(HttpStatusCode seen, _) = await client.SendAsync("GET /users/{id}", () => new GetUserRequest(gone, observer.Token), ct);
				if (seen != HttpStatusCode.NotFound)
				{
					violations.Add($"deleted user {byId[gone].Index} is still visible ({(int)seen})");
				}
			}
		});

		double[] sorted = [.. delays.Order()];
		return ([.. violations], Metrics.Percentile(sorted, 0.50), Metrics.Percentile(sorted, 0.95));
	}
}
