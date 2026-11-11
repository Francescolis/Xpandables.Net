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
		Assert.Equal(1, tokens.Refreshes);
	}

	[Fact] // C3: concurrent 401s to one token: one renewal, and each request sent once more with the new token
	public async Task ConcurrentUnauthorized_RenewTheTokenOnce()
	{
		const int count = 5;
		var allHoldTheFirstToken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var allRejected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		// The renewal waits until every 401 has been disposed, which the handler does right before it asks for a new
		// token: the requests renew together, not one after the other.
		var tokens = new TokenState { RefreshGate = allRejected.Task };
		int firstSends = 0;
		int rejected = 0;
		var resent = new System.Collections.Concurrent.ConcurrentBag<string?>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler(async (request, _) =>
		{
			if (request.Headers.Authorization?.Parameter == "token-1")
			{
				// No 401 before every request holds token-1.
				if (Interlocked.Increment(ref firstSends) == count)
				{
					allHoldTheFirstToken.SetResult();
				}

				await allHoldTheFirstToken.Task;
				return new DisposalSignalResponse(HttpStatusCode.Unauthorized, () =>
				{
					if (Interlocked.Increment(ref rejected) == count)
					{
						allRejected.SetResult();
					}
				});
			}

			resent.Add(request.Headers.Authorization?.Parameter);
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		Task<RestResponse>[] sends = [.. Enumerable.Range(0, count).Select(_ => client.SendAsync(new SecuredPingRequest()))];
		RestResponse[] responses = await Task.WhenAll(sends).WaitAsync(Patience);

		foreach (RestResponse response in responses)
		{
			Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
			response.Dispose();
		}

		Assert.Equal(count, firstSends);
		Assert.Equal(Enumerable.Repeat<string?>("token-2", count), resent);
		Assert.Equal(1, tokens.Refreshes);
		Assert.Equal(2, tokens.Calls);
	}

	[Fact] // C3: a failed fetch is not kept: its send fails, the next one asks the provider again
	public async Task FailedFetch_IsNotKept()
	{
		var tokens = new TokenState { FaultOn = 1 };
		var seen = new List<string?>();
		using ServiceProvider provider = Build(Capture(request => seen.Add(request.Headers.Authorization?.Parameter)), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		using (RestResponse failed = await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience))
		{
			Assert.True(failed.Result.IsFailure);
			Assert.IsType<InvalidOperationException>(failed.Result.Exception);
		}

		using RestResponse response = await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(["token-2"], seen);
		Assert.Equal(2, tokens.Calls);
	}

	[Fact] // C3: a fetch cancelled by its caller fails that caller only: a concurrent send still gets a token
	public async Task CancelledFetch_FailsItsCallerOnly()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var tokens = new TokenState { Gate = gate.Task };
		using ServiceProvider provider = Build(Capture(_ => { }), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();
		using var cancelFirst = new CancellationTokenSource();

		Task<RestResponse> first = client.SendAsync(new SecuredPingRequest(), cancelFirst.Token);
		await tokens.Entered.Task.WaitAsync(Patience);   // the first send holds the fetch
		Task<RestResponse> second = client.SendAsync(new SecuredPingRequest());
		await cancelFirst.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Patience));
		gate.SetResult();
		using RestResponse response = await second.WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(1, tokens.Calls);
	}

	[Fact] // C3 + resilience: the token handler is inside the retry: each attempt carries the token current when it is sent
	public async Task RetriedAttempt_CarriesTheCurrentToken()
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
		var tokens = new TokenState { Lifetime = TimeSpan.FromSeconds(31) };   // usable for one second
		var seen = new List<string?>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			seen.Add(request.Headers.Authorization?.ToString());
			if (seen.Count == 1)
			{
				clock.Advance(TimeSpan.FromSeconds(2));   // token-1 is now within 30 s of its expiry
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
			}

			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}), tokens, clock, resilience: options =>
		{
			options.Timeout = Timeout.InfiniteTimeSpan;
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 1, Delay = TimeSpan.Zero, JitterFactor = 0 };
		});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest()).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(["Bearer token-1", "Bearer token-2"], seen);
		Assert.Equal(0, tokens.Refreshes);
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

	[Fact] // C3: a 401 to a body that cannot be sent again drops the token: the next request asks for a new one
	public async Task Unauthorized_WithANonSeekableBody_DropsTheToken()
	{
		var tokens = new TokenState();
		var seen = new List<string?>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			seen.Add(request.Headers.Authorization?.Parameter);
			return Task.FromResult(new HttpResponseMessage(
				request.Headers.Authorization?.Parameter == "token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent));
		}), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		using (RestResponse rejected = await client.SendAsync(
			new SecuredUploadRequest(new RestResponseCompositionTests.UnknownLengthStream([1]))).WaitAsync(Patience))
		{
			Assert.Equal(HttpStatusCode.Unauthorized, rejected.Result.StatusCode);
		}

		using RestResponse response = await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(["token-1", "token-2"], seen);
		Assert.Equal(2, tokens.Calls);
		Assert.Equal(1, tokens.Refreshes);
	}

	[Fact] // C3: a late 401 to a token another request already renewed drops nothing: the newer token is kept
	public async Task LateUnauthorized_WithANonSeekableBody_KeepsTheNewerToken()
	{
		var tokens = new TokenState();
		var uploadSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var renewed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var seen = new System.Collections.Concurrent.ConcurrentQueue<string?>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler(async (request, _) =>
		{
			string? token = request.Headers.Authorization?.Parameter;
			if (request.Method == HttpMethod.Put)
			{
				// The upload holds token-1 and is answered 401 only after a ping renewed it.
				uploadSent.SetResult();
				await renewed.Task;
				return new HttpResponseMessage(HttpStatusCode.Unauthorized);
			}

			seen.Enqueue(token);
			return new HttpResponseMessage(token == "token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent);
		}), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		Task<RestResponse> upload = client.SendAsync(
			new SecuredUploadRequest(new RestResponseCompositionTests.UnknownLengthStream([1])));
		await uploadSent.Task.WaitAsync(Patience);
		(await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience)).Dispose();   // 401, renewed: token-2
		renewed.SetResult();
		using (RestResponse rejected = await upload.WaitAsync(Patience))
		{
			Assert.Equal(HttpStatusCode.Unauthorized, rejected.Result.StatusCode);
		}

		using RestResponse response = await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(["token-1", "token-2", "token-2"], seen);
		Assert.Equal(2, tokens.Calls);
	}

	// N1, a rejection during an unforced fetch. Upload U holds token-1 in the stub; the clock brings token-1 within
	// 30 s of its expiry; ping P starts an unforced fetch, held on Gate; U is answered 401 and rejects token-1 while
	// that fetch is in flight; the fetch returns token-2 to P. The rejection stays: the next ping Q asks again, with
	// ForceRefresh, and gets token-3.
	[Fact]
	public async Task Reject_DuringAnUnforcedFetch_ForcesTheNextFetch()
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
		var tokens = new TokenState { Lifetime = TimeSpan.FromMinutes(5) };
		var uploadSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var releaseUpload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var pings = new System.Collections.Concurrent.ConcurrentQueue<string?>();
		using ServiceProvider provider = Build(UploadHeldThenRejected(uploadSent, releaseUpload, pings, rejectFirst: false), tokens, clock);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		Task<RestResponse> upload = client.SendAsync(new SecuredUploadRequest(new RestResponseCompositionTests.UnknownLengthStream([1])));
		await uploadSent.Task.WaitAsync(Patience);              // token-1 is cached
		clock.Advance(TimeSpan.FromSeconds(271));                // 12:04:31: token-1 is about to expire
		var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		tokens.Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		tokens.Gate = hold.Task;
		Task<RestResponse> ping = client.SendAsync(new SecuredPingRequest());
		await tokens.Entered.Task.WaitAsync(Patience);          // P's unforced fetch is in flight
		releaseUpload.SetResult();
		using (RestResponse rejected = await upload.WaitAsync(Patience))
		{
			Assert.Equal(HttpStatusCode.Unauthorized, rejected.Result.StatusCode);   // token-1 rejected
		}

		hold.SetResult();
		(await ping.WaitAsync(Patience)).Dispose();
		using RestResponse next = await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, next.Result.StatusCode);
		Assert.Equal(["token-2", "token-3"], pings);
		Assert.Equal(3, tokens.Calls);
		Assert.Equal(1, tokens.Refreshes);
	}

	// N1, a rejection during a forced fetch. Upload U holds token-1 in the stub; ping A is answered 401 with token-1
	// and starts a forced fetch, held on RefreshGate; U is answered 401 and rejects token-1 while that fetch is in
	// flight; the fetch returns token-2, which answers the rejection: it is kept, and the next ping Q sends it without
	// asking the provider again.
	[Fact]
	public async Task Reject_DuringAForcedFetch_IsAnsweredByIt()
	{
		var tokens = new TokenState();
		var uploadSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var releaseUpload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var pings = new System.Collections.Concurrent.ConcurrentQueue<string?>();
		using ServiceProvider provider = Build(UploadHeldThenRejected(uploadSent, releaseUpload, pings, rejectFirst: true), tokens);
		IRestClient client = provider.GetRequiredService<IRestClient>();

		Task<RestResponse> upload = client.SendAsync(new SecuredUploadRequest(new RestResponseCompositionTests.UnknownLengthStream([1])));
		await uploadSent.Task.WaitAsync(Patience);              // token-1 is cached
		var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		tokens.RefreshGate = hold.Task;
		Task<RestResponse> ping = client.SendAsync(new SecuredPingRequest());
		await tokens.RefreshEntered.Task.WaitAsync(Patience);   // A's forced fetch is in flight
		releaseUpload.SetResult();
		using (RestResponse rejected = await upload.WaitAsync(Patience))
		{
			Assert.Equal(HttpStatusCode.Unauthorized, rejected.Result.StatusCode);   // token-1 rejected
		}

		hold.SetResult();
		using (RestResponse resent = await ping.WaitAsync(Patience))
		{
			Assert.Equal(HttpStatusCode.NoContent, resent.Result.StatusCode);
		}

		using RestResponse next = await client.SendAsync(new SecuredPingRequest()).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, next.Result.StatusCode);
		Assert.Equal(["token-1", "token-2", "token-2"], pings);
		Assert.Equal(2, tokens.Calls);
		Assert.Equal(1, tokens.Refreshes);
	}

	// The upload (PUT) signals it was sent, waits for its release, and is answered 401; a ping is recorded and answered
	// 204, or 401 when it carries token-1 and rejectFirst is set.
	private static RestClientBehaviourTests.StubHandler UploadHeldThenRejected(
		TaskCompletionSource uploadSent,
		TaskCompletionSource releaseUpload,
		System.Collections.Concurrent.ConcurrentQueue<string?> pings,
		bool rejectFirst) => new(async (request, _) =>
	{
		if (request.Method == HttpMethod.Put)
		{
			uploadSent.SetResult();
			await releaseUpload.Task;
			return new HttpResponseMessage(HttpStatusCode.Unauthorized);
		}

		string? token = request.Headers.Authorization?.Parameter;
		pings.Enqueue(token);
		return new HttpResponseMessage(rejectFirst && token == "token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent);
	});

	[Fact] // C3 + C4: a seekable stream body is sent again in full with the new token after a 401
	public async Task Unauthorized_WithASeekableBody_ResendsTheWholeBody()
	{
		var tokens = new TokenState();
		var seen = new List<(string? Token, byte[] Body)>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler(async (request, token) =>
		{
			seen.Add((request.Headers.Authorization?.Parameter, await ReadBodyAsync(request, token)));
			return new HttpResponseMessage(seen.Count == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent);
		}), tokens);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new SecuredUploadRequest(new MemoryStream([1, 2, 3]))).WaitAsync(Patience);

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(["token-1", "token-2"], seen.Select(send => send.Token));
		Assert.All(seen, send => Assert.Equal([1, 2, 3], send.Body));
		Assert.Equal(1, tokens.Refreshes);
	}

	[Fact] // C3 + C4 + C6 + C12 + resilience: a keyed POST answered 503, then 401, then 201
	public async Task KeyedSecuredPost_RetriedThenRenewed_KeepsItsKeyBodyAndCorrelation()
	{
		var tokens = new TokenState();
		var seen = new List<(string? Token, string? Key, string? Correlation, byte[] Body)>();
		using ServiceProvider provider = Build(new RestClientBehaviourTests.StubHandler(async (request, token) =>
		{
			seen.Add((
				request.Headers.Authorization?.Parameter,
				request.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? keys) ? Assert.Single(keys) : null,
				request.Headers.TryGetValues("X-Correlation-Id", out IEnumerable<string>? ids) ? Assert.Single(ids) : null,
				await ReadBodyAsync(request, token)));
			return new HttpResponseMessage(seen.Count switch
			{
				1 => HttpStatusCode.ServiceUnavailable,
				2 => HttpStatusCode.Unauthorized,
				_ => HttpStatusCode.Created
			});
		}), tokens, resilience: options =>
		{
			options.Timeout = Timeout.InfiniteTimeSpan;
			options.Retry = new RestRetryOptions
			{
				MaxRetryAttempts = 2, Delay = TimeSpan.Zero, JitterFactor = 0, IdempotencyKeyHeader = "Idempotency-Key"
			};
		});

		using (new AsyncLocalCorrelationContextAccessor().BeginScope(new CorrelationContext { CorrelationId = "corr-1" }))
		{
			using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
				new SecuredPostStreamRequest(new MemoryStream([1, 2, 3]))).WaitAsync(Patience);

			Assert.Equal(HttpStatusCode.Created, response.Result.StatusCode);
		}

		Assert.Equal(3, seen.Count);
		Assert.Equal(["token-1", "token-1", "token-2"], seen.Select(send => send.Token));
		Assert.True(Guid.TryParse(seen[0].Key, out _));
		Assert.All(seen, send => Assert.Equal(seen[0].Key, send.Key));
		Assert.All(seen, send => Assert.Equal("corr-1", send.Correlation));
		Assert.All(seen, send => Assert.Equal([1, 2, 3], send.Body));
		Assert.Equal(1, tokens.Refreshes);
	}

	[Theory] // C3 + C11: a token provider that throws while the request is sent gives a failure result, never a throw
	[InlineData(false)]
	[InlineData(true)]
	public async Task TokenProviderThrowing_WhileSending_IsAFailureResult(bool argumentException)
	{
		var tokens = new TokenState
		{
			FaultOn = 1,
			Fault = argumentException
				? () => new ArgumentException("The token request is invalid.")
				: () => new InvalidOperationException("The token endpoint is down.")
		};
		using ServiceProvider provider = Build(Capture(_ => { }), tokens);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new SecuredPingRequest())
			.WaitAsync(Patience);

		// Not composing: ExceptionExtensions.GetHttpStatusCode maps both to 500.
		Assert.True(response.Result.IsFailure);
		Assert.Equal(HttpStatusCode.InternalServerError, response.Result.StatusCode);
		Assert.IsType(argumentException ? typeof(ArgumentException) : typeof(InvalidOperationException), response.Result.Exception);
	}

	// Reads the body as the transport does (SerializeToStreamAsync), without buffering it in the content.
	private static async Task<byte[]> ReadBodyAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		using var body = new MemoryStream();
		await request.Content!.CopyToAsync(body, cancellationToken);
		return body.ToArray();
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
		Action<IServiceCollection>? services = null,
		Action<RestClientOptions>? resilience = null)
	{
		var collection = new ServiceCollection();
		collection.AddXRestRequestComposers().AddXRestResponseComposers();
		collection.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		collection.AddSingleton(clock ?? TimeProvider.System);
		services?.Invoke(collection);
		void ConfigureClient(IServiceProvider _, HttpClient http)
		{
			http.BaseAddress = new Uri("http://stub/");
			configure?.Invoke(http);
		}

		IHttpClientBuilder client;
		if (resilience is not null)
		{
			collection.Configure(resilience);
			client = collection.AddXRestClientWithResilience(ConfigureClient);
		}
		else
		{
			client = collection.AddXRestClient(ConfigureClient);
		}

		_ = client.ConfigurePrimaryHttpMessageHandler(() => handler);

		// After the resilience handler: the token handler is inside it, so each attempt asks for the current token.
		if (tokens is not null)
		{
			collection.AddSingleton(tokens);
			client.AddXRestTokenProvider<CountingTokenProvider>();
		}

		return collection.BuildServiceProvider();
	}

	// A bound on every wait: a broken rule fails the test instead of hanging it.
	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

	private static RestClientBehaviourTests.StubHandler Capture(Action<HttpRequestMessage> see) => new((request, _) =>
	{
		see(request);
		return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
	});

	public sealed class TokenState
	{
		public TimeSpan? Lifetime { get; init; }

		public Task Gate { get; set; } = Task.CompletedTask;

		/// <summary>What a renewal (<see cref="RestTokenContext.ForceRefresh"/>) waits for.</summary>
		public Task RefreshGate { get; set; } = Task.CompletedTask;

		/// <summary>The call (1-based) that throws, as a token endpoint that is down; 0 for none.</summary>
		public int FaultOn { get; init; }

		/// <summary>The exception the faulting call throws; an <see cref="InvalidOperationException"/> when not
		/// set.</summary>
		public Func<Exception>? Fault { get; init; }

		/// <summary>Set when the provider is first called.</summary>
		public TaskCompletionSource Entered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		/// <summary>Set when a renewal starts waiting for <see cref="RefreshGate"/>.</summary>
		public TaskCompletionSource RefreshEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public int Calls;

		public int Refreshes;
	}

	public sealed class CountingTokenProvider(TokenState state, TimeProvider clock) : IRestTokenProvider
	{
		public async ValueTask<RestToken> GetTokenAsync(RestTokenContext context, CancellationToken cancellationToken)
		{
			_ = state.Entered.TrySetResult();
			await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
			int call = Interlocked.Increment(ref state.Calls);
			if (call == state.FaultOn)
			{
				throw state.Fault?.Invoke() ?? new InvalidOperationException("The token endpoint is down.");
			}

			if (context.ForceRefresh)
			{
				_ = Interlocked.Increment(ref state.Refreshes);
				_ = state.RefreshEntered.TrySetResult();
				await state.RefreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
			}

			return new RestToken(context.Scheme, $"token-{call}", state.Lifetime is { } lifetime ? clock.GetUtcNow() + lifetime : null);
		}
	}

	private sealed class DisposalSignalResponse(HttpStatusCode status, Action disposed) : HttpResponseMessage(status)
	{
		private int _disposed;

		protected override void Dispose(bool disposing)
		{
			if (Interlocked.Exchange(ref _disposed, 1) == 0)
			{
				disposed();
			}

			base.Dispose(disposing);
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

	[RestPost("/secure/payments", BodyFormat = RestSettings.BodyFormat.Stream, IsSecured = true)]
	public sealed partial class SecuredPostStreamRequest(Stream body) : IRestStream
	{
		public Stream GetStream() => body;
	}
}
