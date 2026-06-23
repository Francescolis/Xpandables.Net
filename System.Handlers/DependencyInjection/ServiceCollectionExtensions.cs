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
#pragma warning disable IDE0130 // Namespace does not match folder structure
using System.Diagnostics.CodeAnalysis;
using System.Handlers;
using System.Reflection;

namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for <see cref="IServiceCollection"/> to register request handlers, dispatchers, and
/// pipeline behaviors.
/// </summary>
public static class ServiceCollectionExtensions
{
	private static readonly MethodInfo s_addXHandlerMethod =
		typeof(ServiceCollectionExtensions)
		.GetMethod(nameof(AddXHandler), BindingFlags.Public | BindingFlags.Static)!;

	/// <summary>
	/// Registers the <see cref="IMediator"/> implementation in the dependency injection container as a singleton service.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXMediator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddSingleton<IMediator, Mediator>();
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline behavior for the specified request and response types.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TBehavior : class, IPipelineBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddScoped<IPipelineBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline pre-behavior for the specified request and response types.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline pre-behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXPipelinePreBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TBehavior : class, IPipelinePreBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IPipelinePreBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline post behavior for the specified request and response types.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline post behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection to enable method chaining.</returns>
	public static IServiceCollection AddXPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TBehavior : class, IPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IPipelinePostBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a request handler and its associated dispatcher services in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The request type that implements <see cref="IRequest{TResponse}"/>.</typeparam>
	/// <typeparam name="TResponse">The response type returned by the handler.</typeparam>
	/// <typeparam name="THandler">The handler implementation type that implements <see cref="IRequestHandler{TRequest, TResponse}"/>.</typeparam>
	/// <param name="services">The service collection to add the services to.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where THandler : class, IRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddSingleton<IRequestDispatcher<TResponse>, RequestDispatcher<TRequest, TResponse>>();
		services.AddScoped<IRequestHandler<TRequest, TResponse>, THandler>();

		return services;
	}

	/// <summary>
	/// Registers a scoped exception handler for requests of type <typeparamref name="TRequest"/> that produce responses of
	/// type <typeparamref name="TResponse"/>.
	/// </summary>
	/// <typeparam name="TRequest">The request type the exception handler will handle.</typeparam>
	/// <typeparam name="TResponse">The response type returned by the request handler.</typeparam>
	/// <typeparam name="TExceptionHandler">The exception handler implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IRequestHandlerException<TRequest, TResponse>, TExceptionHandler>();
		return services;
	}

	/// <summary>
	/// Adds the authorization pipeline behavior to the service collection.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXAuthorizationBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped(typeof(IPipelineBehavior<,>), typeof(AuthorizationBehavior<,>));
		return services;
	}

	/// <summary>
	/// Adds the caching pipeline behavior to the service collection.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXCachingBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped(typeof(IPipelineBehavior<,>), typeof(CachingBehavior<,>));
		return services;
	}

	/// <summary>
	/// Adds exception handling pipeline behavior to the service collection.
	/// </summary>
	/// <param name="services">The service collection to add the exception behavior to.</param>
	/// <returns>The service collection for method chaining.</returns>
	public static IServiceCollection AddXExceptionBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ExceptionBehavior<,>));
		return services;
	}

	/// <summary>
	/// Registers request handlers and dispatchers from the specified assemblies into the dependency injection container.
	/// </summary>
	/// <remarks>Scans assemblies for sealed classes implementing <see cref="IRequestHandler{TRequest, TResponse}"/>
	/// and registers them as scoped services. Also registers <see cref="IRequestDispatcher{TResponse}"/> implementations as
	/// singletons.
	/// For better performance in production, consider using the <see langword="System.Handlers.SourceGenerator"/> to generate handler
	/// registrations at compile time instead of using reflection at runtime.
	/// </remarks>
	/// <param name="services">The service collection to add the handlers to.</param>
	/// <param name="assemblies">The assemblies to scan for handler types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresUnreferencedCode("This method uses reflection to discover handler types, which may be trimmed.")]
	[RequiresDynamicCode("This method uses reflection to discover handler types, which may not be supported in AOT scenarios.")]
	public static IServiceCollection AddXHandlers(this IServiceCollection services, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		// register IRequestDispatcher, IRequestHandler for each handler type found in the provided assemblies
		var handlers = new List<(Type Handler, Type Request, Type Response)>(128);

		foreach (Assembly assembly in assembliesArray)
		{
			Type[] types;

			try
			{
				types = assembly.GetTypes();
			}
			catch (ReflectionTypeLoadException ex)
			{
				types = ex.Types!;
			}

			for (int i = 0; i < types.Length; i++)
			{
				Type? type = types[i];
				if (type is null)
				{
					continue;
				}

				if (!type.IsClass || type.IsAbstract || !type.IsSealed)
				{
					continue;
				}

				Type[] interfaces = type.GetInterfaces();

				for (int j = 0; j < interfaces.Length; j++)
				{
					Type iface = interfaces[j];

					if (!iface.IsGenericType)
					{
						continue;
					}

					if (iface.GetGenericTypeDefinition() != typeof(IRequestHandler<,>))
					{
						continue;
					}

					Type[] args = iface.GetGenericArguments();

					Type requestType = args[0];
					Type responseType = args[1];

					handlers.Add((type, requestType, responseType));

					break;
				}
			}
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in handlers)
		{
			s_addXHandlerMethod
				.MakeGenericMethod(requestType, responseType, handlerType)
				.Invoke(null, [services]);
		}

		return services;
	}
}
