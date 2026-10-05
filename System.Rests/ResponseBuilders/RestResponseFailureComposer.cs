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
	private readonly int _maxBodyLength = (options?.Value ?? new RestClientOptions()).MaxLoggedBodyLength;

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

		string? errorContent = default;
		if (response.Content is not null)
		{
			errorContent = await response.Content
				.ReadAsStringAsync(cancellationToken)
				.ConfigureAwait(false);
		}

		Result result = errorContent switch
		{
			null or "" => Result.Failure(response.StatusCode),
			_ => errorContent.ToResult().WithStatusCode(response.StatusCode)
		};

		// One string: the body capped, so an unbounded error body is never copied whole into the message.
		string exceptionMessage = string.IsNullOrEmpty(errorContent)
			? $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase})."
			: errorContent.Length <= _maxBodyLength
				? $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {errorContent}"
				: $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). {errorContent.AsSpan(0, _maxBodyLength)}…[truncated]";

		var exception = new HttpRequestException(exceptionMessage, inner: null, statusCode: response.StatusCode);

		return RestResponses.Create(response, result.WithException(exception));
	}
}