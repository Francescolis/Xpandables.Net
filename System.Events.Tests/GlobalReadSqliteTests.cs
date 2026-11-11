/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Data;
using System.Data.Common;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.Tests.Support;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The global read on SQLite: commit order, exclusive positions, limits, deleted streams.</summary>
public sealed class GlobalReadSqliteTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task ReadAll_FromTheStart_ReturnsEveryStreamInOrder_WithIncreasingPositions()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid a = Guid.CreateVersion7();
		Guid b = Guid.CreateVersion7();
		await SqliteEventsDatabase.AppendAsync(provider, a, 2);
		await SqliteEventsDatabase.AppendAsync(provider, b, 1);

		List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

		Assert.Equal([a, a, b], all.Select(envelope => envelope.StreamId!.Value));
		EventPosition[] positions = [.. all.Select(envelope => envelope.Position!.Value)];
		Assert.True(EventPosition.Start < positions[0]);
		Assert.True(positions[0] < positions[1] && positions[1] < positions[2]);
	}

	[Fact]
	public async Task ReadAll_AfterAPosition_IsExclusive()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 3);
		List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

		List<EnvelopeResult> rest = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest { After = all[0].Position!.Value });

		Assert.Equal(all.Skip(1).Select(envelope => envelope.EventId), rest.Select(envelope => envelope.EventId));
	}

	[Fact]
	public async Task ReadAll_MaxCount_Limits_AndZeroReadsEverything()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 3);

		Assert.Equal(2, (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest { MaxCount = 2 })).Count);
		Assert.Equal(3, (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest { MaxCount = 0 })).Count);
	}

	[Fact]
	public async Task ReadAll_ReadsPastAPageOfAThousandRows()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = Guid.CreateVersion7();
		for (int batch = 0; batch < 11; batch++)
		{
			await SqliteEventsDatabase.AppendAsync(provider, id, 100);
		}

		List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

		Assert.Equal(Enumerable.Range(0, 1100).Select(version => (long?)version), all.Select(envelope => envelope.StreamVersion));
	}

	[Fact]
	public async Task ReadAll_SkipsSoftDeletedStreams()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid deleted = Guid.CreateVersion7();
		Guid kept = Guid.CreateVersion7();
		await SqliteEventsDatabase.AppendAsync(provider, deleted, 1);
		await SqliteEventsDatabase.AppendAsync(provider, kept, 1);
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IEventStore>()
				.DeleteStreamAsync(new DeleteStreamRequest { StreamId = deleted, HardDelete = false });
		}

		Assert.Equal([kept], (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest())).Select(envelope => envelope.StreamId!.Value));
	}

	[Fact]
	public async Task ReadAll_AndSoftDelete_UseTheDatabasesOwnDefinition_ForAnAttachedSchema()
	{
		// The event tables exist twice: in the main database (the fixture's) and in a database attached as "Event". The
		// definition set with UseSqlDialect qualifies every name with the schema, so only the attached tables are used.
		string attached = Path.Combine(Path.GetTempPath(), $"events-attached-{Guid.NewGuid():N}.db");
		string main;
		using (SqliteConnection connection = _database.OpenEventDatabase())
		{
			main = connection.ConnectionString;
		}

		try
		{
			_ = await ExecuteAsync($"Data Source={attached};Pooling=False", new SqliteEventTableScripts().GetCreateAllTablesScript());
			await using var source = new AttachingDataSource(main, attached);
			await using ServiceProvider provider = _database.CreateProvider(
				configureData: data => data.UseSqlDialect(new SqliteDialect { SchemaAsAttachedDatabase = true }),
				dataSource: source);
			Guid deleted = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2);
			Guid kept = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 1);
			await using (AsyncServiceScope scope = provider.CreateAsyncScope())
			{
				await scope.ServiceProvider.GetRequiredService<IEventStore>()
					.DeleteStreamAsync(new DeleteStreamRequest { StreamId = deleted, HardDelete = false });
			}

			List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

			Assert.Equal([kept], all.Select(envelope => envelope.StreamId!.Value));
			// The two events and the soft delete's tombstone, all in the attached database.
			Assert.Equal(3L, await ExecuteAsync(
				$"Data Source={attached};Pooling=False", "SELECT COUNT(*) FROM \"EventDomain\" WHERE \"Status\" = 'DELETED'"));
			Assert.Equal(0L, await ExecuteAsync(main, "SELECT COUNT(*) FROM \"EventDomain\""));
		}
		finally
		{
			SqliteConnection.ClearAllPools();
			File.Delete(attached);
		}
	}

	[Fact]
	public async Task Position_RoundTripsThroughItsString()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 1);
		EventPosition position = (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest())).Single().Position!.Value;

		Assert.Equal(position, EventPosition.Parse(position.ToString()));
		Assert.Equal(EventPosition.Start, EventPosition.Parse(EventPosition.Start.ToString()));
		Assert.False(EventPosition.TryParse("not a position", out _));
		Assert.Throws<FormatException>(() => EventPosition.Parse("1:x"));
		Assert.False(EventPosition.TryParse("-1:0", out _));
		Assert.False(EventPosition.TryParse(" 1:2", out _));
		Assert.False(EventPosition.TryParse("1: 2", out _));
	}

	[Fact]
	public void Position_RoundTripsThroughJson_AsItsText()
	{
		EventPosition position = EventPosition.Parse("12:34");

		string json = JsonSerializer.Serialize(position, GlobalReadJsonContext.Default.EventPosition);

		Assert.Equal("\"12:34\"", json);
		Assert.Equal(position, JsonSerializer.Deserialize(json, GlobalReadJsonContext.Default.EventPosition));
		Assert.Equal(position, JsonSerializer.Deserialize("\"12:34\"", GlobalReadJsonContext.Default.NullableEventPosition));
		Assert.Null(JsonSerializer.Deserialize("null", GlobalReadJsonContext.Default.NullableEventPosition));
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("1234", GlobalReadJsonContext.Default.EventPosition));
	}

	[Theory]
	[InlineData(SqlDialect.MySql)]
	[InlineData(SqlDialect.Oracle)]
	public void ReadAll_OnMySqlOrOracle_IsNotSupported(SqlDialect dialect) =>
		Assert.Throws<NotSupportedException>(() => DialectFor(null, dialect));

	/// <summary>Runs <paramref name="sql"/> on <paramref name="connectionString"/> and returns its scalar.</summary>
	private static async Task<object?> ExecuteAsync(string connectionString, string sql)
	{
		await using var connection = new SqliteConnection(connectionString);
		await connection.OpenAsync();
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		return await command.ExecuteScalarAsync();
	}

	/// <summary>Connections to <paramref name="connectionString"/> with the database file <paramref name="attached"/>
	/// attached as <c>Event</c> on every open.</summary>
	private sealed class AttachingDataSource(string connectionString, string attached) : DbDataSource
	{
		public override string ConnectionString => connectionString;

		protected override DbConnection CreateDbConnection()
		{
			var connection = new SqliteConnection(connectionString);
			connection.StateChange += (_, change) =>
			{
				if (change.CurrentState is ConnectionState.Open)
				{
					using SqliteCommand attach = connection.CreateCommand();
					attach.CommandText = "ATTACH DATABASE $file AS \"Event\"";
					_ = attach.Parameters.AddWithValue("$file", attached);
					_ = attach.ExecuteNonQuery();
				}
			};
			return connection;
		}
	}

	[UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "For")]
	[return: UnsafeAccessorType("System.Events.Data.IEventStoreDialect, Xpandables.Events")]
	private static extern object DialectFor([UnsafeAccessorType("System.Events.Data.IEventStoreDialect, Xpandables.Events")] object? target, SqlDialect dialect);
}

[JsonSerializable(typeof(EventPosition))]
[JsonSerializable(typeof(EventPosition?))]
internal sealed partial class GlobalReadJsonContext : JsonSerializerContext;
