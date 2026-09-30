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
/// Composes a stream RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
/// <remarks>
/// This implementation returns an <see cref="IAsyncEnumerable{T}"/>.
/// The deserializer of the elements comes from the request itself when it implements
/// <see cref="IRestStreamDeserializer{TResult}"/>, else from the generated request metadata (<see cref="RestRequests"/>),
/// which prefers an <see cref="IRestStreamDeserializer{TResult}"/> registered in the container.
/// </remarks>
public sealed class RestResponseStreamComposer(
	IJsonSerializerContext jsonSerializerContext,
	IServiceProvider serviceProvider) : IRestResponseComposer
{
	/// <inheritdoc/>
	public bool CanCompose(RestResponseContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		return context.Message.IsSuccessStatusCode
		&& context.Request.ResultType is not null
		&& context.Request is IRestRequestStream;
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

		object? asyncResult = context.Request is IRestStreamDeserializer requestDeserializer
			? requestDeserializer.DeserializeAsAsyncEnumerable(response.Content, jsonSerializerContext.SerializerOptions, cancellationToken)
			: ResolveDeserializer(context)
				.DeserializeAsAsyncEnumerable(response.Content, jsonSerializerContext.SerializerOptions, cancellationToken);

		return new RestResponse
		{
			ReasonPhrase = response.ReasonPhrase,
			Version = response.Version,
			Result = Result.Success(asyncResult, response.StatusCode)
				.WithHeaders(response.Headers.ToElementCollection())
		};
	}

	// Keyed by the request type: its own metadata (a probe that also runs its assembly's module initializer), never
	// another request's deserializer for the same element type.
	private IRestStreamDeserializer ResolveDeserializer(RestResponseContext context) =>
		RestRequests.TryGet(context.Request.GetType(), out RestRequestMetadata? metadata) && metadata.StreamDeserializer is { } create
			? create(serviceProvider)
			: throw new InvalidOperationException(
				$"{nameof(ComposeAsync)}: No stream deserializer for the request '{context.Request.GetType().Name}'. " +
				$"Implement {nameof(IRestStreamDeserializer<>)} on the request: its generated metadata carries none (a generic stream " +
				"request, or one the RestRequestGenerator could not register — see XRR002 and XRR003).");
}
