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
using System.Diagnostics;
using System.Globalization;

namespace System.Collections.Generic;

/// <summary>
/// Converts cursor tokens between their string form and <typeparamref name="TCursor"/> without reflection.
/// </summary>
/// <remarks>
/// <para>Each key type is parsed by a direct call chosen once per <typeparamref name="TCursor"/>: no
/// <see cref="Type.MakeGenericType"/>, <see cref="Activator.CreateInstance(Type)"/>, <c>TypeDescriptor</c> or
/// reflection-based <c>JsonSerializer</c>, so the conversion survives trimming and ahead-of-time compilation.</para>
/// <para>The allow-list of <c>CursorKey</c> decides the key types (the numbers, strings, enums, <see cref="Guid"/> and
/// the date and time types); this converter is only reached for those.</para>
/// <para>Parsing is always <see cref="CultureInfo.InvariantCulture"/>. A cursor token travels between machines —
/// it is emitted by one server and presented back to another — so a culture-sensitive parse would make a token
/// issued by an <c>en-US</c> node unreadable on a <c>de-DE</c> node.</para>
/// </remarks>
/// <typeparam name="TCursor">The cursor key type.</typeparam>
internal static class CursorTokenConverter<TCursor>
{
	private static readonly Func<string, object> s_parser = BuildParser();

	/// <summary>
	/// Formats a cursor value as its token representation, or <see langword="null"/> for a null value.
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
		// Every other allowed key type (the numbers, enums, Guid, DateOnly, TimeSpan) is formattable.
		_ => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)
	};

	/// <summary>
	/// Parses a token back into <typeparamref name="TCursor"/>. Throws the parse's <see cref="FormatException"/>,
	/// <see cref="OverflowException"/> or <see cref="ArgumentException"/>.
	/// </summary>
	internal static object Parse(string token) => s_parser(token);

	private static Func<string, object> BuildParser()
	{
		// Each arm closes over nothing and is resolved at first use of the closed generic type, so this
		// is a single switch per TCursor for the life of the process — not a per-token lookup.
		if (typeof(TCursor) == typeof(string))
		{
			return static token => token;
		}

		if (typeof(TCursor).IsEnum)
		{
			// Enum.Parse(Type, ...) needs the enum's fields preserved; TCursor is a statically known type
			// argument here, so the trimmer roots it without an annotation.
			// Case-sensitive: an enum may have members whose names differ only by case (Alpha, alpha), and the token
			// holds the exact name its key formatted to.
			return static token => Enum.Parse(typeof(TCursor), token, ignoreCase: false);
		}

		return Type.GetTypeCode(typeof(TCursor)) switch
		{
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

	private static Func<string, object> BuildNonTypeCodeParser()
	{
		if (typeof(TCursor) == typeof(Guid))
		{
			return static token => Guid.Parse(token, CultureInfo.InvariantCulture);
		}

		if (typeof(TCursor) == typeof(DateTimeOffset))
		{
			return static token => DateTimeOffset.Parse(token, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
		}

		if (typeof(TCursor) == typeof(DateOnly))
		{
			return static token => DateOnly.Parse(token, CultureInfo.InvariantCulture);
		}

		if (typeof(TCursor) == typeof(TimeOnly))
		{
			return static token => TimeOnly.TryParseExact(token, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly exact)
				? exact
				: TimeOnly.Parse(token, CultureInfo.InvariantCulture);
		}

		if (typeof(TCursor) == typeof(TimeSpan))
		{
			return static token => TimeSpan.Parse(token, CultureInfo.InvariantCulture);
		}

		throw new UnreachableException($"'{typeof(TCursor)}' is outside the allow-list of CursorKey.");
	}
}
