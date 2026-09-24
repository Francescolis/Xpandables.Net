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

namespace System.Rests;

/// <summary>
/// Resolves JSON metadata for the stream deserializers, reporting a type without metadata as a configuration
/// error.
/// </summary>
internal static class RestJsonMetadata
{
	/// <summary>
	/// Returns the metadata of <typeparamref name="T"/> from <paramref name="options"/>.
	/// </summary>
	/// <exception cref="RestConfigurationException">No metadata is registered for <typeparamref name="T"/>.</exception>
	internal static JsonTypeInfo<T> Resolve<T>(JsonSerializerOptions options)
	{
		try
		{
			return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
		}
		catch (NotSupportedException exception)
		{
			throw new RestConfigurationException(
				$"No JSON metadata is registered for the type '{typeof(T)}'. Add it to a source-generated " +
				"JsonSerializerContext with [JsonSerializable(typeof(...))] and register that context.",
				exception);
		}
	}
}
