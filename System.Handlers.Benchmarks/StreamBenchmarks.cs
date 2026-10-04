using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Benchmarks;

/// <summary>Enumerating a stream and a paged stream: the handler's sequence directly, and through <see cref="IMediator"/>.</summary>
[MemoryDiagnoser]
public class StreamBenchmarks
{
	private ServiceProvider _root = null!;
	private AsyncServiceScope _scope;
	private IMediator _mediator = null!;
	private IStreamRequestHandler<ListOrders, Order> _streamHandler = null!;
	private IStreamPagedRequestHandler<PageOrders, Order> _pagedHandler = null!;
	private ListOrders _list = null!;
	private PageOrders _page = null!;

	[Params(100, 10_000)]
	public int Count { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		_root = Container.Build();
		_scope = _root.CreateAsyncScope();
		_mediator = _scope.ServiceProvider.GetRequiredService<IMediator>();
		_streamHandler = _scope.ServiceProvider.GetRequiredService<IStreamRequestHandler<ListOrders, Order>>();
		_pagedHandler = _scope.ServiceProvider.GetRequiredService<IStreamPagedRequestHandler<PageOrders, Order>>();
		_list = new ListOrders(Count);
		_page = new PageOrders(Count);
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _scope.DisposeAsync().ConfigureAwait(false);
		await _root.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark(Baseline = true)]
	public Task<int> StreamHandler() => CountAsync(_streamHandler.HandleAsync(_list));

	[Benchmark]
	public Task<int> StreamMediator() => CountAsync(_mediator.CreateStreamAsync<ListOrders, Order>(_list));

	[Benchmark]
	public async Task<int> PagedHandler()
	{
		await using IAsyncPagedEnumerable<Order> paged = _pagedHandler.HandleAsync(_page);
		return await CountAsync(paged).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task<int> PagedMediator()
	{
		await using IAsyncPagedEnumerable<Order> paged = _mediator.CreateStreamPagedAsync<PageOrders, Order>(_page);
		return await CountAsync(paged).ConfigureAwait(false);
	}

	private static async Task<int> CountAsync(IAsyncEnumerable<Order> orders)
	{
		int count = 0;
		await foreach (Order order in orders.ConfigureAwait(false))
		{
			count += order.Id;
		}

		return count;
	}
}
