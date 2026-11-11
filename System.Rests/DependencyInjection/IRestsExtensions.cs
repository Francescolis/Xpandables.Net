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
using System.Rests;
using System.Security.Cryptography;
using System.Rests.RequestBuilders;
using System.Rests.ResponseBuilders;

using Microsoft.Extensions.DependencyInjection.Extensions;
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
	private static readonly Lock s_strategyValidation = new();

	// The client of a name, keyed by it only, built with the HttpClient and the options of that name: the named HttpClient has no typed client.
	private static IHttpClientBuilder AddNamedClient<TRestClientService, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(IHttpClientBuilder builder)
		where TRestClientService : class, IRestClient
		where TRestClient : class, TRestClientService
	{
		string name = builder.Name;
		ObjectFactory<TRestClient> factory;
		bool takesOptions;
		try
		{
			factory = ActivatorUtilities.CreateFactory<TRestClient>([typeof(HttpClient), typeof(Options.IOptions<RestClientOptions>)]);
			takesOptions = true;
		}
		catch (InvalidOperationException)
		{
			// No constructor takes the options: the client is given its HttpClient only.
			factory = ActivatorUtilities.CreateFactory<TRestClient>([typeof(HttpClient)]);
			takesOptions = false;
		}

		builder.Services.RemoveAllKeyed<TRestClientService>(name);
		builder.Services.AddKeyedTransient<TRestClientService>(name, (provider, _) =>
		{
			HttpClient httpClient = provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);
			return takesOptions
				? factory(provider, [httpClient, Options.Options.Create(provider.GetRequiredService<Options.IOptionsMonitor<RestClientOptions>>().Get(name))])
				: factory(provider, [httpClient]);
		});
		return builder;
	}

	// Every REST client sends the caller's correlation context (RestCorrelationHandler), read from the registered
	// accessor or, without one, from the ambient scope. Added first, it is outside the resilience handler and the token
	// handler: the headers are set once on the request, which every attempt re-sends. Once per client name: registering
	// the same name again would stack a second handler.
	private static IHttpClientBuilder WithCorrelation(IHttpClientBuilder builder)
	{
		if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(RestCorrelationRegistered)
			&& Equals(descriptor.ServiceKey, builder.Name)))
		{
			return builder;
		}

		builder.Services.AddKeyedSingleton(builder.Name, new RestCorrelationRegistered());
		return builder.AddHttpMessageHandler(provider => new RestCorrelationHandler(
			provider.GetService<ICorrelationContextAccessor>() ?? new AsyncLocalCorrelationContextAccessor()));
	}

	// Marks the clients that have the correlation handler.
	private sealed class RestCorrelationRegistered;

	// Marks the clients that have the resilience handler: a second call would nest a pipeline in the first.
	private sealed class RestResilienceRegistered;

	// Configures resilience policies (retry, circuit breaker, timeout) on the given builder.
	private static IHttpClientBuilder ConfigureResilience(IHttpClientBuilder builder, bool named = false)
	{
		if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(RestResilienceRegistered) && Equals(descriptor.ServiceKey, builder.Name)))
		{
			return builder;
		}

		builder.Services.AddKeyedSingleton(builder.Name, new RestResilienceRegistered());
		string name = builder.Name;
		builder.AddResilienceHandler("RestClientResilience", (resilienceBuilder, context) =>
		{
			// A named client reads the options of its name; the others the options every client shares.
			RestClientOptions options = named
				? context.ServiceProvider.GetRequiredService<Options.IOptionsMonitor<RestClientOptions>>().Get(name)
				: RestClientOptions.From(context.ServiceProvider.GetService<Options.IOptions<RestClientOptions>>());

			TimeProvider clock = context.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;

			// Polly validates the options of each strategy as it is added, with DataAnnotations. RangeAttribute converts
			// its TimeSpan bounds on first use, and that conversion is not thread-safe: two pipelines built at once can
			// fail with an InvalidCastException. The strategies are added one pipeline at a time; a pipeline is built
			// once per client, so the lock is not contended afterwards.
			lock (s_strategyValidation)
			{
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
						// a configured magnitude. Jitter is applied through the delay generator so that
						// JitterFactor sets its magnitude.
						UseJitter = false,
						// Always assigned, because it replaces the generator HttpRetryStrategyOptions installs for
						// ShouldRetryAfterHeader: it honours the server's Retry-After itself (capped at MaxDelay). Jitter
						// applies to the computed back-off only, never to a delay the server asked for.
						DelayGenerator = args => ValueTask.FromResult(
							RequestedDelay(args.Outcome.Result, clock) is { } requested
								? requested > retry.MaxDelay ? retry.MaxDelay : requested
								: retry.JitterFactor > 0
									? ApplyJitter(ComputeBaseDelay(retry, args.AttemptNumber), retry.JitterFactor, retry.MaxDelay)
									: (TimeSpan?)null),

						BackoffType = retry.UseExponentialBackoff
							? DelayBackoffType.Exponential
							: DelayBackoffType.Constant,
						ShouldHandle = args =>
						{
							// Only methods the options allow — by default the idempotent ones — or a request carrying
							// the idempotency key, and only a body that can be sent again. Retrying a POST or a PATCH
							// without a key after a timeout or a 503 can apply it twice; a stream read once fails every
							// later attempt.
							HttpRequestMessage? requestMessage = args.Context.GetRequestMessage();
							if (requestMessage is not null
								&& !IsRetried(requestMessage, retry))
							{
								return ValueTask.FromResult(false);
							}

							if (args.Outcome.Result is { } response)
							{
								// A server asking to wait past the client's budget is answered at once: its 429 or 503,
								// with the Retry-After, is returned rather than a 408 after waiting in vain.
								return ValueTask.FromResult(
									retry.RetryableStatusCodes.Contains((int)response.StatusCode)
									&& !(RequestedDelay(response, clock) is { } wait
										&& requestMessage is not null
										&& requestMessage.Options.TryGetValue(RestMessageOptions.Deadline, out DateTimeOffset deadline)
										&& clock.GetUtcNow() + wait > deadline));
							}

							// Cancellation is a decision, not a transient fault, and an open circuit is left alone
							// until it closes: neither is re-issued.
							return ValueTask.FromResult(
								args.Outcome.Exception is not null
									and not OperationCanceledException
									and not Polly.CircuitBreaker.BrokenCircuitException);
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

				// Per-attempt timeout, shorter than the client's overall budget, which the RestClient enforces with its
				// own linked CancellationTokenSource (options.Timeout). The derived value (AttemptTimeout) shares that
				// budget between the attempts a retry may make, so it applies only to a request that will be retried
				// (IsRetried: its body can be sent again, and its method is idempotent or it carries the idempotency
				// key). Any other request has one attempt, which keeps the whole budget unless PerAttemptTimeout sets
				// one. Without a retry and without a PerAttemptTimeout no timeout strategy is added: a second timer for
				// the client's own limit would limit nothing.
				TimeSpan? explicitAttempt = options.PerAttemptTimeout is { } perAttempt && perAttempt > TimeSpan.Zero ? perAttempt : null;
				if (options.Retry is not null || explicitAttempt is not null)
				{
					RestRetryOptions? retryOptions = options.Retry;
					TimeSpan attemptTimeout = options.AttemptTimeout;
					resilienceBuilder.AddTimeout(new HttpTimeoutStrategyOptions
					{
						TimeoutGenerator = args =>
						{
							bool retried = retryOptions is not null
								&& args.Context.GetRequestMessage() is { } message
								&& IsRetried(message, retryOptions);

							// InfiniteTimeSpan: Polly applies no timeout to this execution.
							return ValueTask.FromResult(retried ? attemptTimeout : explicitAttempt ?? System.Threading.Timeout.InfiniteTimeSpan);
						}
					});
				}
			}
		});

		return builder;
	}

	/// <summary>Whether the retry policy may send <paramref name="message"/> again: its body can be sent again, and its
	/// method is one of <see cref="RestRetryOptions.RetryableMethods"/> or it carries the configured idempotency
	/// key.</summary>
	private static bool IsRetried(HttpRequestMessage message, RestRetryOptions retry) =>
		RestReplay.IsReplayable(message)
		&& (retry.RetryableMethods.Contains(message.Method.Method, StringComparer.OrdinalIgnoreCase)
			|| (retry.IdempotencyKeyHeader is { Length: > 0 } header && message.Headers.NonValidated.Contains(header)));

	/// <summary>The delay the server asked for with Retry-After (a delta, or a date from now), never negative; null
	/// when it asked for none.</summary>
	private static TimeSpan? RequestedDelay(HttpResponseMessage? response, TimeProvider clock) =>
		response?.Headers.RetryAfter switch
		{
			{ Delta: { } delta } => TimeSpan.FromTicks(Math.Max(0, delta.Ticks)),
			{ Date: { } date } => TimeSpan.FromTicks(Math.Max(0, (date - clock.GetUtcNow()).Ticks)),
			_ => null
		};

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
	/// <remarks>Registers <typeparamref name="TRestAttributeProvider"/> whatever the order of the calls: the
	/// parameterless defaults only add themselves when nothing is registered.</remarks>
	/// <returns>The IServiceCollection instance with the IRestAttributeProvider service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestAttributeProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestAttributeProvider>(this IServiceCollection services)
		where TRestAttributeProvider : class, IRestAttributeProvider
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<IRestAttributeProvider>();
		return services.AddSingleton<IRestAttributeProvider, TRestAttributeProvider>();
	}

	/// <summary>
	/// Adds a singleton implementation of the IRestAttributeProvider service to the service collection.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <see cref="RestAttributeProvider"/> only when no provider is registered: a custom one, added
	/// before or after, is never shadowed.</remarks>
	/// <returns>The IServiceCollection instance with the IRestAttributeProvider service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestAttributeProvider(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IRestAttributeProvider, RestAttributeProvider>();
		return services;
	}

	/// <summary>
	/// Adds an implementation of the IRestRequestFactory service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <typeparamref name="TRestRequestBuilder"/> as a singleton: it must not hold anything
	/// request-dependent, and resolves composers and interceptors from <see cref="RestRequestContext.Services"/>. It wins
	/// whatever the order of the calls: the parameterless defaults only add themselves when nothing is registered.</remarks>
	/// <returns>The IServiceCollection instance with the IRestRequestFactory service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestRequestFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestRequestBuilder>(this IServiceCollection services)
		where TRestRequestBuilder : class, IRestRequestFactory
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<IRestRequestFactory>();
		return services.AddSingleton<IRestRequestFactory, TRestRequestBuilder>();
	}

	/// <summary>
	/// Adds the default implementation of the IRestRequestFactory service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <see cref="RestRequestFactory"/> as a singleton: it resolves composers and interceptors for
	/// each request from the caller's services, so a scoped or transient interceptor is never shared between callers. Only
	/// when no request factory is registered: a custom one, added before or after, is never shadowed.</remarks>
	/// <returns>The IServiceCollection instance with the IRestRequestFactory service registered. This enables further
	/// configuration of the service collection.</returns>
	public static IServiceCollection AddXRestRequestFactory(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IRestRequestFactory, RestRequestFactory>();
		return services;
	}

	/// <summary>
	/// Adds an implementation of the IRestResponseFactory service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <typeparamref name="TRestResponseFactory"/> as a singleton: it must not hold anything
	/// request-dependent, and resolves composers and interceptors from <see cref="RestResponseContext.Services"/>. It wins
	/// whatever the order of the calls: the parameterless defaults only add themselves when nothing is registered.</remarks>
	/// <returns>The IServiceCollection instance with the IRestResponseFactory service registered.</returns>
	public static IServiceCollection AddXRestResponseFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestResponseFactory>(this IServiceCollection services)
		where TRestResponseFactory : class, IRestResponseFactory
	{
		ArgumentNullException.ThrowIfNull(services);
		services.RemoveAll<IRestResponseFactory>();
		return services.AddSingleton<IRestResponseFactory, TRestResponseFactory>();
	}

	/// <summary>
	/// Adds the default implementation of the IRestResponseFactory service to the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Registers <see cref="RestResponseFactory"/> as a singleton: it resolves composers and interceptors for
	/// each response from the caller's services, so a scoped or transient interceptor is never shared between callers. Only
	/// when no response factory is registered: a custom one, added before or after, is never shadowed.</remarks>
	/// <returns>The IServiceCollection instance with the IRestResponseFactory service registered.</returns>
	public static IServiceCollection AddXRestResponseFactory(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IRestResponseFactory, RestResponseFactory>();
		return services;
	}

	/// <summary>The defaults every client registration needs, added only when absent: a custom provider or factory
	/// registered before or after is never shadowed.</summary>
	private static IServiceCollection AddXRestDefaults(this IServiceCollection services)
	{
		services.TryAddTransient<Options.IOptionsFactory<RestClientOptions>, RestClientOptionsFactory>();
		return services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory();
	}

	/// <summary>
	/// Configures REST client options including timeout, retry, circuit breaker, and logging settings.
	/// It is <c>ConfigureAll</c>: it runs for every name in registration order, and again for each named client, so register it before the named configurations and make it assign values.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <param name="configure">A delegate to configure the <see cref="RestClientOptions"/>.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the options configured.</returns>
	public static IServiceCollection ConfigureXRestClientOptions(this IServiceCollection services, Action<RestClientOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configure);
		return services.ConfigureAll(configure);
	}

	/// <summary>
	/// Configures the <see cref="RestClientOptions"/> of the REST client registered under <paramref name="name"/> (a named
	/// <c>AddXRestClient</c> or <c>AddXRestClientWithResilience</c>), after the options every client shares.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <param name="name">The client's name.</param>
	/// <param name="configure">Configures that client's options.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection ConfigureXRestClientOptions(this IServiceCollection services, string name, Action<RestClientOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ArgumentNullException.ThrowIfNull(configure);
		return services.Configure(name, configure);
	}

	/// <summary>
	/// Adds a request interceptor to the REST client pipeline (once: a second call, or one after a decoration, adds
	/// nothing), as a service resolved for each request from the
	/// caller's services.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <typeparam name="TInterceptor">The type of the request interceptor to add.</typeparam>
	/// <param name="lifetime">The interceptor's lifetime (transient by default).</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the interceptor registered.</returns>
	public static IServiceCollection AddXRestRequestInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(this IServiceCollection services,
		ServiceLifetime lifetime = ServiceLifetime.Transient)
		where TInterceptor : class, IRestRequestInterceptor
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.XTryAddEnumerable(new ServiceDescriptor(typeof(IRestRequestInterceptor), typeof(TInterceptor), lifetime));
	}

	/// <summary>
	/// Sends the caller's UI culture as the <c>Accept-Language</c> header of every request that does not set
	/// one (<see cref="RestAcceptLanguageInterceptor"/>). The header is not sent otherwise.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the interceptor registered.</returns>
	public static IServiceCollection AddXRestAcceptLanguage(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.XTryAddEnumerable(ServiceDescriptor.Transient<IRestRequestInterceptor, RestAcceptLanguageInterceptor>());
		return services;
	}

	/// <summary>
	/// Adds a response interceptor to the REST client pipeline (once: a second call, or one after a decoration, adds
	/// nothing), as a service resolved for each response from
	/// the caller's services.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <typeparam name="TInterceptor">The type of the response interceptor to add.</typeparam>
	/// <param name="lifetime">The interceptor's lifetime (transient by default).</param>
	/// <returns>The <see cref="IServiceCollection"/> instance with the interceptor registered.</returns>
	public static IServiceCollection AddXRestResponseInterceptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TInterceptor>(this IServiceCollection services,
		ServiceLifetime lifetime = ServiceLifetime.Transient)
		where TInterceptor : class, IRestResponseInterceptor
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.XTryAddEnumerable(new ServiceDescriptor(typeof(IRestResponseInterceptor), typeof(TInterceptor), lifetime));
	}

	/// <summary>
	/// Adds a typed REST client of the specified type to the dependency injection container and configures the
	/// underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers the specified REST client as the implementation for
	/// IRestClient, allowing it to be resolved from the service provider. Use this method to customize the HTTP
	/// client configuration for the REST client, such as setting default request headers or timeouts. The attribute provider and the request and response factories are registered when absent; a custom one, registered before or after, is kept.</remarks>
	/// <typeparam name="TRestClient">The type of the REST client to register. Must implement the IRestClient interface and have a public
	/// constructor.</typeparam>
	/// <param name="configureClient">A delegate that configures the HttpClient instance for the REST client. Receives the service provider and
	/// the HttpClient to configure.</param>
	/// <returns>An IHttpClientBuilder that can be used to further configure the HTTP client and REST client registration.</returns>
	public static IHttpClientBuilder AddXRestClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRestClient>(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient)
		where TRestClient : class, IRestClient =>
		WithCorrelation(services.AddXRestDefaults().AddHttpClient<IRestClient, TRestClient>(configureClient));

	/// <summary>
	/// Adds a named REST client of the specified type to the dependency injection container and configures the
	/// underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers the specified REST client as the implementation for
	/// <see cref="IRestClient"/> using a named <see cref="HttpClient"/> registration, keyed by <paramref name="name"/> only: resolve it with <c>GetRequiredKeyedService&lt;IRestClient&gt;(name)</c> or <c>[FromKeyedServices(name)]</c>.
	/// Use this overload when several REST clients with different configurations are required: each is the keyed service of its name (GetRequiredKeyedService), built with the HttpClient and the RestClientOptions of that name. The attribute provider and the request and response factories are registered when absent; a custom one, registered before or after, is kept.</remarks>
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
		AddNamedClient<IRestClient, TRestClient>(WithCorrelation(services.AddXRestDefaults().AddHttpClient(name, configureClient)));

	/// <summary>
	/// Adds a typed REST client with a custom service type to the dependency injection container and configures the
	/// underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers <typeparamref name="TRestClient"/> as the implementation for
	/// <typeparamref name="TRestClientService"/>, enabling the consumer to resolve a custom service interface
	/// instead of <see cref="IRestClient"/>. The attribute provider and the request and response factories are registered when absent; a custom one, registered before or after, is kept.</remarks>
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
		WithCorrelation(services.AddXRestDefaults().AddHttpClient<TRestClientService, TRestClient>(configureClient));

	/// <summary>
	/// Adds a named and typed REST client with a custom service type to the dependency injection container and
	/// configures the underlying HTTP client.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method combines named and typed <see cref="HttpClient"/> registration, allowing the consumer to
	/// resolve a custom service interface while associating the client with a logical name for configuration
	/// purposes. The client is registered keyed by <paramref name="name"/> only: resolve it with <c>GetRequiredKeyedService&lt;TRestClientService&gt;(name)</c> or <c>[FromKeyedServices(name)]</c>. The attribute provider and the request and response factories are registered when absent; a custom one, registered before or after, is kept.</remarks>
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
		AddNamedClient<TRestClientService, TRestClient>(WithCorrelation(services.AddXRestDefaults().AddHttpClient(name, configureClient)));

	/// <summary>
	/// Adds and configures an XRest HTTP client for dependency injection using the specified client configuration
	/// delegate.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers <see cref="RestClient"/> as <see cref="IRestClient"/>, a typed
	/// <see cref="HttpClient"/> client. Use this method to customize the HTTP client settings, such as default headers or
	/// timeouts, before making requests with the XRest client. The attribute provider and the request and response factories are registered when absent; a custom one, registered before or after, is kept.
	/// The request and response composers are not registered: call <see cref="AddXRestRequestComposers(IServiceCollection)"/>
	/// and <see cref="AddXRestResponseComposers(IServiceCollection)"/>.</remarks>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance. The delegate receives the
	/// service provider and the <see cref="HttpClient"/> to configure. Cannot be null.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClient(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient) =>
		services.AddXRestClient<RestClient>(configureClient);

	/// <summary>
	/// Adds and configures a named XRest HTTP client for dependency injection using the specified client
	/// configuration delegate.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>This method registers <see cref="RestClient"/> as <see cref="IRestClient"/>
	/// using a named <see cref="HttpClient"/> registration.
	/// Use this overload when several REST clients with different configurations are required: each is the keyed service of its name (GetRequiredKeyedService), built with the HttpClient and the RestClientOptions of that name. The attribute provider and the request and response factories are registered when absent; a custom one, registered before or after, is kept.
	/// The request and response composers are not registered: call <see cref="AddXRestRequestComposers(IServiceCollection)"/>
	/// and <see cref="AddXRestResponseComposers(IServiceCollection)"/>.</remarks>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance. The delegate receives the
	/// service provider and the <see cref="HttpClient"/> to configure. Cannot be null.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClient(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient) =>
		services.AddXRestClient<RestClient>(name, configureClient);

	/// <summary>
	/// Adds and configures an XRest HTTP client with a resilience handler (retry, circuit breaker, and a per-attempt timeout for retried methods).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers <see cref="RestClient"/> as <see cref="IRestClient"/>, as
	/// <see cref="AddXRestClient(IServiceCollection, Action{IServiceProvider, HttpClient})"/> does, and adds the
	/// <c>RestClientResilience</c> handler built from the configured <see cref="RestClientOptions"/> when the pipeline
	/// is first created: a retry when <see cref="RestClientOptions.Retry"/> is set, a circuit breaker when
	/// <see cref="RestClientOptions.CircuitBreaker"/> is set, and, when a retry or
	/// <see cref="RestClientOptions.PerAttemptTimeout"/> is set, a timeout per attempt:
	/// <see cref="RestClientOptions.AttemptTimeout"/> per attempt of a request the retry policy may send again (its
	/// body can be sent again, and its method is in <see cref="RestRetryOptions.RetryableMethods"/> or it carries
	/// <see cref="RestRetryOptions.IdempotencyKeyHeader"/>), <see cref="RestClientOptions.PerAttemptTimeout"/> (when
	/// set) for any other request, which otherwise keeps the whole <see cref="RestClientOptions.Timeout"/>. The
	/// attribute provider and the request and response factories are registered when absent; a custom one, registered
	/// before or after, is kept. The request and response composers are not registered.</remarks>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClientWithResilience(
		this IServiceCollection services,
		Action<IServiceProvider, HttpClient> configureClient) =>
		ConfigureResilience(services.AddXRestClient(configureClient));

	/// <summary>
	/// Adds and configures a named XRest HTTP client with a resilience handler (retry, circuit breaker, and a per-attempt timeout for retried methods).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers <see cref="RestClient"/> as <see cref="IRestClient"/> with a named
	/// <see cref="HttpClient"/>, keyed by <paramref name="name"/> only: resolve it with
	/// <c>GetRequiredKeyedService&lt;IRestClient&gt;(name)</c> or <c>[FromKeyedServices(name)]</c>, and adds the
	/// <c>RestClientResilience</c> handler built from the configured <see cref="RestClientOptions"/> when the pipeline
	/// is first created: a retry when <see cref="RestClientOptions.Retry"/> is set, a circuit breaker when
	/// <see cref="RestClientOptions.CircuitBreaker"/> is set, and, when a retry or
	/// <see cref="RestClientOptions.PerAttemptTimeout"/> is set, a timeout per attempt:
	/// <see cref="RestClientOptions.AttemptTimeout"/> per attempt of a request the retry policy may send again (its
	/// body can be sent again, and its method is in <see cref="RestRetryOptions.RetryableMethods"/> or it carries
	/// <see cref="RestRetryOptions.IdempotencyKeyHeader"/>), <see cref="RestClientOptions.PerAttemptTimeout"/> (when
	/// set) for any other request, which otherwise keeps the whole <see cref="RestClientOptions.Timeout"/>. The
	/// attribute provider and the request and response factories are registered when absent; a custom one, registered
	/// before or after, is kept. The request and response composers are not registered.</remarks>
	/// <param name="name">The logical name of the <see cref="HttpClient"/> to configure.</param>
	/// <param name="configureClient">A delegate that configures the underlying <see cref="HttpClient"/> instance.</param>
	/// <returns>An <see cref="IHttpClientBuilder"/> that can be used to further configure the HTTP client.</returns>
	public static IHttpClientBuilder AddXRestClientWithResilience(
		this IServiceCollection services,
		string name,
		Action<IServiceProvider, HttpClient> configureClient) =>
		ConfigureResilience(services.AddXRestClient(name, configureClient), named: true);

	/// <summary>
	/// Adds and configures a typed XRest HTTP client with a resilience handler (retry, circuit breaker, and a per-attempt timeout for retried methods).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers <typeparamref name="TRestClient"/> as <typeparamref name="TRestClientService"/>, a typed
	/// <see cref="HttpClient"/> client, and adds the <c>RestClientResilience</c> handler built from the configured
	/// <see cref="RestClientOptions"/> when the pipeline is first created: a retry when
	/// <see cref="RestClientOptions.Retry"/> is set, a circuit breaker when
	/// <see cref="RestClientOptions.CircuitBreaker"/> is set, and, when a retry or
	/// <see cref="RestClientOptions.PerAttemptTimeout"/> is set, a timeout per attempt:
	/// <see cref="RestClientOptions.AttemptTimeout"/> per attempt of a request the retry policy may send again (its
	/// body can be sent again, and its method is in <see cref="RestRetryOptions.RetryableMethods"/> or it carries
	/// <see cref="RestRetryOptions.IdempotencyKeyHeader"/>), <see cref="RestClientOptions.PerAttemptTimeout"/> (when
	/// set) for any other request, which otherwise keeps the whole <see cref="RestClientOptions.Timeout"/>. It also
	/// registers the attribute provider and the request and response factories when absent; a custom one, registered
	/// before or after, is kept. The request and response composers are not registered: call
	/// <see cref="AddXRestRequestComposers(IServiceCollection)"/> and
	/// <see cref="AddXRestResponseComposers(IServiceCollection)"/>.</remarks>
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
			services.AddXRestClient<TRestClientService, TRestClient>(configureClient));

	/// <summary>
	/// Adds and configures a named and typed XRest HTTP client with a resilience handler (retry, circuit breaker,
	/// and a per-attempt timeout for retried methods).
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>
	/// This method registers <typeparamref name="TRestClient"/> as <typeparamref name="TRestClientService"/>, keyed by
	/// <paramref name="name"/> only (resolve it with <c>GetRequiredKeyedService&lt;TRestClientService&gt;(name)</c> or
	/// <c>[FromKeyedServices(name)]</c>), with a named <see cref="HttpClient"/>, and adds the
	/// <c>RestClientResilience</c> handler built from the configured <see cref="RestClientOptions"/> when the pipeline
	/// is first created: a retry when <see cref="RestClientOptions.Retry"/> is set, a circuit breaker when
	/// <see cref="RestClientOptions.CircuitBreaker"/> is set, and, when a retry or
	/// <see cref="RestClientOptions.PerAttemptTimeout"/> is set, a timeout per attempt:
	/// <see cref="RestClientOptions.AttemptTimeout"/> per attempt of a request the retry policy may send again (its
	/// body can be sent again, and its method is in <see cref="RestRetryOptions.RetryableMethods"/> or it carries
	/// <see cref="RestRetryOptions.IdempotencyKeyHeader"/>), <see cref="RestClientOptions.PerAttemptTimeout"/> (when
	/// set) for any other request, which otherwise keeps the whole <see cref="RestClientOptions.Timeout"/>. It also
	/// registers the attribute provider and the request and response factories when absent; a custom one, registered
	/// before or after, is kept. The request and response composers are not registered: call
	/// <see cref="AddXRestRequestComposers(IServiceCollection)"/> and
	/// <see cref="AddXRestResponseComposers(IServiceCollection)"/>.</remarks>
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
			services.AddXRestClient<TRestClientService, TRestClient>(name, configureClient), named: true);

	/// <summary>
	/// Sends the token of <typeparamref name="TProvider"/> with the secured requests of this REST client
	/// (<see cref="RestAttribute.IsSecured"/>) that carry no <c>Authorization</c> header of their own.
	/// </summary>
	/// <remarks>The provider is a singleton keyed by the client's name (a second call replaces it): it is called from
	/// the client's message handler, outside the caller's scope. The client keeps the token until 30 seconds before its
	/// <see cref="RestToken.ExpiresOn"/> and asks the provider for one token at a time. A <c>401</c> to a secured
	/// request drops the token. When the body can be sent again, the client asks for a new one
	/// (<see cref="RestTokenContext.ForceRefresh"/>) and sends the request once more; a body that cannot be sent again
	/// gets the <c>401</c>, and the next request asks for a new token. Call it after
	/// <c>AddXRestClientWithResilience</c>: each attempt then carries the current token. A request whose message
	/// carries an <c>Authorization</c> header when it is sent (an interceptor's, or the client's
	/// <see cref="HttpClient.DefaultRequestHeaders"/>) keeps it. Without a token provider, a secured request goes out
	/// without a header of its own.</remarks>
	/// <typeparam name="TProvider">The token provider.</typeparam>
	/// <param name="builder">The builder of the REST client.</param>
	/// <returns>The builder.</returns>
	public static IHttpClientBuilder AddXRestTokenProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
		this IHttpClientBuilder builder)
		where TProvider : class, IRestTokenProvider
	{
		ArgumentNullException.ThrowIfNull(builder);
		string name = builder.Name;
		builder.Services.RemoveAllKeyed<IRestTokenProvider>(name);
		builder.Services.AddKeyedSingleton<IRestTokenProvider, TProvider>(name);

		// One cache and one handler per client, whatever the number of calls.
		if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(RestTokenCache) && Equals(descriptor.ServiceKey, name)))
		{
			return builder;
		}

		builder.Services.AddKeyedSingleton(name, (provider, _) => new RestTokenCache(
			name,
			provider.GetRequiredKeyedService<IRestTokenProvider>(name),
			provider.GetService<TimeProvider>() ?? TimeProvider.System));
		return builder.AddHttpMessageHandler(provider => new RestAuthorizationHandler(provider.GetRequiredKeyedService<RestTokenCache>(name)));
	}

	/// <summary>
	/// Registers the default set of REST request composer implementations with the dependency injection container.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> instance to extend.</param>
	/// <remarks>Call this method to add support for composing various types of REST requests, such as
	/// headers, cookies, authentication, and multipart content. This method is intended to be used during
	/// application startup as part of service registration.</remarks>
	/// <returns>The <see cref="IServiceCollection"/> instance with the REST request composer services registered. This
	/// enables further configuration of the service collection.</returns>
	public static IServiceCollection AddXRestRequestComposers(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		// Registered in their Order (path, query, cookie, basic authentication, the bodies, headers): the container's
		// array needs no sorting.
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestPathStringComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestQueryStringComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestCookieComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestBasicAuthComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestPatchComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestByteArrayComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestFormUrlEncodedComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestMultipartComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestStreamComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestStringComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestRequestComposer, RestHeaderComposer>());
		return services;
	}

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
	public static IServiceCollection AddXRestResponseComposers(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestResponseComposer, RestResponseFailureComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestResponseComposer, RestResponseContentComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestResponseComposer, RestResponseNoContentComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestResponseComposer, RestResponseResultComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestResponseComposer, RestResponseStreamComposer>());
		services.XTryAddEnumerable(ServiceDescriptor.Singleton<IRestResponseComposer, RestResponseStreamPagedComposer>());
		return services;
	}
}
