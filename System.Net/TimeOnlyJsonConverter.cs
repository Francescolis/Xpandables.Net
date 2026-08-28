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

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System;

/// <summary>
/// Provides functionality to convert between <see langword="TimeOnly"/> instances and their JSON representation.
/// </summary>
/// <remarks>
/// Values are written in the culture-independent ISO-8601 time format (<c>HH:mm:ss.fffffff</c>) and read back the same
/// way, with a tolerant fallback for payloads written before this converter was made culture-invariant.
/// <para>
/// <b>Why invariant.</b> JSON produced here is persisted (outbox/inbox rows, event payloads) and read back later on a
/// different thread whose culture is the machine default, not the request culture. Formatting with the ambient culture
/// makes a persisted value unreadable by whoever reads it next — see <see cref="DateOnlyJsonConverter"/>, where exactly
/// that dead-lettered events permanently.
/// </para>
/// </remarks>
public sealed class TimeOnlyJsonConverter : JsonConverter<TimeOnly>
{
	/// <inheritdoc/>
	public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		string? value = reader.GetString();
		if (string.IsNullOrWhiteSpace(value))
		{
			return default;
		}

		if (TimeOnlyJsonFormat.TryParse(value, out TimeOnly result))
		{
			return result;
		}

		throw new ValidationException(
			new ValidationResult(
				$"The value '{value}' is not a valid ISO-8601 time.",
				new[] { reader.TokenType.ToString() }),
			null,
			value);
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);

		writer.WriteStringValue(value.ToString(TimeOnlyJsonFormat.Iso, CultureInfo.InvariantCulture));
	}
}

/// <summary>
/// Shared ISO-8601 formatting and tolerant parsing for the <see cref="TimeOnly"/> JSON converters.
/// </summary>
internal static class TimeOnlyJsonFormat
{
	/// <summary>The one format times are written in: culture-independent and round-trippable.</summary>
	public const string Iso = "HH:mm:ss.fffffff";

	/// <summary>
	/// Parses a serialized time. The ISO round-trip format is tried first — everything written by this converter — then
	/// the invariant and current cultures, so payloads persisted before the invariant fix still deserialize.
	/// </summary>
	public static bool TryParse(string value, out TimeOnly result)
	{
		if (TimeOnly.TryParseExact(value, Iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
		{
			return true;
		}

		if (TimeOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
		{
			return true;
		}

		return TimeOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out result);
	}
}

/// <summary>
/// Provides a JSON converter for nullable TimeOnly values, enabling serialization and deserialization of TimeOnly?
/// types.
/// </summary>
/// <remarks>Nullable counterpart of <see cref="TimeOnlyJsonConverter"/>: null is written as JSON null, a value is
/// written in the culture-independent ISO-8601 time format, and an empty or whitespace string reads back as null.</remarks>
public sealed class NullableTimeOnlyJsonConverter : JsonConverter<TimeOnly?>
{
	/// <inheritdoc/>
	public override TimeOnly? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		string? value = reader.GetString();
		if (string.IsNullOrWhiteSpace(value))
		{
			return null;
		}

		if (TimeOnlyJsonFormat.TryParse(value, out TimeOnly result))
		{
			return result;
		}

		throw new ValidationException(
			new ValidationResult(
				$"The value '{value}' is not a valid ISO-8601 time.",
				new[] { reader.TokenType.ToString() }),
			null,
			value);
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, TimeOnly? value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);

		if (value is null)
		{
			writer.WriteNullValue();
			return;
		}

		writer.WriteStringValue(value.Value.ToString(TimeOnlyJsonFormat.Iso, CultureInfo.InvariantCulture));
	}
}
