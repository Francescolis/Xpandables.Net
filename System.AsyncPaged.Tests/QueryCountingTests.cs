using System.Linq.Expressions;
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>Counting an <see cref="IQueryable{T}"/> (spec D4): synchronously only in memory; any other provider counts
/// asynchronously, or skips the total, or is refused when the sequence is created.</summary>
public sealed class QueryCountingTests
{
	private static ForeignQueryable<int> Foreign(int count) => new(Enumerable.Range(1, count).AsQueryable());

	[Fact] // a database query is never counted with a blocking LongCount()
	public void ForeignProvider_WithoutAnAsyncCount_IsRefusedAtCreation()
	{
		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => Foreign(10).Take(3).ToAsyncPagedEnumerable());

		Assert.Contains("SkipTotal", exception.Message, StringComparison.Ordinal);
		Assert.Contains("totalCountAsync", exception.Message, StringComparison.Ordinal);
		Assert.Throws<InvalidOperationException>(() => AsyncPagedEnumerable.Create<int>(Foreign(10)));
	}

	[Fact]
	public async Task ForeignProvider_WithAnAsyncCount_CountsTheQueryWithoutItsPage()
	{
		ForeignQueryable<int> foreign = Foreign(10);

		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			foreign.Skip(3).Take(3),
			(query, _) => new ValueTask<long>(query.LongCount()));
		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal((3, 2, (int?)10), (pagination.PageSize, pagination.CurrentPage, pagination.TotalCount));
		Assert.Equal(1, foreign.ForeignProvider.Executions);
		Assert.Equal([4, 5, 6], await paged.ToListAsync());
	}

	[Theory] // an unknown total reads one look-ahead row: the offset token says a next page exists, so the chain ends
	[InlineData(10, 0, new[] { 1, 2, 3 }, true)]   // more rows than the page
	[InlineData(10, 9, new[] { 10 }, false)]       // a last page with no extra row
	[InlineData(9, 6, new[] { 7, 8, 9 }, false)]   // an exactly-full last page
	[InlineData(10, 12, new int[0], false)]        // an empty page
	public async Task SkipTotal_RunsNoCount_AndOffersTheNextOffsetOnlyWhenARowFollows(int count, int skip, int[] expected, bool next)
	{
		ForeignQueryable<int> foreign = Foreign(count);

		IAsyncPagedEnumerable<int> paged = foreign.Skip(skip).Take(3)
			.ToAsyncPagedEnumerable(null, new PaginationOptions { SkipTotal = true });
		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Null(pagination.TotalCount);
		Assert.Equal(next ? ContinuationToken.ForOffset(skip + 3).Format() : null, pagination.ContinuationToken);
		Assert.Equal(expected, await paged.ToListAsync());
		Assert.Equal((0, 1), (foreign.ForeignProvider.Executions, foreign.ForeignProvider.Enumerations));
	}

	[Fact] // a negative count is an unknown total: it cannot rule the next page out, so the offset token is offered
	public async Task NegativeCount_LeavesTheTotalUnknown_AndOffersTheNextOffset()
	{
		Pagination pagination = await AsyncPagedEnumerable.Create(Foreign(10).Take(3), (_, _) => new ValueTask<long>(-1))
			.GetPaginationAsync();

		Assert.Null(pagination.TotalCount);
		Assert.Equal(ContinuationToken.ForOffset(3).Format(), pagination.ContinuationToken);
	}

	// Skip(source, offset.Value): a count the normalizer cannot read.
	private static IQueryable<int> SkipByProperty(IQueryable<int> source, int offset)
	{
		MethodInfo skip = new Func<IQueryable<int>, int, IQueryable<int>>(Queryable.Skip).Method;
		return source.Provider.CreateQuery<int>(Expression.Call(
			skip, source.Expression, Expression.Property(Expression.Constant(new Offset(offset)), nameof(Offset.Value))));
	}

	private sealed record Offset(int Value);

	[Fact] // the look-ahead read needs the offset: without it the query is enumerated as written, and offers no token
	public async Task SkipTotal_WithASkipThatIsNotAConstant_EnumeratesTheQueryAsWritten()
	{
		ForeignQueryable<int> foreign = Foreign(10);

		IAsyncPagedEnumerable<int> paged = SkipByProperty(foreign, 4).Take(3)
			.ToAsyncPagedEnumerable(null, new PaginationOptions { SkipTotal = true });
		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal([5, 6, 7], await paged.ToListAsync());
		Assert.Equal((3, 0, (string?)null), (pagination.PageSize, pagination.CurrentPage, pagination.ContinuationToken));
		Assert.Equal(0, foreign.ForeignProvider.Executions);
	}

	[Fact] // a counted total larger than the page does not make an unknown offset known
	public async Task Counted_WithASkipThatIsNotAConstant_HasNoToken()
	{
		IAsyncPagedEnumerable<int> paged = SkipByProperty(Enumerable.Range(1, 10).AsQueryable(), 4).Take(3).ToAsyncPagedEnumerable();
		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal([5, 6, 7], await paged.ToListAsync());
		Assert.Equal((3, 0, (int?)10, (string?)null),
			(pagination.PageSize, pagination.CurrentPage, pagination.TotalCount, pagination.ContinuationToken));
	}

	[Fact] // a keyset page refuses a Skip whatever its count
	public void Keyset_WithASkipThatIsNotAConstant_IsRefused() =>
		Assert.Throws<InvalidOperationException>(() => SkipByProperty(Enumerable.Range(1, 10).AsQueryable(), 4).Take(3)
			.ToAsyncPagedEnumerable(cursorOptions: CursorOptions.Create<int, int>(x => x, x => x)));

	[Fact] // SkipTotal wins over a given count delegate
	public async Task SkipTotal_WinsOverTheCountDelegate()
	{
		ForeignQueryable<int> foreign = Foreign(10);

		Pagination pagination = await AsyncPagedEnumerable.Create(
			foreign.Take(3),
			(_, _) => throw new InvalidOperationException(),
			options: new PaginationOptions { SkipTotal = true })
			.GetPaginationAsync();

		Assert.Null(pagination.TotalCount);
		Assert.Equal(0, foreign.ForeignProvider.Executions);
	}

	[Fact]
	public async Task InMemoryProvider_IsCountedSynchronously()
	{
		Pagination pagination = await Enumerable.Range(1, 10).AsQueryable().Take(3).ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Equal(10, pagination.TotalCount);
	}

	[Fact]
	public async Task Protector_SignsTheOffsetToken()
	{
		var protector = new HmacCursorTokenProtector(new byte[32]);

		Pagination pagination = await Enumerable.Range(1, 10).AsQueryable().Take(3)
			.ToAsyncPagedEnumerable(null, new PaginationOptions { Protector = protector })
			.GetPaginationAsync();

		Assert.Equal(3, ContinuationToken.Parse(pagination.ContinuationToken!, protector).Offset);
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(pagination.ContinuationToken!));
	}

	[Fact] // a pagination factory replaces the count: any provider
	public async Task PaginationFactory_NeedsNoCount()
	{
		IAsyncPagedEnumerable<int> paged = Foreign(10).Take(3)
			.ToAsyncPagedEnumerable(_ => ValueTask.FromResult(Pagination.Create(3, 1, totalCount: 99)));

		Assert.Equal(99, (await paged.GetPaginationAsync()).TotalCount);
	}

	[Fact]
	public void Default_CountsAndSignsNothing() =>
		Assert.Equal((false, (ICursorTokenProtector?)null), (PaginationOptions.Default.SkipTotal, PaginationOptions.Default.Protector));
}
