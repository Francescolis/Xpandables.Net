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
using System.Text.Json.Serialization.Metadata;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Net.Http.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Reads a paged response in either of its forms: one JSON object, <c>{"pagination": …, "items": […]}</c>, or JSON Lines
/// (<see cref="PagedJsonLines"/>), whose pagination the response headers carry.
/// </summary>
public static class HttpResponseMessageExtensions
{
	/// <summary>
	/// Reads the paged response as an asynchronous paged enumerable: JSON Lines when its content type is
	/// <see cref="PagedJsonLines.MediaType"/> or <see cref="PagedJsonLines.NdjsonMediaType"/>, with the pagination of its
	/// headers (<see cref="PagedJsonLines.ReadPagination"/>), otherwise the paged JSON body.
	/// </summary>
	/// <typeparam name="TValue">The type of the items.</typeparam>
	/// <param name="response">The response.</param>
	/// <param name="jsonTypeInfo">The metadata of the items.</param>
	/// <param name="strategy">The pagination strategy of the sequence.</param>
	/// <param name="readerOptions">The limits of the paged JSON reader; <see langword="null"/> for
	/// <see cref="PagedJsonReaderOptions.Default"/>. Not used for JSON Lines, which has no header to bound.</param>
	/// <param name="continuationTokenParameter">The query parameter of the <c>rel="next"</c> URL that carries the
	/// continuation token of a JSON Lines response.</param>
	/// <param name="cancellationToken">The token of the sequence's whole life.</param>
	/// <returns>The items, as they are read.</returns>
	public static IAsyncPagedEnumerable<TValue?> ReadFromJsonAsAsyncPagedEnumerable<TValue>(this HttpResponseMessage response,
		JsonTypeInfo<TValue> jsonTypeInfo,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		PagedJsonReaderOptions? readerOptions = null,
		string continuationTokenParameter = PagedJsonLines.ContinuationTokenParameter,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(response);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return PagedJsonLines.IsJsonLines(response.Content.Headers.ContentType?.MediaType)
			? response.Content.ReadFromJsonLinesAsAsyncPagedEnumerable(
				jsonTypeInfo,
				PagedJsonLines.ReadPagination(response.Headers, continuationTokenParameter),
				strategy,
				cancellationToken)
			: response.Content.ReadFromJsonAsAsyncPagedEnumerable(jsonTypeInfo, strategy, readerOptions, cancellationToken);
	}
}
