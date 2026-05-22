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

namespace System.Rests.Abstractions;

/// <summary>
/// Defines a non-generic bridge contract for stream deserializers resolved by result type.
/// </summary>
public interface IRestStreamDeserializer
{
	/// <summary>
	/// Gets the item type deserialized by this stream deserializer.
	/// </summary>
	Type ResultType { get; }

	/// <summary>
	/// Deserializes HTTP content into an async stream result.
	/// </summary>
	object DeserializeAsAsyncEnumerable(
		HttpContent content,
		JsonSerializerOptions options,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a typed AOT-safe stream deserializer contract.
/// </summary>
/// <typeparam name="TResult">The item type produced by the async stream.</typeparam>
public interface IRestStreamDeserializer<TResult> : IRestStreamDeserializer
	where TResult : notnull
{
	/// <summary>
	/// Gets the item type deserialized by this stream deserializer.
	/// </summary>
	new Type ResultType => typeof(TResult);

	Type IRestStreamDeserializer.ResultType => ResultType;

	/// <inheritdoc/>
	object IRestStreamDeserializer.DeserializeAsAsyncEnumerable(
		HttpContent content,
		JsonSerializerOptions options,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(options);

		var typeInfo = (JsonTypeInfo<TResult>)(options.GetTypeInfo(typeof(TResult))
			?? throw new InvalidOperationException($"No JsonTypeInfo metadata found for type '{typeof(TResult).Name}'."));

		return DeserializeAsAsyncEnumerable(content, typeInfo, cancellationToken);
	}

	/// <summary>
	/// Deserializes HTTP content into an async stream using explicit JSON metadata.
	/// </summary>
	IAsyncEnumerable<TResult?> DeserializeAsAsyncEnumerable(
		HttpContent content,
		JsonTypeInfo<TResult> jsonTypeInfo,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(content);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		return content.ReadFromJsonAsAsyncEnumerable(jsonTypeInfo, cancellationToken);
	}
}
