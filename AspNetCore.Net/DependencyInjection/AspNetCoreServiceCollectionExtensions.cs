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
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for registering AspNetCore.Net services in an <see cref="IServiceCollection"/>.
/// </summary>
public static class AspNetCoreServiceCollectionExtensions
{
	/// <summary>
	/// Configures the HTTP JSON options with the source-generated metadata of the library's own contracts
	/// (<see cref="System.Collections.ElementCollectionContext"/>, <see cref="System.Collections.ElementEntryContext"/>),
	/// then <paramref name="configureOptions"/>, and registers those
	/// options as <see cref="JsonSerializerOptions"/> and as an <see cref="IJsonSerializerContext"/>.
	/// </summary>
	/// <remarks>Native AOT has no reflection-based JSON: add your own source-generated context for your payload types,
	/// <c>services.AddXJsonSerializerOptions(o =&gt; o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default))</c>.
	/// System.Text.Json reads <see cref="DateOnly"/> and <see cref="TimeOnly"/> natively.</remarks>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <param name="configureOptions">Configures the HTTP JSON options after the library's metadata is added.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXJsonSerializerOptions(this IServiceCollection services, Action<AspNetCore.Http.Json.JsonOptions>? configureOptions = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.ConfigureHttpJsonOptions(static options =>
		{
			IList<IJsonTypeInfoResolver> chain = options.SerializerOptions.TypeInfoResolverChain;
			foreach (IJsonTypeInfoResolver resolver in (IJsonTypeInfoResolver[])[
				System.Collections.ElementCollectionContext.Default,
				System.Collections.ElementEntryContext.Default])
			{
				if (!chain.Contains(resolver))
				{
					chain.Add(resolver);
				}
			}
		});

		if (configureOptions is not null)
		{
			services.ConfigureHttpJsonOptions(configureOptions);
		}

		services.TryAddSingleton(static provider =>
			provider.GetRequiredService<IOptions<AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions);
		services.TryAddSingleton<IJsonSerializerContext>(static provider =>
			new DefaultJsonSerializerContext(provider.GetRequiredService<JsonSerializerOptions>()));
		return services;
	}

	/// <summary>
	/// Configures the application to use all registered minimal endpoint routes.
	/// </summary>
	/// <remarks>Maps the routes of every <see cref="IMinimalEndpointRoute"/> registered in the container, which the
	/// generated <c>AddXMinimalEndpointRoutesGenerated()</c> (Xpandables.Generators) does for the routes of the application
	/// and of the Xpandables libraries it references. Call it during startup, before the app runs.
	/// The routes are resolved in a scope that is disposed once they are mapped: a route takes singletons in its
	/// constructor, and a handler receives its scoped services as parameters, per request — never a scoped service
	/// captured from the route.</remarks>
	/// <param name="application">The <see cref="WebApplication"/> instance to configure. Cannot be null.</param>
	/// <returns>The same <see cref="WebApplication"/> instance, enabling method chaining.</returns>
	public static WebApplication UseXMinimalEndpointRoutes(this WebApplication application)
	{
		ArgumentNullException.ThrowIfNull(application);

		// Resolved inside a scope. The routes are registered transient and may legitimately depend on
		// scoped services; resolving them from the root provider throws for those, and roots any
		// IDisposable route in the container for the application's lifetime.
		using IServiceScope scope = application.Services.CreateScope();

		IEnumerable<IMinimalEndpointRoute> endpointRoutes = scope.ServiceProvider
			.GetServices<IMinimalEndpointRoute>();

		foreach (IMinimalEndpointRoute route in endpointRoutes)
		{
			route.AddRoutes(application);
		}

		return application;
	}

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the 
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <typeparam name="TRequest">The type of the request.</typeparam>
	/// <returns>The route builder.</returns>
	public static RouteHandlerBuilder Accepts<TRequest>(
		this RouteHandlerBuilder builder)
		where TRequest : notnull =>
		builder.Accepts<TRequest>("application/json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	/// <remarks>Declares a 200 with no body and no content type, so OpenAPI emits no body schema for it; use the
	/// generic overload when the endpoint does return a payload.</remarks>
	public static TBuilder Produces200OK<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.WithMetadata(
			new ProducesResponseTypeMetadata(
				StatusCodes.Status200OK,
				typeof(void)));

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <typeparam name="TResponse">The type of the response.</typeparam>
	/// <returns>The route builder.</returns>
	public static RouteHandlerBuilder Produces200OK<TResponse>(
		this RouteHandlerBuilder builder)
		where TResponse : notnull =>
		builder.Produces<TResponse>(
			StatusCodes.Status200OK,
			"application/json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <typeparam name="TResponse">The type of the response.</typeparam>
	/// <returns>The route builder.</returns>
	public static RouteHandlerBuilder Produces201Created<TResponse>(
		this RouteHandlerBuilder builder)
		where TResponse : notnull =>
		builder.Produces<TResponse>(
			StatusCodes.Status201Created,
			"application/json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	public static TBuilder Produces400BadRequest<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.ProducesValidationProblem(
			StatusCodes.Status400BadRequest,
			"application/problem+json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	public static TBuilder Produces404NotFound<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.ProducesProblem(
			StatusCodes.Status404NotFound,
			"application/problem+json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	public static TBuilder Produces409Conflict<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.ProducesProblem(
			StatusCodes.Status409Conflict,
			"application/problem+json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	public static TBuilder Produces405MethodNotAllowed<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.ProducesProblem(
			StatusCodes.Status405MethodNotAllowed,
			"application/problem+json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	public static TBuilder Produces401Unauthorized<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.ProducesProblem(
			StatusCodes.Status401Unauthorized,
			"application/problem+json");

	/// <summary>
	/// Adds <see cref="Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata"/>
	/// to the <see cref="Endpoint.Metadata"/> for all endpoints produced by the
	/// route builder.
	/// </summary>
	/// <typeparam name="TBuilder">The type of the route builder.</typeparam>
	/// <param name="builder">The route builder.</param>
	/// <returns>The route builder.</returns>
	public static TBuilder Produces500InternalServerError<TBuilder>(
		this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.ProducesProblem(
			StatusCodes.Status500InternalServerError,
			"application/problem+json");

	/// <summary>
	/// Registers support for resolving <see cref="Lazy{T}"/> dependencies using the <see cref="LazyResolved{T}"/> implementation in the service
	/// collection.
	/// </summary>
	/// <remarks>Use this method to allow constructor injection of <see cref="Lazy{T}"/> in services registered with
	/// the dependency injection container. <see cref="LazyResolved{T}"/> takes its value from the container on the first
	/// read of <see cref="Lazy{T}.Value"/>. The registration is open-generic (transient), closed by the container at
	/// run time: under Native AOT it works for reference types only.</remarks>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <returns>The IServiceCollection instance with <see cref="Lazy{T}"/> registration added. This enables <see cref="Lazy{T}"/> to be injected and
	/// resolved by the dependency injection container.</returns>
	public static IServiceCollection AddXLazyResolved(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddTransient(typeof(Lazy<>), typeof(LazyResolved<>));
		return services;
	}

	/// <summary>
	/// Adds the specified event context middleware type to the service collection for dependency injection.
	/// </summary>
	/// <typeparam name="TEventContextMiddleware">The type of the event context middleware to register. Must be a reference type with a public constructor.</typeparam>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	public static IServiceCollection AddXEventContextMiddleware<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEventContextMiddleware>(this IServiceCollection services)
		where TEventContextMiddleware : class, IMiddleware
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddTransient<TEventContextMiddleware>();
		return services;
	}

	/// <summary>
	/// Adds the default XEvent context middleware to the application's service collection.
	/// </summary>
	/// <remarks>Call this method during application startup to ensure that event context information
	/// is available throughout the request pipeline. This is typically used to support distributed tracing or
	/// correlation scenarios. <see cref="EventContextMiddleware"/> is registered once, as a singleton: its dependencies
	/// are singletons and it keeps no request state. The <see cref="ICorrelationContextAccessor"/> it reads must be a
	/// singleton too, as <c>AddXEventContextAccessor()</c> registers it: a scoped one would be captured by the
	/// middleware.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the XEvent context middleware registered. This enables
	/// event context propagation for subsequent middleware and services.</returns>
	public static IServiceCollection AddXEventContextMiddleware(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// Its dependencies are singletons and it keeps no request state: one for the application, not one per request.
		services.TryAddSingleton<EventContextMiddleware>();
		return services;
	}

	/// <summary>
	/// Adds the specified event context middleware to the application's request pipeline.
	/// </summary>
	/// <remarks>Use this method to register custom middleware that provides event context handling
	/// for incoming HTTP requests. The middleware type must be registered in the application's dependency injection
	/// container.</remarks>
	/// <typeparam name="TEventContextMiddleware">The middleware type to add to the pipeline. Must implement the IMiddleware interface and have public
	/// constructors and methods.</typeparam>
	/// <returns>The current WebApplication instance for method chaining.</returns>
	public static WebApplication UseXEventContextMiddleware<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicConstructors)] TEventContextMiddleware>(this WebApplication app)
		where TEventContextMiddleware : class, IMiddleware
	{
		ArgumentNullException.ThrowIfNull(app);

		// IServiceProviderIsService checks the registration without building the middleware; GetService would
		// build one and root it in the singleton container purely to check that a registration exists.
		if (!app.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(TEventContextMiddleware)))
		{
			throw new InvalidOperationException(
					$"{typeof(TEventContextMiddleware).Name} is not registered. " +
					$"Please ensure AddXEventContextMiddleware<{typeof(TEventContextMiddleware).Name}>() is called during service registration.");
		}

		app.UseMiddleware<TEventContextMiddleware>();
		return app;
	}

	/// <summary>
	/// Adds the Event context middleware to the application's request pipeline.
	/// </summary>
	/// <remarks>Call this method during application startup to ensure that event context information
	/// is available throughout the request pipeline. This is typically used to support distributed tracing or
	/// correlation scenarios.</remarks>
	/// <returns>The <see cref="WebApplication"/> instance with the Event context middleware configured. This enables
	/// event context propagation for subsequent middleware and services.</returns>
	public static WebApplication UseXEventContextMiddleware(this WebApplication app)
	{
		ArgumentNullException.ThrowIfNull(app);
		return app.UseXEventContextMiddleware<EventContextMiddleware>();
	}

	/// <summary>
	/// Adds the Result middleware to the application's service collection for dependency injection.
	/// </summary>
	/// <remarks>Registers ResultMiddleware as a singleton service. This method should be called during
	/// application startup to ensure the middleware is available for request processing.</remarks>
	/// <param name="services">The service collection to which the Result middleware will be added. Cannot be null.</param>
	/// <returns>The same IServiceCollection instance, enabling method chaining.</returns>
	public static IServiceCollection AddXResultMiddleware(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddSingleton<ResultMiddleware>();
		return services;
	}

	/// <summary>
	/// Adds the Result middleware to the application's request pipeline. This enables standardized result handling
	/// for HTTP responses.
	/// </summary>
	/// <remarks>This method should be called after all required services have been registered,
	/// typically in the application's startup configuration. The Result middleware provides consistent formatting
	/// and handling of API results across the application.</remarks>
	/// <returns>The <see cref="IApplicationBuilder"/> instance with the Result middleware configured. This allows for
	/// further chaining of middleware registrations.</returns>
	/// <exception cref="InvalidOperationException">Thrown if the Result middleware has not been registered in the application's services. Ensure that
	/// AddXResultMiddleware() is called during service registration before invoking this method.</exception>
	public static IApplicationBuilder UseXResultMiddleware(this IApplicationBuilder builder)
	{
		ArgumentNullException.ThrowIfNull(builder);

		// See UseXEventContextMiddleware: a registration probe should not construct the service.
		if (!builder.ApplicationServices.GetRequiredService<IServiceProviderIsService>().IsService(typeof(ResultMiddleware)))
		{
			throw new InvalidOperationException(
					"ResultMiddleware is not registered. " +
					"Please ensure AddXResultMiddleware() is called during service registration.");
		}

		builder.UseMiddleware<ResultMiddleware>();
		return builder;
	}

	/// <summary>
	/// Configures the builder to use the Result pattern API features: the result filter, and response metadata that
	/// describes the result's value rather than the result (OpenAPI).
	/// </summary>
	/// <returns>The builder instance configured with Result pattern API support.</returns>
	public static TBuilder WithXResultSupport<TBuilder>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder
	{
		ArgumentNullException.ThrowIfNull(builder);

		builder.AddEndpointFilter<TBuilder, ResultEndpointFilter>();
		builder.Finally(ResultResponseMetadata.Unwrap);
		return builder;
	}

	/// <summary>
	/// Adds argument validation to the endpoints of the current builder.
	/// </summary>
	/// <remarks>Adds <see cref="ResultEndpointValidationFilter"/>, which validates every <c>IRequiresValidation</c>
	/// argument with the registered <see cref="IResultEndpointValidator"/> (<c>AddXResultEndpointValidator()</c>) before
	/// the handler runs; a failure is written as problem details and the handler does not run.</remarks>
	/// <returns>The builder instance with minimal result pattern validation applied.</returns>
	public static TBuilder WithXValidationSupport<TBuilder>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder
	{
		ArgumentNullException.ThrowIfNull(builder);
		return builder.AddEndpointFilter(new ResultEndpointValidationFilter().InvokeAsync);
	}

	/// <summary>
	/// Reads the <c>Idempotency-Key</c> header into the <see cref="System.Handlers.IIdempotentRequest"/> arguments of
	/// the endpoints of the current builder.
	/// </summary>
	/// <remarks>Adds <see cref="IdempotencyKeyEndpointFilter"/>: a request type with a settable key gets the header's
	/// value; a missing or invalid header is 400 and the endpoint does not run. Call it before
	/// <see cref="WithXValidationSupport{TBuilder}(TBuilder)"/>: endpoint filters run in the order they are added
	/// (outermost first), so the validation sees the request with its key.</remarks>
	/// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
	/// <param name="builder">The builder.</param>
	/// <returns>The builder.</returns>
	public static TBuilder WithXIdempotencySupport<TBuilder>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder
	{
		ArgumentNullException.ThrowIfNull(builder);
		return builder.AddEndpointFilter(new IdempotencyKeyEndpointFilter().InvokeAsync);
	}

	/// <summary>
	/// Adds the default result header writer to the service collection for use in HTTP responses.
	/// </summary>
	/// <remarks>This method registers <see cref="ResultHeaderWriter"/> (a singleton: it is stateless) as the implementation of
	/// <see cref="IResultHeaderWriter"/>, which writes a result's status, location and headers, unless an
	/// implementation is already registered.</remarks>
	/// <returns>The updated <see cref="IServiceCollection"/> instance with the result header writer registered.</returns>
	public static IServiceCollection AddXResultHeaderWriter(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// The default never replaces a writer the application registered, whatever the call order. It is stateless: one
		// for the application.
		services.TryAddSingleton<IResultHeaderWriter, ResultHeaderWriter>();
		return services;
	}

	/// <summary>
	/// Registers a scoped implementation of <see cref="IResultHeaderWriter"/> using the specified type in
	/// the service collection.
	/// </summary>
	/// <remarks>Use this method to configure dependency injection for custom execution result header
	/// writers. Each request will receive a new instance of <typeparamref
	/// name="TResultHeaderWriter"/>.</remarks>
	/// <typeparam name="TResultHeaderWriter">The type that implements <see cref="IResultHeaderWriter"/> and will be registered as a scoped
	/// service. Must have a public constructor.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the registration applied.</returns>
	public static IServiceCollection AddXResultHeaderWriter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TResultHeaderWriter>(this IServiceCollection services)
		where TResultHeaderWriter : class, IResultHeaderWriter
	{
		ArgumentNullException.ThrowIfNull(services);
		services.Replace(ServiceDescriptor.Scoped<IResultHeaderWriter, TResultHeaderWriter>());
		return services;
	}

	/// <summary>
	/// Adds and configures a custom implementation of the problem details service for use with Result in the
	/// application's dependency injection container.
	/// </summary>
	/// <remarks>This method replaces the default <see cref="IProblemDetailsService"/> with a custom
	/// implementation that integrates with Result. Call this method during application startup to ensure that
	/// problem details responses are handled consistently with Result conventions.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the problem details services configured. This enables
	/// method chaining.</returns>
	public static IServiceCollection AddXResultProblemDetails(this IServiceCollection services)
	{
		return services
			.AddProblemDetails()
			.Replace(new ServiceDescriptor(
				typeof(IProblemDetailsService),
				typeof(ResultProblemDetailsService),
				ServiceLifetime.Singleton));
	}

	/// <summary>
	/// Adds the default endpoint validator for minimal result endpoints to the service collection.
	/// </summary>
	/// <remarks>Call this method during application startup to enable validation of minimal result
	/// endpoints. This method registers the <see cref="ResultEndpointValidator"/> as the implementation for
	/// endpoint validation.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the minimal result endpoint validator registered.</returns>
	public static IServiceCollection AddXResultEndpointValidator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// Defaults only: a validator, provider or header writer registered before or after is kept.
		services.TryAddScoped<IResultEndpointValidator, ResultEndpointValidator>();
		return services.AddXValidatorProvider().AddXResultHeaderWriter();
	}

	/// <summary>Registers <see cref="System.Handlers.HttpContextPrincipalAccessor"/> as the pipeline's principal
	/// accessor (the authorization behaviors read <c>HttpContext.User</c>), unless one is registered.</summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXHttpContextPrincipalAccessor(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddHttpContextAccessor();
		services.TryAddSingleton<System.Handlers.IPipelinePrincipalAccessor, System.Handlers.HttpContextPrincipalAccessor>();
		return services;
	}

	/// <summary>Registers <see cref="System.Handlers.AuthorizationServicePolicyEvaluator"/> (ASP.NET Core authorization
	/// policies) as the pipeline's policy evaluator, unless one is registered.</summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXAuthorizationPolicyEvaluator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddAuthorizationCore();
		services.TryAddScoped<System.Handlers.IPipelinePolicyEvaluator, System.Handlers.AuthorizationServicePolicyEvaluator>();
		return services;
	}

	/// <summary>
	/// Registers a scoped implementation of <see cref="IResultEndpointValidator"/> using the specified
	/// validator type.
	/// </summary>
	/// <remarks>Use this method to add a custom minimal result endpoint validator to the dependency
	/// injection container. The validator will be resolved with scoped lifetime for each request.</remarks>
	/// <typeparam name="TResultEndpointValidator">The type of the minimal result endpoint validator to register. Must be a class that implements <see
	/// cref="IResultEndpointValidator"/> and have a public constructor.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the validator registration added. This enables chaining
	/// additional service registrations.</returns>
	public static IServiceCollection AddXResultEndpointValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TResultEndpointValidator>(this IServiceCollection services)
		where TResultEndpointValidator : class, IResultEndpointValidator
		=> services.Replace(ServiceDescriptor.Scoped<IResultEndpointValidator, TResultEndpointValidator>());
}
