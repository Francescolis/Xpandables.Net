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
using System.Text.Json.Serialization;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// The shape of a paged response body, <c>{"pagination":{…},"items":[…]}</c>, declared to OpenAPI by
/// <c>WithXAsyncPagedSupport</c>. <see cref="AsyncPagedResult{TResult}"/> writes the body; no instance of this type is
/// serialized. The body always writes the fixed names <c>pagination</c> and <c>items</c>, and the pagination members
/// (<c>totalCount</c>, <c>pageSize</c>, <c>currentPage</c>, <c>continuationToken</c>) in camelCase whatever the serializer
/// options. For Native AOT document generation, add it to the application's JSON context.
/// </summary>
/// <typeparam name="TResult">The type of the items.</typeparam>
public sealed class AsyncPagedEnvelope<TResult>
{
	/// <summary>Gets the pagination of the page.</summary>
	[JsonPropertyName("pagination")]
	public required Pagination Pagination { get; init; }

	/// <summary>Gets the items of the page.</summary>
	[JsonPropertyName("items")]
	public required IReadOnlyList<TResult> Items { get; init; }
}
