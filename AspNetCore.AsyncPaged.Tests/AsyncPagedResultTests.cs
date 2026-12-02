using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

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
        // The usual declaration: the success type first, the problem responses after it. The content type comes
        // from the success declaration, not from the last one, whatever its status: the page never goes out as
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

        Assert.Equal("application/json; charset=utf-8", httpContext.Response.ContentType);
    }

    [Theory] // the body is UTF-8: a declared type without a charset gets one, a declared charset is kept
    [InlineData("application/vnd.orders+json", "application/vnd.orders+json; charset=utf-8")]
    [InlineData("application/json; charset=utf-8", "application/json; charset=utf-8")]
    [InlineData("application/vnd.orders+json; Charset=UTF-8", "application/vnd.orders+json; Charset=UTF-8")]
    public async Task ExecuteAsync_DeclaredContentType_CarriesTheUtf8Charset(string declared, string expected)
    {
        var sut = new AsyncPagedResult<string>(new FakeAsyncPagedEnumerable<string>(["a"]), new FakeJsonSerializerContext());
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();
        httpContext.SetEndpoint(new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new ProducesResponseTypeMetadata(200, typeof(string), [declared])),
            "paged"));

        await sut.ExecuteAsync(httpContext);

        Assert.Equal(expected, httpContext.Response.ContentType);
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

    [Fact] // a context without metadata for the result fails like the serialization: the sequence is still released
    public async Task ExecuteAsync_ContextWithoutMetadata_DisposesTheSequenceAndAnswers500()
    {
        var results = new FakeAsyncPagedEnumerable<string>(["a"]);
        var sut = new AsyncPagedResult<string>(results, new NoMetadataJsonSerializerContext());
        var httpContext = new DefaultHttpContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.True(results.Disposed);
        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
    }

    private sealed class NoMetadataJsonSerializerContext : IJsonSerializerContext
    {
        public JsonSerializerOptions SerializerOptions { get; } = new();

        public JsonTypeInfo ResolveJsonTypeInfo(Type type) => throw new InvalidOperationException($"No metadata for {type}.");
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

    [Fact] // A2: the serializer flushes as it goes, so a late failure found the response started and ended it normally — a truncated body that looked complete
    public async Task ExecuteAsync_FailureAfterTheResponseStarted_AbortsTheConnection()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.True(lifetime.Aborted);
    }

    [Fact] // A2
    public async Task ExecuteAsync_FailureBeforeTheResponseStarted_Answers500()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
        Assert.False(lifetime.Aborted);
    }

    [Fact] // H1: the serializer's bytes reached the body writer before its first flush, so the 500 carried part of the page
    public async Task ExecuteAsync_FailureBeforeTheFirstFlush_Answers500WithoutPartOfThePage()
    {
        var sut = new AsyncPagedResult<int>(FailsAfterTheFirstItem(new InvalidOperationException("boom")).ToAsyncPagedEnumerable(Pagination.Create(10, 1, null, 2)), new TestJsonContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
        Assert.False(lifetime.Aborted);
        Assert.Equal(0, httpContext.Response.BodyWriter.UnflushedBytes);
        Assert.Equal(0, httpContext.Response.Body.Length);
    }

    [Fact] // H1: only HasStarted was checked, so bytes in the body writer but not flushed went out under the 500
    public async Task ExecuteAsync_FailureWithUnflushedBytesInTheBodyWriter_AbortsTheConnection()
    {
        var sut = new AsyncPagedResult<int>(FailsAfterTheFirstItem(new InvalidOperationException("boom")).ToAsyncPagedEnumerable(Pagination.Create(10, 1, null, 2)), new TestJsonContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: false);
        httpContext.Response.BodyWriter.Write("written, not flushed"u8);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.True(lifetime.Aborted);
        Assert.NotEqual(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
    }

    private static async IAsyncEnumerable<int> FailsAfterTheFirstItem(Exception failure)
    {
        yield return 1;
        await Task.CompletedTask;
        throw failure;
    }

    [Fact]
    public async Task ExecuteAsync_FailureBeforeTheResponseStarted_KeepsTheHeadersItDidNotWrite()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, _) = CreateContext(started: false);
        httpContext.Response.Headers["X-Correlation-Id"] = "correlation";

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal("correlation", httpContext.Response.Headers["X-Correlation-Id"]);
        Assert.Null(httpContext.Response.ContentType);
        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
    }

    [Fact] // A2: every OperationCanceledException was rethrown untouched, even one the request did not cause
    public async Task ExecuteAsync_CancellationNotCausedByTheRequest_Answers500()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(new OperationCanceledException()), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, _) = CreateContext(started: false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
    }

    [Fact] // A2 review focus: the client is gone; nothing is answered and the host handles the abort
    public async Task ExecuteAsync_RequestAborted_RethrowsWithoutAnswering()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(new OperationCanceledException()), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: true);
        lifetime.RequestAborted = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ExecuteAsync(httpContext));

        Assert.False(lifetime.Aborted);
    }

    [Fact] // final review: review focus 5 before the response started — no 500 for a client that is gone
    public async Task ExecuteAsync_RequestAbortedBeforeTheResponseStarted_IsNotAnswered500()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(new OperationCanceledException()), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: false);
        lifetime.RequestAborted = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal(StatusCodes.Status200OK, httpContext.Response.StatusCode);
        Assert.False(lifetime.Aborted);
    }

    private static (DefaultHttpContext Context, TrackingLifetimeFeature Lifetime) CreateContext(bool started)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();
        if (started)
        {
            httpContext.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        }

        TrackingLifetimeFeature lifetime = new();
        httpContext.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        return (httpContext, lifetime);
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private sealed class TrackingLifetimeFeature : IHttpRequestLifetimeFeature
    {
        public bool Aborted { get; private set; }

        public CancellationToken RequestAborted { get; set; }

        public void Abort() => Aborted = true;
    }
}

file sealed class FaultingAsyncPagedEnumerable<T>(Exception? exception = null) : IAsyncPagedEnumerable<T>
{
    public bool Disposed { get; private set; }

    public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => new FaultingAsyncPagedEnumerator<T>(exception);

    public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Pagination.FromTotalCount(10));

    public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) => this;

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return default;
    }
}

file sealed class FaultingAsyncPagedEnumerator<T>(Exception? exception) : IAsyncPagedEnumerator<T>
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
        => new(Task.FromException<bool>(exception ?? new InvalidOperationException("Enumeration failed")));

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
