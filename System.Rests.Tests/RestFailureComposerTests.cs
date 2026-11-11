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
using System.Rests.ResponseBuilders;
using System.Text;

using Microsoft.Extensions.Options;

namespace System.Rests.Tests;

/// <summary>
/// A failure's body is read once: it becomes the failure result and, capped, the exception message.
/// </summary>
public sealed class RestFailureComposerTests
{
	private const string Prefix = "Response status code does not indicate success: ";

	private static async Task<RestResponse> ComposeAsync(string? body, string mediaType = "application/problem+json", int maxBodyLength = 4096)
	{
		var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict" };
		if (body is not null)
		{
			message.Content = new StringContent(body, Encoding.UTF8, mediaType);
			await message.Content.LoadIntoBufferAsync();
		}

		var composer = new RestResponseFailureComposer(Options.Create(new RestClientOptions { Logging = { MaxLoggedBodyLength = maxBodyLength } }));
		return await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });
	}

	[Fact]
	public async Task ProblemDetails_BecomeTheResult_AndTheMessage()
	{
		const string body = """{"title":"Taken","status":409,"detail":"The name is taken.","errors":{"name":["taken"]}}""";

		using RestResponse response = await ComposeAsync(body);

		Assert.Equal(HttpStatusCode.Conflict, response.Result.StatusCode);
		Assert.Equal("Taken", response.Result.Title);
		Assert.Equal("The name is taken.", response.Result.Detail);
		Assert.Equal("taken", Assert.Single(response.Result.Errors).Values.ToString());
		Assert.Equal($"{Prefix}409 (Conflict). {body}", response.Result.Exception!.Message);
	}

	[Theory]
	[InlineData("plain words", "text/plain")]
	[InlineData("<html><body>Bad gateway</body></html>", "text/html")]
	public async Task OtherBodies_AreTheMessage(string body, string mediaType)
	{
		using RestResponse response = await ComposeAsync(body, mediaType);

		Assert.Equal(HttpStatusCode.Conflict, response.Result.StatusCode);
		Assert.Equal($"{Prefix}409 (Conflict). {body}", response.Result.Exception!.Message);
		Assert.Equal(HttpStatusCode.Conflict, Assert.IsType<HttpRequestException>(response.Result.Exception).StatusCode);
	}

	[Fact]
	public async Task LongBody_IsCappedInTheMessage()
	{
		string body = new('x', 50);

		using RestResponse response = await ComposeAsync(body, "text/plain", maxBodyLength: 10);

		Assert.Equal($"{Prefix}409 (Conflict). xxxxxxxxxx…[truncated]", response.Result.Exception!.Message);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	public async Task NoBody_IsTheStatusAlone(string? body)
	{
		using RestResponse response = await ComposeAsync(body);

		Assert.Equal($"{Prefix}409 (Conflict).", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task Message_IsBuiltOnce()
	{
		string body = new('x', 2000);
		var costs = new List<long>();
		for (int send = 0; send < 5; send++)
		{
			var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = new StringContent(body, Encoding.UTF8, "text/plain") };
			await message.Content.LoadIntoBufferAsync();
			var composer = new RestResponseFailureComposer(Options.Create(new RestClientOptions()));
			var context = new RestResponseContext { Message = message, Request = new Plain() };
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<RestResponse> pending = composer.ComposeAsync(context);
			costs.Add(GC.GetAllocatedBytesForCurrentThread() - before);

			// Measured only when composed on this thread, before returning.
			Assert.True(pending.IsCompleted);
			(await pending).Dispose();
		}

		// The body as text (about 4 KB) and the message holding it (about 4 KB): a second copy of the message would be
		// about 4 KB more.
		Assert.True(costs.Min() <= 9000, string.Join(", ", costs));
	}

	[Fact]
	public async Task JsonBody_IsNotDecodedWhole()
	{
		string body = "{\"title\":\"Conflit\",\"status\":409,\"detail\":\"" + new string('x', 1950) + "\"}";
		var costs = new List<long>();
		for (int send = 0; send < 5; send++)
		{
			var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = new StringContent(body, Encoding.UTF8, "application/json") };
			await message.Content.LoadIntoBufferAsync();
			var composer = new RestResponseFailureComposer(Options.Create(new RestClientOptions()));
			var context = new RestResponseContext { Message = message, Request = new Plain() };
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask<RestResponse> pending = composer.ComposeAsync(context);
			costs.Add(GC.GetAllocatedBytesForCurrentThread() - before);

			Assert.True(pending.IsCompleted);
			(await pending).Dispose();
		}

		// The detail the result keeps (about 4 KB, the one decoded copy of the body) and the message holding the excerpt (about
		// 4 KB); the body is read into a pooled buffer and parsed as UTF-8, never decoded whole: a second copy would be about 4 KB more.
		Assert.True(costs.Min() <= 9000, string.Join(", ", costs));
	}

	[Fact]
	public async Task Body_StaysReadableAfterTheComposer()
	{
		const string body = """{"title":"Conflit","status":409}""";
		var message = new HttpResponseMessage(HttpStatusCode.Conflict)
		{
			Content = new StreamContent(new ForwardOnlyStream(Encoding.UTF8.GetBytes(body))),
		};
		var composer = new RestResponseFailureComposer();

		(await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() })).Dispose();

		Assert.Equal(0, (await message.Content.ReadAsStreamAsync()).Position);
		Assert.Equal(body, await message.Content.ReadAsStringAsync());
	}

	[Fact]
	public async Task Body_InUtf16_LosesItsByteOrderMark()
	{
		var content = new ByteArrayContent([.. Encoding.Unicode.Preamble.ToArray(), .. Encoding.Unicode.GetBytes("café fermé")]);
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain") { CharSet = "utf-16" };
		var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = content };
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal("café fermé", response.Result.Title);
		Assert.Equal($"{Prefix}409 (Conflict). café fermé", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task Body_InUtf16WithoutCharset_IsDetectedFromItsByteOrderMark()
	{
		var content = new ByteArrayContent([.. Encoding.Unicode.Preamble.ToArray(), .. Encoding.Unicode.GetBytes("café fermé")]);
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
		var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = content };
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal("café fermé", response.Result.Title);
		Assert.Equal($"{Prefix}409 (Conflict). café fermé", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task Body_InUtf16BigEndianWithoutCharset_IsDetectedFromItsByteOrderMark()
	{
		var content = new ByteArrayContent([.. Encoding.BigEndianUnicode.Preamble.ToArray(), .. Encoding.BigEndianUnicode.GetBytes("café fermé")]);
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
		var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = content };
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal("café fermé", response.Result.Title);
		Assert.Equal($"{Prefix}409 (Conflict). café fermé", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task Body_InUtf32WithoutCharset_IsDetectedFromItsByteOrderMark()
	{
		var content = new ByteArrayContent([.. Encoding.UTF32.Preamble.ToArray(), .. Encoding.UTF32.GetBytes("café fermé")]);
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
		var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = content };
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal("café fermé", response.Result.Title);
	}

	[Fact]
	public async Task Body_WithAnUnsupportedCharset_IsReadAsUtf8()
	{
		var content = new ByteArrayContent(Encoding.UTF8.GetBytes("café fermé"));
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain") { CharSet = "utf-7" };
		var message = new HttpResponseMessage(HttpStatusCode.Conflict) { ReasonPhrase = "Conflict", Content = content };
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal("café fermé", response.Result.Title);
	}

	[Theory]
	[InlineData("plain text")]
	[InlineData("""{"a":"é"}""")]
	public async Task Body_WithNoRoomForAnExcerpt_StillMarksTheTruncation(string body)
	{
		using RestResponse response = await ComposeAsync(body, maxBodyLength: 0);

		Assert.Equal($"{Prefix}409 (Conflict). …[truncated]", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task JsonBody_WithMultiByteCharacters_IsCutAtTheLimitInCharacters()
	{
		const string body = """{"a":"éééééééééé"}""";

		using RestResponse response = await ComposeAsync(body, maxBodyLength: 10);

		Assert.Equal($"{Prefix}409 (Conflict). {body[..10]}…[truncated]", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task JsonBody_AsLongAsTheLimit_IsNotTruncated()
	{
		const string body = """{"a":"é"}""";

		using RestResponse response = await ComposeAsync(body, maxBodyLength: body.Length);

		Assert.Equal($"{Prefix}409 (Conflict). {body}", response.Result.Exception!.Message);
	}

	[Fact]
	public async Task UnbufferedBody_OfUnknownLength_IsBufferedAndReadWhole()
	{
		string body = new('x', 20_000);
		var message = new HttpResponseMessage(HttpStatusCode.Conflict)
		{
			ReasonPhrase = "Conflict",
			Content = new StreamContent(new ForwardOnlyStream(Encoding.UTF8.GetBytes(body))),
		};
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal(body, response.Result.Title);
	}

	[Fact]
	public async Task Body_InAnotherCharset_IsDecodedWithIt()
	{
		var message = new HttpResponseMessage(HttpStatusCode.Conflict)
		{
			ReasonPhrase = "Conflict",
			Content = new StringContent("café fermé", Encoding.Latin1, "text/plain"),
		};
		var composer = new RestResponseFailureComposer();

		using RestResponse response = await composer.ComposeAsync(new RestResponseContext { Message = message, Request = new Plain() });

		Assert.Equal("café fermé", response.Result.Title);
		Assert.Equal($"{Prefix}409 (Conflict). café fermé", response.Result.Exception!.Message);
	}

	private sealed class ForwardOnlyStream(byte[] data) : Stream
	{
		private readonly MemoryStream _inner = new(data);

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, Math.Min(count, 1000));
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	private sealed class Plain : IRestRequest;
}
