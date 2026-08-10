
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
public sealed class PaginationExtensionsTests
{
    [Fact]
    public async Task Take_TakesSpecifiedCount()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.Take(4);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([0, 1, 2, 3], items);
    }

    [Fact]
    public void Take_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.Take(5));
    }

    [Fact]
    public void Take_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Take(-1));
    }

    [Fact]
    public async Task Take_ZeroCount_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.Take(0);

		List<int> items = await taken.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task Take_CountExceedsSource_ReturnsAll()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.Take(100);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([0, 1, 2], items);
    }

    [Fact]
    public async Task Skip_SkipsSpecifiedCount()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.Skip(6);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([6, 7, 8, 9], items);
    }

    [Fact]
    public void Skip_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.Skip(3));
    }

    [Fact]
    public void Skip_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Skip(-1));
    }

    [Fact]
    public async Task Skip_ZeroCount_ReturnsAll()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.Skip(0);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([0, 1, 2], items);
    }

    [Fact]
    public async Task Skip_CountExceedsSource_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.Skip(100);

		List<int> items = await skipped.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task TakeWhile_TakesWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5, 0 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhile(x => x < 4);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public void TakeWhile_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.TakeWhile(x => true));
    }

    [Fact]
    public void TakeWhile_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, bool> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.TakeWhile(predicate));
    }

    [Fact]
    public async Task TakeWhile_WithIndex_TakesWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 10, 20, 30, 40 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhile((x, i) => i < 2);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([10, 20], items);
    }

    [Fact]
    public async Task SkipWhile_SkipsWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipWhile(x => x < 3);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public void SkipWhile_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, bool> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.SkipWhile(predicate));
    }

    [Fact]
    public async Task TakeLast_ReturnsLastElements()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeLast(3);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public void TakeLast_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.TakeLast(-1));
    }

    [Fact]
    public async Task TakeLast_ZeroCount_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeLast(0);

		List<int> items = await taken.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task SkipLast_SkipsLastElements()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipLast(2);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public void SkipLast_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.SkipLast(-1));
    }

    [Fact]
    public async Task SkipLast_ZeroCount_ReturnsAll()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipLast(0);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task Chunk_SplitsIntoChunks()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int[]> chunks = source.Chunk(3);

		List<int[]> items = await chunks.ToListAsync();
        Assert.Equal(4, items.Count);
        Assert.Equal([0, 1, 2], items[0]);
        Assert.Equal([3, 4, 5], items[1]);
        Assert.Equal([6, 7, 8], items[2]);
        Assert.Equal([9], items[3]);
    }

    [Fact]
    public void Chunk_SizeLessThanOne_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Chunk(0));
    }

    [Fact]
    public async Task Where_FiltersItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.Where(x => x % 2 == 0);

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([0, 2, 4, 6, 8], items);
    }

    [Fact]
    public void Where_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, bool> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.Where(predicate));
    }

    [Fact]
    public async Task Where_WithIndex_FiltersItems()
    {
		IAsyncPagedEnumerable<int> source = new[] { 10, 20, 30, 40, 50 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.Where((x, i) => i % 2 == 0);

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([10, 30, 50], items);
    }

    [Fact]
    public async Task WhereAsync_FiltersWithAsyncPredicate()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.Where(
            x => ValueTask.FromResult(x > 2));

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public void WhereAsync_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, ValueTask<bool>> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.Where(predicate));
    }

    [Fact]
    public async Task WhereAsync_WithCancellationToken_FiltersItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.Where(
            (x, ct) => ValueTask.FromResult(x <= 3));

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task TakeWhileAsync_TakesWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhile(
            x => ValueTask.FromResult(x < 4));

		List<int> items = await taken.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task TakeWhileAsync_WithCancellationToken()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhile(
            (x, ct) => ValueTask.FromResult(x < 3));

		List<int> items = await taken.ToListAsync();
        Assert.Equal([1, 2], items);
    }

    [Fact]
    public async Task SkipWhileAsync_SkipsWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipWhile(
            x => ValueTask.FromResult(x < 3));

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public async Task SkipWhileAsync_WithCancellationToken()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipWhile(
            (x, ct) => ValueTask.FromResult(x < 2));

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([2, 3, 4], items);
    }

    [Fact]
    public async Task Take_PreservesPaginationMetadata()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.Take(3);

        Pagination pagination = await taken.GetPaginationAsync();
        Assert.Equal(10, pagination.TotalCount);
    }
}
