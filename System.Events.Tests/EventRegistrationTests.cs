using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.RegistrationTestModel;

namespace System.Events.Tests;

/// <summary>
/// Registration of event types, consumers and enrichment.
/// <list type="bullet">
/// <item>A whole-assembly <c>AddXCacheTypeResolver</c> scan registered events under their CLR name, while
/// they are written under their <see cref="EventNameAttribute"/>: such events could not be read back. The
/// scan also threw on compiler-generated types.</item>
/// <item>Only sealed consumers were discovered: any other consumer was skipped without a word.</item>
/// <item>A generic consumer was registered as an open generic service that was never invoked.</item>
/// <item>Scanning twice registered every consumer twice, so each ran twice per event.</item>
/// <item>The enricher never saw the domain event wrapped by an integration event (generic classes are
/// invariant), so its correlation was lost.</item>
/// </list>
/// </summary>
public sealed class EventRegistrationTests
{
	[Fact]
	public void An_Event_With_A_Declared_Name_Should_Resolve_After_A_Whole_Assembly_Scan()
	{
		var services = new ServiceCollection();
		services.AddXCacheTypeResolver(typeof(RegistrationTestModel).Assembly);
		using ServiceProvider provider = services.BuildServiceProvider();

		ICacheTypeResolver resolver = provider.GetRequiredService<ICacheTypeResolver>();

		Assert.Equal("Registration.Tests.Named.v1", ((IEvent)new NamedEvent()).GetEventName());
		Assert.Equal(typeof(NamedEvent), resolver.Resolve("Registration.Tests.Named.v1"));
	}

	[Fact]
	public void A_Consumer_That_Is_Not_Sealed_Should_Be_Registered()
	{
		IServiceCollection services = new ServiceCollection().AddXEventConsumers(typeof(RegistrationTestModel).Assembly);

		Assert.Contains(services, d => d.ServiceType == typeof(IEventConsumer<AuditedEvent>) && d.ImplementationType == typeof(OpenConsumer));
		Assert.Contains(services, d => d.ServiceType == typeof(IEventConsumerWrapper) && d.ImplementationType == typeof(EventConsumerWrapper<AuditedEvent>));
	}

	[Fact]
	public void A_Generic_Consumer_Should_Be_Closed_Over_The_Events_It_Accepts()
	{
		IServiceCollection services = new ServiceCollection().AddXEventConsumers(typeof(RegistrationTestModel).Assembly);

		Assert.Contains(services, d => d.ServiceType == typeof(IEventConsumer<AuditedEvent>) && d.ImplementationType == typeof(AuditConsumer<AuditedEvent>));
		Assert.DoesNotContain(services, d => d.ImplementationType == typeof(AuditConsumer<>));

		// Its constraint admits integration events only.
		Assert.DoesNotContain(services, d => d.ServiceType == typeof(IEventConsumer<ParcelWeighed>) && d.ImplementationType is { IsGenericType: true } t
			&& t.GetGenericTypeDefinition() == typeof(AuditConsumer<>));
	}

	[Fact]
	public async Task A_Generic_Consumer_Should_Run_When_Its_Event_Is_Published()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumers(typeof(RegistrationTestModel).Assembly);
		services.AddSingleton(new List<Guid>());

		// The scan registers every consumer of the test assembly, including those of IIntegrationEvent,
		// which receive this event too.
		services.AddSingleton(new PublishingTestModel.Journal());
		services.AddXEventPublisher();
		await using ServiceProvider provider = services.BuildServiceProvider();

		var @event = new AuditedEvent();
		await provider.GetRequiredService<IEventPublisher>().PublishAsync(@event);

		Assert.Contains(@event.EventId, provider.GetRequiredService<List<Guid>>());
	}

	[Fact]
	public void Scanning_Twice_Should_Register_Each_Consumer_Once()
	{
		IServiceCollection services = new ServiceCollection()
			.AddXEventConsumers(typeof(RegistrationTestModel).Assembly)
			.AddXEventConsumers(typeof(RegistrationTestModel).Assembly);

		Assert.Single(services, d => d.ServiceType == typeof(IEventConsumer<AuditedEvent>) && d.ImplementationType == typeof(OpenConsumer));
		Assert.Single(services, d => d.ServiceType == typeof(IEventConsumerWrapper) && d.ImplementationType == typeof(EventConsumerWrapper<AuditedEvent>));
	}

	[Fact]
	public void The_Enricher_Should_Take_The_Identifiers_Of_The_Wrapped_Domain_Event()
	{
		var enricher = new IntegrationEventEnricher(new AsyncLocalCorrelationContextAccessor());
		var weighed = new ParcelWeighed { StreamId = Guid.NewGuid(), CorrelationId = "corr-1", CausationId = "cause-1" };

		ParcelWeighedIntegration enriched = enricher.Enrich(new ParcelWeighedIntegration(weighed));

		Assert.Equal("corr-1", enriched.CorrelationId);
		Assert.Equal("cause-1", enriched.CausationId);
	}
}

/// <summary>The types scanned by <see cref="EventRegistrationTests"/>.</summary>
public static class RegistrationTestModel
{
	[EventName("Registration.Tests.Named.v1")]
	public sealed record NamedEvent : IntegrationEvent;

	public sealed record AuditedEvent : IntegrationEvent;

	public sealed record ParcelWeighed : DomainEvent;

	public sealed record ParcelWeighedIntegration : IntegrationEvent<ParcelWeighed>
	{
		public ParcelWeighedIntegration(ParcelWeighed domainEvent) : base(domainEvent)
		{
		}
	}

	public class OpenConsumer : IEventConsumer<AuditedEvent>
	{
		public Task ConsumeAsync(AuditedEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	public sealed class AuditConsumer<TEvent>(List<Guid> audited) : IEventConsumer<TEvent>
		where TEvent : class, IIntegrationEvent
	{
		public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default)
		{
			lock (audited)
			{
				audited.Add(@event.EventId);
			}

			return Task.CompletedTask;
		}
	}
}
