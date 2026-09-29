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

namespace System.Data;

/// <summary>
/// Converts a value read from a <see cref="Common.DbDataReader"/> to a scalar CLR type without reflection.
/// </summary>
/// <remarks>
/// <para>Scalar mapping used to call <c>ChangeTypeNullable(value, resultType, culture)</c>, a general-purpose
/// conversion engine that reaches <c>MakeGenericType</c>, <c>Activator.CreateInstance</c>,
/// <c>TypeDescriptor.GetConverter</c> and reflection-based <c>JsonSerializer</c> in order to handle collections,
/// dictionaries and dynamic objects. None of that is reachable for a scalar, and none of it survives trimming or
/// AOT compilation — yet the call sites suppressed IL2026/IL3050/IL2072 unconditionally with
/// <c>Justification = "&lt;Pending&gt;"</c>, so a published application failed at run time rather than at build
/// time.</para>
/// <para>Everything below is AOT-safe. <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/> carries no
/// trimming or dynamic-code requirement of its own: it dispatches through <see cref="IConvertible"/>, which every
/// primitive already implements. The remaining arms cover the types ADO.NET providers return in shapes
/// <see cref="IConvertible"/> does not bridge — most commonly a <see cref="Guid"/> surfacing as a string or a
/// byte array, which is what SQLite and MySQL do.</para>
/// <para>Conversion is always <see cref="CultureInfo.InvariantCulture"/>. A database value has no culture, and
/// parsing one under the server's ambient culture makes the same row read differently on a <c>de-DE</c> host.</para>
/// </remarks>
internal static class DataScalarConverter
{
	/// <summary>
	/// Converts <paramref name="value"/> to <typeparamref name="TResult"/>.
	/// </summary>
	/// <typeparam name="TResult">The scalar type to produce.</typeparam>
	/// <param name="value">The raw provider value. <see cref="DBNull"/> and <see langword="null"/> yield the default.</param>
	/// <returns>The converted value, or the default of <typeparamref name="TResult"/> for a null database value.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted to <typeparamref name="TResult"/>.</exception>
	internal static TResult Convert<TResult>(object? value)
	{
		if (value is null || value == DBNull.Value)
		{
			return default!;
		}

		// Providers usually hand back exactly the requested type; take that before doing any work.
		if (value is TResult typed)
		{
			return typed;
		}

		Type target = Nullable.GetUnderlyingType(typeof(TResult)) ?? typeof(TResult);

		return (TResult)ConvertToType(value, target);
	}

	/// <summary>
	/// Converts <paramref name="value"/> to <paramref name="targetType"/>, for call sites where the target is only
	/// known as a <see cref="Type"/> — a constructor parameter or a property being populated during materialisation.
	/// </summary>
	/// <param name="value">The raw provider value.</param>
	/// <param name="targetType">The type to convert to.</param>
	/// <returns>The converted value, or <see langword="null"/> for a null database value.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted to <paramref name="targetType"/>.</exception>
	internal static object? Convert(object? value, Type targetType)
	{
		ArgumentNullException.ThrowIfNull(targetType);

		if (value is null || value == DBNull.Value)
		{
			return null;
		}

		Type target = Nullable.GetUnderlyingType(targetType) ?? targetType;

		return target.IsInstanceOfType(value) ? value : ConvertToType(value, target);
	}

	private static object ConvertToType(object value, Type target)
	{
		// A data value (a value object over one column) is read as its primitive, then wrapped by its generated conversion.
		if (DataValues.TryGetPrimitiveType(target, out _))
		{
			return DataValues.Wrap(value, target)!;
		}

		try
		{
			return ConvertCore(value, target);
		}
		catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
		{
			throw new InvalidCastException(
				$"Cannot convert a database value of type '{value.GetType()}' to '{target}': {exception.Message}", exception);
		}
	}

	private static object ConvertCore(object value, Type target)
	{
		if (target.IsEnum)
		{
			// A provider stores an enum as its numeric column type (a decimal on Oracle, a double from some
			// drivers), but a text column round-trips as a name.
			return value is string name
				? Enum.Parse(target, name, ignoreCase: true)
				: Enum.ToObject(target, System.Convert.ChangeType(value, Enum.GetUnderlyingType(target), CultureInfo.InvariantCulture));
		}

		if (target == typeof(Guid))
		{
			return value switch
			{
				string text => Guid.Parse(text, CultureInfo.InvariantCulture),
				byte[] bytes => new Guid(bytes),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(DateTimeOffset))
		{
			return value switch
			{
				// A DateTime with DateTimeKind.Unspecified is what most providers hand back, and
				// new DateTimeOffset(dateTime) binds that to the *server's* local offset. The same row
				// would then read differently on two machines in different time zones — the same class of
				// bug as parsing a value under the ambient culture. A database column carries no zone, so
				// an unspecified kind is taken as UTC.
				DateTime { Kind: DateTimeKind.Unspecified } naive =>
					new DateTimeOffset(DateTime.SpecifyKind(naive, DateTimeKind.Utc)),
				DateTime dateTime => new DateTimeOffset(dateTime),
				// Text without an offset is UTC, as an unspecified DateTime is above.
				string text => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(TimeSpan))
		{
			return value switch
			{
				string text => TimeSpan.Parse(text, CultureInfo.InvariantCulture),
				long ticks => new TimeSpan(ticks),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(DateOnly))
		{
			return value switch
			{
				DateTime dateTime => DateOnly.FromDateTime(dateTime),
				DateTimeOffset offset => DateOnly.FromDateTime(offset.DateTime),
				string text => DateOnly.Parse(text, CultureInfo.InvariantCulture),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(TimeOnly))
		{
			return value switch
			{
				DateTime dateTime => TimeOnly.FromDateTime(dateTime),
				TimeSpan timeSpan => TimeOnly.FromTimeSpan(timeSpan),
				string text => TimeOnly.Parse(text, CultureInfo.InvariantCulture),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(byte[]))
		{
			return value is byte[] bytes ? bytes : throw Incompatible(value, target);
		}

		// Neither implements IConvertible: text is parsed, a number goes through decimal (or double for Half).
		if (target == typeof(Int128))
		{
			return value is string int128 ? Int128.Parse(int128, CultureInfo.InvariantCulture) : (Int128)System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
		}

		if (target == typeof(UInt128))
		{
			return value is string uint128 ? UInt128.Parse(uint128, CultureInfo.InvariantCulture) : (UInt128)System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
		}

		if (target == typeof(Half))
		{
			return value is string half ? Half.Parse(half, CultureInfo.InvariantCulture) : (Half)System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
		}

		// Covers every primitive plus string, decimal and DateTime, including the widening a provider
		// forces — SQLite returning Int64 for an Int32 column being the common case. The TypeCode guard
		// keeps composite targets out: Convert.ChangeType would reach them only to throw, with a message
		// that says nothing about what the caller should do instead.
		if (value is IConvertible && Type.GetTypeCode(target) != TypeCode.Object)
		{
			return System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
		}

		throw Incompatible(value, target);
	}

	private static InvalidCastException Incompatible(object value, Type target) =>
		new($"Cannot convert a database value of type '{value.GetType()}' to '{target}'. Only scalar " +
			"conversions are supported. A column that holds a serialized collection or object must be " +
			"mapped to a string property and deserialized explicitly — the previous behaviour of splitting " +
			"text on commas, or deserializing any value that merely started with '{' or '[', silently " +
			"corrupted ordinary text columns.");
}
