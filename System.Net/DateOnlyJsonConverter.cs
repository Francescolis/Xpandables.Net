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
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System;

/// <summary>
/// Writes a <see cref="DateOnly"/> as ISO 8601 (<c>yyyy-MM-dd</c>, as System.Text.Json does) and reads it from ISO 8601 or
/// from the date format of <paramref name="culture"/>: the format of data persisted by an application that wrote dates
/// with that culture. Dictionary keys are read and written the same way; <see cref="Nullable{T}"/> is covered by
/// System.Text.Json through this converter.
/// </summary>
/// <param name="culture">The culture whose date format is read after ISO 8601: the culture the data was written with.</param>
/// <remarks>Register it on the options of the data to read (<c>options.Converters.Add(new DateOnlyJsonConverter(
/// CultureInfo.GetCultureInfo("fr-FR")))</c>). Keep HTTP input strict (System.Text.Json's own ISO reading) unless clients send
/// that format too.</remarks>
public sealed class DateOnlyJsonConverter(CultureInfo culture) : JsonConverter<DateOnly>
{
	private const string Iso = "yyyy-MM-dd";
	internal const int MaxLength = 64;
	private readonly CultureInfo _culture = culture ?? throw new ArgumentNullException(nameof(culture));

	/// <inheritdoc/>
	public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.String
			? Parse(ref reader)
			: throw new JsonException($"A date is a JSON string; found a {reader.TokenType} value.");

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		Span<char> buffer = stackalloc char[10];
		_ = value.TryFormat(buffer, out int written, Iso, CultureInfo.InvariantCulture);
		writer.WriteStringValue(buffer[..written]);
	}

	/// <inheritdoc/>
	public override DateOnly ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		Parse(ref reader);

	/// <inheritdoc/>
	public override void WriteAsPropertyName(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		Span<char> buffer = stackalloc char[10];
		_ = value.TryFormat(buffer, out int written, Iso, CultureInfo.InvariantCulture);
		writer.WritePropertyName(buffer[..written]);
	}

	private DateOnly Parse(ref Utf8JsonReader reader)
	{
		int length = reader.HasValueSequence ? checked((int)reader.ValueSequence.Length) : reader.ValueSpan.Length;
		if (length <= MaxLength)
		{
			Span<char> buffer = stackalloc char[MaxLength];
			ReadOnlySpan<char> value = buffer[..reader.CopyString(buffer)];
			if (DateOnly.TryParseExact(value, Iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
				|| DateOnly.TryParse(value, _culture, DateTimeStyles.None, out date))
			{
				return date;
			}
		}

		// The value is not repeated: it may be personal data.
		throw new JsonException($"The value is neither an ISO 8601 date (yyyy-MM-dd) nor a date of the {CultureName(_culture)} format.");
	}

	internal static string CultureName(CultureInfo culture) => culture.Name.Length == 0 ? "invariant" : culture.Name;
}
