using System.Collections.Concurrent;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>Without an ambient scope, one publish resolves all its consumers in one scope.</summary>
public sealed class DispatchScopeTests
{
	[Fact]
	public async Task BaseAndDerivedConsumers_OfOnePublish_ShareTheirScope()
	{
		var services = new ServiceCollection();
		services.AddSingleton<ScopeLog>();
		services.AddScoped<ScopeProbe>();
		services.AddXEventPublisher();
		services.AddXEventConsumer<BaseEvent, BaseProbeConsumer>(factory: null);
		services.AddXEventConsumer<DerivedEvent, DerivedProbeConsumer>(factory: null);
		await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new DerivedEvent());

		ScopeLog log = provider.GetRequiredService<ScopeLog>();
		Assert.Equal(2, log.Probes.Count);
		Assert.Single(log.Probes.Distinct());
	}

	[Fact]
	public async Task DynamicConsumersOnly_OpenNoScope()
	{
		var registry = new DynamicEventConsumerRegistry();
		var consumed = new ConcurrentQueue<IEvent>();
		registry.Register<BaseEvent>([new Recording<BaseEvent>(consumed)]);
		registry.Register<DerivedEvent>([new Recording<DerivedEvent>(consumed)]);
		await using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
		var scopes = new CountingScopeFactory(provider.GetRequiredService<IServiceScopeFactory>());
		using var publisher = new EventPublisherSubscriber(registry, scopes);

		await publisher.PublishAsync(new DerivedEvent());

		Assert.Equal(2, consumed.Count);
		Assert.Equal(0, scopes.Created);
	}

#pragma warning disable XEC001 // private test doubles, registered by hand: the generated registration cannot name them
	private sealed class Recording<TEvent>(ConcurrentQueue<IEvent> consumed) : IEventConsumer<TEvent>
		where TEvent : class, IEvent
	{
		public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default)
		{
			consumed.Enqueue(@event);
			return Task.CompletedTask;
		}
	}
#pragma warning restore XEC001

	private sealed class CountingScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
	{
		public int Created { get; private set; }

		public IServiceScope CreateScope()
		{
			Created++;
			return inner.CreateScope();
		}
	}

	public sealed class ScopeLog
	{
		public ConcurrentQueue<ScopeProbe> Probes { get; } = new();
	}

	public sealed class ScopeProbe;

	public sealed class BaseProbeConsumer(ScopeLog log, ScopeProbe probe) : IEventConsumer<BaseEvent>
	{
		public Task ConsumeAsync(BaseEvent @event, CancellationToken cancellationToken = default)
		{
			log.Probes.Enqueue(probe);
			return Task.CompletedTask;
		}
	}

	public sealed class DerivedProbeConsumer(ScopeLog log, ScopeProbe probe) : IEventConsumer<DerivedEvent>
	{
		public Task ConsumeAsync(DerivedEvent @event, CancellationToken cancellationToken = default)
		{
			log.Probes.Enqueue(probe);
			return Task.CompletedTask;
		}
	}
}
