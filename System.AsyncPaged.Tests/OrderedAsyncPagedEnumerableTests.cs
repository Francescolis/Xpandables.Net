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
