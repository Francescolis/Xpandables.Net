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
using System.Net;
using System.Results;

namespace System.Rests.ResponseBuilders;

/// <summary>What every response composer does the same way.</summary>
internal static class RestResponses
{
	/// <summary>The REST response of <paramref name="message"/> carrying <paramref name="result"/> and the message's headers.</summary>
	internal static RestResponse Create(HttpResponseMessage message, Result result) => new()
	{
		ReasonPhrase = message.ReasonPhrase,
		Version = message.Version,
		Result = result.WithHeaders(message.Headers.ToElementCollection())
	};

	/// <summary>Whether the response has no body to read: a 204 (which SocketsHttpHandler reports without a
	/// Content-Length), no content, or a declared or buffered length of zero.</summary>
	internal static bool HasNoContent(HttpResponseMessage message) =>
		message.StatusCode == HttpStatusCode.NoContent
		|| message.Content is null
		|| message.Content.Headers.ContentLength == 0;

	/// <summary>Whether the body is binary (octet stream, image, audio, video, PDF, archives, Office documents): it is
	/// handed out as a stream, never buffered nor logged as text.</summary>
	internal static bool HasBinaryContent(HttpResponseMessage message) =>
		message.Content?.Headers.ContentType?.MediaType is { } mediaType && IsBinaryContentType(mediaType);

	private static bool IsBinaryContentType(string contentType) =>
		contentType.Contains("application/octet-stream", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("image/", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("audio/", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("video/", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/pdf", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/zip", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/x-7z-compressed", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/x-msdownload", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/vnd.ms-", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/vnd.openxmlformats-", StringComparison.OrdinalIgnoreCase);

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
