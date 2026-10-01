using System.Net;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>R2: an interceptor abort is a client-side cancellation (499), and it stops the pipeline.</summary>
public sealed class RestInterceptorTests
{
	[Fact]
	public async Task Abort_Is499_AndLaterInterceptorsDoNotRun()
	{
		var counter = new Counter();
		int sends = 0;
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				sends++;
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
			}),
			configure: services => services
				.AddSingleton(counter)
				.AddXRestRequestInterceptor<Aborting>()
				.AddXRestRequestInterceptor<Recording>());

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal((HttpStatusCode)499, response.Result.StatusCode);
		Assert.IsType<OperationCanceledException>(response.Result.Exception);
		Assert.Equal(0, counter.Calls);
		Assert.Equal(0, sends);
	}

	[Fact]
	public void ResponseContext_IsSealed() => Assert.True(typeof(RestResponseContext).IsSealed);

	public sealed class Counter
	{
		public int Calls { get; set; }
	}

	private sealed class Aborting : IRestRequestInterceptor
	{
		public int Order => 0;

		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			context.IsAborted = true;
			return ValueTask.CompletedTask;
		}
	}

	private sealed class Recording(Counter counter) : IRestRequestInterceptor
	{
		public int Order => 1;

		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			counter.Calls++;
			return ValueTask.CompletedTask;
		}
	}
}
