using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Social.Contracts;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class QueryTests(ApiFixture api)
{
	private readonly ApiClient _client = new(api.CreateClient());

	private async Task<(List<T> Items, string? Next)> PageAsync<T>(string path, string token, JsonTypeInfo<List<T>> info)
	{
		using HttpRequestMessage request = _client.Authorized(HttpMethod.Get, path, token);
		using HttpResponseMessage response = await _client.Http.SendAsync(request);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		string? next = page.RootElement.GetProperty("pagination").GetProperty("ContinuationToken").GetString();
		return (page.RootElement.GetProperty("items").Deserialize(info)!, next);
	}

	private async Task<List<UserDto>> AllUsersAsync(string token)
	{
		List<UserDto> all = [];
		string? after = null;
		do
		{
			(List<UserDto> items, string? next) = await PageAsync(
				$"/users?pageSize=100{(after is null ? "" : "&after=" + after)}", token, ContractsJsonContext.Default.ListUserDto);
			all.AddRange(items);
			after = next;
		}
		while (after is not null);
		return all;
	}

	[Fact]
	public async Task Users_ListsOthers_NotMe_NotThoseWhoBlockedMe()
	{
		(AccountDto me, string meToken) = await _client.SignUpAsync();
		(AccountDto friendly, _) = await _client.SignUpAsync();
		(AccountDto blocker, string blockerToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Put, $"/users/{me.Id}/block", blockerToken));

		List<UserDto> users = await AllUsersAsync(meToken);

		Assert.Contains(users, user => user.Id == friendly.Id);
		Assert.DoesNotContain(users, user => user.Id == me.Id);
		Assert.DoesNotContain(users, user => user.Id == blocker.Id);
		Assert.Equal(HttpStatusCode.NotFound, await _client.SendAsync(HttpMethod.Get, $"/users/{blocker.Id}", meToken));
		Assert.Equal(HttpStatusCode.OK, await _client.SendAsync(HttpMethod.Get, $"/users/{friendly.Id}", meToken));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(101)]
	public async Task Users_PageSizeOutOfRange_Is400(int pageSize)
	{
		(_, string token) = await _client.SignUpAsync();

		Assert.Equal(HttpStatusCode.BadRequest, await _client.SendAsync(HttpMethod.Get, $"/users?pageSize={pageSize}", token));
	}

	[Fact]
	public async Task Users_AfterTheLastId_IsAnEmptyPage()
	{
		(_, string token) = await _client.SignUpAsync();

		(List<UserDto> items, string? next) = await PageAsync(
			$"/users?after={Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff")}", token, ContractsJsonContext.Default.ListUserDto);

		Assert.Empty(items);
		Assert.Null(next);
	}

	[Fact]
	public async Task FriendsAndRequests_AreListedOnBothSides()
	{
		(AccountDto a, string aToken) = await _client.SignUpAsync();
		(AccountDto b, string bToken) = await _client.SignUpAsync();
		(AccountDto c, string cToken) = await _client.SignUpAsync();
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{a.Id}/friend-request/accept", bToken));
		Assert.Equal(HttpStatusCode.NoContent, await _client.SendAsync(HttpMethod.Post, $"/users/{a.Id}/friend-request", cToken));

		(List<FriendDto> aFriends, _) = await PageAsync("/me/friends", aToken, ContractsJsonContext.Default.ListFriendDto);
		(List<FriendDto> bFriends, _) = await PageAsync("/me/friends", bToken, ContractsJsonContext.Default.ListFriendDto);
		(List<FriendRequestDto> incoming, _) = await PageAsync("/me/friend-requests?direction=incoming", aToken, ContractsJsonContext.Default.ListFriendRequestDto);
		(List<FriendRequestDto> outgoing, _) = await PageAsync("/me/friend-requests?direction=outgoing", cToken, ContractsJsonContext.Default.ListFriendRequestDto);

		Assert.Equal(b.Id, Assert.Single(aFriends).Id);
		Assert.Equal(a.Id, Assert.Single(bFriends).Id);
		Assert.Equal(c.Id, Assert.Single(incoming).UserId);
		Assert.Equal(a.Id, Assert.Single(outgoing).UserId);
	}
}
