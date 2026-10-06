using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

// XEC001: the consumers here are private and registered by hand, each test choosing the ones it measures.
#pragma warning disable XEC001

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

		public List<ScopedProbe> Probes { get; } = [];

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
	public async Task PublishAsync_WithoutAHandler_CompletesAtOnceAndAllocatesNothing()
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
	public async Task Wrapper_WithoutAnAmbientScope_ConsumesInAScopeOfItsOwn_FromAFactoryResolvedOnce()
	{
		var recorder = new Recorder();
		ServiceProvider root = new ServiceCollection()
			.AddSingleton(recorder)
			.AddScoped<ScopedProbe>()
			.AddScoped<IEventConsumer<Handled>, ProbeConsumer>()
			.BuildServiceProvider();
		var provider = new CountingProvider(root);
		var wrapper = new EventConsumerWrapper<Handled>(provider);

		await wrapper.ConsumeAsync(new Handled("a"));
		await wrapper.ConsumeAsync(new Handled("b"));

		Assert.Equal(2, recorder.Providers.Count);
		Assert.NotSame(recorder.Providers[0], recorder.Providers[1]);
		Assert.Equal(2, recorder.Probes.Count);
		Assert.All(recorder.Probes, probe => Assert.True(probe.Disposed));
		Assert.Null(RequestScopeAccessor.Current);
		Assert.Equal(1, provider.ScopeFactoryRequests);
		await root.DisposeAsync();
	}

	/// <summary>A scoped service: disposed with the scope the consumer ran in.</summary>
	private sealed class ScopedProbe : IAsyncDisposable
	{
		public bool Disposed { get; private set; }

		public ValueTask DisposeAsync()
		{
			Disposed = true;
			return default;
		}
	}

	private sealed class ProbeConsumer(ScopedProbe probe, Recorder recorder) : IEventConsumer<Handled>
	{
		public Task ConsumeAsync(Handled @event, CancellationToken cancellationToken = default)
		{
			recorder.Probes.Add(probe);
			return recorder.ConsumeAsync(@event, cancellationToken);
		}
	}
}
