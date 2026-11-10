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
namespace System.Data;

/// <summary>A mapped property of a data record and the column it maps to.</summary>
/// <param name="PropertyName">The property name.</param>
/// <param name="ColumnName">The column name: the <c>[Column]</c> name, else the property name.</param>
/// <param name="ClrType">The type of the column's values: the property type, or the primitive of a data value.</param>
/// <param name="SqlTypeName">The database type name from <c>[Column(TypeName = …)]</c>, if any.</param>
/// <param name="IsNullable">Whether the column can hold <c>NULL</c>.</param>
/// <param name="IsKey">Whether the column is part of the key.</param>
/// <param name="Generation">How the database generates the column's value, if it does.</param>
/// <param name="IsConcurrencyToken">Whether an update or delete by entity compares the column (<c>[Timestamp]</c>, <c>[ConcurrencyCheck]</c>).</param>
/// <param name="CanWrite">Whether a row reader can assign the property.</param>
/// <param name="ValueType">The data value (<see cref="DataValueAttribute"/>) the property holds, stored as <paramref name="ClrType"/>;
/// <see langword="null"/> for a scalar property.</param>
/// <param name="IsUnicode">Whether a string column stores Unicode text: <see langword="false"/> for a property marked <c>[Unicode(false)]</c>.</param>
public sealed record DataColumnMetadata(
	string PropertyName,
	string ColumnName,
	Type ClrType,
	string? SqlTypeName,
	bool IsNullable,
	bool IsKey,
	DataColumnGeneration Generation,
	bool IsConcurrencyToken,
	bool CanWrite,
	Type? ValueType = null,
	bool IsUnicode = true);

/// <summary>How the database generates a column's value.</summary>
public enum DataColumnGeneration
{
	/// <summary>The application writes the value.</summary>
	None,

	/// <summary>An identity value generated on insert.</summary>
	Identity,

	/// <summary>A value computed by the database on insert and update.</summary>
	Computed,

	/// <summary>A row version (<c>[Timestamp]</c>) written by the database on every change.</summary>
	RowVersion,
}

/// <summary>A public constructor of a data record that takes parameters.</summary>
/// <param name="ParameterNames">The parameter names, in order.</param>
/// <param name="ParameterColumns">For each parameter, the index in <see cref="DataRecordMetadata.Columns"/> of the
/// property named like it (ignoring case), or -1.</param>
public sealed record DataConstructorMetadata(IReadOnlyList<string> ParameterNames, IReadOnlyList<int> ParameterColumns);
