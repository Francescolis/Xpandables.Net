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
using System.Data.Common;

namespace System.Data;

/// <summary>
/// Reads one column value with the library's conversion rules (a <c>NULL</c> gives the default, providers' numeric and
/// text representations are converted, an enum is read from its number or its name). Generated row readers call it.
/// </summary>
public static class DataRecordValue
{
	/// <summary>Converts a database value to <typeparamref name="T"/>, as a column read converts it.</summary>
	/// <typeparam name="T">The value type.</typeparam>
	/// <param name="value">The database value.</param>
	/// <returns>The value, or the default of <typeparamref name="T"/> for <see langword="null"/> or <see cref="DBNull"/>.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted.</exception>
	public static T Convert<T>(object? value) => DataScalarConverter.Convert<T>(value);

	/// <summary>Reads the column <paramref name="ordinal"/> as <typeparamref name="T"/>.</summary>
	/// <typeparam name="T">The value type.</typeparam>
	/// <param name="reader">The reader, positioned on a row.</param>
	/// <param name="ordinal">The column ordinal.</param>
	/// <returns>The value, or the default of <typeparamref name="T"/> for <c>NULL</c>.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted.</exception>
	/// <remarks>A column whose field type is <typeparamref name="T"/> (or its underlying type) is read with the reader's
	/// typed getter, without boxing the value; any other column is read as an object and converted.</remarks>
	public static T Read<T>(DbDataReader reader, int ordinal)
	{
		ArgumentNullException.ThrowIfNull(reader);
		if (TypedColumn<T>.Read is { } read && reader.GetFieldType(ordinal) == TypedColumn<T>.FieldType)
		{
			return reader.IsDBNull(ordinal) ? default! : read(reader, ordinal);
		}

		return DataScalarConverter.Convert<T>(reader.GetValue(ordinal));
	}

	/// <summary>
	/// Reads the column <paramref name="ordinal"/> as the constructor argument <paramref name="parameterName"/>: a
	/// <c>NULL</c> for a parameter that cannot hold null is an error rather than a silent default.
	/// </summary>
	/// <typeparam name="T">The parameter type.</typeparam>
	/// <param name="reader">The reader, positioned on a row.</param>
	/// <param name="ordinal">The column ordinal.</param>
	/// <param name="parameterName">The parameter name, for the error message.</param>
	/// <returns>The value.</returns>
	/// <exception cref="InvalidCastException">The value is <c>NULL</c> and <typeparamref name="T"/> is a non-nullable value
	/// type, or the value cannot be converted.</exception>
	public static T ReadArgument<T>(DbDataReader reader, int ordinal, string parameterName)
	{
		ArgumentNullException.ThrowIfNull(reader);
		if (TypedColumn<T>.Read is { } read && reader.GetFieldType(ordinal) == TypedColumn<T>.FieldType)
		{
			if (!reader.IsDBNull(ordinal))
			{
				return read(reader, ordinal);
			}

			ThrowIfNotNullable<T>(reader, ordinal, parameterName);
			return default!;
		}

		object value = reader.GetValue(ordinal);
		if (value == DBNull.Value)
		{
			ThrowIfNotNullable<T>(reader, ordinal, parameterName);
		}

		return DataScalarConverter.Convert<T>(value);
	}

	private static void ThrowIfNotNullable<T>(DbDataReader reader, int ordinal, string parameterName)
	{
		if (typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null)
		{
			throw new InvalidCastException(
				$"Column '{reader.GetName(ordinal)}' is NULL, but constructor parameter '{parameterName}' " +
				$"of type '{typeof(T)}' cannot hold null. Declare the parameter nullable.");
		}
	}

	/// <summary>Reads the column <paramref name="ordinal"/> as <paramref name="type"/>.</summary>
	/// <param name="reader">The reader, positioned on a row.</param>
	/// <param name="ordinal">The column ordinal.</param>
	/// <param name="type">The value type.</param>
	/// <returns>The value, or <see langword="null"/> for <c>NULL</c>.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted.</exception>
	public static object? ReadObject(DbDataReader reader, int ordinal, Type type)
	{
		ArgumentNullException.ThrowIfNull(reader);
		return DataScalarConverter.Convert(reader.GetValue(ordinal), type);
	}

	/// <summary>
	/// The typed getter of <typeparamref name="T"/>, lifted for its nullable form, and the field type it reads: set for the
	/// scalars every <see cref="DbDataReader"/> reads typed (<see cref="DbDataReader.GetChar"/> is left out, SqlClient
	/// does not support it).
	/// </summary>
	private static class TypedColumn<T>
	{
		public static readonly Type FieldType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

		public static readonly Func<DbDataReader, int, T>? Read = (Func<DbDataReader, int, T>?)(
			Lift(static (reader, ordinal) => reader.GetInt32(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetInt64(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetDecimal(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetGuid(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetDateTime(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetBoolean(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetDouble(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetInt16(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetByte(ordinal))
			?? Lift(static (reader, ordinal) => reader.GetFloat(ordinal))
			?? (typeof(T) == typeof(string) ? new Func<DbDataReader, int, string>(static (reader, ordinal) => reader.GetString(ordinal)) : null));

		private static object? Lift<TValue>(Func<DbDataReader, int, TValue> read)
			where TValue : struct =>
			typeof(T) == typeof(TValue) ? read
			: typeof(T) == typeof(TValue?) ? new Func<DbDataReader, int, TValue?>((reader, ordinal) => read(reader, ordinal))
			: null;
	}
}
