using System.Data;
using System.Data.Common;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>The E2c schema: the cheap migration block on an existing database, and SQL Server's keys.</summary>
public abstract class SchemaTests(EventsFixture fixture)
{
	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task CheapMigrationBlock_LeavesTheStoresWorking()
	{
		// Recreate the redundant index of the earlier scripts, run the cheap block, then use the stores.
		await Fixture.ExecuteAsync(LegacyIndexes(Fixture.DatabaseDialect));
		await Fixture.ExecuteAsync(CheapMigration(Fixture.DatabaseDialect));

		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await store.AppendToStreamAsync(
			new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 1m }], ExpectedVersion = -1 });

		Assert.Equal(0, await store.GetStreamVersionAsync(id));
	}

	[Fact]
	public async Task Script_CreatesTheCommitToken_TheEventVersions_AndTheSubscriptionTables()
	{
		var columns = new List<(string Table, string Column, string Type)>();
		await using DbDataSource dataSource = Fixture.OpenDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand query = connection.CreateCommand();
		query.CommandText = "SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'Event'";
		await using (DbDataReader reader = await query.ExecuteReaderAsync())
		{
			while (await reader.ReadAsync())
			{
				columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
			}
		}

		string commitToken = Fixture.DatabaseDialect == SqlDialect.SqlServer ? "timestamp" : "xid8";
		Assert.Contains(("EventDomain", "CommitToken", commitToken), columns);
		foreach (string table in new[] { "EventDomain", "EventInbox", "EventOutbox", "EventSnapshot" })
		{
			Assert.Contains(columns, column => column.Table == table && column.Column == "EventVersion");
		}

		Assert.Contains(columns, column => column.Table == "EventSubscriptions" && column.Column == "LeaseUntil");
		Assert.Contains(columns, column => column.Table == "EventSubscriptionDeadLetters" && column.Column == "CreatedOn");
	}

	/// <summary>An index block run over existing tables (default schema and table names): the snapshot index the scripts
	/// create, and the redundant indexes dropped.</summary>
	internal static string CheapMigration(SqlDialect dialect) => dialect == SqlDialect.SqlServer
		? """
		  IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventSnapshot_OwnerId_StreamVersion' AND object_id = OBJECT_ID('[Event].[EventSnapshot]'))
		      CREATE INDEX [IX_EventSnapshot_OwnerId_StreamVersion] ON [Event].[EventSnapshot] ([OwnerId], [StreamVersion] DESC, [Sequence] DESC);
		  DROP INDEX IF EXISTS [IX_EventDomain_StreamId] ON [Event].[EventDomain];
		  DROP INDEX IF EXISTS [IX_EventInbox_Status_NextAttemptOn] ON [Event].[EventInbox];
		  DROP INDEX IF EXISTS [IX_EventOutbox_Status_NextAttemptOn] ON [Event].[EventOutbox];
		  """
		: """
		  CREATE INDEX IF NOT EXISTS "IX_EventSnapshot_OwnerId_StreamVersion" ON "Event"."EventSnapshot" ("OwnerId", "StreamVersion" DESC, "Sequence" DESC);
		  DROP INDEX IF EXISTS "Event"."IX_EventDomain_StreamId";
		  DROP INDEX IF EXISTS "Event"."IX_EventInbox_Status_NextAttemptOn";
		  DROP INDEX IF EXISTS "Event"."IX_EventOutbox_Status_NextAttemptOn";
		  """;

	private static string LegacyIndexes(SqlDialect dialect) => dialect == SqlDialect.SqlServer
		? "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventDomain_StreamId') CREATE INDEX [IX_EventDomain_StreamId] ON [Event].[EventDomain] ([StreamId]);"
		: "CREATE INDEX IF NOT EXISTS \"IX_EventDomain_StreamId\" ON \"Event\".\"EventDomain\" (\"StreamId\");";
}

public sealed class SqlServerSchemaTests(SqlServerEventsFixture fixture) : SchemaTests(fixture), IClassFixture<SqlServerEventsFixture>
{
	[Fact]
	public async Task CreateScript_OverE2bTables_DoesNotFail()
	{
		// The E2b snapshot table: a clustered GUID primary key and no Sequence index. The script must not try to add a
		// second clustered index to it (MIGRATION's heavy block converts such tables).
		const string schema = "E2bLegacy";
		await Fixture.ExecuteAsync($"IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = '{schema}') EXEC('CREATE SCHEMA [{schema}]');");
		await Fixture.ExecuteAsync($"""
			IF OBJECT_ID('[{schema}].[EventSnapshot]', 'U') IS NULL
			CREATE TABLE [{schema}].[EventSnapshot] (
			    [KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
			    [OwnerId] UNIQUEIDENTIFIER NOT NULL,
			    [StreamVersion] BIGINT NOT NULL DEFAULT 0,
			    [Status] NVARCHAR(255) NOT NULL,
			    [CausationId] NVARCHAR(100) NULL,
			    [CorrelationId] NVARCHAR(100) NULL,
			    [CreatedOn] DATETIME2 NOT NULL,
			    [UpdatedOn] DATETIME2 NULL,
			    [DeletedOn] DATETIME2 NULL,
			    [EventName] NVARCHAR(500) NOT NULL,
			    [EventData] NVARCHAR(MAX) NOT NULL,
			    [Sequence] BIGINT IDENTITY(1,1) NOT NULL
			);
			""");

		await Fixture.ExecuteAsync(new SqlServerEventTableScripts().GetCreateAllTablesScript(schema));
	}

	[Fact]
	public async Task Keys_AreNonClustered_AndSequenceIsClustered()
	{
		var indexes = new List<(string Table, string Name, string Type, bool Unique, bool PrimaryKey)>();
		await using DbDataSource dataSource = Fixture.OpenDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand query = connection.CreateCommand();
		query.CommandText = "SELECT OBJECT_NAME(object_id), name, type_desc, is_unique, is_primary_key FROM sys.indexes " +
			"WHERE OBJECT_SCHEMA_NAME(object_id) = 'Event' AND name IS NOT NULL";
		await using (DbDataReader reader = await query.ExecuteReaderAsync())
		{
			while (await reader.ReadAsync())
			{
				indexes.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4)));
			}
		}

		foreach (string table in new[] { "EventDomain", "EventOutbox", "EventSnapshot" })
		{
			Assert.Equal("NONCLUSTERED", indexes.Single(index => index.Table == table && index.PrimaryKey).Type);
		}

		foreach (string table in new[] { "EventDomain", "EventInbox", "EventOutbox", "EventSnapshot" })
		{
			var (_, _, type, unique, _) = indexes.Single(index => index.Table == table && index.Name == $"IX_{table}_Sequence");
			Assert.Equal(("CLUSTERED", true), (type, unique));
		}
	}
}

public sealed class PostgreSqlSchemaTests(PostgreSqlEventsFixture fixture) : SchemaTests(fixture), IClassFixture<PostgreSqlEventsFixture>;
