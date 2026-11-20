using System.IO.Compression;
using System.Net;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Rests.Tests;

/// <summary>
/// .NET 11 compressed request contents: a request whose attribute sets <see cref="RestAttribute.ContentEncoding"/> is
/// sent compressed with the matching Content-Encoding, keeps its content type, can be sent again by a retry, and is logged
/// uncompressed.
/// </summary>
public sealed class RestRequestCompressionTests
{
	private const string Json = """{"Id":3}""";

	public static TheoryData<CompressedRowRequestBase, string> Encoded() => new()
	{
		{ new GZipRowRequest(), "gzip" },
		{ new BrotliRowRequest(), "br" },
		{ new ZstandardRowRequest(), "zstd" },
	};

	[Theory]
	[MemberData(nameof(Encoded))]
	public async Task EncodedRequest_IsSentCompressed_WithItsContentType(CompressedRowRequestBase request, string encoding)
	{
		(string? contentEncoding, string? contentType, string body) sent = default;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(async (message, token) =>
		{
			sent = (
				string.Join(",", message.Content!.Headers.ContentEncoding),
				message.Content.Headers.ContentType?.MediaType,
				await DecompressAsync(message.Content, token));
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));

		using RestResponse response = await client.SendAsync((IRestRequest)request);

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal(encoding, sent.contentEncoding);
		Assert.Equal("application/json", sent.contentType);
		Assert.Equal(Json, sent.body);
	}

	[Fact]
	public async Task RequestWithoutEncoding_IsSentAsItIs()
	{
		string? contentEncoding = "unset";
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((message, _) =>
		{
			contentEncoding = string.Join(",", message.Content!.Headers.ContentEncoding);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}));

		using RestResponse response = await client.SendAsync(new CreateRowRequest());

		Assert.Equal(string.Empty, contentEncoding);
	}

	[Fact]
	public async Task CompressedBody_IsSentAgainByARetry()
	{
		List<string> bodies = [];
		using ServiceProvider provider = RestResilienceTests.ResilientClient(new RestClientBehaviourTests.StubHandler(async (message, token) =>
		{
			bodies.Add(await DecompressAsync(message.Content!, token));
			return new HttpResponseMessage(bodies.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
		}), options => options.Retry = new RestRetryOptions
		{
			// A POST is retried with an idempotency key, which is sent only for a body that can be sent again.
			MaxRetryAttempts = 2,
			Delay = TimeSpan.Zero,
			JitterFactor = 0,
			IdempotencyKeyHeader = "Idempotency-Key",
		});

		using RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new GZipRowRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		Assert.Equal([Json, Json], bodies);
	}

	[Fact]
	public async Task CompressedBody_IsLoggedUncompressed()
	{
		var logs = new List<string>();
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler(static _ => new HttpResponseMessage(HttpStatusCode.OK)),
			configure: services => services
				.AddLogging(logging => logging.AddProvider(new ListLoggerProvider(logs)).SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Trace))
				.Configure<RestClientOptions>(options => options.Logging.LogRequestBody = true));

		using RestResponse response = await client.SendAsync(new GZipRowRequest());

		Assert.Contains(logs, line => line.Contains(Json, StringComparison.Ordinal));
	}

	private static async Task<string> DecompressAsync(HttpContent content, CancellationToken cancellationToken)
	{
		// Serialized as the transport serializes it, once per send (ReadAsStreamAsync would read a cached stream once).
		await using MemoryStream compressed = new();
		await content.CopyToAsync(compressed, cancellationToken);
		compressed.Position = 0;
		await using Stream decompressed = string.Join(",", content.Headers.ContentEncoding) switch
		{
			"gzip" => new GZipStream(compressed, CompressionMode.Decompress),
			"br" => new BrotliStream(compressed, CompressionMode.Decompress),
			"zstd" => new ZstandardStream(compressed, CompressionMode.Decompress),
			var other => throw new InvalidOperationException($"Unexpected encoding '{other}'."),
		};
		using var reader = new StreamReader(decompressed);
		return await reader.ReadToEndAsync(cancellationToken);
	}

	private sealed class ListLoggerProvider(List<string> lines) : Microsoft.Extensions.Logging.ILoggerProvider
	{
		public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new ListLogger(lines);

		public void Dispose()
		{
		}

		private sealed class ListLogger(List<string> lines) : Microsoft.Extensions.Logging.ILogger
		{
			public IDisposable? BeginScope<TState>(TState state)
				where TState : notnull => null;

			public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

			public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
			{
				lock (lines)
				{
					lines.Add(formatter(state, exception));
				}
			}
		}
	}
}

public abstract class CompressedRowRequestBase : IRestString
{
	public object GetStringContent() => new Row(3);
}

[RestPost("/rows", ContentEncoding = RestSettings.ContentEncoding.GZip)]
public sealed partial class GZipRowRequest : CompressedRowRequestBase;

[RestPost("/rows", ContentEncoding = RestSettings.ContentEncoding.Brotli)]
public sealed partial class BrotliRowRequest : CompressedRowRequestBase;

[RestPost("/rows", ContentEncoding = RestSettings.ContentEncoding.Zstandard)]
public sealed partial class ZstandardRowRequest : CompressedRowRequestBase;
