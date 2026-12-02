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
using System.Collections;
using System.Collections.Frozen;
using System.Net;
using System.Net.Http.Headers;
using System.Results;
using System.Text;

namespace System.Rests.ResponseBuilders;

/// <summary>What every response composer does the same way.</summary>
internal static class RestResponses
{
	// Copied into the result: the headers a caller acts on (where the resource is, when to come back, its version, date
	// and language, a download's name, how to authenticate, related links). Any other header stays on the RestResponse:
	// a result's headers can reach the application's own HTTP response.
	private static readonly string[] s_forwardedHeaders =
		["Location", "Retry-After", "ETag", "Last-Modified", "Content-Language", "Content-Disposition", "WWW-Authenticate", "Link"];

	/// <summary>The REST response of the context's message carrying <paramref name="result"/>: the allow-listed
	/// headers, and those of <see cref="RestClientOptions.ForwardedResponseHeaders"/>, are copied into the result;
	/// every header stays on <see cref="Response.Headers"/>.</summary>
	internal static RestResponse Create(RestResponseContext context, Result result)
	{
		HttpResponseMessage message = context.Message;
		foreach (string name in s_forwardedHeaders)
		{
			Forward(message, result, name);
		}

		if (context.Options is { ForwardedResponseHeaders: { IsDefaultOrEmpty: false } forwarded })
		{
			foreach (string name in forwarded)
			{
				if (!IsBuiltIn(name))
				{
					Forward(message, result, name);
				}
			}
		}

		return new()
		{
			ReasonPhrase = message.ReasonPhrase,
			Version = message.Version,
			Headers = message.Headers,
			Result = result
		};
	}

	// Copied once, as received (not parsed), from the response or its content; a header without a value adds nothing.
	private static void Forward(HttpResponseMessage message, Result result, string name)
	{
		if (message.Headers.NonValidated.TryGetValues(name, out HeaderStringValues values)
			|| (message.Content is { } content && content.Headers.NonValidated.TryGetValues(name, out values)))
		{
			if (values.Count == 1)
			{
				result.Headers.Add(name, values.ToString());
			}
			else if (values.Count > 1)
			{
				result.Headers.Add(name, [.. values]);
			}
		}
	}

	private static bool IsBuiltIn(string name)
	{
		foreach (string builtIn in s_forwardedHeaders)
		{
			if (string.Equals(builtIn, name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>Whether the response has no body to read: a 204 (which SocketsHttpHandler reports without a
	/// Content-Length), no content, or a declared or buffered length of zero.</summary>
	internal static bool HasNoContent(HttpResponseMessage message) =>
		message.StatusCode == HttpStatusCode.NoContent
		|| message.Content is null
		|| message.Content.Headers.ContentLength == 0;

	/// <summary>Whether the response is an empty JSON Lines page: a success other than a 204, without a body, declared as
	/// JSON Lines, to a paged stream request. Zero lines are an empty page, whose pagination travels in the headers: it is
	/// composed as a sequence, not as a response without content.</summary>
	internal static bool IsEmptyJsonLinesPage(RestResponseContext context) =>
		context.Request is IRestRequestStreamPaged
		&& context.Message.IsSuccessStatusCode
		&& context.Message.StatusCode != HttpStatusCode.NoContent
		&& context.HasNoContent
		&& System.Text.Json.PagedJsonLines.IsJsonLines(context.Message.Content?.Headers.ContentType?.MediaType);

	/// <summary>Whether the body is binary (octet stream, image, audio, video, PDF, archives, Office documents): it is
	/// handed out as a stream, never buffered nor logged as text.</summary>
	internal static bool HasBinaryContent(HttpResponseMessage message) =>
		message.Content?.Headers.ContentType?.MediaType is { } mediaType && IsBinaryMediaType(mediaType);

	/// <summary>The charset of <paramref name="content"/> when it is not UTF-8 (a built-in encoding or one the
	/// application registered with <see cref="Encoding.RegisterProvider"/>; an unknown or unsupported one is read as
	/// UTF-8), or null.</summary>
	internal static Encoding? Charset(HttpContent? content)
	{
		string? charset = content?.Headers.ContentType?.CharSet?.Trim('"');
		if (string.IsNullOrEmpty(charset) || string.Equals(charset, "utf-8", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}

		try
		{
			Encoding encoding = Encoding.GetEncoding(charset);
			return encoding.CodePage == Encoding.UTF8.CodePage ? null : encoding;
		}
		catch (Exception e) when (e is ArgumentException or NotSupportedException)
		{
			return null;
		}
	}

	private static readonly FrozenSet<string> BinaryMediaTypes = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
		"application/octet-stream", "application/pdf", "application/zip", "application/x-7z-compressed",
		"application/x-msdownload");

	// A media type is "type/subtype": a whole family is known by its start.
	private static bool IsBinaryMediaType(string mediaType) =>
		BinaryMediaTypes.Contains(mediaType)
		|| mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
		|| mediaType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
		|| mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
		|| mediaType.StartsWith("application/vnd.ms-", StringComparison.OrdinalIgnoreCase)
		|| mediaType.StartsWith("application/vnd.openxmlformats-", StringComparison.OrdinalIgnoreCase);

	/// <summary>Throws when <paramref name="composer"/> cannot compose the response of <paramref name="context"/>.</summary>
	internal static void EnsureCanCompose(IRestResponseComposer composer, RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		if (!composer.CanCompose(context))
		{
			throw new InvalidOperationException(
				$"{composer.GetType().Name} cannot compose the response: status code {context.Message.StatusCode} " +
				$"({context.Message.ReasonPhrase}).");
		}
	}
}
