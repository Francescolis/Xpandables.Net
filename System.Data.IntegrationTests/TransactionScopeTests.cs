using System.ComponentModel.DataAnnotations.Schema;
using System.Transactions;

using Microsoft.Data.SqlClient;

using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>An ambient System.Transactions transaction decides the outcome of the repository's writes.</summary>
public sealed class TransactionScopeTests(SqlServerFixture db) : IClassFixture<SqlServerFixture>
{
	[Fact]
	public async Task TransactionScope_Commit_And_Rollback()
	{
		await db.RecreateAsync("TsNotes", "CREATE TABLE [TsNotes] ([Id] int PRIMARY KEY, [Text] nvarchar(50) NOT NULL)");

		await InsertAsync(1, complete: true);
		await InsertAsync(2, complete: false);

		TsNote note = Assert.Single(await db.Repository<TsNote>().QueryAsync(DataQuery.For<TsNote>().Build()).ToListAsync());
		Assert.Equal(1, note.Id);
	}

	[Fact]
	public async Task OnCommitted_RunsWhenTheScopeCompletes_NotWhenItAborts()
	{
		await db.RecreateAsync("TsHook", "CREATE TABLE [TsHook] ([Id] int PRIMARY KEY, [Text] nvarchar(50) NOT NULL)");
		var visible = new List<int>();
		var handles = new Dictionary<bool, IDataTransaction>();

		foreach (bool complete in new[] { false, true })
		{
			using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
			await using (var connection = new SqlConnection(db.FullConnectionString))
			await using (var scope = new DataConnectionScope(connection, SqlDialect.SqlServer))
			{
				await using IDataTransaction transaction = await scope.BeginTransactionAsync();
				using var repository = new DataRepository<TsHook>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));
				await repository.InsertAsync(new TsHook { Id = complete ? 2 : 1, Text = "x" });
				await transaction.CommitAsync();
				transaction.OnCommitted(() => visible.Add(CountRows()));    // durable: another connection sees the row
				handles[complete] = transaction;
			}

			Assert.Empty(visible);
			if (complete)
			{
				ambient.Complete();
			}
		}

		Assert.Equal([1], visible);

		// Once the scope is gone, the handle answers from the outcome it recorded.
		int late = 0;
		handles[true].OnCommitted(() => late++);
		Assert.Equal(1, late);
		Assert.Throws<InvalidOperationException>(() => handles[false].OnCommitted(() => late++));
	}

	private int CountRows()
	{
		var builder = new SqlConnectionStringBuilder(db.FullConnectionString) { Enlist = false };
		using var connection = new SqlConnection(builder.ConnectionString);
		connection.Open();
		using var command = new SqlCommand("SELECT COUNT(*) FROM [TsHook]", connection);
		return (int)command.ExecuteScalar();
	}

	[Fact] // D4: backlog M1 and M4
	public async Task Ambient_HasAnActiveTransaction_AndRefusesASavepoint()
	{
		using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
		await using var connection = new SqlConnection(db.FullConnectionString);
		await using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		Assert.True(scope.HasActiveTransaction);
		NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => scope.BeginSavepointAsync());
		Assert.Contains("local transaction", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TransactionScope_AfterTheConnectionOpened_EnlistsIt()
	{
		await db.RecreateAsync("TsLate", "CREATE TABLE [TsLate] ([Id] int PRIMARY KEY, [Text] nvarchar(50) NOT NULL)");
		await using var connection = new SqlConnection(db.FullConnectionString);
		await using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var repository = new DataRepository<TsLate>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));
		_ = await repository.CountAsync(DataQuery.For<TsLate>().Build());                 // opens the connection first

		using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
		{
			await using IDataTransaction transaction = await scope.BeginTransactionAsync();
			await repository.InsertAsync(new TsLate { Id = 1, Text = "x" });
			await transaction.CommitAsync();
		}                                                                                 // not completed: rolled back

		Assert.Equal(0, await db.Repository<TsLate>().CountAsync(DataQuery.For<TsLate>().Build()));
	}

	private async Task InsertAsync(int id, bool complete)
	{
		using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
		await using (var connection = new SqlConnection(db.FullConnectionString))
		await using (var scope = new DataConnectionScope(connection, SqlDialect.SqlServer))
		{
			await using IDataTransaction transaction = await scope.BeginTransactionAsync();
			using var repository = new DataRepository<TsNote>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

			await repository.InsertAsync(new TsNote { Id = id, Text = "x" });
			await transaction.CommitAsync();
		}

		if (complete)
		{
			ambient.Complete();
		}
	}
}

[Table("TsNotes")]
[DataRecord]
public sealed class TsNote
{
	public int Id { get; set; }

	public string Text { get; set; } = "";
}

[Table("TsLate")]
[DataRecord]
public sealed class TsLate
{
	public int Id { get; set; }

	public string Text { get; set; } = "";
}

[Table("TsHook")]
[DataRecord]
public sealed class TsHook
{
	public int Id { get; set; }

	public string Text { get; set; } = "";
}
