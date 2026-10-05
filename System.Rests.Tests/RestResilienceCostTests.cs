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
using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// The resilience client adds a per-attempt timeout only when it limits something the client's own timeout does not: a
/// retry, or a configured <see cref="RestClientOptions.PerAttemptTimeout"/>.
/// </summary>
public sealed class RestResilienceCostTests
{
	private static ServiceProvider Provider(HttpMessageHandler handler, bool resilience, Action<RestClientOptions>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.Configure<RestClientOptions>(options =>
		{
			options.Timeout = TimeSpan.FromSeconds(10);
			configure?.Invoke(options);
		});
		IHttpClientBuilder client = resilience
			? services.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://stub/"))
			: services.AddXRestClient((_, http) => http.BaseAddress = new Uri("http://stub/"));
		client.ConfigurePrimaryHttpMessageHandler(() => handler);
		return services.BuildServiceProvider();
	}

	private static async Task<long> LeastCostAsync(IRestClient client)
	{
		long least = long.MaxValue;
		for (int send = 0; send < 8; send++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			Task<RestResponse> pending = client.SendAsync(new PingByIdRequest());
			long cost = GC.GetAllocatedBytesForCurrentThread() - before;

			// Measured only when sent on this thread, before returning.
			Assert.True(pending.IsCompleted);
			using RestResponse response = await pending;
			Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
			least = Math.Min(least, cost);
		}

		return least;
	}

	private static RestClientBehaviourTests.StubHandler NoContent() =>
		new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));

	[Fact]
	public async Task WithoutRetry_CostsLittleMoreThanThePlainClient()
	{
		using ServiceProvider plain = Provider(NoContent(), resilience: false);
		using ServiceProvider resilient = Provider(NoContent(), resilience: true);

		long plainCost = await LeastCostAsync(plain.GetRequiredService<IRestClient>());
		long resilientCost = await LeastCostAsync(resilient.GetRequiredService<IRestClient>());

		// The handler's own context (pooled, set into the request's options) remains: about 300 bytes, against 500 more
		// with a second timer for the client's own limit.
		Assert.True(resilientCost - plainCost <= 320, $"plain {plainCost}, resilient {resilientCost}");
	}

	[Fact]
	public async Task PerAttemptTimeout_WithoutRetry_StillLimitsTheAttempt()
	{
		var hanging = new RestClientBehaviourTests.StubHandler(async (_, token) =>
		{
			await Task.Delay(Timeout.Infinite, token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});
		using ServiceProvider provider = Provider(hanging, resilience: true, options => options.PerAttemptTimeout = TimeSpan.FromMilliseconds(50));

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.GatewayTimeout, response.Result.StatusCode);
	}

	[Fact]
	public async Task RetryWithoutPerAttemptTimeout_StillTimesOutEachAttempt()
	{
		int calls = 0;
		var firstHangs = new RestClientBehaviourTests.StubHandler(async (_, token) =>
		{
			if (Interlocked.Increment(ref calls) == 1)
			{
				await Task.Delay(Timeout.Infinite, token);
			}

			return new HttpResponseMessage(HttpStatusCode.NoContent);
		});

		// Two attempts in 2 seconds: one second each, the shortest attempt timeout.
		using ServiceProvider provider = Provider(firstHangs, resilience: true, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(2);
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 1, Delay = TimeSpan.Zero, MaxDelay = TimeSpan.FromMilliseconds(1), JitterFactor = 0 };
		});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task CircuitBreakerAlone_IsLimitedByTheClientTimeout()
	{
		var hanging = new RestClientBehaviourTests.StubHandler(async (_, token) =>
		{
			await Task.Delay(Timeout.Infinite, token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});
		using ServiceProvider provider = Provider(hanging, resilience: true, options =>
		{
			options.Timeout = TimeSpan.FromMilliseconds(200);
			options.CircuitBreaker = new RestCircuitBreakerOptions();
		});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
	}

	[Fact]
	public async Task Retry_TimesOutPerAttempt_AndRetries()
	{
		int calls = 0;
		var firstHangs = new RestClientBehaviourTests.StubHandler(async (_, token) =>
		{
			if (Interlocked.Increment(ref calls) == 1)
			{
				await Task.Delay(Timeout.Infinite, token);
			}

			return new HttpResponseMessage(HttpStatusCode.NoContent);
		});
		using ServiceProvider provider = Provider(firstHangs, resilience: true, options =>
		{
			options.PerAttemptTimeout = TimeSpan.FromMilliseconds(50);
			options.Retry = new RestRetryOptions { Delay = TimeSpan.Zero, MaxDelay = TimeSpan.FromMilliseconds(1), JitterFactor = 0 };
		});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.NoContent, response.Result.StatusCode);
		Assert.Equal(2, calls);
	}
}
