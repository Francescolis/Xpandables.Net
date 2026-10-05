using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>
/// What a publish costs besides its consumers: nothing for an event nobody handles; one scope, from a factory resolved
/// once, for consumers published without an ambient scope.
/// </summary>
public sealed class PublishCostTests
{
	private sealed record Unhandled : EventBase;

	private sealed record Handled(string Value) : EventBase;

	private sealed class Recorder : IEventConsumer<Handled>
	{
		public List<IServiceProvider> Providers { get; } = [];

		public Task ConsumeAsync(Handled @event, CancellationToken cancellationToken = default)
		{
			Providers.Add(RequestScopeAccessor.Current!);
			return Task.CompletedTask;
		}
	}

	/// <summary>A provider that counts how many times the scope factory is asked for.</summary>
	private sealed class CountingProvider(IServiceProvider inner) : IServiceProvider
	{
		public int ScopeFactoryRequests { get; private set; }

		public object? GetService(Type serviceType)
		{
			if (serviceType == typeof(IServiceScopeFactory))
			{
				ScopeFactoryRequests++;
			}

			return inner.GetService(serviceType);
		}
	}

	[Fact]
	public async Task Publishing_an_event_nobody_handles_costs_nothing()
	{
		var registry = new StaticEventConsumerRegistry(new ServiceCollection().BuildServiceProvider());
		using var publisher = new EventPublisherSubscriber(registry);
		var unhandled = new Unhandled();
		await publisher.PublishAsync(unhandled);

		long before = GC.GetAllocatedBytesForCurrentThread();
		Task published = publisher.PublishAsync(unhandled);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.True(published.IsCompletedSuccessfully);
		await published;
		Assert.Equal(0, allocated);
	}

	[Fact]
	public async Task Consumers_published_without_a_scope_get_one_from_a_factory_resolved_once()
	{
		var recorder = new Recorder();
		ServiceProvider root = new ServiceCollection().AddSingleton<IEventConsumer<Handled>>(recorder).BuildServiceProvider();
		var provider = new CountingProvider(root);
		var wrapper = new EventConsumerWrapper<Handled>(provider);

		await wrapper.ConsumeAsync(new Handled("a"));
		await wrapper.ConsumeAsync(new Handled("b"));

		Assert.Equal(2, recorder.Providers.Count);
		Assert.NotSame(recorder.Providers[0], recorder.Providers[1]);
		Assert.Null(RequestScopeAccessor.Current);
		Assert.Equal(1, provider.ScopeFactoryRequests);
		await root.DisposeAsync();
	}
}
