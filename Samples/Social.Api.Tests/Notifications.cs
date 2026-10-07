using System.Text.Json;

using Social.Contracts;

namespace Social.Api.Tests;

internal static class Notifications
{
	/// <summary>Reads the caller's notifications once: they are written in the transaction of the action that raised
	/// them, so they are there as soon as its request returns.</summary>
	public static async Task<IReadOnlyList<NotificationDto>> ReadAsync(ApiClient client, string token)
	{
		using HttpRequestMessage request = client.Authorized(HttpMethod.Get, "/me/notifications?pageSize=100", token);
		using HttpResponseMessage response = await client.Http.SendAsync(request);
		_ = response.EnsureSuccessStatusCode();
		using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
		return page.RootElement.GetProperty("items").Deserialize(ContractsJsonContext.Default.ListNotificationDto)!;
	}
}
