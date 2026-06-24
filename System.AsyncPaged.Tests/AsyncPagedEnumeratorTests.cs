namespace System.AsyncPaged.Tests;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public sealed class AsyncPagedEnumeratorTests
{
    [Fact]
    public async Task MoveNextAsync_EnumeratesAllItems()
    {
        var source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator());

        var items = new List<int>();
        while (await enumerator.MoveNextAsync())
        {
            items.Add(enumerator.Current);
        }

        Assert.Equal(5, items.Count);
        Assert.Equal([0, 1, 2, 3, 4], items);
    }

    [Fact]
    public async Task Empty_ReturnsFalseOnFirstMoveNext()
    {
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Empty<int>();

        bool hasItems = await enumerator.MoveNextAsync();
        Assert.False(hasItems);
    }

    [Fact]
    public async Task Empty_WithPagination_ReturnsPagination()
    {
        var pagination = Pagination.Create(10, 1, totalCount: 0);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Empty<int>(pagination);

        Assert.Equal(10, enumerator.Pagination.PageSize);
        Assert.Equal(1, enumerator.Pagination.CurrentPage);
        Assert.Equal(0, enumerator.Pagination.TotalCount);
    }

    [Fact]
    public async Task ManualStrategy_PaginationDoesNotChangeDuringEnumeration()
    {
        var pagination = Pagination.Create(2, 1, totalCount: 5);
        var source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.Manual);

        var pages = new List<int>();
        while (await enumerator.MoveNextAsync())
        {
            pages.Add(enumerator.Current);
        }

        Assert.Equal(1, enumerator.Pagination.CurrentPage);
        Assert.Equal(2, enumerator.Pagination.PageSize);
    }

    [Fact]
    public async Task PageAwareStrategy_UpdatesCurrentPageCorrectly()
    {
        var pagination = Pagination.Create(2, 1, totalCount: 5);
        var source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.PageAware);

        var pages = new List<int>();
        while (await enumerator.MoveNextAsync())
        {
            pages.Add(enumerator.Pagination.CurrentPage);
        }

        Assert.Equal([1, 1, 2, 2, 3], pages);
    }

    [Fact]
    public async Task ItemAwareStrategy_UpdatesCurrentPageToItemIndex()
    {
        var pagination = Pagination.Create(0, 0, totalCount: null);
        var source = AsyncEnumerable.Range(10, 4);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.ItemAware);

        var pages = new List<int>();
        while (await enumerator.MoveNextAsync())
        {
            pages.Add(enumerator.Pagination.CurrentPage);
        }

        Assert.Equal([1, 2, 3, 4], pages);
    }

    [Fact]
    public async Task ItemAwareStrategy_SetsPageSizeToOne_WhenInitiallyZero()
    {
        var pagination = Pagination.Empty;
        var source = AsyncEnumerable.Range(0, 3);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.ItemAware);

        await enumerator.MoveNextAsync();
        Assert.Equal(1, enumerator.Pagination.PageSize);
        Assert.Equal(1, enumerator.Pagination.CurrentPage);

        await enumerator.MoveNextAsync();
        Assert.Equal(1, enumerator.Pagination.PageSize);
        Assert.Equal(2, enumerator.Pagination.CurrentPage);
    }

    [Fact]
    public async Task ItemAwareStrategy_WithExistingPageSize_OnlyUpdatesCurrentPage()
    {
        var pagination = Pagination.Create(5, 0, totalCount: null);
        var source = AsyncEnumerable.Range(0, 3);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.ItemAware);

        await enumerator.MoveNextAsync();
        Assert.Equal(5, enumerator.Pagination.PageSize);
        Assert.Equal(1, enumerator.Pagination.CurrentPage);
    }

    [Fact]
    public async Task PageAwareStrategy_WithZeroPageSize_DefaultsToOne()
    {
        var pagination = Pagination.Create(0, 0, totalCount: 5);
        var source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.PageAware);

        await enumerator.MoveNextAsync();
        Assert.Equal(1, enumerator.Pagination.CurrentPage);
    }

    [Fact]
    public async Task ItemAwareStrategy_SetsTotalCount_WhenNull_AfterEnumerationEnds()
    {
        var pagination = Pagination.Create(0, 0, totalCount: null);
        var source = AsyncEnumerable.Range(42, 3);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination, PaginationStrategy.ItemAware);

        while (await enumerator.MoveNextAsync()) { }

        Assert.Equal(3, enumerator.Pagination.TotalCount);
    }

    [Fact]
    public async Task DisposeAsync_CanBeCalledMultipleTimes()
    {
        var source = AsyncEnumerable.Range(0, 1);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator());

        await enumerator.DisposeAsync();
        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task MoveNextAsync_AfterDispose_ThrowsObjectDisposed()
    {
        var source = AsyncEnumerable.Range(0, 1);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator());

        await enumerator.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await enumerator.MoveNextAsync());
    }

    [Fact]
    public async Task Current_Default_WhenSourceIsEmpty()
    {
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Empty<int>();

        bool moved = await enumerator.MoveNextAsync();
        Assert.False(moved);
        Assert.Equal(0, enumerator.Current);
    }

    [Fact]
    public async Task Strategy_ReturnsSetStrategy()
    {
        var source = AsyncEnumerable.Range(0, 1);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), strategy: PaginationStrategy.PageAware);

        Assert.Equal(PaginationStrategy.PageAware, enumerator.Strategy);
    }

    [Fact]
    public async Task Pagination_ReturnsRefToCurrentPagination()
    {
        var pagination = Pagination.Create(10, 2, totalCount: 50);
        var source = AsyncEnumerable.Range(0, 3);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination);

        Pagination p = enumerator.Pagination;
        Assert.Equal(10, p.PageSize);
        Assert.Equal(2, p.CurrentPage);
    }

    [Fact]
    public async Task Enumeration_WithCancellationToken_Cancelled_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var source = AsyncEnumerable.Range(0, 100);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), cancellationToken: cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enumerator.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task DefaultPagination_WhenPaginationNull_UsesEmpty()
    {
        var source = AsyncEnumerable.Range(0, 1);
        IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination: null);

        Assert.Equal(0, enumerator.Pagination.PageSize);
    }
}
