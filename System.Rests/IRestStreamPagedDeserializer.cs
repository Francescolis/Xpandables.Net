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
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Rests;

/// <summary>
/// The non-generic contract the paged stream response composer calls on a paged stream request, which implements
/// <see cref="IRestStreamPagedDeserializer{TResult}"/> (added by the RestRequestGenerator, or written by hand).
/// </summary>
public interface IRestStreamPagedDeserializer
{
	/// <summary>
	/// Deserializes an HTTP response into an async paged stream result: the paged JSON body, or JSON Lines with the
	/// pagination of the response headers (<see cref="PagedJsonLines"/>).
	/// </summary>
	object DeserializeAsAsyncPagedEnumerable(
		HttpResponseMessage response,
		JsonSerializerOptions options,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a typed AOT-safe paged stream deserializer contract.
/// </summary>
/// <typeparam name="TResult">The item type produced by the async paged stream.</typeparam>
public interface IRestStreamPagedDeserializer<TResult> : IRestStreamPagedDeserializer
	where TResult : notnull
{
	/// <inheritdoc/>
	object IRestStreamPagedDeserializer.DeserializeAsAsyncPagedEnumerable(
		HttpResponseMessage response,
		JsonSerializerOptions options,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(response);
		ArgumentNullException.ThrowIfNull(options);

		JsonTypeInfo<TResult> typeInfo = RestJsonMetadata.Resolve<TResult>(options);

		return DeserializeAsAsyncPagedEnumerable(response, typeInfo, cancellationToken);
	}

	/// <summary>
	/// Deserializes an HTTP response into an async paged stream using explicit JSON metadata: JSON Lines when its content
	/// type is <see cref="PagedJsonLines.MediaType"/> or <see cref="PagedJsonLines.NdjsonMediaType"/> (the pagination is
	/// then the one its headers carry, <see cref="Pagination.Empty"/> when they carry none), otherwise the paged JSON body.
	/// </summary>
	IAsyncPagedEnumerable<TResult?> DeserializeAsAsyncPagedEnumerable(
		HttpResponseMessage response,
		JsonTypeInfo<TResult> jsonTypeInfo,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(response);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return response.ReadFromJsonAsAsyncPagedEnumerable(
			jsonTypeInfo,
			PaginationStrategy.Manual,
			cancellationToken: cancellationToken);
	}
}
