using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Benchmarks;

/// <summary>What the built-in exception behavior and a pre- and a post-behavior add to a request.</summary>
[MemoryDiagnoser]
public class BuiltInBehaviorBenchmarks
{
	private readonly GetOrder _plain = new(1);
	private readonly GetGuardedOrder _guarded = new(1);
	private readonly GetAuditedOrder _audited = new(1);
	private ServiceProvider _root = null!;
	private AsyncServiceScope _scope;
	private IMediator _mediator = null!;

	[GlobalSetup]
	public void Setup()
	{
		_root = Container.Build();
		_scope = _root.CreateAsyncScope();
		_mediator = _scope.ServiceProvider.GetRequiredService<IMediator>();
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _scope.DisposeAsync().ConfigureAwait(false);
		await _root.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark(Baseline = true)]
	public ValueTask<Order> NoBehavior() => _mediator.SendAsync<GetOrder, Order>(_plain);

	[Benchmark]
	public ValueTask<Order> ExceptionBehavior() => _mediator.SendAsync<GetGuardedOrder, Order>(_guarded);

	[Benchmark]
	public ValueTask<Order> PreAndPostBehaviors() => _mediator.SendAsync<GetAuditedOrder, Order>(_audited);
}
