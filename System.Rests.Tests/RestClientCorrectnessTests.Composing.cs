using System.Net;
using System.Text;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>C11: the message takes the client's version defaults; a result body in another charset is transcoded;
/// a programming error raised while the request is composed is thrown, anything after it is a result.</summary>
public sealed partial class RestClientCorrectnessTests
{
	[Fact]
	public async Task Message_TakesTheClientsDefaultVersionAndPolicy()
	{
		HttpRequestMessage? sent = null;
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler((request, _) =>
			{
				sent = request;
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
			}),
			configureServices: services => services.ConfigureHttpClientDefaults(http =>
				http.ConfigureHttpClient(client =>
				{
					client.DefaultRequestVersion = HttpVersion.Version20;
					client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
				})));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(HttpVersion.Version20, sent!.Version);
		Assert.Equal(HttpVersionPolicy.RequestVersionOrHigher, sent.VersionPolicy);
	}

	[Fact]
	public async Task ResultBody_InAnotherCharset_IsTranscoded()
	{
		byte[] body = Encoding.Latin1.GetBytes("""{"name":"Café"}""");
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ =>
			new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new ByteArrayContent(body)
				{
					Headers = { ContentType = new("application/json") { CharSet = "iso-8859-1" } },
				},
			}));

		using RestResponse response = await SendAsync(provider, new GetItemRequest());

		Assert.Equal(new Item("Café"), response.Result.GetObjectValue());
	}

	[Fact] // with C1
	public async Task EmptyPathValue_IsThrown_AndNothingIsSent()
	{
		int sends = 0;
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ =>
		{
			sends++;
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));

		ArgumentException exception = await Assert.ThrowsAsync<ArgumentException>(
			() => SendAsync(provider, new ItemByIdRequest("")));

		Assert.Contains(nameof(ItemByIdRequest), exception.Message, StringComparison.Ordinal);
		Assert.Equal(0, sends);
	}

	[Fact] // with C1
	public async Task PlaceholderLeftInThePath_IsThrown_AndNothingIsSent()
	{
		int sends = 0;
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ =>
		{
			sends++;
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => SendAsync(provider, RestRequestBuilder.Create().Get("/items/{id}").Build()));

		Assert.Contains("{id}", exception.Message, StringComparison.Ordinal);
		Assert.Equal(0, sends);
	}

	[Fact] // after composition an ArgumentException is a failure result, with the status of B's map (B4): 500
	public async Task ArgumentExceptionFromTheTransport_IsA500Result()
	{
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(
			(Func<CancellationToken, HttpResponseMessage>)(
				_ => throw new ArgumentException("A handler rejected the request."))));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(HttpStatusCode.InternalServerError, response.Result.StatusCode);
		Assert.IsType<ArgumentException>(response.Result.Exception);
	}

	[Theory] // an interceptor runs while the request is composed: its programming error is thrown, nothing is sent
	[InlineData(true)]
	[InlineData(false)]
	public async Task InterceptorThrowing_IsThrown_AndNothingIsSent(bool argument)
	{
		int sends = 0;
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler(_ =>
			{
				sends++;
				return new HttpResponseMessage(HttpStatusCode.OK);
			}),
			configureServices: services =>
				services.AddSingleton<IRestRequestInterceptor>(new ThrowingInterceptor(argument)));

		Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => SendAsync(provider, new PingRequest()));

		Assert.IsType(argument ? typeof(ArgumentException) : typeof(InvalidOperationException), exception);
		Assert.Equal(0, sends);
	}

	private sealed class ThrowingInterceptor(bool argument) : IRestRequestInterceptor
	{
		public ValueTask<RestResponse?> InterceptAsync(
			RestRequestContext context, CancellationToken cancellationToken = default) =>
			throw (argument
				? new ArgumentException("The interceptor rejected it.")
				: new InvalidOperationException("The interceptor rejected it."));
	}

	[RestGet("/items/{id}", Location = RestSettings.Location.Path)]
	public sealed partial record ItemByIdRequest(string Id) : IRestPathString
	{
		public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = Id };
	}
}
