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
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for registering the core Xpandables services with an <see cref="IServiceCollection"/>.
/// </summary>
/// <remarks>Services contributed by <see cref="System.Composition.IAddService"/> implementations are registered by
/// the source-generated <c>AddXServicesGenerated()</c> (package Xpandables.Generators), without reflection.</remarks>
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
		services.RemoveAll<IJsonSerializerContext>();
		return services.AddSingleton<IJsonSerializerContext, TJsonSerializerContext>();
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
		services.TryAddSingleton<IJsonSerializerContext>(static provider => new DefaultJsonSerializerContext(
			provider.GetService<JsonSerializerOptions>()
			?? throw new InvalidOperationException(
				"The default IJsonSerializerContext reads the registered JsonSerializerOptions, and none is registered: " +
				"register JsonSerializerOptions whose TypeInfoResolver is a source-generated context (AddXJsonSerializerOptions " +
				"in ASP.NET Core does), or register a context with AddXJsonSerializerContext<TJsonSerializerContext>().")));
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
		services.RemoveAll<IHttpStatusCodeExtension>();
		return services.AddSingleton<IHttpStatusCodeExtension, THttpStatusCodeExtension>();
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
		services.TryAddSingleton<IHttpStatusCodeExtension, HttpStatusCodeExtension>();
		return services;
	}

	/// <summary>
	/// Adds the cache types one assembly contributes, and registers the <see cref="ICacheTypeResolver"/> that merges every
	/// contribution unless a resolver is already registered.
	/// </summary>
	/// <remarks>The generated <c>AddX{Assembly}CacheTypes()</c> of each project (package Xpandables.Generators) calls it
	/// with the project's own types, internal ones included: each project that declares cache types or events calls its
	/// own. Calling it twice for the same <see cref="CacheTypeRegistration.Source"/> adds nothing. Resolving the
	/// <see cref="ICacheTypeResolver"/> throws <see cref="InvalidOperationException"/> when two contributions map one name to
	/// two types (<c>XCT001</c> reports it at compile time in a project that sees both).</remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="registration">The contribution of one assembly.</param>
	/// <returns>The service collection.</returns>
	public static IServiceCollection AddXCacheTypes(this IServiceCollection services, CacheTypeRegistration registration)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(registration);

		if (!services.Any(descriptor => descriptor.ServiceType == typeof(CacheTypeRegistration)
			&& !descriptor.IsKeyedService
			&& descriptor.ImplementationInstance is CacheTypeRegistration registered
			&& registered.Source == registration.Source))
		{
			services.AddSingleton(registration);
		}

		services.TryAddSingleton<ICacheTypeResolver>(static provider =>
			new CacheTypeResolver(Merge(provider.GetServices<CacheTypeRegistration>())));
		return services;
	}

	private static Dictionary<string, Type> Merge(IEnumerable<CacheTypeRegistration> registrations)
	{
		Dictionary<string, Type> types = new(StringComparer.Ordinal);
		foreach (CacheTypeRegistration registration in registrations)
		{
			foreach (KeyValuePair<string, Type> entry in registration.Types)
			{
				if (types.TryGetValue(entry.Key, out Type? owner) && owner != entry.Value)
				{
					throw new InvalidOperationException(
						$"'{owner.FullName}' and '{entry.Value.FullName}' ({registration.Source}) share the cache type name " +
						$"'{entry.Key}'; give one of them a distinct name ([EventName] for events, [CacheType] otherwise).");
				}

				types[entry.Key] = entry.Value;
			}
		}

		return types;
	}

	/// <summary>
	/// Registers a custom <see cref="ICacheTypeResolver"/> implementation as a singleton.
	/// </summary>
	/// <remarks>Replaces an existing <see cref="ICacheTypeResolver"/> registration. The container constructs
	/// the implementation, so its constructor dependencies must be registered. The default
	/// <see cref="CacheTypeResolver"/> needs its name → type map: each project registers its part with its generated
	/// <c>AddX{Assembly}CacheTypes()</c> (package Xpandables.Generators), or
	/// <c>services.AddSingleton&lt;ICacheTypeResolver&gt;(new CacheTypeResolver(map))</c> registers a whole map.</remarks>
	/// <typeparam name="TCacheTypeResolver">The cache type resolver to register. Must implement
	/// <see cref="ICacheTypeResolver"/> and have a public constructor.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The IServiceCollection instance with the cache type resolver registered.</returns>
	public static IServiceCollection AddXCacheTypeResolver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TCacheTypeResolver>(this IServiceCollection services)
		where TCacheTypeResolver : class, ICacheTypeResolver
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<ICacheTypeResolver>();
		return services.AddSingleton<ICacheTypeResolver, TCacheTypeResolver>();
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
		ArgumentNullException.ThrowIfNull(cacheTypeResolver);
		services.RemoveAll<ICacheTypeResolver>();
		return services.AddSingleton(typeof(ICacheTypeResolver), cacheTypeResolver);
	}
}
