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
/// Writes a <see cref="TimeOnly"/> as System.Text.Json does (<c>HH:mm:ss</c>, with seven fraction digits when there is a
/// fraction) and reads it from ISO 8601 (<c>HH:mm</c>, <c>HH:mm:ss</c>, with or without fraction) or from the time
/// format of <paramref name="culture"/>. Dictionary keys are read and written the same way; <see cref="Nullable{T}"/> is
/// covered by System.Text.Json through this converter.
/// </summary>
/// <param name="culture">The culture whose time format is read after ISO 8601: the culture the data was written with.</param>
/// <remarks>Register it on the options of the data to read (<c>options.Converters.Add(new TimeOnlyJsonConverter(
/// CultureInfo.GetCultureInfo("fr-FR")))</c>). Keep HTTP input strict (System.Text.Json's own ISO reading) unless clients send
/// that format too.</remarks>
public sealed class TimeOnlyJsonConverter(CultureInfo culture) : JsonConverter<TimeOnly>
{
	private static readonly string[] s_isoFormats = ["HH:mm:ss.FFFFFFF", "HH:mm:ss", "HH:mm"];
	private readonly CultureInfo _culture = culture ?? throw new ArgumentNullException(nameof(culture));

	/// <inheritdoc/>
	public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.String
			? Parse(ref reader)
			: throw new JsonException($"A time is a JSON string; found a {reader.TokenType} value.");

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		Span<char> buffer = stackalloc char[16];
		_ = value.ToTimeSpan().TryFormat(buffer, out int written, "c", CultureInfo.InvariantCulture);
		writer.WriteStringValue(buffer[..written]);
	}

	/// <inheritdoc/>
	public override TimeOnly ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		Parse(ref reader);

	/// <inheritdoc/>
	public override void WriteAsPropertyName(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		Span<char> buffer = stackalloc char[16];
		_ = value.ToTimeSpan().TryFormat(buffer, out int written, "c", CultureInfo.InvariantCulture);
		writer.WritePropertyName(buffer[..written]);
	}

	private TimeOnly Parse(ref Utf8JsonReader reader)
	{
		int length = reader.HasValueSequence ? checked((int)reader.ValueSequence.Length) : reader.ValueSpan.Length;
		if (length <= DateOnlyJsonConverter.MaxLength)
		{
			Span<char> buffer = stackalloc char[DateOnlyJsonConverter.MaxLength];
			ReadOnlySpan<char> value = buffer[..reader.CopyString(buffer)];
			if (TimeOnly.TryParseExact(value, s_isoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time)
				|| TimeOnly.TryParse(value, _culture, DateTimeStyles.None, out time))
			{
				return time;
			}
		}

		// The value is not repeated: it may be personal data.
		throw new JsonException($"The value is neither an ISO 8601 time (HH:mm, HH:mm:ss or HH:mm:ss.fffffff) nor a time of the {DateOnlyJsonConverter.CultureName(_culture)} format.");
	}
}
