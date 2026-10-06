using System.Collections;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http.Headers;
using System.Rests.RequestBuilders;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using static System.Rests.RestSettings;

namespace System.Rests.Tests;

/// <summary>The last call to a builder setter wins; JSON Patch values and client options follow their contracts.</summary>
public sealed class RestBuilderLastCallTests
{
	[Fact]
	public void PathFactory_SetAfterAPath_IsTheOneSent()
	{
		IRestRequest request = RestRequestBuilder.Create()
			.Get("/fixed")
			.Get(new Func<IServiceProvider, string>(_ => "/computed"))
			.Build();

		Assert.Equal("/computed", ((IRestAttributeBuilder)request).Build(new ServiceCollection().BuildServiceProvider()).Path);
	}

	[Fact]
	public async Task AuthenticationFactory_SetAfterAHeader_IsTheOneSent()
	{
		HttpRequestMessage sent = await SendAsync(RestRequestBuilder.Create()
			.Get("/items")
			.RequiresAuthentication(new AuthenticationHeaderValue("Bearer", "fixed"))
			.RequiresAuthentication(_ => new AuthenticationHeaderValue("Bearer", "computed"))
			.Build());

		Assert.Equal("computed", sent.Headers.Authorization?.Parameter);
	}

	[Fact]
	public async Task HeadersFactory_SetAfterHeaders_IsTheOneSent()
	{
		HttpRequestMessage sent = await SendAsync(RestRequestBuilder.Create()
			.Get("/items")
			.WithHeaders(ElementCollection.With("X-Fixed", "1"))
			.WithHeaders(_ => ElementCollection.With("X-Computed", "2"))
			.Build());

		Assert.True(sent.Headers.Contains("X-Computed"));
		Assert.False(sent.Headers.Contains("X-Fixed"));
	}

	[Fact]
	public async Task Header_SetAfterAnAuthenticationFactory_IsTheOneSent()
	{
		HttpRequestMessage sent = await SendAsync(RestRequestBuilder.Create()
			.Get("/items")
			.RequiresAuthentication(_ => new AuthenticationHeaderValue("Bearer", "computed"))
			.RequiresAuthentication("Bearer", "fixed")
			.Build());

		Assert.Equal("fixed", sent.Headers.Authorization?.Parameter);
	}

	[Fact]
	public void RepeatedSingleParameters_KeepTheLastValue()
	{
		IRestRequest request = RestRequestBuilder.Create()
			.Get("/items/{id}")
			.WithPathParameter("id", "1")
			.WithPathParameter("id", "2")
			.WithQueryParameter("page", "1")
			.WithQueryParameter("page", "2")
			.WithCookie("session", "1")
			.WithCookie("session", "2")
			.Build();

		Assert.Equal("2", ((IRestPathString)request).GetPathString()["id"]);
		Assert.Equal("2", ((IRestQueryString)request).GetQueryString()!["page"]);
		Assert.Equal("2", ((IRestCookie)request).GetCookieHeaderValue()["session"]);
	}

	[Fact]
	public async Task PatchValue_IsWrittenForAddReplaceAndTest_EvenWhenNull()
	{
		RestRequestContext context = new()
		{
			Attribute = new RestPatchAttribute("/items/7"),
			Request = new NullValuesPatch(),
			Message = new HttpRequestMessage(),
			IsAborted = false,
		};

		await new RestPatchComposer(new TestJsonSerializerContext()).ComposeAsync(context);

		Assert.Equal(
			"""[{"op":"add","path":"/a","value":null},{"op":"replace","path":"/b","value":null},{"op":"test","path":"/c","value":null},{"op":"remove","path":"/d"}]""",
			Encoding.UTF8.GetString(await context.Message.Content!.ReadAsByteArrayAsync()));
	}

	[Fact]
	public void PatchOperationJsonContext_WritesANullValue() =>
		Assert.Equal(
			"""{"op":"replace","path":"/b","value":null}""",
			JsonSerializer.Serialize(new PatchOperation("replace", "/b") { Value = null }, PatchOperationJsonContext.Default.PatchOperation));

	[Theory]
	[InlineData(0)]
	[InlineData(-1)]
	[InlineData(-5)]
	public void Timeout_ThatIsNotPositive_IsRejected(int milliseconds) =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { Timeout = TimeSpan.FromMilliseconds(milliseconds) });

	[Fact]
	public void Timeout_LongerThanATimerWaits_IsRejected() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { Timeout = TimeSpan.FromDays(50) });

	[Fact]
	public async Task RetryPolicy_KeepsTheStatusCodesItWasBuiltWith()
	{
		int calls = 0;
		var handler = new RestClientBehaviourTests.StubHandler((_, _) =>
		{
			calls++;
			HttpResponseMessage response = calls == 2
				? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
				: new HttpResponseMessage(HttpStatusCode.OK);
			response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
			return Task.FromResult(response);
		});

		var services = new ServiceCollection();
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.Configure<RestClientOptions>(options => options.Retry = new RestRetryOptions { JitterFactor = 0 });
		services.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		using ServiceProvider provider = services.BuildServiceProvider();
		IRestClient client = provider.GetRequiredService<IRestClient>();

		using (RestResponse first = await client.SendAsync(new PingByIdRequest()))
		{
			Assert.Equal(HttpStatusCode.OK, first.Result.StatusCode);
		}

		// The pipeline is built: changing the options afterwards does not reach it.
		provider.GetRequiredService<IOptions<RestClientOptions>>().Value.Retry = null;

		using RestResponse second = await client.SendAsync(new PingByIdRequest());

		Assert.True(second.Result.StatusCode == HttpStatusCode.OK, second.Result.Exception?.ToString());
		Assert.Equal(3, calls);
	}

	private static async Task<HttpRequestMessage> SendAsync(IRestRequest request)
	{
		HttpRequestMessage? sent = null;
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler((message, _) =>
		{
			sent = message;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}));

		using RestResponse response = await client.SendAsync(request);
		Assert.True(response.Result.IsSuccess, response.Result.Exception?.ToString());
		return sent!;
	}

	private sealed class NullValuesPatch : IRestPatch
	{
		public Collection<IPatchOperation> PatchOperations { get; } =
			[Patch.Add("/a", null), Patch.Replace("/b", null), Patch.Test("/c", null), Patch.Remove("/d")];
	}
}
