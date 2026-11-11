using System.Diagnostics.CodeAnalysis;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.Generated;
using System.Events.IntegrationEvents;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Events.Tests;

public sealed class EventsReflectionFreeTests
{
	[Fact]
	public void Library_HasNoTrimmingOrDynamicCodeRequirement()
	{
		const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

		string[] annotated = [.. typeof(IEvent).Assembly.GetTypes()
			.SelectMany(type => type.GetMethods(All).Cast<MemberInfo>().Concat(type.GetConstructors(All)).Append(type))
			.Where(member => member.IsDefined(typeof(RequiresUnreferencedCodeAttribute)) || member.IsDefined(typeof(RequiresDynamicCodeAttribute)))
			.Select(member => member is Type type ? type.FullName! : $"{member.DeclaringType}.{member.Name}")];

		Assert.Empty(annotated);
	}

	[Fact]
	public void AddXIntegrationEventConsumer_ResolvesTheInboxBehaviorOverTheConsumer()
	{
		var services = new ServiceCollection();
		services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
		services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
		services.AddSingleton<IInboxStore>(new NoInboxStore());
		services.AddXIntegrationEventConsumer<InboxProbeEvent, InboxProbeConsumer>();
		using ServiceProvider provider = services.BuildServiceProvider();

		IEventConsumer<InboxProbeEvent> consumer = provider.GetRequiredService<IEventConsumer<InboxProbeEvent>>();

		Assert.IsType<InboxEventConsumerBehavior<InboxProbeEvent, InboxProbeConsumer>>(consumer);
		Assert.Contains(provider.GetServices<IEventConsumerWrapper>(), wrapper => wrapper is EventConsumerWrapper<InboxProbeEvent>);
	}

	[Fact]
	public void Aggregate_AppliesATypedHandler_AndRejectsAnUnhandledEvent()
	{
		var counter = new ProbeCounter();
		Guid id = Guid.CreateVersion7();

		counter.Increment(id);
		counter.Increment(id);

		Assert.Equal(2, counter.Count);
		Assert.Throws<InvalidOperationException>(() => counter.Unhandled(id));
	}

	[Fact]
	public void GeneratedRegistration_RegistersTheAssemblyConsumers_AndWrapsTheInboxOnes()
	{
		var services = new ServiceCollection();

		services.AddXSystemEventsTestsEventConsumers();

		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IEventConsumer<InboxProbeEvent>)
			&& descriptor.ImplementationType == typeof(InboxEventConsumerBehavior<InboxProbeEvent, InboxProbeConsumer>));
		Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.ContainsGenericParameters);
	}

	private sealed class NoInboxStore : IInboxStore
	{
		public Task<InboxReceiveResult> ReceiveAsync(IIntegrationEvent @event, string consumer, TimeSpan? visibilityTimeout = default, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public Task CompleteAsync(CancellationToken cancellationToken, params CompletedInboxEvent[] events) => throw new NotSupportedException();

		public Task FailAsync(CancellationToken cancellationToken, params FailedInboxEvent[] failures) => throw new NotSupportedException();

		public Task ReleaseAsync(CancellationToken cancellationToken, params ReleasedInboxEvent[] events) => throw new NotSupportedException();
	}
}

public sealed record InboxProbeEvent : IntegrationEvent;

public sealed class InboxProbeConsumer : IEventConsumer<InboxProbeEvent>, IInboxConsumer
{
	public string Consumer => "probe";

	public Task ConsumeAsync(InboxProbeEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed record ProbeCounted : DomainEvent;

public sealed record ProbeIgnored : DomainEvent;

public sealed class ProbeCounter : Aggregate, IAggregateFactory<ProbeCounter>
{
	public ProbeCounter() => On<ProbeCounted>(_ => Count++);

	public int Count { get; private set; }

	public static ProbeCounter Create(CreateArgs args) => new();

	public void Increment(Guid id) => AppendEvent(new ProbeCounted { StreamId = id });

	public void Unhandled(Guid id) => AppendEvent(new ProbeIgnored { StreamId = id });
}
