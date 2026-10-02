using System.Collections.Concurrent;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>Publishing through the composite, the shared subscriber, batches, scopes and polymorphic consumers.</summary>
public sealed class PublishingBehaviorTests
{
	private static readonly ServiceProviderOptions Strict = new() { ValidateScopes = true };

	[Fact]
	public async Task Composite_WithEventBus_PublishesADomainEventToTheInProcessPublisherOnly()
	{
		var bus = new RecordingBus();
		var services = new ServiceCollection();
		services.AddXEventPublisher();
		services.AddSingleton<IEventBus>(bus);
		services.AddXEventBus<RecordingBus>();
		services.AddXCompositeEventPublisher();
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		bool handled = false;
		provider.GetRequiredService<IEventSubscriber>().Subscribe<ProbeCounted>(_ => handled = true);

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new ProbeCounted { StreamId = Guid.CreateVersion7() });
		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new InboxProbeEvent());

		Assert.True(handled);
		Assert.IsType<InboxProbeEvent>(Assert.Single(bus.Published));
	}

	[Fact]
	public async Task EventSubscriber_AndCompositePublisher_ShareOneInstance()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IEventConsumerRegistry, StaticEventConsumerRegistry>();
		services.AddXEventSubscriber();
		services.AddXCompositeEventPublisher();
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		bool handled = false;
		provider.GetRequiredService<IEventSubscriber>().Subscribe<ProbeCounted>(_ => handled = true);

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new ProbeCounted { StreamId = Guid.CreateVersion7() });

		Assert.True(handled);
	}

	[Fact]
	public async Task PublishMany_PublishesInOrder_OneAfterAnother()
	{
		var publisher = new SlowFirstPublisher();
		IEvent[] events = [new ProbeCounted { StreamId = Guid.CreateVersion7() }, new ProbeCounted { StreamId = Guid.CreateVersion7() }];

		await publisher.PublishAsync(events);

		Assert.Equal(["start 0", "end 0", "start 1", "end 1"], publisher.Log);
	}

	[Fact]
	public async Task Consumer_WithoutAnAmbientScope_IsResolvedInANewScope()
	{
		var services = new ServiceCollection();
		services.AddXEventPublisher();
		services.AddScoped<ScopedProbe>();
		services.AddXEventConsumer<ProbeCounted, ScopedConsumer>(factory: null);
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new ProbeCounted { StreamId = Guid.CreateVersion7() });

		Assert.Equal(1, ScopedProbe.Disposed);
	}

	[Fact]
	public async Task BaseTypeAndInterfaceConsumers_AreInvoked_MostDerivedFirst_Once()
	{
		await using ServiceProvider provider = BuildPolymorphic(out DispatchLog log);

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new OrderPlacedProbe());

		Assert.Equal(["placed", "base", "interface"], log.Entries);
	}

	[Fact]
	public async Task PolymorphicWrappers_ConcurrentFirstPublish_DispatchOnce()
	{
		await using ServiceProvider provider = BuildPolymorphic(out DispatchLog log);
		IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();

		await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => publisher.PublishAsync(new OrderPlacedProbe()))));

		Assert.Equal(20, log.Entries.Count(entry => entry == "placed"));
		Assert.Equal(20, log.Entries.Count(entry => entry == "base"));
	}

	[Fact]
	public async Task Enricher_TakesCorrelationFromTheWrappedDomainEvent()
	{
		var services = new ServiceCollection();
		services.AddXEventContextAccessor();
		services.AddXIntegrationEventEnricher();
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		var wrapped = new WrappedCounted(new ProbeCounted { StreamId = Guid.CreateVersion7(), CorrelationId = "c-1", CausationId = "k-1" });

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		WrappedCounted enriched = scope.ServiceProvider.GetRequiredService<IIntegrationEventEnricher>().Enrich(wrapped);

		Assert.Equal("c-1", enriched.CorrelationId);
		Assert.Equal("k-1", enriched.CausationId);
	}

	[Fact]
	public async Task SyncSubscriberThatThrows_DoesNotStopTheOthers()
	{
		var log = new DispatchLog();
		var services = new ServiceCollection();
		services.AddXEventPublisher();
		services.AddSingleton(log);
		services.AddXEventConsumer<ProbeCounted, LoggingCountedConsumer>(factory: null);
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		IEventSubscriber subscriber = provider.GetRequiredService<IEventSubscriber>();
		subscriber.Subscribe<ProbeCounted>(_ => throw new InvalidOperationException("sync failure"));
		subscriber.Subscribe<ProbeCounted>((_, _) =>
		{
			log.Entries.Enqueue("async");
			return Task.CompletedTask;
		});

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			provider.GetRequiredService<IEventPublisher>().PublishAsync(new ProbeCounted { StreamId = Guid.CreateVersion7() }));

		Assert.Contains("async", log.Entries);
		Assert.Contains("consumer", log.Entries);
	}

	private static ServiceProvider BuildPolymorphic(out DispatchLog log)
	{
		log = new DispatchLog();
		var services = new ServiceCollection();
		services.AddXEventPublisher();
		services.AddSingleton(log);
		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(factory: null);
		services.AddXEventConsumer<OrderEventBase, BaseConsumer>(factory: null);
		services.AddXEventConsumer<IIntegrationEvent, InterfaceConsumer>(factory: null);
		return services.BuildServiceProvider(Strict);
	}
}

/// <summary>The batch-4 review's M8: the factory overload of AddXEventConsumer added a descriptor on every call.</summary>
public sealed class EventConsumerRegistrationIdempotenceTests
{
	[Fact]
	public void AddXEventConsumer_SameConsumerTwice_WithOrWithoutAFactory_RegistersOnce()
	{
		var services = new ServiceCollection();

		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(_ => new PlacedConsumer(new DispatchLog()));
		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(_ => new PlacedConsumer(new DispatchLog()));
		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(factory: null);

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumer<OrderPlacedProbe>));
	}

	[Fact] // final review I3: a factory registered after the generated (type) registration of its consumer is used
	public void AddXEventConsumer_FactoryAfterATypeRegistration_ReplacesIt()
	{
		var services = new ServiceCollection();
		Func<IServiceProvider, PlacedConsumer> factory = _ => new PlacedConsumer(new DispatchLog());

		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(factory: null);
		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(factory);

		ServiceDescriptor descriptor = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumer<OrderPlacedProbe>));
		Assert.Same(factory, descriptor.ImplementationFactory);
	}

	[Fact] // final review M6: two consumers of one event, each with its factory, are both kept
	public void AddXEventConsumer_TwoConsumersWithFactories_AreBothKept()
	{
		var services = new ServiceCollection();

		services.AddXEventConsumer<OrderPlacedProbe, PlacedConsumer>(_ => new PlacedConsumer(new DispatchLog()));
		services.AddXEventConsumer<OrderPlacedProbe, OtherPlacedConsumer>(_ => new OtherPlacedConsumer());

		Assert.Equal(2, services.Count(descriptor => descriptor.ServiceType == typeof(IEventConsumer<OrderPlacedProbe>)));
	}

	[Fact] // final review M1: a factory typed as the interface names no consumer: it is added, not refused
	public void AddXEventConsumer_FactoryTypedAsTheInterface_IsAdded()
	{
		var services = new ServiceCollection();

		services.AddXEventConsumer<OrderPlacedProbe, IEventConsumer<OrderPlacedProbe>>(_ => new OtherPlacedConsumer());
		services.AddXEventConsumer<OrderPlacedProbe, IEventConsumer<OrderPlacedProbe>>(_ => new PlacedConsumer(new DispatchLog()));

		Assert.Equal(2, services.Count(descriptor => descriptor.ServiceType == typeof(IEventConsumer<OrderPlacedProbe>)));
	}

	internal sealed class OtherPlacedConsumer : IEventConsumer<OrderPlacedProbe>
	{
		public Task ConsumeAsync(OrderPlacedProbe @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
	}
}

public sealed class DispatchLog
{
	public ConcurrentQueue<string> Entries { get; } = new();
}

public abstract record OrderEventBase : IntegrationEvent;

public sealed record OrderPlacedProbe : OrderEventBase;

public sealed class PlacedConsumer(DispatchLog log) : IEventConsumer<OrderPlacedProbe>
{
	public Task ConsumeAsync(OrderPlacedProbe @event, CancellationToken cancellationToken = default)
	{
		log.Entries.Enqueue("placed");
		return Task.CompletedTask;
	}
}

public sealed class BaseConsumer(DispatchLog log) : IEventConsumer<OrderEventBase>
{
	public Task ConsumeAsync(OrderEventBase @event, CancellationToken cancellationToken = default)
	{
		log.Entries.Enqueue("base");
		return Task.CompletedTask;
	}
}

public sealed class InterfaceConsumer(DispatchLog log) : IEventConsumer<IIntegrationEvent>
{
	public Task ConsumeAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default)
	{
		log.Entries.Enqueue("interface");
		return Task.CompletedTask;
	}
}

public sealed class LoggingCountedConsumer(DispatchLog log) : IEventConsumer<ProbeCounted>
{
	public Task ConsumeAsync(ProbeCounted @event, CancellationToken cancellationToken = default)
	{
		log.Entries.Enqueue("consumer");
		return Task.CompletedTask;
	}
}

public sealed class ScopedProbe : IDisposable
{
	private static int s_disposed;

	public static int Disposed => Volatile.Read(ref s_disposed);

	public void Dispose() => Interlocked.Increment(ref s_disposed);
}

public sealed class ScopedConsumer(ScopedProbe probe) : IEventConsumer<ProbeCounted>
{
	public Task ConsumeAsync(ProbeCounted @event, CancellationToken cancellationToken = default)
	{
		GC.KeepAlive(probe);
		return Task.CompletedTask;
	}
}

public sealed record WrappedCounted : IntegrationEvent<ProbeCounted>
{
	public WrappedCounted(ProbeCounted domainEvent)
		: base(domainEvent)
	{
	}
}

public sealed class RecordingBus : IEventBus
{
	public ConcurrentQueue<IIntegrationEvent> Published { get; } = new();

	public Task PublishAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default)
	{
		Published.Enqueue(@event);
		return Task.CompletedTask;
	}
}

internal sealed class SlowFirstPublisher : IEventPublisher
{
	private int _next;

	public ConcurrentQueue<string> Log { get; } = new();

	public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
		where TEvent : class, IEvent
	{
		int index = Interlocked.Increment(ref _next) - 1;
		Log.Enqueue($"start {index}");
		await Task.Delay(index == 0 ? 50 : 0, cancellationToken);
		Log.Enqueue($"end {index}");
	}
}
