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
using System.Net;
using System.Results;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Rests.ResponseBuilders;

/// <summary>
/// Composes a result RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
public sealed class RestResponseResultComposer(IJsonSerializerContext jsonSerializerContext) : IRestResponseComposer
{
	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		return context.Message.IsSuccessStatusCode
			&& !RestResponses.HasNoContent(context.Message)
			&& context.Request.ResultType is not null
			&& context.Request is IRestRequestResult;
	}

	/// <inheritdoc/>
	public async ValueTask<RestResponse> ComposeAsync(
		RestResponseContext context, CancellationToken cancellationToken = default)
	{
		RestResponses.EnsureCanCompose(this, context);
		HttpResponseMessage response = context.Message;

		// Bytes only, once: a chunked body has no length until it is buffered, and an empty one has no value. The body
		// is deserialized from its UTF-8 bytes, never read as a string (twice its size) and transcoded back.
		await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
		if (response.Content.Headers.ContentLength == 0)
		{
			return RestResponses.Create(response, Result.Success(response.StatusCode));
		}

		var request = (IRestRequestResult)context.Request;
		Type type = request.ResultType;

		JsonTypeInfo jsonTypeInfo = RestJsonMetadata.Resolve(jsonSerializerContext, type, "result type");

		try
		{
			Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			object? value = await JsonSerializer.DeserializeAsync(body, jsonTypeInfo, cancellationToken).ConfigureAwait(false);

			return RestResponses.Create(response, request.ToSuccess(value, response.StatusCode));
		}
		catch (JsonException exception)
		{
			// A 2xx whose body is not the declared result is not a success: the upstream answered with something the
			// caller cannot use (502), rather than a 2xx whose IsSuccess is true with no value.
			return RestResponses.Create(response, Result.Failure(HttpStatusCode.BadGateway).WithException(exception));
		}
	}
}
