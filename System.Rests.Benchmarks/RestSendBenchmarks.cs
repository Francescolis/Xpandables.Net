using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Benchmarks;

/// <summary>
/// Each REST process through <see cref="IRestClient"/> against the same call written on <see cref="HttpClient"/>, both
/// over the same in-memory handler: what is measured is the client side alone.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class RestSendBenchmarks
{
	private static readonly IRestRequestResult<User> BuiltGetUser = RestRequestBuilder.Create<User>()
		.Get("/users/{id}")
		.WithPathParameter("id", "42")
		.Build();

	private static readonly MediaTypeHeaderValue Json = new("application/json") { CharSet = "utf-8" };

	private ServiceProvider _provider = null!;
	private ServiceProvider _resilientProvider = null!;
	private IRestClient _rest = null!;
	private IRestClient _resilient = null!;
	private HttpClient _native = null!;

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_provider = BenchClients.CreateProvider();
		_resilientProvider = BenchClients.CreateProvider(resilience: true);
		_rest = _provider.GetRequiredService<IRestClient>();
		_resilient = _resilientProvider.GetRequiredService<IRestClient>();
		_native = BenchClients.Native(_provider);

		// Each process once, checked, so that a benchmark measures a working call.
		Check((await RestGetObjectAsync().ConfigureAwait(false))?.Id == 42, "rest get");
		Check((await RestBuiltGetObjectAsync().ConfigureAwait(false))?.Id == 42, "rest built get");
		Check((await ResilientGetObjectAsync().ConfigureAwait(false))?.Id == 42, "resilient get");
		Check(await RestGetListAsync().ConfigureAwait(false) == 100, "rest list");
		Check((await RestPostAsync().ConfigureAwait(false))?.Id == 42, "rest post");
		Check(await RestStreamAsync().ConfigureAwait(false) == 100, "rest stream");
		Check(await RestNotFoundAsync().ConfigureAwait(false) == HttpStatusCode.NotFound, "rest not found");
		Check(await NativeNotFoundAsync().ConfigureAwait(false) == HttpStatusCode.NotFound, "native not found");
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _provider.DisposeAsync().ConfigureAwait(false);
		await _resilientProvider.DisposeAsync().ConfigureAwait(false);
	}

	private static void Check(bool condition, string what)
	{
		if (!condition)
		{
			throw new InvalidOperationException($"The {what} benchmark does not do what it measures.");
		}
	}

	// ---- GET an object, path parameter -------------------------------------------------------

	[BenchmarkCategory("GetObject"), Benchmark(Baseline = true)]
	public async Task<User?> NativeGetObjectAsync()
	{
		using HttpResponseMessage response = await _native.GetAsync(new Uri($"/users/{42}", UriKind.Relative)).ConfigureAwait(false);
		return response.IsSuccessStatusCode
			? await response.Content.ReadFromJsonAsync(BenchJsonContext.Default.User).ConfigureAwait(false)
			: null;
	}

	[BenchmarkCategory("GetObject"), Benchmark]
	public async Task<User?> RestGetObjectAsync()
	{
		using RestResponse<User> response = (await _rest.SendAsync(new GetUserRequest(42)).ConfigureAwait(false)).ToRestResponse<User>();
		return response.Result.IsSuccess ? response.Result.Value : null;
	}

	[BenchmarkCategory("GetObject"), Benchmark]
	public async Task<User?> RestBuiltGetObjectAsync()
	{
		using RestResponse<User> response = (await _rest.SendAsync(BuiltGetUser).ConfigureAwait(false)).ToRestResponse<User>();
		return response.Result.IsSuccess ? response.Result.Value : null;
	}

	[BenchmarkCategory("GetObject"), Benchmark]
	public async Task<User?> ResilientGetObjectAsync()
	{
		using RestResponse<User> response = (await _resilient.SendAsync(new GetUserRequest(42)).ConfigureAwait(false)).ToRestResponse<User>();
		return response.Result.IsSuccess ? response.Result.Value : null;
	}

	// ---- GET a list of 100, query string ------------------------------------------------------

	[BenchmarkCategory("GetList"), Benchmark(Baseline = true)]
	public async Task<int> NativeGetListAsync()
	{
		using HttpResponseMessage response = await _native.GetAsync(new Uri($"/users?page={1}&pageSize={100}", UriKind.Relative)).ConfigureAwait(false);
		User[]? users = response.IsSuccessStatusCode
			? await response.Content.ReadFromJsonAsync(BenchJsonContext.Default.UserArray).ConfigureAwait(false)
			: null;
		return users?.Length ?? 0;
	}

	[BenchmarkCategory("GetList"), Benchmark]
	public async Task<int> RestGetListAsync()
	{
		using RestResponse<User[]> response = (await _rest.SendAsync(new ListUsersRequest(1, 100)).ConfigureAwait(false)).ToRestResponse<User[]>();
		return response.Result.IsSuccess ? response.Result.Value?.Length ?? 0 : 0;
	}

	// ---- POST a JSON body, an object back -----------------------------------------------------

	[BenchmarkCategory("Post"), Benchmark(Baseline = true)]
	public async Task<User?> NativePostAsync()
	{
		var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(
			new CreateUserRequest("Jane", "jane@example.com"), BenchJsonContext.Default.CreateUserRequest));
		content.Headers.ContentType = Json;
		using HttpResponseMessage response = await _native.PostAsync(new Uri("/users", UriKind.Relative), content).ConfigureAwait(false);
		return response.IsSuccessStatusCode
			? await response.Content.ReadFromJsonAsync(BenchJsonContext.Default.User).ConfigureAwait(false)
			: null;
	}

	[BenchmarkCategory("Post"), Benchmark]
	public async Task<User?> RestPostAsync()
	{
		using RestResponse<User> response = (await _rest.SendAsync(new CreateUserRequest("Jane", "jane@example.com")).ConfigureAwait(false))
			.ToRestResponse<User>();
		return response.Result.IsSuccess ? response.Result.Value : null;
	}

	// ---- A streamed array of 100 --------------------------------------------------------------

	[BenchmarkCategory("Stream"), Benchmark(Baseline = true)]
	public async Task<int> NativeStreamAsync()
	{
		using HttpResponseMessage response = await _native.GetAsync(new Uri("/stream", UriKind.Relative), HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
		int count = 0;
		await foreach (User? _ in response.Content.ReadFromJsonAsAsyncEnumerable(BenchJsonContext.Default.User).ConfigureAwait(false))
		{
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Stream"), Benchmark]
	public async Task<int> RestStreamAsync()
	{
		using RestResponse response = await _rest.SendAsync(new StreamUsersRequest()).ConfigureAwait(false);
		int count = 0;
		if (response.Result.GetObjectValue() is IAsyncEnumerable<User?> users)
		{
			await foreach (User? _ in users.ConfigureAwait(false))
			{
				count++;
			}
		}

		return count;
	}

	// ---- A 404 with problem details -----------------------------------------------------------

	[BenchmarkCategory("NotFound"), Benchmark(Baseline = true)]
	public async Task<HttpStatusCode> NativeNotFoundAsync()
	{
		using HttpResponseMessage response = await _native.GetAsync(new Uri("/missing", UriKind.Relative)).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			_ = await response.Content.ReadFromJsonAsync(BenchJsonContext.Default.ProblemDetailsBody).ConfigureAwait(false);
		}

		return response.StatusCode;
	}

	[BenchmarkCategory("NotFound"), Benchmark]
	public async Task<HttpStatusCode> RestNotFoundAsync()
	{
		using RestResponse response = await _rest.SendAsync(new MissingUserRequest()).ConfigureAwait(false);
		return response.Result.StatusCode;
	}
}
