using System.Results;
using System.Text.Json;
using System.Text.Json.Serialization;

using Social.Api.Domain;

namespace Social.Api;

/// <summary>JSON metadata of the HTTP payloads, of every Result an endpoint declares, and of every stored event and
/// snapshot (the event store serializes by runtime type through the same context).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Social.Api.Features.Accounts.RegisterAccount))]
[JsonSerializable(typeof(Social.Api.Features.Accounts.IssueToken))]
[JsonSerializable(typeof(Social.Contracts.AccountDto))]
[JsonSerializable(typeof(Social.Contracts.TokenDto))]
[JsonSerializable(typeof(Result<Social.Contracts.AccountDto>))]
[JsonSerializable(typeof(Result<Social.Contracts.TokenDto>))]
[JsonSerializable(typeof(AccountRegistered))]
[JsonSerializable(typeof(AccountDeleted))]
[JsonSerializable(typeof(FriendRequested))]
[JsonSerializable(typeof(FriendRequestAccepted))]
[JsonSerializable(typeof(FriendRequestDeclined))]
[JsonSerializable(typeof(FriendRequestCancelled))]
[JsonSerializable(typeof(FriendshipEnded))]
[JsonSerializable(typeof(UserBlocked))]
[JsonSerializable(typeof(UserUnblocked))]
[JsonSerializable(typeof(PairDissolved))]
[JsonSerializable(typeof(FriendshipMemento))]
[JsonSerializable(typeof(Social.Api.Notifications.NotificationRaised))]
[JsonSerializable(typeof(Social.Contracts.NotificationDto))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.NotificationDto>))]
[JsonSerializable(typeof(Social.Contracts.UserDto))]
[JsonSerializable(typeof(Social.Contracts.FriendDto))]
[JsonSerializable(typeof(Social.Contracts.FriendRequestDto))]
[JsonSerializable(typeof(Result<Social.Contracts.UserDto>))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.UserDto>))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.FriendDto>))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<Social.Contracts.FriendRequestDto>))]
internal sealed partial class SocialJsonContext : JsonSerializerContext;
