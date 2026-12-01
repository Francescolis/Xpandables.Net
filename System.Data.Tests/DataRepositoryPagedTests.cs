using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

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

	// Holds the first command until released: an enumeration then holds the scope.
	private sealed class HoldFirst : DataCommandInterceptor
	{
		private int _calls;

		public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public override async ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			if (Interlocked.Increment(ref _calls) == 1)
			{
				_ = Entered.TrySetResult();
				await Release.Task.ConfigureAwait(false);
			}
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

		// Asked first, the pagination keeps the page's reader open for the enumeration: disposing the sequence closes it.
		await using (IAsyncPagedEnumerable<Tally> before = db.Repository<Tally>().QueryPagedAsync(FirstPage()))
		{
			Assert.Equal(3, (await before.GetPaginationAsync()).TotalCount);
		}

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

	[Fact] // the pagination asked first (the HTTP result does) sent a COUNT, then the page computed COUNT(*) OVER() for nothing
	public async Task PagedTotal_AskedBeforeEnumeration_ReadsThePageAndItsTotalInOneCommand()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder).QueryPagedAsync(FirstPage());

		Pagination pagination = await page.GetPaginationAsync();
		List<Tally> rows = await page.ToListAsync();

		Assert.Equal((3, 1, 2), (pagination.TotalCount, pagination.CurrentPage, pagination.PageSize));
		Assert.Equal([1, 2], rows.Select(t => t.Id));
		Assert.Contains("COUNT(*) OVER()", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Fact] // the HTTP result's order: the pagination, then the paged serializer (which asks it again) and its enumeration
	public async Task PagedTotal_HttpResultOrder_IsOneCommand()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		await using IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder).QueryPagedAsync(FirstPage());
		using var body = new MemoryStream();

		_ = await page.GetPaginationAsync();
		var typeInfo = (JsonTypeInfo<Tally>)new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(typeof(Tally));
		await JsonSerializer.SerializeAsyncPaged(body, page, typeInfo);

		using JsonDocument json = JsonDocument.Parse(body.ToArray());
		Assert.Equal(3, json.RootElement.GetProperty("pagination").GetProperty("totalCount").GetInt32());
		Assert.Equal(2, json.RootElement.GetProperty("items").GetArrayLength());
		Assert.Contains("COUNT(*) OVER()", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Fact] // a read in progress holds the scope: the pagination asked first, the sequence neither enumerated nor disposed
	public async Task PagedTotal_AskedBeforeEnumeration_HoldsTheScopeUntilEnumeratedOrDisposed()
	{
		await using SqliteDb db = await CreateAsync();
		await using IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>().QueryPagedAsync(FirstPage());
		_ = await page.GetPaginationAsync();

		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
			() => db.Repository<Tally>().CountAsync(DataQuery.For<Tally>().Build()));

		Assert.Contains("QueryPagedAsync", refused.Message, StringComparison.Ordinal);
		Assert.Equal(2, (await page.ToListAsync()).Count);
		Assert.Equal(3, await db.Repository<Tally>().CountAsync(DataQuery.For<Tally>().Build()));
	}

	[Fact] // a pagination waiting on an enumeration the scope refused woke without a total and counted while the other ran
	public async Task PagedTotal_AskedWhileARefusedEnumerationEnds_WaitsForTheOneStillOpen()
	{
		await using SqliteDb db = await CreateAsync();

		for (int attempt = 0; attempt < 300; attempt++)
		{
			var hold = new HoldFirst();
			await using IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(hold).QueryPagedAsync(FirstPage());
			await using IAsyncEnumerator<Tally> running = page.GetAsyncEnumerator();
			Task<bool> first = running.MoveNextAsync().AsTask();
			await hold.Entered.Task;

			// A second enumeration is refused (one command at a time) while the pagination is asked.
			await using IAsyncEnumerator<Tally> refused = page.GetAsyncEnumerator();
			Task refusal = Task.Run(async () => await refused.MoveNextAsync());
			Task<Pagination> pagination = Task.Run(() => page.GetPaginationAsync());
			_ = await Assert.ThrowsAsync<InvalidOperationException>(() => refusal);
			await Task.Yield();
			_ = hold.Release.TrySetResult();

			Assert.Equal(3, (await pagination).TotalCount);
			Assert.True(await first);
			while (await running.MoveNextAsync())
			{
			}
		}
	}

	[Fact] // once the total is known, the page is read again without its COUNT(*) OVER() column
	public async Task PagedTotal_Known_SecondEnumerationReadsThePageWithoutTheTotalColumn()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder).QueryPagedAsync(FirstPage());

		_ = await page.GetPaginationAsync();
		Assert.Equal(2, (await page.ToListAsync()).Count);
		Assert.Equal(2, (await page.ToListAsync()).Count);

		Assert.Equal(2, recorder.Commands.Count);
		Assert.DoesNotContain("OVER()", recorder.Commands[1], StringComparison.Ordinal);
	}

	[Theory] // an empty first page has a total of 0 without a COUNT; an empty page beyond the end is counted
	[InlineData(0, 1)]
	[InlineData(10, 2)]
	public async Task PagedTotal_AskedBeforeEnumeration_EmptyPage(int skip, int commands)
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder).QueryPagedAsync(
			DataQuery.For<Tally>().Where(t => skip == 0 ? t.Kind == "none" : t.Kind != "none").OrderBy(t => t.Id).Skip(skip).Take(2).Build());

		Pagination pagination = await page.GetPaginationAsync();

		Assert.Empty(await page.ToListAsync());
		Assert.Equal(skip == 0 ? 0 : 3, pagination.TotalCount);
		Assert.Equal(commands, recorder.Commands.Count);
	}

	[Fact] // nothing is buffered: the reader stays open on the first row, so a page of any size is still one command
	public async Task PagedTotal_AskedBeforeEnumeration_LargePage_IsStillOneCommand()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();
		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>(recorder)
			.QueryPagedAsync(DataQuery.For<Tally>().OrderBy(t => t.Id).Skip(0).Take(100_000).Build());

		Assert.Equal(3, (await page.GetPaginationAsync()).TotalCount);
		Assert.Equal([1, 2, 3], (await page.ToListAsync()).Select(t => t.Id));

		Assert.Contains("COUNT(*) OVER()", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Fact] // the reader the pagination opened is closed with the sequence when no enumeration takes it
	public async Task PagedTotal_AskedBeforeEnumeration_DisposedUnread_ClosesTheReader()
	{
		await using SqliteDb db = await CreateAsync();
		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>().QueryPagedAsync(FirstPage());

		Assert.Equal(3, (await page.GetPaginationAsync()).TotalCount);
		await page.DisposeAsync();

		Assert.Equal(3, await db.Repository<Tally>().CountAsync(DataQuery.For<Tally>().Build()));
	}

	[Fact] // the enumeration that goes on from the started reader stops on its own token
	public async Task PagedTotal_AskedBeforeEnumeration_EnumerationCancelled_StopsAndClosesTheReader()
	{
		await using SqliteDb db = await CreateAsync();
		IAsyncPagedEnumerable<Tally> page = db.Repository<Tally>().QueryPagedAsync(FirstPage());
		_ = await page.GetPaginationAsync();
		using var cancel = new CancellationTokenSource();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (Tally _ in page.WithCancellation(cancel.Token))
			{
				await cancel.CancelAsync();
			}
		});

		Assert.Equal(3, await db.Repository<Tally>().CountAsync(DataQuery.For<Tally>().Build()));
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
