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
/// Writes a <see cref="TimeOnly"/> as ISO 8601 (<c>HH:mm:ss</c>, with up to seven fraction digits when there is a
/// fraction) and reads it from ISO 8601 (<c>HH:mm</c>, <c>HH:mm:ss</c>, with or without fraction) or from the time
/// format of <paramref name="culture"/>. Dictionary keys are read and written the same way; <see cref="Nullable{T}"/> is
/// covered by System.Text.Json through this converter.
/// </summary>
/// <param name="culture">The culture whose time format is read after ISO 8601: the culture the data was written with.</param>
public sealed class TimeOnlyJsonConverter(CultureInfo culture) : JsonConverter<TimeOnly>
{
	private const string Iso = "HH:mm:ss.FFFFFFF";
	private static readonly string[] s_isoFormats = ["HH:mm:ss.FFFFFFF", "HH:mm:ss", "HH:mm"];
	private readonly CultureInfo _culture = culture ?? throw new ArgumentNullException(nameof(culture));

	/// <inheritdoc/>
	public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.String
			? Parse(reader.GetString()!)
			: throw new JsonException($"A time is a JSON string; found a {reader.TokenType} value.");

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WriteStringValue(value.ToString(Iso, CultureInfo.InvariantCulture));
	}

	/// <inheritdoc/>
	public override TimeOnly ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		Parse(reader.GetString()!);

	/// <inheritdoc/>
	public override void WriteAsPropertyName(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WritePropertyName(value.ToString(Iso, CultureInfo.InvariantCulture));
	}

	private TimeOnly Parse(string value) =>
		TimeOnly.TryParseExact(value, s_isoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time)
		|| TimeOnly.TryParse(value, _culture, DateTimeStyles.None, out time)
			? time
			: throw new JsonException($"The value is neither an ISO 8601 time (HH:mm:ss) nor a time of the {DateOnlyJsonConverter.CultureName(_culture)} format.");
}
