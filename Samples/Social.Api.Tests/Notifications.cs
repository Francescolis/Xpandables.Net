using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

internal static class Notifications
{
	/// <summary>Reads the caller's notifications until <paramref name="done"/> holds (the outbox is delivered by the
	/// scheduler, a second or so after the commit), 15 seconds at most.</summary>
	public static async Task<IReadOnlyList<NotificationDto>> WaitForAsync(
		ApiClient client, string token, Func<IReadOnlyList<NotificationDto>, bool> done)
	{
		IReadOnlyList<NotificationDto> notifications = [];
		for (int attempt = 0; attempt < 30; attempt++)
		{
			using HttpRequestMessage request = client.Authorized(HttpMethod.Get, "/me/notifications?pageSize=100", token);
			using HttpResponseMessage response = await client.Http.SendAsync(request);
			_ = response.EnsureSuccessStatusCode();
			using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
			notifications = page.RootElement.GetProperty("items").Deserialize(ContractsJsonContext.Default.ListNotificationDto)!;
			if (done(notifications))
			{
				return notifications;
			}

			await Task.Delay(500);
		}

		return notifications;
	}
}
