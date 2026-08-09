using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AspNetCore.AsyncPaged.Tests;

public sealed class AsyncPagedEndpointFilterTests
{
    [Fact]
    public async Task InvokeAsync_NullContext_ThrowsArgumentNullException()
    {
        var filter = new AsyncPagedEndpointFilter<string>();
        EndpointFilterDelegate next = _ => new ValueTask<object?>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            filter.InvokeAsync(null!, next).AsTask());
    }

    [Fact]
    public async Task InvokeAsync_NullNext_ThrowsArgumentNullException()
    {
        var filter = new AsyncPagedEndpointFilter<string>();
        var httpContext = new DefaultHttpContext();
        var context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            filter.InvokeAsync(context, null!).AsTask());
    }

    [Fact]
    public async Task InvokeAsync_NullResult_ReturnsNull()
    {
        var filter = new AsyncPagedEndpointFilter<string>();
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new FakeServiceProvider();
        var context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());
        EndpointFilterDelegate next = _ => new ValueTask<object?>((object?)null);

        var result = await filter.InvokeAsync(context, next);

        Assert.Null(result);
    }

    [Fact]
    public async Task InvokeAsync_NonPagedResult_PassesThrough()
    {
        var filter = new AsyncPagedEndpointFilter<string>();
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new FakeServiceProvider();
        var context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());
        EndpointFilterDelegate next = _ => new ValueTask<object?>("hello");

        var result = await filter.InvokeAsync(context, next);

        Assert.Equal("hello", result);
    }

    [Fact]
    public async Task InvokeAsync_TransformsIAsyncPagedEnumerableToAsyncPagedResult()
    {
        var paged = new FakeAsyncPagedEnumerable<string>(["a", "b"]);
        var filter = new AsyncPagedEndpointFilter<string>();
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new FakeServiceProvider(new FakeJsonSerializerContext());
        var context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());
        EndpointFilterDelegate next = _ => new ValueTask<object?>(paged);

        var result = await filter.InvokeAsync(context, next);

        Assert.IsType<AsyncPagedResult<string>>(result);
    }

    [Fact]
    public async Task InvokeAsync_TransformsObjectResultWrappingIAsyncPagedEnumerable()
    {
        var paged = new FakeAsyncPagedEnumerable<string>(["a", "b"]);
        var filter = new AsyncPagedEndpointFilter<string>();
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new FakeServiceProvider(new FakeJsonSerializerContext());
        var context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());
        EndpointFilterDelegate next = _ => new ValueTask<object?>(new ObjectResult(paged));

        var result = await filter.InvokeAsync(context, next);

        Assert.IsType<AsyncPagedResult<string>>(result);
    }

    [Fact]
    public async Task InvokeAsync_ObjectResultWithNonPagedValue_PassesThrough()
    {
        var objectResult = new ObjectResult(42);
        var filter = new AsyncPagedEndpointFilter<string>();
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new FakeServiceProvider();
        var context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());
        EndpointFilterDelegate next = _ => new ValueTask<object?>(objectResult);

        var result = await filter.InvokeAsync(context, next);

        Assert.Same(objectResult, result);
    }
}

file sealed class FakeAsyncPagedEnumerable<T>(T[] items) : IAsyncPagedEnumerable<T>
{
    public bool Disposed { get; private set; }

    public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => new FakeAsyncPagedEnumerator<T>(((IEnumerable<T>)items).GetEnumerator());

    public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Pagination.FromTotalCount(items.Length));

    public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) => this;

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return default;
    }
}

file sealed class FakeAsyncPagedEnumerator<T>(IEnumerator<T> inner) : IAsyncPagedEnumerator<T>
{
    private static readonly Pagination s_empty = new()
    {
        PageSize = 0,
        CurrentPage = 0,
        ContinuationToken = null,
        TotalCount = null
    };

    public T Current => inner.Current;

    public ref readonly Pagination Pagination => ref s_empty;

    public PaginationStrategy Strategy => PaginationStrategy.Manual;

    public ValueTask<bool> MoveNextAsync() => new(inner.MoveNext());

    public ValueTask DisposeAsync()
    {
        inner.Dispose();
        return default;
    }
}

file sealed class FakeJsonSerializerContext : IJsonSerializerContext
{
    public JsonSerializerOptions SerializerOptions { get; } = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public JsonTypeInfo ResolveJsonTypeInfo(Type type) => SerializerOptions.GetTypeInfo(type)!;
}

file sealed class FakeServiceProvider : IServiceProvider
{
    private readonly IJsonSerializerContext? _context;

    public FakeServiceProvider() { }

    public FakeServiceProvider(IJsonSerializerContext context) => _context = context;

    public object? GetService(Type serviceType)
        => serviceType == typeof(IJsonSerializerContext) ? _context : null;
}
