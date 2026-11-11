using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;

using Microsoft.Data.Sqlite;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E10: the OpenTelemetry database attributes, the opening of the connection inside the span, transaction spans.</summary>
[Collection(nameof(DataTelemetryTests))]
public sealed class DataTelemetryConventionsTests
{
	/// <summary>Records the spans of the test that creates it: those of its own trace.</summary>
	private sealed class Recorder : IDisposable
	{
		private readonly ActivityListener _listener;
		private readonly Activity _test = new Activity(nameof(DataTelemetryConventionsTests)).Start();

		public Recorder()
		{
			ActivityTraceId trace = _test.TraceId;
			_listener = new ActivityListener
			{
				ShouldListenTo = source => source.Name == "Xpandables.Data",
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
				ActivityStopped = span =>
				{
					if (span.TraceId == trace)
					{
						Stopped.Enqueue(span);
					}
				},
			};
			ActivitySource.AddActivityListener(_listener);
		}

		/// <summary>The spans of the test, in the order they stopped.</summary>
		public ConcurrentQueue<Activity> Stopped { get; } = [];

		public void Dispose()
		{
			_listener.Dispose();
			_test.Stop();
		}
	}

	private sealed class ProviderFailure(string message) : DbException(message);

	private sealed class SequenceInterceptor : DataCommandInterceptor
	{
		public ConcurrentQueue<string> Calls { get; } = [];

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Calls.Enqueue("Executing");
			return default;
		}

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			Calls.Enqueue("Executed");
			return default;
		}

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			Calls.Enqueue("Failed");
			return default;
		}
	}

	[Fact]
	public async Task Operations_AreTheStatementKeywords_AndEntitySpansAreNamedAfterTheTable()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		DataRepository<Beacon> beacons = db.Repository<Beacon>();
		using var recorder = new Recorder();

		await beacons.InsertAsync(new Beacon { Id = 1, Name = "a" });
		_ = await beacons.QueryAsync(DataQuery.For<Beacon>().Build()).ToListAsync();
		await beacons.UpdateAsync(DataQuery.For<Beacon>().Where(beacon => beacon.Id == 1).Build(), DataUpdater.For<Beacon>().SetProperty(beacon => beacon.Name, "b"));
		await beacons.ExecuteAsync("DELETE FROM Beacons");

		Activity[] spans = [.. recorder.Stopped];
		Assert.Equal(["DELETE", "INSERT", "SELECT", "UPDATE"], spans.Select(span => (string)span.GetTagItem("db.operation.name")!).Order());
		Assert.Contains(spans, span => span.DisplayName == "INSERT Beacons");
		Assert.Contains(spans, span => span.DisplayName == "UPDATE Beacons");
		Assert.All(spans, span =>
		{
			Assert.Equal("main", span.GetTagItem("db.namespace"));
			Assert.Null(span.GetTagItem("server.address"));
		});
	}

	[Fact] // the repository's table is a guess for SQL text: it is not reported
	public async Task RawSql_HasNoCollection()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)", "CREATE TABLE Orders (Id INTEGER PRIMARY KEY)");
		using var recorder = new Recorder();

		await db.Repository<Beacon>().ExecuteAsync("DELETE FROM Orders");

		Activity span = Assert.Single(recorder.Stopped);
		Assert.Equal("DELETE", span.DisplayName);
		Assert.Equal("DELETE", span.GetTagItem("db.operation.name"));
		Assert.Null(span.GetTagItem("db.collection.name"));
	}

	[Theory]
	[InlineData("/* purge */ -- all\n DELETE FROM Beacons", "DELETE", "DELETE")]
	[InlineData("\r\n\t select 1", "SELECT", "SELECT")]
	[InlineData("WITH x AS (SELECT 1 AS Id) SELECT Id FROM x", null, "sqlite")]
	[InlineData("-- only a comment", null, "sqlite")]
	public async Task RawSql_OperationIsItsKeyword_OrNone(string sql, string? operation, string name)
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		using var recorder = new Recorder();

		await db.Repository<Beacon>().ExecuteAsync(sql);

		Activity span = Assert.Single(recorder.Stopped);
		Assert.Equal(operation, span.GetTagItem("db.operation.name"));
		Assert.Equal(name, span.DisplayName);
	}

	[Fact]
	public async Task Procedure_IsAnExecute_NamedAfterIt()
	{
		var connection = new FakeRepoConnection { ConnectionString = "Server=db.example;Database=Shop" };
		connection.SetNextNonQuery(1);
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));
		using var recorder = new Recorder();

		await beacons.ExecuteAsync(DataCommand.Procedure("dbo.Purge"));

		Activity span = Assert.Single(recorder.Stopped);
		Assert.Equal("EXECUTE dbo.Purge", span.DisplayName);
		Assert.Equal("EXECUTE", span.GetTagItem("db.operation.name"));
		Assert.Equal("dbo.Purge", span.GetTagItem("db.stored_procedure.name"));
		Assert.Null(span.GetTagItem("db.collection.name"));
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "Server=tcp:db.example,1444;Database=Shop", "db.example", 1444, "test")]
	[InlineData(SqlDialect.SqlServer, @"Data Source=db.example\SQL1;Database=Shop", "db.example", null, "SQL1|test")]
	[InlineData(SqlDialect.PostgreSql, "Host=pg.example;Port=5433;Database=shop", "pg.example", 5433, "test")]
	[InlineData(SqlDialect.MySql, "Server=my.example;Database=shop", "my.example", 3306, "test")]
	[InlineData(SqlDialect.Oracle, "Data Source=//ora.example:1522/FREEPDB1;User Id=app", "ora.example", 1522, "test")]
	[InlineData(SqlDialect.Oracle, "Data Source=\"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=ora2.example)(PORT=1523))(CONNECT_DATA=(SERVICE_NAME=X)))\";User Id=app", "ora2.example", 1523, "test")]
	[InlineData(SqlDialect.Oracle, "Data Source=\"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=ora3.example)(PORT=99999999999))(CONNECT_DATA=(SERVICE_NAME=X)))\";User Id=app", "ora3.example", 1521, "test")]
	[InlineData(SqlDialect.Oracle, "Data Source=ORCL;User Id=app", null, null, "test")]
	public async Task Server_IsReadFromTheConnectionString(SqlDialect dialect, string connectionString, string? address, int? port, string databaseNamespace)
	{
		var connection = new FakeRepoConnection { ConnectionString = connectionString };
		connection.SetNextNonQuery(1);
		using var scope = new DataConnectionScope(connection, dialect);
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new DataSqlBuilderFactory().Create(dialect), new DataSqlMapper()));
		using var recorder = new Recorder();

		await beacons.ExecuteAsync("DELETE FROM Beacons");

		Activity span = Assert.Single(recorder.Stopped);
		Assert.Equal(address, span.GetTagItem("server.address"));
		Assert.Equal(port, span.GetTagItem("server.port"));
		Assert.Equal(databaseNamespace, span.GetTagItem("db.namespace"));
	}

	[Fact]
	public async Task FailedCommand_ReportsTheDatabaseCode()
	{
		var failure = new ProviderFailure("violation");
		failure.Data["HelpLink.EvtID"] = "2627";
		var connection = new FakeRepoConnection();
		connection.SetNextFailure(failure);
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));
		using var recorder = new Recorder();

		await Assert.ThrowsAsync<ProviderFailure>(() => beacons.ExecuteAsync("DELETE FROM Beacons"));

		Activity span = Assert.Single(recorder.Stopped);
		Assert.Equal("2627", span.GetTagItem("db.response.status_code"));
		Assert.Equal(typeof(ProviderFailure).FullName, span.GetTagItem("error.type"));
	}

	[Fact]
	public async Task ConnectionThatFailsToOpen_IsInsideTheSpan()
	{
		using var scope = new DataConnectionScope(new SqliteConnection("Data Source=/no/such/directory/x.db;Mode=ReadOnly"), SqlDialect.SQLite);
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		using var recorder = new Recorder();

		await Assert.ThrowsAnyAsync<DbException>(() => beacons.ExecuteAsync("DELETE FROM Beacons"));

		Assert.Equal(ActivityStatusCode.Error, Assert.Single(recorder.Stopped).Status);
	}

	[Fact] // nothing was sent: the write runs again, each attempt observed on its own
	public async Task Write_WhoseConnectionFailsToOpenOnce_IsRetried_EachAttemptObserved()
	{
		using var database = new SharedSqliteDatabase();
		await using (var create = new SqliteConnection(database.ConnectionString))
		{
			await create.OpenAsync();
			await using SqliteCommand command = create.CreateCommand();
			command.CommandText = "CREATE TABLE Flakes (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)";
			await command.ExecuteNonQueryAsync();
		}

		var connection = new RetryTests.FailingOpenConnection(database.ConnectionString, failures: 1);
		await using var scope = new DataConnectionScope(connection, new RetryTests.LostConnectionDialect(),
			new DataConnectionScopeOptions { Retry = { BaseDelay = TimeSpan.Zero } });
		var interceptor = new SequenceInterceptor();
		using var flakes = new DataRepository<Flake>(scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()), interceptor);
		using var recorder = new Recorder();

		Assert.Equal(1, await flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(["Executing", "Failed", "Executing", "Executed"], interceptor.Calls);
		Assert.Collection(
			recorder.Stopped,
			first =>
			{
				Assert.Equal(ActivityStatusCode.Error, first.Status);
				Assert.Equal(typeof(RetryTests.TransientFailure).FullName, first.GetTagItem("error.type"));
			},
			second => Assert.Equal(ActivityStatusCode.Unset, second.Status));
	}

	[Fact]
	public async Task CommitAndRollback_HaveSpans()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		using var recorder = new Recorder();

		await using (IDataTransaction committed = await db.Scope.BeginTransactionAsync())
		{
			await committed.CommitAsync();
		}

		await using (IDataTransaction rolledBack = await db.Scope.BeginTransactionAsync())
		{
			await rolledBack.RollbackAsync();
		}

		Activity commit = Assert.Single(recorder.Stopped, span => span.DisplayName == "COMMIT");
		Assert.Equal("sqlite", commit.GetTagItem("db.system.name"));
		Assert.Equal("COMMIT", commit.GetTagItem("db.operation.name"));
		Assert.Single(recorder.Stopped, span => span.DisplayName == "ROLLBACK");
	}

	[Fact]
	public async Task RollbackByDisposal_HasASpan()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		using var recorder = new Recorder();

		await using (IDataTransaction disposedAsync = await db.Scope.BeginTransactionAsync())
		{
		}

		using (IDataTransaction disposed = db.Scope.BeginTransaction())
		{
		}

		Assert.Equal(2, recorder.Stopped.Count(span => span.DisplayName == "ROLLBACK" && "sqlite".Equals(span.GetTagItem("db.system.name"))));
	}
}
