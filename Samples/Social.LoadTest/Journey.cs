using System.Diagnostics;
using System.Net;
using System.Rests;
using System.Results;

using Social.Contracts;

namespace Social.LoadTest;

public sealed record StepResult(
	int Users, TimeSpan Elapsed, IReadOnlyList<EndpointStats> Endpoints, long Requests, long Retries, long Unexpected,
	IReadOnlyList<string> Failures, IReadOnlyList<string> Violations, TimeSpan Drained, double DeliveryP50, double DeliveryP95);

internal sealed record VirtualUser(int Index, Guid Id, string Name, string Token);

/// <summary>One step: every virtual user registers and signs in, requests about five users, answers its requests
/// (80 % accepted), browses, then some end a friendship (10 %), block someone (5 %) and delete their account (2 %).
/// Each phase runs all users at once; the next phase starts when the previous one is done.</summary>
internal sealed class Journey(IRestClient rest, int seed)
{
	public async Task<(Metrics Metrics, Ledger Ledger, VirtualUser[] Users, TimeSpan Elapsed)> RunAsync(int count, CancellationToken cancellationToken)
	{
		var metrics = new Metrics();
		var client = new SocialClient(rest, metrics);
		var ledger = new Ledger();
		long start = Stopwatch.GetTimestamp();
		string run = Guid.NewGuid().ToString("N")[..8];

		VirtualUser?[] registered = await Task.WhenAll(Enumerable.Range(0, count).Select(i => RegisterAsync(client, run, i, cancellationToken)));
		VirtualUser[] users = [.. registered.OfType<VirtualUser>()];

		await Task.WhenAll(users.Select(user => RequestAsync(client, ledger, user, users, cancellationToken)));
		await Task.WhenAll(users.Select(user => AnswerAsync(client, ledger, user, cancellationToken)));
		await Task.WhenAll(users.Select(user => BrowseAsync(client, user, cancellationToken)));
		await Task.WhenAll(users.Select(user => ChangeAsync(client, ledger, user, users, cancellationToken)));
		await Task.WhenAll(users.Where(user => Chance(user, 3, 0.02)).Select(user => DeleteAsync(client, ledger, user, cancellationToken)));

		return (metrics, ledger, users, Stopwatch.GetElapsedTime(start));
	}

	private Random RandomOf(VirtualUser user, int phase) => new(HashCode.Combine(seed, user.Index, phase));

	private bool Chance(VirtualUser user, int phase, double probability) => RandomOf(user, phase).NextDouble() < probability;

	private static async Task<VirtualUser?> RegisterAsync(SocialClient client, string run, int index, CancellationToken cancellationToken)
	{
		var body = new RegisterAccountBody($"user-{index}", $"u{index}-{run}@load.test", new DateOnly(1990, 1, 1).AddDays(index % 3000), "load-test-password");
		(HttpStatusCode created, Result account) = await client.SendAsync("POST /accounts", () => new RegisterRequest(body), cancellationToken);
		(HttpStatusCode signedIn, Result token) = await client.SendAsync("POST /auth/token", () => new TokenRequest(new TokenBody(body.Email, body.Password)), cancellationToken);
		if (created == HttpStatusCode.Created && signedIn == HttpStatusCode.OK
			&& account.GetObjectValue() is AccountDto dto && token.GetObjectValue() is TokenDto issued)
		{
			return new VirtualUser(index, dto.Id, dto.Name, issued.AccessToken);
		}

		client.Unexpected($"register {index}: {(int)created}/{(int)signedIn}");
		return null;
	}

	private async Task RequestAsync(SocialClient client, Ledger ledger, VirtualUser user, VirtualUser[] users, CancellationToken cancellationToken)
	{
		Random random = RandomOf(user, 1);
		foreach (VirtualUser target in Enumerable.Range(0, 5).Select(_ => users[random.Next(users.Length)]).Where(target => target.Id != user.Id).Distinct())
		{
			(HttpStatusCode status, _) = await client.SendAsync("POST /users/{id}/friend-request", () => new SendFriendRequest(target.Id, user.Token), cancellationToken);
			if (status == HttpStatusCode.NoContent)
			{
				ledger.Requested(user.Id, target.Id);
			}
			else if (status != HttpStatusCode.Conflict)
			{
				client.Unexpected($"request {user.Index}->{target.Index}: {(int)status}");
			}
		}
	}

	private async Task AnswerAsync(SocialClient client, Ledger ledger, VirtualUser user, CancellationToken cancellationToken)
	{
		Random random = RandomOf(user, 2);
		List<FriendRequestDto> incoming = await client.AllPagesAsync("GET /me/friend-requests",
			after => new ListFriendRequestsRequest(user.Token, FriendRequestDirections.Incoming, 100, after), 10, cancellationToken);
		foreach (FriendRequestDto request in incoming)
		{
			bool accept = random.NextDouble() < 0.8;
			(HttpStatusCode status, _) = accept
				? await client.SendAsync("POST /users/{id}/friend-request/accept", () => new AcceptFriendRequest(request.UserId, user.Token), cancellationToken)
				: await client.SendAsync("POST /users/{id}/friend-request/decline", () => new DeclineFriendRequest(request.UserId, user.Token), cancellationToken);
			if (status == HttpStatusCode.NoContent && accept)
			{
				ledger.Accepted(user.Id, request.UserId);
			}
			else if (status is not (HttpStatusCode.NoContent or HttpStatusCode.Conflict))
			{
				client.Unexpected($"answer {user.Index}<-{request.UserId}: {(int)status}");
			}
		}
	}

	private static async Task BrowseAsync(SocialClient client, VirtualUser user, CancellationToken cancellationToken)
	{
		_ = await client.AllPagesAsync("GET /users", after => new ListUsersRequest(user.Token, 50, after), 2, cancellationToken);
		_ = await client.AllPagesAsync("GET /me/notifications", after => new ListNotificationsRequest(user.Token, 50, after), 1, cancellationToken);
	}

	private async Task ChangeAsync(SocialClient client, Ledger ledger, VirtualUser user, VirtualUser[] users, CancellationToken cancellationToken)
	{
		Random random = RandomOf(user, 4);
		double roll = random.NextDouble();
		if (roll < 0.10)
		{
			List<FriendDto> friends = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 10, cancellationToken);
			if (friends.Count > 0)
			{
				FriendDto friend = friends[random.Next(friends.Count)];
				(HttpStatusCode status, _) = await client.SendAsync("DELETE /users/{id}/friendship", () => new EndFriendship(friend.Id, user.Token), cancellationToken);
				if (status == HttpStatusCode.NoContent)
				{
					ledger.Ended(user.Id, friend.Id);
				}
				else if (status != HttpStatusCode.Conflict)
				{
					client.Unexpected($"end {user.Index}-{friend.Id}: {(int)status}");
				}
			}
		}
		else if (roll < 0.15)
		{
			VirtualUser target = users[random.Next(users.Length)];
			if (target.Id != user.Id)
			{
				List<FriendDto> friends = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 10, cancellationToken);
				bool wereFriends = friends.Any(friend => friend.Id == target.Id);
				(HttpStatusCode status, _) = await client.SendAsync("PUT /users/{id}/block", () => new BlockUser(target.Id, user.Token), cancellationToken);
				if (status == HttpStatusCode.NoContent)
				{
					ledger.Blocked(user.Id, target.Id, wereFriends);
				}
				else
				{
					client.Unexpected($"block {user.Index}->{target.Index}: {(int)status}");
				}
			}
		}
	}

	private static async Task DeleteAsync(SocialClient client, Ledger ledger, VirtualUser user, CancellationToken cancellationToken)
	{
		List<FriendDto> friends = await client.AllPagesAsync("GET /me/friends", after => new ListFriendsRequest(user.Token, 100, after), 10, cancellationToken);
		(HttpStatusCode status, _) = await client.SendAsync("DELETE /me", () => new DeleteMeRequest(user.Token), cancellationToken);
		if (status == HttpStatusCode.NoContent)
		{
			ledger.Deleted(user.Id, [.. friends.Select(friend => friend.Id)]);
		}
		else
		{
			client.Unexpected($"delete {user.Index}: {(int)status}");
		}
	}
}
