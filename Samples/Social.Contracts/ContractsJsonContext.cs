using System.Text.Json;
using System.Text.Json.Serialization;

namespace Social.Contracts;

/// <summary>JSON metadata of the contracts, shared by the API and the load client.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RegisterAccountBody))]
[JsonSerializable(typeof(AccountDto))]
[JsonSerializable(typeof(TokenBody))]
[JsonSerializable(typeof(TokenDto))]
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(FriendDto))]
[JsonSerializable(typeof(FriendRequestDto))]
[JsonSerializable(typeof(NotificationDto))]
public sealed partial class ContractsJsonContext : JsonSerializerContext;
