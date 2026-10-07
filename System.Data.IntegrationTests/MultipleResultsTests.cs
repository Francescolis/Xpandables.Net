using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>On PostgreSQL several queries are read in one round trip (a DbBatch), a waiting savepoint with them.</summary>
public sealed class MultipleResultsTests(PostgreSqlFixture db) : IClassFixture<PostgreSqlFixture>
{
	[Fact]
	public async Task QueryAsync_SeveralQueries_OneRoundTrip()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);
		await session.Marks.InsertAsync([new Mark { Id = 1, Name = "a" }, new Mark { Id = 2, Name = "b" }]);
		IDataQuery<Mark, string> names = DataQuery.For<Mark>().OrderBy(m => m.Id).Select(m => m.Name);
		IDataQuery<Mark, Mark> second = DataQuery.For<Mark>().Where(m => m.Id == 2).Build();
		session.Log.Clear();

		DataResults results = await session.Marks.QueryAsync(CancellationToken.None, names, second);

		Assert.Equal(1, session.Log.RoundTrips);
		Assert.Equal(["a", "b"], results.Of(names));
		Assert.Equal("b", Assert.Single(results.Of(second)).Name);
	}

	[Fact]
	public async Task QueryAsync_AfterADeferredSavepoint_ReadsInsideIt()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);
		IDataQuery<Mark, Mark> all = DataQuery.For<Mark>().Build();
		IDataQuery<Mark, int> ids = DataQuery.For<Mark>().Select(m => m.Id);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				DataResults results = await session.Marks.QueryAsync(CancellationToken.None, all, ids);
				Assert.Empty(results.Of(all));
				await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
				await savepoint.RollbackAsync();
			}

			await transaction.CommitAsync();
		}

		Assert.Equal(0, await session.CountAsync());
	}
}
