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

namespace System.Collections.Generic;

/// <summary>
/// Converts cursor tokens between their string form and <typeparamref name="TCursor"/> without reflection.
/// </summary>
/// <remarks>
/// <para>Each supported key type is parsed by a direct call chosen once per <typeparamref name="TCursor"/>: no
/// <see cref="Type.MakeGenericType"/>, <see cref="Activator.CreateInstance(Type)"/>, <c>TypeDescriptor</c> or
/// reflection-based <c>JsonSerializer</c>, so the conversion survives trimming and ahead-of-time compilation.</para>
/// <para>Cursors are restricted to scalars. A cursor key must be totally ordered so that
/// <c>WHERE key &gt; @cursor</c> is meaningful; collections, dictionaries and dynamic objects cannot be one.
/// Anything outside the supported set fails with an actionable message pointing at
/// <c>WithFormatter</c>/<c>WithParser</c>.</para>
/// <para>Parsing is always <see cref="CultureInfo.InvariantCulture"/>. A cursor token travels between machines —
/// it is emitted by one server and presented back to another — so a culture-sensitive parse would make a token
/// issued by an <c>en-US</c> node unreadable on a <c>de-DE</c> node.</para>
/// </remarks>
/// <typeparam name="TCursor">The cursor key type.</typeparam>
internal static class CursorTokenConverter<TCursor>
{
	private static readonly Type s_underlyingType = Nullable.GetUnderlyingType(typeof(TCursor)) ?? typeof(TCursor);
	private static readonly Func<string, object>? s_parser = BuildParser();

	/// <summary>
	/// Gets a value indicating whether <typeparamref name="TCursor"/> can be parsed from a token.
	/// </summary>
	internal static bool IsSupported => s_parser is not null;

	/// <summary>
	/// Formats a cursor value as its token representation.
	/// </summary>
	internal static string? Format(object? value) => value switch
	{
		null => null,
		string text => text,
		// Round-trip formats: the general ones drop fractional seconds (and a DateTime's kind, a TimeOnly's seconds),
		// and a keyset page would repeat or skip rows.
		DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
		DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
		TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
		IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
		_ => value.ToString()
	};

	/// <summary>
	/// Parses a token back into <typeparamref name="TCursor"/>, or <see langword="null"/> when the token is null.
	/// </summary>
	/// <exception cref="NotSupportedException">
	/// <typeparamref name="TCursor"/> is not a supported cursor key type.
	/// </exception>
	internal static object? Parse(string? token)
	{
		if (token is null)
		{
			return null;
		}

		Func<string, object> parser = s_parser ?? throw new NotSupportedException(
			$"'{typeof(TCursor)}' is not a supported cursor key type. Supported types are strings, the built-in " +
			"numeric types, bool, char, Guid, enums, and the date and time types (plus their nullable forms). " +
			"Supply a custom converter with WithFormatter(...)/WithParser(...) to use any other type.");

		return parser(token);
	}

	/// <summary>
	/// Coerces an already-materialised token value to <typeparamref name="TCursor"/>.
	/// </summary>
	/// <remarks>Callers may hand back a token as the value they originally formatted, or as its string form after
	/// a round trip through a query string. Both are accepted.</remarks>
	internal static TCursor? Coerce(object? value) => value switch
	{
		null => default,
		TCursor typed => typed,
		string text => (TCursor?)Parse(text),
		_ => (TCursor?)Parse(Format(value)!)
	};

	private static Func<string, object>? BuildParser()
	{
		// Each arm closes over nothing and is resolved at first use of the closed generic type, so this
		// is a single switch per TCursor for the life of the process — not a per-token lookup.
		if (s_underlyingType == typeof(string))
		{
			return static token => token;
		}

		if (s_underlyingType.IsEnum)
		{
			// Enum.Parse(Type, ...) needs the enum's fields preserved; TCursor is a statically known type
			// argument here, so the trimmer roots it without an annotation.
			return static token => Enum.Parse(s_underlyingType, token, ignoreCase: true);
		}

		return Type.GetTypeCode(s_underlyingType) switch
		{
			TypeCode.Boolean => static token => bool.Parse(token),
			TypeCode.Char => static token => char.Parse(token),
			TypeCode.SByte => static token => sbyte.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Byte => static token => byte.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Int16 => static token => short.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.UInt16 => static token => ushort.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Int32 => static token => int.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.UInt32 => static token => uint.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Int64 => static token => long.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.UInt64 => static token => ulong.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Single => static token => float.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Double => static token => double.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.Decimal => static token => decimal.Parse(token, CultureInfo.InvariantCulture),
			TypeCode.DateTime => static token => DateTime.Parse(token, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
			_ => BuildNonTypeCodeParser()
		};
	}

	private static Func<string, object>? BuildNonTypeCodeParser()
	{
		if (s_underlyingType == typeof(Guid))
		{
			return static token => Guid.Parse(token, CultureInfo.InvariantCulture);
		}

		if (s_underlyingType == typeof(DateTimeOffset))
		{
			return static token => DateTimeOffset.Parse(token, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
		}

		if (s_underlyingType == typeof(DateOnly))
		{
			return static token => DateOnly.Parse(token, CultureInfo.InvariantCulture);
		}

		if (s_underlyingType == typeof(TimeOnly))
		{
			return static token => TimeOnly.TryParseExact(token, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly exact)
				? exact
				: TimeOnly.Parse(token, CultureInfo.InvariantCulture);
		}

		if (s_underlyingType == typeof(TimeSpan))
		{
			return static token => TimeSpan.Parse(token, CultureInfo.InvariantCulture);
		}

		return null;
	}
}
