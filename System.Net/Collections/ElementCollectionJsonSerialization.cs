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
using System.Text.Json.Serialization;

namespace System.Collections;

/// <summary>
/// JSON converter factory for <see cref="ElementCollection"/>, providing AOT-compatible serialization.
/// </summary>
public sealed class ElementCollectionJsonConverterFactory : JsonConverterFactory
{
	/// <inheritdoc/>
	public override bool CanConvert(Type typeToConvert)
	{
		ArgumentNullException.ThrowIfNull(typeToConvert);

		return typeToConvert == typeof(ElementCollection);
	}

	/// <inheritdoc/>
	public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(typeToConvert);
		ArgumentNullException.ThrowIfNull(options);

		return new ElementCollectionJsonConverter();
	}
}

/// <summary>
/// JSON converter for <see cref="ElementCollection"/> that serializes it as an array of <see cref="ElementEntry"/> objects.
/// </summary>
/// <remarks>A JSON <c>null</c> reads as a new empty collection, so a payload never leaves an
/// <see cref="ElementCollection"/> property such as <c>Result.Errors</c> null.</remarks>
public sealed class ElementCollectionJsonConverter : JsonConverter<ElementCollection>
{
	// ElementEntry's own converter, called directly so entries need no metadata from the caller's options.
	private static readonly ElementEntryJsonConverter s_entryConverter = new();

	/// <inheritdoc/>
	public override bool HandleNull => true;

	/// <inheritdoc/>
	public override ElementCollection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.Null)
		{
			return [];
		}

		if (reader.TokenType != JsonTokenType.StartArray)
		{
			throw new JsonException("ElementCollection must be serialized as a JSON array.");
		}

		// Built as it is read: not handed out yet, so filled without its lock.
		ElementCollection collection = [];

		while (reader.Read())
		{
			if (reader.TokenType == JsonTokenType.EndArray)
			{
				break;
			}

			if (reader.TokenType == JsonTokenType.StartObject)
			{
				collection.AddWhileOwned(s_entryConverter.Read(ref reader, typeof(ElementEntry), options));
			}
			else
			{
				// Not an entry: step over it whole so a nested array cannot end this one early.
				reader.Skip();
			}
		}

		return collection;
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, ElementCollection? value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);

		if (value is null)
		{
			writer.WriteNullValue();
			return;
		}

		writer.WriteStartArray();

		foreach (ElementEntry entry in value)
		{
			s_entryConverter.Write(writer, entry, options);
		}

		writer.WriteEndArray();
	}
}
