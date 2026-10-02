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
	/// Adds the <see cref="DataLoggingCommandInterceptor"/> to the default database's interceptor chain, as a singleton,
	/// with optional configuration of <see cref="DataCommandInterceptorOptions"/>.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <remarks>
	/// <para>
	/// The interceptor is added once, after the interceptors registered before it; none of them is replaced.
	/// No interceptor is registered unless one is asked for.
	/// </para>
	/// <para>
	/// The <paramref name="configure"/> action is applied via the standard
	/// <see cref="Microsoft.Extensions.Options.IOptions{TOptions}"/> pipeline. Multiple calls
	/// to this method are additive — all configuration actions are applied in order.
	/// </para>
	/// </remarks>
	/// <param name="configure">An optional action to configure <see cref="DataCommandInterceptorOptions"/>.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataCommandInterceptor(this IServiceCollection services, Action<DataCommandInterceptorOptions>? configure = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.Configure(configure ?? (_ => { }));
		return AddInterceptor<DataLoggingCommandInterceptor>(services, databaseKey: null);
	}

	/// <summary>
	/// Adds a custom <see cref="IDataCommandInterceptor"/> implementation to the default database's interceptor chain
	/// (once per type); it runs after the interceptors registered before it, which it does not replace.
	/// </summary>
	/// <param name="services">The service collection to register services into.</param>
	/// <typeparam name="TInterceptor">The interceptor type. Must implement <see cref="IDataCommandInterceptor"/>.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance for chaining.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="services"/> is null.</exception>
	public static IServiceCollection AddXDataCommandInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(this IServiceCollection services)
		where TInterceptor : class, IDataCommandInterceptor
	{
		ArgumentNullException.ThrowIfNull(services);
		return AddInterceptor<TInterceptor>(services, databaseKey: null);
	}

	/// <summary>The service key of the members of a database's interceptor chain (<see langword="null"/>: the default database).</summary>
	internal sealed record DataInterceptorKey(object? DatabaseKey);

	/// <summary>
	/// Adds <typeparamref name="TInterceptor"/> to a database's interceptor chain — once per type — and registers the
	/// chain as the <see cref="IDataCommandInterceptor"/> its repositories and unit of work receive.
	/// </summary>
	private static IServiceCollection AddInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(
		IServiceCollection services,
		object? databaseKey)
		where TInterceptor : class, IDataCommandInterceptor
	{
		services.TryAddEnumerable(ServiceDescriptor.KeyedSingleton<IDataCommandInterceptor, TInterceptor>(new DataInterceptorKey(databaseKey)));
		return AddInterceptorChain(services, databaseKey);
	}

	/// <summary>
	/// Registers the chain of a database's interceptors as its <see cref="IDataCommandInterceptor"/>, replacing a single
	/// interceptor registered before (the members are keyed, so they never replace one another).
	/// </summary>
	internal static IServiceCollection AddInterceptorChain(IServiceCollection services, object? databaseKey, DataTelemetryOptions? telemetry = null)
	{
		var membersKey = new DataInterceptorKey(databaseKey);

		// An interceptor registered directly as the database's IDataCommandInterceptor becomes a member of the chain
		// instead of being replaced by it; a chain already registered (AddXData) keeps its telemetry options.
		ServiceDescriptor? existing = services.LastOrDefault(descriptor =>
			descriptor.ServiceType == typeof(IDataCommandInterceptor) && Equals(descriptor.ServiceKey, databaseKey));
		if (existing is not null && !ChainFactory.Creates(existing))
		{
			services.Add(AsMember(existing, membersKey));
		}

		telemetry ??= services
			.Where(descriptor => descriptor.ServiceType == typeof(IDataCommandInterceptor) && Equals(descriptor.ServiceKey, databaseKey))
			.Select(ChainFactory.Of)
			.LastOrDefault(factory => factory is not null)?.Telemetry;
		var chain = new ChainFactory(membersKey, telemetry);

		return databaseKey is null
			? services.Replace(ServiceDescriptor.Singleton<IDataCommandInterceptor>(chain.Create))
			: services.Replace(ServiceDescriptor.KeyedSingleton<IDataCommandInterceptor>(databaseKey, chain.CreateKeyed));
	}

	private static ServiceDescriptor AsMember(ServiceDescriptor descriptor, DataInterceptorKey membersKey)
	{
		if (descriptor.IsKeyedService)
		{
			return descriptor.KeyedImplementationInstance is { } keyedInstance
				? new ServiceDescriptor(typeof(IDataCommandInterceptor), membersKey, keyedInstance)
				: descriptor.KeyedImplementationFactory is { } keyedFactory
					? new ServiceDescriptor(typeof(IDataCommandInterceptor), membersKey, (provider, _) => keyedFactory(provider, descriptor.ServiceKey), descriptor.Lifetime)
					: new ServiceDescriptor(typeof(IDataCommandInterceptor), membersKey, descriptor.KeyedImplementationType!, descriptor.Lifetime);
		}

		return descriptor.ImplementationInstance is { } instance
			? new ServiceDescriptor(typeof(IDataCommandInterceptor), membersKey, instance)
			: descriptor.ImplementationFactory is { } factory
				? new ServiceDescriptor(typeof(IDataCommandInterceptor), membersKey, (provider, _) => factory(provider), descriptor.Lifetime)
				: new ServiceDescriptor(typeof(IDataCommandInterceptor), membersKey, descriptor.ImplementationType!, descriptor.Lifetime);
	}

	/// <summary>Creates a database's chain; its methods mark the descriptors the library registered.</summary>
	private sealed class ChainFactory(DataInterceptorKey membersKey, DataTelemetryOptions? telemetry)
	{
		public DataTelemetryOptions? Telemetry => telemetry;

		public static bool Creates(ServiceDescriptor descriptor) => Of(descriptor) is not null;

		public static ChainFactory? Of(ServiceDescriptor descriptor) =>
			(descriptor.IsKeyedService ? descriptor.KeyedImplementationFactory?.Target : descriptor.ImplementationFactory?.Target) as ChainFactory;

		public DataCommandInterceptorChain Create(IServiceProvider provider) => new(
			provider.GetKeyedServices<IDataCommandInterceptor>(membersKey),
			provider.GetService<ILogger<DataCommandInterceptorChain>>(),
			telemetry ?? provider.GetService<IOptions<DataTelemetryOptions>>()?.Value);

		public DataCommandInterceptorChain CreateKeyed(IServiceProvider provider, object? key) => Create(provider);
	}
}
