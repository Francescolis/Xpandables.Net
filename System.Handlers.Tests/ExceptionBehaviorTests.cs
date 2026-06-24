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
    public async Task HandleAsync_ExceptionHandlerThrows_WrapsInAggregateException()
    {
        var handler = new ThrowingExceptionHandler();
        var behavior = new ExceptionBehavior<ExceptionRequest, string>(handler);

		AggregateException ex = await Assert.ThrowsAsync<AggregateException>(() =>
            behavior.HandleAsync(
                new ExceptionRequest(),
                () => throw new InvalidOperationException("original")).AsTask());

        Assert.Equal(2, ex.InnerExceptions.Count);
        Assert.IsType<AccessViolationException>(ex.InnerExceptions[0]);
        Assert.IsType<InvalidOperationException>(ex.InnerExceptions[1]);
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
