
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
public sealed class PaginationExtensionsTests
{
    [Fact]
    public async Task TakePaged_TakesSpecifiedCount()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakePaged(4);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([0, 1, 2, 3], items);
    }

    [Fact]
    public void TakePaged_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.TakePaged(5));
    }

    [Fact]
    public void TakePaged_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.TakePaged(-1));
    }

    [Fact]
    public async Task TakePaged_ZeroCount_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakePaged(0);

		List<int> items = await taken.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task TakePaged_CountExceedsSource_ReturnsAll()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakePaged(100);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([0, 1, 2], items);
    }

    [Fact]
    public async Task SkipPaged_SkipsSpecifiedCount()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipPaged(6);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([6, 7, 8, 9], items);
    }

    [Fact]
    public void SkipPaged_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.SkipPaged(3));
    }

    [Fact]
    public void SkipPaged_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.SkipPaged(-1));
    }

    [Fact]
    public async Task SkipPaged_ZeroCount_ReturnsAll()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipPaged(0);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([0, 1, 2], items);
    }

    [Fact]
    public async Task SkipPaged_CountExceedsSource_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipPaged(100);

		List<int> items = await skipped.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task TakeWhilePaged_TakesWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5, 0 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhilePaged(x => x < 4);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public void TakeWhilePaged_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.TakeWhilePaged(x => true));
    }

    [Fact]
    public void TakeWhilePaged_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, bool> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.TakeWhilePaged(predicate));
    }

    [Fact]
    public async Task TakeWhilePaged_WithIndex_TakesWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 10, 20, 30, 40 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhilePaged((x, i) => i < 2);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([10, 20], items);
    }

    [Fact]
    public async Task SkipWhilePaged_SkipsWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipWhilePaged(x => x < 3);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public void SkipWhilePaged_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, bool> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.SkipWhilePaged(predicate));
    }

    [Fact]
    public async Task TakeLastPaged_ReturnsLastElements()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeLastPaged(3);

		List<int> items = await taken.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public void TakeLastPaged_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.TakeLastPaged(-1));
    }

    [Fact]
    public async Task TakeLastPaged_ZeroCount_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeLastPaged(0);

		List<int> items = await taken.ToListAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task SkipLastPaged_SkipsLastElements()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipLastPaged(2);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public void SkipLastPaged_NegativeCount_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.SkipLastPaged(-1));
    }

    [Fact]
    public async Task SkipLastPaged_ZeroCount_ReturnsAll()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipLastPaged(0);

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task ChunkPaged_SplitsIntoChunks()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int[]> chunks = source.ChunkPaged(3);

		List<int[]> items = await chunks.ToListAsync();
        Assert.Equal(4, items.Count);
        Assert.Equal([0, 1, 2], items[0]);
        Assert.Equal([3, 4, 5], items[1]);
        Assert.Equal([6, 7, 8], items[2]);
        Assert.Equal([9], items[3]);
    }

    [Fact]
    public void ChunkPaged_SizeLessThanOne_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        Assert.Throws<ArgumentOutOfRangeException>(() => source.ChunkPaged(0));
    }

    [Fact]
    public async Task WherePaged_FiltersItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.WherePaged(x => x % 2 == 0);

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([0, 2, 4, 6, 8], items);
    }

    [Fact]
    public void WherePaged_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, bool> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.WherePaged(predicate));
    }

    [Fact]
    public async Task WherePaged_WithIndex_FiltersItems()
    {
		IAsyncPagedEnumerable<int> source = new[] { 10, 20, 30, 40, 50 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.WherePaged((x, i) => i % 2 == 0);

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([10, 30, 50], items);
    }

    [Fact]
    public async Task WherePagedAsync_FiltersWithAsyncPredicate()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.WherePagedAsync(
            x => ValueTask.FromResult(x > 2));

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public void WherePagedAsync_NullPredicate_ThrowsArgumentNull()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable();
        Func<int, ValueTask<bool>> predicate = null!;
        Assert.Throws<ArgumentNullException>(() => source.WherePagedAsync(predicate));
    }

    [Fact]
    public async Task WherePagedAsync_WithCancellationToken_FiltersItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(1, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> filtered = source.WherePagedAsync(
            (x, ct) => ValueTask.FromResult(x <= 3));

		List<int> items = await filtered.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task TakeWhilePagedAsync_TakesWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhilePagedAsync(
            x => ValueTask.FromResult(x < 4));

		List<int> items = await taken.ToListAsync();
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task TakeWhilePagedAsync_WithCancellationToken()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakeWhilePagedAsync(
            (x, ct) => ValueTask.FromResult(x < 3));

		List<int> items = await taken.ToListAsync();
        Assert.Equal([1, 2], items);
    }

    [Fact]
    public async Task SkipWhilePagedAsync_SkipsWhileConditionTrue()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipWhilePagedAsync(
            x => ValueTask.FromResult(x < 3));

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([3, 4, 5], items);
    }

    [Fact]
    public async Task SkipWhilePagedAsync_WithCancellationToken()
    {
		IAsyncPagedEnumerable<int> source = new[] { 1, 2, 3, 4 }.ToAsyncEnumerable().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> skipped = source.SkipWhilePagedAsync(
            (x, ct) => ValueTask.FromResult(x < 2));

		List<int> items = await skipped.ToListAsync();
        Assert.Equal([2, 3, 4], items);
    }

    [Fact]
    public async Task TakePaged_PreservesPaginationMetadata()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> taken = source.TakePaged(3);

        Pagination pagination = await taken.GetPaginationAsync();
        Assert.Equal(10, pagination.TotalCount);
    }
}
