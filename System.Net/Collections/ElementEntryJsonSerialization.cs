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

using Microsoft.Extensions.Primitives;

namespace System.Collections;

/// <summary>
/// JSON converter factory for ElementEntry types, providing AOT-compatible serialization for .NET 10.
/// </summary>
public sealed class ElementEntryJsonConverterFactory : JsonConverterFactory
{
	/// <inheritdoc/>
	public override bool CanConvert(Type typeToConvert)
	{
		ArgumentNullException.ThrowIfNull(typeToConvert);
		return typeToConvert == typeof(ElementEntry);
	}

	/// <inheritdoc/>
	public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(typeToConvert);
		ArgumentNullException.ThrowIfNull(options);

		return new ElementEntryJsonConverter();
	}
}

/// <summary>
/// JSON converter for ElementEntry that provides clean serialization optimized for AOT scenarios.
/// </summary>
/// <remarks>
/// <see cref="ElementEntry"/> carries this converter through <see cref="JsonConverterAttribute"/>, so every
/// context and options instance uses it. It writes <c>{"key":"k","values":["v1","v2"]}</c> — the values are
/// always an array — and reads the values either as an array of strings or as a single string.
/// </remarks>
public sealed class ElementEntryJsonConverter : JsonConverter<ElementEntry>
{
	/// <inheritdoc/>
	public override ElementEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			throw new JsonException("ElementEntry must be a JSON object.");
		}

		string? key = null;
		StringValues values = default;

		while (reader.Read())
		{
			if (reader.TokenType == JsonTokenType.EndObject)
			{
				break;
			}

			if (reader.TokenType == JsonTokenType.PropertyName)
			{
				string? propertyName = reader.GetString();
				reader.Read();

				if (string.Equals(propertyName, "key", StringComparison.OrdinalIgnoreCase))
				{
					key = reader.GetString();
				}
				else if (string.Equals(propertyName, "values", StringComparison.OrdinalIgnoreCase)
					&& reader.TokenType == JsonTokenType.StartArray)
				{
					var valuesList = new List<string>();
					while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
					{
						if (reader.TokenType == JsonTokenType.String)
						{
							string? value = reader.GetString();
							if (value is not null)
							{
								valuesList.Add(value);
							}
						}
						else
						{
							reader.Skip();
						}
					}
					values = new StringValues([.. valuesList]);
				}
				else if (string.Equals(propertyName, "values", StringComparison.OrdinalIgnoreCase)
					&& reader.TokenType == JsonTokenType.String)
				{
					string? singleValue = reader.GetString();
					values = singleValue is not null ? new StringValues(singleValue) : StringValues.Empty;
				}
				else
				{
					// Unknown property, or a value of an unexpected shape: step over it whole so that a
					// nested object or array cannot be mistaken for this entry's own tokens.
					reader.Skip();
				}
			}
		}

		if (string.IsNullOrEmpty(key))
		{
			throw new JsonException("ElementEntry requires a non-null key.");
		}

		if (values.Count == 0)
		{
			throw new JsonException("ElementEntry requires at least one string value.");
		}

		return new ElementEntry(key, values);
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, ElementEntry value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(value);
		ArgumentNullException.ThrowIfNull(writer);

		writer.WriteStartObject();
		writer.WriteString("key", value.Key);

		writer.WriteStartArray("values");
		foreach (string? val in value.Values)
		{
			writer.WriteStringValue(val);
		}
		writer.WriteEndArray();

		writer.WriteEndObject();
	}
}
