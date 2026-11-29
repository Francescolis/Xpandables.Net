using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Polly.CircuitBreaker;
using Polly.Timeout;

namespace System.Rests.Tests;

/// <summary>Resilience rejections are not server answers, and the server's Retry-After is honoured.</summary>
public sealed class RestResilienceTests
{
	[Fact]
	public async Task AttemptTimeout_Is504()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => throw new TimeoutRejectedException()));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.GatewayTimeout, response.Result.StatusCode);
	}

	[Fact]
	public async Task OpenCircuit_Is503()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => throw new BrokenCircuitException()));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
	}

	[Theory]
	[InlineData(0d)]
	[InlineData(0.2d)]
	public async Task RetryAfter_OverridesTheBackOff(double jitter)
	{
		int calls = 0;
		var handler = new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			calls++;
			HttpResponseMessage response = calls == 1
				? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
				: new HttpResponseMessage(HttpStatusCode.OK);
			if (calls == 1)
			{
				response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
			}

			return Task.FromResult(response);
		});

		var services = new ServiceCollection();
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.Configure<RestClientOptions>(options =>
		{
			options.Timeout = TimeSpan.FromSeconds(10);
			options.Retry = new RestRetryOptions
			{
				Delay = TimeSpan.FromSeconds(30),
				MaxDelay = TimeSpan.FromSeconds(30),
				UseExponentialBackoff = false,
				JitterFactor = jitter
			};
		});
		services.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		using ServiceProvider provider = services.BuildServiceProvider();

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task NonRetriedMethod_IsNotCutByTheDerivedAttemptTimeout()
	{
		// Timeout 4 s with 3 retries: a retried method gets 1 s per attempt. A POST is never retried: it keeps the 4 s.
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			await Task.Delay(TimeSpan.FromSeconds(2), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(4);
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new UploadPingRequest());

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
	}

	[Fact]
	public async Task KeyedPostWithANonReplayableBody_IsNotCutByTheDerivedAttemptTimeout()
	{
		// The key header makes a POST a retried method, but a body that cannot be sent again is never retried: one attempt, the whole budget.
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			await Task.Delay(TimeSpan.FromSeconds(2), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(4);
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0, IdempotencyKeyHeader = "Idempotency-Key" };
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new KeyedPostStreamRequest(new RestResponseCompositionTests.UnknownLengthStream([1])));

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
	}

	[Fact]
	public async Task RetriedMethod_IsCutByTheDerivedAttemptTimeout()
	{
		int calls = 0;
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			calls++;
			// Far past the 1 s attempt timeout (4 s over 4 attempts): with a margin of one second, a busy machine could
			// run the end of the delay before the cancellation and answer OK.
			await Task.Delay(TimeSpan.FromSeconds(30), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(4);
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.NotEqual(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.True(calls > 1);
	}

	[Fact]
	public async Task ExplicitPerAttemptTimeout_AppliesToEveryMethod()
	{
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			await Task.Delay(TimeSpan.FromSeconds(3), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(10);
			options.PerAttemptTimeout = TimeSpan.FromSeconds(1);
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new UploadPingRequest());

		Assert.Equal(HttpStatusCode.GatewayTimeout, response.Result.StatusCode);
	}

	[Fact] // C5: an open circuit is not hammered by the retry
	public async Task OpenCircuit_IsNotRetried()
	{
		int calls = 0;
		using ServiceProvider provider = ResilientClient(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				calls++;
				throw new BrokenCircuitException();
			}),
			options => options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 });

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal(1, calls);
	}

	[Fact] // C5: a Retry-After past the client's budget returns the server's answer, not a 408 after waiting in vain
	public async Task RetryAfterBeyondTheBudget_ReturnsTheResponse()
	{
		int calls = 0;
		using ServiceProvider provider = ResilientClient(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				calls++;
				var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
				response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
				return Task.FromResult(response);
			}),
			options =>
			{
				options.Timeout = TimeSpan.FromSeconds(5);
				options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
			});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.TooManyRequests, response.Result.StatusCode);
		Assert.Equal(1, calls);
		Assert.True(response.Result.Headers.ContainsKey("Retry-After"));
	}

	[Fact] // C5: a Retry-After date is measured against the injected clock
	public async Task RetryAfterDate_UsesTheInjectedClock()
	{
		DateTimeOffset now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

		// Past the 5 s budget by the fixed clock (the wall clock is years later): answered at once.
		int farCalls = await CountCallsAsync(now, now.AddSeconds(60));
		Assert.Equal(1, farCalls);

		// At the fixed clock's now: a zero delay, retried (the wall clock would see a date in the past too, so only
		// the far case separates the two; this one proves the retry still happens).
		int nearCalls = await CountCallsAsync(now, now);
		Assert.Equal(2, nearCalls);

		static async Task<int> CountCallsAsync(DateTimeOffset fixedNow, DateTimeOffset retryAt)
		{
			int calls = 0;
			using ServiceProvider provider = ResilientClient(
				new RestClientBehaviourTests.StubHandler((_, _) =>
				{
					calls++;
					if (calls > 1)
					{
						return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
					}

					var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
					response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAt);
					return Task.FromResult(response);
				}),
				options =>
				{
					options.Timeout = TimeSpan.FromSeconds(5);
					options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
				},
				services => services.AddSingleton<TimeProvider>(new FixedClock(fixedNow)));

			using RestResponse _ = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());
			return calls;
		}
	}

	[Fact] // C5: without a client timeout there is no budget to pass, so a long Retry-After is still retried (capped by MaxDelay)
	public async Task RetryAfter_WithAnInfiniteTimeout_IsStillRetried()
	{
		int calls = 0;
		using ServiceProvider provider = ResilientClient(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				calls++;
				if (calls > 1)
				{
					return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
				}

				var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
				response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(3600));
				return Task.FromResult(response);
			}),
			options =>
			{
				options.Timeout = Timeout.InfiniteTimeSpan;
				options.Retry = new RestRetryOptions
				{
					MaxRetryAttempts = 3,
					Delay = TimeSpan.Zero,
					MaxDelay = TimeSpan.FromMilliseconds(10),
					JitterFactor = 0
				};
			});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.Equal(2, calls);
	}

	private sealed class FixedClock(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	internal static ServiceProvider ResilientClient(HttpMessageHandler handler, Action<RestClientOptions> configure, Action<IServiceCollection>? register = null)
	{
		var services = new ServiceCollection();
		register?.Invoke(services);
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.Configure(configure);
		services.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		return services.BuildServiceProvider();
	}
}

/// <summary>A POST without body: a method that is never retried.</summary>
[RestPost("/upload")]
public sealed partial class UploadPingRequest : IRestRequest;
