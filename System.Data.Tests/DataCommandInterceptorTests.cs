namespace System.Data.Tests;

public sealed class DataCommandInterceptorTests
{
    private readonly DataCommandInterceptor _interceptor = new();
    private readonly DataCommandContext _context = new(
        "SELECT 1",
        [],
        DataCommandOperationType.Reader,
        "TestEntity");

    [Fact]
    public void CommandExecutingAsync_Should_Return_CompletedTask()
    {
        var result = _interceptor.CommandExecutingAsync(_context);
        Assert.Equal(ValueTask.CompletedTask, result);
    }

    [Fact]
    public void CommandExecutedAsync_Should_Return_CompletedTask()
    {
        var result = _interceptor.CommandExecutedAsync(_context, TimeSpan.Zero, 1);
        Assert.Equal(ValueTask.CompletedTask, result);
    }

    [Fact]
    public void CommandFailedAsync_Should_Return_CompletedTask()
    {
        var result = _interceptor.CommandFailedAsync(_context, TimeSpan.Zero, new InvalidOperationException("test"));
        Assert.Equal(ValueTask.CompletedTask, result);
    }

    [Fact]
    public void Default_Instance_Should_Be_Singleton()
    {
        Assert.Same(DataCommandInterceptor.Default, DataCommandInterceptor.Default);
    }

    [Fact]
    public void Default_Instance_Should_Be_DataCommandInterceptor()
    {
        Assert.IsType<DataCommandInterceptor>(DataCommandInterceptor.Default);
    }

    [Fact]
    public async Task CommandExecutingAsync_With_Null_Context_Should_Not_Throw()
    {
        var ex = await Record.ExceptionAsync(() => _interceptor.CommandExecutingAsync(default).AsTask());
        Assert.Null(ex);
    }

    [Fact]
    public void CommandExecutedAsync_With_Negative_Duration_Should_Not_Throw()
    {
        var result = _interceptor.CommandExecutedAsync(_context, TimeSpan.FromMilliseconds(-1), null);
        Assert.Equal(ValueTask.CompletedTask, result);
    }

    [Fact]
    public async Task Interceptor_Methods_Should_Be_Callable_Multiple_Times()
    {
        for (int i = 0; i < 10; i++)
        {
            await _interceptor.CommandExecutingAsync(_context);
            await _interceptor.CommandExecutedAsync(_context, TimeSpan.FromMilliseconds(i), i);
            await _interceptor.CommandFailedAsync(_context, TimeSpan.Zero, new Exception());
        }
    }

    [Fact]
    public void CommandExecutingAsync_With_CancellationToken_Should_Not_Throw()
    {
        var result = _interceptor.CommandExecutingAsync(_context, CancellationToken.None);
        Assert.Equal(ValueTask.CompletedTask, result);
    }
}
