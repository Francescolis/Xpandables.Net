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
/// Composes a paged stream RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
/// <remarks>
/// This implementation returns an <see cref="IAsyncPagedEnumerable{T}"/>.
/// The deserializer of the elements is the request itself: the RestRequestGenerator adds
/// <see cref="IRestStreamPagedDeserializer{TResult}"/> to it (or it implements the interface by hand).
/// </remarks>
public sealed class RestResponseStreamPagedComposer(
	IJsonSerializerContext jsonSerializerContext) : IRestResponseComposer
{
	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		return context.Message.IsSuccessStatusCode
		&& context.Request.ResultType is not null
		&& context.Request is IRestRequestStreamPaged;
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

		await Task.Yield();

		IRestStreamPagedDeserializer deserializer = context.Request as IRestStreamPagedDeserializer
			?? throw new RestConfigurationException(
				$"{nameof(ComposeAsync)}: The paged stream request '{context.Request.GetType().Name}' does not implement " +
				$"{nameof(IRestStreamPagedDeserializer)}<T>: declare it partial so that the RestRequestGenerator adds it (XRR005), or implement it.");
		object? asyncPagedResult = deserializer.DeserializeAsAsyncPagedEnumerable(response.Content, jsonSerializerContext.SerializerOptions, cancellationToken);

		return new RestResponse
		{
			ReasonPhrase = response.ReasonPhrase,
			Version = response.Version,
			Result = Result.Success(asyncPagedResult, response.StatusCode)
				.WithHeaders(response.Headers.ToElementCollection())
		};
	}
}
