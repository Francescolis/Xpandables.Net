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
using System.Results;
using System.Text;

using Microsoft.Extensions.Options;

namespace System.Rests.ResponseBuilders;

/// <summary>
/// Composes a failure RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
/// <remarks>The body becomes the failure result (problem details are read); the exception message carries at most
/// <see cref="RestClientOptions.MaxLoggedBodyLength"/> characters of it.</remarks>
/// <param name="options">The client options; <see cref="RestClientOptions.MaxLoggedBodyLength"/> caps the body copied
/// into the exception message.</param>
public sealed class RestResponseFailureComposer(IOptions<RestClientOptions>? options = null) : IRestResponseComposer
{
	private readonly int _maxBodyLength = RestClientOptions.From(options).MaxLoggedBodyLength;

	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return !context.Message.IsSuccessStatusCode;
	}

	/// <inheritdoc/>
	public async ValueTask<RestResponse> ComposeAsync(
		RestResponseContext context, CancellationToken cancellationToken = default)
	{
		RestResponses.EnsureCanCompose(this, context);
		HttpResponseMessage response = context.Message;

		// Read once, as bytes, into a pooled buffer (cleared before it goes back: a failure body can carry what users sent).
		// The content owns its stream and stays readable: buffered, and the stream is put back where it was.
		byte[]? buffer = null;
		Stream? stream = null;
		long start = 0;
		try
		{
			int length = 0;
			if (response.Content is not null)
			{
				await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
				stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
				start = stream.CanSeek ? stream.Position : 0;
				buffer = ArrayPool<byte>.Shared.Rent((int)Math.Clamp(response.Content.Headers.ContentLength ?? 4096, 1, 1 << 20));
				int read;
				while ((read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false)) > 0)
				{
					length += read;
					if (length == buffer.Length)
					{
						byte[] larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
						buffer.AsSpan(0, length).CopyTo(larger);
						buffer.AsSpan(0, length).Clear();
						ArrayPool<byte>.Shared.Return(buffer);
						buffer = larger;
					}
				}
			}

			return Compose(response, buffer.AsSpan(0, length), CharsetOf(response.Content));
		}
		finally
		{
			if (stream is { CanSeek: true })
			{
				stream.Position = start;
			}

			if (buffer is not null)
			{
				buffer.AsSpan().Clear();
				ArrayPool<byte>.Shared.Return(buffer);
			}
		}
	}

	// The charset of the content when it is not UTF-8 (built-in encodings only; an unknown one is read as UTF-8), or null.
	private static Encoding? CharsetOf(HttpContent? content)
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
		catch (ArgumentException)
		{
			return null;
		}
	}

	// A JSON body is parsed as UTF-8 and only the part the message shows is decoded; any other body is decoded once, and
	// that text is both the failure message and the source of the excerpt. A body in another charset is decoded with it.
	private RestResponse Compose(HttpResponseMessage response, ReadOnlySpan<byte> body, Encoding? charset)
	{
		if (charset is null && body.StartsWith(Utf8Bom))
		{
			body = body[Utf8Bom.Length..];
		}

		if (body.Length == 0)
		{
			return RestResponses.Create(response, Result.Failure(response.StatusCode).WithException(Failure(response, [], truncated: false)));
		}

		Result result;
		HttpRequestException exception;
		if (charset is null && IsJsonObject(body))
		{
			result = body.ToResult().WithStatusCode(response.StatusCode);

			// At most 3 bytes per character (4 for a surrogate pair, which is two characters) are decoded: an unbounded body
			// is never decoded whole.
			int decoded = (int)Math.Min(body.Length, ((long)_maxBodyLength + 1) * 3);
			char[] chars = ArrayPool<char>.Shared.Rent(decoded);
			try
			{
				int length = Encoding.UTF8.GetChars(body[..decoded], chars);
				bool truncated = decoded < body.Length || length > _maxBodyLength;
				exception = Failure(response, chars.AsSpan(0, Math.Min(length, _maxBodyLength)), truncated);
			}
			finally
			{
				ArrayPool<char>.Shared.Return(chars, clearArray: true);
			}
		}
		else
		{
			string text = (charset ?? Encoding.UTF8).GetString(body);
			result = text.ToResult().WithStatusCode(response.StatusCode);
			exception = Failure(response, text.AsSpan(0, Math.Min(text.Length, _maxBodyLength)), text.Length > _maxBodyLength);
		}

		return RestResponses.Create(response, result.WithException(exception));
	}

	private static HttpRequestException Failure(HttpResponseMessage response, ReadOnlySpan<char> excerpt, bool truncated) =>
		new(excerpt.IsEmpty
				? $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase})."
				: $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {excerpt}{(truncated ? "…[truncated]" : "")}",
			inner: null,
			statusCode: response.StatusCode);

	private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

	// Whether the first byte after white space is '{'.
	private static bool IsJsonObject(ReadOnlySpan<byte> body)
	{
		body = body.TrimStart(" \t\r\n"u8);
		return body.Length > 0 && body[0] == (byte)'{';
	}
}
