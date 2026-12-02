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
using System.Diagnostics.CodeAnalysis;
using System.Results;

namespace System.Rests.ResponseBuilders;

/// <summary>
/// Composes a paged stream RestResponse asynchronously using the provided RestResponseContext.
/// </summary>
/// <remarks>
/// This implementation returns an <see cref="IAsyncPagedEnumerable{T}"/>, empty for a JSON Lines page without a body (its
/// pagination is the one its headers carry).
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
		// An empty JSON Lines page (200, no body) is a sequence too: its pagination is in the headers.
		return context.Message.IsSuccessStatusCode
			&& (!context.HasNoContent || RestResponses.IsEmptyJsonLinesPage(context))
			&& context.Request.ResultType is not null
			&& context.Request is IRestRequestStreamPaged;
	}

	/// <inheritdoc/>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "The response is returned to the caller, which owns and disposes it.")]
	public ValueTask<RestResponse> ComposeAsync(
		RestResponseContext context, CancellationToken cancellationToken = default)
	{
		RestResponses.EnsureCanCompose(this, context);
		HttpResponseMessage response = context.Message;

		IRestStreamPagedDeserializer deserializer = context.Request as IRestStreamPagedDeserializer
			?? throw new RestConfigurationException(
				$"{nameof(ComposeAsync)}: The paged stream request '{context.Request.GetType().Name}' does not implement " +
				$"{nameof(IRestStreamPagedDeserializer)}<T>: declare it partial so that the RestRequestGenerator adds it (XRR005), or implement it.");

		object sequence = deserializer.DeserializeAsAsyncPagedEnumerable(response, jsonSerializerContext.SerializerOptions, cancellationToken);

		return new(RestResponses.Create(context, Result.Success(sequence, response.StatusCode)));
	}
}
