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
			Assert.True(pending.IsCompletedSuccessfully);
			context.Message.Dispose();
		}

		// The body (about 110 bytes), its content and the content type; no stream, writer or second copy.
		Assert.True(costs.Min() <= 700, string.Join(", ", costs));
	}

	private sealed class PatchRequest : IRestPatch
	{
		public Collection<IPatchOperation> PatchOperations { get; } = [Patch.Replace("/name", "Jane"), Patch.Test("/version", 2)];
	}

	private sealed class LongPatchRequest : IRestPatch
	{
		internal const int Operations = 200;

		public Collection<IPatchOperation> PatchOperations { get; } =
			[.. Enumerable.Range(0, Operations).Select(index => Patch.Replace($"/items/{index}", "a long enough value"))];
	}
}
