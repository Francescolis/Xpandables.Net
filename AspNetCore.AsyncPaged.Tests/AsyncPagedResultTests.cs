using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;

namespace AspNetCore.AsyncPaged.Tests;

public sealed class AsyncPagedResultTests
{
    [Fact]
    public void Constructor_NullResults_ThrowsArgumentNullException()
    {
        var context = new FakeJsonSerializerContext();

		ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => new AsyncPagedResult<string>(null!, context));
        Assert.Equal("results", ex.ParamName);
    }

    [Fact]
    public void Constructor_NullJsonSerializerContext_ThrowsArgumentNullException()
    {
        var results = new FakeAsyncPagedEnumerable<string>([]);

		ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => new AsyncPagedResult<string>(results, null!));
        Assert.Equal("jsonSerializerContext", ex.ParamName);
    }

    [Fact]
    public void Constructor_ValidParameters_Succeeds()
    {
        var results = new FakeAsyncPagedEnumerable<string>(["a", "b"]);
        var context = new FakeJsonSerializerContext();

        var sut = new AsyncPagedResult<string>(results, context);

        Assert.NotNull(sut);
    }

    [Fact]
    public async Task ExecuteAsync_EndpointDeclaringAProblemLast_StillSendsJson()
    {
        // The usual declaration: the success type first, the problem responses after it. The content type
        // used to be taken from the last declaration, whatever its status, so the page went out as
        // application/problem+json.
        var results = new FakeAsyncPagedEnumerable<string>(["a"]);
        var sut = new AsyncPagedResult<string>(results, new FakeJsonSerializerContext());
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();
        httpContext.SetEndpoint(new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(
                new ProducesResponseTypeMetadata(200, typeof(string), ["application/json"]),
                new ProducesResponseTypeMetadata(500, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), ["application/problem+json"])),
            "paged"));

        await sut.ExecuteAsync(httpContext);

        Assert.Equal("application/json", httpContext.Response.ContentType);
    }

    [Fact]
    public async Task ExecuteAsync_DisposesTheSequence()
    {
        var results = new FakeAsyncPagedEnumerable<string>(["a", "b"]);
        var context = new FakeJsonSerializerContext();
        var sut = new AsyncPagedResult<string>(results, context);
        var httpContext = new DefaultHttpContext();

        await sut.ExecuteAsync(httpContext);

        // IResult has no disposal hook, so ExecuteAsync is the only place the sequence — which may own
        // a reader or an HTTP response body — can be released.
        Assert.True(results.Disposed);
    }

    [Fact]
    public async Task ExecuteAsync_DisposesTheSequence_EvenWhenSerializationFails()
    {
        var results = new FaultingAsyncPagedEnumerable<string>();
        var context = new FakeJsonSerializerContext();
        var sut = new AsyncPagedResult<string>(results, context);
        var httpContext = new DefaultHttpContext();

        _ = await Assert.ThrowsAnyAsync<Exception>(() => sut.ExecuteAsync(httpContext));

        Assert.True(results.Disposed);
    }

    [Fact]
    public async Task ExecuteAsync_NullHttpContext_ThrowsArgumentNullException()
    {
        var results = new FakeAsyncPagedEnumerable<string>(["a"]);
        var context = new FakeJsonSerializerContext();
        var sut = new AsyncPagedResult<string>(results, context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.ExecuteAsync(null!));
    }

    [Fact]
    public async Task ExecuteAsync_SetsDefaultContentType_WhenNotAlreadySet()
    {
        var results = new FakeAsyncPagedEnumerable<string>(["item"]);
        var context = new FakeJsonSerializerContext();
        var sut = new AsyncPagedResult<string>(results, context);

        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();

        await sut.ExecuteAsync(httpContext);

        Assert.Equal("application/json; charset=utf-8", httpContext.Response.ContentType);
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotOverrideExistingContentType()
    {
        var results = new FakeAsyncPagedEnumerable<string>(["item"]);
        var context = new FakeJsonSerializerContext();
        var sut = new AsyncPagedResult<string>(results, context);

        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();
        httpContext.Response.ContentType = "text/plain";

        await sut.ExecuteAsync(httpContext);

        Assert.Equal("text/plain", httpContext.Response.ContentType);
    }

    [Fact]
    public async Task ExecuteAsync_WhenEnumerationThrows_ClearsResponse()
    {
        var results = new FaultingAsyncPagedEnumerable<string>();
        var context = new FakeJsonSerializerContext();
        var sut = new AsyncPagedResult<string>(results, context);

        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.False(httpContext.Response.HasStarted);
    }
}

file sealed class FaultingAsyncPagedEnumerable<T> : IAsyncPagedEnumerable<T>
{
    public bool Disposed { get; private set; }

    public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => new FaultingAsyncPagedEnumerator<T>();

    public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Pagination.FromTotalCount(10));

    public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) => this;

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return default;
    }
}

file sealed class FaultingAsyncPagedEnumerator<T> : IAsyncPagedEnumerator<T>
{
    private static readonly Pagination s_empty = new()
    {
        PageSize = 0,
        CurrentPage = 0,
        ContinuationToken = null,
        TotalCount = null
    };

    public T Current => default!;

    public ref readonly Pagination Pagination => ref s_empty;

    public PaginationStrategy Strategy => PaginationStrategy.Manual;

    public ValueTask<bool> MoveNextAsync()
        => new(Task.FromException<bool>(new InvalidOperationException("Enumeration failed")));

    public ValueTask DisposeAsync() => default;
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
