using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Benchmarks;

/// <summary>
/// One request inside an existing scope: the handler called directly, the handler resolved from the scope, and
/// <see cref="IMediator"/> (typed, untyped, void) with 0, 1 or 3 pass-through behaviors.
/// </summary>
[MemoryDiagnoser]
public class SendBenchmarks
{
	private readonly GetOrder _request = new(1);
	private readonly TouchOrder _touch = new(1);
	private ServiceProvider _root = null!;
	private AsyncServiceScope _scope;
	private IMediator _mediator = null!;
	private IRequestHandler<GetOrder, Order> _handler = null!;

	[Params(0, 1, 3)]
	public int Behaviors { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		_root = Container.Build(Behaviors);
		_scope = _root.CreateAsyncScope();
		_mediator = _scope.ServiceProvider.GetRequiredService<IMediator>();
		_handler = _scope.ServiceProvider.GetRequiredService<IRequestHandler<GetOrder, Order>>();
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _scope.DisposeAsync().ConfigureAwait(false);
		await _root.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark(Baseline = true)]
	public ValueTask<Order> Handler() => _handler.HandleAsync(_request);

	[Benchmark]
	public ValueTask<Order> ResolvedHandler() =>
		_scope.ServiceProvider.GetRequiredService<IRequestHandler<GetOrder, Order>>().HandleAsync(_request);

	[Benchmark]
	public ValueTask<Order> Mediator() => _mediator.SendAsync<GetOrder, Order>(_request);

	[Benchmark]
	public ValueTask<Order> MediatorUntyped() => _mediator.SendAsync((IRequest<Order>)_request);

	[Benchmark]
	public ValueTask MediatorVoid() => _mediator.SendAsync(_touch);
}
