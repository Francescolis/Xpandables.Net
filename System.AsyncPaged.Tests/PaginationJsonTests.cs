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
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace System.AsyncPaged.Tests;

/// <summary>
/// The pagination of a paged JSON body: a fixed contract — <c>totalCount</c>, <c>pageSize</c>, <c>currentPage</c>,
/// <c>continuationToken</c>, always written, whatever the items' options — read back with any casing.
/// </summary>
public sealed class PaginationJsonTests
{
	private static readonly Pagination s_pagination = Pagination.Create(2, 1, "next", totalCount: 3);

	[Fact]
	public async Task WithoutANamingPolicy_TheMembersAreCamelCase()
	{
		string json = await SerializeAsync(PagedIntContext.Default.Int32, s_pagination);

		Assert.Equal("""{"pagination":{"totalCount":3,"pageSize":2,"currentPage":1,"continuationToken":"next"},"items":[1,2]}""", json);
	}

	[Fact]
	public async Task TheMembers_AreCamelCase_WhateverTheNamingPolicy()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

		string json = await SerializeAsync(typeInfo, s_pagination);

		Assert.Equal("""{"pagination":{"totalCount":3,"pageSize":2,"currentPage":1,"continuationToken":"next"},"items":[1,2]}""", json);
		Assert.Equal(s_pagination, await ReadPaginationAsync(json, typeInfo));
	}

	[Fact]
	public async Task TheNulls_AreWritten_WhateverTheIgnoreCondition()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

		string json = await SerializeAsync(typeInfo, Pagination.Create(2, 1));

		Assert.Equal("""{"pagination":{"totalCount":null,"pageSize":2,"currentPage":1,"continuationToken":null},"items":[1,2]}""", json);
		Assert.Equal(Pagination.Create(2, 1), await ReadPaginationAsync(json, typeInfo));
	}

	[Fact]
	public async Task TheZeros_AreWritten_WhateverTheIgnoreCondition()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault });

		string json = await SerializeAsync(typeInfo, Pagination.FromTotalCount(0));

		Assert.Equal("""{"pagination":{"totalCount":0,"pageSize":0,"currentPage":0,"continuationToken":null},"items":[1,2]}""", json);
		Assert.Equal(Pagination.FromTotalCount(0), await ReadPaginationAsync(json, typeInfo));
	}

	[Fact] // a reader whose four members are required and case-insensitive (PaginationJsonContext) reads any server's body
	public async Task AStrictReader_ReadsTheBody_WhateverTheServersOptions()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions
		{
			PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
			DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
		});

		string json = await SerializeAsync(typeInfo, Pagination.FromTotalCount(0));
		using JsonDocument document = JsonDocument.Parse(json);
		string raw = document.RootElement.GetProperty("pagination").GetRawText();

		Assert.Equal(Pagination.FromTotalCount(0), JsonSerializer.Deserialize(raw, PaginationJsonContext.Default.Pagination));
	}

	[Fact]
	public async Task OtherCasings_AreRead()
	{
		const string json = """{"pagination":{"TotalCount":3,"PAGESIZE":2,"currentpage":1,"ContinuationToken":"next"},"items":[1,2]}""";

		Assert.Equal(s_pagination, await ReadPaginationAsync(json, PagedIntContext.Default.Int32));
	}

	[Fact]
	public async Task TheEncoderOfTheOptions_EncodesTheToken()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions
		{
			Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
		});

		string json = await SerializeAsync(typeInfo, Pagination.Create(2, 1, "a+b"));

		Assert.Contains("\"continuationToken\":\"a+b\"", json, StringComparison.Ordinal);
		Assert.Equal("a+b", (await ReadPaginationAsync(json, typeInfo)).ContinuationToken);
	}

	[Fact] // the context serializes the stored members only, in camelCase
	public void PaginationJsonContext_WritesTheStoredMembersInCamelCase()
	{
		string json = JsonSerializer.Serialize(s_pagination, PaginationJsonContext.Default.Pagination);

		Assert.Equal("""{"totalCount":3,"pageSize":2,"currentPage":1,"continuationToken":"next"}""", json);
		Assert.Equal(s_pagination, JsonSerializer.Deserialize(json, PaginationJsonContext.Default.Pagination));
	}

	[Theory] // an escaped name is its unescaped text; a member given twice keeps its last value
	[InlineData("""{"page\u0053ize":2,"current\u0050age":1}""", null, 2, 1, null)]
	[InlineData("""{"pageSize":2,"pageSize":5,"totalCount":null,"continuationToken":"t"}""", null, 5, 0, "t")]
	public async Task Reading_EscapedNamesAndRepeatedMembers(string pagination, int? totalCount, int pageSize, int currentPage, string? token)
	{
		string json = """{"pagination":""" + pagination + ""","items":[1]}""";

		Assert.Equal(Pagination.Create(pageSize, currentPage, token, totalCount), await ReadPaginationAsync(json, PagedIntContext.Default.Int32));
	}

	[Theory] // not an object, a count beyond 32 bits or not whole, a token that is not a string
	[InlineData("[]")]
	[InlineData("5")]
	[InlineData("""{"pageSize":3000000000}""")]
	[InlineData("""{"pageSize":1.5}""")]
	[InlineData("""{"totalCount":"3"}""")]
	[InlineData("""{"continuationToken":7}""")]
	public async Task Reading_AMalformedPagination_IsAJsonException(string pagination)
	{
		string json = """{"pagination":""" + pagination + ""","items":[1]}""";

		await Assert.ThrowsAsync<JsonException>(() => ReadPaginationAsync(json, PagedIntContext.Default.Int32));
	}

	private static JsonTypeInfo<int> TypeInfo(JsonSerializerOptions options)
	{
		options.TypeInfoResolver = PagedIntContext.Default;
		return (JsonTypeInfo<int>)options.GetTypeInfo(typeof(int));
	}

	private static async Task<string> SerializeAsync(JsonTypeInfo<int> typeInfo, Pagination pagination)
	{
		using var stream = new MemoryStream();
		await using IAsyncPagedEnumerable<int> paged = new[] { 1, 2 }.ToAsyncEnumerable().ToAsyncPagedEnumerable(pagination);
		await JsonSerializer.SerializeAsyncPaged(stream, paged, typeInfo);
		return Encoding.UTF8.GetString(stream.ToArray());
	}

	private static async Task<Pagination> ReadPaginationAsync(string json, JsonTypeInfo<int> typeInfo)
	{
		await using IAsyncPagedEnumerable<int> paged =
			JsonSerializer.DeserializeAsyncPagedEnumerable(new MemoryStream(Encoding.UTF8.GetBytes(json)), typeInfo);
		return await paged.GetPaginationAsync();
	}
}
