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

using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// The 400 answer to a pagination request the client got wrong: a continuation token that cannot be read
/// (<see cref="CursorTokenException"/>) or a page size of zero or less (<see cref="PageSizeOutOfRangeException"/>).
/// </summary>
internal static class PaginationProblem
{
	/// <summary>Whether nothing of the response has been written or flushed, so a 400 can still be the answer.</summary>
	internal static bool CanAnswer(HttpContext httpContext)
	{
		HttpResponse response = httpContext.Response;
		return !response.HasStarted
			&& (!response.BodyWriter.CanGetUnflushedBytes || response.BodyWriter.UnflushedBytes == 0);
	}

	/// <summary>Removes the pagination a failed answer must not carry: the next link the result added (<paramref name="link"/>;
	/// the <c>Link</c> values the application set stay) and the JSON Lines pagination headers.</summary>
	internal static void RemovePaginationHeaders(IHeaderDictionary headers, string? link)
	{
		if (link is not null && headers.TryGetValue(HeaderNames.Link, out StringValues values))
		{
			StringValues kept = new([.. values.Where(value => !string.Equals(value, link, StringComparison.Ordinal))]);
			if (kept.Count == 0)
			{
				headers.Remove(HeaderNames.Link);
			}
			else
			{
				headers[HeaderNames.Link] = kept;
			}
		}

		headers.Remove(System.Text.Json.PagedJsonLines.TotalCountHeader);
		headers.Remove(System.Text.Json.PagedJsonLines.PageSizeHeader);
		headers.Remove(System.Text.Json.PagedJsonLines.CurrentPageHeader);
	}

	internal static async Task WriteAsync(HttpContext httpContext, Exception exception, string? link = null)
	{
		HttpResponse response = httpContext.Response;
		RemovePaginationHeaders(response.Headers, link); // a refused request has no next page and no pagination
		response.StatusCode = StatusCodes.Status400BadRequest;
		response.ContentType = "application/problem+json; charset=utf-8";

		using (Utf8JsonWriter writer = new(response.BodyWriter))
		{
			writer.WriteStartObject();
			writer.WriteString("type", "https://tools.ietf.org/html/rfc9110#section-15.5.1");
			writer.WriteString("title", "The pagination request is not valid.");
			writer.WriteNumber("status", StatusCodes.Status400BadRequest);
			writer.WriteString("detail", exception.Message);
			writer.WriteEndObject();
		}

		_ = await response.BodyWriter.FlushAsync(httpContext.RequestAborted).ConfigureAwait(false);
	}
}

/// <summary>The result the endpoint filter returns for a pagination request the client got wrong.</summary>
internal sealed class PaginationProblemResult(Exception exception) : IResult
{
	public Task ExecuteAsync(HttpContext httpContext)
	{
		ArgumentNullException.ThrowIfNull(httpContext);
		return PaginationProblem.WriteAsync(httpContext, exception);
	}
}
