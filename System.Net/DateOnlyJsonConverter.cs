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
/// Provides functionality to convert between DateOnly instances and their JSON representation.
/// </summary>
/// <remarks>
/// Values are written in the culture-independent ISO-8601 date format (<c>yyyy-MM-dd</c>) and read back the same way,
/// with a tolerant fallback for payloads written before this converter was made culture-invariant.
/// <para>
/// <b>Why invariant.</b> JSON produced here is persisted (outbox/inbox rows, event payloads) and read back later on a
/// different thread — typically a background processor whose culture is the machine default, not the request culture.
/// Formatting with the ambient culture wrote dates such as <c>15/05/1990</c> under a French request and then failed to
/// parse them on the processor, dead-lettering the event permanently. A serialized date must never depend on who
/// happened to write it.
/// </para>
/// </remarks>
public sealed class DateOnlyJsonConverter : JsonConverter<DateOnly>
{
	/// <inheritdoc/>
	public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		string? value = reader.GetString();

		if (string.IsNullOrWhiteSpace(value))
		{
			return default;
		}

		if (DateOnlyJsonFormat.TryParse(value, out DateOnly result))
		{
			return result;
		}

		throw new ValidationException(
			new ValidationResult(
				$"The value '{value}' is not a valid ISO-8601 date.",
				new[] { reader.TokenType.ToString() }),
			null,
			value);
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);

		writer.WriteStringValue(value.ToString(DateOnlyJsonFormat.Iso, CultureInfo.InvariantCulture));
	}
}

/// <summary>
/// Shared ISO-8601 formatting and tolerant parsing for the <see cref="DateOnly"/> JSON converters.
/// </summary>
internal static class DateOnlyJsonFormat
{
	/// <summary>The one format dates are written in: culture-independent and round-trippable.</summary>
	public const string Iso = "yyyy-MM-dd";

	/// <summary>
	/// Parses a serialized date. ISO-8601 is tried first — everything written by this converter — then the invariant
	/// and current cultures, so payloads persisted before the invariant fix still deserialize instead of dead-lettering.
	/// </summary>
	public static bool TryParse(string value, out DateOnly result)
	{
		if (DateOnly.TryParseExact(value, Iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
		{
			return true;
		}

		if (DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
		{
			return true;
		}

		return DateOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out result);
	}
}

/// <summary>
/// Provides a custom JSON converter for handling nullable DateOnly values during serialization and deserialization.
/// </summary>
/// <remarks>Nullable counterpart of <see cref="DateOnlyJsonConverter"/>: null is written as JSON null, a value is
/// written in the culture-independent ISO-8601 date format, and an empty or whitespace string reads back as null. See
/// that converter for why the format must not depend on the ambient culture.</remarks>
public sealed class NullableDateOnlyJsonConverter : JsonConverter<DateOnly?>
{
	/// <inheritdoc/>
	public override DateOnly? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		string? value = reader.GetString();
		if (string.IsNullOrWhiteSpace(value))
		{
			return null;
		}

		if (DateOnlyJsonFormat.TryParse(value, out DateOnly result))
		{
			return result;
		}

		throw new ValidationException(
			new ValidationResult(
				$"The value '{value}' is not a valid ISO-8601 date.",
				new[] { reader.TokenType.ToString() }),
			null,
			value);
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, DateOnly? value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);

		if (value is null)
		{
			writer.WriteNullValue();
			return;
		}

		writer.WriteStringValue(value.Value.ToString(DateOnlyJsonFormat.Iso, CultureInfo.InvariantCulture));
	}
}
