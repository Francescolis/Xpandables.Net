namespace AspNetCore.Net.Tests;

using System.Net;
using System.Results;
using System.Threading.Tasks.Sources;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The result filter writes what a result holds and nothing more, without a state machine when the endpoint completes
/// at once, and hands a failed endpoint back to the pipeline as it is.
/// </summary>
public sealed class ResultFilterPassTests
{
	private static DefaultHttpContext Context()
	{
		var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
		context.SetEndpoint(new Endpoint(static _ => Task.CompletedTask, new EndpointMetadataCollection(), "orders"));
		return context;
	}

	private static ResultEndpointFilter Filter() => new(NullLoggerFactory.Instance);

	[Fact]
	public async Task HeaderWriter_ResultWithoutHeaders_CreatesNothing()
	{
		DefaultHttpContext context = Context();
		var writer = new ResultHeaderWriter();
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			Result result = Result.Success(42, HttpStatusCode.Created);
			long before = GC.GetAllocatedBytesForCurrentThread();
			Task writing = writer.WriteAsync(context, result);
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			await writing;
		}

		Assert.Equal(StatusCodes.Status201Created, context.Response.StatusCode);
		Assert.InRange(least, 0, 64);
	}

	[Fact]
	public async Task HeaderWriter_ResultWithHeaders_WritesThem()
	{
		DefaultHttpContext context = Context();

		await new ResultHeaderWriter().WriteAsync(context,
			Result.Created(42).WithHeader("X-Id", "7").WithLocation(new Uri("/orders/7", UriKind.Relative)));

		Assert.Equal("7", context.Response.Headers["X-Id"]);
		Assert.Equal("/orders/7", context.Response.Headers.Location);
	}

	[Fact]
	public async Task Filter_SynchronousEndpoint_ReturnsTheValue_AllocatingNothing()
	{
		DefaultHttpContext context = Context();
		ResultEndpointFilter filter = Filter();
		var invocation = new DefaultEndpointFilterInvocationContext(context);
		object value = new();
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			Result result = Result.Success(value);
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<object?> pending = filter.InvokeAsync(invocation, _ => ValueTask.FromResult<object?>(result));
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);

			Assert.True(pending.IsCompletedSuccessfully);
			Assert.Same(value, await pending);
		}

		Assert.InRange(least, 0, 64);
	}

	[Fact]
	public async Task Filter_AsynchronousEndpoint_ReturnsTheValue()
	{
		DefaultHttpContext context = Context();

		object? value = await Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(context), static async _ =>
		{
			await Task.Yield();
			return Result.Success("done").WithHeader("X-Id", "1");
		});

		Assert.Equal("done", value);
		Assert.Equal("1", context.Response.Headers["X-Id"]);
	}

	[Fact]
	public void Filter_FailedEndpoint_IsHandedBackAsItIs()
	{
		var boom = new InvalidOperationException("boom");

		ValueTask<object?> pending = Filter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(Context()), _ => ValueTask.FromException<object?>(boom));

		Assert.True(pending.IsFaulted);
		Exception thrown = Assert.Single(pending.AsTask().Exception!.InnerExceptions);
		Assert.Same(boom, thrown);

		// Never rethrown by the filter: no frame of it in the exception.
		Assert.Null(boom.StackTrace);
	}

	[Fact]
	public async Task Filter_Failure_IsWrittenAsProblemDetails()
	{
		DefaultHttpContext context = Context();
		context.Response.Body = new MemoryStream();

		object? value = await Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(context),
			static _ => ValueTask.FromResult<object?>(Result.Failure(HttpStatusCode.NotFound)));

		Assert.Same(Results.Empty, value);
		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
		Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Filter_EndpointCompletingWhileItIsLookedAt_IsWritten()
	{
		DefaultHttpContext context = Context();
		context.Response.Body = new MemoryStream();
		var endpoint = new CompletesAfterTheFirstLook(Result.Failure(HttpStatusCode.NotFound));

		object? value = await Filter().InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context), _ => new ValueTask<object?>(endpoint, 0));

		// The raw result would leave as a 200.
		Assert.Same(Results.Empty, value);
		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
	}

	/// <summary>An endpoint still running at the first look at its status and completed at the next one.</summary>
	private sealed class CompletesAfterTheFirstLook(object? result) : IValueTaskSource<object?>
	{
		private int _looks;

		public ValueTaskSourceStatus GetStatus(short token) =>
			_looks++ == 0 ? ValueTaskSourceStatus.Pending : ValueTaskSourceStatus.Succeeded;

		public object? GetResult(short token) => result;

		public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
			ThreadPool.QueueUserWorkItem(continuation.Invoke, state, preferLocal: false);
	}

	[Fact]
	public void Filter_CanceledEndpoint_IsHandedBackCanceled()
	{
		ValueTask<object?> pending = Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(Context()),
			static _ => ValueTask.FromCanceled<object?>(new CancellationToken(canceled: true)));

		Assert.True(pending.IsCanceled);
	}

	[Fact]
	public async Task Filter_AsynchronousEndpointThatFails_PropagatesItsException()
	{
		var boom = new InvalidOperationException("boom");

		InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(Context()), async _ =>
			{
				await Task.Yield();
				throw boom;
			}));

		Assert.Same(boom, thrown);
	}

	[Fact]
	public async Task Filter_HeaderWriterCompletingLater_ReturnsTheValueAfterIt()
	{
		var writer = new LaterHeaderWriter();
		var context = new DefaultHttpContext
		{
			RequestServices = new ServiceCollection().AddLogging().AddSingleton<IResultHeaderWriter>(writer).BuildServiceProvider(),
		};

		ValueTask<object?> pending = Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(context),
			static _ => ValueTask.FromResult<object?>(Result.Success("done")));

		Assert.False(pending.IsCompleted);
		writer.Complete();
		Assert.Equal("done", await pending);
	}

	[Fact]
	public async Task Filter_FailureWrittenLater_ReturnsEmptyAfterIt()
	{
		var problems = new LaterProblemDetailsService();
		DefaultHttpContext context = Context();

		ValueTask<object?> pending = new ResultEndpointFilter(NullLoggerFactory.Instance, problems).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			static _ => ValueTask.FromResult<object?>(Result.Failure(HttpStatusCode.Conflict)));

		Assert.False(pending.IsCompleted);
		problems.Complete();
		Assert.Same(Results.Empty, await pending);
		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
	}

	[Fact]
	public async Task Filter_LoggedFailureWithoutErrors_CreatesNoErrorsCollection()
	{
		DefaultHttpContext context = Context();
		context.Response.Body = new MemoryStream();
		Result failure = Result.Failure(HttpStatusCode.NotFound);

		_ = await new ResultEndpointFilter(new EnabledLoggerFactory()).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context), _ => ValueTask.FromResult<object?>(failure));

		Assert.Null(typeof(Result).GetField("_errors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
			.GetValue(failure));
	}

	private sealed class LaterHeaderWriter : IResultHeaderWriter
	{
		private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task WriteAsync(HttpContext context, Result result) => _written.Task;

		public void Complete() => _written.SetResult();
	}

	private sealed class LaterProblemDetailsService : IProblemDetailsService
	{
		private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public ValueTask WriteAsync(ProblemDetailsContext context) => new(_written.Task);

		public async ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
		{
			await _written.Task.ConfigureAwait(false);
			return true;
		}

		public void Complete() => _written.SetResult();
	}

	private sealed class EnabledLoggerFactory : Microsoft.Extensions.Logging.ILoggerFactory
	{
		public void AddProvider(Microsoft.Extensions.Logging.ILoggerProvider provider) { }

		public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new EnabledLogger();

		public void Dispose() { }

		private sealed class EnabledLogger : Microsoft.Extensions.Logging.ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

			public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
				Exception? exception, Func<TState, Exception?, string> formatter) => _ = formatter(state, exception);
		}
	}

	[Fact]
	public async Task Filter_OtherValue_PassesThrough()
	{
		object? value = await Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(Context()),
			static _ => ValueTask.FromResult<object?>("plain"));

		Assert.Equal("plain", value);
	}
}
