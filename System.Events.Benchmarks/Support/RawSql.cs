using System.Globalization;
using System.Text;
using System.Text.Json;

using Microsoft.Data.Sqlite;

namespace System.Events.Benchmarks;

/// <summary>
/// The minimal ADO.NET work for each operation, on the same tables and with the same JSON payloads: the baselines the
/// library's own cost is measured against.
/// </summary>
internal static class RawSql
{
	private const string Created = "2026-10-04T00:00:00.0000000Z";

	/// <summary>Reads the stream's last version, then inserts the events in one statement.</summary>
	public static async Task AppendAsync(SqliteConnection connection, Guid streamId, IReadOnlyList<Deposited> events)
	{
		await using SqliteCommand latest = connection.CreateCommand();
		latest.CommandText = """SELECT MAX("StreamVersion") FROM "EventDomain" WHERE "StreamId" = $id""";
		_ = latest.Parameters.AddWithValue("$id", streamId.ToString());
		object? version = await latest.ExecuteScalarAsync().ConfigureAwait(false);
		long next = version is long last ? last + 1 : 0;

		await using SqliteCommand insert = connection.CreateCommand();
		var sql = new StringBuilder("""INSERT INTO "EventDomain" ("KeyId", "StreamId", "StreamVersion", "StreamName", "Status", "CreatedOn", "EventName", "EventData") VALUES """);
		for (int i = 0; i < events.Count; i++)
		{
			string p = i.ToString(CultureInfo.InvariantCulture);
			_ = sql.Append(i == 0 ? "" : ", ").Append($"($k{p}, $s, $v{p}, 'Account', 'ACTIVE', '{Created}', 'Deposited', $d{p})");
			_ = insert.Parameters.AddWithValue("$k" + p, events[i].EventId.ToString());
			_ = insert.Parameters.AddWithValue("$v" + p, next + i);
			_ = insert.Parameters.AddWithValue("$d" + p, JsonSerializer.Serialize(events[i], BenchEventsJsonContext.Default.Deposited));
		}

		_ = insert.Parameters.AddWithValue("$s", streamId.ToString());
		insert.CommandText = sql.ToString();
		_ = await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	/// <summary>Reads the stream in version order and deserializes each event.</summary>
	public static async Task<decimal> ReadAsync(SqliteConnection connection, Guid streamId)
	{
		await using SqliteCommand select = connection.CreateCommand();
		select.CommandText = """SELECT "StreamVersion", "EventName", "EventData" FROM "EventDomain" WHERE "StreamId" = $id AND "Status" = 'ACTIVE' ORDER BY "StreamVersion" """;
		_ = select.Parameters.AddWithValue("$id", streamId.ToString());
		await using SqliteDataReader reader = await select.ExecuteReaderAsync().ConfigureAwait(false);
		decimal total = 0;
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			total += JsonSerializer.Deserialize(reader.GetString(2), BenchEventsJsonContext.Default.Deposited)!.Amount;
		}

		return total;
	}

	/// <summary>Inserts the events, then reads the pending ones, delivers them and marks them published.</summary>
	public static async Task OutboxCycleAsync(SqliteConnection connection, IReadOnlyList<OrderShipped> events, NoopConsumer consumer)
	{
		await using (SqliteCommand insert = connection.CreateCommand())
		{
			var sql = new StringBuilder("""INSERT INTO "EventOutbox" ("KeyId", "Status", "CreatedOn", "EventName", "EventData") VALUES """);
			for (int i = 0; i < events.Count; i++)
			{
				string p = i.ToString(CultureInfo.InvariantCulture);
				_ = sql.Append(i == 0 ? "" : ", ").Append($"($k{p}, 'PENDING', '{Created}', 'OrderShipped', $d{p})");
				_ = insert.Parameters.AddWithValue("$k" + p, events[i].EventId.ToString());
				_ = insert.Parameters.AddWithValue("$d" + p, JsonSerializer.Serialize(events[i], BenchEventsJsonContext.Default.OrderShipped));
			}

			insert.CommandText = sql.ToString();
			_ = await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		var keys = new List<string>(events.Count);
		await using (SqliteCommand select = connection.CreateCommand())
		{
			select.CommandText = """SELECT "KeyId", "EventData" FROM "EventOutbox" WHERE "Status" = 'PENDING' LIMIT $n""";
			_ = select.Parameters.AddWithValue("$n", events.Count);
			await using SqliteDataReader reader = await select.ExecuteReaderAsync().ConfigureAwait(false);
			while (await reader.ReadAsync().ConfigureAwait(false))
			{
				keys.Add(reader.GetString(0));
				await consumer.ConsumeAsync(JsonSerializer.Deserialize(reader.GetString(1), BenchEventsJsonContext.Default.OrderShipped)!).ConfigureAwait(false);
			}
		}

		await using SqliteCommand complete = connection.CreateCommand();
		var update = new StringBuilder("""UPDATE "EventOutbox" SET "Status" = 'PUBLISHED' WHERE "KeyId" IN (""");
		for (int i = 0; i < keys.Count; i++)
		{
			string p = "$k" + i.ToString(CultureInfo.InvariantCulture);
			_ = update.Append(i == 0 ? "" : ", ").Append(p);
			_ = complete.Parameters.AddWithValue(p, keys[i]);
		}

		complete.CommandText = update.Append(')').ToString();
		_ = await complete.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	/// <summary>Records the event as being processed by the consumer, then marks it completed.</summary>
	public static async Task InboxAsync(SqliteConnection connection, OrderShipped @event)
	{
		string key = @event.EventId.ToString();
		await using (SqliteCommand insert = connection.CreateCommand())
		{
			insert.CommandText = $"""INSERT INTO "EventInbox" ("KeyId", "Consumer", "Status", "CreatedOn", "EventName") VALUES ($k, 'billing', 'PROCESSING', '{Created}', 'OrderShipped')""";
			_ = insert.Parameters.AddWithValue("$k", key);
			_ = await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		await using SqliteCommand complete = connection.CreateCommand();
		complete.CommandText = """UPDATE "EventInbox" SET "Status" = 'PUBLISHED' WHERE "KeyId" = $k AND "Consumer" = 'billing'""";
		_ = complete.Parameters.AddWithValue("$k", key);
		_ = await complete.ExecuteNonQueryAsync().ConfigureAwait(false);
	}
}
