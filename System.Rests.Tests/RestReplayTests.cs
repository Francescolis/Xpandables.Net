using System.Net;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>C4: a retry re-sends the body; one that can be read once only is never retried, whatever the method.</summary>
public sealed class RestReplayTests
{
	private static readonly Action<RestClientOptions> Retry = options =>
		options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };

	[Fact]
	public async Task NonSeekableStreamBody_IsNotRetried()
	{
		int attempts = 0;
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Reading(() => ++attempts), Retry);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new PutStreamRequest(new RestResponseCompositionTests.UnknownLengthStream([1, 2, 3])));

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal(1, attempts);
	}

	[Fact]
	public async Task SeekableStreamBody_IsRetried_AndSentWholeEachTime()
	{
		var bodies = new List<byte[]>();
		using ServiceProvider provider = RestResilienceTests.ResilientClient(new RestClientBehaviourTests.StubHandler(async (request, token) =>
		{
			using var sink = new MemoryStream();
			await request.Content!.CopyToAsync(sink, token);
			bodies.Add(sink.ToArray());
			return new HttpResponseMessage(bodies.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
		}), Retry);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new PutStreamRequest(new MemoryStream([1, 2, 3])));

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.Equal(2, bodies.Count);
		Assert.All(bodies, body => Assert.Equal([1, 2, 3], body));
	}

	[Fact]
	public async Task MultipartWithANonSeekablePart_IsNotRetried()
	{
		int attempts = 0;
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Reading(() => ++attempts), Retry);
		var multipart = new MultipartFormDataContent
		{
			{ new StringContent("a"), "text" },
			{ new StreamContent(new RestResponseCompositionTests.UnknownLengthStream([1])), "file", "file.bin" },
		};

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PutMultipartRequest(multipart));

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal(1, attempts);
	}

	[Fact]
	public async Task MultipartWithASeekableStreamPart_IsNotRetried()
	{
		// A part of a finished multipart body does not expose its stream: seekable or not, it is taken as read once.
		int attempts = 0;
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Reading(() => ++attempts), Retry);
		var multipart = new MultipartFormDataContent { { new StreamContent(new MemoryStream([1])), "file", "file.bin" } };

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PutMultipartRequest(multipart));

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal(1, attempts);
	}

	[Fact]
	public async Task MultipartOfBufferedParts_IsRetried()
	{
		int attempts = 0;
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Reading(() => ++attempts), Retry);
		var multipart = new MultipartFormDataContent { { new StringContent("a"), "text" }, { new ByteArrayContent([1]), "file", "file.bin" } };

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PutMultipartRequest(multipart));

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.Equal(2, attempts);
	}

	[Fact]
	public async Task SeekableStreamBody_ReplacedByAnInterceptor_IsNotRetried()
	{
		// The option holds the content the composer recorded; a body swapped in afterwards is not that one.
		int attempts = 0;
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Reading(() => ++attempts), Retry,
			services => services.AddSingleton<IRestRequestInterceptor, ReplacingBody>());

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(
			new PutStreamRequest(new MemoryStream([1, 2, 3])));

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal(1, attempts);
	}

	[Fact]
	public async Task BufferedStringBody_IsRetried()
	{
		int attempts = 0;
		using ServiceProvider provider = RestResilienceTests.ResilientClient(Reading(() => ++attempts), Retry);

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PutRowRequest(7));

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.Equal(2, attempts);
	}

	private sealed class ReplacingBody : IRestRequestInterceptor
	{
		public ValueTask<RestResponse?> InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			context.Message.Content?.Dispose();
			context.Message.Content = new StreamContent(new MemoryStream([9, 9]));
			return default;
		}
	}

	// Reads the body as the transport does (serializing it again on every attempt), then answers 503 to the first attempt.
	private static RestClientBehaviourTests.StubHandler Reading(Func<int> attempt) => new(async (request, token) =>
	{
		int current = attempt();
		using var sink = new MemoryStream();
		await request.Content!.CopyToAsync(sink, token);
		return new HttpResponseMessage(current == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
	});
}

[RestPut("/rows", IsSecured = false)]
public sealed partial record PutRowRequest(int Id) : IRestString;

[RestPut("/files", BodyFormat = RestSettings.BodyFormat.Stream, IsSecured = false)]
public sealed partial class PutStreamRequest(Stream body) : IRestStream
{
	public Stream GetStream() => body;
}

[RestPut("/forms", BodyFormat = RestSettings.BodyFormat.Multipart, IsSecured = false)]
public sealed partial class PutMultipartRequest(MultipartFormDataContent content) : IRestMultipart
{
	public MultipartFormDataContent GetMultipartContent() => content;
}
