/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Events;
using System.Events.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.Integration;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for registering event store and outbox store services with an <see
/// cref="IServiceCollection"/> in applications using the XEvent and Outbox patterns.
/// </summary>
/// <remarks>These extension methods simplify the configuration of event sourcing and outbox services by
/// registering default or custom implementations with the dependency injection container. Use these methods to add
/// support for event storage and outbox processing in your application's service pipeline.</remarks>
public static class IEventExtensions
{
	/// <summary>
	/// Adds the event types one assembly contributes, and registers the <see cref="EventTypeRegistry"/> that merges every
	/// contribution unless a registry is already registered.
	/// </summary>
	/// <remarks>The generated <c>AddX{Assembly}CacheTypes()</c> of each project (package Xpandables.Generators) calls it
	/// with the project's own events, internal ones included: each project that declares events calls its own. Calling
	/// it twice for the same <see cref="EventTypeRegistration.Source"/> adds nothing. Resolving the registry throws
	/// <see cref="ArgumentException"/> when two contributions claim one name or alias (<c>XCT001</c> and <c>XCT003</c>
	/// report it at compile time in a project that sees both).</remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="registration">The contribution of one assembly.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXEventTypes(this IServiceCollection services, EventTypeRegistration registration)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(registration);

		if (!services.Any(descriptor => descriptor.ServiceType == typeof(EventTypeRegistration)
			&& !descriptor.IsKeyedService
			&& descriptor.ImplementationInstance is EventTypeRegistration registered
			&& registered.Source == registration.Source))
		{
			services.AddSingleton(registration);
		}

		services.TryAddSingleton(static provider =>
			new EventTypeRegistry(provider.GetServices<EventTypeRegistration>().SelectMany(static registration => registration.Types)));
		return services;
	}

	/// <summary>
	/// Registers <see cref="ICorrelationContextAccessor"/> as the <see cref="AsyncLocalCorrelationContextAccessor"/>
	/// singleton, the correlation context the enrichers read.
	/// <code>
	/// If you want to set correlation/causation for a scope
	///
	///     var accessor = app.Services.GetRequiredService&lt;ICorrelationContextAccessor&gt;();
	///
	///     using var _ = accessor.BeginScope(new CorrelationContext
	///     {
	///         CorrelationId = Guid.CreateVersion7().ToString("N"),
	///         CausationId = Guid.CreateVersion7().ToString("N")
	///     });
	///
	///     // any aggregates saved in this logical call-path get enriched automatically
	/// </code>
	/// </summary>
	/// <remarks>This method registers implementations for event context access and you need to register the enrichment,
	/// enabling event handlers to access contextual information during event processing. Call this method during
	/// application startup to ensure event context features are available throughout the application's
	/// lifetime.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with event context services registered.</returns>
	public static IServiceCollection AddXEventContextAccessor(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddSingleton<AsyncLocalCorrelationContextAccessor>();
		services.TryAddSingleton<ICorrelationContextAccessor>(sp => sp.GetRequiredService<AsyncLocalCorrelationContextAccessor>());

		return services;
	}

	/// <summary>
	/// Adds a scoped domain event enricher of the specified type to the service collection.
	/// </summary>
	/// <remarks>If an IDomainEventEnricher service has not already been registered, this method
	/// registers the specified type as a scoped service. This enables dependency injection of the domain event
	/// enricher throughout the application.</remarks>
	/// <typeparam name="TDomainEventEnricher">The type of the domain event enricher to register. Must implement the IDomainEventEnricher interface and
	/// have a public constructor.</typeparam>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	public static IServiceCollection AddXDomainEventEnricher<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDomainEventEnricher>(this IServiceCollection services)
		where TDomainEventEnricher : class, IDomainEventEnricher
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IDomainEventEnricher, TDomainEventEnricher>();
		return services;
	}

	/// <summary>
	/// Adds the specified integration event enricher type to the service collection for dependency injection.
	/// </summary>
	/// <remarks>This method registers the specified integration event enricher as a scoped service when no
	/// IIntegrationEventEnricher is registered yet: the first registration wins. Use this method to enable custom
	/// enrichment of integration events within the application's dependency injection pipeline.</remarks>
	/// <typeparam name="TIntegrationEventEnricher">The type of the integration event enricher to register. Must implement the IIntegrationEventEnricher
	/// interface and have a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the integration event enricher registered.</returns>
	public static IServiceCollection AddXIntegrationEventEnricher<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TIntegrationEventEnricher>(this IServiceCollection services)
		where TIntegrationEventEnricher : class, IIntegrationEventEnricher
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IIntegrationEventEnricher, TIntegrationEventEnricher>();
		return services;
	}

	/// <summary>
	/// Adds the default integration event enricher to the service collection for use with X integration events.
	/// </summary>
	/// <remarks>This method registers <see cref="IntegrationEventEnricher"/> as the
	/// implementation for integration event enrichment. Call this method during application startup to enable
	/// enrichment of X integration events. This method is intended to be used as part of the dependency injection
	/// setup.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the default integration event enricher registered.</returns>
	public static IServiceCollection AddXIntegrationEventEnricher(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXIntegrationEventEnricher<IntegrationEventEnricher>();
	}

	/// <summary>
	/// Adds the default domain event enricher to the service collection for use with cross-domain event processing.
	/// </summary>
	/// <remarks>This method registers <see cref="DefaultDomainEventEnricher"/> as the implementation
	/// for domain event enrichment. Call this method during application startup to enable domain event enrichment
	/// features.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the default domain event enricher registered.</returns>
	public static IServiceCollection AddXDomainEventEnricher(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXDomainEventEnricher<DefaultDomainEventEnricher>();
	}

	/// <summary>
	/// Registers an <see cref="AggregateStore{TAggregate}"/> for the specified aggregate type in the dependency injection container.
	/// </summary>
	/// <remarks>Use this method to enable dependency injection of IAggregateStore for the specified
	/// aggregate type. The registration is added with scoped lifetime.</remarks>
	/// <typeparam name="TAggregate">The aggregate type to register. Must implement both IAggregate and <see cref="IAggregateFactory{TAggregate}"/> .</typeparam>
	/// <returns>The IServiceCollection instance with the aggregate store registration added.</returns>
	public static IServiceCollection AddXAggregateStore<TAggregate>(this IServiceCollection services)
		where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXEventUnitOfWork();
		services.TryAddSingleton<IEventSchedulerTrigger, EventSchedulerTrigger>();
		services.TryAddScoped<IAggregateStore<TAggregate>, AggregateStore<TAggregate>>();
		return services;
	}

	/// <summary>
	/// Registers the specified aggregate store implementation as a scoped service for <see cref="IAggregateStore{TAggregate}"/> in the
	/// dependency injection container.
	/// </summary>
	/// <remarks>Use this method to configure a custom aggregate store for dependency injection. The
	/// registration is scoped, meaning a new instance is created per request or scope.</remarks>
	/// <param name="services">The IServiceCollection instance to which the aggregate store will be added.</param>
	/// <param name="aggregateStoreType">The type that implements the aggregate store. Must have a public constructor and implement
	/// IAggregateStore for the relevant aggregate types.</param>
	/// <returns>The IServiceCollection instance with the aggregate store registration added. This enables further chaining
	/// of service registrations.</returns>
	public static IServiceCollection AddXAggregateStore(this IServiceCollection services, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type aggregateStoreType)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXEventUnitOfWork();
		services.TryAddSingleton<IEventSchedulerTrigger, EventSchedulerTrigger>();
		services.TryAddScoped(typeof(IAggregateStore<>), aggregateStoreType);
		return services;
	}

	/// <summary>
	/// Adds the default <see cref="AggregateStore{TAggregate}"/> implementation to the service collection for dependency injection.
	/// </summary>
	/// <remarks>This method registers the generic AggregateStore implementation as the service for
	/// XAggregateStore. Call this method during application startup to enable aggregate store functionality in your
	/// application.</remarks>
	/// <returns>The updated IServiceCollection instance with the AggregateStore service registered.</returns>
	public static IServiceCollection AddXAggregateStore(this IServiceCollection services) =>
		services.AddXAggregateStore(typeof(AggregateStore<>));

	/// <summary>
	/// Registers the specified subscriber type as an implementation of <see cref="IEventSubscriber"/> with the given
	/// lifetime (singleton by default) in the service collection.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The service lifetime for the publisher registration. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
	/// <remarks>If an <see cref="IEventSubscriber"/> service is already registered, this method does not
	/// overwrite the existing registration. Use this method to enable dependency injection of custom subscriber
	/// implementations.</remarks>
	/// <typeparam name="TEventSubscriber">The subscriber type to register. Must be a non-abstract class that implements <see cref="IEventSubscriber"/> and
	/// has a public constructor.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the subscriber registration added.</returns>
	public static IServiceCollection AddXEventSubscriber<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventSubscriber>(this IServiceCollection services,
		ServiceLifetime lifetime = ServiceLifetime.Singleton)
		where TEventSubscriber : class, IEventSubscriber
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<IEventSubscriber>();
		services.Add(new ServiceDescriptor(typeof(IEventSubscriber), typeof(TEventSubscriber), lifetime));
		return services;
	}

	/// <summary>
	/// Registers <see cref="IEventSubscriber"/> as the <see cref="EventPublisherSubscriber"/> singleton that
	/// <see cref="AddXEventPublisher(IServiceCollection, EventRegistryMode)"/> publishes through, so that subscriptions are seen by
	/// every publish, with the consumer registry it needs (static unless <c>AddXEventPublisher</c> chooses another).
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventSubscriber(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<EventPublisherSubscriber>();
		services.TryAddSingleton<IEventSubscriber>(ForwardToPublisherSubscriber);
		return services.AddConsumerRegistry();
	}

	/// <summary>
	/// Registers the specified scheduler implementation as a singleton service for dependency injection.
	/// </summary>
	/// <remarks>This method adds the <typeparamref name="TScheduler"/> implementation as the
	/// singleton service for <see cref="IScheduler"/>. If a scheduler service is already registered, it will not be
	/// replaced.</remarks>
	/// <typeparam name="TScheduler">The type of scheduler to register. Must implement <see cref="IScheduler"/> and have a public constructor.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the scheduler service registered.</returns>
	public static IServiceCollection AddXScheduler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TScheduler>(this IServiceCollection services)
		where TScheduler : class, IScheduler
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(
			new ServiceDescriptor(
				typeof(IScheduler),
				typeof(TScheduler),
				ServiceLifetime.Singleton));

		return services;
	}

	/// <summary>
	/// Adds the default Scheduler implementation, and the <see cref="IIntegrationEventReceiver"/> it delivers to when no
	/// <see cref="IEventBus"/> is registered (the receiver needs the <see cref="EventSerializer"/> of
	/// <c>AddXEventConverters()</c>).
	/// </summary>
	/// <returns>The updated <see cref="IServiceCollection"/> instance with Scheduler services registered.</returns>
	public static IServiceCollection AddXScheduler(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXIntegrationEventReceiver();
		return services.AddXScheduler<Scheduler>();
	}

	/// <summary>
	/// Adds an implementation of IHostedScheduler as a hosted service to the dependency injection container.
	/// </summary>
	/// <remarks>This method registers the specified scheduler type and ensures it is started as a
	/// hosted background service; a scheduler registered earlier is kept, and only one hosted service runs it. Use this
	/// method to enable automatic lifecycle management of the scheduler within ASP.NET Core applications.</remarks>
	/// <typeparam name="THostedScheduler">The type of scheduler to register. Must be a class that implements IHostedScheduler and has a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the scheduler and hosted service registered.</returns>
	public static IServiceCollection AddXHostedScheduler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THostedScheduler>(this IServiceCollection services)
		where THostedScheduler : class, IHostedScheduler
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IEventSchedulerTrigger, EventSchedulerTrigger>();
		services.TryAddSingleton<IHostedScheduler, THostedScheduler>();

		return services.AddHostedService(static provider => provider.GetRequiredService<IHostedScheduler>());
	}

	/// <summary>
	/// Adds the default hosted Scheduler service to the dependency injection container.
	/// </summary>
	/// <remarks>This method registers <see cref="HostedScheduler"/> as the singleton <see cref="IHostedScheduler"/> and
	/// as a hosted service; it runs the registered <see cref="IScheduler"/> (<c>AddXScheduler</c>). Call this method
	/// during application startup to enable background scheduling functionality.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the Scheduler hosted service registered.</returns>
	public static IServiceCollection AddXHostedScheduler(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXHostedScheduler<HostedScheduler>();
	}

	/// <summary>
	/// Registers a health check that reports the outbox scheduler's state.
	/// </summary>
	/// <remarks>
	/// <para>Reports healthy while the scheduler is succeeding, degraded once it starts failing, and
	/// unhealthy after <see cref="SchedulerOptions.UnhealthyAfterConsecutiveFailures"/> consecutive
	/// failures. A scheduler that has stopped delivering integration events is otherwise invisible: the
	/// process stays up and keeps serving requests.</para>
	/// <para>Honours <see cref="SchedulerOptions.EnableHealthChecks"/>, so the check can be registered
	/// unconditionally and switched off through configuration.</para>
	/// </remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="name">The health check's name. Defaults to <c>scheduler</c>.</param>
	/// <param name="failureStatus">The status reported on failure. Defaults to
	/// <see cref="HealthStatus.Unhealthy"/>.</param>
	/// <param name="tags">Optional tags used to filter which checks a given endpoint runs.</param>
	/// <returns>The <see cref="IServiceCollection"/> for chaining.</returns>
	public static IServiceCollection AddXSchedulerHealthCheck(
		this IServiceCollection services,
		string name = "scheduler",
		HealthStatus? failureStatus = null,
		params IEnumerable<string> tags)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		// The check is a registered singleton, built by the container (no activation by reflection on each probe), and
		// registered once per name: a second registration of a name fails the health check service.
		services.TryAddSingleton<SchedulerHealthCheck>();
		if (services.Any(descriptor => descriptor.ServiceType == typeof(SchedulerHealthCheckName) && Equals(descriptor.ServiceKey, name)))
		{
			return services;
		}

		services.AddKeyedSingleton(name, new SchedulerHealthCheckName());
		_ = services.AddHealthChecks().Add(new HealthCheckRegistration(
			name,
			static provider => provider.GetRequiredService<SchedulerHealthCheck>(),
			failureStatus,
			tags));

		return services;
	}

	/// <summary>
	/// Registers the retention purge: the hosted <see cref="EventRetentionService"/> and the built-in purges of delivered
	/// outbox events, processed inbox receipts and subscription dead letters (<see cref="IRetentionPurge"/>), over the events
	/// unit of work. The subscriptions table holds its lease.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="configure">Configures the <see cref="EventRetentionOptions"/>.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>The options are validated when the host starts: a positive <see cref="EventRetentionOptions.Interval"/>, a
	/// <see cref="EventRetentionOptions.Pause"/> not negative and a <see cref="EventRetentionOptions.BatchSize"/> from 1 to
	/// 10 000.</remarks>
	public static IServiceCollection AddXEventRetention(this IServiceCollection services, Action<EventRetentionOptions>? configure = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXEventUnitOfWork();
		OptionsBuilder<EventRetentionOptions> options = services.AddOptions<EventRetentionOptions>();
		if (configure is not null)
		{
			_ = options.Configure(configure);
		}

		_ = options
			.Validate(
				static value => value.Interval > TimeSpan.Zero && value.Pause >= TimeSpan.Zero && value.BatchSize is >= 1 and <= 10_000,
				"EventRetentionOptions: Interval must be positive, Pause not negative and BatchSize from 1 to 10 000.")
			.ValidateOnStart();

		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IRetentionPurge, ProcessedOutboxPurge>());
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IRetentionPurge, ProcessedInboxPurge>());
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IRetentionPurge, SubscriptionDeadLetterPurge>());
		services.TryAddSingleton<EventRetentionService>();
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EventRetentionService>(
			static provider => provider.GetRequiredService<EventRetentionService>()));
		return services;
	}

	/// <summary>
	/// Registers <typeparamref name="TEventBus"/> as the singleton <see cref="IEventBus"/>, replacing an earlier one: the
	/// outbox relay then publishes every integration event to the bus, and to nothing else (the in-process consumers of the
	/// publishing process do not run). The bus is not an <see cref="IEventPublisher"/>: domain events stay in process.
	/// </summary>
	/// <typeparam name="TEventBus">The type of the event bus to register.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventBus<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventBus>(this IServiceCollection services)
		where TEventBus : class, IEventBus
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<IEventBus>();
		services.AddSingleton<IEventBus, TEventBus>();
		return services;
	}

	/// <summary>
	/// Registers the singleton <see cref="IIntegrationEventReceiver"/> (<see cref="IntegrationEventReceiver"/>) and the consumer
	/// registry it reads; an earlier receiver is kept. A broker adapter resolves it to deliver the messages it receives. It
	/// reads the payloads with the <see cref="EventSerializer"/> of <see cref="AddXEventConverters"/> (and the generated
	/// <c>AddX{Assembly}CacheTypes()</c> registry of each project).
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXIntegrationEventReceiver(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IIntegrationEventReceiver, IntegrationEventReceiver>();
		return services.AddConsumerRegistry();
	}

	/// <summary>
	/// Registers the specified publisher type as the implementation of <see cref="IEventPublisher"/>, with the given
	/// lifetime (singleton by default), in the dependency injection container.
	/// </summary>
	/// <remarks>If an <see cref="IEventPublisher"/> service is already registered, this method does not
	/// overwrite the existing registration. Use this method to enable dependency injection of a custom publisher
	/// implementation within the application's scope.</remarks>
	/// <typeparam name="TEventPublisher">The publisher type to register. Must be a class that implements <see cref="IEventPublisher"/> and have a public
	/// constructor.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The service lifetime for the publisher registration. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the publisher registration added.</returns>
	public static IServiceCollection AddXEventPublisher<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventPublisher>(this IServiceCollection services,
			ServiceLifetime lifetime = ServiceLifetime.Singleton)
			where TEventPublisher : class, IEventPublisher
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<IEventPublisher>();
		services.Add(new ServiceDescriptor(typeof(IEventPublisher), typeof(TEventPublisher), lifetime));
		return services;
	}

	/// <summary>
	/// Registers <see cref="EventPublisherSubscriber"/> as itself, as <see cref="IEventSubscriber"/> and, when no
	/// <see cref="IEventPublisher"/> is registered yet, as <see cref="IEventPublisher"/> (one instance), along with the
	/// consumer registry of <paramref name="registryMode"/>.
	/// <code language="csharp"> Sample usage (EventRegistryMode.Dynamic or EventRegistryMode.Composite):
	///
	///     var dynamicRegistry = app.Services.GetRequiredService&lt;DynamicEventConsumerRegistry&gt;();
	///     dynamicRegistry.Register&lt;PluginEvent&gt;([new PluginEventHandler()]); // runtime registration
	///
	///     // Later:
	///     dynamicRegistry.Unregister&lt;PluginEvent&gt;();
	/// </code>
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="registryMode">The event registry mode to use. Defaults to <see cref="EventRegistryMode.Default"/>
	/// (<see cref="EventRegistryMode.Static"/>).</param>
	/// <remarks>This method registers the <see cref="EventPublisherSubscriber"/> singleton as the implementation of
	/// <see cref="IEventPublisher"/> and <see cref="IEventSubscriber"/>: one instance holds the subscriptions that
	/// publishing reads. A publisher registered before is kept; <c>AddXEventPublisher&lt;TEventPublisher&gt;()</c>
	/// replaces any.</remarks>
	/// <returns>The updated IServiceCollection instance with the Publisher services registered.</returns>
	/// <exception cref="InvalidOperationException">An earlier call registered another registry mode: the first would win
	/// silently, and consumers registered with the registry of this one would never be published to.</exception>
	public static IServiceCollection AddXEventPublisher(this IServiceCollection services,
		EventRegistryMode registryMode = EventRegistryMode.Default)
	{
		ArgumentNullException.ThrowIfNull(services);

		// EventPublisherSubscriber is registered under its concrete type, and both interfaces forward
		// to it, so publishing and subscribing always share one instance. IEventSubscriber is
		// not resolved by casting IEventPublisher: that cast would throw InvalidCastException as soon as
		// a composite or a custom publisher is registered ahead of it.
		// One instance holds the subscriptions: publishing and subscribing must share it, so it is a singleton.
		services.TryAddSingleton<EventPublisherSubscriber>();
		services.TryAddSingleton<IEventPublisher>(ForwardToPublisherSubscriber);
		services.TryAddSingleton<IEventSubscriber>(ForwardToPublisherSubscriber);

		EventRegistryMode mode = registryMode is EventRegistryMode.Default ? EventRegistryMode.Static : registryMode;
		if (services.FirstOrDefault(static descriptor => descriptor.ServiceType == typeof(ChosenRegistryMode))?.ImplementationInstance
			is ChosenRegistryMode chosen)
		{
			if (chosen.Mode != mode)
			{
				throw new InvalidOperationException(
					$"The event publisher is registered with the {chosen.Mode} consumer registry; it cannot be registered again with the {mode} one.");
			}
		}
		else
		{
			services.AddSingleton(new ChosenRegistryMode(mode));
		}

		return services.AddConsumerRegistry();
	}

	// The consumer registry, chosen when it is resolved by the mode an AddXEventPublisher call recorded (static without
	// one), so that the order of AddXEventSubscriber, AddXIntegrationEventReceiver and AddXEventPublisher does not matter.
	// A registry of your own registered before is kept.
	private static IServiceCollection AddConsumerRegistry(this IServiceCollection services)
	{
		services.TryAddSingleton<StaticEventConsumerRegistry>();
		services.TryAddSingleton<DynamicEventConsumerRegistry>();
		services.TryAddSingleton<CompositeEventConsumerRegistry>();
		services.TryAddSingleton<IEventConsumerRegistry>(static sp => (sp.GetService<ChosenRegistryMode>()?.Mode ?? EventRegistryMode.Static) switch
		{
			EventRegistryMode.Dynamic => sp.GetRequiredService<DynamicEventConsumerRegistry>(),
			EventRegistryMode.Composite => sp.GetRequiredService<CompositeEventConsumerRegistry>(),
			_ => sp.GetRequiredService<StaticEventConsumerRegistry>(),
		});
		return services;
	}

	// Forwards IEventPublisher and IEventSubscriber to the one EventPublisherSubscriber singleton.
	private static EventPublisherSubscriber ForwardToPublisherSubscriber(IServiceProvider provider) =>
		provider.GetRequiredService<EventPublisherSubscriber>();

	/// <summary>
	/// Registers a specific event consumer for the specified event type.
	/// </summary>
	/// <typeparam name="TEvent">The type of event to handle.</typeparam>
	/// <typeparam name="TEventConsumer">The type of event consumer implementation.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="factory">An optional factory function to create the event handler instance. If null, the handler is registered using its type.</param>
	/// <returns>The <see cref="IServiceCollection"/> for method chaining.</returns>
	/// <remarks>
	/// The event consumer is registered with a transient lifetime. Use this method to register a consumer for a
	/// specific event type by hand; the generated <c>AddX{Assembly}EventConsumers()</c> (Xpandables.Generators) registers
	/// every consumer of an assembly. A consumer type is registered once for an event, so that it runs once: a
	/// registration without a factory adds nothing when the consumer is already registered, and one with a factory
	/// replaces the consumer's earlier registration — generated or not, in whatever order — so the factory is used. A
	/// factory typed as an abstract class or an interface cannot name its consumer: it is always added.
	/// <para>When <typeparamref name="TEvent"/> is an integration event (an <see cref="IIntegrationEvent"/>), the consumer
	/// is registered as <see cref="AddXIntegrationEventConsumer{TEvent, TEventConsumer}"/> registers it: wrapped in the
	/// inbox, the factory building the wrapped consumer, so it runs once per event whichever of the two methods registers
	/// it, in whatever order. Its type must then be concrete: the inbox names a consumer by its type.</para>
	/// </remarks>
	/// <exception cref="InvalidOperationException"><typeparamref name="TEvent"/> is an integration event and
	/// <typeparamref name="TEventConsumer"/> is abstract or an interface.</exception>
	public static IServiceCollection AddXEventConsumer<TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConsumer>(this IServiceCollection services, Func<IServiceProvider, TEventConsumer>? factory)
		where TEvent : class, IEvent
		where TEventConsumer : class, IEventConsumer<TEvent>
	{
		ArgumentNullException.ThrowIfNull(services);

		// G6: every consumer of an integration event goes through the inbox (a plain type test, AOT safe).
		if (typeof(IIntegrationEvent).IsAssignableFrom(typeof(TEvent)))
		{
			return AddInboxConsumer<TEvent, TEventConsumer>(services, factory);
		}

		// The same consumer registered twice would run twice. A factory's own type (Func<IServiceProvider, TEventConsumer>)
		// names its consumer, which TryAddEnumerable compares like a type registration.
		if (factory is null)
		{
			services.XTryAddEnumerable(ServiceDescriptor.Transient<IEventConsumer<TEvent>, TEventConsumer>());
		}
		else if (typeof(TEventConsumer).IsAbstract || typeof(TEventConsumer).IsInterface)
		{
			services.Add(new ServiceDescriptor(typeof(IEventConsumer<TEvent>), factory, ServiceLifetime.Transient));
		}
		else
		{
			// The factory wins over a registration of the same consumer made before it (the generated one, say).
			for (int index = services.Count - 1; index >= 0; index--)
			{
				ServiceDescriptor existing = services[index];
				if (existing.ServiceType == typeof(IEventConsumer<TEvent>)
					&& !existing.IsKeyedService
					&& (existing.ImplementationType == typeof(TEventConsumer)
						|| existing.ImplementationFactory?.GetType() == typeof(Func<IServiceProvider, TEventConsumer>)))
				{
					services.RemoveAt(index);
				}
			}

			services.Add(new ServiceDescriptor(typeof(IEventConsumer<TEvent>), factory, ServiceLifetime.Transient));
		}

		return services.AddXEventConsumerWrapper<TEvent>();
	}

	/// <summary>
	/// Registers <typeparamref name="TEventConsumer"/> as a consumer of the integration event <typeparamref name="TEvent"/>,
	/// wrapped in <see cref="InboxEventConsumerBehavior{TEvent, TEventConsumer}"/>: each event is handled once per consumer
	/// through the <see cref="IInboxStore"/>, so a redelivery runs only the consumers that have not completed it. The inbox
	/// name is <see cref="IInboxConsumer.Consumer"/> when the consumer implements it, else
	/// <c>"{TEventConsumer} -&gt; {TEvent}"</c> without assembly qualification (see
	/// <see cref="InboxEventConsumerBehavior{TEvent, TEventConsumer}"/>). Also registers the
	/// <see cref="IIntegrationEventReceiver"/> (Native AOT safe).
	/// </summary>
	/// <typeparam name="TEvent">The integration event type.</typeparam>
	/// <typeparam name="TEventConsumer">The consumer type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="factory">Builds the consumer the behavior wraps; it replaces an earlier registration of the consumer
	/// (the generated one, say). Without it, the container builds the consumer unless it is registered already.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks><see cref="AddXEventConsumer{TEvent, TEventConsumer}"/> registers a consumer of an integration event the same
	/// way: the consumer is registered once, whichever of the two methods registers it, in whatever order.</remarks>
	/// <exception cref="InvalidOperationException"><typeparamref name="TEventConsumer"/> is abstract or an interface: the
	/// inbox names a consumer by its type.</exception>
	public static IServiceCollection AddXIntegrationEventConsumer<TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConsumer>(this IServiceCollection services,
		Func<IServiceProvider, TEventConsumer>? factory = null)
		where TEvent : class, IIntegrationEvent
		where TEventConsumer : class, IEventConsumer<TEvent>
	{
		ArgumentNullException.ThrowIfNull(services);
		return AddInboxConsumer<TEvent, TEventConsumer>(services, factory);
	}

	// The one inbox registration of AddXIntegrationEventConsumer and of AddXEventConsumer for an integration event. TEvent is
	// only an IEvent here: the behavior checks each event it receives.
	private static IServiceCollection AddInboxConsumer<TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConsumer>(IServiceCollection services,
		Func<IServiceProvider, TEventConsumer>? factory)
		where TEvent : class, IEvent
		where TEventConsumer : class, IEventConsumer<TEvent>
	{
		if (typeof(TEventConsumer).IsAbstract || typeof(TEventConsumer).IsInterface)
		{
			throw new InvalidOperationException(
				$"'{typeof(TEventConsumer)}' is abstract or an interface: a consumer of the integration event '{typeof(TEvent)}' runs through the inbox, which names it by its type. Register its concrete type.");
		}

		if (factory is null)
		{
			services.TryAddTransient<TEventConsumer>();
		}
		else
		{
			services.RemoveAll<TEventConsumer>();
			services.AddTransient(factory);
		}

		services.XTryAddEnumerable(ServiceDescriptor.Transient<IEventConsumer<TEvent>, InboxEventConsumerBehavior<TEvent, TEventConsumer>>());
		services.AddXIntegrationEventReceiver();
		return services.AddXEventConsumerWrapper<TEvent>();
	}

	/// <summary>
	/// Registers an event consumer wrapper for the specified event type in the dependency injection container.
	/// </summary>
	/// <remarks>This method adds a singleton registration for <see cref="IEventConsumerWrapper"/>
	/// using <see cref="EventConsumerWrapper{TEvent}"/>. Call this method to enable handling of events of type
	/// <typeparamref name="TEvent"/> via the wrapper mechanism. This method is automatically called when registering event consumers
	/// using <see cref="AddXEventConsumer{TEvent,TEventConsumer}"/>.</remarks>
	/// <typeparam name="TEvent">The event type for which the consumer wrapper is registered. Must implement <see cref="IEvent"/> and be a
	/// reference type.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the event consumer wrapper registration added.</returns>
	public static IServiceCollection AddXEventConsumerWrapper<TEvent>(this IServiceCollection services)
		where TEvent : class, IEvent
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IEventConsumerWrapper, EventConsumerWrapper<TEvent>>());
		return services;
	}

	/// <summary>
	/// Adds the default XEvent store implementation to the service collection.		
	/// </summary>
	/// <param name="services">The service collection to add services to.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventStore(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXEventStore<EventStore<DataEventDomain, DataEventSnapshot>>();
	}

	/// <summary>
	/// Adds the specified event store implementation to the service collection with a scoped lifetime.
	/// </summary>
	/// <remarks>This method registers the specified event store type as the implementation for
	/// IEventStore. If an IEventStore service is already registered, this method does not overwrite the existing
	/// registration. It also registers the <see cref="IEventSubscriptionStore"/> (scoped) over the events unit of work.</remarks>
	/// <typeparam name="TEventStore">The type of the event store to register. Must implement the IEventStore interface and have a public
	/// constructor.</typeparam>
	/// <returns>The IServiceCollection instance for chaining additional service configuration.</returns>
	public static IServiceCollection AddXEventStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventStore>(this IServiceCollection services)
		where TEventStore : class, IEventStore
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXEventUnitOfWork();
		services.TryAddScoped<IEventStore, TEventStore>();
		services.TryAddScoped<IEventSubscriptionStore, EventSubscriptionStore>();
		return services;
	}

	/// <summary>
	/// Registers the pending integration events buffer with a scoped lifetime.
	/// </summary>
	/// <remarks>The buffer allows handlers and consumers in the pipeline to add integration events
	/// that are persisted atomically when the aggregate store is saved.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	public static IServiceCollection AddXPendingIntegrationEvents(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IPendingIntegrationEvents, PendingIntegrationEvents>();
		return services;
	}

	/// <summary>
	/// Registers the outbox store services using the default DataEventOutbox implementation.
	/// </summary>
	/// <remarks>The store takes the events unit of work (<see cref="AddXEventUnitOfWork"/>).</remarks>
	/// <param name="services">The service collection to add services to.</param>
	/// <returns>The same service collection so that multiple calls can be chained.</returns>
	public static IServiceCollection AddXOutboxStore(this IServiceCollection services) =>
		services.AddXOutboxStore<OutboxStore<DataEventOutbox>>();

	/// <summary>
	/// Registers the specified outbox store implementation as a scoped service in the dependency injection container.
	/// </summary>
	/// <remarks>This method adds <typeparamref name="TOutboxStore"/> as the implementation for <see
	/// cref="IOutboxStore"/> with a scoped lifetime. Use this method to configure custom outbox store implementations
	/// for dependency injection.</remarks>
	/// <typeparam name="TOutboxStore">The type of outbox store to register. Must implement <see cref="IOutboxStore"/>.</typeparam>
	/// <returns>The same <see cref="IServiceCollection"/> instance, enabling method chaining.</returns>
	public static IServiceCollection AddXOutboxStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TOutboxStore>(this IServiceCollection services)
		where TOutboxStore : class, IOutboxStore
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXEventUnitOfWork();
		services.TryAddScoped<IOutboxStore, TOutboxStore>();
		return services;
	}

	/// <summary>
	/// Adds an inbox store to the specified service collection using DataEventInbox.
	/// </summary>
	/// <remarks>The store takes the events unit of work (<see cref="AddXEventUnitOfWork"/>).</remarks>
	/// <param name="services">The service collection to add services to.</param>
	/// <returns>The service collection so that additional calls can be chained.</returns>
	public static IServiceCollection AddXInboxStore(this IServiceCollection services) =>
		services.AddXInboxStore<InboxStore<DataEventInbox>>();

	/// <summary>
	/// Registers the specified inbox store implementation as a scoped service in the dependency injection container.
	/// </summary>
	/// <typeparam name="TInboxStore">The type of inbox store to register. Must implement <see cref="IInboxStore"/>.</typeparam>
	/// <returns>The same <see cref="IServiceCollection"/> instance, enabling method chaining.</returns>
	public static IServiceCollection AddXInboxStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInboxStore>(this IServiceCollection services)
		where TInboxStore : class, IInboxStore
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXEventUnitOfWork();
		services.TryAddScoped<IInboxStore, TInboxStore>();
		return services;
	}

	/// <summary>
	/// Registers the event store, outbox store, and inbox store services with the dependency injection container.
	/// </summary>
	/// <remarks>The stores share the events unit of work (<see cref="AddXEventUnitOfWork"/>): call it with a factory to
	/// use another unit of work than the default one.</remarks>
	/// <param name="services">The service collection to add the services to.</param>
	/// <returns>The service collection to enable method chaining.</returns>
	public static IServiceCollection AddXAllEventStores(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services
			.AddXEventStore()
			.AddXOutboxStore()
			.AddXInboxStore();
	}

	/// <summary>
	/// Registers the events unit of work (<see cref="EventStoreServiceKeys.UnitOfWork"/>), shared by the event, outbox and
	/// inbox stores and by <see cref="AggregateStore{TAggregate}"/>, so that an append and its outbox rows are written in one
	/// transaction.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="factory">Creates the unit of work once per scope (for instance a keyed database's); when
	/// <see langword="null"/>, the scope's default <see cref="IDataUnitOfWork"/> is used. A factory replaces an earlier
	/// registration; without one, an existing registration is kept.</param>
	/// <remarks>Without a factory, or with one that returns another registered unit of work, the keyed service is an
	/// instance the scope already tracks, so the scope disposes it twice (once per registration): a custom
	/// <see cref="IDataUnitOfWork"/> must tolerate repeated <c>Dispose</c>/<c>DisposeAsync</c> calls, as
	/// <c>DataUnitOfWork</c> does.</remarks>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXEventUnitOfWork(
		this IServiceCollection services,
		Func<IServiceProvider, IDataUnitOfWork>? factory = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		if (factory is null)
		{
			services.TryAddKeyedScoped<IDataUnitOfWork>(
				EventStoreServiceKeys.UnitOfWork,
				static (provider, _) => provider.GetRequiredService<IDataUnitOfWork>());
			return services;
		}

		services.RemoveAllKeyed<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);
		services.AddKeyedScoped<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork, (provider, _) => factory(provider));
		return services;
	}

	/// <summary>
	/// Registers an event converter between <typeparamref name="TDataEvent"/> and <typeparamref name="TEvent"/> as a
	/// singleton service; <see cref="EventConverterProvider"/> keeps the last converter registered for a data event type.
	/// </summary>
	/// <typeparam name="TDataEvent">The source data event type.</typeparam>
	/// <typeparam name="TEvent">The target event type.</typeparam>
	/// <typeparam name="TEventConverter">The event converter implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXEventConverter<TDataEvent, TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConverter>(this IServiceCollection services)
		where TDataEvent : class, IDataEvent
		where TEvent : class, IEvent
		where TEventConverter : class, IEventConverter<TDataEvent, TEvent>
	{
		ArgumentNullException.ThrowIfNull(services);

		// Your converter replaces the one of the pair; the forwarding to IEventConverter is registered once per pair (its
		// factory's type names the pair).
		services.RemoveAll<IEventConverter<TDataEvent, TEvent>>();
		services.AddSingleton<IEventConverter<TDataEvent, TEvent>, TEventConverter>();
		Func<IServiceProvider, IEventConverter<TDataEvent, TEvent>> forward = static sp => sp.GetRequiredService<IEventConverter<TDataEvent, TEvent>>();
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IEventConverter>(forward));
		return services;
	}

	/// <summary>Registers the four built-in event converters (domain, snapshot, outbox, inbox) and the
	/// <see cref="EventSerializer"/> they store payloads with. The serializer needs the <see cref="EventTypeRegistry"/>
	/// (registered by the generated <c>AddX{Assembly}CacheTypes()</c> of each project), an <see cref="IJsonSerializerContext"/> and the
	/// upcasters of <see cref="AddXEventUpcaster{TUpcaster}"/>.</summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventConverters(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<EventSerializer>();
		return services
			.AddDefaultEventConverter<DataEventDomain, IDomainEvent, EventConverterDomain>()
			.AddDefaultEventConverter<DataEventSnapshot, ISnapshotEvent, EventConverterSnapshot>()
			.AddDefaultEventConverter<DataEventOutbox, IIntegrationEvent, EventConverterOutbox>()
			.AddDefaultEventConverter<DataEventInbox, IIntegrationEvent, EventConverterInbox>();
	}

	/// <summary>
	/// Registers an upcaster of stored event payloads (singleton); an upcaster type is registered once.
	/// </summary>
	/// <remarks>The <see cref="EventSerializer"/> runs the upcasters of an event from a payload's stored version to the
	/// type's version; two upcasters of the same event and version make it throw when it is built.</remarks>
	/// <typeparam name="TUpcaster">The upcaster.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventUpcaster<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TUpcaster>(this IServiceCollection services)
		where TUpcaster : class, IEventUpcaster
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IEventUpcaster, TUpcaster>());
		return services;
	}

	// A built-in converter, unless the pair has one already (yours, or the built-in one from an earlier call).
	private static IServiceCollection AddDefaultEventConverter<TDataEvent, TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConverter>(this IServiceCollection services)
		where TDataEvent : class, IDataEvent
		where TEvent : class, IEvent
		where TEventConverter : class, IEventConverter<TDataEvent, TEvent> =>
		services.Any(static descriptor => descriptor.ServiceType == typeof(IEventConverter<TDataEvent, TEvent>) && !descriptor.IsKeyedService)
			? services
			: services.AddXEventConverter<TDataEvent, TEvent, TEventConverter>();

	/// <summary>
	/// Adds the default event converter provider to the service collection.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXEventConverterProvider(this IServiceCollection services) =>
		services.AddXEventConverterProvider<EventConverterProvider>();

	/// <summary>
	/// Adds an <see cref="IEventConverterProvider"/> implementation as a singleton service.
	/// </summary>
	/// <typeparam name="TEventConverterProvider">The <see cref="IEventConverterProvider"/> implementation type.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> to add services to.</param>
	/// <returns>The <see cref="IServiceCollection"/> so that additional calls can be chained.</returns>
	public static IServiceCollection AddXEventConverterProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConverterProvider>(
		this IServiceCollection services)
		where TEventConverterProvider : class, IEventConverterProvider
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IEventConverterProvider, TEventConverterProvider>();
		return services;
	}

	/// <summary>The consumer registry mode the first <c>AddXEventPublisher</c> call chose.</summary>
	private sealed record ChosenRegistryMode(EventRegistryMode Mode);

	// Registered under a health check's name: the check is added once per name.
	private sealed class SchedulerHealthCheckName;
}
