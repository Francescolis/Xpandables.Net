using System.Globalization;
using System.Net.Http.Headers;
using System.Rests;

using Social.Contracts;

using static System.Rests.RestSettings;

namespace Social.LoadTest;

[RestPost("/accounts", IsSecured = false)]
internal sealed partial record RegisterRequest(RegisterAccountBody Body) : IRestRequestResult<AccountDto>, IRestString
{
	public object GetStringContent() => Body;
}

[RestPost("/auth/token", IsSecured = false)]
internal sealed partial record TokenRequest(TokenBody Body) : IRestRequestResult<TokenDto>, IRestString
{
	public object GetStringContent() => Body;
}

/// <summary>A bearer request on <c>/users/{id}...</c>.</summary>
internal abstract partial record UserAction(Guid Id, string Token) : IRestPathString, IRestBasicAuthentication
{
	public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = Id.ToString() };
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

[RestPost("/users/{id}/friend-request", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record SendFriendRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestPost("/users/{id}/friend-request/accept", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record AcceptFriendRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestPost("/users/{id}/friend-request/decline", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record DeclineFriendRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestDelete("/users/{id}/friendship", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record EndFriendship(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestPut("/users/{id}/block", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record BlockUser(Guid Id, string Token) : UserAction(Id, Token), IRestRequest;

[RestGet("/users/{id}", Location = Location.Path | Location.BasicAuth)]
internal sealed partial record GetUserRequest(Guid Id, string Token) : UserAction(Id, Token), IRestRequestResult<UserDto>;

[RestGet("/me", Location = Location.BasicAuth)]
internal sealed partial record GetMeRequest(string Token) : IRestRequestResult<AccountDto>, IRestBasicAuthentication
{
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

[RestDelete("/me", Location = Location.BasicAuth)]
internal sealed partial record DeleteMeRequest(string Token) : IRestRequest, IRestBasicAuthentication
{
	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

/// <summary>A bearer, keyset-paged list.</summary>
internal abstract partial record PageRequest(string Token, int PageSize, string? After, string? Direction = null)
	: IRestQueryString, IRestBasicAuthentication
{
	public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?>
	{
		["pageSize"] = PageSize.ToString(CultureInfo.InvariantCulture),
		["after"] = After,
		["direction"] = Direction,
	};

	public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

[RestGet("/users", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListUsersRequest(string Token, int PageSize, string? After)
	: PageRequest(Token, PageSize, After), IRestRequestStreamPaged<UserDto>;

[RestGet("/me/friends", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListFriendsRequest(string Token, int PageSize, string? After)
	: PageRequest(Token, PageSize, After), IRestRequestStreamPaged<FriendDto>;

[RestGet("/me/friend-requests", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListFriendRequestsRequest(string Token, string Direction, int PageSize, string? After)
	: PageRequest(Token, PageSize, After, Direction), IRestRequestStreamPaged<FriendRequestDto>;

[RestGet("/me/notifications", Location = Location.Query | Location.BasicAuth)]
internal sealed partial record ListNotificationsRequest(string Token, int PageSize, string? After)
	: PageRequest(Token, PageSize, After), IRestRequestStreamPaged<NotificationDto>;
