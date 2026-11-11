using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Transactions;

using Microsoft.Data.Sqlite;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>S2: savepoints roll back part of a transaction; an ambient System.Transactions transaction is respected.</summary>
public sealed class DataSavepointTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)",
		"CREATE TABLE Tags (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL UNIQUE)");

	private static async Task<long> CountAsync(SqliteDb db, string table = "Notes") => (long)(await db.ScalarAsync($"SELECT COUNT(*) FROM {table}"))!;

	[Fact]
	public async Task Savepoint_RollbackUndoesOnlyItsWork_OuterCommits()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync())
		{
			await notes.InsertAsync(new Note { Id = 2, Text = "b" });
			await savepoint.RollbackAsync();
		}

		await outer.CommitAsync();

		Assert.Equal(1, await CountAsync(db));
	}

	[Fact]
	public async Task Savepoint_Rollback_UndoesAnInnerRollbackAfterIt_OuterCommits()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync())
		{
			await using (IDataTransaction inner = await db.Scope.BeginTransactionAsync())
			{
				await notes.InsertAsync(new Note { Id = 2, Text = "b" });
				await inner.RollbackAsync();
			}

			await savepoint.RollbackAsync();
		}

		await outer.CommitAsync();

		Assert.Equal(1, await CountAsync(db));
	}

	[Fact]
	public async Task Savepoint_Rollback_KeepsAnInnerRollbackFromBeforeIt()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await (await db.Scope.BeginTransactionAsync()).RollbackAsync();
		await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync())
		{
			await savepoint.RollbackAsync();
		}

		await Assert.ThrowsAsync<InvalidOperationException>(() => outer.CommitAsync());
	}

	[Fact]
	public async Task Savepoint_Commit_KeepsItsWork()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync("named_sp"))
		{
			await notes.InsertAsync(new Note { Id = 2, Text = "b" });
			await savepoint.CommitAsync();
		}

		await outer.CommitAsync();

		Assert.Equal(1, await CountAsync(db));
	}

	[Fact]
	public async Task SavepointInsideParticipant_RollbackKeepsOuterUsable()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await notes.InsertAsync(new Note { Id = 1, Text = "a" });
		await using (IDataTransaction participant = await db.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync())
			{
				await notes.InsertAsync(new Note { Id = 2, Text = "b" });
				await savepoint.RollbackAsync();
			}

			await participant.CommitAsync();
		}

		await outer.CommitAsync();

		Assert.Equal(1, await CountAsync(db));
	}

	[Fact]
	public async Task Savepoint_WithoutTransaction_StartsOne()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction transaction = await db.Scope.BeginSavepointAsync();
		await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Same(transaction, db.Scope.CurrentTransaction);
		await transaction.RollbackAsync();
		Assert.Equal(0, await CountAsync(db));
	}

	[Fact]
	public async Task Savepoint_RejectsANameThatIsNotAnIdentifier()
	{
		await using SqliteDb db = await CreateAsync();
		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();

		await Assert.ThrowsAsync<ArgumentException>(() => db.Scope.BeginSavepointAsync("x; DROP TABLE Notes"));
	}

	[Fact]
	public async Task AmbientTransaction_BeginReturnsAParticipant()
	{
		// Opened inside the ambient transaction (SQLite cannot enlist a connection opened before it).
		await using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite);

		using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		Assert.True(scope.HasActiveTransaction);                                  // D4 (M4): the ambient transaction counts
		Assert.Throws<InvalidOperationException>(() => transaction.DbTransaction);
		await transaction.CommitAsync();
	}

	[Fact]
	public async Task AmbientTransaction_OnAnOpenConnectionThatCannotEnlist_Throws()
	{
		await using SqliteDb db = await CreateAsync();

		using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);

		await Assert.ThrowsAsync<NotSupportedException>(() => db.Scope.BeginTransactionAsync());
	}

	[Fact]
	public async Task BatchInsert_FailingRollback_KeepsTheOriginalException()
	{
		await using SqliteDb db = await CreateAsync();
		var scope = new FailingRollbackScope(db.Scope);
		var tags = new DataRepository<Tag>(scope, db.Accessor);
		List<Tag> rows = [.. Enumerable.Range(1, 1200).Select(i => new Tag { Id = i, Name = $"t{i}" })];
		rows[^1] = new Tag { Id = 5000, Name = "t1" };

		await Assert.ThrowsAnyAsync<DbException>(() => tags.InsertAsync(rows));

		Assert.Equal(0, await CountAsync(db, "Tags"));
	}

	private sealed class FailingRollbackScope(IDataConnectionScope inner) : IDataConnectionScope
	{
		public DbConnection Connection => inner.Connection;

		public SqlDialect Dialect => inner.Dialect;

		public SqlDialectDefinition Definition => inner.Definition;

		public IDataTransaction? CurrentTransaction => inner.CurrentTransaction;

		public bool HasActiveTransaction => inner.HasActiveTransaction;

		public async Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default) =>
			new FailingRollback(await inner.BeginTransactionAsync(isolationLevel, cancellationToken));

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) =>
			new FailingRollback(inner.BeginTransaction(isolationLevel));

		public DbCommand CreateCommand() => inner.CreateCommand();

		public DbCommand CreateCommand(SqlQueryResult queryResult) => inner.CreateCommand(queryResult);

		public void Dispose() { }

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class FailingRollback(IDataTransaction inner) : IDataTransaction
	{
		public DbTransaction DbTransaction => inner.DbTransaction;

		public IsolationLevel IsolationLevel => inner.IsolationLevel;

		public bool IsCompleted => inner.IsCompleted;

		public bool IsCommitted => inner.IsCommitted;

		public bool IsRolledBack => inner.IsRolledBack;

		public Task CommitAsync(CancellationToken cancellationToken = default) => inner.CommitAsync(cancellationToken);

		public void Commit() => inner.Commit();

		public async Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			await inner.RollbackAsync(cancellationToken);
			throw new InvalidOperationException("rollback failed");
		}

		public void Rollback()
		{
			inner.Rollback();
			throw new InvalidOperationException("rollback failed");
		}

		public void OnCommitted(Action callback) => inner.OnCommitted(callback);
		public void OnCommitted(Func<CancellationToken, ValueTask> callback) => inner.OnCommitted(callback);

		public void Dispose() => inner.Dispose();

		public ValueTask DisposeAsync() => inner.DisposeAsync();
	}
}

[Table("Tags")]
[DataRecord]
public sealed class Tag
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
