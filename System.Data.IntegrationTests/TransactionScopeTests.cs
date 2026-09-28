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
public sealed class TsNote
{
	public int Id { get; set; }

	public string Text { get; set; } = "";
}
