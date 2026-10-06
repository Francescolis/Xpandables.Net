using System.Net;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class DeletionTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	[Fact]
	public async Task Delete_NotifiesFriends_RemovesEverything_AndRefusesTheToken()
	{
		(AccountDto gone, string goneToken) = await _client.SignUpAsync();
		(AccountDto friend, string friendToken) = await _client.SignUpAsync();
		(AccountDto pending, string pendingToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{friend.Id}/friend-request", goneToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request/accept", friendToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request", pendingToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Put, $"/users/{pending.Id}/block", goneToken));

		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Delete, "/me", goneToken));

		IReadOnlyList<NotificationDto> forFriend = await Notifications.WaitForAsync(_client, friendToken,
			n => n.Any(x => x.Kind == NotificationKinds.FriendAccountDeleted));
		Assert.Contains(forFriend, x => x.Kind == NotificationKinds.FriendAccountDeleted && x.OtherUserId == gone.Id && x.OtherUserName == gone.Name);
		Assert.Equal(HttpStatusCode.Unauthorized, await _client.SendAsync(HttpMethod.Get, "/me", goneToken));
		Assert.Equal(HttpStatusCode.NotFound, await _client.SendAsync(HttpMethod.Get, $"/users/{gone.Id}", friendToken));
		Assert.Equal(HttpStatusCode.NotFound, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request", pendingToken));
		Assert.Equal(HttpStatusCode.OK, await _client.SendAsync(HttpMethod.Get, "/me", friendToken));
	}

	[Fact]
	public async Task Delete_Twice_SecondIs401()
	{
		(_, string token) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Delete, "/me", token));
		Assert.Equal(HttpStatusCode.Unauthorized, await _client.SendAsync(HttpMethod.Delete, "/me", token));
	}
}
