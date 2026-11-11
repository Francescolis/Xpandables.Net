using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E10: the OpenTelemetry database attributes, the opening of the connection inside the span, transaction spans.</summary>
[Collection(nameof(DataTelemetryTests))]
public sealed class DataTelemetryConventionsTests
{
	private sealed class Recorder : IDisposable
	{
		private readonly ActivityListener _listener;

		public Recorder()
		{
			_listener = new ActivityListener
			{
				ShouldListenTo = source => source.Name == "Xpandables.Data",
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
				ActivityStopped = Stopped.Add,
			};
			ActivitySource.AddActivityListener(_listener);
		}

		public ConcurrentBag<Activity> Stopped { get; } = [];

		public Activity[] Of(string collection) => [.. Stopped.Where(span => Equals(span.GetTagItem("db.collection.name"), collection))];

		public void Dispose() => _listener.Dispose();
	}

	private sealed class ProviderFailure(string message) : DbException(message);

	[Fact]
	public async Task Operations_AreTheStatementKeywords_AndSpansAreNamedAfterTheTable()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		DataRepository<Beacon> beacons = db.Repository<Beacon>();
		using var recorder = new Recorder();

		await beacons.InsertAsync(new Beacon { Id = 1, Name = "a" });
		_ = await beacons.QueryAsync(DataQuery.For<Beacon>().Build()).ToListAsync();
		await beacons.UpdateAsync(DataQuery.For<Beacon>().Where(beacon => beacon.Id == 1).Build(), DataUpdater.For<Beacon>().SetProperty(beacon => beacon.Name, "b"));
		await beacons.ExecuteAsync("DELETE FROM Beacons");

		Activity[] spans = recorder.Of("Beacons");
		Assert.Equal(["DELETE", "INSERT", "SELECT", "UPDATE"], spans.Select(span => (string)span.GetTagItem("db.operation.name")!).Order());
		Assert.Contains(spans, span => span.DisplayName == "INSERT Beacons");
		Assert.All(spans, span =>
		{
			Assert.Equal("main", span.GetTagItem("db.namespace"));
			Assert.Null(span.GetTagItem("server.address"));
		});
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "Server=tcp:db.example,1444;Database=Shop", "db.example", 1444)]
	[InlineData(SqlDialect.SqlServer, @"Data Source=db.example\SQL1;Database=Shop", "db.example", null)]
	[InlineData(SqlDialect.PostgreSql, "Host=pg.example;Port=5433;Database=shop", "pg.example", 5433)]
	[InlineData(SqlDialect.MySql, "Server=my.example;Database=shop", "my.example", 3306)]
	[InlineData(SqlDialect.Oracle, "Data Source=//ora.example:1522/FREEPDB1;User Id=app", "ora.example", 1522)]
	[InlineData(SqlDialect.Oracle, "Data Source=\"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=ora2.example)(PORT=1523))(CONNECT_DATA=(SERVICE_NAME=X)))\";User Id=app", "ora2.example", 1523)]
	public async Task Server_IsReadFromTheConnectionString(SqlDialect dialect, string connectionString, string address, int? port)
	{
		var connection = new FakeRepoConnection { ConnectionString = connectionString };
		connection.SetNextNonQuery(1);
		using var scope = new DataConnectionScope(connection, dialect);
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new DataSqlBuilderFactory().Create(dialect), new DataSqlMapper()));
		using var recorder = new Recorder();

		await beacons.ExecuteAsync("DELETE FROM Beacons");

		Activity span = Assert.Single(recorder.Of("Beacons"));
		Assert.Equal(address, span.GetTagItem("server.address"));
		Assert.Equal(port, span.GetTagItem("server.port"));
		Assert.Equal("test", span.GetTagItem("db.namespace"));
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

		Activity span = Assert.Single(recorder.Of("Beacons"));
		Assert.Equal("2627", span.GetTagItem("db.response.status_code"));
		Assert.Equal(typeof(ProviderFailure).FullName, span.GetTagItem("error.type"));
	}

	[Fact]
	public async Task ConnectionThatFailsToOpen_IsInsideTheSpan()
	{
		using var scope = new DataConnectionScope(new Microsoft.Data.Sqlite.SqliteConnection("Data Source=/no/such/directory/x.db;Mode=ReadOnly"), SqlDialect.SQLite);
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		using var recorder = new Recorder();

		await Assert.ThrowsAnyAsync<DbException>(() => beacons.ExecuteAsync("DELETE FROM Beacons"));

		Assert.Equal(ActivityStatusCode.Error, Assert.Single(recorder.Of("Beacons")).Status);
	}

	[Fact]
	public async Task CommitAndRollback_HaveSpans()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		using var recorder = new Recorder();

		// The spans of this test only: children of its own trace.
		using Activity test = new Activity(nameof(CommitAndRollback_HaveSpans)).Start();
		await using (IDataTransaction committed = await db.Scope.BeginTransactionAsync())
		{
			await committed.CommitAsync();
		}

		await using (IDataTransaction rolledBack = await db.Scope.BeginTransactionAsync())
		{
			await rolledBack.RollbackAsync();
		}

		Activity[] mine = [.. recorder.Stopped.Where(span => span.TraceId == test.TraceId)];
		Activity commit = Assert.Single(mine, span => span.DisplayName == "COMMIT");
		Assert.Equal("sqlite", commit.GetTagItem("db.system.name"));
		Assert.Equal("COMMIT", commit.GetTagItem("db.operation.name"));
		Assert.Single(mine, span => span.DisplayName == "ROLLBACK");
	}
}
