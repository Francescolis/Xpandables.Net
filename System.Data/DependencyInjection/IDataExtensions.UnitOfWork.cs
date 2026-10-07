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
	/// Adds the Data unit of work implementation to the service collection for dependency injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>This method registers the <c>DataUnitOfWork</c> as the implementation for the unit of
	/// work pattern, over a scoped connection scope shared with the repositories of the same DI scope. It needs a
	/// connection factory registered beside it, and registers no interceptor: add one with
	/// <see cref="AddXDataCommandInterceptor(IServiceCollection, Action{DataCommandInterceptorOptions})"/>.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the XData unit of work service registered.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataUnitOfWork(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return AddDataUnitOfWorkCore(services);
	}

	/// <summary>
	/// Registers <see cref="DataUnitOfWork"/> over the DI scope's connection scope, with everything it needs besides a
	/// connection factory and a SQL service accessor (TryAdd, so an earlier registration wins). The unit of work and
	/// every repository resolved in a DI scope share that scope's connection, and the container disposes it. No
	/// interceptor is forced on the caller.
	/// </summary>
	private static IServiceCollection AddDataUnitOfWorkCore(IServiceCollection services)
	{
		AddDataScopeServices(services);
		return services.ReplaceService(ServiceDescriptor.Scoped<IDataUnitOfWork>(static provider => CreateUnitOfWork(provider, databaseKey: null)));
	}

	// What a unit of work works on, unless registered already.
	private static void AddDataScopeServices(IServiceCollection services)
	{
		services.TryAddSingleton<IDataConnectionScopeFactory, DataConnectionScopeFactory>();
		services.TryAddScoped(static provider => provider.GetRequiredService<IDataConnectionScopeFactory>().CreateScope());
		services.TryAddSingleton<IDataSqlServiceAccessor, DataSqlServiceAccessor>();
	}

	/// <summary>
	/// Builds a <see cref="DataUnitOfWork"/> over a database's scope. Its two three-parameter constructors are
	/// ambiguous for the container, so every registration of the type goes through here.
	/// </summary>
	private static DataUnitOfWork CreateUnitOfWork(IServiceProvider provider, object? databaseKey) => new(
		DatabaseService<IDataConnectionScope>(provider, databaseKey),
		DatabaseService<IDataSqlServiceAccessor>(provider, databaseKey),
		OptionalDatabaseService<IDataCommandInterceptor>(provider, databaseKey));

	/// <summary>
	/// Registers the specified unit of work implementation as a scoped service in the dependency injection
	/// container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method to configure the unit of work pattern for data access in
	/// applications. The registered unit of work will have a scoped lifetime, ensuring a single instance is used
	/// within each request scope.</remarks>
	/// <typeparam name="TUnitOfWork">The type of the unit of work to register. Must be a class that implements the IDataUnitOfWork interface and
	/// has a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance to allow for method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataUnitOfWork<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TUnitOfWork>(this IServiceCollection services)
		where TUnitOfWork : class, IDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);

		// DataUnitOfWork has two three-parameter constructors the container cannot choose between: use the scope one.
		if (typeof(TUnitOfWork) == typeof(DataUnitOfWork))
		{
			return AddDataUnitOfWorkCore(services);
		}

		AddDataScopeServices(services);
		return services.ReplaceService(ServiceDescriptor.Scoped<IDataUnitOfWork, TUnitOfWork>());
	}

	/// <summary>
	/// Registers a keyed, scoped unit of work service of the specified type for dependency injection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method when multiple IDataUnitOfWork implementations are required and need
	/// to be resolved by a unique key. This enables scenarios where different units of work are selected at runtime
	/// based on the provided key.</remarks>
	/// <typeparam name="TUnitOfWork">The type of the unit of work to register. Must implement the IDataUnitOfWork interface and have a public
	/// constructor.</typeparam>
	/// <param name="key">The unique key that identifies the registered unit of work service. Cannot be null.</param>
	/// <returns>The IServiceCollection instance that can be used to further configure the service collection.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="key"/> is null.</exception>
	public static IServiceCollection AddXDataUnitOfWorkKeyed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TUnitOfWork>(this IServiceCollection services, string key)
		where TUnitOfWork : class, IDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);
		if (typeof(TUnitOfWork) == typeof(DataUnitOfWork))
		{
			return services.ReplaceService(ServiceDescriptor.KeyedScoped<IDataUnitOfWork>(key,
				static (provider, serviceKey) => CreateUnitOfWork(provider, DatabaseKeyOf(provider, serviceKey))));
		}

		// Built on the database registered with AddXData(key, …) when there is one, else on the default.
		Func<IServiceProvider, object?, TUnitOfWork> activate = DatabaseActivator<TUnitOfWork>();
		return services.ReplaceService(ServiceDescriptor.KeyedScoped<IDataUnitOfWork>(key,
			(provider, serviceKey) => activate(provider, DatabaseKeyOf(provider, serviceKey))));
	}

	/// <summary>
	/// Registers a scoped service for the specified unit of work interface and its implementation in the dependency
	/// injection container.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method to configure dependency injection for unit of work patterns, ensuring
	/// that requests for the specified interface resolve to the provided implementation within the scope of a
	/// request.</remarks>
	/// <typeparam name="TInterface">The interface type that represents a unit of work and must implement IDataUnitOfWork.</typeparam>
	/// <typeparam name="TImplementation">The concrete type that implements the specified interface and must have a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance that this method was called on, to support method chaining.</returns>
	public static IServiceCollection AddXDataUnitOfWork<TInterface, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services)
		where TInterface : class, IDataUnitOfWork
		where TImplementation : class, TInterface
	{
		ArgumentNullException.ThrowIfNull(services);
		AddDataScopeServices(services);
		return services.ReplaceService(typeof(TImplementation) == typeof(DataUnitOfWork)
			? ServiceDescriptor.Scoped<TInterface>(static provider => (TInterface)(object)CreateUnitOfWork(provider, databaseKey: null))
			: ServiceDescriptor.Scoped<TInterface, TImplementation>());
	}

	/// <summary>
	/// Registers a keyed, scoped service for a specified data unit of work interface and its implementation in the
	/// service collection.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>Use this method to register multiple implementations of the same data unit of work
	/// interface, each associated with a unique key. This enables resolving specific implementations by key at
	/// runtime, which is useful in scenarios where different data contexts or strategies are required.</remarks>
	/// <typeparam name="TInterface">The interface type that extends IDataUnitOfWork to be registered as a service.</typeparam>
	/// <typeparam name="TImplementation">The concrete implementation type that must derive from TInterface and provide a public constructor.</typeparam>
	/// <param name="key">The unique non-null key used to identify the service registration for keyed resolution.</param>
	/// <returns>The IServiceCollection instance that this method was called on, to support method chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> or <paramref name="key"/> is null.</exception>
	public static IServiceCollection AddXDataUnitOfWorkKeyed<TInterface, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services, string key)
		where TInterface : class, IDataUnitOfWork
		where TImplementation : class, TInterface
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(key);
		if (typeof(TImplementation) == typeof(DataUnitOfWork))
		{
			return services.ReplaceService(ServiceDescriptor.KeyedScoped<TInterface>(key,
				static (provider, serviceKey) => (TInterface)(object)CreateUnitOfWork(provider, DatabaseKeyOf(provider, serviceKey))));
		}

		Func<IServiceProvider, object?, TImplementation> activate = DatabaseActivator<TImplementation>();
		return services.ReplaceService(ServiceDescriptor.KeyedScoped<TInterface>(key,
			(provider, serviceKey) => activate(provider, DatabaseKeyOf(provider, serviceKey))));
	}
}
