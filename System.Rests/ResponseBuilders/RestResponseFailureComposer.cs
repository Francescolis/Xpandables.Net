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
/// Composes a failure RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
public sealed class RestResponseFailureComposer : IRestResponseComposer
{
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
		ArgumentNullException.ThrowIfNull(context);

		HttpResponseMessage response = context.Message;

		if (!CanCompose(context))
		{
			throw new InvalidOperationException(
				$"{nameof(ComposeAsync)}: The response is not a failure. " +
				$"Status code: {response.StatusCode} ({response.ReasonPhrase}).");
		}

		string? errorContent = default;
		if (response.Content is not null)
		{
			errorContent = await response.Content
				.ReadAsStringAsync(cancellationToken)
				.ConfigureAwait(false);
		}

		Result result = errorContent switch
		{
			null or "" => Result.Failure(response.StatusCode)
				.WithHeaders(response.Headers.ToElementCollection()),
			_ => errorContent.ToResult()
				.WithStatusCode(response.StatusCode)
				.WithHeaders(response.Headers.ToElementCollection())
		};

		var exceptionMessage = $"Response status code does not indicate success: " +
			$"{(int)response.StatusCode} ({response.ReasonPhrase}).";
		if (!string.IsNullOrEmpty(errorContent))
		{
			exceptionMessage += $" {errorContent}";
		}

		var exception = new HttpRequestException(exceptionMessage, inner: null, statusCode: response.StatusCode);

		return new RestResponse
		{
			ReasonPhrase = response.ReasonPhrase,
			Result = result.WithException(exception),
			Version = response.Version
		};
	}
}