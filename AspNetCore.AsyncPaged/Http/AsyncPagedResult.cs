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
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Http;
/// <summary>
/// Represents an HTTP result that asynchronously serializes and streams a paged enumerable of results as JSON in
/// response to a request.
/// </summary>
/// <remarks>This result is intended for use in ASP.NET Core endpoints that return large or paged datasets,
/// enabling efficient streaming of JSON data to the client. The body is one JSON object, <c>{"pagination": …, "items": […]}</c>,
/// unless the client asks for JSON Lines (<c>Accept: application/jsonl</c> or <c>application/x-ndjson</c>, with a quality no
/// lower than any JSON it also accepts): the items are then written one per line through the .NET 11 top-level values of
/// <c>JsonSerializer.SerializeAsyncEnumerable</c>, as <c>application/jsonl</c>, and the pagination known when the response
/// starts travels in the <c>X-Total-Count</c>, <c>X-Page-Size</c> and <c>X-Current-Page</c> headers (each when known) and
/// the <c>Link</c> header (see <see cref="System.Text.Json.PagedJsonLines"/>). Every answer carries <c>Vary: Accept</c>.
/// The item metadata comes from the
/// <see cref="IJsonSerializerContext"/>. The response content type, when not already set, is the one the endpoint
/// declares for the response status, with "charset=utf-8" when it has no charset, otherwise
/// "application/json; charset=utf-8". The serializer flushes every 16 KB and before waiting for an item the sequence has
/// not produced yet, so a sequence that waits after its first item (a database reader) starts the response there. A
/// failure before the first flush is answered 500, with the content type this result set taken back and the headers set before it (a correlation id)
/// kept, and rethrown for the result middleware; a <see cref="CursorTokenException"/> or a <see cref="PageSizeOutOfRangeException"/>
/// raised before anything is written (a deferred sequence reading the client's token) is answered 400 with problem
/// details instead, and not rethrown; after the first flush, the connection is aborted. The sequence is
/// disposed once its serialization ends, successfully or not. The pagination is computed first; when it has a
/// continuation token, the response carries <c>Link: &lt;url&gt;; rel="next"</c>, the request's absolute URL with the
/// token parameter (<see cref="AsyncPagedLinkOptions"/>) replaced, added to any <c>Link</c> value the application set; a 400
/// or 500 answer carries no next link (the application's values are kept). A context without metadata for
/// <typeparamref name="TResult"/> fails the same way: the <see cref="InvalidOperationException"/> is answered 500 and
/// rethrown, and the sequence is disposed.</remarks>
/// <typeparam name="TResult">The type of elements contained in the paged enumerable to be serialized and streamed.</typeparam>
/// <param name="results">An asynchronous paged enumerable that supplies the sequence of result items. Cannot be null.</param>
/// <param name="jsonSerializerContext">The JSON serializer context that provides type metadata for serializing the result items. Cannot be null.</param>
/// <exception cref="ArgumentNullException">Thrown if <paramref name="results"/> or <paramref name="jsonSerializerContext"/> is null.</exception>
public sealed class AsyncPagedResult<TResult>(
	IAsyncPagedEnumerable<TResult> results,
	IJsonSerializerContext jsonSerializerContext) : IResult
{
	private readonly IAsyncPagedEnumerable<TResult> _results = ThrowIfNull(results);
	private readonly IJsonSerializerContext _jsonSerializerContext = ThrowIfNull(jsonSerializerContext);

	private static T ThrowIfNull<T>(T value, [CallerArgumentExpression(nameof(value))] string? name = null)
		where T : class
	{
		ArgumentNullException.ThrowIfNull(value, name);
		return value;
	}

	private const string JsonContentType = "application/json; charset=utf-8";

	// The body is UTF-8: a declared type without a charset says so, as ASP.NET Core's own JSON responses do. The usual
	// application/json takes the constant, without a concatenation; any "charset=" parameter counts as declared.
	private static string Utf8ContentType(string? declared) =>
		declared is null || declared.Equals("application/json", StringComparison.OrdinalIgnoreCase)
			? JsonContentType
			: declared.Contains("charset=", StringComparison.OrdinalIgnoreCase)
				? declared
				: declared + "; charset=utf-8";

	// The request's absolute URL with the token parameter replaced (any casing, every value) and the other parameters kept.
	private static string NextLink(HttpContext httpContext, string token)
	{
		string parameter = httpContext.RequestServices?.GetService<IOptions<AsyncPagedLinkOptions>>()?.Value.ContinuationTokenParameter
			?? AsyncPagedLinkOptions.DefaultContinuationTokenParameter;
		HttpRequest request = httpContext.Request;

		QueryBuilder query = new();
		foreach (KeyValuePair<string, StringValues> pair in request.Query)
		{
			if (!string.Equals(pair.Key, parameter, StringComparison.OrdinalIgnoreCase))
			{
				foreach (string? value in pair.Value)
				{
					query.Add(pair.Key, value ?? string.Empty);
				}
			}
		}

		query.Add(parameter, token);
		string url = UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase, request.Path, query.ToQueryString());
		return $"<{url}>; rel=\"next\"";
	}

	// Whether an accepted range covers application/json, its parameters aside (application/json; charset=utf-8 is JSON):
	// */*, application/* or application/json, read from the type and subtype already parsed, without an allocation.
	private static bool CoversJson(MediaTypeHeaderValue range) =>
		range.MatchesAllTypes
		|| (range.Type.Equals("application", StringComparison.OrdinalIgnoreCase)
			&& (range.MatchesAllSubTypes || range.SubType.Equals("json", StringComparison.OrdinalIgnoreCase)));

	// JSON Lines when the client names it (application/jsonl or application/x-ndjson, not through a wildcard) with a
	// quality no lower than the JSON it also accepts (CoversJson); the paged JSON body otherwise, and without an Accept.
	private static bool AcceptsJsonLines(HttpRequest request)
	{
		if (!MediaTypeHeaderValue.TryParseList(request.Headers.Accept, out IList<MediaTypeHeaderValue>? accepted))
		{
			return false;
		}

		double lines = 0;
		double json = 0;
		foreach (MediaTypeHeaderValue mediaType in accepted)
		{
			double quality = mediaType.Quality ?? 1;
			if (PagedJsonLines.IsJsonLines(mediaType.MediaType.Value))
			{
				lines = Math.Max(lines, quality);
			}
			else if (CoversJson(mediaType))
			{
				json = Math.Max(json, quality);
			}
		}

		return lines > 0 && lines >= json;
	}

	private static void WritePaginationHeaders(IHeaderDictionary headers, Pagination pagination)
	{
		if (pagination.TotalCount is { } total)
		{
			headers[PagedJsonLines.TotalCountHeader] = total.ToString(CultureInfo.InvariantCulture);
		}

		if (pagination.PageSize > 0)
		{
			headers[PagedJsonLines.PageSizeHeader] = pagination.PageSize.ToString(CultureInfo.InvariantCulture);
		}

		if (pagination.CurrentPage > 0)
		{
			headers[PagedJsonLines.CurrentPageHeader] = pagination.CurrentPage.ToString(CultureInfo.InvariantCulture);
		}
	}

	/// <inheritdoc/>
	public async Task ExecuteAsync(HttpContext httpContext)
	{
		ArgumentNullException.ThrowIfNull(httpContext);

		string? contentType = httpContext.Response.ContentType;
		bool lines = AcceptsJsonLines(httpContext.Request);

		// The body depends on the Accept header: a cache keeps the two forms apart.
		httpContext.Response.Headers.Append(HeaderNames.Vary, HeaderNames.Accept);
		httpContext.Response.ContentType = lines
			? PagedJsonLines.MediaType
			: contentType ?? Utf8ContentType(httpContext.GetContentType());
		CancellationToken cancellationToken = httpContext.RequestAborted;
		PipeWriter pipeWriter = httpContext.Response.BodyWriter;

		// The next link this result adds: a failed answer removes it, and only it.
		string? link = null;

		try
		{
			// Resolved inside the try: a context without metadata for the result fails like the serialization, with a 500
			// and the sequence released.
			JsonTypeInfo<TResult> typeInfo = _jsonSerializerContext.ResolveJsonTypeInfo<TResult>();

			// Computed before anything is written: the Link header leaves with the status line. The serializer then reads
			// the same pagination (a sequence of this library caches it).
			Pagination pagination = await _results.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
			if (pagination.HasContinuation)
			{
				// Appended: a Link value the application set (rel="describedby", …) stays.
				link = NextLink(httpContext, pagination.ContinuationToken);
				httpContext.Response.Headers.Append(HeaderNames.Link, link);
			}

			if (lines)
			{
				// JSON Lines carries the items only: the pagination known now travels in headers, the token in Link.
				WritePaginationHeaders(httpContext.Response.Headers, pagination);
				await JsonSerializer
					.SerializeAsyncEnumerable(pipeWriter, _results, typeInfo, topLevelValues: true, cancellationToken)
					.ConfigureAwait(false);
			}
			else
			{
				await JsonSerializer
					.SerializeAsyncPaged(pipeWriter, _results, typeInfo, cancellationToken)
					.ConfigureAwait(false);
			}
		}
		catch (CursorTokenException exception)
			when (!cancellationToken.IsCancellationRequested && PaginationProblem.CanAnswer(httpContext))
		{
			// A deferred sequence reads the client's token when the result runs: a 400, answered here, never a server failure.
			await PaginationProblem.WriteAsync(httpContext, exception, link).ConfigureAwait(false);
		}
		catch (PageSizeOutOfRangeException exception)
			when (!cancellationToken.IsCancellationRequested && PaginationProblem.CanAnswer(httpContext))
		{
			await PaginationProblem.WriteAsync(httpContext, exception, link).ConfigureAwait(false);
		}
		catch (Exception)
			when (!cancellationToken.IsCancellationRequested)
		{
			// A cancellation of the request passes through untouched: the client is gone.
			if (!PaginationProblem.CanAnswer(httpContext))
			{
				// Part of the page is on the wire (the serializer has flushed) or in the body writer, not flushed yet: a
				// 500 would send it, or the problem the result middleware appends to it. Ending the response normally
				// would hand the client a truncated body that looks complete: abort the connection.
				httpContext.Abort();
			}
			else
			{
				httpContext.Response.ContentType = contentType;
				httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
				PaginationProblem.RemovePaginationHeaders(httpContext.Response.Headers, link);
			}

			throw;
		}
		finally
		{
			// IResult offers no disposal hook, so this is the only place the sequence can be released.
			// It commonly owns a database reader, an HTTP response, or a PipeReader over one; leaving
			// it undisposed would leak a handle per request.
			await _results.DisposeAsync().ConfigureAwait(false);
		}
	}
}
