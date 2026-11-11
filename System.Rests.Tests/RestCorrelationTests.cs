using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>C12: every request carries the ambient correlation context, unless it sets the headers itself.</summary>
public sealed class RestCorrelationTests
{
	[Fact]
	public async Task AmbientContext_IsSent()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "corr-1", CausationId = "cause-1" }))
		{
			using RestResponse response = await client.SendAsync(new PingByIdRequest());
		}

		Assert.Equal("corr-1", Assert.Single(sent!.Headers.GetValues("X-Correlation-Id")));
		Assert.Equal("cause-1", Assert.Single(sent.Headers.GetValues("X-Causation-Id")));
	}

	[Fact]
	public async Task HeaderAlreadySet_IsKept()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request),
			configure: services => services.ConfigureHttpClientDefaults(http =>
				http.ConfigureHttpClient(httpClient => httpClient.DefaultRequestHeaders.Add("X-Correlation-Id", "mine"))));

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "corr-1" }))
		{
			using RestResponse response = await client.SendAsync(new PingByIdRequest());
		}

		Assert.Equal("mine", Assert.Single(sent!.Headers.GetValues("X-Correlation-Id")));
		Assert.False(sent.Headers.Contains("X-Causation-Id"));
	}

	[Fact]
	public async Task NoContext_SendsNoHeader()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.False(sent!.Headers.Contains("X-Correlation-Id"));
		Assert.False(sent.Headers.Contains("X-Causation-Id"));
	}

	[Fact]
	public async Task RegisteredAccessor_IsRead()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request),
			configure: services => services.AddSingleton<ICorrelationContextAccessor>(new FixedAccessor()));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal("fixed", Assert.Single(sent!.Headers.GetValues("X-Correlation-Id")));
	}

	[Fact]
	public async Task EveryRetryAttempt_CarriesTheHeaders()
	{
		var seen = new List<string?>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			seen.Add(request.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? values) ? Assert.Single(values) : null);
			return Task.FromResult(new HttpResponseMessage(seen.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
		}), options => options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 });

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "corr-1" }))
		{
			using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());
		}

		Assert.Equal(["corr-1", "corr-1"], seen);
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("a\r\nX-Injected: 1")]
	[InlineData("has space")]
	[InlineData("café")]
	public async Task UnsafeId_IsNotSent(string id)
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = id, CausationId = id }))
		{
			using RestResponse response = await client.SendAsync(new PingByIdRequest());
		}

		Assert.False(sent!.Headers.Contains("X-Correlation-Id"));
		Assert.False(sent.Headers.Contains("X-Causation-Id"));
	}

	[Fact]
	public async Task UnsafeCorrelationId_DoesNotHideTheCausationId()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(Capture(request => sent = request));

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "a\r\nb", CausationId = "cause-1" }))
		{
			using RestResponse response = await client.SendAsync(new PingByIdRequest());
		}

		Assert.False(sent!.Headers.Contains("X-Correlation-Id"));
		Assert.Equal("cause-1", Assert.Single(sent.Headers.GetValues("X-Causation-Id")));
	}

	[Fact]
	public async Task NamedClient_SendsTheHeaders()
	{
		HttpRequestMessage? sent = null;
		var services = new ServiceCollection();
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory().AddXRestResponseComposers().AddXRestRequestComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => Capture(request => sent = request));
		using ServiceProvider provider = services.BuildServiceProvider();

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "corr-1" }))
		{
			using RestResponse response = await provider.GetRequiredKeyedService<IRestClient>("billing").SendAsync(new PingByIdRequest());
		}

		Assert.Equal("corr-1", Assert.Single(sent!.Headers.GetValues("X-Correlation-Id")));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CustomServiceClient_SendsTheHeaders(bool named)
	{
		HttpRequestMessage? sent = null;
		var services = new ServiceCollection();
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory().AddXRestResponseComposers().AddXRestRequestComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		IHttpClientBuilder builder = named
			? services.AddXRestClient<IRestClient, RestClient>("billing", (_, http) => http.BaseAddress = new Uri("http://stub/"))
			: services.AddXRestClient<IRestClient, RestClient>((_, http) => http.BaseAddress = new Uri("http://stub/"));
		builder.ConfigurePrimaryHttpMessageHandler(() => Capture(request => sent = request));
		using ServiceProvider provider = services.BuildServiceProvider();
		IRestClient client = named ? provider.GetRequiredKeyedService<IRestClient>("billing") : provider.GetRequiredService<IRestClient>();

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "corr-1" }))
		{
			using RestResponse response = await client.SendAsync(new PingByIdRequest());
		}

		Assert.Equal("corr-1", Assert.Single(sent!.Headers.GetValues("X-Correlation-Id")));
	}

	[Fact] // A name registered twice has one correlation handler: one header value, the context read once per send
	public async Task SameNameRegisteredTwice_SendsOneHeader()
	{
		HttpRequestMessage? sent = null;
		var accessor = new CountingAccessor();
		var services = new ServiceCollection();
		services.AddXRestResponseComposers().AddXRestRequestComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.AddSingleton<ICorrelationContextAccessor>(accessor);
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://stub/"));
		services.AddXRestClientWithResilience("billing", (_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => Capture(request => sent = request));
		using ServiceProvider provider = services.BuildServiceProvider();

		using RestResponse response = await provider.GetRequiredKeyedService<IRestClient>("billing").SendAsync(new PingByIdRequest());

		Assert.Equal("counted", Assert.Single(sent!.Headers.GetValues("X-Correlation-Id")));
		Assert.Equal(1, accessor.Reads);
	}

	private sealed class CountingAccessor : ICorrelationContextAccessor
	{
		public int Reads;

		public CorrelationContext Current
		{
			get
			{
				_ = Interlocked.Increment(ref Reads);
				return new() { CorrelationId = "counted" };
			}
		}
	}

	private static RestClientBehaviourTests.StubHandler Capture(Action<HttpRequestMessage> see) => new((request, _) =>
	{
		see(request);
		return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
	});

	private sealed class FixedAccessor : ICorrelationContextAccessor
	{
		public CorrelationContext Current => new() { CorrelationId = "fixed" };
	}
}
