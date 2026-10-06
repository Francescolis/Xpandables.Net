using System.Net;

using Npgsql;

namespace Social.Api.Tests;

[Collection("api")]
public sealed class BootstrapTests(ApiFixture api)
{
	[Fact]
	public async Task Health_IsHealthy()
	{
		using HttpClient client = api.CreateClient();

		using HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative));

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
	}

	[Theory]
	[InlineData("Social", "Users")]
	[InlineData("Social", "Friendships")]
	[InlineData("Social", "Blocks")]
	[InlineData("Social", "Notifications")]
	[InlineData("Event", "EventDomain")]
	[InlineData("Event", "EventOutbox")]
	public async Task Schema_IsCreatedAtStartup(string schema, string table)
	{
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(api.ConnectionString);
		await using NpgsqlCommand command = dataSource.CreateCommand(
			"SELECT count(*) FROM information_schema.tables WHERE table_schema = $1 AND table_name = $2");
		command.Parameters.AddWithValue(schema);
		command.Parameters.AddWithValue(table);

		Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
	}
}
