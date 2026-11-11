using System.Data.Common;
using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>A callback registered with <see cref="IDataTransaction.OnCommitted"/> runs once the work is committed.</summary>
public sealed class DataTransactionCommittedTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

	[Fact]
	public async Task TopLevel_RunsAfterItsCommit_Once()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using IDataTransaction transaction = await db.Scope.BeginTransactionAsync();
		transaction.OnCommitted(() => runs++);
		Assert.Equal(0, runs);

		await transaction.CommitAsync();

		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task TopLevel_SyncCommit_Runs()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		using IDataTransaction transaction = db.Scope.BeginTransaction();
		transaction.OnCommitted(() => runs++);
		transaction.Commit();

		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task TopLevel_RolledBackOrDisposed_DoesNotRun()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using (IDataTransaction transaction = await db.Scope.BeginTransactionAsync())
		{
			transaction.OnCommitted(() => runs++);
			await transaction.RollbackAsync();
		}

		await using (IDataTransaction transaction = await db.Scope.BeginTransactionAsync())
		{
			transaction.OnCommitted(() => runs++);
		}

		Assert.Equal(0, runs);
	}

	[Fact]
	public async Task TopLevel_RegisteredAfterCommit_RunsAtOnce_AndAfterRollback_Throws()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		IDataTransaction committed = await db.Scope.BeginTransactionAsync();
		await committed.CommitAsync();                                   // the scope disposes it on completion
		committed.OnCommitted(() => runs++);
		Assert.Equal(1, runs);

		IDataTransaction rolledBack = await db.Scope.BeginTransactionAsync();
		await rolledBack.RollbackAsync();
		Assert.Throws<InvalidOperationException>(() => rolledBack.OnCommitted(() => runs++));
	}

	[Fact]
	public async Task Joined_RunsOnlyAfterTheOuterCommit()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await using (IDataTransaction inner = await db.Scope.BeginTransactionAsync())
		{
			await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
			inner.OnCommitted(() => runs++);
			await inner.CommitAsync();
			inner.OnCommitted(() => runs++);                             // after the inner commit: still waits for the outer
		}

		Assert.Equal(0, runs);
		await outer.CommitAsync();

		Assert.Equal(2, runs);
	}

	[Fact]
	public async Task Joined_OuterRollback_DoesNotRun()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await using (IDataTransaction inner = await db.Scope.BeginTransactionAsync())
		{
			inner.OnCommitted(() => runs++);
			await inner.CommitAsync();
		}

		await outer.RollbackAsync();

		Assert.Equal(0, runs);
	}

	[Fact]
	public async Task Joined_InnerRefusal_DoesNotRun_AndRegisteringOnTheRefusedHandleThrows()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		outer.OnCommitted(() => runs++);
		await using (IDataTransaction inner = await db.Scope.BeginTransactionAsync())
		{
			inner.OnCommitted(() => runs++);
			await inner.RollbackAsync();
			Assert.Throws<InvalidOperationException>(() => inner.OnCommitted(() => runs++));
		}

		await Assert.ThrowsAsync<InvalidOperationException>(() => outer.CommitAsync());

		Assert.Equal(0, runs);
	}

	[Fact]
	public async Task Savepoint_Released_RunsAfterTheOuterCommit_RolledBack_DropsItsCallbacks()
	{
		await using SqliteDb db = await CreateAsync();
		int released = 0;
		int undone = 0;

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync())
		{
			savepoint.OnCommitted(() => released++);
			await savepoint.CommitAsync();
		}

		await using (IDataTransaction savepoint = await db.Scope.BeginSavepointAsync())
		{
			savepoint.OnCommitted(() => undone++);
			await savepoint.RollbackAsync();
			Assert.Throws<InvalidOperationException>(() => savepoint.OnCommitted(() => undone++));
		}

		Assert.Equal(0, released);
		await outer.CommitAsync();

		Assert.Equal(1, released);
		Assert.Equal(0, undone);
	}

	[Fact]
	public async Task EnclosingSavepointRollback_DropsTheCallbacksOfTheWorkItUndid()
	{
		await using SqliteDb db = await CreateAsync();
		int kept = 0;
		int undone = 0;

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		outer.OnCommitted(() => kept++);                                 // before the savepoint: not undone by it
		IDataTransaction a = await db.Scope.BeginSavepointAsync("a");
		IDataTransaction b = await db.Scope.BeginSavepointAsync("b");
		b.OnCommitted(() => undone++);
		await b.CommitAsync();                                           // released into a
		outer.OnCommitted(() => undone++);                               // registered after a was set
		await a.RollbackAsync();                                         // undoes b's work too

		await outer.CommitAsync();

		Assert.Equal(1, kept);
		Assert.Equal(0, undone);
	}

	[Fact]
	public async Task Savepoint_LeftOpen_CommitsWithTheOuter_AndItsCallbackRuns()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		IDataTransaction savepoint = await db.Scope.BeginSavepointAsync();
		await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
		savepoint.OnCommitted(() => runs++);

		await outer.CommitAsync();
		await savepoint.DisposeAsync();                                  // its transaction decided for it

		Assert.Equal(1, runs);
		Assert.Equal(1L, (long)(await db.ScalarAsync("SELECT COUNT(*) FROM Notes"))!);
	}

	[Fact]
	public void DisposedAfterAFailedRollback_RegisteringThrowsNotCommitted()
	{
		var transaction = new DataTransaction(new StubDbTransaction(failRollback: true));
		transaction.Dispose();                                           // the rollback fails: disposal still completes

		InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => transaction.OnCommitted(() => { }));

		Assert.Contains("will not be committed", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void CompletionHandlerThrowing_AfterTheCommit_StillRunsTheCallbacks()
	{
		int runs = 0;
		var transaction = new DataTransaction(new StubDbTransaction(failRollback: false), () => throw new InvalidOperationException("dispose failed"));
		transaction.OnCommitted(() => runs++);

		transaction.Commit();                                            // the commit is durable: the handler's failure is traced

		Assert.True(transaction.IsCommitted);
		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task Callback_BeginningTheNextTransaction_GetsANewOneOnTheReleasedScope()
	{
		await using SqliteDb db = await CreateAsync();
		int next = 0;

		await using IDataTransaction transaction = await db.Scope.BeginTransactionAsync();
		transaction.OnCommitted(() =>
		{
			Assert.Null(db.Scope.CurrentTransaction);
			using IDataTransaction following = db.Scope.BeginTransaction();
			following.OnCommitted(() => next++);
			following.Commit();
		});
		await transaction.CommitAsync();

		Assert.Equal(1, next);
	}

	[Fact]
	public async Task Callback_RegisteringAnother_WhileCallbacksRun_RunsItAtOnce()
	{
		await using SqliteDb db = await CreateAsync();
		var order = new List<string>();

		await using IDataTransaction transaction = await db.Scope.BeginTransactionAsync();
		transaction.OnCommitted(() =>
		{
			order.Add("first");
			transaction.OnCommitted(() => order.Add("nested"));
		});
		transaction.OnCommitted(() => order.Add("second"));
		await transaction.CommitAsync();

		Assert.Equal(["first", "nested", "second"], order);
	}

	[Fact]
	public async Task SyncDispose_WithoutACommit_DoesNotRun()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		using (IDataTransaction transaction = db.Scope.BeginTransaction())
		{
			transaction.OnCommitted(() => runs++);
		}

		Assert.Equal(0, runs);
	}

	private sealed class StubDbTransaction(bool failRollback) : DbTransaction
	{
		public override IsolationLevel IsolationLevel => IsolationLevel.Unspecified;

		protected override DbConnection? DbConnection => null;

		public override void Commit()
		{
		}

		public override void Rollback()
		{
			if (failRollback)
			{
				throw new InvalidOperationException("the connection is broken");
			}
		}
	}

	[Fact]
	public async Task FailingCallback_DoesNotFailTheCommit_AndTheNextOneRuns()
	{
		await using SqliteDb db = await CreateAsync();
		int runs = 0;

		await using IDataTransaction transaction = await db.Scope.BeginTransactionAsync();
		await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
		transaction.OnCommitted(() => throw new InvalidOperationException("callback failed"));
		transaction.OnCommitted(() => runs++);

		await transaction.CommitAsync();

		Assert.True(transaction.IsCommitted);
		Assert.Equal(1, runs);
		Assert.Equal(1L, (long)(await db.ScalarAsync("SELECT COUNT(*) FROM Notes"))!);
	}
}
