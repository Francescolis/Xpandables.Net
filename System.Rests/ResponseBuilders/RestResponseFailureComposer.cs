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

		// Read once, as bytes: parsed as UTF-8, and only the part the message shows is decoded.
		byte[] body = response.Content is null
			? []
			: await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

		Result result = body.Length == 0
			? Result.Failure(response.StatusCode)
			: ((ReadOnlySpan<byte>)body).ToResult().WithStatusCode(response.StatusCode);

		string prefix = $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}).";
		string exceptionMessage = body.Length == 0 ? prefix : $"{prefix} {Excerpt(body)}";

		var exception = new HttpRequestException(exceptionMessage, inner: null, statusCode: response.StatusCode);

		return RestResponses.Create(response, result.WithException(exception));
	}

	// The body as text, at most _maxBodyLength characters: at most 3 bytes per character (4 for a surrogate pair, which is
	// two characters) are decoded, so an unbounded body is never decoded whole.
	private string Excerpt(ReadOnlySpan<byte> body)
	{
		int decoded = (int)Math.Min(body.Length, ((long)_maxBodyLength + 1) * 3);
		string text = Text.Encoding.UTF8.GetString(body[..decoded]);
		return decoded == body.Length && text.Length <= _maxBodyLength
			? text
			: $"{text.AsSpan(0, Math.Min(text.Length, _maxBodyLength))}…[truncated]";
	}
}