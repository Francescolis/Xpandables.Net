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
using System.Collections.ObjectModel;
using System.Rests.RequestBuilders;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using static System.Rests.RestSettings;

namespace System.Rests.Tests;

/// <summary>
/// A JSON Patch body is labelled as a JSON body is (<c>charset=utf-8</c>) and written once, from a reused buffer.
/// </summary>
public sealed class RestPatchBodyTests
{
	private static readonly RestPatchAttribute Attribute = new("/items/7") { IsSecured = false };

	private static RestRequestContext Context(IRestRequest request) => new()
	{
		Attribute = Attribute,
		Request = request,
		Message = new HttpRequestMessage(),
		IsAborted = false,
	};

	[Fact]
	public async Task Body_IsLabelledUtf8_AndHoldsTheOperations()
	{
		RestRequestContext context = Context(new PatchRequest());

		await new RestPatchComposer(new TestJsonSerializerContext()).ComposeAsync(context);

		HttpContent content = context.Message.Content!;
		Assert.Equal("application/json-patch+json; charset=utf-8", content.Headers.ContentType!.ToString());
		Assert.Equal(
			"""[{"op":"replace","path":"/name","value":"Jane"},{"op":"test","path":"/version","value":2}]""",
			Encoding.UTF8.GetString(await content.ReadAsByteArrayAsync()));
	}

	[Theory]
	[InlineData(10, 30, 5, 0)]
	[InlineData(10, 30, 5, 250)]
	public async Task TimeOnlyValue_IsWrittenAsSystemTextJsonWritesIt(int hour, int minute, int second, int millisecond)
	{
		var time = new TimeOnly(hour, minute, second, millisecond);
		RestRequestContext context = Context(new TimePatchRequest(time));

		await new RestPatchComposer(new TestJsonSerializerContext()).ComposeAsync(context);

		using JsonDocument operations = JsonDocument.Parse(await context.Message.Content!.ReadAsByteArrayAsync());
		Assert.Equal(JsonSerializer.Serialize(time).Trim('"'), operations.RootElement[0].GetProperty("value").GetString());
	}

	[Fact]
	public async Task Bodies_AreIndependent()
	{
		var composer = new RestPatchComposer(new TestJsonSerializerContext());
		RestRequestContext first = Context(new PatchRequest());
		RestRequestContext second = Context(new LongPatchRequest());

		await composer.ComposeAsync(first);
		await composer.ComposeAsync(second);

		Assert.Equal(
			"""[{"op":"replace","path":"/name","value":"Jane"},{"op":"test","path":"/version","value":2}]""",
			Encoding.UTF8.GetString(await first.Message.Content!.ReadAsByteArrayAsync()));
		using JsonDocument operations = JsonDocument.Parse(await second.Message.Content!.ReadAsByteArrayAsync());
		Assert.Equal(LongPatchRequest.Operations, operations.RootElement.GetArrayLength());
		Assert.Equal("/items/199", operations.RootElement[199].GetProperty("path").GetString());
	}

	[Fact]
	public async Task BodyOverTheKeptSize_ThenASmallOne_AreBothWritten()
	{
		var composer = new RestPatchComposer(new TestJsonSerializerContext());
		RestRequestContext huge = Context(new LongPatchRequest(4000));
		RestRequestContext small = Context(new PatchRequest());

		await composer.ComposeAsync(huge);
		await composer.ComposeAsync(small);

		using JsonDocument operations = JsonDocument.Parse(await huge.Message.Content!.ReadAsByteArrayAsync());
		Assert.True(huge.Message.Content.Headers.ContentLength > 64 * 1024);
		Assert.Equal(4000, operations.RootElement.GetArrayLength());
		Assert.Equal(
			"""[{"op":"replace","path":"/name","value":"Jane"},{"op":"test","path":"/version","value":2}]""",
			Encoding.UTF8.GetString(await small.Message.Content!.ReadAsByteArrayAsync()));
	}

	[Fact]
	public async Task FailureMidWrite_LeavesTheNextBodyWhole()
	{
		// Metadata for the test's types only: the value of type Unknown has none.
		var composer = new RestPatchComposer(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));

		_ = await Assert.ThrowsAsync<RestConfigurationException>(() => composer.ComposeAsync(Context(new UnknownValueRequest())).AsTask());
		RestRequestContext next = Context(new PatchRequest());
		await composer.ComposeAsync(next);

		Assert.Equal(
			"""[{"op":"replace","path":"/name","value":"Jane"},{"op":"test","path":"/version","value":2}]""",
			Encoding.UTF8.GetString(await next.Message.Content!.ReadAsByteArrayAsync()));
	}

	[Fact]
	public async Task ComposeWithinACompose_LeavesBothBodiesWhole()
	{
		RestRequestContext outer = Context(new NestingRequest());

		await new RestPatchComposer(new TestJsonSerializerContext()).ComposeAsync(outer);

		Assert.Equal(
			"""[{"op":"replace","path":"/nested","value":"inner composed"},{"op":"replace","path":"/after","value":"x"}]""",
			Encoding.UTF8.GetString(await outer.Message.Content!.ReadAsByteArrayAsync()));
		Assert.Equal(
			"""[{"op":"replace","path":"/name","value":"Jane"},{"op":"test","path":"/version","value":2}]""",
			NestedConverter.Inner);
	}

	[Fact]
	public void Body_IsWrittenOnce()
	{
		var composer = new RestPatchComposer(new TestJsonSerializerContext());
		var costs = new List<long>();
		for (int send = 0; send < 5; send++)
		{
			RestRequestContext context = Context(new PatchRequest());
			long before = GC.GetAllocatedBytesForCurrentThread();
			ValueTask pending = composer.ComposeAsync(context);
			costs.Add(GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.True(pending.IsCompleted);
			context.Message.Dispose();
		}

		// The body (about 110 bytes), its content and the content type; no stream, writer or second copy.
		Assert.True(costs.Min() <= 700, string.Join(", ", costs));
	}

	private sealed class PatchRequest : IRestPatch
	{
		public Collection<IPatchOperation> PatchOperations { get; } = [Patch.Replace("/name", "Jane"), Patch.Test("/version", 2)];
	}

	private sealed class TimePatchRequest(TimeOnly time) : IRestPatch
	{
		public Collection<IPatchOperation> PatchOperations { get; } = [Patch.Replace("/at", time)];
	}

	private sealed class LongPatchRequest(int operations = LongPatchRequest.Operations) : IRestPatch
	{
		internal const int Operations = 200;

		public Collection<IPatchOperation> PatchOperations { get; } =
			[.. Enumerable.Range(0, operations).Select(index => Patch.Replace($"/items/{index}", "a long enough value"))];
	}

	// A first operation written, then a value without metadata: the compose fails halfway through the body.
	private sealed class UnknownValueRequest : IRestPatch
	{
		public Collection<IPatchOperation> PatchOperations { get; } = [Patch.Replace("/name", "Jane"), Patch.Replace("/when", new Unknown())];
	}

	private sealed class Unknown;

	private sealed class NestingRequest : IRestPatch
	{
		public Collection<IPatchOperation> PatchOperations { get; } = [Patch.Replace("/nested", new Nested()), Patch.Replace("/after", "x")];
	}

	// A value whose converter composes another patch on the same thread, while the outer one is being written.
	[JsonConverter(typeof(NestedConverter))]
	private sealed class Nested;

	private sealed class NestedConverter : JsonConverter<Nested>
	{
		internal static string? Inner { get; private set; }

		public override Nested Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
			throw new NotSupportedException();

		public override void Write(Utf8JsonWriter writer, Nested value, JsonSerializerOptions options)
		{
			RestRequestContext inner = Context(new PatchRequest());
			new RestPatchComposer(new TestJsonSerializerContext()).ComposeAsync(inner).GetAwaiter().GetResult();
			Inner = Encoding.UTF8.GetString(inner.Message.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult());
			writer.WriteStringValue("inner composed");
		}
	}
}
