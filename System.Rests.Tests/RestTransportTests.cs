using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Rests.Tests;

/// <summary>Responses stream from the transport; results deserialize from the body; logging reads only what it logs.</summary>
public sealed class RestTransportTests
{
	[Fact]
	public async Task BinaryResponse_IsNotBufferedBeforeTheCallerReads()
	{
		byte[] bytes = [1, 2, 3, 4];
		RestResponseCompositionTests.UnknownLengthStream body = new(bytes);
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(body) { Headers = { ContentType = new("application/octet-stream") } }
			})));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(0, body.Reads);
		Stream stream = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		using var copy = new MemoryStream();
		await stream.CopyToAsync(copy);
		Assert.Equal(bytes, copy.ToArray());
	}

	[Fact]
	public async Task ResultRequest_UnreadableJsonOn200_Is502()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK, "<html>"u8.ToArray(), "text/html"));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.False(response.Result.IsSuccess);
		Assert.Equal(HttpStatusCode.BadGateway, response.Result.StatusCode);
		Assert.IsAssignableFrom<JsonException>(response.Result.Exception);
	}

	[Fact]
	public async Task ResultRequest_EmptyBodyOfUnknownLength_HasNoValue()
	{
		IRestClient client = RestClientBehaviourTests.Client(RestResponseCompositionTests.Respond(HttpStatusCode.OK));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Null(response.Result.GetObjectValue());
	}

	[Fact]
	public async Task FailureBody_IsCappedInTheExceptionMessage()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.BadRequest, Encoding.UTF8.GetBytes(new string('x', 1000)), "text/plain"),
			configure: services => services.Configure<RestClientOptions>(options => options.Logging.MaxLoggedBodyLength = 10));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.DoesNotContain(new string('x', 11), response.Result.Exception!.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task RequestBodyLogging_WithLoggingDisabled_DoesNotReadTheBody()
	{
		RestResponseCompositionTests.UnknownLengthStream upload = new([1, 2, 3]);
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK),
			configure: services => services.Configure<RestClientOptions>(options =>
			{
				options.Logging.EnableLogging = false;
				options.Logging.LogRequestBody = true;
			}));

		await client.SendAsync(new UploadRequest(upload));

		Assert.Equal(0, upload.Reads);
	}

	[Fact]
	public async Task ResponseBodyLogging_LogsAndStillComposes()
	{
		var logger = new CapturingLogger();
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK, """{"Id":7}"""u8.ToArray(), "application/json"),
			configure: services => services
				.AddSingleton<ILogger<RestClient>>(logger)
				.Configure<RestClientOptions>(options => options.Logging.LogResponseBody = true));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.Equal(new Row(7), response.Result.GetObjectValue());
		Assert.Contains(logger.Messages, message => message.Contains("{\"Id\":7}", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ToRestResponseValidated_TakesTheResponseOver()
	{
		byte[] bytes = [5, 6];
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			var message = new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(new RestResponseCompositionTests.UnknownLengthStream(bytes))
				{
					Headers = { ContentType = new("application/octet-stream") }
				}
			};
			message.Headers.Add("X-Probe", "1");
			return Task.FromResult(message);
		}));

		RestResponse response = await client.SendAsync(new PingByIdRequest());
		using RestResponse<Stream> typed = response.ToRestResponseValidated<Stream>();
		response.Dispose();

		using var copy = new MemoryStream();
		await typed.Result.Value!.CopyToAsync(copy);
		Assert.Equal(bytes, copy.ToArray());
		Assert.Equal("1", Assert.Single(typed.Headers!.GetValues("X-Probe")));
	}

	[Fact] // C8: the client passes its options to the composers
	public async Task ClientOptions_ForwardTheirHeaders()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) =>
			{
				var message = new HttpResponseMessage(HttpStatusCode.NoContent);
				message.Headers.Add("X-Request-Charge", "3");
				return Task.FromResult(message);
			}),
			configure: services => services.Configure<RestClientOptions>(options => options.ForwardedResponseHeaders = ["X-Request-Charge"]));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal("3", response.Result.Headers["X-Request-Charge"]!.Values.ToString());
	}

	[Fact] // A transport failure while reading the body is a 502
	public async Task ResultRequest_BodyReadFailure_Is502()
	{
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(new FailingStream()) { Headers = { ContentType = new("application/json") } }
			})));

		RestResponse response = await client.SendAsync(new GetRowRequest());

		Assert.Equal(HttpStatusCode.BadGateway, response.Result.StatusCode);
	}

	[Fact] // A binary download is neither buffered nor logged as text
	public async Task ResponseBodyLogging_SkipsBinaryBodies()
	{
		var logger = new CapturingLogger();
		RestResponseCompositionTests.UnknownLengthStream body = new([1, 2, 3]);
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StreamContent(body) { Headers = { ContentType = new("application/pdf") } }
			})),
			configure: services => services
				.AddSingleton<ILogger<RestClient>>(logger)
				.Configure<RestClientOptions>(options => options.Logging.LogResponseBody = true));

		using RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(0, body.Reads);
		Assert.DoesNotContain(logger.Messages, message => message.StartsWith("Response body", StringComparison.Ordinal));
	}

	[Fact] // HttpClient.MaxResponseContentBufferSize bounds what is buffered
	public async Task MaxResponseContentBufferSize_StillApplies()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK, Encoding.UTF8.GetBytes(new string('x', 100)), "text/plain"),
			configure: services => services.ConfigureHttpClientDefaults(http =>
				http.ConfigureHttpClient(client => client.MaxResponseContentBufferSize = 10)));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.False(response.Result.IsSuccess);
	}

	private sealed class FailingStream : Stream
	{
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new IOException("connection reset");
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
			ValueTask.FromException<int>(new IOException("connection reset"));
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	[Fact] // C7: a query can carry identifiers, search terms or keys: it is not logged unless asked for
	public async Task SendingEntry_LogsTheUriWithoutItsQuery_UnlessLogQueryString()
	{
		var hidden = new CapturingLogger();
		var shown = new CapturingLogger();
		IRestClient withoutQuery = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK),
			configure: services => services.AddSingleton<ILogger<RestClient>>(hidden));
		IRestClient withQuery = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK),
			configure: services => services
				.AddSingleton<ILogger<RestClient>>(shown)
				.Configure<RestClientOptions>(options => options.Logging.LogQueryString = true));

		using RestResponse first = await withoutQuery.SendAsync(new QueryLoggingRequest("secret"));
		using RestResponse second = await withQuery.SendAsync(new QueryLoggingRequest("secret"));

		string sending = Assert.Single(hidden.Messages, message => message.StartsWith("Sending", StringComparison.Ordinal));
		Assert.Contains("/search", sending, StringComparison.Ordinal);
		Assert.DoesNotContain("secret", sending, StringComparison.Ordinal);
		Assert.Contains(shown.Messages, message =>
			message.StartsWith("Sending", StringComparison.Ordinal) && message.Contains("q=secret", StringComparison.Ordinal));
	}

	[Fact] // the fragment never reaches the server and is no part of what is logged either
	public async Task SendingEntry_LogsTheUriWithoutItsFragmentAndQuery()
	{
		var logger = new CapturingLogger();
		IRestClient client = RestClientBehaviourTests.Client(
			RestResponseCompositionTests.Respond(HttpStatusCode.OK),
			configure: services => services.AddSingleton<ILogger<RestClient>>(logger));

		using RestResponse response = await client.SendAsync(new FragmentLoggingRequest("secret"));

		string sending = Assert.Single(logger.Messages, message => message.StartsWith("Sending", StringComparison.Ordinal));
		Assert.Contains("/page", sending, StringComparison.Ordinal);
		Assert.DoesNotContain("section", sending, StringComparison.Ordinal);
		Assert.DoesNotContain("secret", sending, StringComparison.Ordinal);
	}

	private sealed class CapturingLogger : ILogger<RestClient>
	{
		public List<string> Messages { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Messages.Add(formatter(state, exception));
	}
}

[RestGet("/row")]
public sealed partial class GetRowRequest : IRestRequestResult<Row>;

[RestPost("/upload", BodyFormat = RestSettings.BodyFormat.Stream)]
public sealed partial class UploadRequest(Stream body) : IRestStream
{
	public Stream GetStream() => body;
}

[RestGet("/search")]
public sealed partial class QueryLoggingRequest(string term) : IRestQueryString
{
	public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?> { ["q"] = term };
}

[RestGet("/page#section")]
public sealed partial class FragmentLoggingRequest(string term) : IRestQueryString
{
	public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?> { ["q"] = term };
}
