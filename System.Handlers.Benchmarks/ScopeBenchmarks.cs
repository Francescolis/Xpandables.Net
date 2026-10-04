using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Benchmarks;

/// <summary>One request in its own scope, as an HTTP request runs: the scope, the resolution and the call.</summary>
[MemoryDiagnoser]
public class ScopeBenchmarks
{
	private readonly GetOrder _request = new(1);
	private ServiceProvider _root = null!;

	[GlobalSetup]
	public void Setup() => _root = Container.Build();

	[GlobalCleanup]
	public ValueTask CleanupAsync() => _root.DisposeAsync();

	[Benchmark(Baseline = true)]
	public async Task<Order> HandlerInScope()
	{
		await using AsyncServiceScope scope = _root.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IRequestHandler<GetOrder, Order>>()
			.HandleAsync(_request).ConfigureAwait(false);
	}

	[Benchmark]
	public async Task<Order> MediatorInScope()
	{
		await using AsyncServiceScope scope = _root.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IMediator>()
			.SendAsync<GetOrder, Order>(_request).ConfigureAwait(false);
	}
}
