#pragma warning disable XEC001 // the private nested consumer fixtures are registered by hand, not by the generator

using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace System.Events.Tests;

/// <summary>The event registrations: whatever their order, each service is the one asked for, once.</summary>
public sealed class EventRegistrationTests
{
	private static readonly ServiceProviderOptions Strict = new() { ValidateScopes = true, ValidateOnBuild = false };

	[Fact]
	public async Task EventBus_ThenPublisher_DomainEventsReachTheInProcessPublisher()
	{
		var services = new ServiceCollection();
		services.AddXEventBus<StubBus>();
		services.AddXEventPublisher();
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();
		await publisher.PublishAsync(new Counted { StreamId = Guid.CreateVersion7() });

		Assert.IsType<EventPublisherSubscriber>(publisher);
	}

	[Fact]
	public void Subscriber_Alone_Resolves()
	{
		var services = new ServiceCollection();
		services.AddXEventSubscriber();
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.NotNull(provider.GetRequiredService<IEventSubscriber>());
	}

	[Fact]
	public void Subscriber_ThenADynamicPublisher_UsesTheDynamicRegistry()
	{
		var services = new ServiceCollection();
		services.AddXEventSubscriber();
		services.AddXEventPublisher(EventRegistryMode.Dynamic);
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.IsType<DynamicEventConsumerRegistry>(provider.GetRequiredService<IEventConsumerRegistry>());
	}

	[Fact]
	public void Composite_WithoutAPublisher_Resolves()
	{
		var services = new ServiceCollection();
		services.AddXEventBus<StubBus>();
		services.AddXCompositeEventPublisher();
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.IsType<CompositeEventPublisher>(provider.GetRequiredService<IEventPublisher>());
	}

	[Fact]
	public async Task Composite_KeepsACustomPublisher()
	{
		var custom = new RecordingPublisher();
		var services = new ServiceCollection();
		services.AddSingleton<IEventPublisher>(custom);
		services.AddXCompositeEventPublisher();
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new Counted { StreamId = Guid.CreateVersion7() });

		Assert.Single(custom.Published);
	}

	[Fact]
	public void ExplicitPublisher_WinsOverTheDefault()
	{
		var services = new ServiceCollection();
		services.AddSingleton<RecordingPublisher>();
		services.AddXEventPublisher();
		services.AddXEventPublisher<RecordingPublisher>();
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.IsType<RecordingPublisher>(provider.GetRequiredService<IEventPublisher>());
		Assert.IsType<EventPublisherSubscriber>(provider.GetRequiredService<IEventSubscriber>());
	}

	[Fact]
	public void InboxConsumer_AFactory_ReplacesTheConsumer_TheBehaviorStaysSingle()
	{
		var services = new ServiceCollection();
		services.AddXInboxEventConsumer<Shipped, ShippedConsumer>();
		services.AddXInboxEventConsumer<Shipped, ShippedConsumer>(_ => new ShippedConsumer("factory"));
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumer<Shipped>));
		Assert.Equal("factory", provider.GetRequiredService<ShippedConsumer>().Source);
	}

	[Fact]
	public void InboxConsumer_AFactoryThroughTheDirectRegistration_Throws() =>
		Assert.Throws<InvalidOperationException>(() =>
			new ServiceCollection().AddXEventConsumer<Shipped, ShippedConsumer>(_ => new ShippedConsumer("factory")));

	[Fact]
	public void ConsumerFactory_ForABaseConsumer_KeepsADerivedOne()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumer<Counted, SpecialCountedConsumer>(_ => new SpecialCountedConsumer());
		services.AddXEventConsumer<Counted, CountedConsumer>(_ => new CountedConsumer());

		Assert.Equal(2, services.Count(descriptor => descriptor.ServiceType == typeof(IEventConsumer<Counted>)));
	}

	[Fact]
	public void Consumer_RegisteredAgainAfterADecoration_StaysSingle()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumer<Counted, CountedConsumer>(null);
		services.XTryDecorate<IEventConsumer<Counted>>((inner, _) => inner);
		services.AddXEventConsumer<Counted, CountedConsumer>(null);
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.Single(provider.GetServices<IEventConsumer<Counted>>());
	}

	[Fact]
	public void Converters_KeepAConverterRegisteredBefore_AndRegisterOnce()
	{
		var services = new ServiceCollection();
		services.AddXEventConverter<DataEventOutbox, IIntegrationEvent, OutboxConverter>();
		services.AddXEventConverters();
		int once = services.Count(descriptor => descriptor.ServiceType == typeof(IEventConverter));
		services.AddXEventConverters();
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		Assert.IsType<OutboxConverter>(provider.GetRequiredService<IEventConverter<DataEventOutbox, IIntegrationEvent>>());
		Assert.Equal(once, services.Count(descriptor => descriptor.ServiceType == typeof(IEventConverter)));
	}

	[Fact]
	public void SchedulerHealthCheck_Twice_RegistersItOnce_FromTheContainer()
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddXScheduler();
		services.AddXSchedulerHealthCheck();
		services.AddXSchedulerHealthCheck();
		using ServiceProvider provider = services.BuildServiceProvider(Strict);

		HealthCheckRegistration registration = Assert.Single(
			provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations,
			registration => registration.Name == "scheduler");
		Assert.Same(provider.GetRequiredService<SchedulerHealthCheck>(), registration.Factory(provider));
	}

	private sealed record Counted : DomainEvent;

	private sealed record Shipped : IntegrationEvent;

	private class CountedConsumer : IEventConsumer<Counted>
	{
		public Task ConsumeAsync(Counted @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	private sealed class SpecialCountedConsumer : CountedConsumer;

	private sealed class ShippedConsumer(string source) : IEventConsumer<Shipped>, IInboxConsumer
	{
		public ShippedConsumer() : this("container")
		{
		}

		public string Source { get; } = source;

		public string Consumer => "shipped";

		public Task ConsumeAsync(Shipped @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	private sealed class StubBus : IEventBus
	{
		public Task PublishAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	private sealed class RecordingPublisher : IEventPublisher
	{
		public List<IEvent> Published { get; } = [];

		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent
		{
			Published.Add(@event);
			return Task.CompletedTask;
		}
	}

	private sealed class OutboxConverter : IEventConverter<DataEventOutbox, IIntegrationEvent>
	{
		public DataEventOutbox ConvertEventToData(IIntegrationEvent @event) => throw new NotSupportedException();

		public IIntegrationEvent ConvertDataToEvent(DataEventOutbox @event) => throw new NotSupportedException();
	}
}
