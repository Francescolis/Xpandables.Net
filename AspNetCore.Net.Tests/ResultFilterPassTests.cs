namespace AspNetCore.Net.Tests;

using System.Net;
using System.Results;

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
			Result.Success(42).WithHeader("X-Id", "7").WithLocation(new Uri("/orders/7", UriKind.Relative)));

		Assert.Equal("7", context.Response.Headers["X-Id"]);
		Assert.Equal("/orders/7", context.Response.Headers.Location);
	}

	[Fact]
	public async Task Filter_SynchronousEndpoint_ReturnsTheValueWithoutAStateMachine()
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
	public async Task Filter_OtherValue_PassesThrough()
	{
		object? value = await Filter().InvokeAsync(new DefaultEndpointFilterInvocationContext(Context()),
			static _ => ValueTask.FromResult<object?>("plain"));

		Assert.Equal("plain", value);
	}
}
