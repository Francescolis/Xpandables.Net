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
using System.Reflection;
using System.Rests;
using System.Security.Cryptography;
using System.Rests.RequestBuilders;
using System.Rests.ResponseBuilders;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Http.Resilience;

using Polly;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for configuring and registering services in an IServiceCollection.
/// </summary>
/// <remarks>This class contains static methods that extend the functionality of IServiceCollection, enabling
/// additional service registration patterns and configuration options commonly used in dependency injection
/// scenarios.</remarks>
public static class IRestsExtensions
{
	/// <summary>
	/// Registers stream and paged-stream deserializer services by scanning request result types from assemblies.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> to extend.</param>
	/// <param name="assemblies">Assemblies to scan for <see cref="IRestRequestStream"/> and <see cref="IRestRequestStreamPaged"/> implementations.</param>
	/// <returns>The updated service collection.</returns>
	[RequiresDynamicCode("Dynamic code generation is required for closed generic resolver registrations.")]
	[RequiresUnreferencedCode("Calls MakeGenericType for resolver registrations.")]
	public static IServiceCollection AddXRestStreamDeserializers(this IServiceCollection services, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(services);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];
		assembliesArray = assembliesArray is { Length: > 0 } ? assembliesArray : [Assembly.GetCallingAssembly()];

		services.TryAddSingleton<IRestStreamDeserializerFactory, RestStreamDeserializerFactory>();
		services.TryAddSingleton<IRestStreamPagedDeserializerFactory, RestStreamPagedDeserializerFactory>();
		services.TryAddSingleton<IRestStreamDeserializerProvider, RestStreamDeserializerProvider>();
		services.TryAddSingleton<IRestStreamPagedDeserializerProvider, RestStreamPagedDeserializerProvider>();

		services.TryAddTransient(typeof(IRestStreamDeserializer<>), typeof(DefaultRestStreamDeserializer<>));
		services.TryAddTransient(typeof(IRestStreamPagedDeserializer<>), typeof(DefaultRestStreamPagedDeserializer<>));

		var streamResultTypes = assembliesArray
			.SelectMany(assembly => assembly.GetTypes())
			.SelectMany(type => type.GetInterfaces())
			.Where(@interface => @interface.IsGenericType
				&& @interface.GetGenericTypeDefinition() == typeof(IRestRequestStream<>))
			.Select(@interface => @interface.GetGenericArguments()[0])
			.Distinct()
			.ToList();

		foreach (Type type in streamResultTypes)
		{
			Type resolverType = typeof(RestStreamDeserializerResolver<>).MakeGenericType(type);
			services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IRestStreamDeserializerResolver), resolverType));
		}

		var streamPagedResultTypes = assembliesArray
			.SelectMany(assembly => assembly.GetTypes())
			.SelectMany(type => type.GetInterfaces())
			.Where(@interface => @interface.IsGenericType
				&& @interface.GetGenericTypeDefinition() == typeof(IRestRequestStreamPaged<>))
			.Select(@interface => @interface.GetGenericArguments()[0])
			.Distinct()
			.ToList();

		foreach (Type type in streamPagedResultTypes)
		{
			Type resolverType = typeof(RestStreamPagedDeserializerResolver<>).MakeGenericType(type);
			services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IRestStreamPagedDeserializerResolver), resolverType));
		}

		return services;
	}

	/// <summary>
	/// Registers stream and paged-stream deserializer services for the calling assembly.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> to extend.</param>
	/// <returns>The updated service collection.</returns>
	[RequiresDynamicCode("Dynamic code generation is required for closed generic resolver registrations.")]
	[RequiresUnreferencedCode("Calls MakeGenericType for resolver registrations.")]
	public static IServiceCollection AddXRestStreamDeserializers(this IServiceCollection services) =>
		services.AddXRestStreamDeserializers([Assembly.GetCallingAssembly()]);

	/// <summary>
	/// Configures resilience policies (retry, circuit breaker, timeout) on the given <see cref="IHttpClientBuilder"/>.
	/// </summary>
	private static IHttpClientBuilder ConfigureResilience(IHttpClientBuilder builder)
	{
		builder.AddResilienceHandler("RestClientResilience", (resilienceBuilder, context) =>
		{
			RestClientOptions options = context.ServiceProvider
				.GetService<Options.IOptions<RestClientOptions>>()?.Value
				?? new RestClientOptions();

			// Add retry policy if configured
			if (options.Retry is not null)
			{
				RestRetryOptions retry = options.Retry;

				resilienceBuilder.AddRetry(new HttpRetryStrategyOptions
				{
					MaxRetryAttempts = retry.MaxRetryAttempts,
					Delay = retry.Delay,
					MaxDelay = retry.MaxDelay,

					// The pipeline's own UseJitter is a flag with a fixed spread, which cannot express
					// a configured magnitude. Applying jitter through the delay generator instead is
					// what makes JitterFactor mean something.
					UseJitter = false,
					DelayGenerator = retry.JitterFactor > 0
						? args => ValueTask.FromResult<TimeSpan?>(ApplyJitter(
							ComputeBaseDelay(retry, args.AttemptNumber),
							retry.JitterFactor,
							retry.MaxDelay))
						: null,

					BackoffType = retry.UseExponentialBackoff
						? DelayBackoffType.Exponential
						: DelayBackoffType.Constant,
					ShouldHandle = args =>
					{
						// Only methods the options allow — by default the idempotent ones. Retrying a POST
						// or a PATCH after a timeout or a 503 can apply it twice.
						if (args.Context.GetRequestMessage() is { } requestMessage
							&& !retry.RetryableMethods.Contains(requestMessage.Method.Method, StringComparer.OrdinalIgnoreCase))
						{
							return ValueTask.FromResult(false);
						}

						if (args.Outcome.Result is not null)
						{
							int statusCode = (int)args.Outcome.Result.StatusCode;
							bool shouldRetry = options.Retry.RetryableStatusCodes.Contains(statusCode);
							return ValueTask.FromResult(shouldRetry);
						}

						// Cancellation is a decision, not a transient fault. Treating every exception
						// as retryable meant a caller who cancelled had their request re-issued up to
						// MaxRetryAttempts times before the cancellation took effect.
						return ValueTask.FromResult(
							args.Outcome.Exception is not null and not OperationCanceledException);
					}
				});
			}

			// Add circuit breaker policy if configured
			if (options.CircuitBreaker is not null)
			{
				resilienceBuilder.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
				{
					FailureRatio = options.CircuitBreaker.FailureRatio,
					BreakDuration = options.CircuitBreaker.BreakDuration,
					SamplingDuration = options.CircuitBreaker.SamplingDuration,
					MinimumThroughput = options.CircuitBreaker.MinimumThroughput
				});
			}

			// Per-attempt timeout, deliberately shorter than the client's overall budget.
			//
			// Using options.Timeout here made the attempt timeout equal to the total budget, which
			// the RestClient also enforces with its own linked CancellationTokenSource. The first
			// attempt could therefore consume the entire budget and every configured retry was dead
			// on arrival. AttemptTimeout divides the budget across the attempts that may be made.
			resilienceBuilder.AddTimeout(options.AttemptTimeout);
		});

		return builder;
	}

	/// <summary>
	/// Computes the un-jittered delay for a retry attempt.
	/// </summary>
	private static TimeSpan ComputeBaseDelay(RestRetryOptions retry, int attemptNumber)
	{
		if (!retry.UseExponentialBackoff)
		{
			return retry.Delay;
		}

		// The exponent is clamped before use so a high attempt count cannot overflow to infinity.
		double factor = Math.Pow(2, Math.Min(attemptNumber, 20));

		return TimeSpan.FromMilliseconds(Math.Min(
			retry.Delay.TotalMilliseconds * factor,
			retry.MaxDelay.TotalMilliseconds));
	}

	/// <summary>
	/// Spreads a delay by ± <paramref name="jitterFactor"/>, clamped to <paramref name="maxDelay"/>.
	/// </summary>
	private static TimeSpan ApplyJitter(TimeSpan delay, double jitterFactor, TimeSpan maxDelay)
	{
		double factor = Math.Clamp(jitterFactor, 0d, 1d);
		double delayMs = delay.TotalMilliseconds;
		double spreadMs = delayMs * factor;

		if (spreadMs < 1)
		{
			return delay;
		}

		// Unbiased and allocation-free, unlike creating a generator per call and taking a modulus.
		double offsetMs = RandomNumberGenerator.GetInt32((int)Math.Min(spreadMs * 2, int.MaxValue)) - spreadMs;
		double jitteredMs = Math.Max(0, delayMs + offsetMs);

		return TimeSpan.FromMilliseconds(Math.Min(jitteredMs, maxDelay.TotalMilliseconds));
	}

	/// <summary>
	/// Adds a singleton implementation of the IRestAttributeProvider service to the service collection.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <typeparam name="TRestAttributeProvider">The type of the RestAttributeProvider to register. Must implement
	/// <see cref="IRestAttributeProvider"/>.</typeparam>
	/// <remarks>Call this method to register the RestAttributeProvider for dependency
	/// injection. This is typically used when configuring services in an application's startup code.</remarks>
	/// <returns>The IServiceCollection instance with the IRestAttributeProvider service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestAttributeProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestAttributeProvider>(this IServiceCollection services)
		where TRestAttributeProvider : class, IRestAttributeProvider
		=> services.AddSingleton<IRestAttributeProvider, TRestAttributeProvider>();

	/// <summary>
	/// Adds a singleton implementation of the IRestAttributeProvider service to the service collection.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Call this method to register the default RestAttributeProvider for dependency
	/// injection. This is typically used when configuring services in an application's startup code.</remarks>
	/// <returns>The IServiceCollection instance with the IRestAttributeProvider service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestAttributeProvider(this IServiceCollection services)
		=> services.AddXRestAttributeProvider<RestAttributeProvider>();

	/// <summary>
	/// Adds the default implementation of the RestRequestBuilder service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers RestRequestBuilder with a scoped lifetime. Call this method during
	/// application startup to enable REST request building functionality via dependency injection.</remarks>
	/// <returns>The IServiceCollection instance with the IRestRequestBuilder service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestRequestFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestRequestBuilder>(this IServiceCollection services)
		where TRestRequestBuilder : class, IRestRequestFactory
		=> services.AddSingleton<IRestRequestFactory, TRestRequestBuilder>();

	/// <summary>
	/// Adds the default implementation of the IRestRequestBuilder service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <see cref="RestRequestFactory"/> as a singleton constructed without capturing
	/// composers or interceptors: it resolves them for each request from the caller's services, so a
	/// scoped or transient interceptor is never shared between callers.</remarks>
	/// <returns>The IServiceCollection instance with the IRestRequestFactory service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestRequestFactory(this IServiceCollection services) =>
		services.AddSingleton<IRestRequestFactory>(static provider =>
			new RestRequestFactory(provider, provider.GetService<ILogger<RestRequestFactory>>()));

	/// <summary>
	/// Adds the default implementation of the RestResponseFactory service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers RestResponseFactory as a scoped service for the
	/// IRestResponseFactory interface. Call this method during application startup to enable response building
	/// functionality for REST APIs.</remarks>
	/// <returns>The IServiceCollection instance with the IRestResponseFactory service registered.</returns>
	public static IServiceCollection AddXRestResponseFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestResponseFactory>(this IServiceCollection services)
		where TRestResponseFactory : class, IRestResponseFactory
		=> services.AddSingleton<IRestResponseFactory, TRestResponseFactory>();

	/// <summary>
	/// Adds the default implementation of the IRestResponseFactory service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <see cref="RestResponseFactory"/> as a singleton constructed without capturing
	/// composers or interceptors: it resolves them for each response from the caller's services, so a
	/// scoped or transient interceptor is never shared between callers.</remarks>
	/// <returns>The IServiceCollection instance with the IRestResponseFactory service registered.</returns>
	public static IServiceCollection AddXRestResponseFactory(this IServiceCollection services) =>
		services.AddSingleton<IRestResponseFactory>(static provider =>
			new RestResponseFactory(provider, provider.GetService<ILogger<RestResponseFactory>>()));

	/// <summary>
	/// Configures REST client options including timeout, retry, circuit breaker, and logging settings.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <param name="configure">A delegate to configure the <see cref="RestClientOptions"/>.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the options configured.</returns>
	public static IServiceCollection ConfigureXRestClientOptions(this IServiceCollection services, Action<RestClientOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configure);
		return services.Configure(configure);
	}

	/// <summary>
	/// Adds a request interceptor to the REST client pipeline.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <typeparam name="TInterceptor">The type of the request interceptor to add.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the interceptor registered.</returns>
	public static IServiceCollection AddXRestRequestInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(this IServiceCollection services)
		where TInterceptor : class, IRestRequestInterceptor
		=> services.AddTransient<IRestRequestInterceptor, TInterceptor>();

	/// <summary>
	/// Sends the caller's UI culture as the <c>Accept-Language</c> header of every request that does not set
	/// one (<see cref="RestAcceptLanguageInterceptor"/>). The header is not sent otherwise.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the interceptor registered.</returns>
	public static IServiceCollection AddXRestAcceptLanguage(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddEnumerable(ServiceDescriptor.Transient<IRestRequestInterceptor, RestAcceptLanguageInterceptor>());
		return services;
	}

	/// <summary>
	/// Adds a response interceptor to the REST client pipeline.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <typeparam name="TInterceptor">The type of the response interceptor to add.</typeparam>
	/// <returns>The <see cref="IServiceCollection"/> instance with the interceptor registered.</returns>
	public static IServiceCollection AddXRestResponseInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(this IServiceCollection services)
		where TInterceptor : class, IRestResponseInterceptor
		=> services.AddTransient<IRestResponseInterceptor, TInterceptor>();

	/// <summary>
	/// Adds a typed REST client of the specified type to the dependency injection container and configures the
	/// underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers the specified REST client as the implementation for
	/// IRestClient, allowing it to be resolved from the service provider. Use this method to customize the HTTP
	/// client configuration for the REST client, such as setting default request headers or timeouts.</remarks>
	/// <typeparam name="TRestClient">The type of the REST client to register. Must implement the IRestClient interface and have a public
	/// constructor.</typeparam>
	/// <param name="configureClient">A delegate that configures the HttpClient instance for the REST client. Receives the service provider and
	/// the HttpClient to configure.</param>
	/// <returns>An IHttpClientBuilder that can be used to further configure the HTTP client and REST client registration.</returns>
	public static IHttpClientBuilder AddXRestClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClient : class, IRestClient =>
		services.AddHttpClient<IRestClient, TRestClient>(configureClient);

	/// <summary>
	/// Adds a named REST client of the specified type to the dependency injection container and configures the
	/// underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers the specified REST client as the implementation for
	/// <see cref="IRestClient"/> using a named <see cref="HttpClient"/> registration.
	/// Use this overload when multiple REST clients with different configurations are required.</remarks>
	/// <typeparam name="TRestClient">The type of the REST client to register. Must implement the <see cref="IRestClient"/> interface and have a public
	/// constructor.</typeparam>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the HttpClient instance for the REST client. Receives the service provider and
	/// the HttpClient to configure.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client and REST client registration.</returns>
	public static IHttpClientBuilder AddXRestClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClient : class, IRestClient =>
		services.AddHttpClient<IRestClient, TRestClient>(name, configureClient);

	/// <summary>
	/// Adds a typed REST client with a custom service type to the dependency injection container and configures the
	/// underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers <typeparamref name="TRestClient"/> as the implementation for
	/// <typeparamref name="TRestClientService"/>, enabling the consumer to resolve a custom service interface
	/// instead of <see cref="IRestClient"/>.</remarks>
	/// <typeparam name="TRestClientService">The service type to register the REST client as. Must implement <see cref="IRestClient"/>.</typeparam>
	/// <typeparam name="TRestClient">The implementation type of the REST client. Must implement <typeparamref name="TRestClientService"/> and have a
	/// public constructor.</typeparam>
	/// <param name="configureClient">A delegate that configures the HttpClient instance for the REST client. Receives the service provider and
	/// the HttpClient to configure.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client and REST client registration.</returns>
	public static IHttpClientBuilder AddXRestClient<
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClientService,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClientService : class, IRestClient
		where TRestClient : class, TRestClientService =>
		services.AddHttpClient<TRestClientService, TRestClient>(configureClient);

	/// <summary>
	/// Adds a named and typed REST client with a custom service type to the dependency injection container and
	/// configures the underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method combines named and typed <see cref="HttpClient"/> registration, allowing the consumer to
	/// resolve a custom service interface while associating the client with a logical name for configuration
	/// purposes.</remarks>
	/// <typeparam name="TRestClientService">The service type to register the REST client as. Must implement <see cref="IRestClient"/>.</typeparam>
	/// <typeparam name="TRestClient">The implementation type of the REST client. Must implement <typeparamref name="TRestClientService"/> and have a
	/// public constructor.</typeparam>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the HttpClient instance for the REST client. Receives the service provider and
	/// the HttpClient to configure.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client and REST client registration.</returns>
	public static IHttpClientBuilder AddXRestClient<
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClientService,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClientService : class, IRestClient
		where TRestClient : class, TRestClientService =>
		services.AddHttpClient<TRestClientService, TRestClient>(name, configureClient);

	/// <summary>
	/// Adds and configures an XRest HTTP client for dependency injection using the specified client configuration
	/// delegate.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers the XRest client and its required request and response builders
	/// in the service collection. Use this method to customize the HTTP client settings, such as default headers or
	/// timeouts, before making requests with the XRest client.</remarks>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance. The delegate receives the
	/// service provider and the <see cref="HttpClient"/> to configure. Cannot be null.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClient(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient) =>
		services
			.AddXRestRequestFactory()
			.AddXRestResponseFactory()
			.AddXRestClient<RestClient>(configureClient);

	/// <summary>
	/// Adds and configures a named XRest HTTP client for dependency injection using the specified client
	/// configuration delegate.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers the XRest client and its required request and response builders
	/// in the service collection using a named <see cref="HttpClient"/> registration.
	/// Use this overload when multiple REST clients with different configurations are required.</remarks>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance. The delegate receives the
	/// service provider and the <see cref="HttpClient"/> to configure. Cannot be null.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClient(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient) =>
		services
			.AddXRestRequestFactory()
			.AddXRestResponseFactory()
			.AddXRestClient<RestClient>(name, configureClient);

	/// <summary>
	/// Adds and configures an XRest HTTP client with resilience policies (retry and circuit breaker).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers the XRest client with resilience policies based on the configured <see cref="RestClientOptions"/>.
	/// The resilience policies include retry with exponential backoff and circuit breaker patterns.
	/// </remarks>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClientWithResilience(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient) =>
		ConfigureResilience(services.AddXRestClient(configureClient));

	/// <summary>
	/// Adds and configures a named XRest HTTP client with resilience policies (retry and circuit breaker).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers the XRest client with a named <see cref="HttpClient"/> and resilience policies
	/// based on the configured <see cref="RestClientOptions"/>.
	/// The resilience policies include retry with exponential backoff and circuit breaker patterns.
	/// </remarks>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClientWithResilience(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient) =>
		ConfigureResilience(services.AddXRestClient(name, configureClient));

	/// <summary>
	/// Adds and configures a typed XRest HTTP client with resilience policies (retry and circuit breaker).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers the XRest client with a custom service type and resilience policies
	/// based on the configured <see cref="RestClientOptions"/>.
	/// The resilience policies include retry with exponential backoff and circuit breaker patterns.
	/// The default request and response builders are registered automatically.
	/// </remarks>
	/// <typeparam name="TRestClientService">The service type to register the REST client as. Must implement <see cref="IRestClient"/>.</typeparam>
	/// <typeparam name="TRestClient">The implementation type of the REST client. Must implement <typeparamref name="TRestClientService"/> and have a
	/// public constructor.</typeparam>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClientWithResilience<
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClientService,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClientService : class, IRestClient
		where TRestClient : class, TRestClientService =>
		ConfigureResilience(
			services
				.AddXRestRequestFactory()
				.AddXRestResponseFactory()
				.AddXRestClient<TRestClientService, TRestClient>(configureClient));

	/// <summary>
	/// Adds and configures a named and typed XRest HTTP client with resilience policies (retry and circuit breaker).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers the XRest client with a named <see cref="HttpClient"/> and a custom service type,
	/// along with resilience policies based on the configured <see cref="RestClientOptions"/>.
	/// The resilience policies include retry with exponential backoff and circuit breaker patterns.
	/// The default request and response builders are registered automatically.
	/// </remarks>
	/// <typeparam name="TRestClientService">The service type to register the REST client as. Must implement <see cref="IRestClient"/>.</typeparam>
	/// <typeparam name="TRestClient">The implementation type of the REST client. Must implement <typeparamref name="TRestClientService"/> and have a
	/// public constructor.</typeparam>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClientWithResilience<
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClientService,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClientService : class, IRestClient
		where TRestClient : class, TRestClientService =>
		ConfigureResilience(
			services
				.AddXRestRequestFactory()
				.AddXRestResponseFactory()
				.AddXRestClient<TRestClientService, TRestClient>(name, configureClient));

	/// <summary>
	/// Registers the default set of REST request composer implementations with the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Call this method to add support for composing various types of REST requests, such as
	/// headers, cookies, authentication, and multipart content. This method is intended to be used during
	/// application startup as part of service registration.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the REST request composer services registered. This
	/// enables further configuration of the service collection.</returns>
	public static IServiceCollection AddXRestRequestComposers(this IServiceCollection services) =>
		services
			.AddTransient<IRestRequestComposer, RestPatchComposer>()
			.AddTransient<IRestRequestComposer, RestQueryStringComposer>()
			.AddTransient<IRestRequestComposer, RestCookieComposer>()
			.AddTransient<IRestRequestComposer, RestHeaderComposer>()
			.AddTransient<IRestRequestComposer, RestBasicAuthComposer>()
			.AddTransient<IRestRequestComposer, RestByteArrayComposer>()
			.AddTransient<IRestRequestComposer, RestFormUrlEncodedComposer>()
			.AddTransient<IRestRequestComposer, RestMultipartComposer>()
			.AddTransient<IRestRequestComposer, RestStreamComposer>()
			.AddTransient<IRestRequestComposer, RestPathStringComposer>()
			.AddTransient<IRestRequestComposer, RestStringComposer>();

	/// <summary>
	/// Registers the default REST response composer services required for XRest in the dependency injection
	/// container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Call this method during application startup to ensure that all necessary response
	/// composers are available for XRest operations. This method should typically be called once per
	/// application.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the XRest response composer services added. This enables
	/// further configuration via method chaining.</returns>
	public static IServiceCollection AddXRestResponseComposers(this IServiceCollection services) =>
		services
			.AddTransient<IRestResponseComposer, RestResponseFailureComposer>()
			.AddTransient<IRestResponseComposer, RestResponseContentComposer>()
			.AddTransient<IRestResponseComposer, RestResponseNoContentComposer>()
			.AddTransient<IRestResponseComposer, RestResponseResultComposer>()
			.AddTransient<IRestResponseComposer, RestResponseStreamComposer>()
			.AddTransient<IRestResponseComposer, RestResponseStreamPagedComposer>();
}
