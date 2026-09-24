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
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System;

/// <summary>
/// Provides a default implementation of the JSON serializer context that supplies JSON serialization options and type
/// metadata for JSON serialization operations.
/// </summary>
/// <param name="serializerOptions">The JSON serialization options to use when resolving type metadata. Cannot be null.</param>
public sealed class DefaultJsonSerializerContext(JsonSerializerOptions serializerOptions) : IJsonSerializerContext
{
	/// <inheritdoc/>
	public JsonSerializerOptions SerializerOptions { get; } = serializerOptions ?? throw new ArgumentNullException(nameof(serializerOptions));

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">No metadata is registered for <paramref name="type"/>.</exception>
	/// <remarks><see cref="JsonSerializerOptions.GetTypeInfo(Type)"/> reports a type its resolvers do not know
	/// with <see cref="NotSupportedException"/>; it is translated into the documented
	/// <see cref="InvalidOperationException"/>, which callers already handle — the raw exception used to escape
	/// them and be reported by the REST client as <c>405 Method Not Allowed</c>.</remarks>
	public JsonTypeInfo ResolveJsonTypeInfo(Type type)
	{
		ArgumentNullException.ThrowIfNull(type);

		try
		{
			return SerializerOptions.GetTypeInfo(type)
				?? throw new InvalidOperationException($"No JsonTypeInfo registered for type '{type.FullName}'.");
		}
		catch (NotSupportedException exception)
		{
			throw new InvalidOperationException($"No JsonTypeInfo registered for type '{type.FullName}'.", exception);
		}
	}
}
