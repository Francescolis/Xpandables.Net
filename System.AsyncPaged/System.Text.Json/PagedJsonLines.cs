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
using System.Globalization;
using System.Net.Http.Headers;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// The JSON Lines form of a paged response, shared by the server (Xpandables.AspNetCore.AsyncPaged) and the clients
/// (Xpandables.Rests, <c>HttpResponseMessage.ReadFromJsonAsAsyncPagedEnumerable</c>).
/// </summary>
/// <remarks>
/// <para>A paged response is one JSON object, <c>{"pagination": …, "items": […]}</c>, unless the client asks for JSON
/// Lines (<c>Accept: application/jsonl</c>, or <c>application/x-ndjson</c>): the body is then the items, one compact JSON
/// value per line, and the pagination known when the response starts travels in headers — <see cref="TotalCountHeader"/>,
/// <see cref="PageSizeHeader"/> and <see cref="CurrentPageHeader"/>, each sent when its value is known, and the
/// continuation token in <c>Link: &lt;url&gt;; rel="next"</c>, as the <see cref="ContinuationTokenParameter"/> query
/// parameter of that URL.</para>
/// <para>A client reading JSON Lines gets an <see cref="IAsyncPagedEnumerable{T}"/> whose pagination is what those
/// headers carry, <see cref="Pagination.Empty"/> when they carry nothing.</para>
/// </remarks>
public static class PagedJsonLines
{
	/// <summary>The media type of JSON Lines, written by the server: <c>application/jsonl</c>.</summary>
	public const string MediaType = "application/jsonl";

	/// <summary>The other name of the format (newline-delimited JSON), accepted from a client and read by the clients:
	/// <c>application/x-ndjson</c>.</summary>
	public const string NdjsonMediaType = "application/x-ndjson";

	/// <summary>The response header of the total number of items: <c>X-Total-Count</c>.</summary>
	public const string TotalCountHeader = "X-Total-Count";

	/// <summary>The response header of the page size: <c>X-Page-Size</c>.</summary>
	public const string PageSizeHeader = "X-Page-Size";

	/// <summary>The response header of the current page: <c>X-Current-Page</c>.</summary>
	public const string CurrentPageHeader = "X-Current-Page";

	/// <summary>The query parameter of the <c>rel="next"</c> URL that carries the continuation token, by default:
	/// <c>continuationToken</c>.</summary>
	public const string ContinuationTokenParameter = "continuationToken";

	/// <summary>Whether <paramref name="mediaType"/> is JSON Lines (<see cref="MediaType"/> or
	/// <see cref="NdjsonMediaType"/>, any casing).</summary>
	/// <param name="mediaType">A media type, without parameters.</param>
	/// <returns><see langword="true"/> for a JSON Lines media type.</returns>
	public static bool IsJsonLines(string? mediaType) =>
		string.Equals(mediaType, MediaType, StringComparison.OrdinalIgnoreCase)
		|| string.Equals(mediaType, NdjsonMediaType, StringComparison.OrdinalIgnoreCase);

	/// <summary>The pagination carried by the headers of a JSON Lines response: the total, page size and current page
	/// headers, and the token of the <c>Link: &lt;url&gt;; rel="next"</c> URL, absolute or relative. A missing or malformed
	/// value is left unknown.</summary>
	/// <param name="headers">The response headers.</param>
	/// <param name="continuationTokenParameter">The query parameter of the next URL that carries the token.</param>
	/// <returns>The pagination; <see cref="Pagination.Empty"/> when the headers carry none.</returns>
	public static Pagination ReadPagination(HttpResponseHeaders headers, string continuationTokenParameter = ContinuationTokenParameter)
	{
		ArgumentNullException.ThrowIfNull(headers);
		ArgumentException.ThrowIfNullOrWhiteSpace(continuationTokenParameter);

		return Pagination.Create(
			pageSize: Count(headers, PageSizeHeader) ?? 0,
			currentPage: Count(headers, CurrentPageHeader) ?? 0,
			continuationToken: NextToken(headers, continuationTokenParameter),
			totalCount: Count(headers, TotalCountHeader));
	}

	private static int? Count(HttpResponseHeaders headers, string name) =>
		headers.NonValidated.TryGetValues(name, out HeaderStringValues values)
		&& values.Count == 1
		&& int.TryParse(values.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
			? value
			: null;

	// The token of the first rel="next" link: <url>; rel="next", among comma-separated links.
	private static string? NextToken(HttpResponseHeaders headers, string parameter)
	{
		if (!headers.NonValidated.TryGetValues("Link", out HeaderStringValues values))
		{
			return null;
		}

		foreach (string value in values)
		{
			ReadOnlySpan<char> rest = value;
			while (rest.IndexOf('<') is var open and >= 0 && rest[(open + 1)..].IndexOf('>') is var length and >= 0)
			{
				ReadOnlySpan<char> url = rest.Slice(open + 1, length);
				rest = rest[(open + 1 + length + 1)..];

				int next = rest.IndexOf('<');
				ReadOnlySpan<char> parameters = next < 0 ? rest : rest[..next];
				if (IsNext(parameters) && Query(url, parameter) is { } token)
				{
					return token;
				}
			}
		}

		return null;
	}

	private static readonly Uri s_relativeLinkBase = new("http://link.invalid/");

	// The link parameters (; rel="next"), each parsed by the framework; rel is a space-separated list of relations.
	private static bool IsNext(ReadOnlySpan<char> parameters)
	{
		foreach (Range part in parameters.Split(';'))
		{
			if (NameValueHeaderValue.TryParse(parameters[part].Trim().TrimEnd(',').ToString(), out NameValueHeaderValue? parameter)
				&& string.Equals(parameter.Name, "rel", StringComparison.OrdinalIgnoreCase)
				&& parameter.Value is { } value)
			{
				foreach (string relation in value.Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries))
				{
					if (string.Equals(relation, "next", StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
				}
			}
		}

		return false;
	}

	// The query of the URL, parsed and decoded by the framework. A relative reference (</orders?continuationToken=…>, which
	// RFC 8288 allows) is resolved against a placeholder base: only its query is read.
	private static string? Query(ReadOnlySpan<char> url, string parameter) =>
		Uri.TryCreate(s_relativeLinkBase, url.ToString(), out Uri? uri)
		&& Web.HttpUtility.ParseQueryString(uri.Query)[parameter] is { Length: > 0 } token
			? token
			: null;
}
