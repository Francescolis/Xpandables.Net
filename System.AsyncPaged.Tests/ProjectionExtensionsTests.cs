
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
public sealed class ProjectionExtensionsTests
{
    [Fact]
    public async Task Select_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.Select(x => $"n{x}");

		List<string> items = await projected.ToListAsync();
        Assert.Equal(["n0", "n1", "n2", "n3", "n4"], items);
    }

    [Fact]
    public void Select_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.Select(x => x.ToString()));
    }

    [Fact]
    public void Select_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, string> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.Select(selector));
    }

    [Fact]
    public async Task Select_WithIndex_ProjectsItems()
    {
		IAsyncPagedEnumerable<string> source = new[] { "a", "b", "c" }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.Select((x, i) => $"{i}:{x}");

		List<string> items = await projected.ToListAsync();
        Assert.Equal(["0:a", "1:b", "2:c"], items);
    }

    [Fact]
    public void Select_WithIndex_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, int, string> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.Select(selector));
    }

    [Fact]
    public async Task SelectAsync_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.Select(
            (int x, CancellationToken _) => ValueTask.FromResult(x * 10));

		List<int> items = await projected.ToListAsync();
        Assert.Equal([10, 20, 30], items);
    }

    [Fact]
    public async Task SelectAsync_WithIndex_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.Select(
            (int x, int i, CancellationToken _) => ValueTask.FromResult($"{i}:{x}"));

		List<string> items = await projected.ToListAsync();
        Assert.Equal(["0:1", "1:2", "2:3"], items);
    }

    [Fact]
    public void SelectAsync_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, int, CancellationToken, ValueTask<string>> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.Select(selector));
    }

    [Fact]
    public async Task SelectAsync_WithCancellationToken_ProjectsItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 4).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.Select(
            (int x, CancellationToken _) => ValueTask.FromResult(x * x));

		List<int> items = await projected.ToListAsync();
        Assert.Equal([1, 4, 9, 16], items);
    }

    [Fact]
    public void SelectAsync_WithCancellationToken_NullSelector_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, CancellationToken, ValueTask<string>> selector = null!;
        Assert.Throws<ArgumentNullException>(() => source.Select(selector));
    }

    [Fact]
    public async Task Select_WithTypeChange_WorksCorrectly()
    {
		IAsyncPagedEnumerable<double> source = new[] { 1.5, 2.5, 3.5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> projected = source.Select(x => (int)x);

		List<int> items = await projected.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task Select_PreservesPaginationMetadata()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 7).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.Select(x => x.ToString());

        Pagination pagination = await projected.GetPaginationAsync();
        Assert.Equal(7, pagination.TotalCount);
    }

    [Fact]
    public async Task Select_EmptySource_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Empty<int>().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<string> projected = source.Select(x => x.ToString());

		List<string> items = await projected.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task Select_WithIndex_IndexIsCorrect()
    {
		IAsyncPagedEnumerable<int> source = new[] { 10, 20, 30 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<(int Index, int Value)> projected = source.Select(
            (x, i) => (i, x));

		List<(int Index, int Value)> items = await projected.ToListAsync();
        Assert.Equal([(0, 10), (1, 20), (2, 30)], items);
    }
}
