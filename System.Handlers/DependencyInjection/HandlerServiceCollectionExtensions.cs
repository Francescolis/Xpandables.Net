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
#pragma warning restore IDE0130 // Namespace does not match folder structure

using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure
/// <summary>
/// Provides extension methods for <see cref="IServiceCollection"/> to register request handlers and pipeline behaviors.
/// </summary>
public static class HandlerServiceCollectionExtensions
{
	/// <summary>
	/// Registers the <see cref="IMediator"/> implementation in the dependency injection container as a scoped service.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXMediator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IMediator, Mediator>();
		services.TryAddScoped<IRequestProvider>(sp =>
		{
			IEnumerable<IRequestResolver> resolvers = sp.GetServices<IRequestResolver>();
			return new RequestFactory(sp, resolvers);
		});
		return services;
	}

	/// <summary>
	/// Registers a request resolver for the convenience overload methods in the mediator.
	/// </summary>
	/// <typeparam name="TRequest">The concrete request type that implements IRequest{TResponse}.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestResolver<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IRequestResolver, RequestResolver<TRequest, TResponse>>();
		return services;
	}

	/// <summary>
	/// Registers a stream request resolver for the convenience overload methods in the mediator.
	/// </summary>
	/// <typeparam name="TRequest">The concrete stream request type that implements IStreamRequest{TResponse}.</typeparam>
	/// <typeparam name="TResponse">The response item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamRequestResolver<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IRequestResolver, StreamRequestResolver<TRequest, TResponse>>();
		return services;
	}

	/// <summary>
	/// Registers a paged stream request resolver for the convenience overload methods in the mediator.
	/// </summary>
	/// <typeparam name="TRequest">The concrete paged stream request type that implements IStreamPagedRequest{TResponse}.</typeparam>
	/// <typeparam name="TResponse">The response item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedRequestResolver<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IRequestResolver, StreamPagedRequestResolver<TRequest, TResponse>>();
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline behavior for a void request.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXPipelineBehavior<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest
		where TBehavior : class, IPipelineBehavior<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddScoped<IPipelineBehavior<TRequest>, TBehavior>();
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
	/// Registers a scoped pipeline pre-behavior for the specified request type.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline pre-behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXPipelinePreBehavior<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequestBase
		where TBehavior : class, IPipelinePreBehavior<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IPipelinePreBehavior<TRequest>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline post behavior for a void request.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline post behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXPipelinePostBehavior<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest
		where TBehavior : class, IPipelinePostBehavior<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IPipelinePostBehavior<TRequest>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline post behavior for the specified request and response types.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline post behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TBehavior : class, IPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IPipelinePostBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a void request handler in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The request type that implements <see cref="IRequest"/>.</typeparam>
	/// <typeparam name="THandler">The handler implementation type that implements <see cref="IRequestHandler{TRequest}"/>.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandler<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services)
		where TRequest : class, IRequest
		where THandler : class, IRequestHandler<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped<IRequestHandler<TRequest>, THandler>();

		return services;
	}

	/// <summary>
	/// Registers a request handler in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The request type that implements <see cref="IRequest{TResponse}"/>.</typeparam>
	/// <typeparam name="TResponse">The response type returned by the handler.</typeparam>
	/// <typeparam name="THandler">The handler implementation type that implements <see cref="IRequestHandler{TRequest, TResponse}"/>.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where THandler : class, IRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped<IRequestHandler<TRequest, TResponse>, THandler>();
		services.AddXRequestResolver<TRequest, TResponse>();

		return services;
	}

	/// <summary>
	/// Registers a scoped exception handler for void requests.
	/// </summary>
	/// <typeparam name="TRequest">The request type the exception handler will handle.</typeparam>
	/// <typeparam name="TExceptionHandler">The exception handler implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandlerException<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services)
		where TRequest : class, IRequest
		where TExceptionHandler : class, IRequestHandlerException<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IRequestHandlerException<TRequest>, TExceptionHandler>();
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
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IRequestHandlerException<TRequest, TResponse>, TExceptionHandler>();
		return services;
	}

	/// <summary>
	/// Adds the authorization pipeline behavior to the service collection for void, response, stream, and paged requests.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXAuthorizationBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped(typeof(IPipelineBehavior<,>), typeof(AuthorizationBehavior<,>));
		services.AddScoped(typeof(IPipelineBehavior<>), typeof(AuthorizationBehavior<>));
		services.AddScoped(typeof(IStreamPipelineBehavior<,>), typeof(StreamAuthorizationBehavior<,>));
		services.AddScoped(typeof(IStreamPagedPipelineBehavior<,>), typeof(PagedAuthorizationBehavior<,>));
		return services;
	}

	/// <summary>
	/// Adds the caching pipeline behavior to the service collection for void and response requests.
	/// Stream/paged shapes are intentionally skipped because caching conflicts with streaming semantics.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXCachingBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped(typeof(IPipelineBehavior<,>), typeof(CachingBehavior<,>));
		services.AddScoped(typeof(IPipelineBehavior<>), typeof(CachingBehavior<>));
		return services;
	}

	/// <summary>
	/// Adds exception handling pipeline behavior to the service collection for void, response, stream, and paged requests.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXExceptionBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ExceptionBehavior<,>));
		services.AddScoped(typeof(IPipelineBehavior<>), typeof(ExceptionBehavior<>));
		services.AddScoped(typeof(IStreamPipelineBehavior<,>), typeof(StreamExceptionBehavior<,>));
		services.AddScoped(typeof(IStreamPagedPipelineBehavior<,>), typeof(PagedExceptionBehavior<,>));
		return services;
	}

	/// <summary>
	/// Registers request handlers from the specified assemblies into the dependency injection container.
	/// </summary>
	/// <remarks>Scans assemblies for sealed classes implementing <see cref="IRequestHandler{TRequest}"/>, 
	/// <see cref="IRequestHandler{TRequest, TResponse}"/>, <see cref="IRequestHandlerException{TRequest}"/>,
	/// <see cref="IRequestHandlerException{TRequest, TResponse}"/>, <see cref="IStreamRequestHandler{TRequest, TResponse}"/>,
	/// or <see cref="IStreamPagedRequestHandler{TRequest, TResponse}"/> and registers them as scoped services.
	/// </remarks>
	/// <param name="services">The service collection to add the handlers to.</param>
	/// <param name="assemblies">The assemblies to scan for handler types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresUnreferencedCode("This method uses reflection to discover handler types, which may be trimmed.")]
	[RequiresDynamicCode("This method uses reflection to discover handler types, which may not be supported in AOT scenarios.")]
	public static IServiceCollection AddXRequestHandlers(
		this IServiceCollection services,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		var voidHandlers = new List<(Type Handler, Type Request)>(128);
		var responseHandlers = new List<(Type Handler, Type Request, Type Response)>(128);
		var voidExceptionHandlers = new List<(Type Handler, Type Request)>(128);
		var responseExceptionHandlers = new List<(Type Handler, Type Request, Type Response)>(128);
		var streamHandlers = new List<(Type Handler, Type Request, Type Response)>(128);
		var pagedStreamHandlers = new List<(Type Handler, Type Request, Type Response)>(128);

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

					Type genericDef = iface.GetGenericTypeDefinition();

					if (genericDef == typeof(IRequestHandler<,>))
					{
						Type[] args = iface.GetGenericArguments();
						responseHandlers.Add((type, args[0], args[1]));
						break;
					}

					if (genericDef == typeof(IRequestHandler<>))
					{
						Type[] args = iface.GetGenericArguments();
						voidHandlers.Add((type, args[0]));
						break;
					}

					if (genericDef == typeof(IRequestHandlerException<,>))
					{
						Type[] args = iface.GetGenericArguments();
						responseExceptionHandlers.Add((type, args[0], args[1]));
						break;
					}

					if (genericDef == typeof(IRequestHandlerException<>))
					{
						Type[] args = iface.GetGenericArguments();
						voidExceptionHandlers.Add((type, args[0]));
						break;
					}

					if (genericDef == typeof(IStreamRequestHandler<,>))
					{
						Type[] args = iface.GetGenericArguments();
						streamHandlers.Add((type, args[0], args[1]));
						break;
					}

					if (genericDef == typeof(IStreamPagedRequestHandler<,>))
					{
						Type[] args = iface.GetGenericArguments();
						pagedStreamHandlers.Add((type, args[0], args[1]));
						break;
					}
				}
			}
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in responseHandlers)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXRequestHandler) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, handlerType)
				.Invoke(null, [services]);
		}

		foreach ((Type handlerType, Type requestType) in voidHandlers)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXRequestHandler) && m.GetGenericArguments().Length == 2);

			method
				.MakeGenericMethod(requestType, handlerType)
				.Invoke(null, [services]);
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in responseExceptionHandlers)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXRequestHandlerException) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, handlerType)
				.Invoke(null, [services]);
		}

		foreach ((Type handlerType, Type requestType) in voidExceptionHandlers)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXRequestHandlerException) && m.GetGenericArguments().Length == 2);

			method
				.MakeGenericMethod(requestType, handlerType)
				.Invoke(null, [services]);
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in streamHandlers)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXStreamRequestHandler) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, handlerType)
				.Invoke(null, [services]);
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in pagedStreamHandlers)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXStreamPagedRequestHandler) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, handlerType)
				.Invoke(null, [services]);
		}

		return services;
	}

	/// <summary>
	/// Registers pipeline behaviors from the specified assemblies into the dependency injection container.
	/// </summary>
	/// <remarks>Scans assemblies for sealed classes implementing <see cref="IPipelineBehavior{TRequest}"/>,
	/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>, <see cref="IPipelinePreBehavior{TRequest}"/>,
	/// <see cref="IPipelinePostBehavior{TRequest}"/>, <see cref="IPipelinePostBehavior{TRequest, TResponse}"/>,
	/// <see cref="IStreamPipelineBehavior{TRequest, TResponse}"/>, <see cref="IStreamPagedPipelineBehavior{TRequest, TResponse}"/>,
	/// <see cref="IStreamPipelinePostBehavior{TRequest, TResponse}"/>, or <see cref="IStreamPagedPipelinePostBehavior{TRequest, TResponse}"/>
	/// and registers them as scoped services.
	/// </remarks>
	/// <param name="services">The service collection to add the behaviors to.</param>
	/// <param name="assemblies">The assemblies to scan for behavior types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresUnreferencedCode("This method uses reflection to discover behavior types, which may be trimmed.")]
	[RequiresDynamicCode("This method uses reflection to discover behavior types, which may not be supported in AOT scenarios.")]
	public static IServiceCollection AddXPipelineBehaviors(
		this IServiceCollection services,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		var voidBehaviors = new List<(Type Behavior, Type Request)>(128);
		var responseBehaviors = new List<(Type Behavior, Type Request, Type Response)>(128);
		var preBehaviors = new List<(Type Behavior, Type Request)>(128);
		var voidPostBehaviors = new List<(Type Behavior, Type Request)>(128);
		var responsePostBehaviors = new List<(Type Behavior, Type Request, Type Response)>(128);
		var streamBehaviors = new List<(Type Behavior, Type Request, Type Response)>(128);
		var pagedBehaviors = new List<(Type Behavior, Type Request, Type Response)>(128);
		var streamPostBehaviors = new List<(Type Behavior, Type Request, Type Response)>(128);
		var pagedPostBehaviors = new List<(Type Behavior, Type Request, Type Response)>(128);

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

					Type genericDef = iface.GetGenericTypeDefinition();
					Type[] args = iface.GetGenericArguments();

					if (genericDef == typeof(IPipelineBehavior<,>))
					{
						responseBehaviors.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IPipelineBehavior<>))
					{
						voidBehaviors.Add((type, args[0]));
					}
					else if (genericDef == typeof(IPipelinePreBehavior<>))
					{
						preBehaviors.Add((type, args[0]));
					}
					else if (genericDef == typeof(IPipelinePostBehavior<,>))
					{
						responsePostBehaviors.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IPipelinePostBehavior<>))
					{
						voidPostBehaviors.Add((type, args[0]));
					}
					else if (genericDef == typeof(IStreamPipelineBehavior<,>))
					{
						streamBehaviors.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IStreamPagedPipelineBehavior<,>))
					{
						pagedBehaviors.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IStreamPipelinePostBehavior<,>))
					{
						streamPostBehaviors.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IStreamPagedPipelinePostBehavior<,>))
					{
						pagedPostBehaviors.Add((type, args[0], args[1]));
					}
				}
			}
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in responseBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXPipelineBehavior) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType) in voidBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXPipelineBehavior) && m.GetGenericArguments().Length == 2);

			method
				.MakeGenericMethod(requestType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType) in preBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXPipelinePreBehavior) && m.GetGenericArguments().Length == 2);

			method
				.MakeGenericMethod(requestType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType) in voidPostBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXPipelinePostBehavior) && m.GetGenericArguments().Length == 2);

			method
				.MakeGenericMethod(requestType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in responsePostBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXPipelinePostBehavior) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in streamBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXStreamPipelineBehavior) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in pagedBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXStreamPagedPipelineBehavior) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in streamPostBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXStreamPipelinePostBehavior) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, behaviorType)
				.Invoke(null, [services]);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in pagedPostBehaviors)
		{
			MethodInfo method = typeof(HandlerServiceCollectionExtensions)
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.First(m => m.Name == nameof(AddXStreamPagedPipelinePostBehavior) && m.GetGenericArguments().Length == 3);

			method
				.MakeGenericMethod(requestType, responseType, behaviorType)
				.Invoke(null, [services]);
		}

		return services;
	}

	/// <summary>
	/// Registers a stream request handler in the dependency injection container.
	/// </summary>
	public static IServiceCollection AddXStreamRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
		where THandler : class, IStreamRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IStreamRequestHandler<TRequest, TResponse>, THandler>();
		services.AddXStreamRequestResolver<TRequest, TResponse>();
		return services;
	}

	/// <summary>
	/// Registers a paged stream request handler in the dependency injection container.
	/// </summary>
	public static IServiceCollection AddXStreamPagedRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where THandler : class, IStreamPagedRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IStreamPagedRequestHandler<TRequest, TResponse>, THandler>();
		services.AddXStreamPagedRequestResolver<TRequest, TResponse>();
		return services;
	}

	/// <summary>
	/// Registers a scoped stream pipeline behavior.
	/// </summary>
	public static IServiceCollection AddXStreamPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
		where TBehavior : class, IStreamPipelineBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IStreamPipelineBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped paged stream pipeline behavior.
	/// </summary>
	public static IServiceCollection AddXStreamPagedPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where TBehavior : class, IStreamPagedPipelineBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IStreamPagedPipelineBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped stream pipeline post-behavior.
	/// </summary>
	public static IServiceCollection AddXStreamPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
		where TBehavior : class, IStreamPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IStreamPipelinePostBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}

	/// <summary>
	/// Registers a scoped paged stream pipeline post-behavior.
	/// </summary>
	public static IServiceCollection AddXStreamPagedPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where TBehavior : class, IStreamPagedPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddScoped<IStreamPagedPipelinePostBehavior<TRequest, TResponse>, TBehavior>();
		return services;
	}
}
