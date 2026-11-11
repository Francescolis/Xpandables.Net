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
	/// Registers the <see cref="IMediator"/> implementation as a scoped service, the singleton
	/// <see cref="IRequestProvider"/> used by untyped dispatch, and <see cref="HandlerOptions.Default"/> unless options
	/// are already registered.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXMediator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<IMediator, Mediator>();

		// The default pipeline order; AddXHandlerOptions replaces this registration to change it.
		services.TryAddSingleton(HandlerOptions.Default);

		// The pipeline of each request type, computed at its first request: registrations are fixed once the container
		// is built, so one per container.
		services.TryAddSingleton<PipelineShapes>();

		// Singleton: the resolvers hold only container-wide state (Resolve ignores the provider it is
		// handed and returns a delegate built once), so the type map is built once for the container
		// rather than once per scope.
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
	/// <remarks>The result replaces any registered options; <paramref name="configure"/> receives
	/// <see cref="HandlerOptions.Default"/>, not the options registered so far.</remarks>
	/// <exception cref="InvalidOperationException"><paramref name="configure"/> returned <see langword="null"/>.</exception>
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
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRequestResolver, RequestResolver<TRequest, TResponse>>());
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
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRequestResolver, StreamRequestResolver<TRequest, TResponse>>());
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
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRequestResolver, StreamPagedRequestResolver<TRequest, TResponse>>());
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline behavior for a void request.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXPipelineBehavior<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest
		where TBehavior : class, IPipelineBehavior<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, TBehavior>());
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
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TBehavior : class, IPipelineBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, TBehavior>());
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline pre-behavior for the specified request type.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline pre-behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXPipelinePreBehavior<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequestBase
		where TBehavior : class, IPipelinePreBehavior<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelinePreBehavior<TRequest>, TBehavior>());
		return services;
	}

	/// <summary>
	/// Registers a scoped pipeline post behavior for a void request.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TBehavior">The pipeline post behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXPipelinePostBehavior<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest
		where TBehavior : class, IPipelinePostBehavior<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelinePostBehavior<TRequest>, TBehavior>());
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
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>
		where TBehavior : class, IPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelinePostBehavior<TRequest, TResponse>, TBehavior>());
		return services;
	}

	/// <summary>
	/// Registers a void request handler in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The request type that implements <see cref="IRequest"/>.</typeparam>
	/// <typeparam name="THandler">The handler implementation type that implements <see cref="IRequestHandler{TRequest}"/>.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandler<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IRequest
		where THandler : class, IRequestHandler<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAdd(new ServiceDescriptor(typeof(IRequestHandler<TRequest>), typeof(THandler), lifetime));

		return services;
	}

	/// <summary>
	/// Registers a request handler in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The request type that implements <see cref="IRequest{TResponse}"/>.</typeparam>
	/// <typeparam name="TResponse">The response type returned by the handler.</typeparam>
	/// <typeparam name="THandler">The handler implementation type that implements <see cref="IRequestHandler{TRequest, TResponse}"/>.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IRequest<TResponse>
		where THandler : class, IRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAdd(new ServiceDescriptor(typeof(IRequestHandler<TRequest, TResponse>), typeof(THandler), lifetime));
		services.AddXRequestResolver<TRequest, TResponse>();

		return services;
	}

	/// <summary>
	/// Registers a scoped exception handler for void requests.
	/// </summary>
	/// <typeparam name="TRequest">The request type the exception handler will handle.</typeparam>
	/// <typeparam name="TExceptionHandler">The exception handler implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <remarks>Also registers the exception behavior that hands the request's failures to it.</remarks>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandlerException<TRequest, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IRequest
		where TExceptionHandler : class, IRequestHandlerException<TRequest>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(new ServiceDescriptor(typeof(IRequestHandlerException<TRequest>), typeof(TExceptionHandler), lifetime));
		services.AddXExceptionBehavior<TRequest>();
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
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <remarks>Also registers the exception behavior that hands the request's failures to it.</remarks>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(new ServiceDescriptor(typeof(IRequestHandlerException<TRequest, TResponse>), typeof(TExceptionHandler), lifetime));
		services.AddXExceptionBehavior<TRequest, TResponse>();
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
	/// Adds the caching behavior for the void request <typeparamref name="TRequest"/>, the memory cache and the
	/// <see cref="IRequestCache"/> (Native AOT safe).
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXCachingBehavior<TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, ICacheableRequest
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddMemoryCache();
		services.TryAddSingleton<RequestCache>();
		services.TryAddSingleton<IRequestCache>(static provider => provider.GetRequiredService<RequestCache>());
		return services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, CachingBehavior<TRequest>>());
	}

	/// <summary>
	/// Adds the caching behavior for the request <typeparamref name="TRequest"/>, the memory cache and the
	/// <see cref="IRequestCache"/> (Native AOT safe).
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXCachingBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, ICacheableRequest
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddMemoryCache();
		services.TryAddSingleton<RequestCache>();
		services.TryAddSingleton<IRequestCache>(static provider => provider.GetRequiredService<RequestCache>());
		return services.AddBuiltIn(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, CachingBehavior<TRequest, TResponse>>());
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
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <remarks>Also registers the exception behavior that hands the request's failures to it.</remarks>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IStreamRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(new ServiceDescriptor(typeof(IRequestHandlerException<TRequest, TResponse>), typeof(TExceptionHandler), lifetime));
		services.AddXStreamExceptionBehavior<TRequest, TResponse>();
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
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <remarks>Also registers the exception behavior that hands the request's failures to it.</remarks>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedRequestHandlerException<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TExceptionHandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where TExceptionHandler : class, IRequestHandlerException<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(new ServiceDescriptor(typeof(IRequestHandlerException<TRequest, TResponse>), typeof(TExceptionHandler), lifetime));
		services.AddXStreamPagedExceptionBehavior<TRequest, TResponse>();
		return services;
	}

	private static IServiceCollection AddBuiltIn(this IServiceCollection services, ServiceDescriptor descriptor)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(descriptor);
		return services;
	}

	/// <summary>
	/// Registers a stream request handler in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="THandler">The handler implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IStreamRequest<TResponse>
		where THandler : class, IStreamRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(new ServiceDescriptor(typeof(IStreamRequestHandler<TRequest, TResponse>), typeof(THandler), lifetime));
		services.AddXStreamRequestResolver<TRequest, TResponse>();
		return services;
	}

	/// <summary>
	/// Registers a paged stream request handler in the dependency injection container.
	/// </summary>
	/// <typeparam name="TRequest">The paged stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="THandler">The handler implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="lifetime">The handler's lifetime (scoped by default). An earlier registration of the service is kept, so
	/// register yours before the generated registration to choose its lifetime.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where THandler : class, IStreamPagedRequestHandler<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAdd(new ServiceDescriptor(typeof(IStreamPagedRequestHandler<TRequest, TResponse>), typeof(THandler), lifetime));
		services.AddXStreamPagedRequestResolver<TRequest, TResponse>();
		return services;
	}

	/// <summary>
	/// Registers a scoped stream pipeline behavior.
	/// </summary>
	/// <typeparam name="TRequest">The stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="TBehavior">The behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXStreamPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
		where TBehavior : class, IStreamPipelineBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IStreamPipelineBehavior<TRequest, TResponse>, TBehavior>());
		return services;
	}

	/// <summary>
	/// Registers a scoped paged stream pipeline behavior.
	/// </summary>
	/// <typeparam name="TRequest">The paged stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="TBehavior">The behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXStreamPagedPipelineBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where TBehavior : class, IStreamPagedPipelineBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IStreamPagedPipelineBehavior<TRequest, TResponse>, TBehavior>());
		return services;
	}

	/// <summary>
	/// Registers a scoped stream pipeline post-behavior.
	/// </summary>
	/// <typeparam name="TRequest">The stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="TBehavior">The post-behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXStreamPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>
		where TBehavior : class, IStreamPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IStreamPipelinePostBehavior<TRequest, TResponse>, TBehavior>());
		return services;
	}

	/// <summary>
	/// Registers a scoped paged stream pipeline post-behavior.
	/// </summary>
	/// <typeparam name="TRequest">The paged stream request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <typeparam name="TBehavior">The post-behavior implementation type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	/// <remarks>Registering the same behavior again adds nothing: it runs once per request.</remarks>
	public static IServiceCollection AddXStreamPagedPipelinePostBehavior<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TBehavior>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>
		where TBehavior : class, IStreamPagedPipelinePostBehavior<TRequest, TResponse>
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IStreamPagedPipelinePostBehavior<TRequest, TResponse>, TBehavior>());
		return services;
	}
}
