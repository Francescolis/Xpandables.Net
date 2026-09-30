using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// Defects of <see cref="RestClient"/> fixed in 10.1.0: configuration errors reported as HTTP statuses,
/// cancellation and network failures mapped to misleading statuses, binary bodies returned closed,
/// retried non-idempotent requests, conversions dropping owned resources, a forced
/// <c>Accept-Language</c>, locations silently ignored, lost interceptor changes and undisposed messages.
/// </summary>
public sealed partial class RestClientCorrectnessTests
{
	[Fact]
	public async Task MissingJsonMetadataForTheBody_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
			withoutJsonMetadata: true);

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new CreateItemRequest("a")));
	}

	[Fact]
	public async Task MissingJsonMetadataForTheResult_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler(_ => Json("""{"name":"a"}""")),
			withoutJsonMetadata: true);

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new GetItemRequest()));
	}

	[Fact]
	public void DefaultJsonSerializerContext_MissingMetadata_ThrowsTheDocumentedException()
	{
		DefaultJsonSerializerContext context = new(new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() });

		Assert.Throws<InvalidOperationException>(() => context.ResolveJsonTypeInfo(typeof(Item)));
	}

	[Fact]
	public async Task CallerCancellation_IsRethrown()
	{
		await using ServiceProvider provider = BuildProvider(new RespondingHandler(async ct =>
		{
			await Task.Delay(Timeout.Infinite, ct);
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));
		using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(100));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendAsync(provider, new PingRequest(), cts.Token));
	}

	[Fact]
	public async Task ClientTimeout_IsStillAFailureResult()
	{
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler(async ct =>
			{
				await Task.Delay(Timeout.Infinite, ct);
				return new HttpResponseMessage(HttpStatusCode.OK);
			}),
			configureOptions: options => options.Timeout = TimeSpan.FromMilliseconds(100));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
	}

	[Theory]
	[InlineData(HttpRequestError.ConnectionError, HttpStatusCode.ServiceUnavailable)]
	[InlineData(HttpRequestError.NameResolutionError, HttpStatusCode.ServiceUnavailable)]
	[InlineData(HttpRequestError.SecureConnectionError, HttpStatusCode.ServiceUnavailable)]
	[InlineData(HttpRequestError.InvalidResponse, HttpStatusCode.BadGateway)]
	[InlineData(HttpRequestError.ResponseEnded, HttpStatusCode.BadGateway)]
	[InlineData(HttpRequestError.Unknown, HttpStatusCode.BadGateway)]
	public async Task NetworkFailure_IsMappedFromTheRequestError(HttpRequestError error, HttpStatusCode expected)
	{
		HttpRequestException failure = new(error, "network failure");
		await using ServiceProvider provider = BuildProvider(new RespondingHandler((Func<CancellationToken, HttpResponseMessage>)(_ => throw failure)));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(expected, response.Result.StatusCode);
		Assert.Same(failure, response.Result.Exception);
	}

	[Fact]
	public async Task BinaryResponse_IsReadableAfterTheSend()
	{
		byte[] payload = [1, 2, 3, 4, 5];
		await using ServiceProvider provider = BuildProvider(new RespondingHandler(_ =>
		{
			ByteArrayContent content = new(payload);
			content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
		}));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Stream stream = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		using MemoryStream copy = new();
		await stream.CopyToAsync(copy);
		Assert.Equal(payload, copy.ToArray());
	}

	[Theory]
	[InlineData("GET", 3)]
	[InlineData("PUT", 3)]
	[InlineData("DELETE", 3)]
	[InlineData("POST", 1)]
	[InlineData("PATCH", 1)]
	public async Task Retries_ApplyToIdempotentMethodsOnly(string method, int expectedAttempts)
	{
		int attempts = 0;
		RespondingHandler handler = new(_ =>
		{
			Interlocked.Increment(ref attempts);
			return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
		});
		await using ServiceProvider provider = BuildProvider(handler, resilient: true);

		var builder = RestRequestBuilder.Create();
		IRestRequest request = (method switch
		{
			"GET" => builder.Get("/retry"),
			"PUT" => builder.Put("/retry"),
			"DELETE" => builder.Delete("/retry"),
			"POST" => builder.Post("/retry"),
			_ => builder.Patch("/retry")
		}).Build();
		using RestResponse response = await SendAsync(provider, request);

		Assert.Equal(HttpStatusCode.ServiceUnavailable, response.Result.StatusCode);
		Assert.Equal(expectedAttempts, attempts);
	}

	[Fact]
	public async Task ConvertingAStreamingResponse_TransfersWhatItOwns()
	{
		TrackingContent content = new("""[{"name":"a"},{"name":"b"}]""");
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

		RestResponse response = await SendAsync(provider, new StreamItemsRequest());
		RestResponse<IAsyncEnumerable<Item>> typed = response.ToRestResponse<IAsyncEnumerable<Item>>();

		List<string?> names = [];
		await foreach (Item item in typed.Result.Value!)
		{
			names.Add(item.Name);
		}

		Assert.Equal(["a", "b"], names);
		Assert.False(content.Disposed);

		typed.Dispose();

		Assert.True(content.Disposed, "The converted response did not release the HTTP response it took over.");
	}

	[Fact]
	public async Task AcceptLanguage_IsNotSentByDefault()
	{
		HttpRequestMessage? sent = null;
		await using ServiceProvider provider = BuildProvider(new RespondingHandler((request, _) =>
		{
			sent = request;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}));

		CultureInfo previous = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
		try
		{
			using RestResponse _ = await SendAsync(provider, new PingRequest());
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}

		Assert.NotNull(sent);
		Assert.Empty(sent.Headers.AcceptLanguage);
	}

	[Fact]
	public async Task AcceptLanguage_WhenEnabled_SendsTheCurrentUICulture()
	{
		HttpRequestMessage? sent = null;
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler((request, _) =>
			{
				sent = request;
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
			}),
			configureServices: services => services.AddXRestAcceptLanguage());

		CultureInfo previous = CultureInfo.CurrentUICulture;
		CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
		try
		{
			using RestResponse _ = await SendAsync(provider, new PingRequest());
		}
		finally
		{
			CultureInfo.CurrentUICulture = previous;
		}

		Assert.Equal("de-DE", Assert.Single(sent!.Headers.AcceptLanguage).Value);
	}

	[Fact]
	public async Task RequestInterceptorChanges_ReachTheSentMessage()
	{
		HttpRequestMessage? sent = null;
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler((request, _) =>
			{
				sent = request;
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
			}),
			configureServices: services => services.AddXRestRequestInterceptor<MarkingInterceptor>());

		using RestResponse _ = await SendAsync(provider, new PingRequest());

		Assert.True(sent!.Headers.Contains("X-Marked"), "The header the interceptor set was not sent.");
	}

	[Fact]
	public async Task RequestWithoutParameters_IsSent()
	{
		int calls = 0;
		await using ServiceProvider provider = BuildProvider(new RespondingHandler(_ =>
		{
			Interlocked.Increment(ref calls);
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.True(response.Result.IsSuccess);
		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task PathInterfaceWithoutThePathLocation_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(new RespondingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

		RestConfigurationException exception = await Assert.ThrowsAsync<RestConfigurationException>(
			() => SendAsync(provider, new PathWithoutLocationRequest("1")));

		Assert.Contains(nameof(IRestPathString), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task HeaderLocationWithoutTheHeaderInterface_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(new RespondingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new HeaderLocationWithoutInterfaceRequest()));
	}

	[Fact]
	public async Task BodyInterfaceNotMatchingTheBodyFormat_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(new RespondingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new BytesWithStringFormatRequest()));
	}

	[Fact]
	public async Task FailingComposer_DisposesTheMessageItWasBuilding()
	{
		TrackingStream body = new([1, 2, 3]);
		await using ServiceProvider provider = BuildProvider(
			new RespondingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
			configureServices: services => services.AddSingleton<IRestRequestComposer, FailingAfterBodyComposer>());

		using RestResponse response = await SendAsync(provider, new UploadRequest(body));

		Assert.False(response.Result.IsSuccess);
		Assert.True(body.Disposed, "The request message holding the body was never disposed.");
	}

	private static async Task<RestResponse> SendAsync(
		ServiceProvider provider, IRestRequest request, CancellationToken cancellationToken = default)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IRestClient>().SendAsync(request, cancellationToken);
	}

	private static HttpResponseMessage Json(string json) =>
		new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	private static ServiceProvider BuildProvider(
		HttpMessageHandler handler,
		bool withoutJsonMetadata = false,
		bool resilient = false,
		Action<RestClientOptions>? configureOptions = null,
		Action<IServiceCollection>? configureServices = null)
	{
		ServiceCollection services = new();
		services.AddSingleton(withoutJsonMetadata
			? new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = JsonTypeInfoResolver.Combine() }
			: new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = RestClientCorrectnessJsonContext.Default });
		services.AddXJsonSerializerContext();
		services.AddXRestAttributeProvider();
		services.AddXRestRequestComposers();
		services.AddXRestResponseComposers();
		services.ConfigureXRestClientOptions(options =>
		{
			if (resilient)
			{
				options.Retry = new RestRetryOptions
				{
					MaxRetryAttempts = 2,
					Delay = TimeSpan.Zero,
					JitterFactor = 0,
					UseExponentialBackoff = false
				};
			}

			configureOptions?.Invoke(options);
		});
		configureServices?.Invoke(services);

		Action<IServiceProvider, HttpClient> configureClient = (_, client) => client.BaseAddress = new Uri("https://rest.test/");
		(resilient ? services.AddXRestClientWithResilience(configureClient) : services.AddXRestClient(configureClient))
			.ConfigurePrimaryHttpMessageHandler(() => handler);

		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	public sealed record Item(string? Name);

	[RestPost("/items")]
	public sealed partial record CreateItemRequest(string Name) : IRestString;

	[RestGet("/items/1")]
	public sealed partial record GetItemRequest : IRestRequestResult<Item>;

	[RestGet("/items")]
	public sealed partial record StreamItemsRequest : IRestRequestStream<Item>;

	[RestGet("/ping")]
	public sealed partial record PingRequest : IRestRequest;

	[RestGet("/items/{id}")]
	public sealed partial record PathWithoutLocationRequest(string Id) : IRestPathString
	{
		public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = Id };
	}

	[RestGet("/items", Location = RestSettings.Location.Query | RestSettings.Location.Header)]
	public sealed partial record HeaderLocationWithoutInterfaceRequest : IRestRequest;

	[RestPost("/bytes")]
	public sealed partial record BytesWithStringFormatRequest : IRestByteArray
	{
		public ByteArrayContent GetByteArrayContent() => new([1]);
	}

	[RestPost("/upload", BodyFormat = RestSettings.BodyFormat.Stream)]
	public sealed partial class UploadRequest(Stream body) : IRestStream
	{
		public StreamContent GetStreamContent() => new(body);
	}

	/// <summary>Runs after the body composer and fails, leaving a message that already holds the body.</summary>
	public sealed class FailingAfterBodyComposer : IRestRequestComposer
	{
		public int Order => 1_000;

		public bool CanCompose(RestRequestContext context) => context?.Request is UploadRequest;

		public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default) =>
			throw new InvalidOperationException("Composer failed.");
	}

	public sealed class MarkingInterceptor : IRestRequestInterceptor
	{
		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(context);
			context.Message.Headers.TryAddWithoutValidation("X-Marked", "1");
			return ValueTask.CompletedTask;
		}
	}

	private sealed class RespondingHandler : HttpMessageHandler
	{
		private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

		public RespondingHandler(Func<CancellationToken, HttpResponseMessage> respond) =>
			_respond = (_, ct) => Task.FromResult(respond(ct));

		public RespondingHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) =>
			_respond = (_, ct) => respond(ct);

		public RespondingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
			_respond = respond;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			_respond(request, cancellationToken);
	}

	private sealed class TrackingContent(string json) : StringContent(json, Encoding.UTF8, "application/json")
	{
		public bool Disposed { get; private set; }

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}
	}

	private sealed class TrackingStream(byte[] buffer) : MemoryStream(buffer)
	{
		public bool Disposed { get; private set; }

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}
	}
}

[JsonSerializable(typeof(RestClientCorrectnessTests.Item))]
[JsonSerializable(typeof(RestClientCorrectnessTests.CreateItemRequest))]
internal sealed partial class RestClientCorrectnessJsonContext : JsonSerializerContext;
