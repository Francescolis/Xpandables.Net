namespace System.Handlers.Tests;

public sealed class ExceptionBehaviorTests
{
    [Fact]
    public async Task HandleAsync_NullRequest_ThrowsArgumentNullException()
    {
        var behavior = new ExceptionBehavior<ExceptionRequest, string>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(null!, () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NullNextHandler_ThrowsArgumentNullException()
    {
        var behavior = new ExceptionBehavior<ExceptionRequest, string>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(new ExceptionRequest(), null!).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NoException_ReturnsResponse()
    {
        var behavior = new ExceptionBehavior<ExceptionRequest, string>();

        string result = await behavior.HandleAsync(
            new ExceptionRequest(),
            () => ValueTask.FromResult("success"));

        Assert.Equal("success", result);
    }

    [Fact]
    public async Task HandleAsync_ExceptionWithHandler_DelegatesToHandler()
    {
        var handler = new FakeExceptionHandler("handled");
        var behavior = new ExceptionBehavior<ExceptionRequest, string>(handler);

        string result = await behavior.HandleAsync(
            new ExceptionRequest(),
            () => throw new InvalidOperationException("fail"));

        Assert.Equal("handled", result);
    }

    [Fact]
    public async Task HandleAsync_ExceptionHandlerThrows_PropagatesItsException()
    {
        var handler = new ThrowingExceptionHandler();
        var behavior = new ExceptionBehavior<ExceptionRequest, string>(handler);

        await Assert.ThrowsAsync<AccessViolationException>(() =>
            behavior.HandleAsync(
                new ExceptionRequest(),
                () => throw new InvalidOperationException("original")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NoExceptionHandler_ThrowsOriginalException()
    {
        var behavior = new ExceptionBehavior<ExceptionRequest, string>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.HandleAsync(
                new ExceptionRequest(),
                () => throw new InvalidOperationException("original")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_DoesNotCatchArgumentNullException()
    {
        var behavior = new ExceptionBehavior<ExceptionRequest, string>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(
                new ExceptionRequest(),
                () => throw new ArgumentNullException("param")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_ExceptionHandlerThrowsArgumentNullException_DoesNotWrap()
    {
        var handler = new ThrowingArgumentNullHandler();
        var behavior = new ExceptionBehavior<ExceptionRequest, string>(handler);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(
                new ExceptionRequest(),
                () => throw new InvalidOperationException("original")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_CancellationInHandler_DoesNotCatchOperationCanceledException()
    {
        var behavior = new ExceptionBehavior<ExceptionRequest, string>();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            behavior.HandleAsync(
                new ExceptionRequest(),
                () => throw new OperationCanceledException()).AsTask());
    }

    [Fact]
    public async Task HandleAsync_ExceptionHandlerReceivesOriginalException()
    {
        Exception? captured = null;
        var handler = new CapturingExceptionHandler(e => captured = e);
        var behavior = new ExceptionBehavior<ExceptionRequest, string>(handler);
        var original = new InvalidOperationException("test_exception");

        await behavior.HandleAsync(
            new ExceptionRequest(),
            () => throw original);

        Assert.Same(original, captured);
    }

    [Fact]
    public async Task HandleAsync_ExceptionHandlerReceivesRequest()
    {
        ExceptionRequest? capturedRequest = null;
        var handler = new CapturingExceptionHandler(onRequest: r => capturedRequest = r);
        var behavior = new ExceptionBehavior<ExceptionRequest, string>(handler);
        var request = new ExceptionRequest();

        await behavior.HandleAsync(
            request,
            () => throw new InvalidOperationException("fail"));

        Assert.Same(request, capturedRequest);
    }
}

/// <summary>
/// The paged variant wraps a stream whose pagination comes from elsewhere (a repository's COUNT, a
/// remote page header). The wrapper must forward that pagination and stream the items: counting
/// what it enumerated turned a page of 20 out of 200 into "20 in total, no next page", and every
/// consumer trusting the metadata stopped after the first page.
/// </summary>
public sealed class PagedExceptionBehaviorTests
{
    [Fact]
    public async Task HandleAsync_ForwardsTheSourcePagination()
    {
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>();
        int paginationCalls = 0;
        IAsyncPagedEnumerable<string> source = AsyncPagedEnumerable.Create(
            Items("a", "b", "c"),
            _ =>
            {
                paginationCalls++;
                return ValueTask.FromResult(Pagination.Create(pageSize: 3, currentPage: 2, totalCount: 200));
            });

        IAsyncPagedEnumerable<string> paged = behavior.HandleAsync(new PagedExceptionRequest(), () => source);
        Pagination pagination = await paged.GetPaginationAsync();

        Assert.Equal(200, pagination.TotalCount);
        Assert.Equal(2, pagination.CurrentPage);
        Assert.Equal(3, pagination.PageSize);
        Assert.True(pagination.HasNextPage);
        Assert.Equal(1, paginationCalls);
        Assert.Equal(["a", "b", "c"], await paged.ToListAsync());
    }

    [Fact]
    public async Task HandleAsync_DoesNotMaterializeTheStreamToPaginate()
    {
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>();
        int yielded = 0;

        async IAsyncEnumerable<string> Counting()
        {
            for (int i = 0; i < 3; i++)
            {
                yielded++;
                yield return i.ToString(Globalization.CultureInfo.InvariantCulture);
                await Task.Yield();
            }
        }

        IAsyncPagedEnumerable<string> source = AsyncPagedEnumerable.Create(
            Counting(),
            _ => ValueTask.FromResult(Pagination.Create(pageSize: 3, currentPage: 1, totalCount: 9)));

        IAsyncPagedEnumerable<string> paged = behavior.HandleAsync(new PagedExceptionRequest(), () => source);
        Pagination pagination = await paged.GetPaginationAsync();

        Assert.Equal(9, pagination.TotalCount);
        Assert.Equal(0, yielded);
    }

    [Fact]
    public async Task HandleAsync_FactoryThrows_RecoversOneItemAndSaysSo()
    {
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>(new FakePagedExceptionHandler("recovered"));

        IAsyncPagedEnumerable<string> paged = behavior.HandleAsync(
            new PagedExceptionRequest(),
            () => throw new InvalidOperationException("fail"));

        Assert.Equal(["recovered"], await paged.ToListAsync());
        Pagination pagination = await paged.GetPaginationAsync();
        Assert.Equal(1, pagination.TotalCount);
        Assert.False(pagination.HasNextPage);
    }

    [Fact] // the HTTP writer asks the pagination first: a failed COUNT must be recovered like the items are
    public async Task HandleAsync_PaginationFails_RecoversOneItemAndSaysSo()
    {
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>(new FakePagedExceptionHandler("recovered"));
        IAsyncPagedEnumerable<string> source = AsyncPagedEnumerable.Create(
            Failing("db down (reader)"),
            _ => ValueTask.FromException<Pagination>(new InvalidOperationException("db down (count)")));

        IAsyncPagedEnumerable<string> paged = behavior.HandleAsync(new PagedExceptionRequest(), () => source);
        Pagination pagination = await paged.GetPaginationAsync();

        Assert.Equal(1, pagination.TotalCount);
        Assert.False(pagination.HasNextPage);
        Assert.Equal(["recovered"], await paged.ToListAsync());
    }

    [Fact]
    public async Task HandleAsync_PaginationCancelledByTheRequest_IsNotRecovered()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>(new FakePagedExceptionHandler("recovered"));
        IAsyncPagedEnumerable<string> source = AsyncPagedEnumerable.Create(
            Items("a"),
            _ => ValueTask.FromException<Pagination>(new OperationCanceledException(cts.Token)));

        IAsyncPagedEnumerable<string> paged = behavior.HandleAsync(new PagedExceptionRequest(), () => source, cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => paged.GetPaginationAsync());
    }

    [Fact]
    public async Task HandleAsync_PaginationFailsWithoutHandler_Propagates()
    {
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>();
        IAsyncPagedEnumerable<string> source = AsyncPagedEnumerable.Create(
            Items("a"),
            _ => ValueTask.FromException<Pagination>(new InvalidOperationException("db down (count)")));

        IAsyncPagedEnumerable<string> paged = behavior.HandleAsync(new PagedExceptionRequest(), () => source);

        await Assert.ThrowsAsync<InvalidOperationException>(() => paged.GetPaginationAsync());
    }

    [Fact]
    public void HandleAsync_FactoryThrowsWithoutHandler_ThrowsAtTheCall()
    {
        var behavior = new PagedExceptionBehavior<PagedExceptionRequest, string>();

        Assert.Throws<InvalidOperationException>(() => behavior.HandleAsync(
            new PagedExceptionRequest(),
            () => throw new InvalidOperationException("fail")));
    }

    private static async IAsyncEnumerable<string> Items(params string[] values)
    {
        foreach (string value in values)
        {
            yield return value;
            await Task.Yield();
        }
    }
    private static async IAsyncEnumerable<string> Failing(string message)
    {
        await Task.Yield();
        throw new InvalidOperationException(message);
#pragma warning disable CS0162 // the iterator needs a yield to be one
        yield break;
#pragma warning restore CS0162
    }
}

public sealed record PagedExceptionRequest : IStreamPagedRequest<string>;

public sealed class FakePagedExceptionHandler(string response) : IRequestHandlerException<PagedExceptionRequest, string>
{
    public ValueTask<string> HandleAsync(PagedExceptionRequest request, Exception exception, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(response);
}

public sealed record ExceptionRequest : IRequest<string>;

public sealed class FakeExceptionHandler(string response) : IRequestHandlerException<ExceptionRequest, string>
{
    public ValueTask<string> HandleAsync(ExceptionRequest request, Exception exception, CancellationToken ct)
        => ValueTask.FromResult(response);
}

public sealed class ThrowingExceptionHandler : IRequestHandlerException<ExceptionRequest, string>
{
    public ValueTask<string> HandleAsync(ExceptionRequest request, Exception exception, CancellationToken ct)
        => throw new AccessViolationException("handler_error");
}

public sealed class ThrowingArgumentNullHandler : IRequestHandlerException<ExceptionRequest, string>
{
    public ValueTask<string> HandleAsync(ExceptionRequest request, Exception exception, CancellationToken ct)
        => throw new ArgumentNullException("param");
}

public sealed class CapturingExceptionHandler(
    Action<Exception>? onException = null,
    Action<ExceptionRequest>? onRequest = null)
    : IRequestHandlerException<ExceptionRequest, string>
{
    public ValueTask<string> HandleAsync(ExceptionRequest request, Exception exception, CancellationToken ct)
    {
        onException?.Invoke(exception);
        onRequest?.Invoke(request);
        return ValueTask.FromResult("captured");
    }
}
