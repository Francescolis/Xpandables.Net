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

		string stringContent = await response.Content
			.ReadAsStringAsync(cancellationToken)
			.ConfigureAwait(false);

		if (string.IsNullOrEmpty(stringContent))
		{
			return RestResponses.Create(response, Result.Success(response.StatusCode));
		}

		Type type = ((IRestRequestResult)context.Request).ResultType;

		JsonTypeInfo jsonTypeInfo = RestJsonMetadata.Resolve(jsonSerializerContext, type, "result type");

		try
		{
			object? typedResult = JsonSerializer.Deserialize(stringContent, jsonTypeInfo);

			return RestResponses.Create(response, Result.Success(typedResult, response.StatusCode));
		}
		catch (JsonException ex)
		{
			return RestResponses.Create(response, Result.Failure(response.StatusCode).WithException(ex));
		}
	}
}
