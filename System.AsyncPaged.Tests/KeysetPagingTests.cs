using System.Globalization;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Keyset paging (spec D1): the cursor filters after the applied position, orders by the key then the tie-breaker, reads
/// one row more than the page to prove a next page, and its token is the cursor of the last row yielded. Each test runs
/// in memory (the selector delegates) and through a provider that is not in memory (the expressions).
/// </summary>
public sealed class KeysetPagingTests
{
	internal enum Tier
	{
		Low = 0,
		Mid = 1,
		High = 2
	}

	internal sealed record Row(int Id, int Group, string Name, Tier Tier, Guid Uid);

	// 1 000 rows stored out of order: Id unique (a permutation of 1..1000), Group repeated (seven values), Name repeated,
	// Tier repeated (three values), Uid unique.
	private static readonly Row[] s_rows =
		[.. Enumerable.Range(1, 1000).Select(i => new Row(
			(i * 7919 % 1000) + 1,
			i % 7,
			string.Create(CultureInfo.InvariantCulture, $"n{i % 13:D2}"),
			(Tier)(i % 3),
			new Guid((i * 7919 % 1000) + 1, (short)(i % 5), 0, 0, 0, 0, 0, 0, 0, 0, 0)))];

	public static TheoryData<bool> InMemory => [true, false];

	public static TheoryData<bool, CursorDirection, int> InclusiveReads => new()
	{
		{ true, CursorDirection.Forward, 1 },
		{ true, CursorDirection.Forward, 64 },
		{ true, CursorDirection.Backward, 1 },
		{ true, CursorDirection.Backward, 64 },
		{ false, CursorDirection.Forward, 1 },
		{ false, CursorDirection.Forward, 64 },
		{ false, CursorDirection.Backward, 1 },
		{ false, CursorDirection.Backward, 64 },
	};

	private static CursorOptions<Row> ByGroupThenId(CursorDirection direction = CursorDirection.Forward) =>
		CursorOptions.For<Row>().WithKey(r => r.Group, r => r.Group).ThenBy(r => r.Id, r => r.Id).WithDirection(direction).Build();

	private static IQueryable<Row> Query(bool inMemory) =>
		inMemory ? s_rows.AsQueryable() : new ForeignQueryable<Row>(s_rows.AsQueryable());

	// The foreign provider is not counted synchronously: its pages skip the total.
	private static PaginationOptions Options(bool inMemory, ICursorTokenProtector? protector = null) =>
		new() { SkipTotal = !inMemory, Protector = protector };

	private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

	private static async Task<(List<Row> Rows, int Pages)> ReadAllPagesAsync(bool inMemory, CursorOptions<Row> cursor, int pageSize)
	{
		List<Row> rows = [];
		int pages = 0;
		ContinuationToken? applied = null;
		do
		{
			IAsyncPagedEnumerable<Row> page = Query(inMemory).Take(pageSize)
				.ToAsyncPagedEnumerable(cursor.WithAppliedToken(applied), Options(inMemory));
			rows.AddRange(await page.ToListAsync());
			applied = cursor.ParseToken((await page.GetPaginationAsync()).ContinuationToken);
			pages++;
			Assert.True(pages <= s_rows.Length, "the pages never end");
		}
		while (applied is not null);

		return (rows, pages);
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task Forward_EveryRowOnce_InKeyOrder_WithDuplicateKeys(bool inMemory)
	{
		(List<Row> rows, int pages) = await ReadAllPagesAsync(inMemory, ByGroupThenId(), pageSize: 64);

		Assert.Equal(s_rows.OrderBy(r => r.Group).ThenBy(r => r.Id).Select(r => r.Id), rows.Select(r => r.Id));
		Assert.Equal(16, pages);
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task Backward_EveryRowOnce_InReverseKeyOrder(bool inMemory)
	{
		(List<Row> rows, _) = await ReadAllPagesAsync(inMemory, ByGroupThenId(CursorDirection.Backward), pageSize: 64);

		Assert.Equal(s_rows.OrderByDescending(r => r.Group).ThenByDescending(r => r.Id).Select(r => r.Id), rows.Select(r => r.Id));
	}

	[Theory] // the look-ahead row: a full last page has no token, no empty page follows
	[MemberData(nameof(InMemory))]
	public async Task FullLastPage_HasNoContinuationToken(bool inMemory)
	{
		(List<Row> rows, int pages) = await ReadAllPagesAsync(inMemory, ByGroupThenId(), pageSize: 100);

		Assert.Equal((1000, 10), (rows.Count, pages));
	}

	[Fact] // the next page starts after the last row of this one, not at the applied cursor
	public async Task TheTokenIsTheLastRowOfThePage_NotTheAppliedCursor()
	{
		CursorOptions<Row> cursor = ByGroupThenId();
		IAsyncPagedEnumerable<Row> first = s_rows.AsQueryable().Take(10).ToAsyncPagedEnumerable(cursorOptions: cursor);
		List<Row> firstRows = await first.ToListAsync();

		ContinuationToken token = cursor.ParseToken((await first.GetPaginationAsync()).ContinuationToken)!.Value;
		List<Row> secondRows = await s_rows.AsQueryable().Take(10).ToAsyncPagedEnumerable(cursorOptions: cursor.WithAppliedToken(token)).ToListAsync();

		Assert.Equal((Invariant(firstRows[^1].Group), Invariant(firstRows[^1].Id)), (token.Key, token.TieBreaker));
		Assert.Empty(secondRows.Intersect(firstRows));
		Assert.Equal(s_rows.OrderBy(r => r.Group).ThenBy(r => r.Id).Skip(10).Take(10), secondRows);
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task Inclusive_StartsAtTheAppliedRow(bool inMemory)
	{
		CursorOptions<Row> cursor = CursorOptions.For<Row>().WithKey(r => r.Group, r => r.Group).ThenBy(r => r.Id, r => r.Id).Inclusive().Build();
		Row third = s_rows.OrderBy(r => r.Group).ThenBy(r => r.Id).ElementAt(2);
		ContinuationToken at = ContinuationToken.ForCursor(Invariant(third.Group), Invariant(third.Id));

		List<Row> page = await Query(inMemory).Take(2).ToAsyncPagedEnumerable(cursor.WithAppliedToken(at), Options(inMemory)).ToListAsync();

		Assert.Equal(third, page[0]);
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task UniqueKey_PagesWithoutATieBreaker(bool inMemory)
	{
		CursorOptions<Row> cursor = CursorOptions.For<Row>().WithKey(r => r.Id, r => r.Id).Unique().Build();

		(List<Row> rows, _) = await ReadAllPagesAsync(inMemory, cursor, pageSize: 300);

		Assert.Equal(Enumerable.Range(1, 1000), rows.Select(r => r.Id));
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task StringKey_PagesInOrder(bool inMemory)
	{
		CursorOptions<Row> cursor = CursorOptions.For<Row>().WithKey(r => r.Name, r => r.Name).ThenBy(r => r.Id, r => r.Id).Build();

		(List<Row> rows, _) = await ReadAllPagesAsync(inMemory, cursor, pageSize: 70);

		Assert.Equal(s_rows.OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.Id).Select(r => r.Id), rows.Select(r => r.Id));
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task SignedPages_CarrySignedTokens(bool inMemory)
	{
		var protector = new HmacCursorTokenProtector(new byte[32]);
		CursorOptions<Row> cursor = ByGroupThenId();

		string token = (await Query(inMemory).Take(10).ToAsyncPagedEnumerable(cursor, Options(inMemory, protector)).GetPaginationAsync()).ContinuationToken!;

		Assert.NotNull(cursor.ParseToken(token, protector));
		Assert.Throws<CursorTokenException>(() => cursor.ParseToken(token));
	}

	[Fact]
	public async Task Total_IsTheCountOfTheQueryWithoutItsPageAndCursor()
	{
		CursorOptions<Row> cursor = ByGroupThenId().WithAppliedToken(ContinuationToken.ForCursor("1", "500"));

		Pagination pagination = await s_rows.AsQueryable().Where(r => r.Group < 3).Take(10).ToAsyncPagedEnumerable(cursorOptions: cursor).GetPaginationAsync();

		Assert.Equal((10, 0, (int?)s_rows.Count(r => r.Group < 3)), (pagination.PageSize, pagination.CurrentPage, pagination.TotalCount));
	}

	[Fact] // the provider that is not in memory receives the page as one query: filter, order, Take(n + 1)
	public async Task ForeignProvider_ReadsOnePageQuery()
	{
		var foreign = new ForeignQueryable<Row>(s_rows.AsQueryable());

		IAsyncPagedEnumerable<Row> page = foreign.Take(5)
			.ToAsyncPagedEnumerable(ByGroupThenId().WithAppliedToken(ContinuationToken.ForCursor("0", "1")), new PaginationOptions { SkipTotal = true });

		Assert.Equal(5, (await page.ToListAsync()).Count);
		Assert.Equal(0, foreign.ForeignProvider.Executions);
		string query = foreign.ForeignProvider.LastExpression!.ToString();
		Assert.Contains(".Where(row => ", query, StringComparison.Ordinal);
		Assert.EndsWith(".OrderBy(r => r.Group).ThenBy(r => r.Id).Take(6)", query, StringComparison.Ordinal);
	}

	[Fact]
	public void KeyWithoutTieBreaker_NotDeclaredUnique_IsRefused() =>
		Assert.Contains(
			"ThenBy",
			Assert.Throws<InvalidOperationException>(() => CursorOptions.For<Row>().WithKey(r => r.Group, r => r.Group).Build()).Message,
			StringComparison.Ordinal);

	[Fact]
	public void QueryWithSkipOrWithoutTake_IsRefusedAtCreation()
	{
		CursorOptions<Row> cursor = ByGroupThenId();

		Assert.Throws<InvalidOperationException>(() => s_rows.AsQueryable().Skip(5).Take(5).ToAsyncPagedEnumerable(cursorOptions: cursor));
		Assert.Throws<InvalidOperationException>(() => s_rows.AsQueryable().Skip(5).Select(r => r).Take(5).ToAsyncPagedEnumerable(cursorOptions: cursor));
		Assert.Throws<InvalidOperationException>(() => s_rows.AsQueryable().ToAsyncPagedEnumerable(cursorOptions: cursor));
	}

	[Fact]
	public void ParseToken_RejectsAnotherCursorsToken()
	{
		CursorOptions<Row> cursor = ByGroupThenId();

		Assert.Throws<CursorTokenException>(() => cursor.ParseToken(ContinuationToken.ForOffset(10).Format()));
		Assert.Throws<CursorTokenException>(() => cursor.ParseToken(ContinuationToken.ForCursor("1").Format()));      // no tie-breaker
		Assert.Throws<CursorTokenException>(() => cursor.ParseToken(ContinuationToken.ForCursor("x", "1").Format())); // not an int key
		Assert.Throws<CursorTokenException>(() => cursor.WithAppliedToken(ContinuationToken.ForOffset(10)));
		Assert.Null(cursor.ParseToken(null));
		Assert.Null(cursor.ParseToken(string.Empty));
	}

	[Theory] // an inclusive page starts at its applied row: its token is the first row it did not yield
	[MemberData(nameof(InclusiveReads))]
	public async Task Inclusive_EveryRowOnce_InKeyOrder(bool inMemory, CursorDirection direction, int pageSize)
	{
		CursorOptions<Row> cursor = CursorOptions.For<Row>()
			.WithKey(r => r.Group, r => r.Group).ThenBy(r => r.Id, r => r.Id).WithDirection(direction).Inclusive().Build();

		(List<Row> rows, _) = await ReadAllPagesAsync(inMemory, cursor, pageSize);

		IEnumerable<Row> expected = direction == CursorDirection.Forward
			? s_rows.OrderBy(r => r.Group).ThenBy(r => r.Id)
			: s_rows.OrderByDescending(r => r.Group).ThenByDescending(r => r.Id);
		Assert.Equal(expected.Select(r => r.Id), rows.Select(r => r.Id));
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task EnumKey_WithATieBreaker_PagesInOrder(bool inMemory)
	{
		CursorOptions<Row> cursor = CursorOptions.For<Row>().WithKey(r => r.Tier, r => r.Tier).ThenBy(r => r.Id, r => r.Id).Build();

		(List<Row> rows, _) = await ReadAllPagesAsync(inMemory, cursor, pageSize: 90);

		Assert.Equal(s_rows.OrderBy(r => r.Tier).ThenBy(r => r.Id).Select(r => r.Id), rows.Select(r => r.Id));
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task GuidKey_PagesInOrder(bool inMemory)
	{
		CursorOptions<Row> cursor = CursorOptions.Create<Row, Guid>(r => r.Uid, r => r.Uid);

		(List<Row> rows, _) = await ReadAllPagesAsync(inMemory, cursor, pageSize: 128);

		Assert.Equal(s_rows.OrderBy(r => r.Uid).Select(r => r.Id), rows.Select(r => r.Id));
	}

	[Theory]
	[MemberData(nameof(InMemory))]
	public async Task BackwardInclusive_StartsAtTheAppliedRow(bool inMemory)
	{
		CursorOptions<Row> cursor = CursorOptions.For<Row>()
			.WithKey(r => r.Group, r => r.Group).ThenBy(r => r.Id, r => r.Id).Backward().Inclusive().Build();
		Row[] ordered = [.. s_rows.OrderByDescending(r => r.Group).ThenByDescending(r => r.Id)];
		ContinuationToken at = ContinuationToken.ForCursor(Invariant(ordered[2].Group), Invariant(ordered[2].Id));

		List<Row> page = await Query(inMemory).Take(3).ToAsyncPagedEnumerable(cursor.WithAppliedToken(at), Options(inMemory)).ToListAsync();

		Assert.Equal(ordered[2..5], page);
	}

	[Fact]
	public void NullableOrUnorderedKeys_AreRefused()
	{
		Assert.Throws<NotSupportedException>(() => CursorOptions.For<Row>().WithKey(r => (int?)r.Id, r => r.Id).Unique().Build());
		Assert.Throws<NotSupportedException>(() => CursorOptions.For<Row>().WithKey(r => r.Id > 0, r => r.Id > 0).Unique().Build());
	}
}
