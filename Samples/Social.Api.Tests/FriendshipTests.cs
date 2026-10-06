using System.Net;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class FriendshipTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	private Task<HttpStatusCode> Act(HttpMethod method, string path, string token) => _client.SendAsync(method, path, token);

	[Fact]
	public async Task Request_Accept_End_NotifiesEachStep_AndBothOnTheEnd()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		await Notifications.WaitForAsync(_client, bToken, n => n.Any(x => x.Kind == NotificationKinds.FriendRequestReceived && x.OtherUserId == a.Id));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));
		await Notifications.WaitForAsync(_client, aToken, n => n.Any(x => x.Kind == NotificationKinds.FriendRequestAccepted && x.OtherUserId == b.Id));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Delete, $"/users/{b.Id}/friendship", aToken));

		IReadOnlyList<NotificationDto> forA = await Notifications.WaitForAsync(_client, aToken, n => n.Any(x => x.Kind == NotificationKinds.FriendshipEnded));
		IReadOnlyList<NotificationDto> forB = await Notifications.WaitForAsync(_client, bToken, n => n.Any(x => x.Kind == NotificationKinds.FriendshipEnded));
		Assert.Contains(forA, x => x.Kind == NotificationKinds.FriendshipEnded && x.OtherUserId == b.Id && x.OtherUserName == b.Name);
		Assert.Contains(forB, x => x.Kind == NotificationKinds.FriendshipEnded && x.OtherUserId == a.Id);
		Assert.Single(forB, x => x.Kind == NotificationKinds.FriendshipEnded);
	}

	[Fact]
	public async Task Request_WhileTheReverseIsPending_Is409()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));

		Assert.Equal(HttpStatusCode.Conflict, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
	}

	[Fact]
	public async Task Yourself_Is400_UnknownUser_Is404()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Put, $"/users/{a.Id}/block", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Delete, $"/users/{a.Id}/friendship", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/decline", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Delete, $"/users/{a.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.BadRequest, await Act(HttpMethod.Delete, $"/users/{a.Id}/block", aToken));
		Assert.Equal(HttpStatusCode.NotFound, await Act(HttpMethod.Post, $"/users/{Guid.CreateVersion7()}/friend-request", aToken));
	}

	[Fact]
	public async Task Block_HidesTheBlocker_AndEndsTheFriendship_WithoutRevealingIt()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Put, $"/users/{b.Id}/block", aToken));

		Assert.Equal(HttpStatusCode.NotFound, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
		Assert.Equal(HttpStatusCode.Conflict, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		IReadOnlyList<NotificationDto> forB = await Notifications.WaitForAsync(_client, bToken, n => n.Any(x => x.Kind == NotificationKinds.FriendshipEnded));
		Assert.Contains(forB, x => x.Kind == NotificationKinds.FriendshipEnded && x.OtherUserId == a.Id);
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Delete, $"/users/{b.Id}/block", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
	}

	[Fact]
	public async Task SimultaneousRequests_OnePending_NoServerError()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();

		HttpStatusCode[] statuses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => i % 2 == 0
			? Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken)
			: Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken)));

		Assert.DoesNotContain(statuses, status => (int)status >= 500);
		Assert.Single(statuses, status => status == HttpStatusCode.NoContent);
		Assert.All(statuses.Where(status => status != HttpStatusCode.NoContent), status => Assert.Equal(HttpStatusCode.Conflict, status));
	}

	[Fact]
	public async Task AcceptRacingCancel_OneWins_NoServerError()
	{
		for (int round = 0; round < 10; round++)
		{
			(AccountDto a, string aToken) = await _client.SignUpAsync();
			(AccountDto b, string bToken) = await _client.SignUpAsync();
			Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));

			HttpStatusCode[] statuses = await Task.WhenAll(
				Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken),
				Act(HttpMethod.Delete, $"/users/{b.Id}/friend-request", aToken));

			Assert.DoesNotContain(statuses, status => (int)status >= 500);
			Assert.Single(statuses, status => status == HttpStatusCode.NoContent);
		}
	}

	[Fact]
	public async Task Pair_PastTheSnapshotFrequency_KeepsItsState()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		for (int round = 0; round < 26; round++)
		{
			Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
			Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Delete, $"/users/{b.Id}/friend-request", aToken));
		}

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.Conflict, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));
		Assert.Equal(HttpStatusCode.Conflict, await Act(HttpMethod.Post, $"/users/{a.Id}/friend-request", bToken));
	}

	[Fact]
	public async Task Notifications_MarkRead_SetsReadOn()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		await Notifications.WaitForAsync(_client, bToken, n => n.Count == 1);

		Assert.Equal(HttpStatusCode.NoContent, await Act(HttpMethod.Post, "/me/notifications/read", bToken));

		IReadOnlyList<NotificationDto> read = await Notifications.WaitForAsync(_client, bToken, n => n.All(x => x.ReadOn is not null));
		Assert.All(read, x => Assert.NotNull(x.ReadOn));
	}
}
