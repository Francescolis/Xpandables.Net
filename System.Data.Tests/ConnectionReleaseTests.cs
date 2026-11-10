using Microsoft.Data.Sqlite;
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
}
