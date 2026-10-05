/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// What is fixed for a request type and its attribute (location rules, Accept, content type, path) is checked on the
/// first send and reused; what depends on the request instance is still asked on every send.
/// </summary>
public sealed class RestRequestPlanTests
{
	private static readonly RestGetAttribute UserAttribute = new("/users/{id}") { Location = RestSettings.Location.Path };

	private static ServiceProvider Services(Action<IServiceCollection>? configure = null)
	{
		IServiceCollection services = new ServiceCollection()
			.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }))
			.AddXRestRequestComposers();
		configure?.Invoke(services);
		return services.BuildServiceProvider();
	}

	private static RestRequestContext Context(RestAttribute attribute, IRestRequest request, IServiceProvider services) => new()
	{
		Attribute = attribute,
		Message = new HttpRequestMessage(),
		Request = request,
		IsAborted = false,
		Services = services,
	};

	private static async Task<string> SendAsync(RestRequestFactory factory, RestAttribute attribute, IRestRequest request, IServiceProvider services)
	{
		using RestRequest sent = await factory.CreateRequestAsync(Context(attribute, request, services));
		HttpRequestMessage message = sent.HttpRequestMessage;
		return $"{message.Method} {message.RequestUri} accept={message.Headers.Accept} type={message.Content?.Headers.ContentType}";
	}

	[Fact]
	public async Task RepeatedSend_CostsLittleMoreThanTheMessage()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();
		// The request's own values are not the library's cost: the same dictionary on every send.
		var request = new FixedUserRequest();
		_ = await SendAsync(factory, UserAttribute, request, services);

		var costs = new List<long>();
		for (int send = 0; send < 5; send++)
		{
			RestRequestContext context = Context(UserAttribute, request, services);
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<RestRequest> pending = factory.CreateRequestAsync(context);
			costs.Add(GC.GetAllocatedBytesForCurrentThread() - before);

			// Measured only when composed on this thread, before returning.
			Assert.True(pending.IsCompleted);
			using RestRequest sent = await pending;
			Assert.Equal("/users/42", sent.HttpRequestMessage.RequestUri!.OriginalString);
		}

		Assert.InRange(costs.Min(), 1, 320);
	}

	[Fact]
	public async Task RepeatedSend_ComposesTheSameMessage()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();
		var post = new RestPostAttribute("/rows") { IsSecured = false };

		Assert.Equal("GET /users/42 accept=application/json type=", await SendAsync(factory, UserAttribute, new UserRequest(42), services));
		Assert.Equal("GET /users/7 accept=application/json type=", await SendAsync(factory, UserAttribute, new UserRequest(7), services));
		Assert.Equal("POST /rows accept=application/json type=application/json; charset=utf-8", await SendAsync(factory, post, new RowBody(1), services));
		Assert.Equal("POST /rows accept=application/json type=application/json; charset=utf-8", await SendAsync(factory, post, new RowBody(2), services));
	}

	[Fact]
	public async Task BuiltRequestWithFactories_IsPlannedPerSend_WithoutParsingItsValuesAgain()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();
		IRestRequest definition = RestRequestBuilder.Create().Get(_ => "/tenants/acme/health").Build();
		var costs = new List<long>();
		for (int send = 0; send < 5; send++)
		{
			// Called directly, a definition with factories builds a new attribute for every call.
			RestRequestContext context = Context(((IRestAttributeBuilder)definition).Build(services), definition, services);
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<RestRequest> pending = factory.CreateRequestAsync(context);
			costs.Add(GC.GetAllocatedBytesForCurrentThread() - before);

			Assert.True(pending.IsCompleted);
			using RestRequest sent = await pending;
			Assert.Equal("/tenants/acme/health", sent.HttpRequestMessage.RequestUri!.OriginalString);
			Assert.Equal("application/json", sent.HttpRequestMessage.Headers.Accept.ToString());
		}

		// A new attribute every send: its plan (the URI), the Accept text known.
		Assert.InRange(costs.Min(), 1, 400);
	}

	[Fact]
	public async Task NewAttributeEverySend_IsComposedEveryTime()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();

		for (int send = 1; send <= 3; send++)
		{
			var attribute = new RestGetAttribute($"/users/{{id}}/v{send}") { Location = RestSettings.Location.Path };
			Assert.Equal($"GET /users/42/v{send} accept=application/json type=", await SendAsync(factory, attribute, new UserRequest(42), services));
		}
	}

	[Fact]
	public async Task EmptyAccept_SendsNoAccept()
	{
		using ServiceProvider services = Services();
		var attribute = new RestGetAttribute("/health") { Accept = "" };

		using RestRequest sent = await new RestRequestFactory().CreateRequestAsync(Context(attribute, new Plain(), services));

		Assert.False(sent.HttpRequestMessage.Headers.NonValidated.Contains("Accept"));
	}

	[Fact]
	public async Task InterceptorAndComposer_ReadAndChangeAcceptAndContentType()
	{
		using ServiceProvider services = Services(s => s
			.AddSingleton<IRestRequestInterceptor, AcceptTextInterceptor>()
			.AddSingleton<IRestRequestComposer, VendorTypeComposer>());
		var post = new RestPostAttribute("/rows") { IsSecured = false };

		Assert.Equal(
			"POST /rows accept=application/json, text/plain type=application/vnd.rows+json; charset=utf-8",
			await SendAsync(new RestRequestFactory(), post, new RowBody(1), services));
	}

	[Fact]
	public async Task InvalidAccept_ThrowsOnEverySend()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();
		var attribute = new RestGetAttribute("/health") { Accept = "not a media type;;" };

		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, attribute, new Plain(), services));
		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, attribute, new Plain(), services));
	}

	[Fact]
	public async Task InvalidContentType_ThrowsOnEverySend()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();
		var attribute = new RestPostAttribute("/rows") { IsSecured = false, ContentType = "json" };

		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, attribute, new RowBody(1), services));
		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, attribute, new RowBody(1), services));
	}

	[Fact]
	public async Task LocationDisagreement_ThrowsOnEverySend_AndForEachRequestType()
	{
		using ServiceProvider services = Services();
		var factory = new RestRequestFactory();
		var attribute = new RestGetAttribute("/users/{id}");

		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, attribute, new UserRequest(1), services));
		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, attribute, new UserRequest(1), services));

		// The same attribute, valid for one request type, is still checked for another.
		_ = await SendAsync(factory, UserAttribute, new UserRequest(1), services);
		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => SendAsync(factory, UserAttribute, new Plain(), services));
	}

	[Fact]
	public async Task ComposerAnsweringPerInstance_IsAskedOnEverySend()
	{
		using ServiceProvider services = Services(s => s.AddSingleton<IRestRequestComposer, FlagComposer>());
		var factory = new RestRequestFactory();
		var attribute = new RestGetAttribute("/flags");

		Assert.Equal("GET /flags?on=1 accept=application/json type=", await SendAsync(factory, attribute, new Flagged(true), services));
		Assert.Equal("GET /flags accept=application/json type=", await SendAsync(factory, attribute, new Flagged(false), services));
		Assert.Equal("GET /flags?on=1 accept=application/json type=", await SendAsync(factory, attribute, new Flagged(true), services));
	}

	[Fact]
	public async Task ComposerRegisteredLast_RunsInItsOrder()
	{
		// Order 15: after the path (10), before the query (20), although registered after both.
		using ServiceProvider services = Services(s => s.AddSingleton<IRestRequestComposer, SuffixComposer>());
		var factory = new RestRequestFactory();
		var attribute = new RestGetAttribute("/users/{id}") { Location = RestSettings.Location.Path | RestSettings.Location.Query };

		Assert.Equal("GET /users/42/posts?page=1 accept=application/json type=", await SendAsync(factory, attribute, new UserPostsRequest(), services));
		Assert.Equal("GET /users/42/posts?page=1 accept=application/json type=", await SendAsync(factory, attribute, new UserPostsRequest(), services));
	}

	[Fact]
	public async Task BuiltGetWithoutQuery_KeepsItsPath()
	{
		using ServiceProvider services = Services();
		IRestRequest request = RestRequestBuilder.Create().Get("/health?probe=1#top").Build();
		var factory = new RestRequestFactory();
		RestAttribute attribute = ((IRestAttributeBuilder)request).Build(services);

		Assert.Equal("GET /health?probe=1#top accept=application/json type=", await SendAsync(factory, attribute, request, services));
	}

	[Theory]
	[InlineData("/users/{id}", "/users/4%2F2")]
	[InlineData("/a/{ID}/b/{id}", "/a/4%2F2/b/4%2F2")]
	[InlineData("/a/{idx}/{id}", "/a/{idx}/4%2F2")]
	[InlineData("/a/{id", "/a/{id")]
	[InlineData("{id}", "4%2F2")]
	[InlineData("/a/{}/{i}", "/a/{}/{i}")]
	public void AddPathString_ReplacesEveryPlaceholder_IgnoringCase(string path, string expected)
	{
		Assert.Equal(expected, path.AddPathString(new Dictionary<string, string> { ["id"] = "4/2" }));
		Assert.Equal(expected, path.AddPathString(new SortedList<string, string> { ["id"] = "4/2" }));
	}

	private sealed class Plain : IRestRequest;

	private sealed class AcceptTextInterceptor : IRestRequestInterceptor
	{
		public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			Assert.Equal("application/json", Assert.Single(context.Message.Headers.Accept).MediaType);
			context.Message.Headers.Accept.Add(new Net.Http.Headers.MediaTypeWithQualityHeaderValue("text/plain"));
			return ValueTask.CompletedTask;
		}
	}

	private sealed class VendorTypeComposer : IRestRequestComposer
	{
		public int Order => 120;

		public bool CanCompose(RestRequestContext context) => context.Message.Content is not null;

		public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			Net.Http.Headers.MediaTypeHeaderValue type = context.Message.Content!.Headers.ContentType!;
			Assert.Equal("application/json", type.MediaType);
			type.MediaType = "application/vnd.rows+json";
			return ValueTask.CompletedTask;
		}
	}

	private sealed class UserRequest(int id) : IRestPathString
	{
		public IDictionary<string, string> GetPathString() =>
			new Dictionary<string, string> { ["id"] = id.ToString(Globalization.CultureInfo.InvariantCulture) };
	}

	private sealed class FixedUserRequest : IRestPathString
	{
		private static readonly Dictionary<string, string> Values = new() { ["id"] = "42" };

		public IDictionary<string, string> GetPathString() => Values;
	}

	private sealed class UserPostsRequest : IRestPathString, IRestQueryString
	{
		public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = "42" };

		public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?> { ["page"] = "1" };
	}

	private sealed class RowBody(int id) : IRestString
	{
		public object GetStringContent() => new Row(id);
	}

	private sealed class Flagged(bool on) : IRestRequest
	{
		public bool On => on;
	}

	private sealed class FlagComposer : IRestRequestComposer
	{
		public bool CanCompose(RestRequestContext context) => context.Request is Flagged { On: true };

		public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			context.Message.RequestUri = new Uri(context.Message.RequestUri!.OriginalString + "?on=1", UriKind.Relative);
			return ValueTask.CompletedTask;
		}
	}

	private sealed class SuffixComposer : IRestRequestComposer
	{
		public int Order => 15;

		public bool CanCompose(RestRequestContext context) => context.Request is UserPostsRequest;

		public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
		{
			context.Message.RequestUri = new Uri(context.Message.RequestUri!.OriginalString + "/posts", UriKind.Relative);
			return ValueTask.CompletedTask;
		}
	}
}
