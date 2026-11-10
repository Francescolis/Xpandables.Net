using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace System.Rests.Tests;

/// <summary>
/// The correctness of <see cref="RestClient"/>: configuration errors are exceptions, not HTTP statuses;
/// cancellation and network failures map to their own statuses; binary bodies stay open; non-idempotent requests are
/// not retried; conversions keep owned resources; <c>Accept-Language</c> is not forced; locations are checked;
/// interceptor changes are kept and messages disposed.
/// </summary>
public sealed partial class RestClientCorrectnessTests
{
	[Fact]
	public async Task FailureBody_LongerThanTheLimit_IsTruncatedInTheMessage()
	{
		string body = new('x', 10_000);
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(_ =>
			new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent(body) }));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.BadGateway, response.Result.StatusCode);
		string message = response.Result.Exception!.Message;
		Assert.EndsWith("…[truncated]", message, StringComparison.Ordinal);
		Assert.True(message.Length < 4096 + 200);
	}

	[Fact]
	public async Task MissingJsonMetadataForTheBody_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
			withoutJsonMetadata: true);

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new CreateItemRequest("a")));
	}

	[Fact]
	public async Task MissingJsonMetadataForTheResult_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler(_ => Json("""{"name":"a"}""")),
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
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(async ct =>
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
			new RestClientBehaviourTests.StubHandler(async ct =>
			{
				await Task.Delay(Timeout.Infinite, ct);
				return new HttpResponseMessage(HttpStatusCode.OK);
			}),
			configureOptions: options => options.Timeout = TimeSpan.FromMilliseconds(100));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
	}

	[Fact] // a value the conversion drops (it is not a TResult) stays with the original response, which disposes it
	public void ToRestResponse_DroppedDisposableValue_IsDisposedWithTheOriginal()
	{
		var value = new DisposalProbe();
		var original = new RestResponse { Version = HttpVersion.Version11, Result = System.Results.Result.Success<object>(value) };

		using (RestResponse<string> converted = original.ToRestResponse<string>())
		{
			Assert.Null(converted.Result.Value);
		}

		Assert.False(value.Disposed);
		original.Dispose();
		Assert.True(value.Disposed);
	}

	[Fact] // a value of the converted type moves with the conversion and is disposed once, by the converted response
	public void ToRestResponse_KeptDisposableValue_IsDisposedByTheConvertedResponse()
	{
		var value = new DisposalProbe();
		var original = new RestResponse { Version = HttpVersion.Version11, Result = System.Results.Result.Success<object>(value) };

		RestResponse<DisposalProbe> converted = original.ToRestResponse<DisposalProbe>();
		original.Dispose();
		Assert.False(value.Disposed);

		converted.Dispose();
		Assert.True(value.Disposed);
	}

	private sealed class DisposalProbe : IDisposable
	{
		public bool Disposed { get; private set; }

		public void Dispose() => Disposed = true;
	}

	[Fact] // explicit credentials win: an authorization handler is not asked to fill a header that is already filled
	public async Task ExplicitAuthorization_IsNotFlaggedForTheAuthorizationHandler()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			sent = request;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}));

		using RestResponse _ = await client.SendAsync(
			RestRequestBuilder.Create().Get("/x").RequiresAuthentication("Basic", "dXNlcjpwdw==").Build());

		Assert.Equal("Basic dXNlcjpwdw==", sent!.Headers.Authorization!.ToString());
		Assert.False(sent.Options.TryGetValue(new HttpRequestOptionsKey<bool?>(nameof(RestAttribute.IsSecured)), out bool? secured)
			&& secured == true);
	}

	[Fact] // a secured request without credentials is flagged, with the scheme for the handler to complete
	public async Task SecuredRequestWithoutCredentials_IsFlaggedForTheAuthorizationHandler()
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((request, _) =>
		{
			sent = request;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
		}));

		using RestResponse _ = await client.SendAsync(RestRequestBuilder.Create().Get("/x").RequiresAuthorization().Build());

		Assert.True(sent!.Options.TryGetValue(new HttpRequestOptionsKey<bool?>(nameof(RestAttribute.IsSecured)), out bool? secured)
			&& secured == true);
		Assert.Equal("Bearer", sent.Headers.Authorization!.Scheme);
	}

	[Fact] // HttpClient.Timeout is a timeout of the whole send too: the same 408 and TimeoutException, not a 504
	public async Task HttpClientTimeout_IsA408WithATimeoutException()
	{
		IRestClient client = RestClientBehaviourTests.Client(
			new RestClientBehaviourTests.StubHandler(async ct =>
			{
				await Task.Delay(Timeout.Infinite, ct);
				return new HttpResponseMessage(HttpStatusCode.OK);
			}),
			timeout: TimeSpan.FromSeconds(30));
		client.HttpClient.Timeout = TimeSpan.FromMilliseconds(100);

		using RestResponse response = await client.SendAsync(new PingRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
		TimeoutException timeout = Assert.IsType<TimeoutException>(response.Result.Exception);
		Assert.Contains("HttpClient.Timeout", timeout.Message, StringComparison.Ordinal);
		Assert.IsType<TaskCanceledException>(timeout.InnerException);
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
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler((Func<CancellationToken, HttpResponseMessage>)(_ => throw failure)));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(expected, response.Result.StatusCode);
		Assert.Same(failure, response.Result.Exception);
	}

	[Fact]
	public async Task BinaryResponse_IsReadableAfterTheSend()
	{
		byte[] payload = [1, 2, 3, 4, 5];
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ =>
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
		RestClientBehaviourTests.StubHandler handler = new(_ =>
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
			new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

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
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler((request, _) =>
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
			new RestClientBehaviourTests.StubHandler((request, _) =>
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
			new RestClientBehaviourTests.StubHandler((request, _) =>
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
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ =>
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
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

		RestConfigurationException exception = await Assert.ThrowsAsync<RestConfigurationException>(
			() => SendAsync(provider, new PathWithoutLocationRequest("1")));

		Assert.Contains(nameof(IRestPathString), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task HeaderLocationWithoutTheHeaderInterface_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new HeaderLocationWithoutInterfaceRequest()));
	}

	[Fact]
	public async Task BodyInterfaceNotMatchingTheBodyFormat_ThrowsAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

		await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(provider, new BytesWithStringFormatRequest()));
	}

	[Fact] // the composers need the JSON context: without it no request is sent, and the error says what to register
	public async Task MissingJsonSerializerContext_ThrowsAConfigurationException()
	{
		int sent = 0;
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler(_ => { sent++; return new HttpResponseMessage(HttpStatusCode.OK); }),
			configureServices: services => services.RemoveAll<IJsonSerializerContext>());

		RestConfigurationException exception = await Assert.ThrowsAsync<RestConfigurationException>(
			() => SendAsync(provider, new GetItemRequest()));

		Assert.Contains("AddXJsonSerializerContext", exception.Message, StringComparison.Ordinal);
		Assert.Equal(0, sent);
	}

	[Fact] // another construction failure keeps its own message, without the JSON context hint
	public async Task InterceptorThatCannotBeBuilt_ThrowsAConfigurationExceptionWithItsOwnMessage()
	{
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
			configureServices: services => services.AddTransient<IRestRequestInterceptor, UnbuildableInterceptor>());

		RestConfigurationException exception = await Assert.ThrowsAsync<RestConfigurationException>(
			() => SendAsync(provider, new GetItemRequest()));

		Assert.Contains("cannot be built here", exception.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("AddXJsonSerializerContext", exception.Message, StringComparison.Ordinal);
	}

	[Fact] // a client used after its scope ended is not a configuration error
	public async Task ClientUsedAfterItsScopeEnded_IsNotReportedAsAConfigurationError()
	{
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
		AsyncServiceScope scope = provider.CreateAsyncScope();
		IRestClient client = scope.ServiceProvider.GetRequiredService<IRestClient>();
		await scope.DisposeAsync();

		Exception? thrown = await Record.ExceptionAsync(async () =>
		{
			using RestResponse response = await client.SendAsync(new GetItemRequest());
			Assert.IsType<ObjectDisposedException>(response.Result.Exception);
		});

		Assert.False(thrown is RestConfigurationException, thrown?.Message);
	}

	private sealed class UnbuildableInterceptor : IRestRequestInterceptor
	{
		public UnbuildableInterceptor() => throw new InvalidOperationException("The interceptor cannot be built here.");

		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
	}

	[Fact] // two bodies cannot both be sent: the string body replaced the patch without a word
	public async Task TwoBodyInterfaces_ThrowAConfigurationException()
	{
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)));

		RestConfigurationException exception = await Assert.ThrowsAsync<RestConfigurationException>(
			() => SendAsync(provider, new PatchAndStringRequest()));

		Assert.Contains(nameof(IRestPatch), exception.Message, StringComparison.Ordinal);
		Assert.Contains(nameof(IRestString), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task FailingComposer_DisposesTheMessageItWasBuilding()
	{
		TrackingStream body = new([1, 2, 3]);
		await using ServiceProvider provider = BuildProvider(
			new RestClientBehaviourTests.StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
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

	[RestPatch("/items/1")]
	public sealed partial record PatchAndStringRequest : IRestPatch, IRestString
	{
		public System.Collections.ObjectModel.Collection<IPatchOperation> PatchOperations { get; } = [RestSettings.Patch.Replace("/name", "x")];

		public object GetStringContent() => new Item("x");
	}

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

	[Fact] // a timeout raised on the client stays a 408; System.Net's 504 is the server side of an upstream timeout
	public async Task ClientSideTimeoutException_IsA408()
	{
		TimeoutException failure = new("the handler timed out");
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler((Func<CancellationToken, HttpResponseMessage>)(_ => throw failure)));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
		Assert.Same(failure, response.Result.Exception);
	}
}

[JsonSerializable(typeof(RestClientCorrectnessTests.Item))]
[JsonSerializable(typeof(RestClientCorrectnessTests.CreateItemRequest))]
internal sealed partial class RestClientCorrectnessJsonContext : JsonSerializerContext;
