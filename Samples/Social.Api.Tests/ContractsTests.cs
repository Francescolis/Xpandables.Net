using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

public sealed class ContractsTests
{
	[Fact]
	public void Dtos_RoundTrip_InCamelCase()
	{
		var notification = new NotificationDto(
			Guid.CreateVersion7(), NotificationKinds.FriendshipEnded, Guid.CreateVersion7(), "Ada",
			new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero), null);

		string json = JsonSerializer.Serialize(notification, ContractsJsonContext.Default.NotificationDto);
		NotificationDto? back = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.NotificationDto);

		Assert.Contains("\"otherUserName\":\"Ada\"", json, StringComparison.Ordinal);
		Assert.Equal(notification, back);
	}

	[Fact]
	public void RegisterBody_CarriesTheBirthDateAsADate()
	{
		string json = JsonSerializer.Serialize(
			new RegisterAccountBody("Ada", "ada@x.com", new DateOnly(1990, 1, 2), "secret-pw"),
			ContractsJsonContext.Default.RegisterAccountBody);

		Assert.Contains("\"birthDate\":\"1990-01-02\"", json, StringComparison.Ordinal);
	}
}
