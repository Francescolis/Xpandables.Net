using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

/// <summary>
/// Publishing one event, path by path, against calling its consumer directly: no handler at all, one delegate
/// subscriber, one DI consumer without an ambient scope (a scope per publish) and inside one.
/// </summary>
[MemoryDiagnoser]
public class PublishPathBenchmarks
{
	private readonly Deposited _event = new() { StreamId = Guid.CreateVersion7(), Amount = 1m };
	private readonly Unhandled _unhandled = new();
	private readonly NoopDepositConsumer _consumer = new();
	private ServiceProvider _provider = null!;
	private AsyncServiceScope _scope;
	private EventPublisherSubscriber _empty = null!;
	private EventPublisherSubscriber _delegates = null!;
	private EventPublisherSubscriber _consumers = null!;

	[GlobalSetup]
	public void Setup()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumer<Deposited, NoopDepositConsumer>(factory: null);
		_provider = services.BuildServiceProvider();
		_scope = _provider.CreateAsyncScope();

		_empty = new EventPublisherSubscriber(new StaticEventConsumerRegistry(new ServiceCollection().BuildServiceProvider()));
		_delegates = new EventPublisherSubscriber(new StaticEventConsumerRegistry(new ServiceCollection().BuildServiceProvider()));
		_delegates.Subscribe<Deposited>(_ => { });
		_consumers = new EventPublisherSubscriber(new StaticEventConsumerRegistry(_provider));
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		_empty.Dispose();
		_delegates.Dispose();
		_consumers.Dispose();
		await _scope.DisposeAsync().ConfigureAwait(false);
		await _provider.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark(Baseline = true)]
	public Task ConsumerCalledDirectly() => _consumer.ConsumeAsync(_event);

	[Benchmark]
	public Task NoHandler() => _empty.PublishAsync(_unhandled);

	[Benchmark]
	public Task OneDelegateSubscriber() => _delegates.PublishAsync(_event);

	[Benchmark]
	public Task OneConsumerWithoutAmbientScope() => _consumers.PublishAsync(_event);

	/// <summary>Ten publishes in one ambient scope, as the aggregate store and the scheduler run them; per publish.</summary>
	[Benchmark(OperationsPerInvoke = 10)]
	public async Task OneConsumerInAmbientScope()
	{
		using IDisposable ambient = RequestScopeAccessor.BeginScope(_scope.ServiceProvider);
		for (int i = 0; i < 10; i++)
		{
			await _consumers.PublishAsync(_event).ConfigureAwait(false);
		}
	}
}

public sealed record Unhandled : EventBase;
