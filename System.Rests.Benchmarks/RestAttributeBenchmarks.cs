using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Benchmarks;

/// <summary>
/// Every attribute and every value or body interface, through the request the generator completes, against the same
/// request written on <see cref="HttpClient"/>. The setup sends each pair once and checks that the server receives the
/// same method, path, headers, content type and body from both.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class RestAttributeBenchmarks
{
	private static readonly MediaTypeHeaderValue Json = new("application/json") { CharSet = "utf-8" };
	private static readonly MediaTypeHeaderValue JsonPatch = new("application/json-patch+json") { CharSet = "utf-8" };
	private static readonly MediaTypeHeaderValue Octets = new("application/octet-stream");

	private ServiceProvider _provider = null!;
	private IRestClient _rest = null!;
	private HttpClient _native = null!;

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_provider = BenchClients.CreateProvider();
		_rest = _provider.GetRequiredService<IRestClient>();
		_native = BenchClients.Native(_provider);

		(string Name, Func<Task<HttpStatusCode>> Native, Func<Task<HttpStatusCode>> Library)[] pairs =
		[
			("PUT path and JSON body", NativePutAsync, RestPutAsync),
			("DELETE path", NativeDeleteAsync, RestDeleteAsync),
			("PATCH path and JSON Patch body", NativePatchAsync, RestPatchAsync),
			("HEAD", NativeHeadAsync, RestHeadAsync),
			("OPTIONS", NativeOptionsAsync, RestOptionsAsync),
			("TRACE", NativeTraceAsync, RestTraceAsync),
			("CONNECT", NativeConnectAsync, RestConnectAsync),
			("headers", NativeHeaderAsync, RestHeaderAsync),
			("cookie", NativeCookieAsync, RestCookieAsync),
			("basic authentication", NativeBasicAuthAsync, RestBasicAuthAsync),
			("byte array body", NativeBytesAsync, RestBytesAsync),
			("stream body", NativeStreamAsync, RestStreamAsync),
			("form URL-encoded body", NativeFormAsync, RestFormAsync),
			("multipart body", NativeMultipartAsync, RestMultipartAsync),
		];

		StubHandler.Capture = true;
		try
		{
			foreach ((string name, Func<Task<HttpStatusCode>> native, Func<Task<HttpStatusCode>> rest) in pairs)
			{
				HttpStatusCode nativeStatus = await native().ConfigureAwait(false);
				string nativeSeen = StubHandler.Last;
				HttpStatusCode restStatus = await rest().ConfigureAwait(false);
				string restSeen = StubHandler.Last;
				Console.WriteLine($"// {name}: {restSeen}");
				if (nativeStatus != HttpStatusCode.NoContent || restStatus != HttpStatusCode.NoContent || nativeSeen != restSeen)
				{
					throw new InvalidOperationException(
						$"The generated {name} request differs from the native one:\n  native ({nativeStatus}): {nativeSeen}\n  rest ({restStatus}): {restSeen}");
				}
			}
		}
		finally
		{
			StubHandler.Capture = false;
		}
	}

	[GlobalCleanup]
	public Task CleanupAsync() => _provider.DisposeAsync().AsTask();

	private async Task<HttpStatusCode> NativeAsync(HttpMethod method, string uri, HttpContent? content = null, Action<HttpRequestHeaders>? headers = null)
	{
		using var request = new HttpRequestMessage(method, new Uri(uri, UriKind.Relative)) { Content = content };
		headers?.Invoke(request.Headers);
		using HttpResponseMessage response = await _native.SendAsync(request).ConfigureAwait(false);
		return response.StatusCode;
	}

	private async Task<HttpStatusCode> RestAsync(IRestRequest request)
	{
		using RestResponse response = await _rest.SendAsync(request).ConfigureAwait(false);
		return response.Result.StatusCode;
	}

	private static ByteArrayContent Bytes(byte[] body, MediaTypeHeaderValue type)
	{
		var content = new ByteArrayContent(body);
		content.Headers.ContentType = type;
		return content;
	}

	// ---- Methods -------------------------------------------------------------------------------

	[BenchmarkCategory("Put"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativePutAsync() => NativeAsync(HttpMethod.Put, "/items/7",
		Bytes(JsonSerializer.SerializeToUtf8Bytes(new PutItemRequest(7, "Jane"), BenchJsonContext.Default.PutItemRequest), Json));

	[BenchmarkCategory("Put"), Benchmark]
	public Task<HttpStatusCode> RestPutAsync() => RestAsync(new PutItemRequest(7, "Jane"));

	[BenchmarkCategory("Delete"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeDeleteAsync() => NativeAsync(HttpMethod.Delete, "/items/7");

	[BenchmarkCategory("Delete"), Benchmark]
	public Task<HttpStatusCode> RestDeleteAsync() => RestAsync(new DeleteItemRequest(7));

	[BenchmarkCategory("Patch"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativePatchAsync() => NativeAsync(HttpMethod.Patch, "/items/7", Bytes(PatchBody(), JsonPatch));

	// Written on every call, as the library writes the operations of every request.
	private static byte[] PatchBody()
	{
		var body = new ArrayBufferWriter<byte>(128);
		using (var writer = new Utf8JsonWriter(body))
		{
			writer.WriteStartArray();
			writer.WriteStartObject();
			writer.WriteString("op"u8, "replace");
			writer.WriteString("path"u8, "/name");
			writer.WriteString("value"u8, "Jane");
			writer.WriteEndObject();
			writer.WriteStartObject();
			writer.WriteString("op"u8, "test");
			writer.WriteString("path"u8, "/version");
			writer.WriteNumber("value"u8, 2);
			writer.WriteEndObject();
			writer.WriteEndArray();
		}

		return body.WrittenSpan.ToArray();
	}

	[BenchmarkCategory("Patch"), Benchmark]
	public Task<HttpStatusCode> RestPatchAsync() => RestAsync(new PatchItemRequest(7));

	[BenchmarkCategory("Head"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeHeadAsync() => NativeAsync(HttpMethod.Head, "/items");

	[BenchmarkCategory("Head"), Benchmark]
	public Task<HttpStatusCode> RestHeadAsync() => RestAsync(new HeadItemsRequest());

	[BenchmarkCategory("Options"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeOptionsAsync() => NativeAsync(HttpMethod.Options, "/items");

	[BenchmarkCategory("Options"), Benchmark]
	public Task<HttpStatusCode> RestOptionsAsync() => RestAsync(new OptionsItemsRequest());

	[BenchmarkCategory("Trace"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeTraceAsync() => NativeAsync(HttpMethod.Trace, "/items");

	[BenchmarkCategory("Trace"), Benchmark]
	public Task<HttpStatusCode> RestTraceAsync() => RestAsync(new TraceItemsRequest());

	[BenchmarkCategory("Connect"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeConnectAsync() => NativeAsync(HttpMethod.Connect, "/items");

	[BenchmarkCategory("Connect"), Benchmark]
	public Task<HttpStatusCode> RestConnectAsync() => RestAsync(new ConnectItemsRequest());

	// ---- Locations -----------------------------------------------------------------------------

	[BenchmarkCategory("Header"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeHeaderAsync() => NativeAsync(HttpMethod.Get, "/items", headers: static headers =>
	{
		headers.Add("X-Tenant", "acme");
		headers.Add("X-Trace", "t-1");
	});

	[BenchmarkCategory("Header"), Benchmark]
	public Task<HttpStatusCode> RestHeaderAsync() => RestAsync(new HeaderItemsRequest());

	[BenchmarkCategory("Cookie"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeCookieAsync() =>
		NativeAsync(HttpMethod.Get, "/items", headers: static headers => headers.Add("Cookie", "session=abc; theme=dark"));

	[BenchmarkCategory("Cookie"), Benchmark]
	public Task<HttpStatusCode> RestCookieAsync() => RestAsync(new CookieItemsRequest());

	[BenchmarkCategory("BasicAuth"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeBasicAuthAsync() =>
		NativeAsync(HttpMethod.Get, "/items", headers: static headers => headers.Authorization = new AuthenticationHeaderValue("Basic", "dXNlcjpwYXNz"));

	[BenchmarkCategory("BasicAuth"), Benchmark]
	public Task<HttpStatusCode> RestBasicAuthAsync() => RestAsync(new BasicAuthItemsRequest());

	// ---- Body formats --------------------------------------------------------------------------

	[BenchmarkCategory("Bytes"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeBytesAsync() => NativeAsync(HttpMethod.Post, "/items", Bytes(AttributePayloads.Bytes, Octets));

	[BenchmarkCategory("Bytes"), Benchmark]
	public Task<HttpStatusCode> RestBytesAsync() => RestAsync(new BytesItemsRequest());

	[BenchmarkCategory("StreamBody"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeStreamAsync()
	{
		var content = new StreamContent(new MemoryStream(AttributePayloads.Bytes, writable: false));
		content.Headers.ContentType = Octets;
		return NativeAsync(HttpMethod.Post, "/items", content);
	}

	[BenchmarkCategory("StreamBody"), Benchmark]
	public Task<HttpStatusCode> RestStreamAsync() => RestAsync(new StreamItemsRequest());

	[BenchmarkCategory("Form"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeFormAsync() => NativeAsync(HttpMethod.Post, "/items", new FormUrlEncodedContent(AttributePayloads.Form));

	[BenchmarkCategory("Form"), Benchmark]
	public Task<HttpStatusCode> RestFormAsync() => RestAsync(new FormItemsRequest());

	[BenchmarkCategory("Multipart"), Benchmark(Baseline = true)]
	public Task<HttpStatusCode> NativeMultipartAsync() => NativeAsync(HttpMethod.Post, "/items", AttributePayloads.Multipart());

	[BenchmarkCategory("Multipart"), Benchmark]
	public Task<HttpStatusCode> RestMultipartAsync() => RestAsync(new MultipartItemsRequest());
}
