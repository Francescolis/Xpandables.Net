
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

public sealed class OrderingExtensionsTests
{
    private sealed record Person(string Last, string First, int Age);

    private static IAsyncPagedEnumerable<Person> People() =>
        new[]
        {
            new Person("Brown", "Casey", 30),
            new Person("Adams", "Blake", 41),
            new Person("Brown", "Alex", 25),
            new Person("Adams", "Alex", 19),
        }.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    [Fact]
    public async Task OrderBy_SortsAscending()
    {
        IAsyncPagedEnumerable<int> source = new[] { 3, 1, 2 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        List<int> items = await source.OrderBy(x => x).ToListAsync();

        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task OrderByDescending_SortsDescending()
    {
        IAsyncPagedEnumerable<int> source = new[] { 3, 1, 2 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        List<int> items = await source.OrderByDescending(x => x).ToListAsync();

        Assert.Equal([3, 2, 1], items);
    }

    [Fact]
    public async Task Order_And_OrderDescending_UseDefaultComparer()
    {
        IAsyncPagedEnumerable<int> source = new[] { 3, 1, 2 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        Assert.Equal([1, 2, 3], await source.Order().ToListAsync());
        Assert.Equal([3, 2, 1], await source.OrderDescending().ToListAsync());
    }

    [Fact]
    public async Task ThenBy_RefinesThePrimaryKey()
    {
        List<string> names = await People()
            .OrderBy(p => p.Last)
            .ThenBy(p => p.First)
            .Select(p => $"{p.Last},{p.First}")
            .ToListAsync();

        Assert.Equal(["Adams,Alex", "Adams,Blake", "Brown,Alex", "Brown,Casey"], names);
    }

    [Fact]
    public async Task ThenByDescending_RefinesThePrimaryKey()
    {
        List<string> names = await People()
            .OrderBy(p => p.Last)
            .ThenByDescending(p => p.First)
            .Select(p => $"{p.Last},{p.First}")
            .ToListAsync();

        Assert.Equal(["Adams,Blake", "Adams,Alex", "Brown,Casey", "Brown,Alex"], names);
    }

    [Fact]
    public async Task ThenBy_ChainsThreeKeys()
    {
        List<int> ages = await People()
            .OrderBy(p => p.Last)
            .ThenBy(p => p.First)
            .ThenBy(p => p.Age)
            .Select(p => p.Age)
            .ToListAsync();

        Assert.Equal([19, 41, 25, 30], ages);
    }

    [Fact]
    public async Task OrderBy_IsStable_ForEqualKeys()
    {
        // Equal keys must keep source order; an unstable sort would be free to swap them.
        IAsyncPagedEnumerable<Person> source = People();

        List<string> firsts = await source
            .OrderBy(p => p.Last.Length)
            .Select(p => p.First)
            .ToListAsync();

        Assert.Equal(["Casey", "Blake", "Alex", "Alex"], firsts);
    }

    [Fact]
    public async Task OrderBy_UsesSuppliedComparer()
    {
        IAsyncPagedEnumerable<string> source = new[] { "b", "A", "c" }.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        List<string> items = await source.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToListAsync();

        Assert.Equal(["A", "b", "c"], items);
    }

    [Fact]
    public async Task OrderBy_PreservesPaginationMetadata()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 7).ToAsyncPagedEnumerable();

        Pagination pagination = await source.OrderBy(x => x).ThenByDescending(x => x).GetPaginationAsync();

        Assert.Equal(7, pagination.TotalCount);
    }

    [Fact]
    public async Task OrderBy_ReturnsOrderedInterface_SoThenByIsReachable()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable().OrderBy(x => x);

        Assert.IsAssignableFrom<IAsyncPagedEnumerable<int>>(ordered);
        Assert.Equal([0, 1, 2], await ordered.ThenBy(x => x).ToListAsync());
    }

    [Fact]
    public async Task OrderedSequence_CanBeEnumeratedTwice()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = new[] { 2, 1 }.ToAsyncEnumerable().ToAsyncPagedEnumerable().OrderBy(x => x);

        Assert.Equal([1, 2], await ordered.ToListAsync());
        Assert.Equal([1, 2], await ordered.ToListAsync());
    }

    [Fact]
    public void OrderBy_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.OrderBy(x => x));
    }

    [Fact]
    public void OrderBy_NullKeySelector_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, int> keySelector = null!;
        Assert.Throws<ArgumentNullException>(() => source.OrderBy(keySelector));
    }

    [Fact]
    public void ThenBy_NullKeySelector_ThrowsArgumentNull()
    {
        IOrderedAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable().OrderBy(x => x);
        Func<int, int> keySelector = null!;
        Assert.Throws<ArgumentNullException>(() => source.ThenBy(keySelector));
    }

    [Fact]
    public async Task Reverse_InvertsOrder()
    {
        IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 4).ToAsyncPagedEnumerable();

        Assert.Equal([3, 2, 1, 0], await source.Reverse().ToListAsync());
    }
}
