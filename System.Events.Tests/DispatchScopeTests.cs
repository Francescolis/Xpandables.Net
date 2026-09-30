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
