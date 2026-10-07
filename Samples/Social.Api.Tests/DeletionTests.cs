using System.Net;

using Microsoft.AspNetCore.Mvc.Testing;

using Npgsql;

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

		IReadOnlyList<NotificationDto> forFriend = await Notifications.ReadAsync(_client, friendToken);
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

	private async Task<long> CountAsync(string sql, Guid id)
	{
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(api.ConnectionString);
		await using NpgsqlCommand command = dataSource.CreateCommand(sql);
		command.Parameters.AddWithValue(id);
		return (long)(await command.ExecuteScalarAsync())!;
	}

	[Fact]
	public async Task DeleteRacingRequests_LeavesNothingOfTheDeletedAccount()
	{
		for (int round = 0; round < 20; round++)
		{
			(AccountDto gone, string goneToken) = await _client.SignUpAsync();
			(AccountDto other, string otherToken) = await _client.SignUpAsync();

			HttpStatusCode[] statuses = await Task.WhenAll(
				_client.SendAsync(HttpMethod.Delete, "/me", goneToken),
				_client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request", otherToken),
				_client.SendAsync(HttpMethod.Post, $"/users/{other.Id}/friend-request", goneToken));

			Assert.DoesNotContain(statuses, status => (int)status >= 500);
			Assert.Equal(0, await CountAsync("""SELECT count(*) FROM "Social"."Friendships" WHERE "UserLow" = $1 OR "UserHigh" = $1""", gone.Id));
		}
	}

	[Fact]
	public async Task DeletedAccountToken_IsRefused_AfterARestart()
	{
		(_, string token) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Delete, "/me", token));

		await using var restarted = new WebApplicationFactory<Program>();
		var client = new ApiClient(restarted.CreateClient());

		Assert.Equal(HttpStatusCode.Unauthorized, await client.SendAsync(HttpMethod.Get, "/users", token));
	}

	[Fact]
	public async Task Delete_PurgesTheAccountsNotifications()
	{
		(AccountDto gone, string goneToken) = await _client.SignUpAsync();
		(AccountDto friend, string friendToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{friend.Id}/friend-request", goneToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{gone.Id}/friend-request/accept", friendToken));
		Assert.Single(await Notifications.ReadAsync(_client, goneToken));

		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Delete, "/me", goneToken));

		Assert.Equal(0, await CountAsync("""SELECT count(*) FROM "Social"."Notifications" WHERE "UserId" = $1""", gone.Id));
	}
}
