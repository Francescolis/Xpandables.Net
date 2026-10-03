using BenchmarkDotNet.Attributes;

namespace System.AsyncPaged.Benchmarks;

/// <summary>Enumerating every item: <see cref="IAsyncEnumerable{T}"/> against <see cref="IAsyncPagedEnumerable{T}"/>.</summary>
[MemoryDiagnoser]
public class ReadBenchmarks
{
	private Order[] _orders = null!;

	[Params(100, 10_000)]
	public int Count { get; set; }

	[GlobalSetup]
	public void Setup() => _orders = Orders.Create(Count);

	[Benchmark(Baseline = true)]
	public async Task<int> AsyncEnumerable()
	{
		int total = 0;
		await foreach (Order order in Orders.Stream(_orders).ConfigureAwait(false))
		{
			total += order.Quantity;
		}

		return total;
	}

	[Benchmark]
	public Task<int> AsyncPaged() => SumAsync(Orders.Paged(_orders));

	[Benchmark]
	public async Task<int> AsyncPagedWithPagination()
	{
		IAsyncPagedEnumerable<Order> paged = Orders.Paged(_orders);
		Pagination pagination = await paged.GetPaginationAsync().ConfigureAwait(false);
		return pagination.TotalCount.GetValueOrDefault() + await SumAsync(paged).ConfigureAwait(false);
	}

	[Benchmark]
	public Task<int> AsyncPagedPageAware() => SumAsync(Orders.Paged(_orders).WithStrategy(PaginationStrategy.PageAware));

	[Benchmark]
	public Task<int> AsyncPagedItemAware() => SumAsync(Orders.Paged(_orders).WithStrategy(PaginationStrategy.ItemAware));

	private static async Task<int> SumAsync(IAsyncPagedEnumerable<Order> paged)
	{
		int total = 0;
		await using (paged)
		{
			await foreach (Order order in paged)
			{
				total += order.Quantity;
			}
		}

		return total;
	}
}
