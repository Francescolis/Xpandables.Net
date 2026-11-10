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
using System.Net;
using System.Net.Http.Headers;
using System.Results;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>
/// A response is composed in one pass: what it is (empty, binary, a failure) is read once, and its headers are copied
/// once, into the result.
/// </summary>
public sealed class RestResponsePassTests
{
	private static ServiceProvider Services() => new ServiceCollection()
		.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }))
		.AddXRestResponseComposers()
		.BuildServiceProvider();

	private static async Task<HttpResponseMessage> BufferedAsync(string body, string mediaType, HttpStatusCode status = HttpStatusCode.OK)
	{
		var message = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
		message.Headers.Add("X-Id", ["1", "2"]);
		message.Headers.Add("X-One", "only");
		await message.Content.LoadIntoBufferAsync();
		return message;
	}

	private static RestResponseContext Context(HttpResponseMessage message, IRestRequest request, IServiceProvider services) => new()
	{
		Message = message,
		Request = request,
		Services = services,
	};

	[Fact]
	public async Task JsonResult_CostsTheValueAndTheResult()
	{
		using ServiceProvider services = Services();
		var factory = new RestResponseFactory();
		var costs = new List<long>();
		for (int send = 0; send < 5; send++)
		{
			using HttpResponseMessage message = await BufferedAsync("""{"Id":42}""", "application/json");
			RestResponseContext context = Context(message, new RowRequest(), services);
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<RestResponse> pending = factory.CreateResponseAsync(context);
			costs.Add(GC.GetAllocatedBytesForCurrentThread() - before);

			// Measured only when composed on this thread, before returning.
			Assert.True(pending.IsCompleted);
			using RestResponse response = await pending;
			Assert.Equal(42, Assert.IsType<Result<Row>>(response.Result).Value!.Id);
		}

		// The least of several sends: the first ones pay for what is created once (metadata, pooled buffers).
		Assert.True(costs.Min() <= 1200, string.Join(", ", costs));
	}

	[Fact] // C8: only the headers a caller acts on travel with the result; every header stays on the response
	public async Task Result_CarriesTheAllowListedHeaders_TheResponseCarriesThemAll()
	{
		using ServiceProvider services = Services();
		using HttpResponseMessage message = await BufferedAsync("""{"Id":42}""", "application/json");
		message.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
		message.Headers.TryAddWithoutValidation("Link", ["<a>; rel=next", "<b>; rel=last"]);
		message.Content.Headers.ContentLanguage.Add("fr");
		message.Headers.TryAddWithoutValidation("Set-Cookie", "session=secret");

		using RestResponse response = await new RestResponseFactory().CreateResponseAsync(Context(message, new RowRequest(), services));

		Assert.Equal("\"v1\"", response.Result.Headers["ETag"]!.Values.ToString());
		Assert.Equal("<a>; rel=next,<b>; rel=last", response.Result.Headers["Link"]!.Values.ToString());
		Assert.Equal("fr", response.Result.Headers["Content-Language"]!.Values.ToString());
		Assert.False(response.Result.Headers.ContainsKey("X-Id"));
		Assert.False(response.Result.Headers.ContainsKey("Set-Cookie"));
		Assert.Equal(["1", "2"], response.Headers!.GetValues("X-Id"));
	}

	[Fact] // C8: a header named in ForwardedResponseHeaders travels with the result too
	public async Task ForwardedResponseHeaders_AreCarriedIntoTheResult()
	{
		using ServiceProvider services = Services();
		using HttpResponseMessage message = await BufferedAsync("""{"Id":42}""", "application/json");
		RestResponseContext context = new()
		{
			Message = message,
			Request = new RowRequest(),
			Services = services,
			Options = new RestClientOptions { ForwardedResponseHeaders = ["X-Id"] },
		};

		using RestResponse response = await new RestResponseFactory().CreateResponseAsync(context);

		Assert.Equal("1,2", response.Result.Headers["X-Id"]!.Values.ToString());
		Assert.False(response.Result.Headers.ContainsKey("X-One"));
	}

	[Fact] // C8: a name in ForwardedResponseHeaders matches a received header whatever its case
	public async Task ForwardedResponseHeaders_MatchTheNameIgnoringCase()
	{
		using ServiceProvider services = Services();
		using HttpResponseMessage message = await BufferedAsync("""{"Id":42}""", "application/json");
		RestResponseContext context = new()
		{
			Message = message,
			Request = new RowRequest(),
			Services = services,
			Options = new RestClientOptions { ForwardedResponseHeaders = ["x-id"] },
		};

		using RestResponse response = await new RestResponseFactory().CreateResponseAsync(context);

		Assert.Equal("1,2", response.Result.Headers["x-id"]!.Values.ToString());
	}

	[Fact] // C8: a content header named in ForwardedResponseHeaders travels with the result too
	public async Task ForwardedResponseHeaders_IncludeAContentHeaderByName()
	{
		using ServiceProvider services = Services();
		using HttpResponseMessage message = await BufferedAsync("""{"Id":42}""", "application/json");
		RestResponseContext context = new()
		{
			Message = message,
			Request = new RowRequest(),
			Services = services,
			Options = new RestClientOptions { ForwardedResponseHeaders = ["Content-Type"] },
		};

		using RestResponse response = await new RestResponseFactory().CreateResponseAsync(context);

		Assert.Equal("application/json; charset=utf-8", response.Result.Headers["Content-Type"]!.Values.ToString());
	}

	[Theory]
	[InlineData("application/octet-stream", true)]
	[InlineData("image/png", true)]
	[InlineData("AUDIO/mpeg", true)]
	[InlineData("video/mp4", true)]
	[InlineData("application/pdf", true)]
	[InlineData("application/zip", true)]
	[InlineData("application/x-7z-compressed", true)]
	[InlineData("application/x-msdownload", true)]
	[InlineData("application/vnd.ms-excel", true)]
	[InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", true)]
	[InlineData("application/json", false)]
	[InlineData("text/plain", false)]
	[InlineData("application/problem+json", false)]
	public async Task Body_IsAStreamWhenBinary_TextOtherwise(string mediaType, bool binary)
	{
		using ServiceProvider services = Services();
		HttpResponseMessage message = await BufferedAsync("abc", mediaType);
		message.Content.Headers.ContentType = new Net.Http.Headers.MediaTypeHeaderValue(mediaType);

		using RestResponse response = await new RestResponseFactory().CreateResponseAsync(Context(message, new Plain(), services));

		if (binary)
		{
			_ = Assert.IsAssignableFrom<Stream>(response.Result.GetObjectValue());
		}
		else
		{
			Assert.Equal("abc", response.Result.GetObjectValue());
			message.Dispose();
		}
	}

	[Fact]
	public async Task EmptySuccess_HasNoValue_AndFailure_IsAFailure()
	{
		using ServiceProvider services = Services();
		var factory = new RestResponseFactory();
		using HttpResponseMessage empty = await BufferedAsync("", "application/json");
		using HttpResponseMessage failure = await BufferedAsync("""{"title":"Nope","status":409}""", "application/problem+json", HttpStatusCode.Conflict);

		using RestResponse none = await factory.CreateResponseAsync(Context(empty, new RowRequest(), services));
		using RestResponse failed = await factory.CreateResponseAsync(Context(failure, new RowRequest(), services));

		Assert.True(none.Result.IsSuccess);
		Assert.Null(none.Result.GetObjectValue());
		Assert.Equal(HttpStatusCode.Conflict, failed.Result.StatusCode);
		Assert.Equal("Nope", failed.Result.Title);
	}

	private sealed class Plain : IRestRequest;

	private sealed class RowRequest : IRestRequestResult<Row>;
}
