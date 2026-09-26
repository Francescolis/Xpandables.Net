
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
public sealed class MaterializationExtensionsTests
{
    [Fact]
    public async Task PrecomputePaginationAsync_PrecomputesMetadata()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> precomputed = await source.PrecomputePaginationAsync();

        Pagination pagination = await precomputed.GetPaginationAsync();
        Assert.Equal(10, pagination.TotalCount);
    }

    [Fact]
    public async Task PrecomputePaginationAsync_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            source.PrecomputePaginationAsync().AsTask());
    }

    [Fact]
    public async Task MaterializeAsync_MaterializesAllItems()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync();

        var items = new List<int>();
        await foreach (int item in materialized)
        {
            items.Add(item);
        }

        Assert.Equal([0, 1, 2, 3, 4], items);
    }

    [Fact]
    public async Task MaterializeAsync_HasAccurateTotalCount()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 7).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync();

        Pagination pagination = await materialized.GetPaginationAsync();
        Assert.Equal(7, pagination.TotalCount);
        Assert.Equal(0, pagination.PageSize);
        Assert.Equal(0, pagination.CurrentPage);
    }

    [Fact]
    public async Task MaterializeAsync_NullSource_ThrowsArgumentNull()
    {
        IAsyncPagedEnumerable<int> source = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            source.MaterializeAsync().AsTask());
    }

    [Fact]
    public async Task MaterializeAsync_WithPageSize_UsesCustomPagination()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 10).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync(3, 2);

        Pagination pagination = await materialized.GetPaginationAsync();
        Assert.Equal(3, pagination.PageSize);
        Assert.Equal(2, pagination.CurrentPage);
        Assert.Equal(10, pagination.TotalCount);
    }

    [Fact]
    public async Task MaterializeAsync_WithPageSize_NegativeOrZero_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.MaterializeAsync(0).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.MaterializeAsync(-1).AsTask());
    }

    [Fact]
    public async Task MaterializeAsync_WithPageSize_NegativeOrZeroCurrentPage_ThrowsArgumentOutOfRange()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.MaterializeAsync(10, 0).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.MaterializeAsync(10, -1).AsTask());
    }

    [Fact]
    public async Task ToMaterializedAsyncPagedEnumerableAsync_FromIAsyncEnumerable()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 6);
        IAsyncPagedEnumerable<int> materialized = await source.ToMaterializedAsyncPagedEnumerableAsync();

        var items = new List<int>();
        await foreach (int item in materialized)
        {
            items.Add(item);
        }

        Assert.Equal(6, items.Count);

        Pagination pagination = await materialized.GetPaginationAsync();
        Assert.Equal(6, pagination.TotalCount);
    }

    [Fact]
    public async Task ToMaterializedAsyncPagedEnumerableAsync_NullSource_ThrowsArgumentNull()
    {
        IAsyncEnumerable<int> source = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            source.ToMaterializedAsyncPagedEnumerableAsync().AsTask());
    }

    [Fact]
    public async Task ToMaterializedAsyncPagedEnumerableAsync_WithPageSize()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 8);
        IAsyncPagedEnumerable<int> materialized = await source.ToMaterializedAsyncPagedEnumerableAsync(4, 2);

        Pagination pagination = await materialized.GetPaginationAsync();
        Assert.Equal(4, pagination.PageSize);
        Assert.Equal(2, pagination.CurrentPage);
        Assert.Equal(8, pagination.TotalCount);
    }

    [Fact]
    public async Task ToMaterializedAsyncPagedEnumerableAsync_WithPageSize_NegativeOrZero_ThrowsArgumentOutOfRange()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.ToMaterializedAsyncPagedEnumerableAsync(0).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.ToMaterializedAsyncPagedEnumerableAsync(-1).AsTask());
    }

    [Fact]
    public async Task ToMaterializedAsyncPagedEnumerableAsync_WithPageSize_NegativeOrZeroCurrentPage_ThrowsArgumentOutOfRange()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.ToMaterializedAsyncPagedEnumerableAsync(10, 0).AsTask());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            source.ToMaterializedAsyncPagedEnumerableAsync(10, -1).AsTask());
    }

    [Fact]
    public async Task MaterializeAsync_EmptySource_ReturnsEmpty()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Empty<int>().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync();

		List<int> items = await materialized.ToListAsync();
        Assert.Empty(items);

        Pagination pagination = await materialized.GetPaginationAsync();
        Assert.Equal(0, pagination.TotalCount);
    }

    [Fact]
    public async Task MaterializeAsync_EmptySource_HasNoPage()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Empty<int>().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync();

        Assert.Equal(Pagination.FromTotalCount(0), await materialized.GetPaginationAsync());
    }

    [Fact]
    public async Task MaterializeAsync_AgreesWithToMaterializedAsyncPagedEnumerableAsync()
    {
		IAsyncPagedEnumerable<int> paged = await AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable().MaterializeAsync();
		IAsyncPagedEnumerable<int> plain = await AsyncEnumerable.Range(0, 5).ToMaterializedAsyncPagedEnumerableAsync();

        Assert.Equal(await plain.GetPaginationAsync(), await paged.GetPaginationAsync());
    }

    [Fact]
    public async Task ToMaterializedAsyncPagedEnumerableAsync_EmptySource_ReturnsEmpty()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Empty<int>();
        IAsyncPagedEnumerable<int> materialized = await source.ToMaterializedAsyncPagedEnumerableAsync();

		List<int> items = await materialized.ToListAsync();
        Assert.Empty(items);

        Pagination pagination = await materialized.GetPaginationAsync();
        Assert.Equal(0, pagination.TotalCount);
    }

    [Fact]
    public async Task MaterializeAsync_CanBeEnumeratedMultipleTimes()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Range(0, 4).ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync();

		List<int> first = await materialized.ToListAsync();
		List<int> second = await materialized.ToListAsync();

        Assert.Equal(first, second);
    }
}
