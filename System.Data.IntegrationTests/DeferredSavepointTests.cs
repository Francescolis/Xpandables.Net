using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations.Schema;

using Microsoft.Extensions.Logging;

using Npgsql;

using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>On PostgreSQL a savepoint and its release travel with the next command instead of a round trip each.</summary>
public sealed class DeferredSavepointTests(PostgreSqlFixture db) : IClassFixture<PostgreSqlFixture>
{
	[Fact]
	public async Task Savepoint_TravelsWithTheNextCommand_ItsReleaseWithTheOneAfter()
	{
		await using Session session = await Session.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			session.Log.Clear();
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
				await savepoint.CommitAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 3, Name = "c" });
			await transaction.CommitAsync();
		}

		// The two inserts and the commit: no round trip of its own for the savepoint or its release.
		Assert.Equal(3, session.Log.RoundTrips);
		Assert.Equal(3, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_RolledBackAfterACommand_UndoesIt()
	{
		await using Session session = await Session.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
				await savepoint.RollbackAsync();
			}

			await transaction.CommitAsync();
		}

		Assert.Equal(1, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_RolledBackBeforeAnyCommand_SendsNothing()
	{
		await using Session session = await Session.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			session.Log.Clear();
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await savepoint.RollbackAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
			await transaction.CommitAsync();
		}

		Assert.Equal(2, session.Log.RoundTrips);
		Assert.Equal(2, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_ConflictingInsert_RollsBackToIt_AndTheTransactionCommits()
	{
		await using Session session = await Session.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await Assert.ThrowsAsync<PostgresException>(() => session.Marks.InsertAsync(new Mark { Id = 1, Name = "again" }));
				await savepoint.RollbackAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
			await transaction.CommitAsync();
		}

		Assert.Equal(2, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_NestedReleasedThenOuterRolledBack_UndoesBoth()
	{
		await using Session session = await Session.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction outer = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
				await using (IDataTransaction inner = await session.Scope.BeginSavepointAsync())
				{
					await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
					await inner.CommitAsync();
				}

				await outer.RollbackAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 3, Name = "c" });
			await transaction.CommitAsync();
		}

		Assert.Equal(1, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_ACommandTheCallerCreates_IsInsideIt()
	{
		await using Session session = await Session.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await using (Common.DbCommand command = session.Scope.CreateCommand())
				{
					command.CommandText = "INSERT INTO \"Marks\" VALUES (1, 'a')";
					_ = await command.ExecuteNonQueryAsync();
				}

				await savepoint.RollbackAsync();
			}

			await transaction.CommitAsync();
		}

		Assert.Equal(0, await session.CountAsync());
	}

	// A scope and a repository of marks over a data source that records what Npgsql sends.
	private sealed class Session : IAsyncDisposable
	{
		private NpgsqlDataSource _dataSource = null!;
		private DataConnectionFactory _factory = null!;

		public NpgsqlLog Log { get; } = new();

		public IDataConnectionScope Scope { get; private set; } = null!;

		public DataRepository<Mark> Marks { get; private set; } = null!;

		public static async Task<Session> StartAsync(PostgreSqlFixture db)
		{
			await db.RecreateAsync("Marks", "CREATE TABLE \"Marks\" (\"Id\" integer PRIMARY KEY, \"Name\" text NOT NULL)");
			var session = new Session();
			var builder = new NpgsqlDataSourceBuilder(db.FullConnectionString);
			builder.UseLoggerFactory(session.Log);
			session._dataSource = builder.Build();
			session._factory = new DataConnectionFactory(session._dataSource, SqlDialect.PostgreSql);
			session.Scope = await new DataConnectionScopeFactory(session._factory).CreateScopeAsync();
			session.Marks = new DataRepository<Mark>(session.Scope, new DataSqlServiceAccessor(new PostgreDataSqlBuilder(), new DataSqlMapper()));
			return session;
		}

		public async Task<long> CountAsync()
		{
			await using NpgsqlCommand count = _dataSource.CreateCommand("SELECT count(*) FROM \"Marks\"");
			return (long)(await count.ExecuteScalarAsync())!;
		}

		public async ValueTask DisposeAsync()
		{
			Marks.Dispose();
			await Scope.DisposeAsync();
			_factory.Dispose();
			await _dataSource.DisposeAsync();
		}
	}

	internal sealed class NpgsqlLog : ILoggerFactory, ILogger
	{
		private readonly ConcurrentQueue<string> _messages = new();

		public IReadOnlyCollection<string> Messages => _messages;

		public void Clear() => _messages.Clear();

		// Every operation Npgsql sends is one user action: a command, a savepoint, a release, a commit.
		public int RoundTrips => _messages.Count(message => message.StartsWith("StartUserAction", StringComparison.Ordinal));

		public ILogger CreateLogger(string categoryName) => this;

		public void AddProvider(ILoggerProvider provider) { }

		public void Dispose() { }

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			_messages.Enqueue($"{eventId.Name}: {formatter(state, exception)}");
	}
}

[Table("Marks")]
[DataRecord]
public sealed class Mark
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
