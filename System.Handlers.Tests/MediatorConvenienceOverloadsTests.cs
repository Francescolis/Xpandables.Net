using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Tests for the convenience overload methods in the Mediator class.
/// These methods allow sending requests by specifying only the response type,
/// relying on runtime type discovery through the IRequestProvider.
/// </summary>
public sealed class MediatorConvenienceOverloadsTests
{
	[Fact]
	public async Task SendAsync_WithConvenienceOverload_ResolvesAndDispatchesToHandler()
	{
		ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IRequest<string> request = new ConvenienceTestRequest("hello");
		var result = await mediator.SendAsync(request);

		Assert.Equal("Processed:hello", result);
	}

	[Fact]
	public async Task SendAsync_WithConvenienceOverload_NullRequest_ThrowsArgumentNullException()
	{
		ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		await Assert.ThrowsAsync<ArgumentNullException>(() =>
			mediator.SendAsync<string>((IRequest<string>)null!).AsTask());
	}

	[Fact]
	public async Task SendAsync_WithConvenienceOverload_UnregisteredRequestType_ThrowsInvalidOperationException()
	{
		ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IRequest<string> unregisteredRequest = new UnregisteredRequest("data");

		var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			mediator.SendAsync(unregisteredRequest).AsTask());

		Assert.Contains("No handler registered", ex.Message);
	}

	[Fact]
	public async Task CreateStreamAsync_WithConvenienceOverload_ResolvesAndDispatchesToStreamHandler()
	{
		ServiceProvider provider = BuildStreamProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IStreamRequest<int> request = new ConvenienceStreamTestRequest(3);
		var items = new List<int>();

		await foreach (var item in mediator.CreateStreamAsync(request))
		{
			items.Add(item);
		}

		Assert.Equal(new[] { 1, 2, 3 }, items);
	}

	[Fact]
	public async Task CreateStreamAsync_WithConvenienceOverload_NullRequest_ThrowsArgumentNullException()
	{
		ServiceProvider provider = BuildStreamProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		await Assert.ThrowsAsync<ArgumentNullException>(() =>
			mediator.CreateStreamAsync<int>((IStreamRequest<int>)null!).FirstAsync().AsTask());
	}

	[Fact]
	public async Task CreateStreamAsync_WithConvenienceOverload_UnregisteredRequestType_ThrowsInvalidOperationException()
	{
		ServiceProvider provider = BuildStreamProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IStreamRequest<int> unregisteredRequest = new UnregisteredStreamRequest(5);

		var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			mediator.CreateStreamAsync(unregisteredRequest).FirstAsync().AsTask());

		Assert.Contains("No stream handler registered", ex.Message);
	}

	[Fact]
	public async Task CreateStreamPagedAsync_WithConvenienceOverload_ResolvesAndDispatchesToPagedStreamHandler()
	{
		ServiceProvider provider = BuildPagedStreamProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IStreamPagedRequest<string> request = new ConveniencePagedStreamTestRequest(2);
		var items = new List<string>();

		await foreach (var page in mediator.CreateStreamPagedAsync(request))
		{
			items.AddRange(page);
		}

		Assert.Equal(new[] { "page1-item1", "page1-item2", "page2-item1", "page2-item2" }, items);
	}

	[Fact]
	public async Task CreateStreamPagedAsync_WithConvenienceOverload_NullRequest_ThrowsArgumentNullException()
	{
		ServiceProvider provider = BuildPagedStreamProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		await Assert.ThrowsAsync<ArgumentNullException>(() =>
			mediator.CreateStreamPagedAsync<string>((IStreamPagedRequest<string>)null!).FirstAsync().AsTask());
	}

	[Fact]
	public async Task CreateStreamPagedAsync_WithConvenienceOverload_UnregisteredRequestType_ThrowsInvalidOperationException()
	{
		ServiceProvider provider = BuildPagedStreamProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IStreamPagedRequest<string> unregisteredRequest = new UnregisteredPagedStreamRequest(3);

		var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			mediator.CreateStreamPagedAsync(unregisteredRequest).FirstAsync().AsTask());

		Assert.Contains("No paged stream handler registered", ex.Message);
	}

	[Fact]
	public async Task MultipleConvenienceRequests_WithDifferentTypes_DispatchCorrectly()
	{
		ServiceProvider provider = BuildMultiTypeProvider();

		// Debug: Verify resolvers are registered
		var resolvers = provider.GetServices<IRequestResolver>().ToList();
		Assert.NotEmpty(resolvers);

		IMediator mediator = provider.GetRequiredService<IMediator>();

		// Test request 1
		IRequest<string> request1 = new ConvenienceTestRequest("first");
		var result1 = await mediator.SendAsync(request1);
		Assert.Equal("Processed:first", result1);

		// Test request 2
		IRequest<int> request2 = new ConvenienceIntTestRequest(42);
		var result2 = await mediator.SendAsync(request2);
		Assert.Equal(42 * 2, result2);
	}

	[Fact] // through a covariant view the handler exists, for another response type: the error says so
	public async Task SendAsync_ThroughCovariantView_NamesTheRegisteredResponseType()
	{
		ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		IRequest<object> request = new ConvenienceTestRequest("hello");
		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => mediator.SendAsync(request).AsTask());

		Assert.DoesNotContain("No handler registered", exception.Message, StringComparison.Ordinal);
		Assert.Contains(typeof(string).FullName!, exception.Message, StringComparison.Ordinal);
	}

	private static ServiceProvider BuildProvider()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<ConvenienceTestRequest, string, ConvenienceTestHandler>();
		return services.BuildServiceProvider();
	}

	private static ServiceProvider BuildStreamProvider()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXStreamRequestHandler<ConvenienceStreamTestRequest, int, ConvenienceStreamTestHandler>();
		return services.BuildServiceProvider();
	}

	private static ServiceProvider BuildPagedStreamProvider()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXStreamPagedRequestHandler<ConveniencePagedStreamTestRequest, string, ConveniencePagedStreamTestHandler>();
		return services.BuildServiceProvider();
	}

	private static ServiceProvider BuildMultiTypeProvider()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<ConvenienceTestRequest, string, ConvenienceTestHandler>();
		services.AddXRequestHandler<ConvenienceIntTestRequest, int, ConvenienceIntTestHandler>();
		return services.BuildServiceProvider();
	}
}

// Test request types for convenience overloads
public sealed record ConvenienceTestRequest(string Value) : IRequest<string>;

public sealed record ConvenienceIntTestRequest(int Value) : IRequest<int>;

public sealed record UnregisteredRequest(string Data) : IRequest<string>;

public sealed record ConvenienceStreamTestRequest(int Count) : IStreamRequest<int>;

public sealed record UnregisteredStreamRequest(int Value) : IStreamRequest<int>;

public sealed record ConveniencePagedStreamTestRequest(int PageCount) : IStreamPagedRequest<string>;

public sealed record UnregisteredPagedStreamRequest(int Value) : IStreamPagedRequest<string>;

// Test handler implementations
public sealed class ConvenienceTestHandler : IRequestHandler<ConvenienceTestRequest, string>
{
	public ValueTask<string> HandleAsync(ConvenienceTestRequest request, CancellationToken ct)
		=> ValueTask.FromResult($"Processed:{request.Value}");
}

public sealed class ConvenienceIntTestHandler : IRequestHandler<ConvenienceIntTestRequest, int>
{
	public ValueTask<int> HandleAsync(ConvenienceIntTestRequest request, CancellationToken ct)
		=> ValueTask.FromResult(request.Value * 2);
}

public sealed class ConvenienceStreamTestHandler : IStreamRequestHandler<ConvenienceStreamTestRequest, int>
{
	public async IAsyncEnumerable<int> HandleAsync(ConvenienceStreamTestRequest request, [EnumeratorCancellation] CancellationToken ct)
	{
		for (int i = 1; i <= request.Count; i++)
		{
			yield return i;
		}
	}
}

public sealed class ConveniencePagedStreamTestHandler : IStreamPagedRequestHandler<ConveniencePagedStreamTestRequest, string>
{
	public IAsyncPagedEnumerable<string> HandleAsync(ConveniencePagedStreamTestRequest request, CancellationToken ct)
	{
		return AsyncPagedEnumerable.Create(GenerateItems(request.PageCount, ct));
	}

	private static async IAsyncEnumerable<string> GenerateItems(int pageCount, [EnumeratorCancellation] CancellationToken ct)
	{
		for (int page = 1; page <= pageCount; page++)
		{
			yield return $"page{page}-item1";
			yield return $"page{page}-item2";
		}
	}
}
