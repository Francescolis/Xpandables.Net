using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>The runtime findings of the System.Rests R1 whole-branch review, each pinned by the scenario that exposed it.</summary>
public sealed partial class RestFinalReviewTests
{
	[Fact] // C1: a stream request made with RestRequestBuilder is its own deserializer
	public async Task BuiltStreamRequest_IsSent()
	{
		IRestClient client = RestClientBehaviourTests.Client(Json("[{\"Id\":1},{\"Id\":2}]"));

		using RestResponse response = await client.SendAsync(RestRequestBuilder.CreateStream<Row>().Get("/rows").Build());
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		Assert.Equal([1, 2], (await rows.ToListAsync()).Select(row => row!.Id));
	}

	[Fact] // C1: a paged request made with RestRequestBuilder is its own deserializer
	public async Task BuiltPagedRequest_IsSent()
	{
		IRestClient client = RestClientBehaviourTests.Client(Json(
			"{\"pagination\":{\"totalCount\":1,\"pageSize\":1,\"currentPage\":1,\"continuationToken\":null},\"items\":[{\"Id\":3}]}"));

		using RestResponse response = await client.SendAsync(RestRequestBuilder.CreateStreamPaged<Row>().Get("/rows").Build());
		var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.GetObjectValue());

		Assert.Equal([3], (await rows.ToListAsync()).Select(row => row!.Id));
	}

	[Fact] // I1: a body no composer writes is a configuration error, not an empty POST
	public async Task RequestWithAPart_AndNoRequestComposer_ThrowsAConfigurationException()
	{
		IRestClient client = RestClientBehaviourTests.Client(Json("{}"), composers: false);

		RestConfigurationException error = await Assert.ThrowsAsync<RestConfigurationException>(
			() => client.SendAsync(new CreateRowRequest(1)));

		Assert.Contains("AddXRestRequestComposers", error.Message, StringComparison.Ordinal);
	}

	[Fact] // I1: a request without parts needs no composer
	public async Task RequestWithoutParts_AndNoRequestComposer_IsSent()
	{
		IRestClient client = RestClientBehaviourTests.Client(Json("{}"), composers: false);

		using RestResponse response = await client.SendAsync(new HealthRequest());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
	}

	[Fact] // I2: the factories compose from the caller's services only
	public async Task RequestFactory_WithoutTheCallersServices_Throws()
	{
		var context = new RestRequestContext
		{
			Attribute = new RestGetAttribute("/health"),
			Message = new HttpRequestMessage(),
			Request = new HealthRequest(),
			IsAborted = false,
		};

		await Assert.ThrowsAsync<ArgumentException>(() => new RestRequestFactory().CreateRequestAsync(context).AsTask());
	}

	[Fact] // I2
	public async Task ResponseFactory_WithoutTheCallersServices_Throws()
	{
		using var message = new HttpResponseMessage(HttpStatusCode.OK);
		var context = new RestResponseContext { Message = message, Request = new HealthRequest(), IsAborted = false };

		await Assert.ThrowsAsync<ArgumentException>(() => new RestResponseFactory().CreateResponseAsync(context).AsTask());
	}

	[Fact] // Minor 9: the built-in composers are stateless singletons, not allocated on every send
	public void BuiltInComposers_AreSingletons()
	{
		ServiceProvider provider = new ServiceCollection()
			.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }))
			.AddXRestRequestComposers().AddXRestResponseComposers()
			.BuildServiceProvider();
		using IServiceScope first = provider.CreateScope();
		using IServiceScope second = provider.CreateScope();

		Assert.Equal(first.ServiceProvider.GetServices<IRestRequestComposer>(), second.ServiceProvider.GetServices<IRestRequestComposer>());
		Assert.Equal(first.ServiceProvider.GetServices<IRestResponseComposer>(), second.ServiceProvider.GetServices<IRestResponseComposer>());
	}

	[Fact] // Minor 10: the message of the context is the one sent (no throwaway message per send)
	public async Task RequestFactory_ConfiguresTheContextMessage()
	{
		using var message = new HttpRequestMessage();
		var context = new RestRequestContext
		{
			Attribute = new RestGetAttribute("/health"),
			Message = message,
			Request = new HealthRequest(),
			IsAborted = false,
			Services = new ServiceCollection().BuildServiceProvider(),
		};

		using RestRequest request = await new RestRequestFactory().CreateRequestAsync(context);

		Assert.Same(message, request.HttpRequestMessage);
		Assert.Equal(HttpMethod.Get, message.Method);
	}

	[Fact] // Minor 11: no shared disposable instance
	public async Task AbortedResponses_AreDistinctInstances()
	{
		var context = new RestResponseContext
		{
			Message = new HttpResponseMessage(HttpStatusCode.OK),
			Request = new HealthRequest(),
			IsAborted = true,
			Services = new ServiceCollection().BuildServiceProvider(),
		};

		using RestResponse first = await new RestResponseFactory().CreateResponseAsync(context);
		using RestResponse second = await new RestResponseFactory().CreateResponseAsync(context);

		Assert.NotSame(first, second);
		Assert.Null(typeof(RestResponse).GetField("Empty"));
		Assert.Null(typeof(RestRequest).GetField("Empty"));
	}

	[Fact] // Minor 12: options without a resolver are a configuration error too
	public void StreamDeserializer_OptionsWithoutMetadata_ThrowsAConfigurationException()
	{
		IRestStreamDeserializer deserializer = new DefaultRestStreamDeserializer<Row>();
		using var content = new StringContent("[]", Encoding.UTF8, "application/json");

		Assert.Throws<RestConfigurationException>(() =>
			deserializer.DeserializeAsAsyncEnumerable(content, new JsonSerializerOptions { TypeInfoResolver = new UnconfiguredResolver() }));
	}

	[Fact] // self-found: a struct request, which the generator completes, can be sent
	public async Task StructRequest_IsSent()
	{
		IRestClient client = RestClientBehaviourTests.Client(Json("{}"));

		using RestResponse response = await client.SendAsync(new HealthStruct());

		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
	}

	/// <summary>Fails as options without a resolver do when reflection is disabled.</summary>
	private sealed class UnconfiguredResolver : System.Text.Json.Serialization.Metadata.IJsonTypeInfoResolver
	{
		public System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
			throw new InvalidOperationException("JsonSerializerOptions instance must specify a TypeInfoResolver setting before being marked as read-only.");
	}

	[RestGet("/health")]
	private readonly partial record struct HealthStruct : IRestRequest;

	private static RestClientBehaviourTests.StubHandler Json(string json) => new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
	{
		Content = new StringContent(json, Encoding.UTF8, "application/json"),
	}));

	[RestGet("/health")]
	private sealed partial class HealthRequest : IRestRequest;

	[RestPost("/rows", Location = RestSettings.Location.Body)]
	private sealed partial record CreateRowRequest(int Id) : IRestString;
}
