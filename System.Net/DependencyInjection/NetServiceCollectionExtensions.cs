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
	/// Registers a custom <see cref="ICacheTypeResolver"/> implementation as a singleton.
	/// </summary>
	/// <remarks>Does not overwrite an existing <see cref="ICacheTypeResolver"/> registration. The container constructs
	/// the implementation, so its constructor dependencies must be registered. The default
	/// <see cref="CacheTypeResolver"/> needs its name → type map: register it with the generated
	/// <c>AddXCacheTypesGenerated()</c> (package Xpandables.Generators), or as
	/// <c>services.AddSingleton&lt;ICacheTypeResolver&gt;(new CacheTypeResolver(map))</c>.</remarks>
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
