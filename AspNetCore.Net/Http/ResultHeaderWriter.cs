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
using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Net;
using System.Results;
using System.Text;

using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides functionality to write HTTP response headers for a result in an ASP.NET Core context.
/// </summary>
/// <remarks>Writes the status, the content type of a success with a body, the location and the result's headers;
/// a header whose name is not a token, or whose value is not visible ASCII (space and tab allowed), is dropped. It writes no authentication challenge: that is the
/// authentication handler's (a 401 from a result carries none).</remarks>
public sealed class ResultHeaderWriter : IResultHeaderWriter
{
	// RFC 9110 token characters: the header names Kestrel accepts.
	private static readonly SearchValues<char> s_tokenChars =
		SearchValues.Create("!#$%&'*+-.^_`|~0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

	// Tab and visible ASCII with the space: the header values Kestrel accepts.
	private static readonly SearchValues<char> s_valueChars =
		SearchValues.Create("\t !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~");

	/// <inheritdoc/>
	public Task WriteAsync(HttpContext context, Result result)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(result);

		(HttpStatusCode StatusCode, ElementCollection Headers, Uri? Location) info = ExtractInfo(result);

		// Nothing can be written once the response has started; assigning StatusCode then throws
		// InvalidOperationException, turning a handled failure into an unhandled one. Reachable from
		// the MVC result pipeline, where a filter may run after the body has begun.
		if (context.Response.HasStarted)
		{
			return Task.CompletedTask;
		}

		context.Response.StatusCode = (int)info.StatusCode;

		// Only for a success with a body, and only as the endpoint declares it for this status. A failure's
		// body is problem details, whose writer sets its own content type; a bodiless success has none. The
		// JSON default used to be applied to every response, and the content type chosen regardless of the
		// status sent successes as application/problem+json.
		if (result.IsSuccess && result.GetObjectValue() is { } value)
		{
			string? declared = context.GetContentType();

			// A string is written as is, never serialized, in UTF-8: a declared JSON type would mislabel it, the
			// Request Delegate Generator sets no content type for it, and a text type without charset would be read
			// as ASCII or windows-1252 by clients.
			context.Response.ContentType ??= value is string ? TextContentType(declared) : declared;
		}

		if (info.Location is not null)
		{
			context.Response.Headers.Location = ToHeaderValue(info.Location);
		}

		foreach (ElementEntry header in info.Headers)
		{
			// Result.Headers is application-supplied and may carry values derived from user input.
			// A name or value containing CR/LF would split the response (header injection), and a name that is
			// not a token or a value outside visible ASCII makes Kestrel throw: anything malformed is dropped.
			if (!IsValidHeaderName(header.Key) || !header.Values.All(IsValidHeaderValue))
			{
				continue;
			}

			context.Response.Headers.Append(
				header.Key,
				new StringValues([.. header.Values]));
		}

		return Task.CompletedTask;
	}

	private static string TextContentType(string? declared) =>
		declared is null || IsJson(declared)
			? "text/plain; charset=utf-8"
			: MediaTypeHeaderValue.TryParse(declared, out MediaTypeHeaderValue? mediaType)
				&& mediaType.Charset.Length == 0
				&& mediaType.Type.Equals("text", StringComparison.OrdinalIgnoreCase)
				? declared + "; charset=utf-8"
				: declared;

	/// <summary>Whether <paramref name="contentType"/> is JSON (<c>application/json</c> or a <c>+json</c> type).</summary>
	internal static bool IsJson(string contentType) =>
		MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? mediaType)
		&& (mediaType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
			|| mediaType.Suffix.Equals("json", StringComparison.OrdinalIgnoreCase));

	private static bool IsValidHeaderName(string? name) =>
		!string.IsNullOrEmpty(name) && !name.AsSpan().ContainsAnyExcept(s_tokenChars);

	private static bool IsValidHeaderValue(string? value) =>
		value is null || !value.AsSpan().ContainsAnyExcept(s_valueChars);

	/// <summary>
	/// <paramref name="location"/> as a header value: visible ASCII only, as Kestrel requires. An absolute URI is its
	/// escaped form with the host in IDN form; a relative one has its other characters percent-encoded as UTF-8, and
	/// what is already escaped is left as is.
	/// </summary>
	internal static string ToHeaderValue(Uri location)
	{
		if (location.IsAbsoluteUri)
		{
			return Ascii.IsValid(location.Host)
				? location.AbsoluteUri
				: new UriBuilder(location) { Host = location.IdnHost }.Uri.AbsoluteUri;
		}

		string value = location.OriginalString;
		if (!value.AsSpan().ContainsAnyExceptInRange('!', '~'))
		{
			return value;
		}

		StringBuilder builder = new(value.Length * 3);
		Span<byte> utf8 = stackalloc byte[4];
		foreach (Rune rune in value.EnumerateRunes())
		{
			if (rune.Value is > ' ' and <= '~')
			{
				builder.Append((char)rune.Value);
				continue;
			}

			int length = rune.EncodeToUtf8(utf8);
			for (int index = 0; index < length; index++)
			{
				builder.Append('%').Append(utf8[index].ToString("X2", CultureInfo.InvariantCulture));
			}
		}

		return builder.ToString();
	}

	private static (HttpStatusCode StatusCode, ElementCollection Headers, Uri? Location) ExtractInfo(Result result)
	{
		return result.IsSuccess switch
		{
			true => (result.StatusCode, result.Headers, result.Location),
			false => (result.StatusCode, result.Headers, default),
		};
	}
}
