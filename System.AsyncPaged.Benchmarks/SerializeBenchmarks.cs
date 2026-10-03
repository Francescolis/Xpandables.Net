using System.IO.Pipelines;
using System.Text.Json;

using BenchmarkDotNet.Attributes;

namespace System.AsyncPaged.Benchmarks;

/// <summary>
/// Writing every item as JSON: a root array from <see cref="IAsyncEnumerable{T}"/> against
/// <c>{ "pagination": …, "items": [ … ] }</c> from <see cref="IAsyncPagedEnumerable{T}"/>.
/// </summary>
[MemoryDiagnoser]
public class SerializeBenchmarks
{
	private Order[] _orders = null!;
	private MemoryStream _output = null!;

	[Params(100, 10_000)]
	public int Count { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		_orders = Orders.Create(Count);
		_output = new MemoryStream(Count * 200);
	}

	[GlobalCleanup]
	public void Cleanup() => _output.Dispose();

	[Benchmark(Baseline = true)]
	public Task AsyncEnumerable()
	{
		_output.SetLength(0);
		return JsonSerializer.SerializeAsync(_output, Orders.Stream(_orders),
			BenchJsonContext.Default.IAsyncEnumerableOrder);
	}

	[Benchmark]
	public async Task AsyncPagedStream()
	{
		_output.SetLength(0);
		await using IAsyncPagedEnumerable<Order> paged = Orders.Paged(_orders);
		await JsonSerializer.SerializeAsyncPaged(_output, paged, BenchJsonContext.Default.Order).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task AsyncPagedPipeWriter()
	{
		_output.SetLength(0);
		await using IAsyncPagedEnumerable<Order> paged = Orders.Paged(_orders);
		PipeWriter writer = PipeWriter.Create(_output, new StreamPipeWriterOptions(leaveOpen: true));
		await JsonSerializer.SerializeAsyncPaged(writer, paged, BenchJsonContext.Default.Order).ConfigureAwait(false);
		await writer.CompleteAsync().ConfigureAwait(false);
	}
}
