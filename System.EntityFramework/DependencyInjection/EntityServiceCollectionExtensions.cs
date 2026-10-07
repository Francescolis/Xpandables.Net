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
using System.Reflection;

using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides traditional extension methods for Entity Framework service registrations.
/// </summary>
public static class EntityServiceCollectionExtensions
{
	/// <summary>
	/// Adds the specified data context type to the service collection with configurable options and lifetimes.
	/// </summary>
	public static IServiceCollection AddXDataContext<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TDataContext>(
		this IServiceCollection services,
		Action<DbContextOptionsBuilder>? optionsAction = null,
		ServiceLifetime contextLifetime = ServiceLifetime.Scoped,
		ServiceLifetime optionsLifetime = ServiceLifetime.Scoped)
		where TDataContext : DataContext
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddDbContext<TDataContext>(optionsAction, contextLifetime, optionsLifetime);
	}

	/// <summary>
	/// Adds a factory for creating instances of the specified data context type to the service collection.
	/// </summary>
	public static IServiceCollection AddXDataContextFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TDataContext>(
		this IServiceCollection services,
		Action<IServiceProvider, DbContextOptionsBuilder> optionsAction,
		ServiceLifetime factoryLifetime = ServiceLifetime.Singleton)
		where TDataContext : DataContext
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddDbContextFactory<TDataContext>(optionsAction, factoryLifetime);
	}

	/// <summary>
	/// Adds default unit of work services with a specific <see cref="DataContext"/> to the specified service collection:
	/// <see cref="IEntityUnitOfWork{TContext}"/> as <see cref="EntityUnitOfWork{TContext}"/> (scoped), and
	/// <see cref="IEntityUnitOfWork"/> as the same instance.
	/// </summary>
	/// <typeparam name="TDataContext">The type of the DataContext.</typeparam>
	/// <returns>The service collection so that additional calls can be chained.</returns>
	/// <exception cref="ArgumentNullException">Thrown when services is null.</exception>
	public static IServiceCollection AddXEntityUnitOfWorkDefault<TDataContext>(this IServiceCollection services)
		where TDataContext : DataContext
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXEntityUnitOfWork<IEntityUnitOfWork<TDataContext>, EntityUnitOfWork<TDataContext>>();
		services.ReplaceService(ServiceDescriptor.Scoped<IEntityUnitOfWork>(static provider => provider.GetRequiredService<IEntityUnitOfWork<TDataContext>>()));

		return services;
	}

	/// <summary>
	/// Adds the specified implementation of the unit of work pattern to the service collection with a scoped
	/// lifetime.
	/// </summary>
	/// <remarks>This method registers TUnitOfWork as the implementation for IEntityUnitOfWork using scoped
	/// lifetime. Each scope (such as a web request) will receive its own instance of TUnitOfWork.</remarks>
	/// <typeparam name="TUnitOfWork">The type that implements the IEntityUnitOfWork interface to be registered. Must be a class with a public
	/// constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the unit of work service registered. This enables method chaining.</returns>
	public static IServiceCollection AddXEntityUnitOfWork<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TUnitOfWork>(this IServiceCollection services)
		where TUnitOfWork : class, IEntityUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.ReplaceService(ServiceDescriptor.Scoped<IEntityUnitOfWork, TUnitOfWork>());
	}

	/// <summary>
	/// Adds a keyed scoped registration of the specified unit of work implementation to the service collection.
	/// </summary>
	/// <remarks>Use this method to register multiple IEntityUnitOfWork implementations distinguished by a
	/// key. This enables resolving different unit of work types by key at runtime.</remarks>
	/// <typeparam name="TUnitOfWork">The type of the unit of work to register. Must implement the IEntityUnitOfWork interface and have a public
	/// constructor.</typeparam>
	/// <param name="services"></param>
	/// <param name="key">The unique key that identifies the unit of work registration. Cannot be null.</param>
	/// <returns>The IServiceCollection instance with the new keyed unit of work registration added.</returns>
	public static IServiceCollection AddXEntityUnitOfWorkKeyed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TUnitOfWork>(this IServiceCollection services, string key)
		where TUnitOfWork : class, IEntityUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);
		return services.ReplaceService(ServiceDescriptor.KeyedScoped<IEntityUnitOfWork, TUnitOfWork>(key));
	}

	/// <summary>
	/// Registers the specified unit of work implementation with the dependency injection container using a scoped
	/// lifetime.
	/// </summary>
	/// <remarks>Use this method to configure dependency injection for unit of work patterns in test
	/// scenarios or applications that require scoped lifetimes. Each scope will receive its own instance of the
	/// unit of work implementation.</remarks>
	/// <typeparam name="TInterface">The interface type that represents the unit of work contract. Must implement IEntityUnitOfWork.</typeparam>
	/// <typeparam name="TImplementation">The concrete type that implements the unit of work interface. Must have a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance for chaining additional service registrations.</returns>
	public static IServiceCollection AddXEntityUnitOfWork<TInterface, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services)
		where TInterface : class, IEntityUnitOfWork
		where TImplementation : class, TInterface
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.ReplaceService(ServiceDescriptor.Scoped<TInterface, TImplementation>());
	}

	/// <summary>
	/// Registers a keyed scoped unit of work service with the specified interface and implementation types in the
	/// dependency injection container.
	/// </summary>
	/// <remarks>Use this method to register multiple unit of work implementations under different
	/// keys, allowing keyed resolution of IEntityUnitOfWork services. This is useful when your application requires more
	/// than one unit of work implementation to be resolved by key.</remarks>
	/// <typeparam name="TInterface">The interface type of the unit of work to register. Must implement IEntityUnitOfWork.</typeparam>
	/// <typeparam name="TImplementation">The concrete implementation type of the unit of work to register. Must implement TInterface and have a
	/// public constructor.</typeparam>
	/// <param name="services"></param>
	/// <param name="key">The unique key that identifies the registration. Cannot be null.</param>
	/// <returns>The IServiceCollection instance for chaining additional service registrations.</returns>
	public static IServiceCollection AddXEntityUnitOfWorkKeyed<TInterface, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services, string key)
		where TInterface : class, IEntityUnitOfWork
		where TImplementation : class, TInterface
	{
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(services);
		return services.ReplaceService(ServiceDescriptor.KeyedScoped<TInterface, TImplementation>(key));
	}

	/// <summary>
	/// Adds a custom repository implementation to the service collection, unless <typeparamref name="TRepository"/> is
	/// already registered.
	/// </summary>
	/// <typeparam name="TRepository">The repository interface type.</typeparam>
	/// <typeparam name="TImplementation">The repository implementation type.</typeparam>
	/// <param name="services"></param>
	/// <param name="lifetime">The service lifetime.</param>
	/// <returns>The service collection so that additional calls can be chained.</returns>
	/// <exception cref="ArgumentNullException">Thrown when services is null.</exception>
	public static IServiceCollection AddXEntityRepository<TRepository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services,
		ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRepository : class, IEntityRepository
		where TImplementation : class, TRepository
	{
		ArgumentNullException.ThrowIfNull(services);

		services.ReplaceService(new ServiceDescriptor(typeof(TRepository), typeof(TImplementation), lifetime));

		return services;
	}

	/// <summary>
	/// Adds multiple repositories that implement <see cref="IEntityRepository"/> interface to the service collection; a
	/// type already registered is left as it is.
	/// </summary>
	/// <param name="services"></param>
	/// <param name="lifetime">The service lifetime.</param>
	/// <param name="repositoryRegistration">The first registration: an interface type and its implementation type.</param>
	/// <param name="repositoryRegistrations">More registrations.</param>
	/// <returns>The service collection so that additional calls can be chained.</returns>
	/// <exception cref="ArgumentNullException">Thrown when services or repositoryRegistrations is null, or a type of a
	/// registration is null.</exception>
	/// <exception cref="ArgumentException">Thrown when an interface type does not implement <see cref="IEntityRepository"/>,
	/// or an implementation type does not implement its interface type.</exception>
	public static IServiceCollection AddXEntityRepositories(this IServiceCollection services,
		ServiceLifetime lifetime,
		(Type InterfaceType, Type ImplementationType) repositoryRegistration,
		params (Type InterfaceType, Type ImplementationType)[] repositoryRegistrations)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(repositoryRegistrations);

		Add(services, lifetime, repositoryRegistration, nameof(repositoryRegistration));
		foreach ((Type, Type) registration in repositoryRegistrations)
		{
			Add(services, lifetime, registration, nameof(repositoryRegistrations));
		}

		return services;

		static void Add(IServiceCollection services, ServiceLifetime lifetime, (Type InterfaceType, Type ImplementationType) registration, string parameterName)
		{
			(Type? interfaceType, Type? implementationType) = registration;
			ArgumentNullException.ThrowIfNull(interfaceType, parameterName);
			ArgumentNullException.ThrowIfNull(implementationType, parameterName);

			if (!typeof(IEntityRepository).IsAssignableFrom(interfaceType))
			{
				throw new ArgumentException(
					$"Interface type {interfaceType.Name} must implement IEntityRepository.", parameterName);
			}

			if (!interfaceType.IsAssignableFrom(implementationType))
			{
				throw new ArgumentException(
					$"Implementation type {implementationType.Name} must implement {interfaceType.Name}.", parameterName);
			}

			services.TryAdd(new ServiceDescriptor(interfaceType, implementationType, lifetime));
		}
	}

	/// <summary>
	/// Registers repository implementations found in the specified assemblies with the provided service lifetime.
	/// </summary>
	/// <remarks>This method scans the given assemblies for sealed, non-abstract classes that
	/// implement IEntityRepository and registers them with the dependency injection container using their implemented
	/// interfaces. Only interfaces derived from IEntityRepository are registered, and a type already registered is left
	/// as it is. Ensure that the assemblies contain the desired repository implementations before calling this
	/// method.</remarks>
	/// <param name="services"></param>
	/// <param name="lifetime">The lifetime to use when registering repository services. Determines how long each service instance is
	/// retained by the dependency injection container.</param>
	/// <param name="assembly">The first assembly to scan for repository implementations.</param>
	/// <param name="assemblies">More assemblies to scan.</param>
	/// <returns>The IServiceCollection instance that can be used to further configure services.</returns>
	/// <exception cref="ArgumentNullException">Thrown when services, assembly or assemblies is null, or assemblies
	/// contains null.</exception>
	[RequiresUnreferencedCode("Requires unreferenced code.")]
	public static IServiceCollection AddXEntityRepositories(this IServiceCollection services,
		ServiceLifetime lifetime,
		Assembly assembly,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(assembly);
		ArgumentNullException.ThrowIfNull(assemblies);

		foreach (Assembly scanned in (Assembly[])[assembly, .. assemblies])
		{
			ArgumentNullException.ThrowIfNull(scanned, nameof(assemblies));
			Type[] types = scanned.GetTypes();
			IEnumerable<Type> repositoryTypes = types
				.Where(t => t.IsClass && t.IsSealed && !t.IsAbstract && typeof(IEntityRepository).IsAssignableFrom(t));

			foreach (Type? implementationType in repositoryTypes)
			{
				IEnumerable<Type> interfaceTypes = implementationType.GetInterfaces()
					.Where(i => i != typeof(IEntityRepository) && typeof(IEntityRepository).IsAssignableFrom(i));

				foreach (Type? interfaceType in interfaceTypes)
				{
					services.TryAdd(new ServiceDescriptor(interfaceType, implementationType, lifetime));
				}
			}
		}

		return services;
	}

	// An explicit registration: it replaces the registrations of the service under the same key, whatever the order.
	private static IServiceCollection ReplaceService(this IServiceCollection services, ServiceDescriptor descriptor)
	{
		for (int index = services.Count - 1; index >= 0; index--)
		{
			if (services[index].ServiceType == descriptor.ServiceType && Equals(services[index].ServiceKey, descriptor.ServiceKey))
			{
				services.RemoveAt(index);
			}
		}

		services.Add(descriptor);
		return services;
	}
}
