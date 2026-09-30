using BenchmarkDotNet.Attributes;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Benchmarks;

/// <summary>Publishing one event to in-process subscribers (of its type and of an interface) and one DI consumer.</summary>
[MemoryDiagnoser]
public class PublishBenchmarks
{
	private readonly BenchEvent _event = new();
	private EventPublisherSubscriber _publisher = null!;
	private ServiceProvider _provider = null!;

	[Params(1, 5, 20)]
	public int Subscribers { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumer<BenchEvent, BenchConsumer>(factory: null);
		_provider = services.BuildServiceProvider();
		_publisher = new EventPublisherSubscriber(new StaticEventConsumerRegistry(_provider));
		for (int i = 0; i < Subscribers; i++)
		{
			int index = i;
			_publisher.Subscribe<BenchEvent>(_ => GC.KeepAlive(index));
			_publisher.Subscribe<IEvent>(_ => GC.KeepAlive(index));
		}
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_publisher.Dispose();
		_provider.Dispose();
	}

	[Benchmark]
	public Task Publish() => _publisher.PublishAsync(_event);
}

public sealed record BenchEvent : EventBase;

public sealed class BenchConsumer : IEventConsumer<BenchEvent>
{
	public Task ConsumeAsync(BenchEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
