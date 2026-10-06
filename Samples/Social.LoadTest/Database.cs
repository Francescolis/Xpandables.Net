using System.Diagnostics;

using Npgsql;

namespace Social.LoadTest;

/// <summary>The API's database as the harness sees it: emptied before a step, watched until the outbox is
/// delivered.</summary>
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

	/// <summary>The delivery delay of the step's notifications (delivered minus occurred), p50 and p95, in
	/// milliseconds.</summary>
	public static async Task<(double P50, double P95)> DeliveryAsync(string connectionString, CancellationToken cancellationToken)
	{
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);
		await using NpgsqlCommand command = dataSource.CreateCommand("""
			SELECT coalesce(percentile_cont(0.5) WITHIN GROUP (ORDER BY d), 0), coalesce(percentile_cont(0.95) WITHIN GROUP (ORDER BY d), 0)
			FROM (SELECT EXTRACT(EPOCH FROM "DeliveredOn" - "OccurredOn") * 1000 AS d FROM "Social"."Notifications" WHERE "DeliveredOn" IS NOT NULL) delays
			""");
		await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
		_ = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
		return (reader.GetDouble(0), reader.GetDouble(1));
	}

	/// <summary>Waits until no outbox event is left to deliver, <paramref name="limit"/> at most; returns how long it
	/// took.</summary>
	public static async Task<TimeSpan> WaitForOutboxAsync(string connectionString, TimeSpan limit, CancellationToken cancellationToken)
	{
		long start = Stopwatch.GetTimestamp();
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);
		while (Stopwatch.GetElapsedTime(start) < limit)
		{
			await using NpgsqlCommand command = dataSource.CreateCommand(
				"""SELECT count(*) FROM "Event"."EventOutbox" WHERE "Status" <> 'PROCESSED'""");
			if ((long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! == 0)
			{
				break;
			}

			await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
		}

		return Stopwatch.GetElapsedTime(start);
	}
}
