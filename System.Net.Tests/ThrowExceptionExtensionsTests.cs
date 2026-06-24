namespace System.Tests;

public sealed class ThrowExceptionExtensionsTests
{
    [Fact]
    public void ThrowInvalidOperationException_Func_Success_ReturnsResult()
    {
		Func<int> func = () => 42;

        var result = func.ThrowInvalidOperationException();

        Assert.Equal(42, result);
    }

    [Fact]
    public void ThrowInvalidOperationException_Func_ThrowsInvalidOperationException_Rethrows()
    {
        Func<int> func = () => throw new InvalidOperationException("expected");

		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => func.ThrowInvalidOperationException());
        Assert.Equal("expected", ex.Message);
    }

    [Fact]
    public void ThrowInvalidOperationException_Func_ThrowsOtherException_WrapsInInvalidOperationException()
    {
        Func<int> func = () => throw new ArgumentException("bad arg");

		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => func.ThrowInvalidOperationException());
        Assert.IsType<ArgumentException>(ex.InnerException);
    }

    [Fact]
    public void ThrowInvalidOperationException_Func_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Func<int>)null!).ThrowInvalidOperationException());
    }

    [Fact]
    public void ThrowInvalidOperationException_TaskOfT_Success_ReturnsTask()
    {
		Task<string> task = Task.FromResult("done");

		Task<string> result = task.ThrowInvalidOperationException();

        Assert.Same(task, result);
    }

    [Fact]
    public void ThrowInvalidOperationException_TaskOfT_Faulted_ReturnsOriginalTask()
    {
		Task<string> task = Task.FromException<string>(new ArgumentException("fail"));

		Task<string> result = task.ThrowInvalidOperationException();

        Assert.Same(task, result);
    }

#pragma warning disable xUnit2014
    [Fact]
    public void ThrowInvalidOperationException_TaskOfT_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
        {
            ((Task<string>)null!).ThrowInvalidOperationException();
        });
    }
#pragma warning restore xUnit2014

    [Fact]
    public void ThrowInvalidOperationException_Task_Success_ReturnsTask()
    {
		Task task = Task.CompletedTask;

		Task result = task.ThrowInvalidOperationException();

        Assert.Same(task, result);
    }

    [Fact]
    public void ThrowInvalidOperationException_Task_Faulted_ReturnsOriginalTask()
    {
        var task = Task.FromException(new InvalidOperationException("already-iop"));

		Task result = task.ThrowInvalidOperationException();

        Assert.Same(task, result);
    }

    [Fact]
    public void ThrowInvalidOperationException_Task_FaultedWithOther_ReturnsOriginalTask()
    {
        var task = Task.FromException(new ArgumentNullException("param"));

		Task result = task.ThrowInvalidOperationException();

        Assert.Same(task, result);
    }

#pragma warning disable xUnit2014
    [Fact]
    public void ThrowInvalidOperationException_Task_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
        {
            ((Task)null!).ThrowInvalidOperationException();
        });
    }
#pragma warning restore xUnit2014
}
