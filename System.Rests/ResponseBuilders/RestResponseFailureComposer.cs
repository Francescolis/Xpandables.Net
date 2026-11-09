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
		byte[]? buffer = null;
		try
		{
			int length = 0;
			if (response.Content is not null)
			{
				Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
				await using (stream.ConfigureAwait(false))
				{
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
			}

			return Compose(response, buffer.AsSpan(0, length));
		}
		finally
		{
			if (buffer is not null)
			{
				buffer.AsSpan().Clear();
				ArrayPool<byte>.Shared.Return(buffer);
			}
		}
	}

	// A JSON body is parsed as UTF-8 and only the part the message shows is decoded; any other body is decoded once, and
	// that text is both the failure message and the source of the excerpt.
	private RestResponse Compose(HttpResponseMessage response, ReadOnlySpan<byte> body)
	{
		if (body.Length == 0)
		{
			var empty = new HttpRequestException(
				$"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}).",
				inner: null,
				statusCode: response.StatusCode);
			return RestResponses.Create(response, Result.Failure(response.StatusCode).WithException(empty));
		}

		Result result;
		HttpRequestException exception;
		if (IsJsonObject(body))
		{
			result = body.ToResult().WithStatusCode(response.StatusCode);

			// At most 3 bytes per character (4 for a surrogate pair, which is two characters) are decoded: an unbounded body
			// is never decoded whole.
			int decoded = (int)Math.Min(body.Length, ((long)_maxBodyLength + 1) * 3);
			char[] chars = ArrayPool<char>.Shared.Rent(decoded);
			try
			{
				int length = Text.Encoding.UTF8.GetChars(body[..decoded], chars);
				ReadOnlySpan<char> excerpt = chars.AsSpan(0, Math.Min(length, _maxBodyLength));
				exception = decoded == body.Length && length <= _maxBodyLength
					? new HttpRequestException(
						$"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {excerpt}",
						inner: null, statusCode: response.StatusCode)
					: new HttpRequestException(
						$"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {excerpt}…[truncated]",
						inner: null, statusCode: response.StatusCode);
			}
			finally
			{
				ArrayPool<char>.Shared.Return(chars, clearArray: true);
			}
		}
		else
		{
			string text = Text.Encoding.UTF8.GetString(body);
			result = text.ToResult().WithStatusCode(response.StatusCode);
			exception = text.Length <= _maxBodyLength
				? new HttpRequestException(
					$"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {text}",
					inner: null, statusCode: response.StatusCode)
				: new HttpRequestException(
					$"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {text.AsSpan(0, _maxBodyLength)}…[truncated]",
					inner: null, statusCode: response.StatusCode);
		}

		return RestResponses.Create(response, result.WithException(exception));
	}

	// Whether the first byte after an optional BOM and white space is '{'.
	private static bool IsJsonObject(ReadOnlySpan<byte> body)
	{
		if (body.StartsWith("﻿"u8))
		{
			body = body[3..];
		}

		body = body.TrimStart(" \t\r\n"u8);
		return body.Length > 0 && body[0] == (byte)'{';
	}
}
