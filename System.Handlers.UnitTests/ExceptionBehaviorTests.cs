namespace System.Handlers.UnitTests;

public sealed class ExceptionBehaviorTests
{
    [Fact]
    public async Task HandleAsync_WhenNoException_ReturnsResponse()
    {
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>();

        var result = await behavior.HandleAsync(
            new ExceptionTestRequest(),
            () => ValueTask.FromResult("success"));

        Assert.Equal("success", result);
    }

    [Fact]
    public async Task HandleAsync_ExceptionWithHandler_DelegatesToHandler()
    {
        var handler = new TestExceptionHandler("handled");
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>(handler);

        var result = await behavior.HandleAsync(
            new ExceptionTestRequest(),
            () => throw new InvalidOperationException("fail"));

        Assert.Equal("handled", result);
    }

    [Fact]
    public async Task HandleAsync_ExceptionHandlerThrows_WrapsInAggregateException()
    {
        var handler = new ThrowingExceptionHandler();
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>(handler);

		AggregateException ex = await Assert.ThrowsAsync<AggregateException>(() =>
            behavior.HandleAsync(
                new ExceptionTestRequest(),
                () => throw new InvalidOperationException("original")).AsTask());

        Assert.Equal(2, ex.InnerExceptions.Count);
        Assert.IsType<AccessViolationException>(ex.InnerExceptions[0]);
        Assert.IsType<InvalidOperationException>(ex.InnerExceptions[1]);
    }

    [Fact]
    public async Task HandleAsync_NoExceptionHandler_ThrowsOriginalException()
    {
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.HandleAsync(
                new ExceptionTestRequest(),
                () => throw new InvalidOperationException("original")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_DoesNotCatchArgumentNullException()
    {
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(
                new ExceptionTestRequest(),
                () => throw new ArgumentNullException("param")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NullRequest_ThrowsArgumentNullException()
    {
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(null!, () => ValueTask.FromResult("ok")).AsTask());
    }

    [Fact]
    public async Task HandleAsync_NullNextHandler_ThrowsArgumentNullException()
    {
        var behavior = new ExceptionBehavior<ExceptionTestRequest, string>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            behavior.HandleAsync(new ExceptionTestRequest(), null!).AsTask());
    }
}

public sealed record ExceptionTestRequest : IRequest<string>;

public sealed class TestExceptionHandler(string response) : IRequestHandlerException<ExceptionTestRequest, string>
{
    public ValueTask<string> HandleAsync(ExceptionTestRequest request, Exception exception, CancellationToken ct)
        => ValueTask.FromResult(response);
}

public sealed class ThrowingExceptionHandler : IRequestHandlerException<ExceptionTestRequest, string>
{
    public ValueTask<string> HandleAsync(ExceptionTestRequest request, Exception exception, CancellationToken ct)
        => throw new AccessViolationException("handler_error");
}
