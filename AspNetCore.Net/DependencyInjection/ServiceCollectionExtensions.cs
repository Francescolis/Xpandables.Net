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
using System.Composition;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for registering AspNetCore.Net services in an <see cref="IServiceCollection"/>.
/// </summary>
public static class ServiceCollectionExtensions
{
	/// <summary>
	/// Adds the configured <see cref="System.Text.Json.JsonSerializerOptions"/> to the service collection as a
	/// singleton service.
	/// </summary>
	/// <remarks>This method retrieves the <see cref="System.Text.Json.JsonSerializerOptions"/> from
	/// the application's <see cref="Microsoft.Extensions.Options.IOptions{JsonOptions}"/> and makes it available
	/// for dependency injection. Use this method to ensure consistent JSON serialization settings throughout the
	/// application. Configure options like specified in the example :
	/// <code>
	///		services.AddXJsonSerializerOptions(options =>
	///		{
	///			// AOT source-generated metadata
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, PrimitiveJsonContext.Default);
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, PaginationJsonContext.Default);
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, OptionalJsonContext.Default);
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, ElementCollectionContext.Default);
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, ElementEntryContext.Default);
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, PatchOperationJsonContext.Default);
	///			options.SerializerOptions.TypeInfoResolverChain.Insert(0, ResultJsonContext.Default);
	///			//...
	///			
	///			// Culture-aware converters
	///			options.SerializerOptions.Converters.Add(new DateOnlyJsonConverter());
	///			options.SerializerOptions.Converters.Add(new NullableDateOnlyJsonConverter());
	///			options.SerializerOptions.Converters.Add(new TimeOnlyJsonConverter());
	///			options.SerializerOptions.Converters.Add(new NullableTimeOnlyJsonConverter());
	///			// ...
	///		});
	/// </code>
	/// </remarks>
	/// <returns>The <see cref="IServiceCollection"/> with the <see cref="System.Text.Json.JsonSerializerOptions"/>
	/// registered as a singleton.</returns>
	public static IServiceCollection AddXJsonSerializerOptions(this IServiceCollection services, Action<AspNetCore.Http.Json.JsonOptions>? configureOptions = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		if (configureOptions is not null)
		{
			services.ConfigureHttpJsonOptions(configureOptions);
		}

		return services.AddSingleton(provider =>
		{
			JsonSerializerOptions options = provider.GetRequiredService<IOptions<AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
			return options;
		});
	}

	/// <summary>
	/// Registers all sealed classes implementing <see cref="IMinimalEndpointRoute"/> from the specified assemblies as
	/// transient services in the dependency injection container.
	/// </summary>
	/// <remarks>Each discovered sealed class implementing <see cref="IMinimalEndpointRoute"/> is registered
	/// as a transient service, and its <see cref="IMinimalEndpointRoute.AddServices(IServiceCollection)"/> is called on
	/// an instance created with its public parameterless constructor (a route without one registers routes only).
	/// Use the overload taking an <see cref="IConfiguration"/> to call
	/// <see cref="IMinimalEndpointRoute.AddServices(IServiceCollection, IConfiguration)"/> instead.</remarks>
	/// <param name="services">The <see cref="IServiceCollection"/> to which the endpoint route services will be added. Cannot be null.</param>
	/// <param name="assemblies">An array of assemblies to scan for sealed classes implementing <see cref="IMinimalEndpointRoute"/>. If not
	/// specified or empty, the calling assembly is used.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the endpoint route services registered.</returns>
	[RequiresUnreferencedCode("This method may be trimmed.")]
	public static IServiceCollection AddXMinimalEndpointRoutes(
		this IServiceCollection services,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		return RegisterMinimalEndpointRoutes(services, configuration: null, assembliesArray);
	}

	/// <summary>
	/// Registers the sealed classes implementing <see cref="IMinimalEndpointRoute"/> from the specified assemblies, and
	/// lets each one register its services with <paramref name="configuration"/>
	/// (<see cref="IMinimalEndpointRoute.AddServices(IServiceCollection, IConfiguration)"/>).
	/// </summary>
	/// <remarks>A route's services are registered from an instance created with its public parameterless
	/// constructor, before the container exists; a route without one registers routes only.</remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="configuration">The application configuration passed to each route.</param>
	/// <param name="assemblies">The assemblies to scan. If empty, the calling assembly is used.</param>
	/// <returns>The service collection for chaining.</returns>
	[RequiresUnreferencedCode("This method may be trimmed.")]
	public static IServiceCollection AddXMinimalEndpointRoutes(
		this IServiceCollection services,
		IConfiguration configuration,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configuration);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		return RegisterMinimalEndpointRoutes(services, configuration, assembliesArray);
	}

	[RequiresUnreferencedCode("This method may be trimmed.")]
	private static IServiceCollection RegisterMinimalEndpointRoutes(
		IServiceCollection services,
		IConfiguration? configuration,
		Assembly[] assemblies)
	{
		List<Type> endpointTypes = [.. assemblies
			.SelectMany(assembly => assembly.GetTypes())
			.Where(type => type is
			{
				IsInterface: false,
				IsGenericType: false,
				IsClass: true,
				IsSealed: true
			}
				&& typeof(IMinimalEndpointRoute).IsAssignableFrom(type))];

		foreach (Type endpointType in endpointTypes)
		{
			services.Add(new ServiceDescriptor(
				typeof(IMinimalEndpointRoute),
				endpointType,
				ServiceLifetime.Transient));

			// AddServices was part of the contract and never called: a route's own registrations were
			// missing, and its handlers failed on their first resolution.
			if (endpointType.GetConstructor(Type.EmptyTypes) is not null
				&& Activator.CreateInstance(endpointType) is IMinimalEndpointRoute route)
			{
				if (configuration is null)
				{
					route.AddServices(services);
				}
				else
				{
					route.AddServices(services, configuration);
				}
			}
		}

		return services;
	}

	/// <summary>
	/// Configures the application to use all registered minimal endpoint routes.
	/// </summary>
	/// <remarks>This method discovers all services implementing <see cref="IMinimalEndpointRoute"/>, calls their
	/// <see cref="IMinimalEndpointRoute.UseServices(WebApplication)"/> — never called before — then adds their routes to
	/// the application. Call this method during application startup to ensure all minimal endpoints are registered
	/// before the app runs.</remarks>
	/// <param name="application">The <see cref="WebApplication"/> instance to configure. Cannot be null.</param>
	/// <returns>The same <see cref="WebApplication"/> instance, enabling method chaining.</returns>
	public static WebApplication UseXMinimalEndpointRoutes(this WebApplication application)
	{
		ArgumentNullException.ThrowIfNull(application);

		// Resolved inside a scope. The routes are registered transient and may legitimately depend on
		// scoped services; resolving them from the root provider throws for those, and roots any
		// IDisposable route in the container for the application's lifetime.
		using IServiceScope scope = application.Services.CreateScope();

		IMinimalEndpointRoute[] endpointRoutes = [.. scope.ServiceProvider
			.GetServices<IMinimalEndpointRoute>()];

		// The pipeline a route configures comes before the endpoints it maps.
		foreach (IMinimalEndpointRoute route in endpointRoutes)
		{
			route.UseServices(application);
		}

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
	/// <remarks>Declares a 200 with no body. Pairing <c>typeof(void)</c> with a JSON content type made
	/// OpenAPI emit a JSON body schema for a response that has none; use the generic overload when the
	/// endpoint does return a payload.</remarks>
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
	/// Adds XService MEF exports to the application's request pipeline.
	/// </summary>
	/// <remarks>This method enables MEF-based composition for XService exports. It relies on reflection and runtime
	/// code generation, which may have implications for trimming and AOT scenarios.</remarks>
	/// <param name="application">The web application to configure. Cannot be null.</param>
	/// <returns>The configured <see cref="WebApplication"/> instance.</returns>
	[RequiresAssemblyFiles]
	[RequiresUnreferencedCode("UseXServiceExports uses MEF composition which relies on reflection.")]
	[RequiresDynamicCode("UseXServiceExports uses MEF composition which relies on runtime code generation.")]
	public static WebApplication UseXServiceExports(this WebApplication application)
	{
		ArgumentNullException.ThrowIfNull(application);
		return application.UseXServiceExports(_ => { });
	}

	/// <summary>
	/// Configures the application to use XService MEF exports asynchronously.
	/// </summary>
	/// <remarks>This method enables MEF-based composition for XService exports in the application. It requires
	/// support for reflection, dynamic code generation, and access to referenced assemblies at runtime. Use this method at
	/// application startup to ensure all MEF exports are available before handling requests.</remarks>
	/// <param name="application">The WebApplication instance to configure with XService MEF exports.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation. The default value is <see
	/// cref="CancellationToken.None"/>.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the configured WebApplication instance.</returns>
	[RequiresUnreferencedCode("UseXServiceExportsAsync uses MEF composition which relies on reflection.")]
	[RequiresAssemblyFiles()]
	[RequiresDynamicCode("UseXServiceExportsAsync uses MEF composition which relies on runtime code generation.")]
	public static Task<WebApplication> UseXServiceExportsAsync(
		this WebApplication application,
		CancellationToken cancellationToken = default) =>
		application.UseXServiceExportsAsync(_ => { }, cancellationToken);

	/// <summary>
	/// Configures and applies MEF-based service exports to the specified web application using the provided export
	/// options.
	/// </summary>
	/// <remarks>This method uses Managed Extensibility Framework (MEF) composition, which relies on reflection and
	/// runtime code generation. It is not compatible with trimming or ahead-of-time compilation scenarios. Use this method
	/// during application startup to register and compose exported services.</remarks>
	/// <param name="application">The web application to which the service exports will be applied. Cannot be null.</param>
	/// <param name="configureOptions">A delegate that configures the export options used for MEF composition. Cannot be null.</param>
	/// <returns>The same instance of <see cref="WebApplication"/> with the configured service exports applied.</returns>
	[RequiresAssemblyFiles()]
	[RequiresUnreferencedCode("UseXServiceExports uses MEF composition which relies on reflection.")]
	[RequiresDynamicCode("UseXServiceExports uses MEF composition which relies on runtime code generation.")]
	public static WebApplication UseXServiceExports(this WebApplication application, Action<ExportOptions> configureOptions)
	{
		ArgumentNullException.ThrowIfNull(application);
		ArgumentNullException.ThrowIfNull(configureOptions);

		ExportOptions options = new();
		configureOptions(options);

		ServiceExportExtensions.ApplyServiceExports<IUseServiceExport>(
			options, exports =>
			{
				// Ordered, like UseXServices. IUseService.Order documents an ordering contract that
				// neither entry point honoured.
				foreach (IUseServiceExport export in exports.OrderBy(static e => e.Order))
				{
					export.UseServices(application);
				}
			});

		return application;
	}

	/// <summary>
	/// Configures and applies XService MEF exports to the specified web application asynchronously.
	/// </summary>
	/// <remarks>This method uses Managed Extensibility Framework (MEF) composition, which relies on reflection and
	/// runtime code generation. It is not compatible with trimming or ahead-of-time compilation scenarios. All registered
	/// service exports implementing IUseServiceExport will be invoked to configure the application.</remarks>
	/// <param name="application">The web application to which XService exports will be applied. Cannot be null.</param>
	/// <param name="configureOptions">A delegate to configure export options before applying service exports. Cannot be null.</param>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation. Optional.</param>
	/// <returns>A task that represents the asynchronous operation. The task result contains the configured web application
	/// instance.</returns>
	[RequiresUnreferencedCode("UseXServiceExportsAsync uses MEF composition which relies on reflection.")]
	[RequiresAssemblyFiles()]
	[RequiresDynamicCode("UseXServiceExportsAsync uses MEF composition which relies on runtime code generation.")]
	public static async Task<WebApplication> UseXServiceExportsAsync(
		this WebApplication application,
		Action<ExportOptions> configureOptions,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(application);
		ArgumentNullException.ThrowIfNull(configureOptions);
		ExportOptions options = new();
		configureOptions(options);

		await ServiceExportExtensions.ApplyServiceExportsAsync<IUseServiceExport>(
			options, async exports =>
			{
				foreach (IUseServiceExport export in exports.OrderBy(static e => e.Order))
				{
					await export.UseServicesAsync(application, cancellationToken).ConfigureAwait(false);
				}
			}, cancellationToken).ConfigureAwait(false);

		return application;
	}

	/// <summary>
	/// Uses the specified assemblies to apply services to the web application.
	/// </summary>
	/// <param name="application">The <see cref="WebApplication"/> to configure.</param>
	/// <param name="assemblies">The assemblies to scan for services.</param>
	/// <returns>The web application with applied services.</returns>
	[RequiresUnreferencedCode("UseXServices scans assemblies via reflection which is not compatible with trimming.")]
	[RequiresDynamicCode("UseXServices uses Activator.CreateInstance which requires runtime code generation.")]
	public static WebApplication UseXServices(this WebApplication application, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(application);
		ArgumentNullException.ThrowIfNull(assemblies);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		List<Type> types = [.. assembliesArray
			.SelectMany(assembly => assembly.GetTypes())
			.Where(type =>
				type is
				{
					IsAbstract: false,
					IsInterface: false,
					IsGenericType: false
				}
				&& Array.Exists(type.GetInterfaces(),
					t => !t.IsGenericType
					&& t == typeof(IUseService)))];

		// Constructed through DI, ordered by Order, and given the async entry point a chance to run.
		// Previously: Activator.CreateInstance ignored the container entirely (so a type with any
		// constructor dependency silently produced null and was skipped), IUseService.Order was
		// declared and documented but never sorted on, and UseServicesAsync was never called.
		using IServiceScope scope = application.Services.CreateScope();

		List<IUseService> useServices = [];

		foreach (Type type in types)
		{
			if (ActivatorUtilities.CreateInstance(scope.ServiceProvider, type) is IUseService useService)
			{
				useServices.Add(useService);
			}
		}

		useServices.Sort(static (left, right) => left.Order.CompareTo(right.Order));

		foreach (IUseService useService in useServices)
		{
			useService.UseServices(application);
		}

		return application;
	}

	/// <summary>
	/// Registers <see cref="System.Handlers.DataUnitOfWorkBehavior{TRequest, TResponse}"/> for every request that
	/// implements <see cref="System.Data.IRequiresDataUnitOfWork"/>.
	/// </summary>
	/// <remarks>Calling it more than once registers the behavior once.</remarks>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXDataUnitOfWorkBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddEnumerable(ServiceDescriptor.Scoped(
			typeof(System.Handlers.IPipelineBehavior<,>), typeof(System.Handlers.DataUnitOfWorkBehavior<,>)));
		return services;
	}

	/// <summary>
	/// Registers <see cref="System.Handlers.ValidationBehavior{TRequest, TResponse}"/> for every request that
	/// implements <see cref="System.ComponentModel.DataAnnotations.IRequiresValidation"/>, with the composite validator it uses.
	/// </summary>
	/// <remarks>Calling it more than once registers the behavior once.</remarks>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXValidationBehavior(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCompositeValidator();
		services.TryAddEnumerable(ServiceDescriptor.Scoped(
			typeof(System.Handlers.IPipelineBehavior<,>), typeof(System.Handlers.ValidationBehavior<,>)));
		return services;
	}

	/// <summary>
	/// Registers <see cref="System.Handlers.HttpContextPrincipalAccessor"/> as the
	/// <see cref="System.Handlers.IPipelinePrincipalAccessor"/>, so the authorization behaviors check the user of
	/// the current HTTP request, and registers <see cref="IHttpContextAccessor"/>.
	/// </summary>
	/// <remarks>An accessor registered earlier is kept.</remarks>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXHttpContextPrincipalAccessor(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddHttpContextAccessor();
		services.TryAddSingleton<System.Handlers.IPipelinePrincipalAccessor, System.Handlers.HttpContextPrincipalAccessor>();
		return services;
	}

	/// <summary>
	/// Registers <see cref="System.Handlers.AuthorizationServicePolicyEvaluator"/> as the
	/// <see cref="System.Handlers.IPipelinePolicyEvaluator"/>, so the authorization behaviors evaluate
	/// <see cref="System.Handlers.IAuthorizedRequest.PolicyName"/> with the application's ASP.NET Core
	/// authorization policies.
	/// </summary>
	/// <remarks>Without an evaluator, a request that names a policy is refused. An evaluator registered
	/// earlier is kept.</remarks>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXAuthorizationPolicyEvaluator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped<System.Handlers.IPipelinePolicyEvaluator, System.Handlers.AuthorizationServicePolicyEvaluator>();
		return services;
	}

	/// <summary>
	/// Registers support for resolving <see cref="Lazy{T}"/> dependencies using the <see cref="LazyResolved{T}"/> implementation in the service
	/// collection.
	/// </summary>
	/// <remarks>Use this method to allow constructor injection of <see cref="Lazy{T}"/> in services registered with
	/// the dependency injection container. Each <see cref="Lazy{T}"/> will resolve its value from the container when first
	/// accessed.</remarks>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <returns>The IServiceCollection instance with <see cref="Lazy{T}"/> registration added. This enables <see cref="Lazy{T}"/> to be injected and
	/// resolved by the dependency injection container.</returns>
	public static IServiceCollection AddXLazyResolved(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddTransient(typeof(Lazy<>), typeof(LazyResolved<>));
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
		services.AddTransient<TEventContextMiddleware>();
		return services;
	}

	/// <summary>
	/// Adds the default XEvent context middleware to the application's service collection.
	/// </summary>
	/// <remarks>Call this method during application startup to ensure that event context information
	/// is available throughout the request pipeline. This is typically used to support distributed tracing or
	/// correlation scenarios.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the XEvent context middleware registered. This enables
	/// event context propagation for subsequent middleware and services.</returns>
	public static IServiceCollection AddXEventContextMiddleware(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXEventContextMiddleware<EventContextMiddleware>();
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

		// IServiceProviderIsService asks the container a question; GetService answers it by building
		// the middleware, which rooted an instance in the singleton container purely to check that a
		// registration existed.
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
	/// Adds Result MVC options configuration for Controller to the service collection.
	/// </summary>
	/// <remarks>Call this method during application startup to enable custom MVC options for
	/// XController. This method registers the necessary configuration as a singleton service.</remarks>
	/// <returns>The service collection with Controller MVC options configured. The same instance as the input is returned
	/// for chaining.</returns>
	public static IServiceCollection AddXControllerResultMvcOptions(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddSingleton<IConfigureOptions<MvcOptions>, ControllerResultMvcOptions>();

		return services;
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

		services.AddSingleton<ResultMiddleware>();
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
	/// AddXResultSupport() is called during service registration before invoking this method.</exception>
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
	/// Configures the builder to use the Result pattern API features.
	/// </summary>
	/// <returns>The builder instance configured with Result pattern API support.</returns>
	public static TBuilder WithXResultSupport<TBuilder>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder =>
		builder.AddEndpointFilter<TBuilder, ResultEndpointFilter>();

	/// <summary>
	/// Adds result pattern validation for endpoint results to the current builder.
	/// </summary>
	/// <remarks>This method configures the builder to use a minimal validation filter for endpoint
	/// results. Use this when only basic validation is required for endpoint responses. The returned builder can be
	/// further configured or used to build the endpoint.</remarks>
	/// <returns>The builder instance with minimal result pattern validation applied.</returns>
	public static TBuilder WithXValidationSupport<TBuilder>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder
	{
		ArgumentNullException.ThrowIfNull(builder);
		return builder.AddEndpointFilter(new ResultEndpointValidationFilter().InvokeAsync);
	}

	/// <summary>
	/// Adds the default X-Execution-Result header writer to the service collection for use in HTTP responses.
	/// </summary>
	/// <remarks>This method registers <see cref="ResultHeaderWriter"/> as the implementation
	/// for writing X-Execution-Result headers. Call this method during application startup to enable automatic
	/// inclusion of execution result information in HTTP response headers.</remarks>
	/// <returns>The updated <see cref="IServiceCollection"/> instance with the X-Execution-Result header writer registered.</returns>
	public static IServiceCollection AddXResultHeaderWriter(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		// The default never replaces a writer the application registered, whatever the call order.
		services.TryAddScoped<IResultHeaderWriter, ResultHeaderWriter>();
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

		// Defaults only: a validator, provider, factory or header writer the application registered, before or
		// after, is kept. They used to be replaced.
		services.TryAddScoped<IResultEndpointValidator, ResultEndpointValidator>();
		services.TryAddScoped<System.ComponentModel.DataAnnotations.IValidatorProvider, System.ComponentModel.DataAnnotations.ValidatorProvider>();
		services.TryAddScoped<System.ComponentModel.DataAnnotations.IValidatorFactory, System.ComponentModel.DataAnnotations.ValidatorFactory>();
		return services.AddXResultHeaderWriter();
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
