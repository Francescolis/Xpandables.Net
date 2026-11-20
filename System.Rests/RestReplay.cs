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
using System.Net.Http.Json;

namespace System.Rests;

/// <summary>Whether a request body can be sent again: by a retry, or after a <c>401</c> with a new token.</summary>
internal static class RestReplay
{
	/// <summary>Whether the body of <paramref name="message"/> can be serialized again: no body, a buffered one
	/// (string, bytes, JSON, form), the stream body the composer recorded as seekable
	/// (<see cref="RestMessageOptions.SeekableBody"/>), or a multipart body whose every part is buffered. Any other
	/// content is read once.</summary>
	/// <remarks>A <see cref="StreamContent"/> does not expose its stream: only the composer, which built it, knows
	/// whether it can seek. A multipart body comes finished from <see cref="IRestMultipart"/>, so a stream part in it
	/// is taken as read once.</remarks>
	internal static bool IsReplayable(HttpRequestMessage message) => IsReplayable(message, message.Content);

	// A compressed body (RestAttribute.ContentEncoding) compresses its body again on each send: it is replayable when
	// that body is.
	private static bool IsReplayable(HttpRequestMessage message, HttpContent? content) => content switch
	{
		null => true,
		GZipCompressedContent or BrotliCompressedContent or ZstandardCompressedContent =>
			message.Options.TryGetValue(RestMessageOptions.UncompressedBody, out HttpContent? body) && IsReplayable(message, body),
		StreamContent stream => message.Options.TryGetValue(RestMessageOptions.SeekableBody, out HttpContent? seekable)
			&& ReferenceEquals(seekable, stream),
		MultipartContent multipart => AllBuffered(multipart),
		_ => IsBuffered(content),
	};

	private static bool IsBuffered(HttpContent content) => content is ByteArrayContent or ReadOnlyMemoryContent or JsonContent;

	private static bool AllBuffered(MultipartContent multipart)
	{
		foreach (HttpContent part in multipart)
		{
			if (!(part is MultipartContent nested ? AllBuffered(nested) : IsBuffered(part)))
			{
				return false;
			}
		}

		return true;
	}
}
