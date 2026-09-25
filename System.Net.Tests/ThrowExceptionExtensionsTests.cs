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
	public async Task ThrowInvalidOperationException_TaskOfT_Success_ReturnsResult()
	{
		Task<string> task = Task.FromResult("done");

		string result = await task.ThrowInvalidOperationException();

		Assert.Equal("done", result);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_TaskOfT_FaultedWithOther_WrapsInInvalidOperationException()
	{
		Task<string> task = Task.FromException<string>(new ArgumentException("fail"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.Equal("fail", ex.Message);
		Assert.IsType<ArgumentException>(ex.InnerException);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_TaskOfT_FaultedWithInvalidOperation_Rethrows()
	{
		Task<string> task = Task.FromException<string>(new InvalidOperationException("already-iop"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.Equal("already-iop", ex.Message);
		Assert.Null(ex.InnerException);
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
	public async Task ThrowInvalidOperationException_Task_Success_Completes()
	{
		Task task = Task.CompletedTask;

		Task result = task.ThrowInvalidOperationException();
		await result;

		Assert.True(result.IsCompletedSuccessfully);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_Task_FaultedWithInvalidOperation_Rethrows()
	{
		var task = Task.FromException(new InvalidOperationException("already-iop"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.Equal("already-iop", ex.Message);
		Assert.Null(ex.InnerException);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_Task_FaultedWithOther_WrapsInInvalidOperationException()
	{
		var task = Task.FromException(new ArgumentNullException("param"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.IsType<ArgumentNullException>(ex.InnerException);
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

	[Fact]
	public void ThrowInvalidOperationException_Func_Cancelled_IsNotWrapped() =>
		Assert.Throws<OperationCanceledException>(() =>
			((Func<int>)(() => throw new OperationCanceledException())).ThrowInvalidOperationException());

	[Fact]
	public async Task ThrowInvalidOperationException_TaskOfT_Cancelled_IsNotWrapped() =>
		await Assert.ThrowsAsync<TaskCanceledException>(
			() => Task.FromCanceled<int>(new CancellationToken(true)).ThrowInvalidOperationException());

	[Fact]
	public async Task ThrowInvalidOperationException_Task_Cancelled_IsNotWrapped() =>
		await Assert.ThrowsAsync<TaskCanceledException>(
			() => Task.FromCanceled(new CancellationToken(true)).ThrowInvalidOperationException());
}
