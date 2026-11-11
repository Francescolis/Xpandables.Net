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

/// <summary>
/// The parts of an upsert for <see cref="SqlDialectDefinition.WriteUpsert"/>: the rows to insert, the key a row is matched
/// on, and what an update of a matched row writes. Every name is quoted; every row is a parenthesized value list whose
/// parameters are declared.
/// </summary>
public sealed class SqlUpsert
{
	/// <summary>Initializes the parts of the upsert.</summary>
	/// <param name="table">The quoted table name.</param>
	/// <param name="columns">The quoted inserted columns, in value order.</param>
	/// <param name="rows">The parenthesized value list of each row.</param>
	/// <param name="keyColumns">The quoted columns a row is matched on.</param>
	/// <param name="updateColumns">The quoted columns a matched row takes from the new row.</param>
	/// <param name="versionColumns">The quoted <c>[ConcurrencyCheck]</c> versions a matched row increments.</param>
	/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
	public SqlUpsert(
		string table,
		IReadOnlyList<string> columns,
		IReadOnlyList<string> rows,
		IReadOnlyList<string> keyColumns,
		IReadOnlyList<string> updateColumns,
		IReadOnlyList<string> versionColumns)
	{
		ArgumentNullException.ThrowIfNull(table);
		ArgumentNullException.ThrowIfNull(columns);
		ArgumentNullException.ThrowIfNull(rows);
		ArgumentNullException.ThrowIfNull(keyColumns);
		ArgumentNullException.ThrowIfNull(updateColumns);
		ArgumentNullException.ThrowIfNull(versionColumns);
		Table = table;
		Columns = columns;
		Rows = rows;
		KeyColumns = keyColumns;
		UpdateColumns = updateColumns;
		VersionColumns = versionColumns;
	}

	/// <summary>Gets the quoted table name.</summary>
	public string Table { get; }

	/// <summary>Gets the quoted inserted columns, in value order.</summary>
	public IReadOnlyList<string> Columns { get; }

	/// <summary>Gets the parenthesized value list of each row.</summary>
	public IReadOnlyList<string> Rows { get; }

	/// <summary>Gets the quoted columns a row is matched on.</summary>
	public IReadOnlyList<string> KeyColumns { get; }

	/// <summary>Gets the quoted columns a matched row takes from the new row.</summary>
	public IReadOnlyList<string> UpdateColumns { get; }

	/// <summary>Gets the quoted <c>[ConcurrencyCheck]</c> versions a matched row increments.</summary>
	public IReadOnlyList<string> VersionColumns { get; }

	/// <summary>Gets whether a matched row has something to update.</summary>
	public bool Updates => UpdateColumns.Count + VersionColumns.Count > 0;
}
