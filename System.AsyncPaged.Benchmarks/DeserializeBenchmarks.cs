using System.IO.Pipelines;
using System.Text.Json;

using BenchmarkDotNet.Attributes;

namespace System.AsyncPaged.Benchmarks;

/// <summary>
/// Reading every item from JSON: <c>DeserializeAsyncEnumerable</c> of a root array against
/// <c>DeserializeAsyncPagedEnumerable</c> of <c>{ "pagination": …, "items": [ … ] }</c> and of the same root array.
/// </summary>
[MemoryDiagnoser]
public class DeserializeBenchmarks
{
	private byte[] _array = null!;
	private byte[] _paged = null!;

	[Params(100, 10_000)]
	public int Count { get; set; }

	[GlobalSetup]
	public async Task SetupAsync()
	{
		Order[] orders = Orders.Create(Count);
		_array = JsonSerializer.SerializeToUtf8Bytes(orders, BenchJsonContext.Default.OrderArray);

		using var output = new MemoryStream();
		await using IAsyncPagedEnumerable<Order> paged = Orders.Paged(orders);
		await JsonSerializer.SerializeAsyncPaged(output, paged, BenchJsonContext.Default.Order).ConfigureAwait(false);
		_paged = output.ToArray();
	}

	[Benchmark(Baseline = true)]
	public async Task<int> AsyncEnumerable()
	{
		int total = 0;
		await foreach (Order? order in JsonSerializer.DeserializeAsyncEnumerable(new MemoryStream(_array),
			BenchJsonContext.Default.Order).ConfigureAwait(false))
		{
			total += order!.Quantity;
		}

		return total;
	}

	[Benchmark]
	public Task<int> AsyncPagedStream() =>
		SumAsync(JsonSerializer.DeserializeAsyncPagedEnumerable(new MemoryStream(_paged), BenchJsonContext.Default.Order));

	[Benchmark]
	public Task<int> AsyncPagedRootArray() =>
		SumAsync(JsonSerializer.DeserializeAsyncPagedEnumerable(new MemoryStream(_array), topLevelValues: true,
			BenchJsonContext.Default.Order));

	[Benchmark]
	public async Task<int> AsyncPagedPipeReader()
	{
		PipeReader reader = PipeReader.Create(new MemoryStream(_paged));
		int total = await SumAsync(JsonSerializer.DeserializeAsyncPagedEnumerable(reader, BenchJsonContext.Default.Order))
			.ConfigureAwait(false);
		await reader.CompleteAsync().ConfigureAwait(false);
		return total;
	}

	[Benchmark]
	public async Task<int> AsyncPagedWithPagination()
	{
		IAsyncPagedEnumerable<Order?> paged =
			JsonSerializer.DeserializeAsyncPagedEnumerable(new MemoryStream(_paged), BenchJsonContext.Default.Order);
		Pagination pagination = await paged.GetPaginationAsync().ConfigureAwait(false);
		return pagination.TotalCount.GetValueOrDefault() + await SumAsync(paged).ConfigureAwait(false);
	}

	private static async Task<int> SumAsync(IAsyncPagedEnumerable<Order?> paged)
	{
		int total = 0;
		await using (paged)
		{
			await foreach (Order? order in paged)
			{
				total += order!.Quantity;
			}
		}

		return total;
	}
}
