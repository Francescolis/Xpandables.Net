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
/// Resolves JSON metadata for the composers and the stream deserializers, reporting a type without metadata (or options
/// without a resolver) as a configuration error.
/// </summary>
internal static class RestJsonMetadata
{
	/// <summary>Returns the metadata of <typeparamref name="T"/> from <paramref name="options"/>.</summary>
	/// <exception cref="RestConfigurationException">No metadata is available for <typeparamref name="T"/>.</exception>
	internal static JsonTypeInfo<T> Resolve<T>(JsonSerializerOptions options)
	{
		try
		{
			return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
		}
		catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
		{
			throw Missing(typeof(T), "type", exception);
		}
	}

	/// <summary>Returns the metadata of <paramref name="type"/> from <paramref name="context"/>.</summary>
	/// <param name="context">The JSON context of the application.</param>
	/// <param name="type">The type.</param>
	/// <param name="role">What the type is, for the message ("request body type", "result type").</param>
	/// <param name="advice">More advice, appended to the message.</param>
	/// <exception cref="RestConfigurationException">No metadata is available for <paramref name="type"/>.</exception>
	internal static JsonTypeInfo Resolve(IJsonSerializerContext context, Type type, string role, string? advice = null)
	{
		try
		{
			return context.ResolveJsonTypeInfo(type);
		}
		catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
		{
			throw Missing(type, role, exception, advice);
		}
	}

	private static RestConfigurationException Missing(Type type, string role, Exception exception, string? advice = null) =>
		new($"No JSON metadata is registered for the {role} '{type}'. Add it to a source-generated JsonSerializerContext " +
			"with [JsonSerializable(typeof(...))] and register that context." + (advice is null ? string.Empty : " " + advice),
			exception);
}
