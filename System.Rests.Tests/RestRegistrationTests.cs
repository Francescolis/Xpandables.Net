using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace System.Rests.Tests;

/// <summary>The REST registrations: named clients reachable with their own options, each registration once.</summary>
public sealed class RestRegistrationTests
{
	[Fact]
	public void NamedClients_AreEachReachableByName()
	{
		var services = new ServiceCollection();
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		services.AddXRestClient("search", (_, http) => http.BaseAddress = new Uri("http://search/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Equal(new Uri("http://billing/"), provider.GetRequiredKeyedService<IRestClient>("billing").HttpClient.BaseAddress);
		Assert.Equal(new Uri("http://search/"), provider.GetRequiredKeyedService<IRestClient>("search").HttpClient.BaseAddress);
	}

	[Fact]
	public void NamedClient_IsNotRegisteredUnkeyed()
	{
		var services = new ServiceCollection();
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Null(provider.GetService<IRestClient>());
		Assert.NotNull(provider.GetRequiredKeyedService<IRestClient>("billing"));
	}

	[Fact]
	public void NamedClient_StartsFromTheSharedOptions()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.Timeout = TimeSpan.FromSeconds(60));
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		RestClientOptions billing = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>().Get("billing");

		Assert.Equal(TimeSpan.FromSeconds(60), billing.Timeout);
	}

	[Fact] // C8: a named client starts from the shared options, ForwardedResponseHeaders included (RestClientOptions.Copy)
	public void NamedClient_KeepsTheSharedForwardedResponseHeaders()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.ForwardedResponseHeaders = ["X-Id"]);
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		RestClientOptions billing = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>().Get("billing");

		Assert.Equal("X-Id", Assert.Single(billing.ForwardedResponseHeaders));
	}

	[Fact]
	public void NamedConfiguration_OverridesTheSharedOne_AndStaysWithItsName()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.Timeout = TimeSpan.FromSeconds(60));
		services.ConfigureXRestClientOptions("billing", options => options.Timeout = TimeSpan.FromSeconds(5));
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		services.AddXRestClient("search", (_, http) => http.BaseAddress = new Uri("http://search/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		IOptionsMonitor<RestClientOptions> monitor = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>();

		Assert.Equal(TimeSpan.FromSeconds(5), monitor.Get("billing").Timeout);
		Assert.Equal(TimeSpan.FromSeconds(60), monitor.Get("search").Timeout);
		Assert.Equal(TimeSpan.FromSeconds(60), monitor.Get(Options.DefaultName).Timeout);
	}

	[Fact]
	public void NamedConfiguration_OfTheRetry_DoesNotChangeTheSharedRetry()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.Retry = new RestRetryOptions());
		services.ConfigureXRestClientOptions("billing", options => options.Retry!.MaxRetryAttempts = 5);
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		IOptionsMonitor<RestClientOptions> monitor = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>();

		Assert.Equal(5, monitor.Get("billing").Retry!.MaxRetryAttempts);
		Assert.Equal(3, monitor.Get(Options.DefaultName).Retry!.MaxRetryAttempts);
	}

	[Fact]
	public void ClientOptions_ApplyToEveryClient_AndOneNameOverrides()
	{
		var services = new ServiceCollection();
		services.ConfigureXRestClientOptions(options => options.Logging.MaxLoggedBodyLength = 10);
		services.ConfigureXRestClientOptions("payments", options => options.Logging.LogRequestBody = true);
		using ServiceProvider provider = services.BuildServiceProvider();
		IOptionsMonitor<RestClientOptions> monitor = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>();

		Assert.Equal(10, monitor.Get("payments").Logging.MaxLoggedBodyLength);
		Assert.True(monitor.Get("payments").Logging.LogRequestBody);
		Assert.False(monitor.Get("search").Logging.LogRequestBody);
		Assert.Equal(10, monitor.CurrentValue.Logging.MaxLoggedBodyLength);
	}

	[Fact]
	public async Task Resilience_FollowsEachClientsOptions()
	{
		int payments = 0;
		int search = 0;
		var services = Services();
		services.ConfigureXRestClientOptions("payments", options => options.Retry = Retry(attempts: 2));
		services.AddXRestClientWithResilience("payments", (_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => Unavailable(() => payments++));
		services.AddXRestClientWithResilience("search", (_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => Unavailable(() => search++));
		using ServiceProvider provider = services.BuildServiceProvider();

		_ = await provider.GetRequiredKeyedService<IRestClient>("payments").SendAsync(new PingByIdRequest());
		_ = await provider.GetRequiredKeyedService<IRestClient>("search").SendAsync(new PingByIdRequest());

		Assert.Equal(3, payments);
		Assert.Equal(1, search);
	}

	[Fact]
	public async Task Resilience_Twice_AddsOneHandler()
	{
		int calls = 0;
		var services = Services();
		services.ConfigureXRestClientOptions("x", options => options.Retry = Retry(attempts: 1));
		services.AddXRestClientWithResilience("x", (_, http) => http.BaseAddress = new Uri("http://stub/"));
		services.AddXRestClientWithResilience("x", (_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => Unavailable(() => calls++));
		using ServiceProvider provider = services.BuildServiceProvider();

		_ = await provider.GetRequiredKeyedService<IRestClient>("x").SendAsync(new PingByIdRequest());

		Assert.Equal(2, calls);
	}

	[Fact]
	public void Interceptors_AreRegisteredOnce_EvenAfterADecoration_WithTheirLifetime()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestInterceptor<NoOpRequestInterceptor>(ServiceLifetime.Scoped);
		services.XTryDecorate<IRestRequestInterceptor>((inner, _) => inner);
		services.AddXRestRequestInterceptor<NoOpRequestInterceptor>(ServiceLifetime.Scoped);
		services.AddXRestResponseInterceptor<NoOpResponseInterceptor>();
		services.AddXRestResponseInterceptor<NoOpResponseInterceptor>();

		Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, descriptor =>
			descriptor.ServiceType == typeof(IRestRequestInterceptor) && !descriptor.IsKeyedService).Lifetime);
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRestResponseInterceptor));
	}

	[Fact]
	public void CustomFactories_ReplaceTheDefaults_InEitherOrder()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestFactory();
		services.AddXRestRequestFactory<RestRequestFactory>();
		services.AddXRestResponseFactory<RestResponseFactory>();
		services.AddXRestResponseFactory();
		services.AddXRestAttributeProvider();
		services.AddXRestAttributeProvider<RestAttributeProvider>();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRestRequestFactory));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRestResponseFactory));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRestAttributeProvider));
	}

	private static ServiceCollection Services()
	{
		var services = new ServiceCollection();
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		return services;
	}

	private static RestRetryOptions Retry(int attempts) => new()
	{
		MaxRetryAttempts = attempts,
		Delay = TimeSpan.FromMilliseconds(1),
		MaxDelay = TimeSpan.FromMilliseconds(1),
		UseExponentialBackoff = false,
		JitterFactor = 0,
	};

	private static RestClientBehaviourTests.StubHandler Unavailable(Action count) =>
		new((_, _) =>
		{
			count();
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
		});

	private sealed class NoOpRequestInterceptor : IRestRequestInterceptor
	{
		public ValueTask<RestResponse?> InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default) => default;
	}

	private sealed class NoOpResponseInterceptor : IRestResponseInterceptor
	{
		public ValueTask<RestResponse> InterceptAsync(RestResponseContext context, RestResponse response, CancellationToken cancellationToken = default) =>
			ValueTask.FromResult(response);
	}
}
