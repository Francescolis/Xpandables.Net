using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>P1: the paged total comes from <c>COUNT(*) OVER()</c> on the page itself, or from a COUNT when it cannot.</summary>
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
}

[Table("Tallies")]
[DataRecord]
public sealed class Tally
{
	public int Id { get; set; }

	public string Kind { get; set; } = "";
}
