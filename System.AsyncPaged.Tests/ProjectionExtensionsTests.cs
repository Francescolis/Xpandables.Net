
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
public sealed class ProjectionExtensionsTests
{
    [Fact]
    public async Task SelectPaged_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged(x => $"n{x}");

		List<string> items = await projected.ToListAsync();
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
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, string> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPaged(selector));
    }

    [Fact]
    public async Task SelectPaged_WithIndex_ProjectsItems()
    {
		IAsyncPagedEnumerable<string> source = new[] { "a", "b", "c" }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged((x, i) => $"{i}:{x}");

		List<string> items = await projected.ToListAsync();
        Assert.Equal(["0:a", "1:b", "2:c"], items);
    }

    [Fact]
    public void SelectPaged_WithIndex_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, int, string> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPaged(selector));
    }

    [Fact]
    public async Task SelectPagedAsync_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.SelectPagedAsync(
            x => ValueTask.FromResult(x * 10));

		List<int> items = await projected.ToListAsync();
        Assert.Equal([10, 20, 30], items);
    }

    [Fact]
    public void SelectPagedAsync_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, ValueTask<string>> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPagedAsync(selector));
    }

    [Fact]
    public async Task SelectPagedAsync_WithCancellationToken_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 4).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.SelectPagedAsync(
            (x, ct) => ValueTask.FromResult(x * x));

		List<int> items = await projected.ToListAsync();
        Assert.Equal([1, 4, 9, 16], items);
    }

    [Fact]
    public void SelectPagedAsync_WithCancellationToken_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, CancellationToken, ValueTask<string>> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.SelectPagedAsync(selector));
    }

    [Fact]
    public async Task SelectPaged_WithTypeChange_WorksCorrectly()
    {
		IAsyncPagedEnumerable<double> source = new[] { 1.5, 2.5, 3.5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.SelectPaged(x => (int)x);

		List<int> items = await projected.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task SelectPaged_PreservesPaginationMetadata()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 7).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged(x => x.ToString());

        Pagination pagination = await projected.GetPaginationAsync();
        Assert.Equal(7, pagination.TotalCount);
    }

    [Fact]
    public async Task SelectPaged_EmptySource_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Empty<int>().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.SelectPaged(x => x.ToString());

		List<string> items = await projected.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task SelectPaged_WithIndex_IndexIsCorrect()
    {
		IAsyncPagedEnumerable<int> source = new[] { 10, 20, 30 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<(int Index, int Value)> projected = source.SelectPaged(
            (x, i) => (i, x));

		List<(int Index, int Value)> items = await projected.ToListAsync();
        Assert.Equal([(0, 10), (1, 20), (2, 30)], items);
    }
}
