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
/// registered decorator wraps the original service, the second wraps the first decorator, and so on. Every existing
/// registration of the service type is replaced by a factory registration with the same lifetime as the registration
/// it wraps; when the service type is not registered, nothing happens. The wrapped service is built from the original
/// registration on each resolution of the decorator: its instance, its factory, or its implementation type (through
/// <see cref="ActivatorUtilities.GetServiceOrCreateInstance(IServiceProvider, Type)"/>, which is not tracked by the
/// container for disposal). An open generic service type (for example <c>typeof(IHandler&lt;&gt;)</c>) matches every
/// closed registration of it, and also an open generic registration, which is replaced by a factory registration the
/// container rejects when the provider is built. Keyed registrations of the service type are matched too and are
/// replaced by non-keyed registrations whose resolution throws <see cref="InvalidOperationException"/>. These methods
/// support both type-based and delegate-based decorators. All methods throw <see cref="ArgumentNullException"/> if
/// required arguments are null.</remarks>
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
			serviceDescriptor =>
				serviceDescriptor.DecorateDescriptor(decorator));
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
			serviceDescriptor =>
				serviceDescriptor.DecorateDescriptor(decorator));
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
			serviceDescriptor =>
				serviceDescriptor.DecorateDescriptor(decorator));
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
			serviceDescriptor =>
				serviceDescriptor.DecorateDescriptor(decorator));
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
	public static IServiceCollection XTryDecorate(
		this IServiceCollection services,
		Type serviceType,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type decoratorType)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(serviceType);
		ArgumentNullException.ThrowIfNull(decoratorType);

		return services.DecorateDescriptors(
				serviceType,
				serviceDescriptor =>
					serviceDescriptor.DecorateDescriptor(decoratorType));
	}

	internal static IServiceCollection DecorateDescriptors(
		this IServiceCollection services,
		Type serviceType,
		Func<ServiceDescriptor, ServiceDescriptor> decorator)
	{
		foreach (ServiceDescriptor descriptor in services
			.GetServiceDescriptors(serviceType))
		{
			int index = services.IndexOf(descriptor);
			services[index] = decorator(descriptor);
		}

		return services;
	}

	internal static ServiceDescriptor DecorateDescriptor(
		 this ServiceDescriptor descriptor,
		 [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type decoratorType)
		 => descriptor.WithFactory(
			 provider => ActivatorUtilities
				.CreateInstance(
					provider,
					decoratorType,
					provider.GetInstance(descriptor)));

	internal static ServiceDescriptor DecorateDescriptor<TService>(
		 this ServiceDescriptor descriptor,
		 Func<TService, IServiceProvider, TService> decorator)
		 where TService : class
		 => descriptor.WithFactory(
			 provider => decorator(
				 (TService)provider.GetInstance(descriptor),
				 provider));

	internal static ServiceDescriptor DecorateDescriptor<TService>(
		this ServiceDescriptor descriptor,
		Func<TService, TService> decorator)
		where TService : class
		=> descriptor.WithFactory(
			provider => decorator((TService)provider.GetInstance(descriptor)));

	internal static ServiceDescriptor[] GetServiceDescriptors(
		 this IServiceCollection services,
		 Type serviceType)
	{
		if (serviceType.IsGenericTypeDefinition)
		{
			// For open generic types (e.g., IEventHandler<>), match all closed implementations
			return [.. services.Where(service =>
				service.ServiceType.IsGenericType &&
				service.ServiceType.GetGenericTypeDefinition() == serviceType)];
		}

		// For non-generic or closed generic types, do exact match
		return [.. services.Where(service => service.ServiceType == serviceType)];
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
}
