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
using System.Results;

namespace System.Rests.ResponseBuilders;

/// <summary>
/// Compose a generic content RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
public sealed class RestResponseContentComposer : IRestResponseComposer
{
	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		// Each alternative needs its own negation. 'is not A or B or C' parses as
		// '(is not A) or (is B) or (is C)', which is true for essentially every request — the
		// intended exclusion was inert, and only the ResultType null-check above kept this composer
		// from claiming responses it should not handle.
		return context.Message.IsSuccessStatusCode
			&& context.Request.ResultType is null
			&& context.Message.Content is not null
			&& context.Request is not (IRestRequestStream or IRestRequestStreamPaged or IRestRequestResult);
	}

	/// <inheritdoc/>
	public async ValueTask<RestResponse> ComposeAsync(
		RestResponseContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);

		HttpResponseMessage response = context.Message;

		if (!CanCompose(context))
		{
			throw new InvalidOperationException(
				$"{nameof(ComposeAsync)}: The response is not a success. " +
				$"Status code: {response.StatusCode} ({response.ReasonPhrase}).");
		}

		string contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;

		if (IsBinaryContentType(contentType))
		{
			Stream stream = await response.Content
				.ReadAsStreamAsync(cancellationToken)
				.ConfigureAwait(false);

			// The stream is a view over the response content: disposing the response closes it. The
			// response is therefore handed to the RestResponse, which releases it with the stream — it
			// used to be disposed by the client before the caller could read a byte.
			RestResponse binary = new()
			{
				ReasonPhrase = response.ReasonPhrase,
				Version = response.Version,
				Result = Result
					.Success(stream, response.StatusCode)
					.WithHeaders(response.Headers.ToElementCollection())
			};

			binary.TakeOwnershipOf(response);
			return binary;
		}

		if (IsTextContentType(contentType))
		{
			string stringContent = await response.Content
				.ReadAsStringAsync(cancellationToken)
				.ConfigureAwait(false);

			if (string.IsNullOrEmpty(stringContent))
			{
				return new RestResponse
				{
					ReasonPhrase = response.ReasonPhrase,
					Result = Result.Success(response.StatusCode)
						.WithHeaders(response.Headers.ToElementCollection()),
					Version = response.Version
				};
			}

			return new RestResponse
			{
				ReasonPhrase = response.ReasonPhrase,
				Version = response.Version,
				Result = Result.Success(stringContent, response.StatusCode)
					.WithHeaders(response.Headers.ToElementCollection())
			};
		}

		string generalContent = await response.Content
			.ReadAsStringAsync(cancellationToken)
			.ConfigureAwait(false);

		return new RestResponse
		{
			ReasonPhrase = response.ReasonPhrase,
			Version = response.Version,
			Result = Result.Success(generalContent, response.StatusCode)
				.WithHeaders(response.Headers.ToElementCollection())
		};
	}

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

	private static bool IsTextContentType(string contentType) =>
		contentType.Contains("text/", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/xml", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/javascript", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/xhtml+xml", StringComparison.OrdinalIgnoreCase) ||
		contentType.Contains("application/atom+xml", StringComparison.OrdinalIgnoreCase);
}
