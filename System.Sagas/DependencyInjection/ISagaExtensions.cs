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
using System.Diagnostics.CodeAnalysis;
using System.Events.IntegrationEvents;
using System.Sagas;
using System.Sagas.Data;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers Xpandables.Sagas.</summary>
public static class ISagaExtensions
{
	/// <summary>
	/// Registers the saga engine and its defaults: <see cref="ISagaRegistry"/> (validated when the host starts),
	/// <see cref="ISagaStore"/> (<see cref="SagaStore"/>), <see cref="ISagaEngine"/>, <see cref="ISagaManager"/>,
	/// <see cref="ISagaFailurePolicy"/> (<see cref="SagaFailurePolicy"/>), <see cref="ISagaAuditStore"/>, the inbox consumer of
	/// the saga messages, the events unit of work, the correlation context, the integration event enricher and receiver, and
	/// the refresh of the instances gauge. Existing registrations are kept.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection.</returns>
	/// <remarks>Also register the outbox and inbox stores (<c>AddXOutboxStore</c>, <c>AddXInboxStore</c>), the relay
	/// (<c>AddXScheduler</c>, <c>AddXHostedScheduler</c>), the event converters, and add <see cref="SagaJsonContext"/> to the
	/// resolvers of the registered JSON options.</remarks>
	public static IServiceCollection AddXSagas(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		_ = services
			.AddXEventUnitOfWork()
			.AddXEventContextAccessor()
			.AddXIntegrationEventEnricher()
			.AddXIntegrationEventReceiver()
			.AddXXpandablesSagasCacheTypes();

		services.TryAddSingleton<ISagaRegistry, SagaRegistry>();
		services.TryAddSingleton<ISagaFailurePolicy, SagaFailurePolicy>();
		services.TryAddScoped<ISagaStore, SagaStore>();
		services.TryAddScoped<ISagaEngine, SagaEngine>();
		services.TryAddScoped<ISagaManager, SagaManager>();
		services.TryAddScoped<ISagaAuditStore, SagaAuditStore>();
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SagaRegistryValidator>());
		_ = services.AddOptions<SagaHealthOptions>();
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SagaMonitorService>());

		_ = services
			.AddXIntegrationEventConsumer<SagaTimeoutElapsed, SagaMessageConsumer<SagaTimeoutElapsed>>()
			.AddXIntegrationEventConsumer<SagaDeadlineElapsed, SagaMessageConsumer<SagaDeadlineElapsed>>()
			.AddXIntegrationEventConsumer<SagaCancellationRequested, SagaMessageConsumer<SagaCancellationRequested>>()
			.AddXIntegrationEventConsumer<SagaRetryRequested, SagaMessageConsumer<SagaRetryRequested>>();
		return services;
	}

	/// <summary>
	/// Registers a saga: builds its definition (its <c>Configure</c> runs now) and the inbox consumer of each event it
	/// handles. Registering a saga twice adds nothing; register every version that still has running instances.
	/// </summary>
	/// <typeparam name="TSaga">The saga.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection.</returns>
	/// <exception cref="SagaDefinitionException">The definition is invalid.</exception>
	public static IServiceCollection AddXSaga<TSaga>(this IServiceCollection services)
		where TSaga : Saga, new()
	{
		ArgumentNullException.ThrowIfNull(services);
		if (services.Any(descriptor => descriptor.ServiceType == typeof(SagaRegistration)
			&& descriptor.ImplementationInstance is SagaRegistration { Definition.SagaType: var type } && type == typeof(TSaga)))
		{
			return services;
		}

		ISagaDefinition definition = new TSaga().Build<TSaga>(services);
		return services.AddSingleton(new SagaRegistration(definition));
	}

	/// <summary>Registers a saga store of your own, replacing the default.</summary>
	/// <typeparam name="TStore">The store.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXSagaStore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStore>(this IServiceCollection services)
		where TStore : class, ISagaStore
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.Replace(ServiceDescriptor.Scoped<ISagaStore, TStore>());
	}

	/// <summary>Registers a failure policy of your own, replacing the default.</summary>
	/// <typeparam name="TPolicy">The policy.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXSagaFailurePolicy<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TPolicy>(this IServiceCollection services)
		where TPolicy : class, ISagaFailurePolicy
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.Replace(ServiceDescriptor.Singleton<ISagaFailurePolicy, TPolicy>());
	}

	/// <summary>Adds an audit sink (scoped): it receives the records of every committed change.</summary>
	/// <typeparam name="TSink">The sink.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXSagaAuditSink<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSink>(this IServiceCollection services)
		where TSink : class, ISagaAuditSink
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddEnumerable(ServiceDescriptor.Scoped<ISagaAuditSink, TSink>());
		return services;
	}

	/// <summary>Registers <see cref="SagaHealthCheck"/> under <paramref name="name"/> (once).</summary>
	/// <param name="services">The service collection.</param>
	/// <param name="name">The check's name.</param>
	/// <param name="failureStatus">The status reported when the check throws.</param>
	/// <param name="tags">The check's tags.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXSagaHealthCheck(
		this IServiceCollection services,
		string name = "sagas",
		HealthStatus? failureStatus = null,
		params string[] tags)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		services.TryAddSingleton<SagaHealthCheck>();
		_ = services.AddOptions<SagaHealthOptions>();
		_ = services.AddHealthChecks();
		services.Configure<HealthCheckServiceOptions>(options =>
		{
			if (!options.Registrations.Any(registration => registration.Name == name))
			{
				options.Registrations.Add(new HealthCheckRegistration(
					name, provider => provider.GetRequiredService<SagaHealthCheck>(), failureStatus, tags));
			}
		});
		return services;
	}

	/// <summary>Purges ended instances (and, optionally, old history) with the Xpandables.Events retention service
	/// (<c>AddXEventRetention</c>, which must be registered too).</summary>
	/// <param name="services">The service collection.</param>
	/// <param name="configure">Configures the retention.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXSagaRetention(this IServiceCollection services, Action<SagaRetentionOptions>? configure = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		_ = services.AddOptions<SagaRetentionOptions>();
		if (configure is not null)
		{
			_ = services.Configure(configure);
		}

		services.TryAddEnumerable(ServiceDescriptor.Scoped<IRetentionPurge, SagaRetentionPurge>());
		return services;
	}
}
