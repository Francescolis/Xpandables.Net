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

		// Registered so that pipeline ordering is configurable at all. Nothing registered
		// HandlerOptions, so GetService<HandlerOptions>() in the pipeline caches always returned null
		// and silently fell back to Default — making the whole ordering surface unreachable.
		services.TryAddSingleton(HandlerOptions.Default);

		// Singleton: the resolvers are stateless (Resolve ignores the provider it is handed and
		// returns a delegate built once), so rebuilding the type map for every scope was pure
		// per-request cost.
		services.TryAddSingleton<IRequestProvider>(static sp =>
		{
			IEnumerable<IRequestResolver> resolvers = sp.GetServices<IRequestResolver>();
			return new RequestFactory(sp, resolvers);
		});

		return services;
	}

	/// <summary>
	/// Configures the handler pipeline options, starting from <see cref="HandlerOptions.Default"/>.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="configure">Receives the default options and returns the options to use. <see cref="HandlerOptions"/>
	/// is an immutable record, so use a <see langword="with"/> expression.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <example>
	/// <code>
	/// services.AddXHandlerOptions(defaults => defaults with
	/// {
	///     BehaviorOrders = [new() { PipelineName = nameof(MyBehavior&lt;,&gt;), Order = 0 }]
	/// });
	/// </code>
	/// </example>
	public static IServiceCollection AddXHandlerOptions(
		this IServiceCollection services,
		Func<HandlerOptions, HandlerOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configure);

		HandlerOptions options = configure(HandlerOptions.Default)
			?? throw new InvalidOperationException($"{nameof(configure)} returned null.");

		services.Replace(ServiceDescriptor.Singleton(options));

		return services;
	}

	/// <summary>
	/// Registers the specified handler pipeline options.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="options">The options to use.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXHandlerOptions(this IServiceCollection services, HandlerOptions options)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(options);

		services.Replace(ServiceDescriptor.Singleton(options));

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
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IRequestResolver, RequestResolver<TRequest, TResponse>>());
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
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IRequestResolver, StreamRequestResolver<TRequest, TResponse>>());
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
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IRequestResolver, StreamPagedRequestResolver<TRequest, TResponse>>());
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
	/// type <typeparamref name="TResponse"/>: a response request, or a stream or paged stream request and its item type.
	/// </summary>
	/// <remarks>The constraint is the one <see cref="IRequestHandlerException{TRequest, TResponse}"/> declares: the
	/// exception behaviors of streams and paged streams resolve these handlers too.</remarks>
	/// <typeparam name="TRequest">The request type the exception handler will handle.</typeparam>
	/// <typeparam name="TResponse">The response type returned by the request handler, or the item type of a stream.</typeparam>
	/// <typeparam name="TExceptionHandler">The exception handler implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services)
		where TRequest : class, IRequestBase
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

		// CachingBehavior takes an IMemoryCache. Without this, adding the behavior compiled and
		// registered fine and then failed to resolve on the first request that went through it.
		services.AddMemoryCache();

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
	/// or <see cref="IStreamPagedRequestHandler{TRequest, TResponse}"/> and registers them as scoped services,
	/// once for each of these interfaces a class implements.
	/// <para>An open generic class is registered as an open generic service when it implements the interface
	/// over exactly its own type parameters, in order (<c>Handler&lt;TRequest, TResponse&gt; :
	/// IRequestHandler&lt;TRequest, TResponse&gt;</c>). Any other open generic shape cannot be expressed to the
	/// container and is rejected.</para>
	/// </remarks>
	/// <param name="services">The service collection to add the handlers to.</param>
	/// <param name="assemblies">The assemblies to scan for handler types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <exception cref="NotSupportedException">An open generic class implements a handler interface over type
	/// arguments other than exactly its own type parameters.</exception>
	[RequiresUnreferencedCode("Assembly scanning enumerates every type in the given assemblies; the trimmer cannot see which handlers are used, so they may be removed. For a trim-safe and AOT-safe application, reference the Xpandables source generator instead — it emits the equivalent explicit AddXRequestHandler<,,>() calls at compile time.")]
	[RequiresDynamicCode("Assembly scanning closes generic service types over the discovered type arguments at run time, which requires code generation when a response type is a value type. Use the Xpandables source generator for AOT applications.")]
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
		var openGenericHandlers = new List<(Type Service, Type Handler)>();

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

					// Every handler interface of the class is registered: a class may handle several
					// requests, or handle a request and its exceptions.
					if (Array.IndexOf(s_handlerDefinitions, genericDef) < 0)
					{
						continue;
					}

					if (type.IsGenericTypeDefinition)
					{
						openGenericHandlers.Add((genericDef, RequireOpenGenericOver(type, iface)));
						continue;
					}

					Type[] args = iface.GetGenericArguments();

					if (genericDef == typeof(IRequestHandler<,>))
					{
						responseHandlers.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IRequestHandler<>))
					{
						voidHandlers.Add((type, args[0]));
					}
					else if (genericDef == typeof(IRequestHandlerException<,>))
					{
						responseExceptionHandlers.Add((type, args[0], args[1]));
					}
					else if (genericDef == typeof(IRequestHandlerException<>))
					{
						voidExceptionHandlers.Add((type, args[0]));
					}
					else if (genericDef == typeof(IStreamRequestHandler<,>))
					{
						streamHandlers.Add((type, args[0], args[1]));
					}
					else
					{
						pagedStreamHandlers.Add((type, args[0], args[1]));
					}
				}
			}
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in responseHandlers)
		{
			TryAddScopedClosed(services, typeof(IRequestHandler<,>), [requestType, responseType], handlerType);
			TryAddResolver(services, typeof(RequestResolver<,>), [requestType, responseType]);
		}

		foreach ((Type handlerType, Type requestType) in voidHandlers)
		{
			TryAddScopedClosed(services, typeof(IRequestHandler<>), [requestType], handlerType);
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in responseExceptionHandlers)
		{
			TryAddScopedClosed(services, typeof(IRequestHandlerException<,>), [requestType, responseType], handlerType);
		}

		foreach ((Type handlerType, Type requestType) in voidExceptionHandlers)
		{
			TryAddScopedClosed(services, typeof(IRequestHandlerException<>), [requestType], handlerType);
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in streamHandlers)
		{
			TryAddScopedClosed(services, typeof(IStreamRequestHandler<,>), [requestType, responseType], handlerType);
			TryAddResolver(services, typeof(StreamRequestResolver<,>), [requestType, responseType]);
		}

		foreach ((Type handlerType, Type requestType, Type responseType) in pagedStreamHandlers)
		{
			TryAddScopedClosed(services, typeof(IStreamPagedRequestHandler<,>), [requestType, responseType], handlerType);
			TryAddResolver(services, typeof(StreamPagedRequestResolver<,>), [requestType, responseType]);
		}

		foreach ((Type serviceType, Type handlerType) in openGenericHandlers)
		{
			services.TryAdd(ServiceDescriptor.Scoped(serviceType, handlerType));
		}

		return services;
	}

	private static readonly Type[] s_handlerDefinitions =
	[
		typeof(IRequestHandler<,>),
		typeof(IRequestHandler<>),
		typeof(IRequestHandlerException<,>),
		typeof(IRequestHandlerException<>),
		typeof(IStreamRequestHandler<,>),
		typeof(IStreamPagedRequestHandler<,>)
	];

	private static readonly Type[] s_behaviorDefinitions =
	[
		typeof(IPipelineBehavior<,>),
		typeof(IPipelineBehavior<>),
		typeof(IPipelinePreBehavior<>),
		typeof(IPipelinePostBehavior<,>),
		typeof(IPipelinePostBehavior<>),
		typeof(IStreamPipelineBehavior<,>),
		typeof(IStreamPagedPipelineBehavior<,>),
		typeof(IStreamPipelinePostBehavior<,>),
		typeof(IStreamPagedPipelinePostBehavior<,>)
	];

	/// <summary>
	/// Returns <paramref name="openType"/> when it implements <paramref name="closedInterface"/> over exactly its
	/// own type parameters, in order — the only open generic shape the container can register
	/// (<c>IService&lt;,&gt;</c> → <c>Impl&lt;,&gt;</c>).
	/// </summary>
	/// <remarks>
	/// Any other shape used to be registered as a service closed over the type's own parameters, which the
	/// container rejects when the provider is built, far from the scan that produced it.
	/// </remarks>
	/// <exception cref="NotSupportedException">The interface's type arguments are not the type's parameters.</exception>
	private static Type RequireOpenGenericOver(Type openType, Type closedInterface)
	{
		if (!openType.GetGenericArguments().SequenceEqual(closedInterface.GetGenericArguments()))
		{
			throw new NotSupportedException(
				$"The open generic type '{openType.FullName ?? openType.Name}' implements '{closedInterface.Name}' over " +
				"type arguments that are not exactly its own type parameters, in order. The container can only " +
				"register an open generic type against the open service over the same parameters. Register the " +
				"closed types it serves explicitly instead.");
		}

		return openType;
	}

	/// <summary>
	/// Registers a discovered implementation against a closed generic service, if that service is not already
	/// registered — the reflection-free equivalent of the corresponding <c>TryAddScoped&lt;TService, TImpl&gt;</c>.
	/// </summary>
	/// <remarks>
	/// This replaces a <see cref="MethodInfo.MakeGenericMethod(Type[])"/> plus <see cref="MethodBase.Invoke(object, object[])"/>
	/// round-trip that was preceded by a full <c>GetMethods()</c> scan <em>inside</em> the loop — so the scan ran once per
	/// discovered handler. It also removes two failure modes: an overload added to any of the target methods would have
	/// made <c>First(...)</c> pick an arbitrary match, and <c>Invoke</c> wrapped every registration error in a
	/// <see cref="TargetInvocationException"/>.
	/// </remarks>
	[RequiresUnreferencedCode("The discovered type arguments are not statically analysable, so the closed generic service type cannot be preserved by the trimmer.")]
	[RequiresDynamicCode("Closing a generic service type over the discovered type arguments requires runtime code generation when a type argument is a value type.")]
	private static void TryAddScopedClosed(
		IServiceCollection services,
		Type openServiceType,
		Type[] typeArguments,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType) =>
		services.TryAdd(ServiceDescriptor.Scoped(openServiceType.MakeGenericType(typeArguments), implementationType));

	/// <summary>
	/// Registers a discovered implementation against a closed generic service, allowing multiple implementations —
	/// the reflection-free equivalent of the corresponding <c>AddScoped&lt;TService, TImpl&gt;</c>.
	/// </summary>
	[RequiresUnreferencedCode("The discovered type arguments are not statically analysable, so the closed generic service type cannot be preserved by the trimmer.")]
	[RequiresDynamicCode("Closing a generic service type over the discovered type arguments requires runtime code generation when a type argument is a value type.")]
	private static void AddScopedClosed(
		IServiceCollection services,
		Type openServiceType,
		Type[] typeArguments,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType) =>
		services.Add(ServiceDescriptor.Scoped(openServiceType.MakeGenericType(typeArguments), implementationType));

	/// <summary>
	/// Registers the resolver that backs the mediator's non-generic dispatch overloads for a discovered request type.
	/// </summary>
	[RequiresUnreferencedCode("The discovered type arguments are not statically analysable, so the closed resolver type cannot be preserved by the trimmer.")]
	[RequiresDynamicCode("Closing the resolver type over the discovered type arguments requires runtime code generation when a type argument is a value type.")]
	private static void TryAddResolver(
		IServiceCollection services,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type openResolverType,
		Type[] typeArguments) =>
		services.TryAddEnumerable(
			ServiceDescriptor.Singleton(typeof(IRequestResolver), openResolverType.MakeGenericType(typeArguments)));

	/// <summary>
	/// Registers pipeline behaviors from the specified assemblies into the dependency injection container.
	/// </summary>
	/// <remarks>Scans assemblies for sealed classes implementing <see cref="IPipelineBehavior{TRequest}"/>,
	/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>, <see cref="IPipelinePreBehavior{TRequest}"/>,
	/// <see cref="IPipelinePostBehavior{TRequest}"/>, <see cref="IPipelinePostBehavior{TRequest, TResponse}"/>,
	/// <see cref="IStreamPipelineBehavior{TRequest, TResponse}"/>, <see cref="IStreamPagedPipelineBehavior{TRequest, TResponse}"/>,
	/// <see cref="IStreamPipelinePostBehavior{TRequest, TResponse}"/>, or <see cref="IStreamPagedPipelinePostBehavior{TRequest, TResponse}"/>
	/// and registers them as scoped services.
	/// <para>An open generic class is registered as an open generic service when it implements the interface
	/// over exactly its own type parameters, in order (<c>LoggingBehavior&lt;TRequest, TResponse&gt; :
	/// IPipelineBehavior&lt;TRequest, TResponse&gt;</c>); it then applies to every request that satisfies its
	/// constraints. Any other open generic shape cannot be expressed to the container and is rejected.</para>
	/// </remarks>
	/// <param name="services">The service collection to add the behaviors to.</param>
	/// <param name="assemblies">The assemblies to scan for behavior types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <exception cref="NotSupportedException">An open generic class implements a behavior interface over type
	/// arguments other than exactly its own type parameters.</exception>
	[RequiresUnreferencedCode("Assembly scanning enumerates every type in the given assemblies; the trimmer cannot see which behaviors are used, so they may be removed. For a trim-safe and AOT-safe application, register behaviors explicitly with AddXPipelineBehavior<,,>().")]
	[RequiresDynamicCode("Assembly scanning closes generic service types over the discovered type arguments at run time, which requires code generation when a response type is a value type. Register behaviors explicitly with AddXPipelineBehavior<,,>() for AOT applications.")]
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
		var openGenericBehaviors = new List<(Type Service, Type Behavior)>();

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

					if (Array.IndexOf(s_behaviorDefinitions, genericDef) < 0)
					{
						continue;
					}

					if (type.IsGenericTypeDefinition)
					{
						openGenericBehaviors.Add((genericDef, RequireOpenGenericOver(type, iface)));
						continue;
					}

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
			AddScopedClosed(services, typeof(IPipelineBehavior<,>), [requestType, responseType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType) in voidBehaviors)
		{
			AddScopedClosed(services, typeof(IPipelineBehavior<>), [requestType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType) in preBehaviors)
		{
			AddScopedClosed(services, typeof(IPipelinePreBehavior<>), [requestType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType) in voidPostBehaviors)
		{
			AddScopedClosed(services, typeof(IPipelinePostBehavior<>), [requestType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in responsePostBehaviors)
		{
			AddScopedClosed(services, typeof(IPipelinePostBehavior<,>), [requestType, responseType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in streamBehaviors)
		{
			AddScopedClosed(services, typeof(IStreamPipelineBehavior<,>), [requestType, responseType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in pagedBehaviors)
		{
			AddScopedClosed(services, typeof(IStreamPagedPipelineBehavior<,>), [requestType, responseType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in streamPostBehaviors)
		{
			AddScopedClosed(services, typeof(IStreamPipelinePostBehavior<,>), [requestType, responseType], behaviorType);
		}

		foreach ((Type behaviorType, Type requestType, Type responseType) in pagedPostBehaviors)
		{
			AddScopedClosed(services, typeof(IStreamPagedPipelinePostBehavior<,>), [requestType, responseType], behaviorType);
		}

		foreach ((Type serviceType, Type behaviorType) in openGenericBehaviors)
		{
			services.Add(ServiceDescriptor.Scoped(serviceType, behaviorType));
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
