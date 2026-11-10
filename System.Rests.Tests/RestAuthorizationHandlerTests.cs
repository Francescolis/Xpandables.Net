using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Rests.Tests;

/// <summary>C2, C3: a secured request is flagged only; the client's token provider writes the header, keeps the token
/// until shortly before it expires, fetches one at a time, and answers a 401 with one renewal.</summary>
public sealed partial class RestAuthorizationHandlerTests
{
	[Fact] // C2: no token source: the message goes out untouched and the client's default header applies
	public async Task SecuredRequest_WithoutTokenProvider_KeepsTheClientsDefaultHeader()
	{
		HttpRequestMessage? sent = null;
		using ServiceProvider provider = Build(Capture(request => sent = request), tokens: null,
			configure: http => http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("ApiKey", "client-key"));

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest());

		Assert.Equal("ApiKey client-key", sent!.Headers.Authorization!.ToString());
	}

	[Fact] // C2: the factory writes no header
	public async Task SecuredRequest_WithoutTokenProvider_HasNoAuthorizationHeader()
	{
		HttpRequestMessage? sent = null;
		using ServiceProvider provider = Build(Capture(request => sent = request), tokens: null);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest());

		Assert.Null(sent!.Headers.Authorization);
	}

	[Fact] // C3: the provider's token is sent, kept until 30 s before it expires, then renewed
	public async Task Token_IsKeptUntilShortlyBeforeItExpires()
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
		var tokens = new TokenState { Lifetime = TimeSpan.FromMinutes(5) };
		var seen = new List<string?>();
		using ServiceProvider provider = Build(Capture(request => seen.Add(request.Headers.Authorization?.ToString())), tokens, clock);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		(await client.SendAsync(new SecuredPingRequest())).Dispose();
		clock.Advance(TimeSpan.FromMinutes(4));     // 12:04:00, before 12:04:30: the same token
		(await client.SendAsync(new SecuredPingRequest())).Dispose();
		clock.Advance(TimeSpan.FromSeconds(31));    // 12:04:31: renewed
		(await client.SendAsync(new SecuredPingRequest())).Dispose();

		Assert.Equal(["Bearer token-1", "Bearer token-1", "Bearer token-2"], seen);
	}

	[Fact] // C3: one refresh at a time: concurrent sends ask the provider once
	public async Task ConcurrentSends_AskTheProviderOnce()
	{
		var gate = new TaskCompletionSource();
		var tokens = new TokenState { Gate = gate.Task };
		using ServiceProvider provider = Build(Capture(_ => { }), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		Task<RestResponse>[] sends = [.. Enumerable.Range(0, 5).Select(_ => client.SendAsync(new SecuredPingRequest()))];
		gate.SetResult();
		foreach (RestResponse response in await Task.WhenAll(sends))
		{
			response.Dispose();
		}

		Assert.Equal(1, tokens.Calls);
	}

	[Fact] // C3: a 401 renews the token and sends the request once more
	public async Task Unauthorized_RenewsTheToken_AndResendsOnce()
	{
		var tokens = new TokenState();
		var seen = new List<string?>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			seen.Add(request.Headers.Authorization?.Parameter);
			return Task.FromResult(new HttpResponseMessage(seen.Count == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent));
		}), tokens);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest());

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(["token-1", "token-2"], seen);
		Assert.True(tokens.Refreshed);
	}

	[Fact] // C3: a second 401 is the answer, never a loop
	public async Task Unauthorized_Twice_IsReturned()
	{
		int sends = 0;
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			sends++;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
		}), new TokenState());

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest());

		Assert.Equal(HttpStatusCode.Unauthorized, response.Result.StatusCode);
		Assert.Equal(2, sends);
	}

	[Fact] // C3 + C4: a body that cannot be sent again is not re-sent after a 401
	public async Task Unauthorized_WithANonSeekableBody_IsReturned()
	{
		int sends = 0;
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			sends++;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
		}), new TokenState());

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new SecuredUploadRequest(new RestResponseCompositionTests.UnknownLengthStream([1])));

		Assert.Equal(HttpStatusCode.Unauthorized, response.Result.StatusCode);
		Assert.Equal(1, sends);
	}

	[Fact] // C2: credentials the request carries are sent as given; the provider is not asked
	public async Task ExplicitCredentials_AreSentAsGiven()
	{
		var tokens = new TokenState();
		HttpRequestMessage? sent = null;
		using ServiceProvider provider = Build(Capture(request => sent = request), tokens);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			RestRequestBuilder.Create().Get("/x").RequiresAuthentication("Basic", "dXNlcjpwdw==").Build());

		Assert.Equal("Basic dXNlcjpwdw==", sent!.Headers.Authorization!.ToString());
		Assert.Equal(0, tokens.Calls);
	}

	[Fact] // C2: an interceptor's credentials are kept too
	public async Task CredentialsSetByAnInterceptor_AreKept()
	{
		var tokens = new TokenState();
		HttpRequestMessage? sent = null;
		using ServiceProvider provider = Build(Capture(request => sent = request), tokens,
			services: services => services.AddXRestRequestInterceptor<ApiKeyInterceptor>());

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest());

		Assert.Equal("ApiKey from-interceptor", sent!.Headers.Authorization!.ToString());
		Assert.Equal(0, tokens.Calls);
	}

	[Fact]
	public void Token_ToString_DoesNotShowTheValue() =>
		Assert.DoesNotContain("secret", new RestToken("Bearer", "secret", null).ToString(), StringComparison.Ordinal);

	private static ServiceProvider Build(
		HttpMessageHandler handler,
		TokenState? tokens,
		TimeProvider? clock = null,
		Action<HttpClient>? configure = null,
		Action<IServiceCollection>? services = null)
	{
		var collection = new ServiceCollection();
		collection.AddXRestRequestComposers().AddXRestResponseComposers();
		collection.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		collection.AddSingleton(clock ?? TimeProvider.System);
		services?.Invoke(collection);
		IHttpClientBuilder client = collection
			.AddXRestClient((_, http) =>
			{
				http.BaseAddress = new Uri("http://stub/");
				configure?.Invoke(http);
			})
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		if (tokens is not null)
		{
			collection.AddSingleton(tokens);
			client.AddXRestTokenProvider<CountingTokenProvider>();
		}

		return collection.BuildServiceProvider();
	}

	private static RestClientBehaviourTests.StubHandler Capture(Action<HttpRequestMessage> see) => new((request, _) =>
	{
		see(request);
		return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
	});

	public sealed class TokenState
	{
		public TimeSpan? Lifetime { get; init; }

		public Task Gate { get; init; } = Task.CompletedTask;

		public int Calls;

		public bool Refreshed { get; set; }
	}

	public sealed class CountingTokenProvider(TokenState state, TimeProvider clock) : IRestTokenProvider
	{
		public async ValueTask<RestToken> GetTokenAsync(RestTokenContext context, CancellationToken cancellationToken)
		{
			await state.Gate.ConfigureAwait(false);
			int call = Interlocked.Increment(ref state.Calls);
			state.Refreshed |= context.ForceRefresh;
			return new RestToken(context.Scheme, $"token-{call}", state.Lifetime is { } lifetime ? clock.GetUtcNow() + lifetime : null);
		}
	}

	public sealed class ApiKeyInterceptor : IRestRequestInterceptor
	{
		public ValueTask<RestResponse?> InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			context.Message.Headers.Authorization = new AuthenticationHeaderValue("ApiKey", "from-interceptor");
			return default;
		}
	}

	[RestGet("/secure", IsSecured = true)]
	public sealed partial class SecuredPingRequest : IRestRequest;

	[RestPut("/secure/file", BodyFormat = RestSettings.BodyFormat.Stream)]
	public sealed partial class SecuredUploadRequest(Stream body) : IRestStream
	{
		public Stream GetStream() => body;
	}
}
