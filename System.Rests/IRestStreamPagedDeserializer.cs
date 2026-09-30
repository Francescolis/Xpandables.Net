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
	/// Gets the item type deserialized by this paged stream deserializer.
	/// </summary>
	Type ResultType { get; }

	/// <summary>
	/// Deserializes HTTP content into an async paged stream result.
	/// </summary>
	object DeserializeAsAsyncPagedEnumerable(
		HttpContent content,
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
	/// <summary>
	/// Gets the item type deserialized by this paged stream deserializer.
	/// </summary>
	new Type ResultType => typeof(TResult);

	Type IRestStreamPagedDeserializer.ResultType => ResultType;

	/// <inheritdoc/>
	object IRestStreamPagedDeserializer.DeserializeAsAsyncPagedEnumerable(
		HttpContent content,
		JsonSerializerOptions options,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(options);

		JsonTypeInfo<TResult> typeInfo = RestJsonMetadata.Resolve<TResult>(options);

		return DeserializeAsAsyncPagedEnumerable(content, typeInfo, cancellationToken);
	}

	/// <summary>
	/// Deserializes HTTP content into an async paged stream using explicit JSON metadata.
	/// </summary>
	IAsyncPagedEnumerable<TResult?> DeserializeAsAsyncPagedEnumerable(
		HttpContent content,
		JsonTypeInfo<TResult> jsonTypeInfo,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return content.ReadFromJsonAsAsyncPagedEnumerable(
			jsonTypeInfo,
			PaginationStrategy.Manual,
			cancellationToken);
	}
}
