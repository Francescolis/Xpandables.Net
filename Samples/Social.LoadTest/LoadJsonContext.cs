using System.Text.Json;
using System.Text.Json.Serialization;

using Social.Contracts;

namespace Social.LoadTest;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RegisterAccountBody))]
[JsonSerializable(typeof(AccountDto))]
[JsonSerializable(typeof(TokenBody))]
[JsonSerializable(typeof(TokenDto))]
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(FriendDto))]
[JsonSerializable(typeof(FriendRequestDto))]
[JsonSerializable(typeof(NotificationDto))]
internal sealed partial class LoadJsonContext : JsonSerializerContext;
