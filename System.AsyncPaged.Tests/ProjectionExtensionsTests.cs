namespace System.AsyncPaged.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public sealed class ProjectionExtensionsTests
{
    [Fact]
    public async Task SelectPaged_ProjectsItems()
    {
        var source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged(x => $"n{x}");

        var items = await projected.ToListAsync();
        Assert.Equal(["n0", "n1", "n2", "n3", "n4"], items);
    }

    [Fact]
    public void SelectPaged_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPaged(x => x.ToString()));
    }

    [Fact]
    public void SelectPaged_NullSelector_ThrowsArgumentNull()
    {
        var source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, string> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPaged(selector));
    }

    [Fact]
    public async Task SelectPaged_WithIndex_ProjectsItems()
    {
        var source = new[] { "a", "b", "c" }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged((x, i) => $"{i}:{x}");

        var items = await projected.ToListAsync();
        Assert.Equal(["0:a", "1:b", "2:c"], items);
    }

    [Fact]
    public void SelectPaged_WithIndex_NullSelector_ThrowsArgumentNull()
    {
        var source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, int, string> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPaged(selector));
    }

    [Fact]
    public async Task SelectPagedAsync_ProjectsItems()
    {
        var source = AsyncEnumerable.Range(1, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.SelectPagedAsync(
            x => ValueTask.FromResult(x * 10));

        var items = await projected.ToListAsync();
        Assert.Equal([10, 20, 30], items);
    }

    [Fact]
    public void SelectPagedAsync_NullSelector_ThrowsArgumentNull()
    {
        var source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, ValueTask<string>> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPagedAsync(selector));
    }

    [Fact]
    public async Task SelectPagedAsync_WithCancellationToken_ProjectsItems()
    {
        var source = AsyncEnumerable.Range(1, 4).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.SelectPagedAsync(
            (x, ct) => ValueTask.FromResult(x * x));

        var items = await projected.ToListAsync();
        Assert.Equal([1, 4, 9, 16], items);
    }

    [Fact]
    public void SelectPagedAsync_WithCancellationToken_NullSelector_ThrowsArgumentNull()
    {
        var source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, CancellationToken, ValueTask<string>> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPagedAsync(selector));
    }

    [Fact]
    public async Task SelectPaged_WithTypeChange_WorksCorrectly()
    {
        var source = new[] { 1.5, 2.5, 3.5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.SelectPaged(x => (int)x);

        var items = await projected.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task SelectPaged_PreservesPaginationMetadata()
    {
        var source = AsyncEnumerable.Range(0, 7).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged(x => x.ToString());

        Pagination pagination = await projected.GetPaginationAsync();
        Assert.Equal(7, pagination.TotalCount);
    }

    [Fact]
    public async Task SelectPaged_EmptySource_ReturnsEmpty()
    {
        var source = AsyncEnumerable.Empty<int>().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged(x => x.ToString());

        var items = await projected.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task SelectPaged_WithIndex_IndexIsCorrect()
    {
        var source = new[] { 10, 20, 30 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<(int Index, int Value)> projected = source.SelectPaged(
            (x, i) => (i, x));

        var items = await projected.ToListAsync();
        Assert.Equal([(0, 10), (1, 20), (2, 30)], items);
    }
}
