
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Covers the operators added so that a paged sequence never silently degrades to
/// <see cref="IAsyncEnumerable{T}"/> when a BCL LINQ name is used.
/// </summary>
public sealed class BclParityExtensionsTests
{
    private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    #region Shadowing

    [Fact]
    public async Task CommonOperators_StayPaged()
    {
        // The point of the whole exercise: these all bind to the paged overloads, so the
        // assignment to IAsyncPagedEnumerable compiles and pagination survives the chain.
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 6).ToAsyncPagedEnumerable();

        IAsyncPagedEnumerable<string> chained = source
            .Where(x => x % 2 == 0)
            .Select(x => x * 10)
            .Distinct()
            .Take(2)
            .Select(x => x.ToString());

        Assert.Equal(["20", "40"], await chained.ToListAsync());
        Assert.Equal(6, (await chained.GetPaginationAsync()).TotalCount);
    }

    #endregion

    #region ExceptBy / IntersectBy / UnionBy

    [Fact]
    public async Task ExceptBy_RemovesMatchingKeys()
    {
        IAsyncPagedEnumerable<string> source = Paged("apple", "banana", "cherry");
        IAsyncEnumerable<int> excludedLengths = new[] { 6 }.ToAsyncEnumerable();

        List<string> items = await source.ExceptBy(excludedLengths, x => x.Length).ToListAsync();

        Assert.Equal(["apple"], items);
    }

    [Fact]
    public async Task ExceptBy_WithAsyncKeySelector_RemovesMatchingKeys()
    {
        IAsyncPagedEnumerable<string> source = Paged("apple", "banana");
        IAsyncEnumerable<int> excludedLengths = new[] { 5 }.ToAsyncEnumerable();

        List<string> items = await source
            .ExceptBy(excludedLengths, (string x, CancellationToken _) => ValueTask.FromResult(x.Length))
            .ToListAsync();

        Assert.Equal(["banana"], items);
    }

    [Fact]
    public async Task IntersectBy_KeepsMatchingKeys()
    {
        IAsyncPagedEnumerable<string> source = Paged("apple", "banana", "grape");
        IAsyncEnumerable<int> keptLengths = new[] { 5 }.ToAsyncEnumerable();

        List<string> items = await source.IntersectBy(keptLengths, x => x.Length).ToListAsync();

        // "grape" shares its key with "apple", so it is dropped as a duplicate key.
        Assert.Equal(["apple"], items);
    }

    [Fact]
    public async Task UnionBy_DeduplicatesAcrossBothSequences()
    {
        IAsyncPagedEnumerable<string> source = Paged("apple", "banana");
        IAsyncEnumerable<string> other = new[] { "grape", "kiwi" }.ToAsyncEnumerable();

        List<string> items = await source.UnionBy(other, x => x.Length).ToListAsync();

        Assert.Equal(["apple", "banana", "kiwi"], items);
    }

    [Fact]
    public async Task KeyedSetOperators_PreservePagination()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncEnumerable<int> other = AsyncEnumerable.Empty<int>();

        Pagination pagination = await source.ExceptBy(other, x => x).GetPaginationAsync();

        Assert.Equal(5, pagination.TotalCount);
    }

    #endregion

    #region LeftJoin / RightJoin

    [Fact]
    public async Task LeftJoin_YieldsDefaultForUnmatchedSourceElements()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);
        IAsyncEnumerable<string> inner = new[] { "one", "two" }.ToAsyncEnumerable();

        List<string> items = await source
            .LeftJoin(inner, x => x, s => s.Length == 3 ? (s == "one" ? 1 : 2) : 0, (x, s) => $"{x}:{s ?? "-"}")
            .ToListAsync();

        Assert.Equal(["1:one", "2:two", "3:-"], items);
    }

    [Fact]
    public async Task RightJoin_YieldsDefaultForUnmatchedInnerElements()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);
        IAsyncEnumerable<int> inner = new[] { 1, 2, 3 }.ToAsyncEnumerable();

        List<string> items = await source
            .RightJoin(inner, x => x, y => y, (x, y) => $"{(x == 0 ? "-" : x.ToString())}:{y}")
            .ToListAsync();

        Assert.Equal(["1:1", "2:2", "-:3"], items);
    }

    [Fact]
    public async Task LeftJoin_WithAsyncSelectors_Works()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);
        IAsyncEnumerable<int> inner = new[] { 2 }.ToAsyncEnumerable();

        List<string> items = await source
            .LeftJoin(
                inner,
                (int x, CancellationToken _) => ValueTask.FromResult(x),
                (int y, CancellationToken _) => ValueTask.FromResult(y),
                (int x, int y, CancellationToken _) => ValueTask.FromResult($"{x}:{y}"))
            .ToListAsync();

        Assert.Equal(["1:0", "2:2"], items);
    }

    #endregion

    #region CountBy / AggregateBy

    [Fact]
    public async Task CountBy_CountsPerKey()
    {
        IAsyncPagedEnumerable<string> source = Paged("aa", "bb", "c");

        Dictionary<int, int> counts = (await source.CountBy(x => x.Length).ToListAsync())
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.Equal(2, counts[2]);
        Assert.Equal(1, counts[1]);
    }

    [Fact]
    public async Task AggregateBy_AccumulatesPerKey()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3, 4);

        Dictionary<string, int> sums = (await source
            .AggregateBy(x => x % 2 == 0 ? "even" : "odd", 0, (acc, x) => acc + x)
            .ToListAsync())
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.Equal(6, sums["even"]);
        Assert.Equal(4, sums["odd"]);
    }

    [Fact]
    public async Task AggregateBy_WithSeedSelector_UsesPerKeySeed()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);

        Dictionary<int, int> results = (await source
            .AggregateBy(x => x, key => key * 100, (acc, x) => acc + x)
            .ToListAsync())
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        Assert.Equal(101, results[1]);
        Assert.Equal(202, results[2]);
    }

    #endregion

    #region Index / Shuffle / Take(Range)

    [Fact]
    public async Task Index_PairsElementsWithPosition()
    {
        IAsyncPagedEnumerable<string> source = Paged("a", "b");

        List<(int Index, string Item)> items = await source.Index().ToListAsync();

        Assert.Equal([(0, "a"), (1, "b")], items);
    }

    [Fact]
    public async Task Shuffle_PreservesAllElements()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 20).ToAsyncPagedEnumerable();

        List<int> items = await source.Shuffle().ToListAsync();

        Assert.Equal(Enumerable.Range(0, 20), items.Order());
    }

    [Fact]
    public async Task TakeRange_FromStart_Streams()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();

        Assert.Equal([2, 3, 4], await source.Take(2..5).ToListAsync());
    }

    [Fact]
    public async Task TakeRange_FromEnd_Buffers()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();

        Assert.Equal([3, 4], await source.Take(^2..).ToListAsync());
        Assert.Equal([0, 1, 2], await source.Take(..^2).ToListAsync());
    }

    [Fact]
    public async Task TakeRange_OutOfBounds_IsClamped()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();

        Assert.Equal([0, 1, 2], await source.Take(0..10).ToListAsync());
        Assert.Empty(await source.Take(^10..0).ToListAsync());
    }

    #endregion

    #region Indexed asynchronous predicates and projections

    [Fact]
    public async Task Where_WithIndexedAsyncPredicate_Filters()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();

        List<int> items = await source
            .Where((int _, int i, CancellationToken _) => ValueTask.FromResult(i % 2 == 0))
            .ToListAsync();

        Assert.Equal([0, 2, 4], items);
    }

    [Fact]
    public async Task TakeWhile_And_SkipWhile_WithIndexedAsyncPredicate()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();

        Assert.Equal(
            [0, 1],
            await source.TakeWhile((int _, int i, CancellationToken _) => ValueTask.FromResult(i < 2)).ToListAsync());

        Assert.Equal(
            [2, 3, 4],
            await source.SkipWhile((int _, int i, CancellationToken _) => ValueTask.FromResult(i < 2)).ToListAsync());
    }

    [Fact]
    public async Task SelectMany_WithIndexedSelector_Flattens()
    {
        IAsyncPagedEnumerable<string> source = Paged("ab", "c");

        List<string> items = await source
            .SelectMany((string s, int i) => s.Select(ch => $"{i}{ch}"))
            .ToListAsync();

        Assert.Equal(["0a", "0b", "1c"], items);
    }

    [Fact]
    public async Task SelectMany_WithAsyncCollectionSelector_Flattens()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);

        List<int> items = await source
            .SelectMany((int x, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>([x, x * 10]))
            .ToListAsync();

        Assert.Equal([1, 10, 2, 20], items);
    }

    #endregion

    #region GroupBy / Join parity

    [Fact]
    public async Task GroupBy_WithElementAndResultSelectors_Projects()
    {
        IAsyncPagedEnumerable<string> source = Paged("aa", "ab", "b");

        List<string> items = await source
            .GroupBy(s => s[0], s => s.Length, (key, lengths) => $"{key}:{lengths.Sum()}")
            .ToListAsync();

        Assert.Equal(["a:4", "b:1"], items);
    }

    [Fact]
    public async Task GroupBy_WithAsyncKeySelector_Groups()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3, 4);

        List<string> items = await source
            .GroupBy((int x, CancellationToken _) => ValueTask.FromResult(x % 2))
            .Select(g => $"{g.Key}:{g.Count()}")
            .ToListAsync();

        Assert.Equal(["1:2", "0:2"], items);
    }

    [Fact]
    public async Task Join_WithAsyncSelectors_Correlates()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);
        IAsyncEnumerable<int> inner = new[] { 2, 3, 4 }.ToAsyncEnumerable();

        List<string> items = await source
            .Join(
                inner,
                (int x, CancellationToken _) => ValueTask.FromResult(x),
                (int y, CancellationToken _) => ValueTask.FromResult(y),
                (int x, int y, CancellationToken _) => ValueTask.FromResult($"{x}-{y}"))
            .ToListAsync();

        Assert.Equal(["2-2", "3-3"], items);
    }

    [Fact]
    public async Task GroupJoin_WithAsyncSelectors_Correlates()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);
        IAsyncEnumerable<int> inner = new[] { 2, 2 }.ToAsyncEnumerable();

        List<string> items = await source
            .GroupJoin(
                inner,
                (int x, CancellationToken _) => ValueTask.FromResult(x),
                (int y, CancellationToken _) => ValueTask.FromResult(y),
                (int x, IEnumerable<int> matches, CancellationToken _) => ValueTask.FromResult($"{x}:{matches.Count()}"))
            .ToListAsync();

        Assert.Equal(["1:0", "2:2"], items);
    }

    #endregion

    #region Zip / DistinctBy parity

    [Fact]
    public async Task Zip_WithThreeSequences_ProducesTriples()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        List<(int First, string Second, bool Third)> items = await source
            .Zip(new[] { "a", "b" }.ToAsyncEnumerable(), new[] { true, false }.ToAsyncEnumerable())
            .ToListAsync();

        Assert.Equal([(1, "a", true), (2, "b", false)], items);
    }

    [Fact]
    public async Task Zip_WithAsyncResultSelector_Merges()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);

        List<string> items = await source
            .Zip(
                new[] { "a", "b" }.ToAsyncEnumerable(),
                (int x, string s, CancellationToken _) => ValueTask.FromResult($"{x}{s}"))
            .ToListAsync();

        Assert.Equal(["1a", "2b"], items);
    }

    [Fact]
    public async Task DistinctBy_WithAsyncKeySelector_Deduplicates()
    {
        IAsyncPagedEnumerable<string> source = Paged("apple", "grape", "kiwi");

        List<string> items = await source
            .DistinctBy((string s, CancellationToken _) => ValueTask.FromResult(s.Length))
            .ToListAsync();

        Assert.Equal(["apple", "kiwi"], items);
    }

    #endregion

    #region Cast / OfType

    [Fact]
    public async Task Cast_ConvertsElements()
    {
        IAsyncPagedEnumerable<object?> source = Paged<object?>(1, 2, 3);

        Assert.Equal([1, 2, 3], await source.Cast<int>().ToListAsync());
    }

    [Fact]
    public async Task OfType_FiltersByType()
    {
        IAsyncPagedEnumerable<object?> source = Paged<object?>(1, "a", 2);

        Assert.Equal([1, 2], await source.OfType<int>().ToListAsync());
    }

    #endregion
}
