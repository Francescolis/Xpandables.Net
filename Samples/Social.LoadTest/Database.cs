using Npgsql;

namespace Social.LoadTest;

/// <summary>Empties the API's tables before a step, so each step starts from the same state.</summary>
internal static class Database
{
	public static async Task ResetAsync(string connectionString, CancellationToken cancellationToken)
	{
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);
		await using NpgsqlCommand command = dataSource.CreateCommand("""
			TRUNCATE "Social"."Users", "Social"."Friendships", "Social"."Blocks", "Social"."Notifications",
				"Event"."EventDomain", "Event"."EventOutbox", "Event"."EventInbox", "Event"."EventSnapshot"
			""");
		_ = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
	}
}
