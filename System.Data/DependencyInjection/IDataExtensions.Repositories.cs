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
using System.Reflection;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

public static partial class IDataExtensions
{
	/// <summary>
	/// Registers a scoped data repository for the specified data type in the service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <remarks>This method throws an ArgumentNullException if the service collection is null. It is intended for
	/// use in dependency injection scenarios where a data repository is needed for the specified data type.</remarks>
	/// <typeparam name="TData">The type of data that the repository will manage. This type must be a class and should have public properties
	/// accessible at runtime.</typeparam>
	/// <returns>The updated IServiceCollection instance, allowing for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	[RequiresUnreferencedCode("The registered repository maps rows to entities reflectively.")]
	[RequiresDynamicCode("The registered repository maps rows to entities with code compiled at run time.")]
	public static IServiceCollection AddXDataRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>(
		this IServiceCollection services,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(services);
		services.Add(new ServiceDescriptor(typeof(IDataRepository<TData>), typeof(DataRepository<TData>), serviceLifetime));
		return services;
	}

	/// <summary>
	/// Registers a scoped data repository for the specified data type, enabling dependency injection of a repository that
	/// manages database connections within a scoped lifetime.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method when configuring services to ensure that each <see cref="IDataRepository{TData}"/> instance
	/// receives a new database connection scope per request. This approach supports proper resource management and
	/// isolation of database operations within each dependency injection scope.</remarks>
	/// <typeparam name="TData">Specifies the type of data managed by the repository. This type must be a class with public properties.</typeparam>
	/// <param name="factory">A factory function that provides an instance of IDataConnectionScope for each repository scope. Cannot be null.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <returns>The IServiceCollection instance, allowing for method chaining during service configuration.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="factory"/> is null.</exception>
	[RequiresUnreferencedCode("The registered repository maps rows to entities reflectively.")]
	[RequiresDynamicCode("The registered repository maps rows to entities with code compiled at run time.")]
	public static IServiceCollection AddXDataRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>(
		this IServiceCollection services,
		Func<IServiceProvider, IDataConnectionScope> factory,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(factory);

		// Pass the scope through the Func-based constructor so the repository owns and disposes it.
		// The scope produced here is dedicated to a single repository resolution and shared with
		// nobody; created inside this delegate it is invisible to the container, so without an owner
		// it — and the connection it rents — would leak once per resolution.
		ObjectFactory<DataRepository<TData>> objectFactory =
			ActivatorUtilities.CreateFactory<DataRepository<TData>>([typeof(Func<IDataConnectionScope>)]);

		services.Add(new ServiceDescriptor(typeof(IDataRepository<TData>), provider =>
		{
			Func<IDataConnectionScope> scopeFactory = () => factory(provider);
			return objectFactory(provider, [scopeFactory]);
		}, serviceLifetime));

		return services;
	}

	/// <summary>
	/// Registers a keyed scoped data repository service for the specified data type in the dependency injection
	/// container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method when you need to register multiple <see cref="IDataRepository{TData}"/> implementations
	/// distinguished by a key. This is useful in scenarios where different repository instances are required for
	/// different contexts or configurations.</remarks>
	/// <typeparam name="TData">Specifies the type of data that the repository will manage. This type must be a class with public properties.</typeparam>
	/// <param name="key">The unique key used to identify the repository service within the service collection. Cannot be null.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <returns>The updated IServiceCollection instance, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="key"/> is null.</exception>
	[RequiresUnreferencedCode("The registered repository maps rows to entities reflectively.")]
	[RequiresDynamicCode("The registered repository maps rows to entities with code compiled at run time.")]
	public static IServiceCollection AddXDataRepositoryKeyed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>(
		this IServiceCollection services,
		string key,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);

		// The repository works on the database registered with AddXData(key, …) when there is one, else on the default.
		services.Add(new ServiceDescriptor(typeof(IDataRepository<TData>), key, static (provider, serviceKey) =>
		{
			object? database = DatabaseKeyOf(provider, serviceKey);
			return new DataRepository<TData>(
				DatabaseService<IDataConnectionScope>(provider, database),
				DatabaseService<IDataSqlServiceAccessor>(provider, database),
				OptionalDatabaseService<IDataCommandInterceptor>(provider, database));
		}, serviceLifetime));
		return services;
	}

	/// <summary>
	/// Registers a keyed data repository service for the specified data type, enabling dependency injection of a scoped
	/// data connection within the service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method is intended for use in configuring services in a dependency injection container. It
	/// ensures that the data repository is scoped to the lifetime of the request and allows multiple repositories to be
	/// registered with distinct keys.</remarks>
	/// <typeparam name="TData">The type of data managed by the repository. Must be a class with public properties accessible at runtime.</typeparam>
	/// <param name="key">The unique key used to identify the data repository service within the service collection. Cannot be null.</param>
	/// <param name="factory">A factory function that creates an instance of IDataConnectionScope for managing database connections. Cannot be
	/// null.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <returns>The updated IServiceCollection instance, allowing for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/>, <paramref name="key"/>, or <paramref name="factory"/> is null.</exception>
	[RequiresUnreferencedCode("The registered repository maps rows to entities reflectively.")]
	[RequiresDynamicCode("The registered repository maps rows to entities with code compiled at run time.")]
	public static IServiceCollection AddXDataRepositoryKeyed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>(
		this IServiceCollection services,
		string key,
		Func<IServiceProvider, IDataConnectionScope> factory,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(factory);

		// See the non-keyed overload: the Func-based constructor gives the dedicated scope an owner
		// so it is disposed with the repository instead of leaking.
		ObjectFactory<DataRepository<TData>> objectFactory =
			ActivatorUtilities.CreateFactory<DataRepository<TData>>([typeof(Func<IDataConnectionScope>)]);

		services.Add(new ServiceDescriptor(typeof(IDataRepository<TData>), key, (provider, _) =>
		{
			Func<IDataConnectionScope> scopeFactory = () => factory(provider);
			return objectFactory(provider, [scopeFactory]);
		}, serviceLifetime));

		return services;
	}

	/// <summary>
	/// Registers a data repository implementation of the specified interface with the scoped service lifetime in the
	/// dependency injection container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <remarks>Use this method to enable dependency injection of a custom data repository throughout
	/// the application. If the repository type is already registered, this method will not overwrite the existing
	/// registration.</remarks>
	/// <typeparam name="TRepository">The type of the data repository interface to register. Must implement IDataRepository.</typeparam>
	/// <typeparam name="TImplementation">The concrete implementation type that fulfills the TRepository interface. Must have a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the repository registration added.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataRepository<TRepository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
		this IServiceCollection services,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TRepository : class, IDataRepository
		where TImplementation : class, TRepository
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAdd(new ServiceDescriptor(typeof(TRepository), typeof(TImplementation), serviceLifetime));

		return services;
	}

	/// <summary>
	/// Registers a keyed data repository implementation with the scoped service lifetime.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method enables registration of a data repository with a specific key, allowing retrieval by
	/// that key later. Ensure that the key is unique within the service collection to avoid conflicts.</remarks>
	/// <typeparam name="TRepository">Specifies the type of the data repository interface to be registered. Must implement IDataRepository.</typeparam>
	/// <typeparam name="TImplementation">Specifies the concrete implementation type for the data repository interface. Must provide public constructors and
	/// implement TRepository.</typeparam>
	/// <param name="key">The unique key used to identify the repository registration. Cannot be null.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <returns>The updated IServiceCollection instance for further configuration.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="key"/> is null.</exception>
	public static IServiceCollection AddXDataRepositoryKeyed<TRepository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
		this IServiceCollection services,
		string key,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TRepository : class, IDataRepository
		where TImplementation : class, TRepository
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);

		services.Add(new ServiceDescriptor(typeof(TRepository), key, typeof(TImplementation), serviceLifetime));

		return services;
	}

	/// <summary>
	/// Registers a scoped data repository service with the specified implementation and a factory for creating database
	/// connection scopes.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks><para>This method is typically used in dependency injection setups to ensure that the repository is
	/// created with the appropriate database connection scope. It is important that the factory function does not return
	/// null.</para>
	/// <para>The scope produced by <paramref name="factory"/> is created per resolution and is invisible to the
	/// container, so <typeparamref name="TImplementation"/> must dispose it (for example from its own
	/// <see cref="IDisposable.Dispose"/>); otherwise the connection it holds leaks. The built-in
	/// <see cref="DataRepository{TData}"/> does this when constructed through its
	/// <see cref="DataRepository{TData}(Func{IDataConnectionScope}, IDataSqlServiceAccessor, IDataCommandInterceptor?)"/>
	/// constructor.</para></remarks>
	/// <typeparam name="TRepository">The type of the data repository interface that the implementation will adhere to.</typeparam>
	/// <typeparam name="TImplementation">The concrete implementation type of the data repository that will be instantiated.</typeparam>
	/// <param name="factory">A factory function that provides an instance of IDataConnectionScope, which is used to manage database
	/// connections for the repository.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <returns>The IServiceCollection instance to allow for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="factory"/> is null.</exception>
	public static IServiceCollection AddXDataRepository<TRepository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
		this IServiceCollection services,
		Func<IServiceProvider, IDataConnectionScope> factory,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TRepository : class, IDataRepository
		where TImplementation : class, TRepository
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(factory);

		ObjectFactory<TImplementation> objectFactory =
			ActivatorUtilities.CreateFactory<TImplementation>([typeof(IDataConnectionScope)]);

		services.Add(new ServiceDescriptor(typeof(TRepository), provider =>
		{
			IDataConnectionScope dbConnectionScope = factory(provider);
			return objectFactory(provider, [dbConnectionScope]);
		}, serviceLifetime));

		return services;
	}

	/// <summary>
	/// Registers a keyed scoped service for a data repository implementation, allowing multiple repository types to be
	/// distinguished by a unique key within the service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method to register multiple implementations of the same repository interface, each
	/// distinguished by a unique key. Ensure that each key is unique within the service collection to prevent conflicts.
	/// The factory parameter allows for custom creation of database connection scopes for each repository
	/// instance.</remarks>
	/// <typeparam name="TRepository">The type of the data repository interface to register. Must implement IDataRepository.</typeparam>
	/// <typeparam name="TImplementation">The concrete implementation type of the repository. Must be a class and derive from TRepository.</typeparam>
	/// <param name="key">The unique key used to identify the registered repository service. Must not be null.</param>
	/// <param name="factory">A factory function that creates an IDataConnectionScope instance for managing database connections. Must not be
	/// null.</param>
	/// <param name="serviceLifetime">The lifetime of the service to register. Defaults to Transient.</param>
	/// <returns>The IServiceCollection instance with the keyed repository registration added, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/>, <paramref name="key"/>, or <paramref name="factory"/> is null.</exception>
	public static IServiceCollection AddXDataRepositoryKeyed<TRepository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(
		this IServiceCollection services,
		string key,
		Func<IServiceProvider, IDataConnectionScope> factory,
		ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
		where TRepository : class, IDataRepository
		where TImplementation : class, TRepository
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(factory);

		ObjectFactory<TImplementation> objectFactory =
			ActivatorUtilities.CreateFactory<TImplementation>([typeof(IDataConnectionScope)]);

		services.Add(new ServiceDescriptor(typeof(TRepository), key, (provider, _) =>
		{
			IDataConnectionScope dbConnectionScope = factory(provider);
			return objectFactory(provider, [dbConnectionScope]);
		}, serviceLifetime));

		return services;
	}

	/// <summary>
	/// Registers multiple data repository interfaces and their corresponding implementations with the specified
	/// service lifetime in the dependency injection container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method allows for registering multiple data repositories in a single call,
	/// ensuring that each interface and implementation pair is valid. It is useful for configuring repository
	/// dependencies in a modular and maintainable way.</remarks>
	/// <param name="lifetime">The lifetime with which to register each data repository service. Determines how long the service instance
	/// is retained by the container.</param>
	/// <param name="repositoryRegistrations">An array of tuples, each containing a data repository interface type and its corresponding implementation
	/// type to be registered. Each interface type must implement IDataRepository, and each implementation type must
	/// implement its associated interface.</param>
	/// <returns>The IServiceCollection instance with the specified data repository registrations added. This enables method
	/// chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="repositoryRegistrations"/> is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="repositoryRegistrations"/> is empty.</exception>
	/// <exception cref="ArgumentException">Thrown if any interface type does not implement IDataRepository, or if any implementation type does not
	/// implement its corresponding interface type.</exception>
	public static IServiceCollection AddXDataRepositories(
		this IServiceCollection services,
		ServiceLifetime lifetime,
		params (Type InterfaceType, Type ImplementationType)[] repositoryRegistrations)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(repositoryRegistrations);
		ArgumentOutOfRangeException.ThrowIfZero(repositoryRegistrations.Length, nameof(repositoryRegistrations));

		foreach ((Type? interfaceType, Type? implementationType) in repositoryRegistrations)
		{
			if (!typeof(IDataRepository).IsAssignableFrom(interfaceType))
			{
				throw new ArgumentException($"Interface type {interfaceType.Name} must implement IDataRepository.", nameof(repositoryRegistrations));
			}

			if (!interfaceType.IsAssignableFrom(implementationType))
			{
				throw new ArgumentException($"Implementation type {implementationType.Name} must implement {interfaceType.Name}.", nameof(repositoryRegistrations));
			}

			services.TryAdd(new ServiceDescriptor(interfaceType, implementationType, lifetime));
		}

		return services;
	}

	/// <summary>
	/// Registers all data repository implementations found in the specified assemblies with the provided service
	/// lifetime.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method scans each provided assembly for non-abstract, sealed classes that
	/// implement IDataRepository and registers them, along with their interfaces, in the service collection. Ensure
	/// that the assemblies contain the desired repository implementations. If no assemblies are provided, the
	/// calling assembly is scanned.</remarks>
	/// <param name="lifetime">The lifetime with which to register the discovered repository services. Determines how instances are managed
	/// by the dependency injection container.</param>
	/// <param name="assemblies">An array of assemblies to scan for classes implementing the IDataRepository interface. If no assemblies are
	/// specified, the calling assembly is used by default.</param>
	/// <returns>The IServiceCollection instance with the repository services registered, enabling method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="assemblies"/> is null.</exception>
	[RequiresUnreferencedCode("Scanning assemblies for repository types reads their interfaces reflectively.")]
	[RequiresDynamicCode("The registered repository maps rows to entities with code compiled at run time.")]
	public static IServiceCollection AddXDataRepositories(
		this IServiceCollection services,
		ServiceLifetime lifetime,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(assemblies);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		foreach (Assembly assembly in assembliesArray)
		{
			Type[] types = assembly.GetTypes();
			IEnumerable<Type> repositoryTypes = types
				.Where(t => t.IsClass && t.IsSealed && !t.IsAbstract && typeof(IDataRepository).IsAssignableFrom(t));

			foreach (Type? implementationType in repositoryTypes)
			{
				IEnumerable<Type> interfaceTypes = implementationType.GetInterfaces()
					.Where(i => i != typeof(IDataRepository) && typeof(IDataRepository).IsAssignableFrom(i));
				foreach (Type? interfaceType in interfaceTypes)
				{
					services.TryAdd(new ServiceDescriptor(interfaceType, implementationType, lifetime));
				}
			}
		}

		return services;
	}
}
