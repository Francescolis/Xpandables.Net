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

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for applying decorator patterns to services registered in an <see
/// cref="IServiceCollection"/>. These methods enable wrapping existing service registrations with decorator types or
/// functions, supporting both generic and non-generic scenarios, and allowing multiple decorators to be applied in a
/// controlled order.
/// </summary>
/// <remarks>Decorators registered using these extensions are applied in the order of registration: the first
/// registered decorator wraps the original service, the second wraps the first decorator, and so on. Every non-keyed
/// registration of the service type is replaced by a factory registration with the same lifetime as the registration
/// it wraps; when the service type is not registered, nothing happens. The original registration is kept under a key
/// of its own, so the container builds, tracks and disposes the wrapped service; the container must support keyed
/// services. Keyed registrations of the service type are not decorated. An open generic service type (for example
/// <c>typeof(IHandler&lt;&gt;)</c>) matches every closed registration of it; an open generic registration throws
/// <see cref="InvalidOperationException"/> and an open generic decorator type <see cref="ArgumentException"/>. These
/// methods support both type-based and delegate-based decorators. All methods throw
/// <see cref="ArgumentNullException"/> if required arguments are null.</remarks>
public static class IServiceDecoratorExtensions
{
	/// <summary>
	/// Ensures that the supplied (non-generic) <typeparamref name="TDecorator"/>
	/// decorator is returned, wrapping the original registered 
	/// <typeparamref name="TService"/>, by injecting that service type into the
	/// constructor of the supplied <typeparamref name="TDecorator"/>. Multiple 
	/// decorators may be applied to the same <typeparamref name="TService"/>. 
	/// The decorated registration keeps the lifetime of the registration it
	/// wraps. When <typeparamref name="TService"/> is not registered, nothing
	/// happens.
	/// <para>
	/// Multiple decorators can be applied to the same service type. 
	/// The order in which they are registered is the order they get applied in.
	/// This means that the decorator that gets registered first, gets applied 
	/// first, which means that the next registered decorator, will wrap the 
	/// first decorator, which wraps the original service type.
	/// </para>
	/// </summary>
	/// <typeparam name="TService">The service type that will be wrapped by the 
	/// given <typeparamref name="TDecorator"/>.</typeparam>
	/// <typeparam name="TDecorator">The decorator type that will be used to
	/// wrap the original service type.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> instance.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="services"/> argument is <c>null</c>.</exception>
	public static IServiceCollection XTryDecorate<TService, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDecorator>(
		this IServiceCollection services)
		where TService : class
		where TDecorator : class, TService
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.XTryDecorate(
			typeof(TService),
			typeof(TDecorator));
	}

	/// <summary>
	/// Ensures that the supplied <paramref name="decorator"/> function 
	/// decorator is returned, wrapping the original registered 
	/// <typeparamref name="TService"/>, by injecting that service type into the
	/// constructor of the supplied <paramref name="decorator"/> function. 
	/// Multiple decorators may be applied to the same 
	/// <typeparamref name="TService"/>. The decorated
	/// registration keeps the lifetime of the registration it wraps. When the
	/// service type is not registered, nothing happens.
	/// <para>
	/// Multiple decorators can be applied to the same service type. The order 
	/// in which they are registered is the order they get applied in. This 
	/// means that the decorator that gets registered first, gets applied first, 
	/// which means that the next registered decorator, will wrap the first 
	/// decorator, which wraps the original service type.
	/// </para>
	/// </summary>
	/// <typeparam name="TService">The service type that will be wrapped by the 
	/// given <paramref name="decorator"/>.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> instance.</param>
	/// <param name="decorator">The decorator function type that will be used to 
	/// wrap the original service type.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="services"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="decorator"/> argument is <c>null</c>.</exception>
	public static IServiceCollection XTryDecorate<TService>(
		this IServiceCollection services,
		Func<TService, IServiceProvider, TService> decorator)
		where TService : class
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(decorator);

		return services.DecorateDescriptors(
			typeof(TService),
			_ => (provider, inner) => decorator((TService)inner, provider));
	}

	/// <summary>
	/// Ensures that the supplied <paramref name="decorator"/> function decorator
	/// is returned, wrapping the original registered 
	/// <paramref name="serviceType"/>, by injecting that service type into the
	/// constructor of the supplied <paramref name="decorator"/> function. 
	/// Multiple decorators may be applied to the same 
	/// <paramref name="serviceType"/>. The decorated
	/// registration keeps the lifetime of the registration it wraps. When the
	/// service type is not registered, nothing happens.
	/// <para>
	/// Multiple decorators can be applied to the same service type. The order 
	/// in which they are registered the order they get applied in. This means 
	/// that the decorator that gets registered first, gets applied first, which 
	/// means that the next registered decorator, will wrap the first decorator, 
	/// which wraps the original service type.
	/// </para>
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance.</param>
	/// <param name="serviceType">The service type that will be wrapped by the 
	/// given <paramref name="decorator"/>.</param>
	/// <param name="decorator">The decorator function type that will be used 
	/// to wrap the original service type.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="services"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="serviceType"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="decorator"/> argument is <c>null</c>.</exception>
	/// <exception cref="InvalidOperationException">A registration of <paramref name="serviceType"/> is an open
	/// generic registration, which a decorator cannot replace.</exception>
	public static IServiceCollection XTryDecorate(
		this IServiceCollection services,
		Type serviceType,
		Func<object, IServiceProvider, object> decorator)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(serviceType);
		ArgumentNullException.ThrowIfNull(decorator);

		return services.DecorateDescriptors(
			serviceType,
			_ => (provider, inner) => decorator(inner, provider));
	}

	/// <summary>
	/// Ensures that the supplied <paramref name="decorator"/> function decorator 
	/// is returned, wrapping the original registered 
	/// <typeparamref name="TService"/>, by injecting that service type into the
	/// constructor of the supplied <paramref name="decorator"/> function. 
	/// Multiple decorators may be applied to the same 
	/// <typeparamref name="TService"/>. The decorated
	/// registration keeps the lifetime of the registration it wraps. When the
	/// service type is not registered, nothing happens.
	/// <para>
	/// Multiple decorators can be applied to the same service type. The order 
	/// in which they are registered the order they get applied in. This means 
	/// that the decorator that gets registered first, gets applied first, which 
	/// means that the next registered decorator, will wrap the first decorator, 
	/// which wraps the original service type.
	/// </para>
	/// </summary>
	/// <typeparam name="TService">The service type that will be wrapped by the 
	/// given <paramref name="decorator"/>.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> instance.</param>
	/// <param name="decorator">The decorator function type that will be used 
	/// to wrap the original service type.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="services"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="decorator"/> argument is <c>null</c>.</exception>
	public static IServiceCollection XTryDecorate<TService>(
		this IServiceCollection services,
		Func<TService, TService> decorator)
		where TService : class
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(decorator);

		return services.DecorateDescriptors(
			typeof(TService),
			_ => (_, inner) => decorator((TService)inner));
	}

	/// <summary>
	/// Ensures that the supplied <paramref name="decorator"/> function decorator 
	/// is returned, wrapping the original registered 
	/// <paramref name="serviceType"/>, by injecting that service type into the
	/// constructor of the supplied <paramref name="decorator"/> function. 
	/// Multiple decorators may be applied to the same 
	/// <paramref name="serviceType"/>. The decorated
	/// registration keeps the lifetime of the registration it wraps. When the
	/// service type is not registered, nothing happens.
	/// <para>
	/// Multiple decorators can be applied to the same service type. The order 
	/// in which they are registered is the order they get applied in. This 
	/// means that the decorator that gets registered first, gets applied first, 
	/// which means that the next registered decorator, will wrap the first 
	/// decorator, which wraps the original service type.
	/// </para>
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance.</param>
	/// <param name="serviceType">The service type that will be wrapped by the 
	/// given <paramref name="decorator"/>.</param>
	/// <param name="decorator">The decorator function type that will be used to 
	/// wrap the original service type.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="services"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="serviceType"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="decorator"/> argument is <c>null</c>.</exception>
	/// <exception cref="InvalidOperationException">A registration of <paramref name="serviceType"/> is an open
	/// generic registration, which a decorator cannot replace.</exception>
	public static IServiceCollection XTryDecorate(
		this IServiceCollection services,
		Type serviceType,
		Func<object, object> decorator)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(serviceType);
		ArgumentNullException.ThrowIfNull(decorator);

		return services.DecorateDescriptors(
			serviceType,
			_ => (_, inner) => decorator(inner));
	}

	/// <summary>
	/// Ensures that the supplied (non-generic) <paramref name="decoratorType"/>
	/// decorator is returned, wrapping the original registered 
	/// <paramref name="serviceType"/>, by injecting that service type into the 
	/// constructor of the supplied <paramref name="decoratorType"/>. 
	/// Multiple decorators may be applied to the same 
	/// <paramref name="serviceType"/>. The decorated
	/// registration keeps the lifetime of the registration it wraps. When the
	/// service type is not registered, nothing happens. The decorator is built
	/// with <see cref="ActivatorUtilities.CreateInstance(IServiceProvider, Type, object[])"/>,
	/// the wrapped service being passed as an explicit argument.
	/// <para>
	/// Multiple decorators can be applied to the same service type. The order 
	/// in which they are registered is the order they get applied in. This 
	/// means that the decorator that gets registered first, gets applied first, 
	/// which means that the next registered decorator, will wrap the first 
	/// decorator, which wraps the original service type.
	/// </para>
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance.</param>
	/// <param name="serviceType">The service type that will be wrapped by the 
	/// given decorator.</param>
	/// <param name="decoratorType">The decorator type that will be used to 
	/// wrap the original service type.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="services"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="serviceType"/> argument is <c>null</c>.</exception>
	/// <exception cref="ArgumentNullException">If the 
	/// <paramref name="decoratorType"/> argument is <c>null</c>.</exception>
	/// <exception cref="InvalidOperationException">A registration of <paramref name="serviceType"/> is an open
	/// generic registration, which a decorator cannot replace.</exception>
	/// <exception cref="ArgumentException"><paramref name="decoratorType"/> is an open generic type.</exception>
	public static IServiceCollection XTryDecorate(
		this IServiceCollection services,
		Type serviceType,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type decoratorType)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(serviceType);
		ArgumentNullException.ThrowIfNull(decoratorType);

		if (decoratorType.ContainsGenericParameters)
		{
			throw new ArgumentException(
				$"The decorator type '{decoratorType.Name}' is an open generic type, which cannot be constructed: decorate " +
				"with a closed type or a delegate.", nameof(decoratorType));
		}

		return services.DecorateDescriptors(
				serviceType,
				registeredType =>
				{
					if (!registeredType.IsAssignableFrom(decoratorType))
					{
						throw new ArgumentException(
							$"The decorator type '{decoratorType.Name}' does not implement '{registeredType.Name}'.",
							nameof(decoratorType));
					}

					// The constructor is found once, here (it throws when none takes the service), not on each resolution.
					ObjectFactory factory = ActivatorUtilities.CreateFactory(decoratorType, [registeredType]);
					return (provider, inner) => factory(provider, [inner]);
				});
	}

	// Every non-keyed registration of the service type is replaced by a factory registration with its lifetime, and the
	// original is registered again under a key of its own: the container builds, tracks and disposes the wrapped
	// service, whatever the original is (an instance, a factory or a type).
	// decorateFor builds the decoration of one registered service type; every one is built (and may throw) before the
	// collection changes, so a refused decoration leaves it as it was.
	internal static IServiceCollection DecorateDescriptors(
		this IServiceCollection services,
		Type serviceType,
		Func<Type, Func<IServiceProvider, object, object>> decorateFor)
	{
		ServiceDescriptor[] descriptors = services.GetServiceDescriptors(serviceType);
		Func<IServiceProvider, object, object>[] decorations = [.. descriptors.Select(descriptor => decorateFor(descriptor.ServiceType))];

		for (int i = 0; i < descriptors.Length; i++)
		{
			ServiceDescriptor descriptor = descriptors[i];
			Func<IServiceProvider, object, object> decorate = decorations[i];
			object key = new();
			Type type = descriptor.ServiceType;

			services[services.IndexOf(descriptor)] = ServiceDescriptor.Describe(
				type,
				provider => decorate(provider, provider.GetRequiredKeyedService(type, key)),
				descriptor.Lifetime);
			services.Add(descriptor.WithKey(key));
		}

		return services;
	}

	internal static ServiceDescriptor[] GetServiceDescriptors(
		 this IServiceCollection services,
		 Type serviceType)
	{
		// Keyed registrations are not decorated: they keep their key and their implementation.
		ServiceDescriptor[] descriptors = serviceType.IsGenericTypeDefinition
			// An open generic service type (IEventHandler<>) matches its closed registrations.
			? [.. services.Where(service =>
				!service.IsKeyedService
				&& service.ServiceType.IsGenericType
				&& service.ServiceType.GetGenericTypeDefinition() == serviceType)]
			: [.. services.Where(service => !service.IsKeyedService && service.ServiceType == serviceType)];

		// A closed generic service registered only as an open generic (IBox<int> from IBox<>) is served by that open
		// registration, which cannot be decorated either: refused, not silently left undecorated.
		ServiceDescriptor? open = descriptors.FirstOrDefault(static descriptor => descriptor.ServiceType.IsGenericTypeDefinition)
			?? (descriptors.Length == 0 && serviceType.IsConstructedGenericType
				? services.FirstOrDefault(service =>
					!service.IsKeyedService && service.ServiceType == serviceType.GetGenericTypeDefinition())
				: null);

		if (open is not null)
		{
			throw new InvalidOperationException(
				$"The open generic registration of '{open.ServiceType.Name}' cannot be decorated: a decorator is a factory " +
				"registration, which the container does not accept for an open generic service type. Register closed types.");
		}

		return descriptors;
	}

	private static ServiceDescriptor WithKey(this ServiceDescriptor descriptor, object key) =>
		descriptor switch
		{
			{ ImplementationInstance: { } instance } => new ServiceDescriptor(descriptor.ServiceType, key, instance),
			{ ImplementationType: { } implementationType } =>
				new ServiceDescriptor(descriptor.ServiceType, key, implementationType, descriptor.Lifetime),
			{ ImplementationFactory: { } factory } =>
				new ServiceDescriptor(descriptor.ServiceType, key, (provider, _) => factory(provider), descriptor.Lifetime),
			_ => throw new InvalidOperationException($"The registration of '{descriptor.ServiceType.Name}' has no implementation.")
		};
}
