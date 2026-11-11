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
using System.Collections.Concurrent;
using System.Data;
using System.Events.DomainEvents;
using System.Events.Tests.Support;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>Deletes: the soft delete's tombstone, the expected version, and the one transaction of both deletes.</summary>
public sealed class StreamDeleteTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task SoftDelete_AppendsATombstoneAtTheNextVersion_AndHidesTheStream()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2, expectedVersion: -1);

		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false, ExpectedVersion = 1 });

		Assert.Equal(
			new (long, string, string)[] { (0L, "DELETED", nameof(SqliteDeposited)), (1L, "DELETED", nameof(SqliteDeposited)), (2L, "DELETED", "$StreamDeleted") },
			Rows());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Assert.False(await store.StreamExistsAsync(id));
		await Assert.ThrowsAsync<EventStreamDeletedException>(() =>
			store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [new SqliteDeposited { StreamId = id, Amount = 1m }] }));
	}

	[Fact]
	public async Task SoftDelete_WithAStaleExpectedVersion_ThrowsAndDeletesNothing()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2, expectedVersion: -1);

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false, ExpectedVersion = 0 }));

		Assert.Equal((0L, (long?)1L), (conflict.ExpectedVersion, conflict.ActualVersion));
		Assert.All(Rows(), row => Assert.Equal("ACTIVE", row.Status));
	}

	[Fact]
	public async Task SoftDelete_OfAMissingOrDeletedStream_ChangesNothing()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 1, expectedVersion: -1);

		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = Guid.CreateVersion7(), HardDelete = false });
		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false });
		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false });

		Assert.Equal(2, Rows().Count);
	}

	[Fact]
	public async Task HardDelete_WithAStaleExpectedVersion_ThrowsAndDeletesNothing()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2, expectedVersion: -1);

		await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = true, ExpectedVersion = 5 }));

		Assert.Equal(2, Rows().Count);
	}

	[Fact]
	public async Task HardDelete_SnapshotDeleteFails_RollsBackTheEvents()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2, expectedVersion: -1);

		// The snapshot delete, which runs after the events' delete, fails: there is no snapshot table any more (a command
		// interceptor cannot fail a command: System.Data ignores what it throws).
		using (SqliteConnection connection = _database.OpenEventDatabase())
		using (SqliteCommand drop = connection.CreateCommand())
		{
			drop.CommandText = "DROP TABLE \"EventSnapshot\"";
			drop.ExecuteNonQuery();
		}

		await Assert.ThrowsAsync<SqliteException>(() =>
			DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = true }));

		Assert.Equal(2, Rows().Count);
	}

	[Fact]
	public async Task SoftDelete_SnapshotUpdateFails_RollsBackTheTombstoneAndTheEvents()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2, expectedVersion: -1);

		// The snapshots' update, the last statement, fails after the tombstone and the events' update succeeded.
		using (SqliteConnection connection = _database.OpenEventDatabase())
		using (SqliteCommand drop = connection.CreateCommand())
		{
			drop.CommandText = "DROP TABLE \"EventSnapshot\"";
			drop.ExecuteNonQuery();
		}

		await Assert.ThrowsAsync<SqliteException>(() =>
			DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false }));

		Assert.Equal(
			new (long, string, string)[] { (0L, "ACTIVE", nameof(SqliteDeposited)), (1L, "ACTIVE", nameof(SqliteDeposited)) },
			Rows());
	}

	[Fact]
	public async Task HardDelete_OfASoftDeletedStream_AtVersionMinusOne_PurgesIt()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 2, expectedVersion: -1);
		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false });

		// A soft-deleted stream reports version -1, as GetStreamVersionAsync does.
		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = true, ExpectedVersion = -1 });

		Assert.Empty(Rows());
	}

	[Fact]
	public async Task SoftDelete_OfASoftDeletedStream_AtVersionMinusOne_ChangesNothing()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 1, expectedVersion: -1);
		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false });

		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false, ExpectedVersion = -1 });

		Assert.Equal(2, Rows().Count);
	}

	[Fact]
	public async Task Tombstone_MarksItsParameters_WithTheDialectsPrefix_InTheirOrder()
	{
		// Oracle's ':' prefix and positional binding, on SQLite (which reads ':' parameters too): the raw tombstone statement
		// is not rewritten by System.Data, so it must be written with the prefix of the definition the database is written
		// with, and its parameters declared in the order of their placeholders, each placeholder written once (System.Data
		// never writes a placeholder twice when the provider binds by position).
		var commands = new RecordedCommands();
		await using ServiceProvider provider = _database.CreateProvider(
			configure: services => services.AddSingleton(commands),
			configureData: data => data.UseSqlDialect(new PositionalColonSqliteDialect()).AddInterceptor<RecordingInterceptor>());
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 1, expectedVersion: -1);

		await DeleteAsync(provider, new DeleteStreamRequest { StreamId = id, HardDelete = false, ExpectedVersion = 0 });

		DataCommandContext tombstone = Assert.Single(commands.Contexts, context => context.CommandText.Contains("tombstone_key", StringComparison.Ordinal));
		Assert.DoesNotContain("@", tombstone.CommandText, StringComparison.Ordinal);
		string[] placeholders = [.. Regex.Matches(tombstone.CommandText, @":(\w+)").Select(match => match.Groups[1].Value)];
		Assert.Contains("tombstone_key", placeholders);
		Assert.Contains("tombstone_head", placeholders);
		Assert.Equal(placeholders.Length, placeholders.Distinct(StringComparer.Ordinal).Count());
		Assert.Equal(placeholders, tombstone.Parameters.Select(parameter => parameter.Name));
		Assert.Equal((1L, "DELETED", "$StreamDeleted"), Rows()[^1]);
	}

	private sealed class PositionalColonSqliteDialect : SqliteDialect
	{
		public override string ParameterPrefix => ":";

		public override bool BindsParametersByPosition => true;
	}

	/// <summary>Every command a repository sends.</summary>
	private sealed class RecordedCommands
	{
		public ConcurrentQueue<DataCommandContext> Contexts { get; } = new();
	}

	private sealed class RecordingInterceptor(RecordedCommands commands) : IDataCommandInterceptor
	{
		public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			commands.Contexts.Enqueue(context);
			return default;
		}

		public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

		public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
	}

	private static async Task DeleteAsync(ServiceProvider provider, DeleteStreamRequest request)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().DeleteStreamAsync(request);
	}

	// Every domain row of the test's own database, by version.
	private List<(long Version, string Status, string Name)> Rows()
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand select = connection.CreateCommand();
		select.CommandText = "SELECT \"StreamVersion\", \"Status\", \"EventName\" FROM \"EventDomain\" ORDER BY \"StreamVersion\"";
		using SqliteDataReader reader = select.ExecuteReader();
		var rows = new List<(long, string, string)>();
		while (reader.Read())
		{
			rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
		}

		return rows;
	}
}
