using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Results;
using System.Text.Json;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Benchmarks;

/// <summary>
/// The parts of a send, timed one by one without HTTP: the request message built by the factory against one built by
/// hand, the response composed by the factory against the JSON read by hand, the result and its typed copy, the client's
/// timeout source and the composers resolved per request.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class AnatomyBenchmarks
{
	private static readonly MediaTypeWithQualityHeaderValue AcceptJson = new("application/json");
	private static readonly MediaTypeHeaderValue Json = new("application/json") { CharSet = "utf-8" };
	private static readonly byte[] OneUser = JsonSerializer.SerializeToUtf8Bytes(new User(42, "user 42", "user42@example.com"), BenchJsonContext.Default.User);
	private static readonly User Value = new(42, "user 42", "user42@example.com");

	private ServiceProvider _provider = null!;
	private IRestRequestFactory _requests = null!;
	private IRestResponseFactory _responses = null!;
	private IRestAttributeProvider _attributes = null!;
	private readonly GetUserRequest _request = new(42);

	[GlobalSetup]
	public void Setup()
	{
		_provider = BenchClients.CreateProvider();
		_requests = _provider.GetRequiredService<IRestRequestFactory>();
		_responses = _provider.GetRequiredService<IRestResponseFactory>();
		_attributes = _provider.GetRequiredService<IRestAttributeProvider>();
	}

	[GlobalCleanup]
	public Task CleanupAsync() => _provider.DisposeAsync().AsTask();

	private static HttpResponseMessage OkJson()
	{
		var content = new ByteArrayContent(OneUser);
		content.Headers.ContentType = Json;
		return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
	}

	// ---- The request message ------------------------------------------------------------------

	[BenchmarkCategory("Request"), Benchmark(Baseline = true)]
	public int RequestByHand()
	{
		using var message = new HttpRequestMessage(HttpMethod.Get, new Uri($"/users/{42}", UriKind.Relative));
		message.Headers.Accept.Add(AcceptJson);
		return message.Headers.NonValidated.Count;
	}

	[BenchmarkCategory("Request"), Benchmark]
	public async Task<int> RequestByTheFactoryAsync()
	{
		RestRequestContext context = new()
		{
			Attribute = _attributes.GetRestAttribute(_request, _provider),
			Message = new(),
			Request = _request,
			IsAborted = false,
			Services = _provider,
		};
		using RestRequest request = await _requests.CreateRequestAsync(context).ConfigureAwait(false);
		return request.HttpRequestMessage.Headers.NonValidated.Count;
	}

	// ---- The response -------------------------------------------------------------------------

	[BenchmarkCategory("Response"), Benchmark(Baseline = true)]
	public async Task<User?> ResponseByHandAsync()
	{
		using HttpResponseMessage message = OkJson();
		return message.IsSuccessStatusCode ? await message.Content.ReadFromJsonAsync(BenchJsonContext.Default.User).ConfigureAwait(false) : null;
	}

	[BenchmarkCategory("Response"), Benchmark]
	public async Task<object?> ResponseByTheFactoryAsync()
	{
		using HttpResponseMessage message = OkJson();
		using RestResponse response = await _responses.CreateResponseAsync(new RestResponseContext
		{
			Request = _request,
			Message = message,
			Services = _provider,
		}).ConfigureAwait(false);
		return response.Result.GetObjectValue();
	}

	// ---- The result and its typed copy --------------------------------------------------------

	[BenchmarkCategory("Result"), Benchmark]
	public Result<User> ResultSuccess() => Result.Success(Value, HttpStatusCode.OK);

	[BenchmarkCategory("Result"), Benchmark]
	public User? ResultSuccessThenTyped()
	{
		using var response = new RestResponse { Version = HttpVersion.Version11, Result = Result.Success<object>(Value, HttpStatusCode.OK) };
		using RestResponse<User> typed = response.ToRestResponse<User>();
		return typed.Result.Value;
	}

	// ---- The client's own work around the exchange --------------------------------------------

	[BenchmarkCategory("Client"), Benchmark]
	public bool TimeoutSource()
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None);
		timeout.CancelAfter(TimeSpan.FromSeconds(30));
		return timeout.IsCancellationRequested;
	}

	[BenchmarkCategory("Client"), Benchmark]
	public int ComposersResolved()
	{
		IRestRequestComposer[] requestComposers = [.. _provider.GetServices<IRestRequestComposer>()];
		IRestResponseComposer[] responseComposers = [.. _provider.GetServices<IRestResponseComposer>()];
		IRestRequestInterceptor[] requestInterceptors = [.. _provider.GetServices<IRestRequestInterceptor>()];
		IRestResponseInterceptor[] responseInterceptors = [.. _provider.GetServices<IRestResponseInterceptor>()];
		return requestComposers.Length + responseComposers.Length + requestInterceptors.Length + responseInterceptors.Length;
	}
}
