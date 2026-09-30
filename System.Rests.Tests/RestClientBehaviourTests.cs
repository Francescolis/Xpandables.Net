using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>RestClient end to end against a stub handler (System.Rests R1).</summary>
public sealed class RestClientBehaviourTests
{
	[Fact] // Review Focus 5
	public async Task CallerCancellation_Rethrows()
	{
		using var cancel = new CancellationTokenSource();
		IRestClient client = Client(new StubHandler(async (_, token) =>
		{
			await cancel.CancelAsync();
			token.ThrowIfCancellationRequested();
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendAsync(new PingRequest(), cancel.Token));
	}

	[Fact]
	public async Task Timeout_IsA408Response()
	{
		IRestClient client = Client(new StubHandler(async (_, token) =>
		{
			await Task.Delay(Timeout.Infinite, token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		}), timeout: TimeSpan.FromMilliseconds(50));

		RestResponse response = await client.SendAsync(new PingRequest());

		Assert.True(response.Result.StatusCode == HttpStatusCode.RequestTimeout, response.Result.Exception?.ToString());
	}

	[Fact]
	public async Task IOException_IsA500Response()
	{
		IRestClient client = Client(new StubHandler((_, _) => throw new IOException("broken pipe")));

		RestResponse response = await client.SendAsync(new PingRequest());

		Assert.True(response.Result.StatusCode == HttpStatusCode.InternalServerError, response.Result.Exception?.ToString());
		Assert.IsType<IOException>(response.Result.Exception);
	}

	[Fact] // Review Focus 4
	public async Task StreamRequest_ComposesThroughTheGeneratedFactory()
	{
		IRestClient client = Client(RowsHandler());

		RestResponse response = await client.SendAsync(new RowsRequest());
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		Assert.Equal([1, 2], (await rows.ToListAsync()).Select(row => row!.Id));
	}

	[Fact] // spec amendment A: the request's own deserializer; one registered in the container no longer replaces it
	public async Task StreamRequest_UsesItsOwnDeserializer_NotOneRegisteredInTheContainer()
	{
		IRestClient client = Client(RowsHandler(), configure: services =>
			services.AddSingleton<IRestStreamDeserializer<Row>>(new FixedRows()));

		RestResponse response = await client.SendAsync(new RowsRequest());
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		Assert.Equal([1, 2], (await rows.ToListAsync()).Select(row => row!.Id));
	}

	private static StubHandler RowsHandler() => new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
	{
		Content = new StringContent("[{\"Id\":1},{\"Id\":2}]", System.Text.Encoding.UTF8, "application/json"),
	}));

	private sealed class FixedRows : IRestStreamDeserializer<Row>
	{
		public IAsyncEnumerable<Row?> DeserializeAsAsyncEnumerable(HttpContent content, System.Text.Json.Serialization.Metadata.JsonTypeInfo<Row> jsonTypeInfo, CancellationToken cancellationToken = default) =>
			AsyncEnumerable.ToAsyncEnumerable<Row?>([new Row(42)]);
	}

	internal static IRestClient Client(HttpMessageHandler handler, TimeSpan? timeout = null, Action<IServiceCollection>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory()
			.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		if (timeout is { } value)
		{
			services.Configure<RestClientOptions>(options => options.Timeout = value);
		}

		configure?.Invoke(services);
		services.AddXRestClient<RestClient>((_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		return services.BuildServiceProvider().GetRequiredService<IRestClient>();
	}

	internal sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			send(request, cancellationToken);
	}
}

/// <summary>A GET with a path parameter: a request with no composable part is refused (recorded for R2).</summary>
[RestGet("/ping/{id}", Location = RestSettings.Location.Path)]
public sealed partial class PingRequest : IRestPathString
{
	public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = "1" };
}

/// <summary>A streamed GET with a path parameter.</summary>
[RestGet("/rows/{page}", Location = RestSettings.Location.Path)]
public sealed partial class RowsRequest : IRestRequestStream<Row>, IRestPathString
{
	public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["page"] = "1" };
}

public sealed record Row(int Id);

[JsonSerializable(typeof(Row))]
[JsonSerializable(typeof(RestReviewFindingsTests.Shared))]
internal sealed partial class RestClientTestsJsonContext : JsonSerializerContext;
