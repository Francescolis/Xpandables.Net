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
	public static T Read<T>(DbDataReader reader, int ordinal)
	{
		ArgumentNullException.ThrowIfNull(reader);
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
		object value = reader.GetValue(ordinal);
		if (value == DBNull.Value && typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null)
		{
			throw new InvalidCastException(
				$"Column '{reader.GetName(ordinal)}' is NULL, but constructor parameter '{parameterName}' " +
				$"of type '{typeof(T)}' cannot hold null. Declare the parameter nullable.");
		}

		return DataScalarConverter.Convert<T>(value);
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
}
