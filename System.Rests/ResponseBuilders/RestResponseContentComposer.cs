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

namespace System.Rests.ResponseBuilders;

/// <summary>
/// Composes the response of a request that declares no result type: a binary body as a stream over the content, any
/// other body as its text; an empty body has no value.
/// </summary>
public sealed class RestResponseContentComposer : IRestResponseComposer
{
	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		// Each alternative needs its own negation: 'is not A or B or C' parses as '(is not A) or (is B) or (is C)'.
		return context.Message.IsSuccessStatusCode
			&& !RestResponses.HasNoContent(context.Message)
			&& context.Request.ResultType is null
			&& context.Request is not (IRestRequestStream or IRestRequestStreamPaged or IRestRequestResult);
	}

	/// <inheritdoc/>
	public async ValueTask<RestResponse> ComposeAsync(
		RestResponseContext context, CancellationToken cancellationToken = default)
	{
		RestResponses.EnsureCanCompose(this, context);
		HttpResponseMessage response = context.Message;

		string contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;

		if (IsBinaryContentType(contentType))
		{
			Stream stream = await response.Content
				.ReadAsStreamAsync(cancellationToken)
				.ConfigureAwait(false);

			// The stream is a view over the response content: disposing the response closes it. The response is
			// therefore handed to the RestResponse, which releases it with the stream.
			RestResponse binary = RestResponses.Create(response, Result.Success(stream, response.StatusCode));
			binary.TakeOwnershipOf(response);
			return binary;
		}

		string text = await response.Content
			.ReadAsStringAsync(cancellationToken)
			.ConfigureAwait(false);

		// A body of unknown length that turns out empty has no value, as a declared empty body has.
		return RestResponses.Create(
			response,
			text.Length == 0 ? Result.Success(response.StatusCode) : Result.Success(text, response.StatusCode));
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
}
