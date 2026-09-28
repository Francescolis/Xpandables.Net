using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>S2: a transaction begun inside another joins it; an inner rollback cannot be committed by the outer.</summary>
public sealed class DataTransactionNestingTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

	private static async Task<long> CountAsync(SqliteDb db) => (long)(await db.ScalarAsync("SELECT COUNT(*) FROM Notes"))!;

	[Fact]
	public async Task InnerCommit_OuterCommit_Persists()
	{
		await using SqliteDb db = await CreateAsync();

		await using (IDataTransaction outer = await db.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction inner = await db.Scope.BeginTransactionAsync())
			{
				await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
				await inner.CommitAsync();
			}

			await outer.CommitAsync();
		}

		Assert.Equal(1, await CountAsync(db));
	}

	[Fact]
	public async Task InnerRollback_OuterCommitThrows_NothingPersisted()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
		await using (IDataTransaction inner = await db.Scope.BeginTransactionAsync())
		{
			await inner.RollbackAsync();
		}

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => outer.CommitAsync());

		Assert.Contains("inner transaction", error.Message, StringComparison.Ordinal);
		Assert.True(outer.IsRolledBack);
		Assert.Equal(0, await CountAsync(db));
	}

	[Fact]
	public async Task UncommittedParticipantDisposal_MarksRollbackOnly()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
		await using (await db.Scope.BeginTransactionAsync())
		{
		}

		Assert.True(Assert.IsType<DataTransaction>(outer).IsRollbackOnly);
		await Assert.ThrowsAsync<InvalidOperationException>(() => outer.CommitAsync());
		Assert.Equal(0, await CountAsync(db));
	}

	[Fact]
	public async Task JoinedTransaction_IsTheOuterDbTransaction()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		await using IDataTransaction inner = await db.Scope.BeginTransactionAsync();

		Assert.Same(outer.DbTransaction, inner.DbTransaction);
		Assert.Same(outer, db.Scope.CurrentTransaction);
	}

	[Fact]
	public async Task JoinWithDifferentIsolation_Throws()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction outer = await db.Scope.BeginTransactionAsync(IsolationLevel.Serializable);

		await Assert.ThrowsAsync<InvalidOperationException>(() => db.Scope.BeginTransactionAsync(IsolationLevel.ReadUncommitted));
	}

	[Fact]
	public async Task SecondCommit_Throws_NamingTheState()
	{
		await using SqliteDb db = await CreateAsync();

		await using IDataTransaction transaction = await db.Scope.BeginTransactionAsync();
		await transaction.CommitAsync();

		InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.CommitAsync());

		Assert.Contains("committed", error.Message, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(typeof(IDataConnectionScope))]
	[InlineData(typeof(IDataUnitOfWork))]
	public void DefaultIsolation_IsUnspecified(Type type)
	{
		Assert.All(
			type.GetMethods().Where(method => method.Name is "BeginTransaction" or "BeginTransactionAsync"),
			method => Assert.Equal(IsolationLevel.Unspecified, method.GetParameters()[0].DefaultValue));
	}
}
