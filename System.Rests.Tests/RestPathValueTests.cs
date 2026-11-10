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
using System.Rests.RequestBuilders;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>C1: a path value fills one segment; it cannot be empty or a dot segment, and no placeholder is sent as it is.</summary>
public sealed class RestPathValueTests
{
	[Theory]
	[InlineData("")]
	[InlineData(".")]
	[InlineData("..")]
	public void AddPathString_RejectsAValueThatIsNotASegment(string value)
	{
		ArgumentException exception = Assert.Throws<ArgumentException>(() =>
			"/files/{name}/meta".AddPathString(new Dictionary<string, string> { ["name"] = value }));

		Assert.Contains("'name'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void AddPathString_RejectsANullValue() =>
		Assert.Throws<ArgumentException>(() =>
			"/files/{name}".AddPathString(new Dictionary<string, string> { ["name"] = null! }));

	[Fact] // A value whose placeholder is not in the path fills nothing: it is not checked
	public void AddPathString_IgnoresAValueWithoutItsPlaceholder() =>
		Assert.Equal("/files", "/files".AddPathString(new Dictionary<string, string> { ["name"] = "" }));

	[Fact]
	public void AddPathString_KeepsAValueThatOnlyContainsDots() =>
		Assert.Equal("/files/a..b", "/files/{name}".AddPathString(new Dictionary<string, string> { ["name"] = "a..b" }));

	[Fact]
	public async Task Composer_NamesTheRequestTypeAndTheKey()
	{
		RestRequestContext context = Context(new FileRequest(".."), new RestGetAttribute("/files/{name}") { Location = RestSettings.Location.Path });

		ArgumentException exception = await Assert.ThrowsAsync<ArgumentException>(
			() => new RestPathStringComposer().ComposeAsync(context).AsTask());

		Assert.Contains(nameof(FileRequest), exception.Message, StringComparison.Ordinal);
		Assert.Contains("'name'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Factory_RejectsAPlaceholderLeftInThePath()
	{
		using ServiceProvider services = Services();
		RestRequestContext context = Context(
			new FileRequest("a"),
			new RestGetAttribute("/files/{name}/versions/{version}") { Location = RestSettings.Location.Path },
			services);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => new RestRequestFactory().CreateRequestAsync(context).AsTask());

		Assert.Contains("{version}", exception.Message, StringComparison.Ordinal);
		Assert.Contains(nameof(FileRequest), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Factory_SendsAFilledPath()
	{
		using ServiceProvider services = Services();
		RestRequestContext context = Context(
			new FileRequest("a b"),
			new RestGetAttribute("/files/{name}") { Location = RestSettings.Location.Path },
			services);

		using RestRequest request = await new RestRequestFactory().CreateRequestAsync(context);

		Assert.Equal("/files/a%20b", request.HttpRequestMessage.RequestUri!.OriginalString);
	}

	[Fact]
	public void AddPathString_RejectsAValueInAnyDictionary() =>
		Assert.Throws<ArgumentException>(() =>
			"/files/{name}".AddPathString(new SortedDictionary<string, string> { ["name"] = ".." }));

	[Fact]
	public void AddPathString_RejectsAValueWhosePlaceholderDiffersInCase()
	{
		ArgumentException exception = Assert.Throws<ArgumentException>(() =>
			"/files/{NAME}".AddPathString(new Dictionary<string, string> { ["name"] = ".." }));

		Assert.Equal("pathString", exception.ParamName);
	}

	[Fact]
	public async Task Factory_IgnoresBracesOutsideThePath()
	{
		using ServiceProvider services = Services();
		RestRequestContext context = Context(
			new FileRequest("a"),
			new RestGetAttribute("/files/{name}?filter={a}#{b}") { Location = RestSettings.Location.Path },
			services);

		using RestRequest request = await new RestRequestFactory().CreateRequestAsync(context);

		Assert.Equal("/files/a?filter={a}#{b}", request.HttpRequestMessage.RequestUri!.OriginalString);
	}

	private static ServiceProvider Services() => new ServiceCollection()
		.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }))
		.AddXRestRequestComposers()
		.BuildServiceProvider();

	private static RestRequestContext Context(IRestRequest request, RestAttribute attribute, IServiceProvider? services = null) => new()
	{
		Attribute = attribute,
		Request = request,
		Message = new HttpRequestMessage(),
		IsAborted = false,
		Services = services,
	};

	private sealed class FileRequest(string name) : IRestPathString
	{
		public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["name"] = name };
	}
}
