using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;

namespace AspNetCore.AsyncPaged.Tests;

public sealed class AsyncPagedExtensionsTests
{
    [Fact]
    public void ToResult_NullEnumerable_ThrowsArgumentNullException()
    {
        var context = new FakeJsonSerializerContext();
        IAsyncPagedEnumerable<string>? enumerable = null;

		ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => enumerable!.ToResult(context));
        Assert.Equal("results", ex.ParamName);
    }

    [Fact]
    public void ToResult_NullJsonSerializerContext_ThrowsArgumentNullException()
    {
        var enumerable = new FakeAsyncPagedEnumerable<string>([]);

		ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => enumerable.ToResult(null!));
        Assert.Equal("jsonSerializerContext", ex.ParamName);
    }

    [Fact]
    public void ToResult_ReturnsAsyncPagedResult()
    {
        var enumerable = new FakeAsyncPagedEnumerable<string>(["a", "b"]);
        var context = new FakeJsonSerializerContext();

		IResult result = enumerable.ToResult(context);

        Assert.IsType<AsyncPagedResult<string>>(result);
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
