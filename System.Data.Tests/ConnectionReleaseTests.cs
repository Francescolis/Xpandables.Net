using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E4: the connection goes back to the pool between commands; one operation at a time on a scope.</summary>
public sealed class ConnectionReleaseTests
{
	private static readonly IDataSqlServiceAccessor Accessor = new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper());

	private static IDataQuery<Note, Note> All() => DataQuery.For<Note>().OrderBy(note => note.Id).Build();

	private static DataConnectionScope Scope(SharedSqliteDatabase database, DataConnectionRelease release = DataConnectionRelease.AfterCommand) =>
		new(new SqliteConnection(database.ConnectionString), SqlDialect.SQLite, new DataConnectionScopeOptions { ConnectionRelease = release });

	[Fact]
	public async Task AfterCommand_ClosesTheConnectionTheScopeOpened()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(1, await notes.CountAsync(All()));
		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
	}

	[Fact]
	public async Task InsideATransaction_TheConnectionStaysOpen()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		await using (IDataTransaction transaction = await scope.BeginTransactionAsync())
		{
			await notes.InsertAsync(new Note { Id = 1, Text = "a" });
			Assert.Equal(ConnectionState.Open, scope.Connection.State);
			await transaction.CommitAsync();
		}

		await notes.InsertAsync(new Note { Id = 2, Text = "b" });
		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(2, database.Count());
	}

	[Fact] // A request that waits after its commit holds no connection.
	public async Task Commit_GivesTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		IDataTransaction transaction = await scope.BeginTransactionAsync();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		await transaction.CommitAsync();

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(1, database.Count());
	}

	[Fact]
	public async Task Rollback_GivesTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		IDataTransaction transaction = scope.BeginTransaction();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		transaction.Rollback();

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(0, database.Count());
	}

	[Fact]
	public async Task TransactionDisposedWithoutCommit_GivesTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		await using (await scope.BeginTransactionAsync())
		{
			await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		}

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(0, database.Count());
	}

	[Fact]
	public async Task Commit_OnDispose_KeepsItOpen()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database, DataConnectionRelease.OnDispose);

		await (await scope.BeginTransactionAsync()).CommitAsync();

		Assert.Equal(ConnectionState.Open, scope.Connection.State);
	}

	[Fact]
	public async Task OnDispose_KeepsItOpen()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database, DataConnectionRelease.OnDispose);
		using var notes = new DataRepository<Note>(scope, Accessor);

		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(ConnectionState.Open, scope.Connection.State);
	}

	[Fact]
	public async Task HandedOpenConnection_StaysOpen()
	{
		// An in-memory database lives as long as its connection: closing it would lose the table.
		var connection = new SqliteConnection("Data Source=:memory:");
		await connection.OpenAsync();
		await using var scope = new DataConnectionScope(connection, SqlDialect.SQLite);
		await using (Microsoft.Data.Sqlite.SqliteCommand create = connection.CreateCommand())
		{
			create.CommandText = "CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)";
			await create.ExecuteNonQueryAsync();
		}

		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(ConnectionState.Open, connection.State);
		Assert.Equal(1, await notes.CountAsync(All()));
	}

	[Fact] // The factory's open scopes open their connection through the scope: it is the scope's to give back.
	public async Task FactoryOpenScopes_GiveTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		using var connections = new DataConnectionFactory(DbProviders.SQLite.InvariantName, database.ConnectionString);
		var factory = new DataConnectionScopeFactory(connections);

		await using (IDataConnectionScope scope = factory.CreateOpenScope())
		{
			Assert.Equal(ConnectionState.Open, scope.Connection.State);
			using var notes = new DataRepository<Note>(scope, Accessor);
			await notes.InsertAsync(new Note { Id = 1, Text = "a" });
			Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		}

		await using (IDataConnectionScope scope = await factory.CreateOpenScopeAsync())
		{
			Assert.Equal(ConnectionState.Open, scope.Connection.State);
			using var notes = new DataRepository<Note>(scope, Accessor);
			Assert.Equal(1, await notes.CountAsync(All()));
			Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		}
	}

	[Fact]
	public async Task OpenReader_KeepsTheConnection_UntilTheReadEnds()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync([new Note { Id = 1, Text = "a" }, new Note { Id = 2, Text = "b" }]);

		await using (IAsyncEnumerator<Note> reader = notes.QueryAsync(All()).GetAsyncEnumerator())
		{
			Assert.True(await reader.MoveNextAsync());
			Assert.Equal(ConnectionState.Open, scope.Connection.State);
		}

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
	}

	[Fact]
	public async Task OverlappingOperation_Throws()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync([new Note { Id = 1, Text = "a" }, new Note { Id = 2, Text = "b" }]);

		await using (IAsyncEnumerator<Note> reader = notes.QueryAsync(All()).GetAsyncEnumerator())
		{
			Assert.True(await reader.MoveNextAsync());
			InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => notes.CountAsync(All()));
			Assert.Contains("in use", exception.Message, StringComparison.Ordinal);
		}

		Assert.Equal(2, await notes.CountAsync(All()));
	}

	[Theory] // E4: with MARS, SQL Server runs nested reads on one connection: the overlap check is skipped
	[InlineData("Server=db;MultipleActiveResultSets=True", true)]
	[InlineData("Server=db;Multiple Active Result Sets=yes", true)]
	[InlineData("Server=db;multipleactiveresultsets=true", true)]
	[InlineData("Server=db;MultipleActiveResultSets=False", false)]
	[InlineData("Data Source=notes.db", false)]
	[InlineData("not a connection string", false)]
	[InlineData(null, false)]
	public void MultipleActiveResultSets_AllowsOverlap(string? connectionString, bool allowed) =>
		Assert.Equal(allowed, AllowsOverlap(null, connectionString));

	// The reading is internal (DataConnectionScope.AllowsOverlap): the test assembly reaches it without InternalsVisibleTo.
	[Runtime.CompilerServices.UnsafeAccessor(Runtime.CompilerServices.UnsafeAccessorKind.StaticMethod, Name = "AllowsOverlap")]
	private static extern bool AllowsOverlap(DataConnectionScope? scope, string? connectionString);

	[Fact]
	public async Task DataBuilder_ConnectionRelease_ReachesTheScope()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).ConnectionRelease(DataConnectionRelease.OnDispose).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope serviceScope = provider.CreateAsyncScope();

		await serviceScope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(ConnectionState.Open, serviceScope.ServiceProvider.GetRequiredService<IDataConnectionScope>().Connection.State);
	}

	[Fact] // A private in-memory database lives only with its connection: the default release keeps it.
	public async Task InMemorySqlite_KeepsItsConnection_UnderTheDefaultRelease()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite("Data Source=:memory:").AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope serviceScope = provider.CreateAsyncScope();
		IDataRepository<Note> notes = serviceScope.ServiceProvider.GetRequiredService<IDataRepository<Note>>();

		_ = await notes.ExecuteAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(1, await notes.CountAsync(All()));
	}

	[Theory]
	[InlineData("Data Source=:memory:", true)]
	[InlineData("DataSource=:memory:", true)]
	[InlineData("Filename=:memory:", true)]
	[InlineData("Data Source=notes;Mode=Memory", true)]
	[InlineData("Data Source=notes;Mode=Memory;Cache=Shared", false)]
	[InlineData("Data Source=notes;MODE=MEMORY", true)]
	[InlineData("Data Source=notes;Mode=Memory;CACHE=SHARED", false)]
	[InlineData("Data Source=memory.db", false)]
	[InlineData("Data Source=file:memory.db", false)]
	[InlineData("Data Source=", true)]
	[InlineData("Mode=ReadWriteCreate", true)]
	[InlineData("", true)]
	[InlineData("Data Source=file::memory:", true)]
	[InlineData("Data Source=file::memory:?cache=private", true)]
	[InlineData("Data Source=file::memory:?cache=shared", false)]
	[InlineData("Data Source=file::memory:;Cache=Shared", false)]
	[InlineData("Data Source=file:notes?mode=memory", true)]
	[InlineData("Data Source=file:notes?mode=memory&cache=shared", false)]
	[InlineData("Data Source=notes.db", false)]
	[InlineData("Data Source=notes.db;Mode=ReadWriteCreate", false)]
	[InlineData("not a connection string", false)]
	[InlineData(null, true)]
	public void SqliteDialect_KeepsInMemoryConnectionsOpen(string? connectionString, bool keeps)
	{
		Assert.Equal(keeps, SqlDialectDefinition.Sqlite.KeepsConnectionOpen(connectionString));
		Assert.False(SqlDialectDefinition.SqlServer.KeepsConnectionOpen(connectionString));
	}

	[Fact] // A write refused while a reader is open must not take the deferred savepoint statements with it.
	public async Task RefusedWrite_KeepsTheDeferredSavepoint()
	{
		using var database = new SharedSqliteDatabase();
		// The PostgreSQL definition defers savepoints; SQLite runs the SAVEPOINT statements it sends.
		await using var scope = new DataConnectionScope(new SqliteConnection(database.ConnectionString), SqlDialect.PostgreSql);
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync([new Note { Id = 1, Text = "a" }, new Note { Id = 2, Text = "b" }]);

		await using IDataTransaction transaction = await scope.BeginTransactionAsync();
		IDataTransaction savepoint;
		await using (IAsyncEnumerator<Note> reader = notes.QueryAsync(All()).GetAsyncEnumerator())
		{
			Assert.True(await reader.MoveNextAsync());
			savepoint = await scope.BeginSavepointAsync();
			_ = await Assert.ThrowsAsync<InvalidOperationException>(() => notes.InsertAsync(new Note { Id = 3, Text = "c" }));
		}

		await notes.InsertAsync(new Note { Id = 4, Text = "d" });
		await savepoint.RollbackAsync();
		await transaction.CommitAsync();

		Assert.Equal(2, database.Count());
	}

	[Fact]
	public async Task QueryMultiple_HoldsTheScope_UntilDisposed()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		DataResultSets sets = await notes.QueryMultipleAsync(DataCommand.Text("SELECT Id FROM Notes; SELECT Text FROM Notes"));
		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => notes.CountAsync(All()));
		Assert.Contains("in use", exception.Message, StringComparison.Ordinal);
		await sets.DisposeAsync();

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(1, await notes.CountAsync(All()));
	}

	[Fact]
	public async Task QueryMultiple_FailingBeforeItsReader_LeavesTheScopeUsable()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		_ = await Assert.ThrowsAsync<SqliteException>(() => notes.QueryMultipleAsync(DataCommand.Text("SELECT * FROM Missing")));

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(0, await notes.CountAsync(All()));
	}

	[Fact]
	public async Task MultipleQueries_GiveTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		DataResults results = await notes.QueryAsync(CancellationToken.None, All(), DataQuery.For<Note>().Where(note => note.Id == 1).Build());

		Assert.NotNull(results);
		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(1, await notes.CountAsync(All()));
	}

	[Fact]
	public async Task FailingCommand_GivesTheConnectionBack_AndTheScopeStaysUsable()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);

		_ = await Assert.ThrowsAsync<SqliteException>(() => notes.ExecuteAsync("INSERT INTO Missing VALUES (1)"));

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		Assert.Equal(1, database.Count());
	}

	[Fact]
	public async Task ReadStoppedEarly_GivesTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync([new Note { Id = 1, Text = "a" }, new Note { Id = 2, Text = "b" }]);

		await foreach (Note _ in notes.QueryAsync(All()))
		{
			break;
		}

		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
		Assert.Equal(2, await notes.CountAsync(All()));
	}

	[Fact] // The insert reads its generated columns back through a reader.
	public async Task InsertReadingBack_GivesTheConnectionBack()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		using var rows = new DataRepository<GeneratedColumnReadBackTests.Stamped>(scope, Accessor);
		var entity = new GeneratedColumnReadBackTests.Stamped { Name = "a" };
		_ = await rows.ExecuteAsync("CREATE TABLE Stamped (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Version INTEGER NOT NULL, Upper TEXT GENERATED ALWAYS AS (upper(Name)) STORED)");

		await rows.InsertAsync(entity);

		Assert.Equal("A", entity.Upper);
		Assert.Equal(ConnectionState.Closed, scope.Connection.State);
	}

	[Fact]
	public void UnknownConnectionRelease_Throws()
	{
		// One check, in the options' setter: both name the setting.
		ArgumentOutOfRangeException options = Assert.Throws<ArgumentOutOfRangeException>(
			() => new DataConnectionScopeOptions { ConnectionRelease = (DataConnectionRelease)42 });
		ArgumentOutOfRangeException builder = Assert.Throws<ArgumentOutOfRangeException>(() =>
			new ServiceCollection().AddXData(data => data.UseSqlite("Data Source=notes.db").ConnectionRelease((DataConnectionRelease)42)));

		Assert.Equal("ConnectionRelease", options.ParamName);
		Assert.Equal("ConnectionRelease", builder.ParamName);
	}

	[Fact] // The provider's scopes of a named connection run the database's own dialect definition (UseSqlDialect).
	public async Task ProviderBuiltScope_TakesTheDatabasesDialectDefinition()
	{
		using var database = new SharedSqliteDatabase();
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = $"{database.ConnectionString};Provider=Microsoft.Data.Sqlite" })
			.Build();
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		services.AddXDataConnectionScopeFactoryProvider();
		services.AddXData(data => data.UseConnectionStringName("Db").UseSqlDialect(new KeepingDialect()));
		await using ServiceProvider provider = services.BuildServiceProvider();

		await using IDataConnectionScope scope = provider.GetRequiredService<IDataConnectionScopeFactoryProvider>().CreateScope("Db");
		using var notes = new DataRepository<Note>(scope, Accessor);
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(ConnectionState.Open, scope.Connection.State);
	}

	/// <summary>SQLite whose every connection lives with its scope.</summary>
	private sealed class KeepingDialect : SqliteDialect
	{
		public override bool KeepsConnectionOpen(string? connectionString) => true;
	}

	[Fact] // A command cancelled before it is sent leaves the deferred savepoint statement waiting for the next one.
	public async Task CancelledCommand_KeepsTheDeferredSavepoint()
	{
		using var database = new SharedSqliteDatabase();
		// The PostgreSQL definition defers savepoints; SQLite runs the SAVEPOINT statements it sends.
		await using var scope = new DataConnectionScope(new SqliteConnection(database.ConnectionString), SqlDialect.PostgreSql);
		using var notes = new DataRepository<Note>(scope, Accessor);
		using var cancelled = new CancellationTokenSource();
		await cancelled.CancelAsync();

		await using IDataTransaction transaction = await scope.BeginTransactionAsync();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		IDataTransaction savepoint = await scope.BeginSavepointAsync();
		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => notes.InsertAsync(new Note { Id = 2, Text = "b" }, cancelled.Token));
		await notes.InsertAsync(new Note { Id = 3, Text = "c" });
		await savepoint.RollbackAsync();
		await transaction.CommitAsync();

		Assert.Equal(1, database.Count());
	}

	[Fact] // A procedure sends the waiting statements on their own: cancelled before that send, it leaves them waiting.
	public async Task CancelledProcedure_KeepsTheDeferredSavepoint()
	{
		using var database = new SharedSqliteDatabase();
		// The PostgreSQL definition defers savepoints and accepts procedures; the connection runs a procedure's name as SQL.
		await using var scope = new DataConnectionScope(new RetryTests.FailingOpenConnection(database.ConnectionString, failures: 0), SqlDialect.PostgreSql);
		using var notes = new DataRepository<Note>(scope, Accessor);
		using var cancelled = new CancellationTokenSource();
		await cancelled.CancelAsync();

		await using IDataTransaction transaction = await scope.BeginTransactionAsync();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		IDataTransaction savepoint = await scope.BeginSavepointAsync();
		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			notes.ExecuteAsync(DataCommand.Procedure("INSERT INTO Notes (Id, Text) VALUES (2, 'b')"), cancelled.Token));
		await notes.InsertAsync(new Note { Id = 3, Text = "c" });
		await savepoint.RollbackAsync();
		await transaction.CommitAsync();

		Assert.Equal(1, database.Count());
	}
}
