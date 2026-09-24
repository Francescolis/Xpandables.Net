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
using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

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
	private const string OutboxDynamicCode =
		"The outbox store claims events with a filter over a joined outbox row; a predicate over joined entities builds its delegate type at run time.";

	/// <summary>
	/// Adds services required for event context propagation and enrichment to the dependency injection container.
	/// <code>
	/// If you want to set correlation/causation for a scope
	///
	///     var accessor = app.Services.GetRequiredService&lt;IEventContextAccessor&gt;();
	///
	///     using var _ = accessor.BeginScope(new EventContext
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
	/// Registers every <see cref="IEvent"/> type found in the given assemblies with the type registry, under its
	/// persisted name.
	/// </summary>
	/// <remarks>
	/// <para>Reading a stored event needs the reverse of <see cref="IEvent.GetEventName"/>: a name recovered from
	/// the store has to map back to a CLR type. Nothing performed that registration, so
	/// <c>EventConverterOutbox.ConvertDataToEvent</c> and its siblings failed to resolve every persisted event
	/// unless the consumer happened to call <see cref="CacheTypeResolver.RegisterAssemblies(Predicate{Type}, IEnumerable{Assembly})"/>
	/// themselves — and that overload registers by CLR type name, which is not what
	/// <see cref="IEvent.GetEventName"/> returns once a type declares <see cref="EventNameAttribute"/>.</para>
	/// <para>Registering two event types under one name throws here, at startup, rather than surfacing later as an
	/// unresolvable row.</para>
	/// <para>Memento types (<see cref="System.States.IMemento"/>) are registered too, under their
	/// <see cref="System.States.MementoNameAttribute"/> or type name: a snapshot is stored under its memento's name.</para>
	/// </remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="assemblies">The assemblies to scan. The calling assembly when none are given.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <exception cref="InvalidOperationException">Two event types share a persisted name.</exception>
	[RequiresUnreferencedCode("Scanning assemblies for event types uses reflection over every exported type.")]
	public static IServiceCollection AddXEventTypes(
		this IServiceCollection services,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		CacheTypeResolver.RegisterAssemblies(
			static type => type is { IsAbstract: false }
				&& (type.IsClass || type.IsValueType)
				&& (typeof(IEvent).IsAssignableFrom(type) || typeof(System.States.IMemento).IsAssignableFrom(type)),
			EventNameResolver.GetName,
			assembliesArray);

		return services.AddXCacheTypeResolver();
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
	/// <remarks>This method registers the specified integration event enricher as a scoped service.
	/// Subsequent calls to resolve IIntegrationEventEnricher will return an instance of the specified type. Use
	/// this method to enable custom enrichment of integration events within the application's dependency injection
	/// pipeline.</remarks>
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
	/// Adds an inbox idempotency decorator for integration event handlers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Wraps <see cref="IEventConsumer{TEvent}"/> registrations where:
	/// <list type="bullet">
	/// <item><c>TEvent</c> implements <see cref="IIntegrationEvent"/></item>
	/// <item>The handler type implements <see cref="IInboxConsumer"/></item>
	/// </list>
	/// </para>
	/// <para>
	/// The decorator ensures idempotent event handling via <see cref="IInboxStore"/>
	/// by calling Receive/Complete/Fail around the inner handler.
	/// Handlers that do not implement <see cref="IInboxConsumer"/> are not decorated.
	/// </para>
	/// </remarks>
	/// <returns>The updated <see cref="IServiceCollection"/>.</returns>
	/// <remarks>
	/// <para>
	/// Every consumer implementing <see cref="IInboxConsumer"/> of an integration event is then run through
	/// the inbox when the event is dispatched, whatever the order in which it and this method were
	/// registered. The previous implementation rewrote the consumer registrations present when it was
	/// called, so consumers registered afterwards — typically by the modules of an application — had no
	/// inbox at all.
	/// </para>
	/// <para>
	/// Requires an <see cref="IInboxStore"/> registration. Consumers registered on
	/// <see cref="DynamicEventConsumerRegistry"/> as instances are not affected.
	/// </para>
	/// </remarks>
	public static IServiceCollection AddXEventConsumerInboxBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddSingleton<InboxConsumptionMarker>();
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
	/// Registers the specified subscriber type as an implementation of <see cref="IEventSubscriber"/> with scoped
	/// lifetime in the service collection.
	/// </summary>
	/// <param name="services"></param>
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
		services.TryAdd(
			new ServiceDescriptor(
				typeof(IEventSubscriber),
				typeof(TEventSubscriber),
				lifetime));

		return services;
	}

	/// <summary>
	/// Adds the default XSubscriber implementation to the service collection for dependency injection.
	/// </summary>
	/// <param name="services"></param>
	/// <param name="lifetime">The service lifetime for the publisher registration. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance with the XSubscriber service registered.</returns>
	public static IServiceCollection AddXEventSubscriber(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Singleton) =>
		services.AddXEventSubscriber<EventPublisherSubscriber>(lifetime);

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
		services.TryAdd(
			new ServiceDescriptor(
				typeof(IScheduler),
				typeof(TScheduler),
				ServiceLifetime.Singleton));

		return services;
	}

	/// <summary>
	/// Adds the default Scheduler implementation to the service collection for dependency injection.
	/// </summary>
	/// <returns>The updated <see cref="IServiceCollection"/> instance with Scheduler services registered.</returns>
	public static IServiceCollection AddXScheduler(this IServiceCollection services) =>
		services.AddXScheduler<Scheduler>();

	/// <summary>
	/// Adds an implementation of IHostedScheduler as a hosted service to the dependency injection container.
	/// </summary>
	/// <remarks>This method registers the specified scheduler type and ensures it is started as a
	/// hosted background service. Use this method to enable automatic lifecycle management of the scheduler within
	/// ASP.NET Core applications.</remarks>
	/// <typeparam name="THostedScheduler">The type of scheduler to register. Must be a class that implements IHostedScheduler and has a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the scheduler and hosted service registered.</returns>
	public static IServiceCollection AddXHostedScheduler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THostedScheduler>(this IServiceCollection services)
		where THostedScheduler : class, IHostedScheduler
	{
		services.TryAddSingleton<IEventSchedulerTrigger, EventSchedulerTrigger>();

		return services
			.AddSingleton<IHostedScheduler, THostedScheduler>()
			.AddHostedService(provider =>
				provider.GetRequiredService<IHostedScheduler>());
	}

	/// <summary>
	/// Adds the default hosted Scheduler service to the dependency injection container.
	/// </summary>
	/// <remarks>This method registers the standard <see cref="Scheduler"/> implementation as a hosted
	/// service. Call this method during application startup to enable background scheduling
	/// functionality.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the Scheduler hosted service registered.</returns>
	public static IServiceCollection AddXHostedScheduler(this IServiceCollection services) =>
		services.AddXHostedScheduler<HostedScheduler>();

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

		_ = services.AddHealthChecks()
			.AddCheck<SchedulerHealthCheck>(name, failureStatus, tags);

		return services;
	}

	/// <summary>
	/// Registers the specified event bus implementation and related services with the dependency injection
	/// container.
	/// </summary>
	/// <remarks>This method adds the specified event bus as a singleton service for IEventBus and
	/// registers EventBusPublisher as a scoped service for IEventPublisher. Call this method during application
	/// startup to enable event bus functionality.</remarks>
	/// <typeparam name="TEventBus">The type of the event bus to register. Must implement the IEventBus interface and have a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance for chaining additional service registrations.</returns>
	public static IServiceCollection AddXEventBus<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventBus>(this IServiceCollection services)
		 where TEventBus : class, IEventBus
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddSingleton<IEventBus, TEventBus>();
		services.TryAddSingleton<IEventPublisher, EventBusPublisher>();

		return services;
	}

	/// <summary>
	/// Registers a composite <see cref="IEventPublisher"/> that invokes all currently registered publishers.
	/// <code>
	/// In-process subscribers + external bus
	///     services.AddXEventPublisher();     // in-process handler dispatch (EventPublisherSubscriber)
	///     services.AddXEventBus&lt;MyBus&gt;();    // external bus publisher (EventBusPublisher)
	///     services.AddXCompositeEventPublisher();
	/// </code>
	/// </summary>
	/// <remarks>
	/// This is intended for scenarios where the same event must be published to multiple targets
	/// (e.g. in-process subscribers + external bus).
	/// </remarks>
	public static IServiceCollection AddXCompositeEventPublisher(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// The members are registered under their concrete types, and the composite resolves those
		// types explicitly. It must never enumerate IEnumerable<IEventPublisher>: the composite is
		// itself registered as IEventPublisher, so the enumeration would re-enter this very factory.
		// MS.DI does not detect cycles through an implementation factory, which makes that a
		// StackOverflowException on first resolve rather than a diagnosable error.
		services.TryAddSingleton<EventPublisherSubscriber>();
		services.TryAddSingleton<EventBusPublisher>();

		services.Replace(ServiceDescriptor.Singleton<IEventPublisher>(static sp =>
		{
			List<IEventPublisher> publishers = [sp.GetRequiredService<EventPublisherSubscriber>()];

			// EventBusPublisher is only constructible once an IEventBus has been registered
			// via AddXEventBus; including it unconditionally would fail the whole resolution.
			if (sp.GetService<IEventBus>() is not null)
			{
				publishers.Add(sp.GetRequiredService<EventBusPublisher>());
			}

			return new CompositeEventPublisher(publishers);
		}));

		return services;
	}

	/// <summary>
	/// Registers the specified publisher type as the scoped implementation of <see cref="IEventPublisher"/> in the
	/// dependency injection container.
	/// </summary>
	/// <remarks>If an <see cref="IEventPublisher"/> service is already registered, this method does not
	/// overwrite the existing registration. Use this method to enable dependency injection of a custom publisher
	/// implementation within the application's scope.</remarks>
	/// <typeparam name="TEventPublisher">The publisher type to register. Must be a class that implements <see cref="IEventPublisher"/> and have a public
	/// constructor.</typeparam>
	/// <param name="services"></param>
	/// <param name="lifetime">The service lifetime for the publisher registration. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the publisher registration added.</returns>
	public static IServiceCollection AddXEventPublisher<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventPublisher>(this IServiceCollection services,
			ServiceLifetime lifetime = ServiceLifetime.Singleton)
			where TEventPublisher : class, IEventPublisher
	{
		services.TryAdd(
			new ServiceDescriptor(
				typeof(IEventPublisher),
				typeof(TEventPublisher),
				lifetime));

		return services;
	}

	/// <summary>
	/// Adds the default Publisher implementation to the service collection for dependency injection.
	/// It also registers the same instance as an IEventSubscriber, along with the necessary event handler registries.
	/// <code language="csharp"> Sample usage:
	///
	///     var dynamicRegistry = app.Services.GetRequiredService&lt;DynamicEventHandlerRegistry&gt;();
	///     dynamicRegistry.Register(new[] { new PluginEventHandler() }); // runtime registration
	///
	///     // Later:
	///     dynamicRegistry.Unregister&lt;PluginEvent&gt;();
	/// </code>
	/// </summary>
	/// <param name="services"></param>
	/// <param name="registryMode">The event registry mode to use. Defaults to <see cref="EventRegistryMode.Default"/>.</param>
	/// <param name="lifetime">The service lifetime for the publisher registration. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
	/// <remarks>This method registers the PublisherSubscriber type as the implementation for
	/// IEventPublisher. Call this method during application startup to enable Publisher features in your
	/// application.</remarks>
	/// <returns>The updated IServiceCollection instance with the Publisher services registered.</returns>
	public static IServiceCollection AddXEventPublisher(this IServiceCollection services,
		EventRegistryMode registryMode = EventRegistryMode.Default,
		ServiceLifetime lifetime = ServiceLifetime.Singleton)
	{
		ArgumentNullException.ThrowIfNull(services);

		// EventPublisherSubscriber is registered under its concrete type, and both interfaces forward
		// to it, so publishing and subscribing always share one instance. Resolving IEventSubscriber
		// by casting IEventPublisher (the previous approach) throws InvalidCastException as soon as a
		// composite or a custom publisher is registered ahead of it.
		services.TryAdd(new ServiceDescriptor(typeof(EventPublisherSubscriber), typeof(EventPublisherSubscriber), lifetime));

		services.TryAdd(new ServiceDescriptor(
			typeof(IEventPublisher),
			static sp => sp.GetRequiredService<EventPublisherSubscriber>(),
			lifetime));

		services.Add(new ServiceDescriptor(
			typeof(IEventSubscriber),
			static sp => sp.GetRequiredService<EventPublisherSubscriber>(),
			lifetime));

		_ = registryMode switch
		{
			// The consumer wrappers are singletons fixed at startup, so the static registry is the default: it
			// indexes them once instead of resolving and scanning all of them on every publish.
			EventRegistryMode.Default or EventRegistryMode.Static => services.AddSingleton<IEventConsumerRegistry, StaticEventConsumerRegistry>(),
			EventRegistryMode.Dynamic => services
				.AddSingleton<DynamicEventConsumerRegistry>()
				.AddSingleton<IEventConsumerRegistry>(sp => sp.GetRequiredService<DynamicEventConsumerRegistry>()),
			_ => services
				.AddSingleton<StaticEventConsumerRegistry>()
				.AddSingleton<DynamicEventConsumerRegistry>()
				.AddSingleton<IEventConsumerRegistry, CompositeEventConsumerRegistry>(),
		};

		return services;
	}

	/// <summary>
	/// Registers a specific event consumer for the specified event type.
	/// </summary>
	/// <typeparam name="TEvent">The type of event to handle.</typeparam>
	/// <typeparam name="TEventConsumer">The type of event consumer implementation.</typeparam>
	/// <param name="services"></param>
	/// <param name="factory">An optional factory function to create the event handler instance. If null, the handler is registered using its type.</param>
	/// <returns>The <see cref="IServiceCollection"/> for method chaining.</returns>
	/// <remarks>
	/// The event consumer is registered with a scoped lifetime. Use this method to explicitly register
	/// a consumer for a specific event type, or use <see cref="AddXEventConsumers"/> to automatically
	/// discover and register all event consumers from assemblies.
	/// </remarks>
	public static IServiceCollection AddXEventConsumer<TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventConsumer>(this IServiceCollection services, Func<IServiceProvider, TEventConsumer>? factory)
		where TEvent : class, IEvent
		where TEventConsumer : class, IEventConsumer<TEvent>
	{
		ArgumentNullException.ThrowIfNull(services);

		if (factory is not null)
		{
			services.Add(
				new ServiceDescriptor(
					typeof(IEventConsumer<TEvent>),
					factory,
					ServiceLifetime.Transient));
		}
		else
		{
			// Once per consumer type: registering it twice ran it twice for every event.
			services.TryAddEnumerable(
				new ServiceDescriptor(
					typeof(IEventConsumer<TEvent>),
					typeof(TEventConsumer),
					ServiceLifetime.Transient));
		}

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
		services.TryAddEnumerable(
			ServiceDescriptor.Singleton<IEventConsumerWrapper, EventConsumerWrapper<TEvent>>());
		return services;
	}

	/// <summary>
	/// Registers every event consumer class implementing <see cref="IEventConsumer{TEvent}"/> found in the
	/// specified assemblies.
	/// </summary>
	/// <remarks>
	/// <para>Every concrete class is registered, sealed or not. Only sealed classes used to be, so an ordinary
	/// <c>public class OrderHandler : IEventConsumer&lt;OrderPlaced&gt;</c> was skipped without a word and its
	/// events were acknowledged without it running.</para>
	/// <para>A generic consumer <c>AuditConsumer&lt;TEvent&gt; : IEventConsumer&lt;TEvent&gt;</c> is closed over
	/// every event type of the scanned assemblies that satisfies its constraints. It used to be registered as an
	/// open generic service, which the container rejects unless its type parameters map one-to-one to the
	/// interface's, and which was never invoked anyway: the publisher only dispatches event types that have a
	/// registered consumer wrapper. Any other generic shape throws, naming the type; register such a consumer
	/// with <see cref="AddXEventConsumer{TEvent, TEventConsumer}"/> for each event type.</para>
	/// <para>Calling this method more than once, or for overlapping assemblies, registers each consumer once.</para>
	/// </remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="assemblies">An array of assemblies to scan for event consumer types. If no assemblies are provided, the calling assembly
	/// is used by default.</param>
	/// <returns>The service collection, with the discovered event consumers registered.</returns>
	/// <exception cref="NotSupportedException">A generic consumer does not implement <see cref="IEventConsumer{TEvent}"/>
	/// over its single type parameter.</exception>
	[RequiresUnreferencedCode("Scans the given assemblies for event consumer types reflectively.")]
	[RequiresDynamicCode("Closes IEventConsumer<> and EventConsumerWrapper<> over event types found at run time (MakeGenericType).")]
	public static IServiceCollection AddXEventConsumers(this IServiceCollection services, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		Type[] candidates = [.. assembliesArray
			.SelectMany(LoadableTypes)
			.Where(static type => type is { IsClass: true, IsAbstract: false }
				&& !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))];

		Type[]? eventTypes = null;

		foreach (Type type in candidates)
		{
			Type[] consumedEvents = [.. type.GetInterfaces()
				.Where(static @interface => @interface.IsGenericType
					&& @interface.GetGenericTypeDefinition() == typeof(IEventConsumer<>))
				.Select(static @interface => @interface.GetGenericArguments()[0])];

			if (consumedEvents.Length == 0)
			{
				continue;
			}

			if (!type.IsGenericTypeDefinition)
			{
				foreach (Type eventType in consumedEvents)
				{
					AddConsumerDescriptors(services, eventType, type);
				}

				continue;
			}

			Type[] parameters = type.GetGenericArguments();
			if (parameters.Length != 1 || consumedEvents is not [{ IsGenericParameter: true } consumed] || consumed != parameters[0])
			{
				throw new NotSupportedException(
					$"The generic event consumer '{type.FullName}' cannot be registered by scanning: only a consumer " +
					"with a single type parameter that implements IEventConsumer<> over that parameter can be closed " +
					"automatically. Register it with AddXEventConsumer<TEvent, TEventConsumer>() for each event type.");
			}

			eventTypes ??= [.. assembliesArray
				.SelectMany(LoadableTypes)
				.Where(static t => t is { IsAbstract: false, ContainsGenericParameters: false }
					&& (t.IsClass || t.IsValueType)
					&& typeof(IEvent).IsAssignableFrom(t)
					&& !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))];

			foreach (Type eventType in eventTypes)
			{
				if (TryClose(type, eventType) is { } closed)
				{
					AddConsumerDescriptors(services, eventType, closed);
				}
			}
		}

		return services;

		[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The enclosing method is annotated RequiresDynamicCode.")]
		[UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "The enclosing method is annotated RequiresUnreferencedCode.")]
		static Type? TryClose(Type definition, Type eventType)
		{
			try
			{
				return definition.MakeGenericType(eventType);
			}
			catch (ArgumentException)
			{
				// The event type does not satisfy the consumer's constraints.
				return null;
			}
		}
	}

	[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only called from AddXEventConsumers, annotated RequiresDynamicCode.")]
	[UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "Only called from AddXEventConsumers, annotated RequiresUnreferencedCode.")]
	[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Only called from AddXEventConsumers, annotated RequiresUnreferencedCode.")]
	private static void AddConsumerDescriptors(IServiceCollection services, Type eventType, Type consumerType)
	{
		services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IEventConsumer<>).MakeGenericType(eventType), consumerType));
		services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IEventConsumerWrapper), typeof(EventConsumerWrapper<>).MakeGenericType(eventType)));
	}

	[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only called from assembly scans annotated RequiresUnreferencedCode.")]
	private static IEnumerable<Type> LoadableTypes(Assembly assembly)
	{
		try
		{
			return assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException exception)
		{
			return exception.Types.OfType<Type>();
		}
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
	/// registration.</remarks>
	/// <typeparam name="TEventStore">The type of the event store to register. Must implement the IEventStore interface and have a public
	/// constructor.</typeparam>
	/// <returns>The IServiceCollection instance for chaining additional service configuration.</returns>
	public static IServiceCollection AddXEventStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventStore>(this IServiceCollection services)
		where TEventStore : class, IEventStore
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IEventStore, TEventStore>();
		return services;
	}

	/// <summary>
	/// Registers an event store with default event domain and snapshot types.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="factory">An optional factory function to create the data unit of work.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventStore(this IServiceCollection services, Func<IServiceProvider, IDataUnitOfWork>? factory = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXEventStore<DataEventDomain, DataEventSnapshot>(factory);
	}

	/// <summary>
	/// Registers an event store implementation with the specified domain event and snapshot types.
	/// </summary>
	/// <typeparam name="TDataEventDomain">The domain event type.</typeparam>
	/// <typeparam name="TDataEventSnapshot">The event snapshot type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="factory">An optional factory function to create the data unit of work. If <see langword="null"/>, a default registration is
	/// used.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXEventStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventDomain,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventSnapshot>(
		this IServiceCollection services,
		Func<IServiceProvider, IDataUnitOfWork>? factory = null)
		where TDataEventDomain : class, IDataEventDomain
		where TDataEventSnapshot : class, IDataEventSnapshot
	{
		ArgumentNullException.ThrowIfNull(services);

		if (factory is null)
		{
			return services.AddXEventStore<EventStore<TDataEventDomain, TDataEventSnapshot>>();
		}

		ObjectFactory<EventStore<TDataEventDomain, TDataEventSnapshot>> objectFactory =
			ActivatorUtilities.CreateFactory<EventStore<TDataEventDomain, TDataEventSnapshot>>([typeof(IDataUnitOfWork)]);

		services.AddScoped<IEventStore>(provider =>
		{
			IDataUnitOfWork unitOfWork = factory(provider);
			return objectFactory(provider, [unitOfWork]);
		});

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
	/// <param name="services">The service collection to add services to.</param>
	/// <param name="factory">An optional factory function to resolve the IDataUnitOfWork instance. If null, the default resolution mechanism is
	/// used.</param>
	/// <returns>The same service collection so that multiple calls can be chained.</returns>
	[RequiresDynamicCode(OutboxDynamicCode)]
	public static IServiceCollection AddXOutboxStore(this IServiceCollection services, Func<IServiceProvider, IDataUnitOfWork>? factory = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXOutboxStore<DataEventOutbox>(factory);
	}

	/// <summary>
	/// Registers an outbox store service in the service collection with an optional unit of work factory.
	/// </summary>
	/// <typeparam name="TDataEventOutbox">The type implementing <see cref="IDataEventOutbox"/> used by the outbox store.</typeparam>
	/// <param name="services">The service collection to add the services to.</param>
	/// <param name="factory">An optional factory function to create <see cref="IDataUnitOfWork"/> instances. When <see langword="null"/>,
	/// default registration is used.</param>
	/// <returns>The service collection for method chaining.</returns>
	[RequiresDynamicCode(OutboxDynamicCode)]
	public static IServiceCollection AddXOutboxStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventOutbox>(
		this IServiceCollection services,
		Func<IServiceProvider, IDataUnitOfWork>? factory = null)
		where TDataEventOutbox : class, IDataEventOutbox
	{
		ArgumentNullException.ThrowIfNull(services);

		if (factory is null)
		{
			return services.AddXOutboxStore<OutboxStore<TDataEventOutbox>>();
		}

		ObjectFactory<OutboxStore<TDataEventOutbox>> objectFactory =
			ActivatorUtilities.CreateFactory<OutboxStore<TDataEventOutbox>>([typeof(IDataUnitOfWork)]);

		services.AddScoped<IOutboxStore>(provider =>
		{
			IDataUnitOfWork unitOfWork = factory(provider);
			return objectFactory(provider, [unitOfWork]);
		});

		return services;
	}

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
		services.TryAddScoped<IOutboxStore, TOutboxStore>();
		return services;
	}

	/// <summary>
	/// Adds an inbox store to the specified service collection using DataEventInbox.
	/// </summary>
	/// <param name="services">The service collection to add services to.</param>
	/// <param name="factory">Optional factory to create the data unit of work instance.</param>
	/// <returns>The service collection so that additional calls can be chained.</returns>
	public static IServiceCollection AddXInboxStore(this IServiceCollection services, Func<IServiceProvider, IDataUnitOfWork>? factory = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXInboxStore<DataEventInbox>(factory);
	}

	/// <summary>
	/// Registers an inbox store with the specified data event inbox type in the service collection.
	/// </summary>
	/// <typeparam name="TDataEventInbox">The type that implements <see cref="IDataEventInbox"/> to be used by the inbox store.</typeparam>
	/// <param name="services">The service collection to add the inbox store to.</param>
	/// <param name="factory">An optional factory function to create <see cref="IDataUnitOfWork"/> instances. If <see langword="null"/>, the
	/// default registration is used.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXInboxStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TDataEventInbox>(
		this IServiceCollection services,
		Func<IServiceProvider, IDataUnitOfWork>? factory = null)
		where TDataEventInbox : class, IDataEventInbox
	{
		ArgumentNullException.ThrowIfNull(services);

		if (factory is null)
		{
			return services.AddXInboxStore<InboxStore<TDataEventInbox>>();
		}

		ObjectFactory<InboxStore<TDataEventInbox>> objectFactory =
			ActivatorUtilities.CreateFactory<InboxStore<TDataEventInbox>>([typeof(IDataUnitOfWork)]);

		services.AddScoped<IInboxStore>(provider =>
		{
			IDataUnitOfWork unitOfWork = factory(provider);
			return objectFactory(provider, [unitOfWork]);
		});

		return services;
	}

	/// <summary>
	/// Registers the specified inbox store implementation as a scoped service in the dependency injection container.
	/// </summary>
	/// <typeparam name="TInboxStore">The type of inbox store to register. Must implement <see cref="IInboxStore"/>.</typeparam>
	/// <returns>The same <see cref="IServiceCollection"/> instance, enabling method chaining.</returns>
	public static IServiceCollection AddXInboxStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInboxStore>(this IServiceCollection services)
		where TInboxStore : class, IInboxStore
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IInboxStore, TInboxStore>();
		return services;
	}

	internal static ServiceDescriptor WithFactory(
		this ServiceDescriptor descriptor,
		Func<IServiceProvider, object> factory)
	{
		_ = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
		_ = factory ?? throw new ArgumentNullException(nameof(factory));

		return ServiceDescriptor
			.Describe(
				descriptor.ServiceType,
				factory,
				descriptor.Lifetime);
	}

	/// <summary>
	/// Registers the event store, outbox store, and inbox store services with the dependency injection container.
	/// </summary>
	/// <remarks>The outbox store requires dynamic code: claiming events filters over a joined outbox row. The
	/// event and inbox stores alone do not; register them with <see cref="AddXEventStore(IServiceCollection, Func{IServiceProvider, IDataUnitOfWork}?)"/>
	/// and <see cref="AddXInboxStore(IServiceCollection, Func{IServiceProvider, IDataUnitOfWork}?)"/> in an AOT application.</remarks>
	/// <param name="services">The service collection to add the services to.</param>
	/// <param name="factory">An optional factory function that creates an <see cref="IDataUnitOfWork"/> instance. If <see langword="null"/>,
	/// default registration is used.</param>
	/// <returns>The service collection to enable method chaining.</returns>
	[RequiresDynamicCode(OutboxDynamicCode)]
	[RequiresUnreferencedCode("ADO.NET event store registration uses generic instantiation.")]
	public static IServiceCollection AddXAllEventStores(this IServiceCollection services, Func<IServiceProvider, IDataUnitOfWork>? factory = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services
			.AddXEventStore(factory)
			.AddXOutboxStore(factory)
			.AddXInboxStore(factory);
	}

	/// <summary>
	/// Registers an event converter as a singleton service for converting data events to domain events.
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
		services.AddSingleton<IEventConverter<TDataEvent, TEvent>, TEventConverter>();
		services.AddSingleton<IEventConverter>(sp => sp.GetRequiredService<IEventConverter<TDataEvent, TEvent>>());
		return services;
	}

	/// <summary>
	/// Registers event converter implementations from the specified assemblies into the service collection.
	/// </summary>
	/// <remarks>Scans for non-generic, sealed classes that implement <see cref="IEventConverter{TSource,
	/// TTarget}"/> and registers them as singletons for both their specific interface and the base <see
	/// cref="IEventConverter"/> interface.</remarks>
	/// <param name="services">The service collection to add the event converters to.</param>
	/// <param name="assemblies">The assemblies to scan for event converter implementations. If empty, defaults to the EventConverterDomain
	/// assembly.</param>
	/// <returns>The service collection for method chaining.</returns>
	[RequiresUnreferencedCode("Scans the given assemblies for event converter types reflectively.")]
	public static IServiceCollection AddXEventConverters(this IServiceCollection services, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(assemblies);
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [typeof(EventConverterDomain).Assembly];

		IEnumerable<(Type InterfaceType, Type ImplementationType)> conversters = assembliesArray
			.SelectMany(a => a.GetTypes())
			.Where(t => t is
			{
				IsSealed: true,
				IsAbstract: false,
				IsClass: true,
				IsGenericType: false,
				IsGenericTypeDefinition: false
			})
			.SelectMany(t => t.GetInterfaces()
				.Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEventConverter<,>))
				.Select(i => (InterfaceType: i, ImplementationType: t)));

		foreach ((Type interfaceType, Type implementationType) in conversters)
		{
			services.AddSingleton(interfaceType, implementationType);
			services.AddSingleton(typeof(IEventConverter), sp => sp.GetRequiredService(interfaceType));
		}

		return services;
	}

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

	internal static object GetInstance(
		this IServiceProvider serviceProvider,
		ServiceDescriptor descriptor)
	{
		_ = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
		_ = descriptor ?? throw new ArgumentNullException(nameof(descriptor));

		if (descriptor.ImplementationInstance != null)
		{
			return descriptor.ImplementationInstance;
		}

		if (descriptor.ImplementationType != null)
		{
			return ActivatorUtilities
				.GetServiceOrCreateInstance(
					serviceProvider,
					descriptor.ImplementationType);
		}

		if (descriptor.ImplementationFactory is { })
		{
			return descriptor.ImplementationFactory(serviceProvider);
		}

		throw new InvalidOperationException(
			$"Unable to get instance from descriptor {descriptor.ServiceType.Name}.");
	}

	internal static ServiceDescriptor[] GetServiceDescriptors(
	 this IServiceCollection services,
	 Type serviceType)
	{
		if (serviceType.IsGenericTypeDefinition)
		{
			// For open generic types (e.g., IEventConsumer<>), match all closed implementations
			return [.. services.Where(service =>
				service.ServiceType.IsGenericType &&
				service.ServiceType.GetGenericTypeDefinition() == serviceType)];
		}

		// For non-generic or closed generic types, do exact match
		return [.. services.Where(service => service.ServiceType == serviceType)];
	}
}
