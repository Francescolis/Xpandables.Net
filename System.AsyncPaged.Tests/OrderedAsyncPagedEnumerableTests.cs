/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the ordered paged type rebased on the BCL <see cref="IOrderedAsyncEnumerable{TElement}"/> (B6–B11): keys
/// are computed once per element, subordinate keys for every element, comparer calls match the BCL, and the
/// ordered chain keeps its root source (pagination, disposal) and its strategy.
/// </summary>
public sealed class OrderedAsyncPagedEnumerableTests
{
    private static readonly int[] Items = [5, 3, 9, 1, 7, 4];

    // Past the 16-element threshold where Array.Sort switches from insertion sort to introsort.
    private static readonly int[] ManyItems = [.. Enumerable.Range(0, 40).Select(i => i * 37 % 41)];

    private static IAsyncPagedEnumerable<int> Paged(params int[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    [Fact]
    public async Task Aligned_Order_ComparerCallsMatchTheBcl()
    {
        var paged = new CountingComparer();
        var bcl = new CountingComparer();

        List<int> actual = await Paged(ManyItems).Order(paged).ToListAsync();
        List<int> expected = await AsyncEnumerable.Order(ManyItems.ToAsyncEnumerable(), bcl).ToListAsync();

        Assert.Equal(expected, actual);
        Assert.Equal(bcl.Calls, paged.Calls);
    }

    [Fact]
    public async Task Aligned_OrderDescending_ComparerCallsMatchTheBcl()
    {
        var paged = new CountingComparer();
        var bcl = new CountingComparer();

        List<int> actual = await Paged(ManyItems).OrderDescending(paged).ToListAsync();
        List<int> expected = await AsyncEnumerable.OrderDescending(ManyItems.ToAsyncEnumerable(), bcl).ToListAsync();

        Assert.Equal(expected, actual);
        Assert.Equal(bcl.Calls, paged.Calls);
    }

    [Fact]
    public async Task Aligned_OrderBy_KeySelectorCalledOncePerElement()
    {
        int calls = 0;

        List<int> items = await Paged(Items).OrderBy(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([1, 3, 4, 5, 7, 9], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public async Task Aligned_OrderByDescending_KeySelectorCalledOncePerElement()
    {
        int calls = 0;

        List<int> items = await Paged(Items).OrderByDescending(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([9, 7, 5, 4, 3, 1], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public async Task Aligned_ThenBy_KeyEvaluatedForEveryElement()
    {
        int calls = 0;

        // The primary keys are all distinct: no tie ever needs the secondary key, yet the BCL computes it.
        List<int> items = await Paged(Items).OrderBy(x => x).ThenBy(x => { calls++; return -x; }).ToListAsync();

        Assert.Equal([1, 3, 4, 5, 7, 9], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public async Task Aligned_ThenByDescending_KeyEvaluatedForEveryElement()
    {
        int calls = 0;

        List<int> items = await Paged(Items).OrderBy(x => x).ThenByDescending(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([1, 3, 4, 5, 7, 9], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public void OrderBy_ReturnsASequenceThatIsAlsoABclOrderedSequence()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = Paged(Items).OrderBy(x => x);

        Assert.IsAssignableFrom<IOrderedAsyncEnumerable<int>>(ordered);
    }

    [Fact]
    public async Task OrderedChain_Disposal_DisposesTheRootSourceOnce()
    {
        var source = new TrackingPagedSource<int>([2, 1]);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy(x => x).ThenByDescending(x => x);
        Assert.Equal([1, 2], await ordered.ToListAsync());

        await ordered.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task OrderedChain_ForwardsTheRootPagination()
    {
        var source = new TrackingPagedSource<int>([2, 1, 3]);

        Pagination pagination = await source.OrderBy(x => x).ThenBy(x => x).GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
    }

    [Fact]
    public async Task OrderedChain_StrategyIsKeptThroughThenBy()
    {
        var ordered = (IOrderedAsyncPagedEnumerable<int>)Paged(Items).OrderBy(x => x)
            .WithStrategy(PaginationStrategy.ItemAware);

        await using IAsyncPagedEnumerator<int> enumerator = ordered.ThenBy(x => x).GetAsyncEnumerator();

        Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
    }

    [Fact]
    public async Task ThenBy_AsyncKey_RefinesThePrimaryKeyAndStaysPaged()
    {
        var source = new TrackingPagedSource<(string Last, string First)>(
            [("B", "c"), ("A", "b"), ("B", "a"), ("A", "a")]);

        IOrderedAsyncPagedEnumerable<(string Last, string First)> ordered = source
            .OrderBy(p => p.Last, StringComparer.Ordinal)
            .ThenBy((p, ct) => ValueTask.FromResult(p.First), StringComparer.Ordinal);

        Assert.Equal([("A", "a"), ("A", "b"), ("B", "a"), ("B", "c")], await ordered.ToListAsync());
        Assert.Equal(4, (await ordered.GetPaginationAsync()).TotalCount);
    }

    [Fact]
    public async Task ThenByDescending_AsyncKey_RefinesThePrimaryKey()
    {
        var source = new TrackingPagedSource<(string Last, string First)>(
            [("B", "c"), ("A", "b"), ("B", "a"), ("A", "a")]);

        IOrderedAsyncPagedEnumerable<(string Last, string First)> ordered = source
            .OrderBy(p => p.Last, StringComparer.Ordinal)
            .ThenByDescending((p, ct) => ValueTask.FromResult(p.First), StringComparer.Ordinal);

        Assert.Equal([("A", "b"), ("A", "a"), ("B", "c"), ("B", "a")], await ordered.ToListAsync());
    }

    [Fact]
    public async Task ThenBy_MixedSyncAndAsyncKeys_StayStable()
    {
        (int Group, int Rank, string Name)[] items =
            [(2, 1, "d"), (1, 2, "b"), (1, 1, "a2"), (2, 1, "c"), (1, 1, "a1")];

        List<string> names = await new TrackingPagedSource<(int Group, int Rank, string Name)>(items)
            .OrderBy(x => x.Group)
            .ThenBy((x, ct) => ValueTask.FromResult(x.Rank))
            .ThenByDescending(x => x.Rank)
            .Select(x => x.Name)
            .ToListAsync();

        // Equal (Group, Rank) pairs keep their source order: "a2" before "a1", "d" before "c".
        Assert.Equal(["a2", "a1", "b", "d", "c"], names);
    }

    [Fact]
    public async Task ThenBy_AsyncKey_KeepsTheStrategy()
    {
        var ordered = (IOrderedAsyncPagedEnumerable<int>)Paged(Items).OrderBy(x => x)
            .WithStrategy(PaginationStrategy.ItemAware);

        await using IAsyncPagedEnumerator<int> enumerator = ordered
            .ThenBy((x, ct) => ValueTask.FromResult(x))
            .GetAsyncEnumerator();

        Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
    }

    [Fact]
    public async Task ThenBy_AsyncKey_ReceivesTheEnumerationToken()
    {
        using var cts = new CancellationTokenSource();
        var seen = new List<CancellationToken>();

        await foreach (int _ in Paged(Items).OrderBy(x => x)
            .ThenBy((x, ct) => { seen.Add(ct); return ValueTask.FromResult(x); })
            .WithCancellation(cts.Token))
        {
        }

        Assert.Equal(Items.Length, seen.Count);
        Assert.All(seen, ct => Assert.Equal(cts.Token, ct));
    }

    [Fact]
    public async Task ThenBy_AsyncKey_DisposalReachesTheRootSource()
    {
        var source = new TrackingPagedSource<int>([2, 1]);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy(x => x).ThenBy((x, ct) => ValueTask.FromResult(-x));
        await ordered.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public void ThenBy_AsyncKey_NullKeySelector_ThrowsArgumentNull()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = Paged(Items).OrderBy(x => x);
        Func<int, CancellationToken, ValueTask<int>> keySelector = null!;

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => ordered.ThenBy(keySelector));

        Assert.Equal("keySelector", exception.ParamName);
    }

    [Fact]
    public void ThenBy_AsyncKey_ThirdPartyOrderedSequence_ThrowsNotSupported()
    {
        IOrderedAsyncPagedEnumerable<int> thirdParty = new ThirdPartyOrdered();

        Assert.Throws<NotSupportedException>(() => thirdParty.ThenBy((x, ct) => ValueTask.FromResult(x)));
        Assert.Throws<NotSupportedException>(() => thirdParty.ThenByDescending((x, ct) => ValueTask.FromResult(x)));
    }

    [Fact]
    public async Task OrderBy_AsyncKey_ReturnsAnOrderedPagedSequence()
    {
        var source = new TrackingPagedSource<int>(Items);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy((x, ct) => ValueTask.FromResult(x));

        Assert.Equal([1, 3, 4, 5, 7, 9], await ordered.ToListAsync());
        Assert.Equal(Items.Length, (await ordered.GetPaginationAsync()).TotalCount);
    }

    [Fact]
    public async Task OrderByDescending_AsyncKey_ReturnsAnOrderedPagedSequence()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = Paged(Items).OrderByDescending((x, ct) => ValueTask.FromResult(x));

        Assert.Equal([9, 7, 5, 4, 3, 1], await ordered.ToListAsync());
    }

    [Fact]
    public async Task OrderBy_AsyncKey_ThenByAsyncAndSync_KeepsPaginationAndOrdering()
    {
        (int Group, int Rank, string Name)[] items =
            [(2, 1, "d"), (1, 2, "b"), (1, 1, "a2"), (2, 1, "c"), (1, 1, "a1")];
        var source = new TrackingPagedSource<(int Group, int Rank, string Name)>(items);

        IOrderedAsyncPagedEnumerable<(int Group, int Rank, string Name)> ordered = source
            .OrderBy((x, ct) => ValueTask.FromResult(x.Group))
            .ThenBy((x, ct) => ValueTask.FromResult(x.Rank))
            .ThenByDescending(x => x.Name, StringComparer.Ordinal);

        Assert.Equal(["a2", "a1", "b", "d", "c"], await ordered.Select(x => x.Name).ToListAsync());
        Assert.Equal(items.Length, (await ordered.GetPaginationAsync()).TotalCount);

        await ordered.DisposeAsync();
        Assert.Equal(1, source.DisposeCount);
    }

    /// <summary>An implementation of the public ordered interface that is not a BCL ordered sequence.</summary>
    private sealed class ThirdPartyOrdered : IOrderedAsyncPagedEnumerable<int>
    {
        public IOrderedAsyncPagedEnumerable<int> CreateOrderedEnumerable<TKey>(
            Func<int, TKey> keySelector,
            IComparer<TKey>? comparer,
            bool descending) => this;

        public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            AsyncPagedEnumerator.Empty<int>();

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Pagination.Empty);

        public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => this;

        public ValueTask DisposeAsync() => default;
    }

    private sealed class CountingComparer : IComparer<int>
    {
        public List<(int X, int Y)> Calls { get; } = [];

        public int Compare(int x, int y)
        {
            Calls.Add((x, y));
            return x.CompareTo(y);
        }
    }
}
