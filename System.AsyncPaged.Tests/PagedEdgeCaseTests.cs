using System.Globalization;
using System.IO.Pipelines;
using System.Linq.Expressions;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.AsyncPaged.Tests;

/// <summary>Edge cases of paging: overflow, cursor precision, failures, ordering, query normalization, disposal.</summary>
public sealed class PagedEdgeCaseTests
{
	[Fact] // a total clamped to int.MaxValue with a page size above 1
	public void TotalPages_AtTheIntLimit_DoesNotOverflow()
	{
		Pagination pagination = Pagination.FromSkipTake(0, 20, long.MaxValue);

		Assert.Equal((int.MaxValue / 20) + 1, pagination.TotalPages);
		_ = JsonSerializer.Serialize(pagination, PaginationJsonContext.Default.Pagination);
	}

	[Fact] // a far page: Skip saturates, the page predicates compare in 64 bits
	public void FarPage_DoesNotOverflow()
	{
		Pagination pagination = Pagination.Create(100, 30_000_000, totalCount: 1000);

		Assert.True(pagination.IsLastPage);
		Assert.False(pagination.HasNextPage);
		Assert.Equal(int.MaxValue, pagination.Skip);
	}

	[Theory] // keyset paging over timestamps a tick apart: the token keeps every fraction and the offset
	[InlineData(true)]
	[InlineData(false)]
	public async Task Cursor_DateTimeOffset_PagesRowsATickApart(bool inMemory)
	{
		DateTimeOffset start = new DateTimeOffset(2026, 8, 9, 13, 45, 30, TimeSpan.FromHours(2)).AddTicks(1234567);
		Row[] rows = [.. Enumerable.Range(0, 5).Select(i => new Row(start.AddTicks(4 - i), default, default))];

		(List<DateTimeOffset> read, List<(DateTimeOffset Last, string Key)> tokens) = await PageOneByOneAsync(inMemory, rows, r => r.At, r => r.At);

		Assert.Equal(rows.Select(r => r.At).Order(), read);
		Assert.Equal(4, tokens.Count);
		Assert.All(tokens, token => Assert.Equal(token.Last.ToString("O", CultureInfo.InvariantCulture), token.Key));
	}

	[Theory] // ticks and kind
	[InlineData(true)]
	[InlineData(false)]
	public async Task Cursor_DateTime_PagesRowsATickApart(bool inMemory)
	{
		DateTime start = new DateTime(2026, 8, 9, 13, 45, 30, DateTimeKind.Utc).AddTicks(1234567);
		Row[] rows = [.. Enumerable.Range(0, 5).Select(i => new Row(default, start.AddTicks(4 - i), default))];

		(List<DateTime> read, List<(DateTime Last, string Key)> tokens) = await PageOneByOneAsync(inMemory, rows, r => r.When, r => r.When);

		Assert.Equal(rows.Select(r => r.When).Order(), read);
		Assert.All(read, value => Assert.Equal(DateTimeKind.Utc, value.Kind));
		Assert.Equal(4, tokens.Count);
		Assert.All(tokens, token => Assert.Equal(token.Last.ToString("O", CultureInfo.InvariantCulture), token.Key));
	}

	[Theory] // seconds and fractions
	[InlineData(true)]
	[InlineData(false)]
	public async Task Cursor_TimeOnly_PagesRowsATickApart(bool inMemory)
	{
		TimeOnly start = new(13, 45, 30, 123);
		Row[] rows = [.. Enumerable.Range(0, 5).Select(i => new Row(default, default, start.Add(TimeSpan.FromTicks(4 - i))))];

		(List<TimeOnly> read, _) = await PageOneByOneAsync(inMemory, rows, r => r.Time, r => r.Time);

		Assert.Equal(rows.Select(r => r.Time).Order(), read);
	}

	[Theory] // the D format, compared as a Guid
	[InlineData(true)]
	[InlineData(false)]
	public async Task Cursor_Guid_PagesRowsInOrder(bool inMemory)
	{
		Row[] rows = [.. Enumerable.Range(0, 5).Select(i => new Row(default, default, default, new Guid(4 - i, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)))];

		(List<Guid> read, List<(Guid Last, string Key)> tokens) = await PageOneByOneAsync(inMemory, rows, r => r.Uid, r => r.Uid);

		Assert.Equal(rows.Select(r => r.Uid).Order(), read);
		Assert.All(tokens, token => Assert.Equal(token.Last.ToString("D", CultureInfo.InvariantCulture), token.Key));
	}

	// One row per page, in memory or through a provider that is not; each token is read back with its page's last key.
	private static async Task<(List<TKey> Read, List<(TKey Last, string Key)> Tokens)> PageOneByOneAsync<TKey>(
		bool inMemory,
		Row[] rows,
		Expression<Func<Row, TKey>> selector,
		Func<Row, TKey> keyOf)
	{
		CursorOptions<Row> cursor = CursorOptions.Create(selector, keyOf);
		List<TKey> read = [];
		List<(TKey Last, string Key)> tokens = [];
		ContinuationToken? applied = null;
		do
		{
			IQueryable<Row> query = inMemory ? rows.AsQueryable() : new ForeignQueryable<Row>(rows.AsQueryable());
			IAsyncPagedEnumerable<Row> page = query.Take(1)
				.ToAsyncPagedEnumerable(cursor.WithAppliedToken(applied), new PaginationOptions { SkipTotal = !inMemory });
			List<TKey> keys = [.. (await page.ToListAsync()).Select(keyOf)];
			read.AddRange(keys);
			string? token = (await page.GetPaginationAsync()).ContinuationToken;
			if (token is not null)
			{
				tokens.Add((keys[^1], ContinuationToken.Parse(token).Key!));
			}

			applied = cursor.ParseToken(token);
		}
		while (applied is not null);

		return (read, tokens);
	}

	[Fact] // a failure of the header is recorded: the next consumer sees it, not a pipe error
	public async Task NegativeCount_IsAJsonException_ReportedToTheNextConsumer()
	{
		var pipe = new Pipe();
		await pipe.Writer.WriteAsync("""{"pagination":{"pageSize":-1,"currentPage":1,"continuationToken":null,"totalCount":null},"items":[1]}"""u8.ToArray());
		await pipe.Writer.CompleteAsync();
		IAsyncPagedEnumerable<int> paged = JsonSerializer.DeserializeAsyncPagedEnumerable(pipe.Reader, TestItemJsonContext.Default.Int32);

		await Assert.ThrowsAsync<JsonException>(() => paged.GetPaginationAsync());
		await Assert.ThrowsAsync<JsonException>(async () =>
		{
			await foreach (int _ in paged)
			{
			}
		});
	}

	[Fact] // an ordered sequence starts from the pagination already computed, like any other sequence
	public async Task Ordered_PageAware_StartsFromTheComputedPagination()
	{
		IOrderedAsyncPagedEnumerable<int> ordered = AsyncEnumerable.Range(1, 4)
			.ToAsyncPagedEnumerable(Pagination.Create(2, 1, totalCount: 10))
			.OrderBy(x => x);
		_ = await ordered.GetPaginationAsync();

		await using IAsyncPagedEnumerator<int> enumerator = ordered.WithStrategy(PaginationStrategy.PageAware).GetAsyncEnumerator();
		for (int i = 0; i < 3; i++)
		{
			Assert.True(await enumerator.MoveNextAsync());
		}

		Assert.Equal((2, 2, (int?)null), (enumerator.Pagination.PageSize, enumerator.Pagination.CurrentPage, enumerator.Pagination.TotalCount));
	}

	[Fact] // a Take inside a predicate is not the page: only the query's own chain is read and stripped
	public void Normalize_SubqueryTake_IsNeitherReportedNorRemoved()
	{
		IQueryable<int> query = Enumerable.Range(1, 100).AsQueryable()
			.Where(x => new[] { x, x }.AsQueryable().Take(1).Any())
			.Skip(40)
			.Take(20);

		(IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

		Assert.Equal((40, 20), (skip, take));
		string expression = normalized.Expression.ToString();
		Assert.Contains("Take(1)", expression, StringComparison.Ordinal);
		Assert.DoesNotContain("Skip(40)", expression, StringComparison.Ordinal);
		Assert.DoesNotContain("Take(20)", expression, StringComparison.Ordinal);
	}

	[Fact]
	public async Task GetAsyncEnumerator_AfterDispose_Throws()
	{
		IAsyncPagedEnumerable<int> sequence = AsyncPagedEnumerable.Create(AsyncEnumerable.Range(1, 3), _ => ValueTask.FromResult(Pagination.Empty));
		await sequence.DisposeAsync();

		Assert.Throws<ObjectDisposedException>(() => sequence.GetAsyncEnumerator());
	}

	[Fact]
	public void Enumerator_Create_NullSource_Throws() =>
		Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerator.Create<int>(null!));

	[Fact] // the offset token means "a next page exists": on the first page, not on the last
	public async Task Queryable_ContinuationToken_PointsToTheNextPage()
	{
		IQueryable<int> source = Enumerable.Range(1, 50).AsQueryable();

		Assert.Equal(ContinuationToken.ForOffset(20).Format(), (await source.Take(20).ToAsyncPagedEnumerable().GetPaginationAsync()).ContinuationToken);
		Assert.Equal(ContinuationToken.ForOffset(40).Format(), (await source.Skip(20).Take(20).ToAsyncPagedEnumerable().GetPaginationAsync()).ContinuationToken);
		Assert.Null((await source.Skip(40).Take(20).ToAsyncPagedEnumerable().GetPaginationAsync()).ContinuationToken);
	}

	[Fact]
	public async Task Queryable_PageNearTheIntLimit_DoesNotOverflow()
	{
		Pagination pagination = await Enumerable.Range(1, 3).AsQueryable().Skip(int.MaxValue - 5).Take(10).ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Null(pagination.ContinuationToken);
	}

	[Fact] // the method's token is the sequence's: a token used for an earlier pagination read does not end it
	public async Task ReadFromJson_EarlierPaginationToken_DoesNotCancelTheLaterEnumeration()
	{
		using var content = new StringContent("""{"pagination":{"pageSize":2,"currentPage":1,"continuationToken":null,"totalCount":2},"items":[1,2]}""", Encoding.UTF8, "application/json");
		IAsyncPagedEnumerable<int> sequence = content.ReadFromJsonAsAsyncPagedEnumerable(TestItemJsonContext.Default.Int32);
		using var cts = new CancellationTokenSource();
		_ = await sequence.GetPaginationAsync(cts.Token);
		await cts.CancelAsync();

		List<int> items = [];
		await foreach (int item in sequence)
		{
			items.Add(item);
		}

		Assert.Equal([1, 2], items);
	}

	[Fact] // a page below a filter is not the page of the query: nothing is reported or removed
	public void Normalize_PageBelowAFilter_IsNotThePage()
	{
		IQueryable<int> query = Enumerable.Range(1, 100).AsQueryable().Skip(40).Take(20).Where(x => x % 2 == 0);

		(IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

		Assert.Equal(((int?)null, (int?)null), (skip, take));
		Assert.Equal(10, normalized.Count());
	}

	[Fact] // Take then Skip: the Skip at the top is the offset of the page, over the rows the Take keeps
	public void Normalize_TakeThenSkip_ReportsTheOffsetOverTheTakenRows()
	{
		IQueryable<int> query = Enumerable.Range(1, 100).AsQueryable().Take(20).Skip(40);

		(IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

		Assert.Equal(((int?)40, (int?)null), (skip, take));
		Assert.Equal(20, normalized.Count());
	}

	[Fact] // a projection over the page keeps the page
	public void Normalize_PageBelowAProjection_IsThePage()
	{
		IQueryable<int> query = Enumerable.Range(1, 100).AsQueryable().Skip(40).Take(20).Select(x => x * 2);

		(IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

		Assert.Equal(((int?)40, (int?)20), (skip, take));
		Assert.Equal(100, normalized.Count());
	}

	[Fact] // a Skip below a projection below the Take is the page's offset: Take(Select(Skip(source)))
	public void Normalize_SkipBelowAProjectionBelowTheTake_IsThePage()
	{
		IQueryable<int> query = Enumerable.Range(1, 100).AsQueryable().Skip(40).Select(x => x * 2).Take(20);

		(IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

		Assert.Equal(((int?)40, (int?)20), (skip, take));
		Assert.Equal(Enumerable.Range(1, 100).Select(x => x * 2), normalized);
	}

	[Theory] // Skip(offset).Select(f).Take(n): each page's token points to the next page, so the chain ends
	[InlineData(false)]
	[InlineData(true)]
	public async Task Queryable_SkipBelowAProjection_TokenAdvances(bool skipTotal)
	{
		int[] rows = [.. Enumerable.Range(0, 12)];
		List<int[]> pages = [];
		List<long> offsets = [];
		long offset = 0;
		do
		{
			IQueryable<int> query = rows.AsQueryable().Skip((int)offset).Select(x => x * 10).Take(5);
			await using IAsyncPagedEnumerable<int> page = query.ToAsyncPagedEnumerable(null, new PaginationOptions { SkipTotal = skipTotal });
			pages.Add(await page.ToArrayAsync());
			string? token = (await page.GetPaginationAsync()).ContinuationToken;
			offset = token is null ? 0 : ContinuationToken.Parse(token).Offset;
			offsets.Add(offset);
		}
		while (offset > 0 && pages.Count < 5);

		Assert.Equal([5L, 10L, 0L], offsets);
		Assert.Equal([[0, 10, 20, 30, 40], [50, 60, 70, 80, 90], [100, 110]], pages);
	}

	[Fact] // an operator that is not known to keep the rows (a provider's filter) ends the search: the page below it is no page
	public async Task Normalize_PageBelowAnUnknownOperator_IsNotThePage()
	{
		IQueryable<int> query = Enumerable.Range(1, 10).AsQueryable().Take(4).EveryOtherRow();

		(IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);
		await using IAsyncPagedEnumerable<int> paged = query.ToAsyncPagedEnumerable(null, new PaginationOptions { SkipTotal = true });

		Assert.Equal(((int?)null, (int?)null), (skip, take));
		Assert.Same(query.Expression, normalized.Expression);
		Assert.Equal([1, 3], await paged.ToListAsync());
	}

	[Fact] // Queryable.Take reads a negative count as 0: an empty page, not a failing pagination
	public async Task Queryable_NegativeTake_IsAnEmptyPage()
	{
		IQueryable<int> query = Enumerable.Range(1, 10).AsQueryable().Take(-1);
		await using IAsyncPagedEnumerable<int> counted = query.ToAsyncPagedEnumerable();
		await using IAsyncPagedEnumerable<int> skipTotal = query.ToAsyncPagedEnumerable(null, new PaginationOptions { SkipTotal = true });

		Pagination pagination = await counted.GetPaginationAsync();
		Pagination unknownTotal = await skipTotal.GetPaginationAsync();

		Assert.Empty(await counted.ToListAsync());
		Assert.Equal((0, 0, (int?)10, (string?)null), (pagination.PageSize, pagination.CurrentPage, pagination.TotalCount, pagination.ContinuationToken));
		Assert.Equal((0, (string?)null), (unknownTotal.PageSize, unknownTotal.ContinuationToken));
	}

	[Fact] // skip = int.MaxValue, take = 1: the page number saturates
	public async Task Queryable_LastPossiblePage_DoesNotOverflow()
	{
		Pagination pagination = await Enumerable.Range(1, 3).AsQueryable().Skip(int.MaxValue).Take(1).ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Equal(int.MaxValue, pagination.CurrentPage);
	}

	[Fact]
	public void FromSkipTake_LastPossiblePage_DoesNotOverflow() =>
		Assert.Equal(int.MaxValue, Pagination.FromSkipTake(int.MaxValue, 1, null).CurrentPage);

	[Fact]
	public void NextPage_AtTheIntLimit_Saturates() =>
		Assert.Equal(int.MaxValue, Pagination.Create(1, int.MaxValue).NextPage().CurrentPage);

	[Fact] // Queryable.Skip reads a negative count as 0: the next page is the second one
	public async Task Queryable_NegativeSkip_PointsToTheSecondPage()
	{
		Pagination pagination = await Enumerable.Range(1, 50).AsQueryable().Skip(-5).Take(20).ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Equal((ContinuationToken.ForOffset(20).Format(), 1), (pagination.ContinuationToken, pagination.CurrentPage));
	}

	[Fact] // a ThenBy view starts from the pagination its parent computed
	public async Task Ordered_ThenBy_StartsFromTheParentsPagination()
	{
		IOrderedAsyncPagedEnumerable<int> ordered = AsyncEnumerable.Range(1, 4)
			.ToAsyncPagedEnumerable(Pagination.Create(2, 1, totalCount: 10))
			.OrderBy(x => x);
		_ = await ordered.GetPaginationAsync();

		await using IAsyncPagedEnumerator<int> enumerator = ordered.ThenBy(x => -x).GetAsyncEnumerator();

		Assert.Equal((2, 1, (int?)null), (enumerator.Pagination.PageSize, enumerator.Pagination.CurrentPage, enumerator.Pagination.TotalCount));
	}

	[Fact] // the failure the enumeration meets first is reported to a later pagination read
	public async Task NegativeCount_SeenByTheEnumeration_IsReportedToALaterPaginationRead()
	{
		var pipe = new Pipe();
		await pipe.Writer.WriteAsync("""{"pagination":{"pageSize":-1,"currentPage":1,"continuationToken":null,"totalCount":null},"items":[1]}"""u8.ToArray());
		await pipe.Writer.CompleteAsync();
		IAsyncPagedEnumerable<int> paged = JsonSerializer.DeserializeAsyncPagedEnumerable(pipe.Reader, TestItemJsonContext.Default.Int32);

		await Assert.ThrowsAsync<JsonException>(async () =>
		{
			await foreach (int _ in paged)
			{
			}
		});
		await Assert.ThrowsAsync<JsonException>(() => paged.GetPaginationAsync());
	}

	[Fact] // a failure that is not a JsonException (an item's own constructor) is kept and reported to the next consumer
	public async Task NonJsonFailure_IsKeptAndReportedToALaterEnumeration()
	{
		IAsyncPagedEnumerable<ThrowingItem?> paged = JsonSerializer.DeserializeAsyncPagedEnumerable(
			new MemoryStream("""{"items":[{}]}"""u8.ToArray()), ThrowingItemJsonContext.Default.ThrowingItem);

		await Assert.ThrowsAsync<FormatException>(async () =>
		{
			await foreach (ThrowingItem? _ in paged)
			{
			}
		});
		await Assert.ThrowsAsync<FormatException>(async () =>
		{
			await foreach (ThrowingItem? _ in paged)
			{
			}
		});
	}

	internal sealed class ThrowingItem
	{
		public ThrowingItem() => throw new FormatException("The item refuses to be built.");
	}

	private sealed record Row(DateTimeOffset At, DateTime When, TimeOnly Time, Guid Uid = default);
}

/// <summary>A provider's own operator that does not keep every row, like a Dynamic LINQ filter.</summary>
internal static class UnknownQueryOperators
{
	public static IQueryable<T> EveryOtherRow<T>(this IQueryable<T> source) =>
		source.Provider.CreateQuery<T>(Expression.Call(null, ((Func<IQueryable<T>, IQueryable<T>>)EveryOtherRow<T>).Method, source.Expression));

	public static IEnumerable<T> EveryOtherRow<T>(this IEnumerable<T> source) => source.Where((_, index) => index % 2 == 0);
}

[JsonSerializable(typeof(PagedEdgeCaseTests.ThrowingItem))]
internal sealed partial class ThrowingItemJsonContext : JsonSerializerContext
{
}
