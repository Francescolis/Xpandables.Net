using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>The paged total comes from <c>COUNT(*) OVER()</c> on the page itself, or from a COUNT when it cannot.</summary>
public sealed class DataRepositoryPagedTests
{
	private sealed class Recorder : DataCommandInterceptor
	{
		public List<string> Commands { get; } = [];

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Commands.Add(context.CommandText);
			return ValueTask.CompletedTask;
		}
	}

	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Tallies (Id INTEGER PRIMARY KEY, Kind TEXT NOT NULL)",
		"INSERT INTO Tallies (Id, Kind) VALUES (1, 'a'), (2, 'a'), (3, 'b')");

	private static IDataQuery<Tally, Tally> FirstPage() => DataQuery.For<Tally>().OrderBy(t => t.Id).Skip(0).Take(2).Build();

	[Fact]
	public async Task PagedTotal_BeforeDuringAndAfterEnumeration()
	{
		await using SqliteDb db = await CreateAsync();

		IAsyncPagedEnumerable<Tally> before = db.Repository<Tally>().QueryPagedAsync(FirstPage());
		Assert.Equal(3, (await before.GetPaginationAsync()).TotalCount);

		var duringCommands = new Recorder();
		IAsyncPagedEnumerable<Tally> during = db.Repository<Tally>(duringCommands).QueryPagedAsync(FirstPage());
		int? totalDuring = null;
		await foreach (Tally _ in during)
		{
			totalDuring ??= (await during.GetPaginationAsync()).TotalCount;
		}

		var afterCommands = new Recorder();
		IAsyncPagedEnumerable<Tally> after = db.Repository<Tally>(afterCommands).QueryPagedAsync(FirstPage());
		Assert.Equal(2, (await after.ToListAsync()).Count);
		Pagination afterPagination = await after.GetPaginationAsync();

		Assert.Equal(3, totalDuring);
		Assert.Equal((3, 1, 2), (afterPagination.TotalCount, afterPagination.CurrentPage, afterPagination.PageSize));
		Assert.Single(duringCommands.Commands);
		Assert.Contains("COUNT(*) OVER()", Assert.Single(afterCommands.Commands), StringComparison.Ordinal);
	}

	[Fact]
	public async Task PagedTotal_Distinct_UsesASeparateCount()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();

		IAsyncPagedEnumerable<string> kinds = db.Repository<Tally>(recorder)
			.QueryPagedAsync(DataQuery.For<Tally>().Distinct().Select(t => t.Kind));
		int? totalDuring = null;
		await foreach (string _ in kinds)
		{
			totalDuring ??= (await kinds.GetPaginationAsync()).TotalCount;
		}

		Assert.Equal(2, totalDuring);
		Assert.All(recorder.Commands, sql => Assert.DoesNotContain("OVER()", sql, StringComparison.Ordinal));
	}

	[Fact]
	public async Task PagedTotal_EmptyPage_UsesASeparateCount()
	{
		await using SqliteDb db = await CreateAsync();

		IAsyncPagedEnumerable<Tally> beyond = db.Repository<Tally>()
			.QueryPagedAsync(DataQuery.For<Tally>().OrderBy(t => t.Id).Skip(10).Take(2).Build());
		Assert.Empty(await beyond.ToListAsync());
		Pagination pagination = await beyond.GetPaginationAsync();

		Assert.Equal((3, 6), (pagination.TotalCount, pagination.CurrentPage));
	}

	[Fact] // an aggregate without GROUP BY reads one row: its total is 1 whether asked before or after the enumeration
	public async Task PagedTotal_AggregateWithoutGroupBy_IsTheSameBeforeAndAfterEnumeration()
	{
		await using SqliteDb db = await CreateAsync();
		var afterCommands = new Recorder();

		IAsyncPagedEnumerable<int> before = db.Repository<Tally>().QueryPagedAsync(DataQuery.For<Tally>().Select(t => SqlFunctions.Count()));
		Pagination beforePagination = await before.GetPaginationAsync();
		Assert.Equal(3, Assert.Single(await before.ToListAsync()));

		IAsyncPagedEnumerable<int> after = db.Repository<Tally>(afterCommands).QueryPagedAsync(DataQuery.For<Tally>().Select(t => SqlFunctions.Count()));
		Assert.Equal(3, Assert.Single(await after.ToListAsync()));
		Pagination afterPagination = await after.GetPaginationAsync();

		Assert.Equal<(int?, int?)>((1, 1), (beforePagination.TotalCount, afterPagination.TotalCount));
		Assert.All(afterCommands.Commands, sql => Assert.DoesNotContain("OVER()", sql, StringComparison.Ordinal));
	}

	[Fact] // HAVING without GROUP BY rejects the one aggregate row: no row, a total of 0
	public async Task PagedTotal_HavingWithoutGroupBy_CountsTheRowsTheQueryReads()
	{
		await using SqliteDb db = await CreateAsync();

		IAsyncPagedEnumerable<int> rejected = db.Repository<Tally>()
			.QueryPagedAsync(DataQuery.For<Tally>().Having(t => SqlFunctions.Count() > 5).Select(t => SqlFunctions.Count()));

		Assert.Equal(0, (await rejected.GetPaginationAsync()).TotalCount);
		Assert.Empty(await rejected.ToListAsync());
	}

	[Fact]
	public void Count_OfAnAggregateWithoutGroupBy_CountsItsDerivedTable()
	{
		string sql = new LiteDataSqlBuilder().BuildCount(DataQuery.For<Tally>().Where(t => t.Kind == "a").Select(t => SqlFunctions.Sum(t.Id))).Sql;

		Assert.StartsWith("SELECT COUNT(*) FROM (SELECT COUNT(*) AS c0", sql, StringComparison.Ordinal);
		Assert.EndsWith(") CountQuery", sql, StringComparison.Ordinal);
	}

	[Fact] // the token given to QueryPagedAsync cancels the pagination's COUNT too, not only the enumeration
	public async Task PagedTotal_QueryToken_CancelsThePaginationCount()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		using var cancel = new CancellationTokenSource();
		await cancel.CancelAsync();

		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder).QueryPagedAsync(FirstPage(), cancel.Token);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await page.ToListAsync());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => page.GetPaginationAsync());
		Assert.Empty(recorder.Commands);
	}

	[Fact] // PostgreSQL refuses a window function with FOR UPDATE: a locking page counts separately
	public async Task PagedTotal_ForUpdateSkipLocked_UsesASeparateCount()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		await using IDataTransaction transaction = await db.Scope.BeginTransactionAsync();

		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder)
			.QueryPagedAsync(DataQuery.For<Tally>().OrderBy(t => t.Id).Skip(0).Take(2).ForUpdateSkipLocked().Build());
		Assert.Equal(2, (await page.ToListAsync()).Count);

		Assert.Equal(3, (await page.GetPaginationAsync()).TotalCount);
		Assert.All(recorder.Commands, sql => Assert.DoesNotContain("OVER()", sql, StringComparison.Ordinal));
	}
}

[Table("Tallies")]
[DataRecord]
public sealed class Tally
{
	public int Id { get; set; }

	public string Kind { get; set; } = "";
}
