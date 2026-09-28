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

	private const string OpenBuiltInMessage =
		"Registers the built-in behavior as an open generic: under Native AOT the container cannot close it over a value-type "
		+ "response or item and throws at resolution. Register it per request with the closed overloads "
		+ "(AddXExceptionBehavior<TRequest, TResponse>() and the like) or the generated AddX{Assembly}Handlers(HandlerBehaviors).";

	/// <summary>
	/// Adds the authorization pipeline behavior for every void, response, stream and paged request implementing
	/// <see cref="IAuthorizedRequest"/>, as open generics. A second call adds nothing.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresDynamicCode(OpenBuiltInMessage)]
	public static IServiceCollection AddXAuthorizationBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(AuthorizationBehavior<,>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<>), typeof(AuthorizationBehavior<>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IStreamPipelineBehavior<,>), typeof(StreamAuthorizationBehavior<,>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IStreamPagedPipelineBehavior<,>), typeof(PagedAuthorizationBehavior<,>)));
		return services;
	}

	/// <summary>Adds the authorization behavior for the void request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXAuthorizationBehavior<TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, IAuthorizedRequest =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, AuthorizationBehavior<TRequest>>());

	/// <summary>Adds the authorization behavior for the request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXAuthorizationBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IAuthorizedRequest =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, AuthorizationBehavior<TRequest, TResponse>>());

	/// <summary>Adds the authorization behavior for the stream request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamAuthorizationBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>, IAuthorizedRequest =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IStreamPipelineBehavior<TRequest, TResponse>, StreamAuthorizationBehavior<TRequest, TResponse>>());

	/// <summary>Adds the authorization behavior for the paged stream request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The paged stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedAuthorizationBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>, IAuthorizedRequest =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IStreamPagedPipelineBehavior<TRequest, TResponse>, PagedAuthorizationBehavior<TRequest, TResponse>>());

	/// <summary>
	/// Adds the caching pipeline behavior for every void and response request implementing
	/// <see cref="ICacheableRequest"/>, as open generics, and a memory cache. A second call adds nothing.
	/// Stream/paged shapes are intentionally skipped because caching conflicts with streaming semantics.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresDynamicCode(OpenBuiltInMessage)]
	public static IServiceCollection AddXCachingBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// CachingBehavior takes an IMemoryCache. Without this, adding the behavior compiled and
		// registered fine and then failed to resolve on the first request that went through it.
		services.AddMemoryCache();

		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(CachingBehavior<,>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<>), typeof(CachingBehavior<>)));
		return services;
	}

	/// <summary>Adds the caching behavior for the void request <typeparamref name="TRequest"/>, and a memory cache (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXCachingBehavior<TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, ICacheableRequest
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddMemoryCache();
		return services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, CachingBehavior<TRequest>>());
	}

	/// <summary>Adds the caching behavior for the request <typeparamref name="TRequest"/>, and a memory cache (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXCachingBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, ICacheableRequest
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddMemoryCache();
		return services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, CachingBehavior<TRequest, TResponse>>());
	}

	/// <summary>
	/// Adds the exception behavior for every void, response, stream and paged request, as open generics. A second call
	/// adds nothing.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresDynamicCode(OpenBuiltInMessage)]
	public static IServiceCollection AddXExceptionBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(ExceptionBehavior<,>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<>), typeof(ExceptionBehavior<>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IStreamPipelineBehavior<,>), typeof(StreamExceptionBehavior<,>)));
		services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IStreamPagedPipelineBehavior<,>), typeof(PagedExceptionBehavior<,>)));
		return services;
	}

	/// <summary>Adds the exception behavior for the void request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXExceptionBehavior<TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, ExceptionBehavior<TRequest>>());

	/// <summary>Adds the exception behavior for the request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXExceptionBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse> =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, ExceptionBehavior<TRequest, TResponse>>());

	/// <summary>Adds the exception behavior for the stream request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamExceptionBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse> =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IStreamPipelineBehavior<TRequest, TResponse>, StreamExceptionBehavior<TRequest, TResponse>>());

	/// <summary>Adds the exception behavior for the paged stream request <typeparamref name="TRequest"/> (Native AOT safe).</summary>
	/// <typeparam name="TRequest">The paged stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedExceptionBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse> =>
		services.AddBuiltIn(ServiceDescriptor.Scoped<IStreamPagedPipelineBehavior<TRequest, TResponse>, PagedExceptionBehavior<TRequest, TResponse>>());

	/// <summary>
	/// Registers the exception handler of the stream request <typeparamref name="TRequest"/>, used by
	/// <see cref="StreamExceptionBehavior{TRequest, TResponse}"/>.
	/// </summary>
	/// <typeparam name="TRequest">The stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="TExceptionHandler">The exception handler type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IRequestHandlerException<TRequest, TResponse>, TExceptionHandler>();
		return services;
	}

	/// <summary>
	/// Registers the exception handler of the paged stream request <typeparamref name="TRequest"/>, used by
	/// <see cref="PagedExceptionBehavior{TRequest, TResponse}"/>.
	/// </summary>
	/// <typeparam name="TRequest">The paged stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="TExceptionHandler">The exception handler type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IRequestHandlerException<TRequest, TResponse>, TExceptionHandler>();
		return services;
	}

	private static IServiceCollection AddBuiltIn(this IServiceCollection services, ServiceDescriptor descriptor)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddEnumerable(descriptor);
		return services;
	}

	/// <summary>
	/// Registers request handlers and exception handlers found in the specified assemblies.
	/// </summary>
	/// <remarks>
	/// <para>Registers every non-abstract, non-generic class implementing <see cref="IRequestHandler{TRequest}"/>,
	/// <see cref="IRequestHandler{TRequest, TResponse}"/>, <see cref="IStreamRequestHandler{TRequest, TResponse}"/>,
	/// <see cref="IStreamPagedRequestHandler{TRequest, TResponse}"/>, <see cref="IRequestHandlerException{TRequest}"/> or
	/// <see cref="IRequestHandlerException{TRequest, TResponse}"/>, once per implemented interface, as scoped services,
	/// with the resolvers that back the mediator's untyped overloads. A service already registered is kept.</para>
	/// <para>Without assemblies, the calling assembly is scanned. That assembly is found with
	/// <see cref="Assembly.GetCallingAssembly"/>, which can return another assembly when the JIT inlines the caller:
	/// pass the assemblies explicitly.</para>
	/// </remarks>
	/// <param name="services">The service collection to add the handlers to.</param>
	/// <param name="assemblies">The assemblies to scan for handler types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresUnreferencedCode("Assembly scanning enumerates every type in the given assemblies; the trimmer cannot see which handlers are used, so they may be removed. For a trim-safe and AOT-safe application, reference the Xpandables source generator instead — it emits the equivalent explicit registrations at compile time.")]
	[RequiresDynamicCode("Assembly scanning closes generic service types over the discovered type arguments at run time, which requires code generation when a response type is a value type. Use the Xpandables source generator for AOT applications.")]
	public static IServiceCollection AddXRequestHandlers(
		this IServiceCollection services,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		Scan(services, assembliesArray, HandlerRules);
		return services;
	}

	/// <summary>
	/// Registers pipeline behaviors found in the specified assemblies.
	/// </summary>
	/// <remarks>
	/// <para>Registers every non-abstract class implementing <see cref="IPipelineBehavior{TRequest}"/>,
	/// <see cref="IPipelineBehavior{TRequest, TResponse}"/>, <see cref="IPipelinePreBehavior{TRequest}"/>,
	/// <see cref="IPipelinePostBehavior{TRequest}"/>, <see cref="IPipelinePostBehavior{TRequest, TResponse}"/>,
	/// <see cref="IStreamPipelineBehavior{TRequest, TResponse}"/>, <see cref="IStreamPagedPipelineBehavior{TRequest, TResponse}"/>,
	/// <see cref="IStreamPipelinePostBehavior{TRequest, TResponse}"/> or <see cref="IStreamPagedPipelinePostBehavior{TRequest, TResponse}"/>,
	/// once per implemented interface, as scoped services. A generic behavior whose type parameters are the interface's
	/// (<c>LoggingBehavior&lt;TRequest, TResponse&gt; : IPipelineBehavior&lt;TRequest, TResponse&gt;</c>) is registered
	/// as an open generic. Scanning twice registers nothing new.</para>
	/// <para>Without assemblies, the calling assembly is scanned. That assembly is found with
	/// <see cref="Assembly.GetCallingAssembly"/>, which can return another assembly when the JIT inlines the caller:
	/// pass the assemblies explicitly.</para>
	/// </remarks>
	/// <param name="services">The service collection to add the behaviors to.</param>
	/// <param name="assemblies">The assemblies to scan for behavior types. If empty or null, uses the calling assembly.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresUnreferencedCode("Assembly scanning enumerates every type in the given assemblies; the trimmer cannot see which behaviors are used, so they may be removed. For a trim-safe and AOT-safe application, reference the Xpandables source generator or register behaviors explicitly with AddXPipelineBehavior<,,>().")]
	[RequiresDynamicCode("Assembly scanning closes generic service types over the discovered type arguments at run time, which requires code generation when a response type is a value type. Use the Xpandables source generator or register behaviors explicitly with AddXPipelineBehavior<,,>() for AOT applications.")]
	public static IServiceCollection AddXPipelineBehaviors(
		this IServiceCollection services,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		Scan(services, assembliesArray, BehaviorRules);
		return services;
	}

	/// <summary>A scanned service interface: handlers keep the first registration, behaviors accumulate.</summary>
	private readonly record struct ScanRule(Type Service, bool IsBehavior, Type? Resolver = null);

	private static readonly ScanRule[] HandlerRules =
	[
		new(typeof(IRequestHandler<>), IsBehavior: false),
		new(typeof(IRequestHandler<,>), IsBehavior: false, typeof(RequestResolver<,>)),
		new(typeof(IStreamRequestHandler<,>), IsBehavior: false, typeof(StreamRequestResolver<,>)),
		new(typeof(IStreamPagedRequestHandler<,>), IsBehavior: false, typeof(StreamPagedRequestResolver<,>)),
		new(typeof(IRequestHandlerException<>), IsBehavior: false),
		new(typeof(IRequestHandlerException<,>), IsBehavior: false),
	];

	private static readonly ScanRule[] BehaviorRules =
	[
		new(typeof(IPipelineBehavior<>), IsBehavior: true),
		new(typeof(IPipelineBehavior<,>), IsBehavior: true),
		new(typeof(IPipelinePreBehavior<>), IsBehavior: true),
		new(typeof(IPipelinePostBehavior<>), IsBehavior: true),
		new(typeof(IPipelinePostBehavior<,>), IsBehavior: true),
		new(typeof(IStreamPipelineBehavior<,>), IsBehavior: true),
		new(typeof(IStreamPipelinePostBehavior<,>), IsBehavior: true),
		new(typeof(IStreamPagedPipelineBehavior<,>), IsBehavior: true),
		new(typeof(IStreamPagedPipelinePostBehavior<,>), IsBehavior: true),
	];

	[RequiresUnreferencedCode("Enumerates the types of the assemblies and registers them by reflection.")]
	[RequiresDynamicCode("Closes generic resolver types over discovered type arguments.")]
	private static void Scan(IServiceCollection services, Assembly[] assemblies, ScanRule[] rules)
	{
		foreach (Assembly assembly in assemblies)
		{
			Type?[] types;

			try
			{
				types = assembly.GetTypes();
			}
			catch (ReflectionTypeLoadException ex)
			{
				types = ex.Types;
			}

			foreach (Type? type in types)
			{
				// Static classes are abstract; interfaces, structs and delegates are not candidates.
				if (type is not { IsClass: true, IsAbstract: false } || typeof(Delegate).IsAssignableFrom(type))
				{
					continue;
				}

				foreach (Type contract in type.GetInterfaces())
				{
					if (!contract.IsGenericType)
					{
						continue;
					}

					Type definition = contract.GetGenericTypeDefinition();
					int index = Array.FindIndex(rules, rule => rule.Service == definition);

					if (index >= 0)
					{
						Register(services, type, contract, definition, rules[index]);
					}
				}
			}
		}
	}

	[RequiresUnreferencedCode("Registers a discovered type by reflection.")]
	[RequiresDynamicCode("Closes a generic resolver type over discovered type arguments.")]
	private static void Register(IServiceCollection services, Type type, Type contract, Type definition, ScanRule rule)
	{
		if (type.IsGenericTypeDefinition)
		{
			// Only a behavior that forwards its own type parameters, in order, can be registered open; the container
			// closes it per request. Anything else (a handler, a partially closed behavior) cannot be registered.
			if (rule.IsBehavior && contract.GetGenericArguments().SequenceEqual(type.GetGenericArguments()))
			{
				services.TryAddEnumerable(ServiceDescriptor.Scoped(definition, type));
			}

			return;
		}

		if (contract.ContainsGenericParameters)
		{
			return;
		}

		if (rule.IsBehavior)
		{
			services.TryAddEnumerable(ServiceDescriptor.Scoped(contract, type));
			return;
		}

		services.TryAdd(ServiceDescriptor.Scoped(contract, type));

		if (rule.Resolver is { } resolver)
		{
			services.TryAddEnumerable(
				ServiceDescriptor.Singleton(typeof(IRequestResolver), resolver.MakeGenericType(contract.GetGenericArguments())));
		}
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
