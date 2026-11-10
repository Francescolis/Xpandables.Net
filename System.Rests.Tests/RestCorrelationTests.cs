using System.Net;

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
