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
/// <remarks>The options must carry a source-generated resolver: without one, System.Text.Json would fall back to
/// reflection under JIT and fail under Native AOT, so the same application would behave differently depending on how it
/// is published. The constructor refuses such options instead.</remarks>
/// <param name="serializerOptions">The JSON serialization options to use when resolving type metadata. Cannot be null, and
/// must have a <see cref="JsonSerializerOptions.TypeInfoResolver"/>.</param>
/// <exception cref="ArgumentNullException"><paramref name="serializerOptions"/> is <see langword="null"/>.</exception>
/// <exception cref="InvalidOperationException"><paramref name="serializerOptions"/> has no type-info resolver.</exception>
public sealed class DefaultJsonSerializerContext(JsonSerializerOptions serializerOptions) : IJsonSerializerContext
{
	/// <inheritdoc/>
	public JsonSerializerOptions SerializerOptions { get; } = RequireResolver(serializerOptions);

	private static JsonSerializerOptions RequireResolver(JsonSerializerOptions serializerOptions)
	{
		ArgumentNullException.ThrowIfNull(serializerOptions);
		return serializerOptions.TypeInfoResolver is not null
			? serializerOptions
			: throw new InvalidOperationException(
				"The JsonSerializerOptions have no TypeInfoResolver: add a source-generated context, for example " +
				"options.TypeInfoResolverChain.Add(AppJsonContext.Default), and ResultJsonContext.Default, " +
				"OptionalJsonContext.Default, ElementCollectionContext.Default or ElementEntryContext.Default for the library types " +
				"you serialize. Set TypeInfoResolver = new DefaultJsonTypeInfoResolver() only to opt into reflection-based JSON.");
	}

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">No metadata is registered for <paramref name="type"/>.</exception>
	/// <remarks><see cref="JsonSerializerOptions.GetTypeInfo(Type)"/> reports a type its resolvers do not know
	/// with <see cref="NotSupportedException"/>; it is translated into the documented
	/// <see cref="InvalidOperationException"/>, which callers already handle.</remarks>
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
