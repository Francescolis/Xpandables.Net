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
using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using System.Composition;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
public static class NetServiceCollectionExtensions
{
	/// <summary>
	/// Adds a singleton implementation of IJsonSerializerContext to the service collection using the specified
	/// context type.
	/// </summary>
	/// <remarks>If an IJsonSerializerContext service is already registered, this method does not
	/// overwrite the existing registration. This method is typically used during application startup to configure
	/// JSON serialization services for dependency injection.</remarks>
	/// <typeparam name="TJsonSerializerContext">The type that implements IJsonSerializerContext to be registered as a singleton. Must have a public
	/// constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the IJsonSerializerContext service registered.</returns>
	public static IServiceCollection AddXJsonSerializerContext<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TJsonSerializerContext>(this IServiceCollection services)
		where TJsonSerializerContext : class, IJsonSerializerContext
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IJsonSerializerContext, TJsonSerializerContext>();
		return services;
	}

	/// <summary>
	/// Adds the default implementation of the JSON serializer context to the service collection.
	/// </summary>
	/// <remarks>This method registers <see cref="IJsonSerializerContext"/> as a singleton service if
	/// it has not already been registered. Call this method during application startup to enable JSON serialization
	/// features.</remarks>
	/// <returns>The current <see cref="IServiceCollection"/> instance for method chaining.</returns>
	public static IServiceCollection AddXJsonSerializerContext(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXJsonSerializerContext<DefaultJsonSerializerContext>();
		return services;
	}

	/// <summary>
	/// Adds a singleton implementation of the specified HTTP status code extension to the service collection.
	/// </summary>
	/// <remarks>This method registers the specified HTTP status code extension as a singleton service for dependency
	/// injection. Subsequent requests for IHttpStatusCodeExtension will resolve to the registered implementation.</remarks>
	/// <typeparam name="THttpStatusCodeExtension">The type of the HTTP status code extension to register. Must implement the IHttpStatusCodeExtension interface and have a
	/// public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the HTTP status code extension registered.</returns>
	public static IServiceCollection AddXHttpStatusCodeExtension<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THttpStatusCodeExtension>(this IServiceCollection services)
		where THttpStatusCodeExtension : class, IHttpStatusCodeExtension
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IHttpStatusCodeExtension, THttpStatusCodeExtension>();
		return services;
	}

	/// <summary>
	/// Adds the default HTTP status code extension to the service collection for dependency injection.
	/// </summary>
	/// <remarks>This method registers the default implementation of the HTTP status code extension. Call this method
	/// during application startup to enable HTTP status code extension services.</remarks>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	public static IServiceCollection AddXHttpStatusCodeExtension(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXHttpStatusCodeExtension<HttpStatusCodeExtension>();
	}

	/// <summary>
	/// Registers a singleton implementation of the specified cache type resolver in the service collection.
	/// </summary>
	/// <remarks>Use this method to configure dependency injection for event cache type resolution. If
	/// an IEventCacheTypeResolver is already registered, this method will not overwrite the existing
	/// registration.</remarks>
	/// <typeparam name="TCacheTypeResolver">The type of cache type resolver to register. Must implement the ICacheTypeResolver interface
	/// and have a public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the cache type resolver registered.</returns>
	public static IServiceCollection AddXCacheTypeResolver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TCacheTypeResolver>(this IServiceCollection services)
		where TCacheTypeResolver : class, ICacheTypeResolver
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<ICacheTypeResolver, TCacheTypeResolver>();
		return services;
	}

	/// <summary>
	/// Adds the specified cache type resolver implementation to the service collection as a singleton.
	/// </summary>
	/// <remarks>If an ICacheTypeResolver service is already registered, this method does not
	/// overwrite the existing registration.</remarks>
	/// <param name="services">The IServiceCollection instance to which the cache type resolver will be added.</param>
	/// <param name="cacheTypeResolver">The type that implements the ICacheTypeResolver interface. Must have a public constructor.</param>
	/// <returns>The IServiceCollection instance for chaining additional configuration calls.</returns>
	public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type cacheTypeResolver)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton(typeof(ICacheTypeResolver), cacheTypeResolver);
		return services;
	}

	/// <summary>
	/// Adds the default implementation of the ICacheTypeResolver service to the service collection.
	/// </summary>
	/// <remarks>This method registers CacheTypeResolver as a singleton service for the
	/// ICacheTypeResolver interface if it has not already been registered. Call this method during application
	/// startup to enable type resolution for caching scenarios.</remarks>
	/// <returns>The IServiceCollection instance with the ICacheTypeResolver service registered.</returns>
	public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<ICacheTypeResolver, CacheTypeResolver>();
		return services;
	}

	/// <summary>
	/// Adds the default implementation of the ICacheTypeResolver service to the service collection.
	/// </summary>
	/// <param name="services"></param>
	/// <param name="memoryAwareCache">An optional memory-aware cache instance to use for type resolution. If null, a default cache will be used.</param>
	/// <remarks>This method registers CacheTypeResolver as a singleton service for the
	/// ICacheTypeResolver interface if it has not already been registered. Call this method during application
	/// startup to enable type resolution for caching scenarios.</remarks>
	/// <returns>The IServiceCollection instance with the ICacheTypeResolver service registered.</returns>
	public static IServiceCollection AddXCacheTypeResolver(
		this IServiceCollection services,
		MemoryAwareCache<string, Type>? memoryAwareCache = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		if (memoryAwareCache == null)
		{
			services.TryAddSingleton<ICacheTypeResolver, CacheTypeResolver>();
		}
		else
		{
			services.TryAddSingleton<ICacheTypeResolver>(_ => new CacheTypeResolver(memoryAwareCache));
		}

		return services;
	}

	/// <summary>
	/// Adds the default cache type resolver to the service collection.
	/// </summary>
	/// <param name="services"></param>
	/// <param name="assemblies">An optional array of assemblies to register for type resolution. If no assemblies are provided, all non-legacy
	/// assemblies will be registered.</param>
	/// <remarks>This method registers the CacheTypeResolver as the implementation for
	/// cache type resolution. Call this method during application startup to enable cache type resolution
	/// services.</remarks>
	/// <returns>The same IServiceCollection instance, allowing for method chaining.</returns>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXCacheTypeResolver();
		CacheTypeResolver.RegisterAssemblies(assemblies);
		return services;
	}

	/// <summary>
	/// Adds the default cache type resolver to the service collection.
	/// </summary>
	/// <param name="services"></param>
	/// <param name="memoryAwareCache">A memory-aware cache instance to use for type resolution. Cannot be null.</param>
	/// <param name="assemblies">An optional array of assemblies to register for type resolution. If no assemblies are provided, all non-legacy
	/// assemblies will be registered.</param>
	/// <remarks>This method registers the CacheTypeResolver as the implementation for
	/// cache type resolution. Call this method during application startup to enable cache type resolution
	/// services.</remarks>
	/// <returns>The same IServiceCollection instance, allowing for method chaining.</returns>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static IServiceCollection AddXCacheTypeResolver(
		this IServiceCollection services,
		MemoryAwareCache<string, Type> memoryAwareCache,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(memoryAwareCache);

		services.AddXCacheTypeResolver(memoryAwareCache);
		CacheTypeResolver.RegisterAssemblies(assemblies);
		return services;
	}

	/// <summary>
	/// Registers a type resolver for Cache that scans the specified assemblies and filters types using the provided
	/// predicate.
	/// </summary>
	/// <remarks>This method uses reflection to load types from assemblies, which may impact trimming and linking
	/// scenarios. The resolver will only include types that satisfy the specified predicate.</remarks>
	/// <param name="services"></param>
	/// <param name="predicate">A delegate that determines whether a given type should be included by the resolver. Cannot be null.</param>
	/// <param name="assemblies">The assemblies to scan for types. At least one assembly must be provided.</param>
	/// <returns>The service collection with the Cache type resolver registered. This enables further chaining of service
	/// configuration.</returns>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services, Predicate<Type> predicate, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCacheTypeResolver();
		CacheTypeResolver.RegisterAssemblies(predicate, assemblies);
		return services;
	}

	/// <summary>
	/// Registers a type resolver for Cache that scans the specified assemblies and filters types using the provided
	/// predicate.
	/// </summary>
	/// <remarks>This method uses reflection to load types from assemblies, which may impact trimming and linking
	/// scenarios. The resolver will only include types that satisfy the specified predicate.</remarks>
	/// <param name="services"></param>
	/// <param name="predicate">A delegate that determines whether a given type should be included by the resolver. Cannot be null.</param>
	/// <param name="memoryAwareCache">A memory-aware cache instance to use for type resolution. Cannot be null.</param>
	/// <param name="assemblies">The assemblies to scan for types. At least one assembly must be provided.</param>
	/// <returns>The service collection with the Cache type resolver registered. This enables further chaining of service
	/// configuration.</returns>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static IServiceCollection AddXCacheTypeResolver(
		this IServiceCollection services,
		Predicate<Type> predicate,
		MemoryAwareCache<string, Type> memoryAwareCache,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCacheTypeResolver(memoryAwareCache);
		CacheTypeResolver.RegisterAssemblies(predicate, assemblies);
		return services;
	}

	/// <summary>
	/// Adds X service exports to the specified service collection using the provided configuration.
	/// </summary>
	/// <remarks>This method uses Managed Extensibility Framework (MEF) composition, which relies on reflection and
	/// runtime code generation. It is not compatible with trimming or ahead-of-time compilation scenarios.</remarks>
	/// <param name="services">The service collection to which the X service exports will be added. Cannot be null.</param>
	/// <param name="configuration">The configuration used to configure the X service exports. Cannot be null.</param>
	/// <returns>The service collection with the X service exports registered. This enables further chaining of service
	/// configuration methods.</returns>
	[RequiresAssemblyFiles]
	[RequiresUnreferencedCode("AddXServiceExports uses MEF composition which relies on reflection.")]
	[RequiresDynamicCode("AddXServiceExports uses MEF composition which relies on runtime code generation.")]
	public static IServiceCollection AddXServiceExports(this IServiceCollection services, IConfiguration configuration)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configuration);

		return services.AddXServiceExports(configuration, _ => { });
	}

	/// <summary>
	/// Adds MEF-based service exports to the specified service collection using the provided configuration and export
	/// options.
	/// </summary>
	/// <remarks>This method relies on MEF composition, which uses reflection and runtime code generation. It is not
	/// compatible with trimming or AOT scenarios. The method configures and registers services exported via MEF according
	/// to the specified options and configuration.</remarks>
	/// <param name="services">The service collection to which the MEF exports will be added. Cannot be null.</param>
	/// <param name="configuration">The configuration source used to configure the exported services. Cannot be null.</param>
	/// <param name="configureOptions">An action to configure export options for MEF composition. Cannot be null.</param>
	/// <returns>The same service collection instance with the MEF exports registered.</returns>
	[RequiresAssemblyFiles]
	[RequiresUnreferencedCode("AddXServiceExports uses MEF composition which relies on reflection.")]
	[RequiresDynamicCode("AddXServiceExports uses MEF composition which relies on runtime code generation.")]
	public static IServiceCollection AddXServiceExports(this IServiceCollection services, IConfiguration configuration, Action<ExportOptions> configureOptions)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configuration);
		ArgumentNullException.ThrowIfNull(configureOptions);

		ExportOptions options = new();
		configureOptions(options);

		ServiceExportExtensions.ApplyServiceExports<IAddServiceExport>(
			options, exports =>
			{
				foreach (IAddServiceExport export in exports)
				{
					export.AddServices(services, configuration);
				}
			});

		return services;
	}

	/// <summary>
	/// Adds all services implementing the <see cref="IAddService"/> interface from the specified assemblies to the service
	/// collection using the provided configuration.
	/// </summary>
	/// <remarks>This method scans the provided assemblies for non-abstract, non-generic types that
	/// implement IAddService and invokes their AddServices method to register services. The method may be trimmed
	/// when publishing with trimming enabled; ensure that all required types are preserved.</remarks>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <param name="configuration">The configuration to be used when adding services. Cannot be null.</param>
	/// <param name="assemblies">The assemblies to scan for types implementing IAddService. If no assemblies are specified, the calling
	/// assembly is used by default.</param>
	/// <returns>The IServiceCollection instance with the discovered service exports added.</returns>
	[RequiresUnreferencedCode("AddXServiceExports scans assemblies via reflection which is not compatible with trimming.")]
	[RequiresDynamicCode("AddXServiceExports uses Activator.CreateInstance which requires runtime code generation.")]
	public static IServiceCollection AddXServices(this IServiceCollection services, IConfiguration configuration, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configuration);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		List<Type> types = [.. assembliesArray
		.SelectMany(assembly => assembly.GetTypes())
		.Where(type =>
			type is
			{
				IsAbstract: false,
				IsInterface: false,
				IsGenericType: false,
				IsSealed: true
			}
			&& Array.Exists(type.GetInterfaces(),
				t => !t.IsGenericType
				&& t == typeof(IAddService)))];

		foreach (Type type in types)
		{
			if (Activator.CreateInstance(type) is IAddService addService)
			{
				addService.AddServices(services, configuration);
			}
		}

		return services;
	}
}

/// <summary>
/// Provides utility methods for discovering and loading service exports from assemblies using MEF composition.
/// </summary>
public static class ServiceExportExtensions
{
	/// <summary>
	/// Discovers service exports from assemblies using MEF composition and invokes a callback with the discovered exports.
	/// </summary>
	/// <remarks>For internal use only. This method relies on MEF composition, which uses reflection and runtime code generation.</remarks>
	/// <typeparam name="TServiceExport">The service export type to discover and load.</typeparam>
	/// <param name="options">Options specifying the directory path and assembly search patterns.</param>
	/// <param name="onServiceExportAsync">Callback invoked with the discovered service exports.</param>
	/// <param name="cancellationToken">Token to monitor for cancellation requests.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	/// <exception cref="InvalidOperationException">Thrown when adding or using exports fails due to file system, reflection, or composition errors.</exception>
	[RequiresAssemblyFiles]
	[RequiresUnreferencedCode("ApplyServiceExportsAsync uses MEF composition which relies on reflection to discover and instantiate exports.")]
	[RequiresDynamicCode("ApplyServiceExportsAsync uses MEF composition which relies on runtime code generation.")]
	public static async Task ApplyServiceExportsAsync<TServiceExport>(
		ExportOptions options,
		Func<IEnumerable<TServiceExport>, Task> onServiceExportAsync,
		CancellationToken cancellationToken = default)
		where TServiceExport : class
	{
		ArgumentNullException.ThrowIfNull(options);
		ArgumentNullException.ThrowIfNull(onServiceExportAsync);

		try
		{
			using ComposablePartCatalog directoryCatalog = options
				 .SearchSubDirectories
				 ? new RecursiveDirectoryCatalog(
					 options.Path, options.SearchPattern)
				 : new DirectoryCatalog(
					 options.Path, options.SearchPattern);

			ImportDefinition importDefinition =
					 ApplyImportDefinition<TServiceExport>();

			using AggregateCatalog aggregateCatalog = new();
			aggregateCatalog.Catalogs.Add(directoryCatalog);

			using CompositionContainer compositionContainer =
				new(aggregateCatalog);

			IEnumerable<TServiceExport> exportServices = compositionContainer
				.GetExports(importDefinition)
				.Select(def => def.Value)
				.OfType<TServiceExport>();

			await onServiceExportAsync(exportServices).ConfigureAwait(false);
		}
		catch (Exception exception)
			  when (exception is NotSupportedException
							or DirectoryNotFoundException
							or UnauthorizedAccessException
							or ArgumentException
							or PathTooLongException
							or ReflectionTypeLoadException)
		{
			throw new InvalidOperationException(
				"Adding or using exports failed." +
				" See inner exception.", exception);
		}
	}

	/// <summary>
	/// Discovers and loads MEF service exports from assemblies in a directory and invokes a callback with the discovered
	/// exports.
	/// </summary>
	/// <remarks>For trimming and AOT scenarios, this method may not be compatible due to its reliance on reflection and runtime code generation. For internal use only.</remarks>
	/// <typeparam name="TServiceExport">The type of service export to discover and load.</typeparam>
	/// <param name="options">Configuration options for export discovery including the directory path, search pattern, and subdirectory search
	/// behavior.</param>
	/// <param name="onServiceExport">Callback invoked with the collection of discovered service exports.</param>
	/// <exception cref="InvalidOperationException">Thrown when adding or using exports fails due to directory access issues, reflection errors, or other composition
	/// failures.</exception>
	[RequiresAssemblyFiles]
	[RequiresUnreferencedCode("ApplyServiceExports uses MEF composition which relies on reflection to discover and instantiate exports.")]
	[RequiresDynamicCode("ApplyServiceExports uses MEF composition which relies on runtime code generation.")]
	public static void ApplyServiceExports<TServiceExport>(
		ExportOptions options,
		Action<IEnumerable<TServiceExport>> onServiceExport)
		where TServiceExport : class
	{
		ArgumentNullException.ThrowIfNull(options);
		ArgumentNullException.ThrowIfNull(onServiceExport);

		try
		{
			using ComposablePartCatalog directoryCatalog = options
				 .SearchSubDirectories
				 ? new RecursiveDirectoryCatalog(
					 options.Path, options.SearchPattern)
				 : new DirectoryCatalog(
					 options.Path, options.SearchPattern);

			ImportDefinition importDefinition =
					ServiceExportExtensions.ApplyImportDefinition<TServiceExport>();

			using AggregateCatalog aggregateCatalog = new();
			aggregateCatalog.Catalogs.Add(directoryCatalog);

			using CompositionContainer compositionContainer =
				new(aggregateCatalog);

			IEnumerable<TServiceExport> exportServices = compositionContainer
				.GetExports(importDefinition)
				.Select(def => def.Value)
				.OfType<TServiceExport>();

			onServiceExport(exportServices);
		}
		catch (Exception exception)
			  when (exception is NotSupportedException
							or DirectoryNotFoundException
							or UnauthorizedAccessException
							or ArgumentException
							or PathTooLongException
							or ReflectionTypeLoadException)
		{
			throw new InvalidOperationException(
				"Adding or using exports failed." +
				" See inner exception.", exception);
		}
	}


	internal static ImportDefinition ApplyImportDefinition<TServiceExport>()
	 where TServiceExport : class
	 => new(
			 _ => true,
			 typeof(TServiceExport).FullName,
			 ImportCardinality.ZeroOrMore,
			 false,
			 false);

}
