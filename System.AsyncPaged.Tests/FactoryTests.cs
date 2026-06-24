
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;
public sealed class FactoryTests
{
    [Fact]
    public void AsyncPagedEnumerable_Create_FromIAsyncEnumerable_ReturnsInstance()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(source);

        Assert.NotNull(result);
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromIAsyncEnumerable_WithNullSource_ThrowsArgumentNull()
    {
        IAsyncEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerable.Create(source));
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromIAsyncEnumerable_WithFactory()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 3);
        var pagination = Pagination.Create(5, 1, totalCount: 10);
        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(
            source, _ => ValueTask.FromResult(pagination), PaginationStrategy.Manual);

        Assert.NotNull(result);
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromIAsyncEnumerable_WithStrategy()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(
            source, strategy: PaginationStrategy.PageAware);

        Assert.NotNull(result);
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromQueryable_ReturnsInstance()
    {
		IQueryable<int> query = new[] { 1, 2, 3 }.AsQueryable();
        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(query);

        Assert.NotNull(result);
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromQueryable_WithNull_ThrowsArgumentNull()
    {
        IQueryable<int> query = null!;
        Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerable.Create(query));
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromQueryable_WithCursorOptions()
    {
		IQueryable<int> query = new[] { 1, 2, 3 }.AsQueryable();
        var cursor = CursorOptions.Create<int, int>(x => x);

        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(query, cursor);

        Assert.NotNull(result);
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromFactory_ReturnsInstance()
    {
        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(
            ct => ValueTask.FromResult(AsyncPagedEnumerable.Create(AsyncEnumerable.Range(0, 1))));

        Assert.NotNull(result);
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromFactory_WithNull_ThrowsArgumentNull()
    {
        Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<int>>> factory = null!;
        Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerable.Create(factory));
    }

    [Fact]
    public void AsyncPagedEnumerable_Create_FromFactory_WithStrategy()
    {
        IAsyncPagedEnumerable<int> result = AsyncPagedEnumerable.Create(
            ct => ValueTask.FromResult(AsyncPagedEnumerable.Create(AsyncEnumerable.Range(0, 2))),
            PaginationStrategy.ItemAware);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task AsyncPagedEnumerable_Empty_ReturnsNoItems()
    {
        IAsyncPagedEnumerable<int> empty = AsyncPagedEnumerable.Empty<int>();

        var items = new List<int>();
        await foreach (int item in empty)
        {
            items.Add(item);
        }

        Assert.Empty(items);
    }

    [Fact]
    public async Task AsyncPagedEnumerable_Empty_WithPagination_ReturnsPagination()
    {
        var pagination = Pagination.Create(25, 1, totalCount: 0);
        IAsyncPagedEnumerable<int> empty = AsyncPagedEnumerable.Empty<int>(pagination);

        Pagination result = await empty.GetPaginationAsync();
        Assert.Equal(25, result.PageSize);
        Assert.Equal(1, result.CurrentPage);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public void AsyncPagedEnumerator_Create_ReturnsInstance()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 1);
        AsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator());

        Assert.NotNull(enumerator);
    }

    [Fact]
    public async Task AsyncPagedEnumerator_Create_WithPagination_UsesProvidedPagination()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 2);
        var pagination = Pagination.Create(10, 2, totalCount: 50);
        AsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination);

        Assert.Equal(10, enumerator.Pagination.PageSize);
        Assert.Equal(2, enumerator.Pagination.CurrentPage);
        Assert.Equal(50, enumerator.Pagination.TotalCount);
    }

    [Fact]
    public async Task AsyncPagedEnumerator_Create_WithStrategy()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 3);
        AsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(),
            strategy: PaginationStrategy.PageAware);

        Assert.Equal(PaginationStrategy.PageAware, enumerator.Strategy);
    }

    [Fact]
    public void AsyncPagedEnumerator_Empty_ReturnsEmptyEnumerator()
    {
        AsyncPagedEnumerator<int> empty = AsyncPagedEnumerator.Empty<int>();

        Assert.NotNull(empty);
        Assert.Equal(0, empty.Pagination.PageSize);
    }

    [Fact]
    public void AsyncPagedEnumerator_Empty_WithPagination()
    {
        var pagination = Pagination.Create(15, 3, totalCount: 42);
        AsyncPagedEnumerator<int> empty = AsyncPagedEnumerator.Empty<int>(pagination);

        Assert.Equal(15, empty.Pagination.PageSize);
        Assert.Equal(3, empty.Pagination.CurrentPage);
        Assert.Equal(42, empty.Pagination.TotalCount);
    }

    [Fact]
    public async Task AsyncPagedEnumerator_DefaultPagination_IsEmpty()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 1);
        AsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerator.Create(
            source.GetAsyncEnumerator(), pagination: null);

        Assert.Equal(0, enumerator.Pagination.PageSize);
        Assert.Equal(0, enumerator.Pagination.CurrentPage);
    }

    [Fact]
    public async Task ToAsyncPagedEnumerable_IAsyncEnumerable_ReturnsPagedEnumerable()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 4);
        IAsyncPagedEnumerable<int> paged = source.ToAsyncPagedEnumerable();

        var items = new List<int>();
        await foreach (int item in paged)
        {
            items.Add(item);
        }

        Assert.Equal(4, items.Count);
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IAsyncEnumerable_NullSource_ThrowsArgumentNull()
    {
        IAsyncEnumerable<int> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.ToAsyncPagedEnumerable());
    }

    [Fact]
    public async Task ToAsyncPagedEnumerable_IAsyncEnumerable_WithPaginationFactory()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(1, 3);
        var pagination = Pagination.Create(10, 1, totalCount: 30);
        IAsyncPagedEnumerable<int> paged = source.ToAsyncPagedEnumerable(
            _ => ValueTask.FromResult(pagination));

        Pagination result = await paged.GetPaginationAsync();
        Assert.Equal(30, result.TotalCount);
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IAsyncEnumerable_NullPaginationFactory_ThrowsArgumentNull()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 1);
        Func<CancellationToken, ValueTask<Pagination>> factory = null!;
        Assert.Throws<ArgumentNullException>(() => source.ToAsyncPagedEnumerable(factory));
    }

    [Fact]
    public async Task ToAsyncPagedEnumerable_IAsyncEnumerable_WithExplicitPagination()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 2);
        var pagination = Pagination.Create(5, 1, totalCount: 10);
        IAsyncPagedEnumerable<int> paged = source.ToAsyncPagedEnumerable(pagination);

        Pagination result = await paged.GetPaginationAsync();
        Assert.Equal(10, result.TotalCount);
    }

    [Fact]
    public async Task ToAsyncPagedEnumerable_IAsyncEnumerable_WithTotalCount()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
        IAsyncPagedEnumerable<int> paged = source.ToAsyncPagedEnumerable(100);

        Pagination result = await paged.GetPaginationAsync();
        Assert.Equal(100, result.TotalCount);
        Assert.Equal(0, result.PageSize);
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IAsyncEnumerable_NegativeTotalCount_ThrowsArgumentOutOfRange()
    {
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => source.ToAsyncPagedEnumerable(-1));
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IQueryable_ReturnsPagedEnumerable()
    {
		IQueryable<int> query = new[] { 1, 2, 3 }.AsQueryable();
        IAsyncPagedEnumerable<int> paged = query.ToAsyncPagedEnumerable();

        Assert.NotNull(paged);
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IQueryable_NullSource_ThrowsArgumentNull()
    {
        IQueryable<int> query = null!;
        Assert.Throws<ArgumentNullException>(() => query.ToAsyncPagedEnumerable());
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IQueryable_WithFactory_NullFactory_ThrowsArgumentNull()
    {
		IQueryable<int> query = new[] { 1 }.AsQueryable();
        Func<CancellationToken, ValueTask<Pagination>> factory = null!;
        Assert.Throws<ArgumentNullException>(() => query.ToAsyncPagedEnumerable(factory));
    }

    [Fact]
    public void ToAsyncPagedEnumerable_IQueryable_WithCursorOptions()
    {
		IQueryable<int> query = new[] { 1, 2 }.AsQueryable();
        var cursor = CursorOptions.Create<int, int>(x => x);

        IAsyncPagedEnumerable<int> paged = query.ToAsyncPagedEnumerable(
            cursorOptions: cursor);

        Assert.NotNull(paged);
    }
}
