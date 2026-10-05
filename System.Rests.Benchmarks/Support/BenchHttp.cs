using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Benchmarks;

/// <summary>
/// Answers in memory, synchronously, with canned JSON bodies: the network is out of the measurement, and the native and
/// library clients receive the same responses through the same handler type.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
	public static readonly User[] Users = [.. Enumerable.Range(1, 100).Select(i => new User(i, $"user {i}", $"user{i}@example.com"))];

	private static readonly byte[] OneUser = JsonSerializer.SerializeToUtf8Bytes(Users[41], BenchJsonContext.Default.User);
	private static readonly byte[] AllUsers = JsonSerializer.SerializeToUtf8Bytes(Users, BenchJsonContext.Default.UserArray);
	private static readonly byte[] Problem = JsonSerializer.SerializeToUtf8Bytes(
		new ProblemDetailsBody("Not Found", 404, "The user does not exist."), BenchJsonContext.Default.ProblemDetailsBody);

	private static readonly MediaTypeHeaderValue Json = new("application/json") { CharSet = "utf-8" };
	private static readonly MediaTypeHeaderValue ProblemJson = new("application/problem+json") { CharSet = "utf-8" };

	/// <summary>When set, each request received is described in <see cref="Last"/> (the setup checks, not the measures).</summary>
	public static bool Capture { get; set; }

	/// <summary>What the last request carried, when <see cref="Capture"/> is set.</summary>
	public static string Last { get; private set; } = "";

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		if (Capture)
		{
			string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
			Last = $"{request.Method} {request.RequestUri!.PathAndQuery} | "
				+ string.Join("; ", request.Headers.OrderBy(header => header.Key, StringComparer.Ordinal).Select(header => $"{header.Key}={string.Join(",", header.Value)}"))
				+ $" | {request.Content?.Headers.ContentType} | {body}";
		}

		return Respond(request);
	}

	private static HttpResponseMessage Respond(HttpRequestMessage request)
	{
		string path = request.RequestUri!.AbsolutePath;
		if (path.StartsWith("/items", StringComparison.Ordinal))
		{
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}

		return path switch
		{
			"/users/42" => Body(HttpStatusCode.OK, OneUser, Json),
			"/users" when request.Method == HttpMethod.Post => Body(HttpStatusCode.Created, OneUser, Json),
			"/users" or "/stream" => Body(HttpStatusCode.OK, AllUsers, Json),
			_ => Body(HttpStatusCode.NotFound, Problem, ProblemJson),
		};
	}

	private static HttpResponseMessage Body(HttpStatusCode status, byte[] body, MediaTypeHeaderValue type)
	{
		var content = new ByteArrayContent(body);
		content.Headers.ContentType = type;
		return new HttpResponseMessage(status) { Content = content };
	}
}

/// <summary>The library's client, registered as its README shows, and a native client of the same factory.</summary>
internal static class BenchClients
{
	public static readonly Uri BaseAddress = new("http://bench/");

	public static ServiceProvider CreateProvider(bool resilience = false)
	{
		var services = new ServiceCollection();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = BenchJsonContext.Default }));
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		IHttpClientBuilder rest = resilience
			? services.AddXRestClientWithResilience((_, http) => http.BaseAddress = BaseAddress)
			: services.AddXRestClient((_, http) => http.BaseAddress = BaseAddress);
		_ = rest.ConfigurePrimaryHttpMessageHandler(static () => new StubHandler());
		// The library sends the attribute's Accept header; the native client sends the same one.
		_ = services.AddHttpClient("native", static http =>
			{
				http.BaseAddress = BaseAddress;
				http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
			})
			.ConfigurePrimaryHttpMessageHandler(static () => new StubHandler());
		return services.BuildServiceProvider();
	}

	public static HttpClient Native(IServiceProvider provider) =>
		provider.GetRequiredService<IHttpClientFactory>().CreateClient("native");
}
