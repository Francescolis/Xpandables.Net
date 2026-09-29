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

/// <summary>A column a write statement returns: its quoted name and the CLR type of its values.</summary>
/// <param name="Name">The quoted column name.</param>
/// <param name="ClrType">The CLR type of the column's values (a data value's primitive), for an output parameter.</param>
public readonly record struct SqlReturnedColumn(string Name, Type ClrType);

/// <summary>
/// The parts of a single-row INSERT that returns the columns the database generates, for
/// <see cref="SqlDialectDefinition.WriteInsertReturning"/>. The table, column list and value list are already SQL text (the
/// value list's parameters are declared); the key condition is written only by a dialect that needs it.
/// </summary>
public sealed class SqlInsertReturning
{
	/// <summary>Initializes the parts of the INSERT.</summary>
	/// <param name="table">The quoted table name.</param>
	/// <param name="columns">The parenthesized column list.</param>
	/// <param name="values">The parenthesized value list.</param>
	/// <param name="returned">The generated columns to return, in order.</param>
	/// <param name="identityColumn">The quoted identity column, or <see langword="null"/> when the record has none.</param>
	/// <param name="keyCondition">The row's key matched with its values (<c>k = @p3 AND …</c>).</param>
	/// <exception cref="ArgumentNullException">A text argument or <paramref name="returned"/> is <see langword="null"/>.</exception>
	public SqlInsertReturning(
		string table,
		string columns,
		string values,
		IReadOnlyList<SqlReturnedColumn> returned,
		string? identityColumn,
		SqlFragment keyCondition)
	{
		ArgumentNullException.ThrowIfNull(table);
		ArgumentNullException.ThrowIfNull(columns);
		ArgumentNullException.ThrowIfNull(values);
		ArgumentNullException.ThrowIfNull(returned);
		Table = table;
		Columns = columns;
		Values = values;
		Returned = returned;
		IdentityColumn = identityColumn;
		KeyCondition = keyCondition;
	}

	/// <summary>Gets the quoted table name.</summary>
	public string Table { get; }

	/// <summary>Gets the parenthesized column list.</summary>
	public string Columns { get; }

	/// <summary>Gets the parenthesized value list.</summary>
	public string Values { get; }

	/// <summary>Gets the generated columns to return, in order.</summary>
	public IReadOnlyList<SqlReturnedColumn> Returned { get; }

	/// <summary>Gets the quoted identity column, or <see langword="null"/> when the record has none.</summary>
	public string? IdentityColumn { get; }

	/// <summary>Gets the row's key matched with its values, for a dialect that selects the row again after inserting it.</summary>
	public SqlFragment KeyCondition { get; }
}

/// <summary>
/// The parts of an UPDATE of one entity by its key that returns the columns the database recomputes, for
/// <see cref="SqlDialectDefinition.WriteUpdateReturning"/>.
/// </summary>
public sealed class SqlUpdateReturning
{
	/// <summary>Initializes the parts of the UPDATE.</summary>
	/// <param name="table">The quoted table name.</param>
	/// <param name="setClause">The assignments, without <c>SET</c>.</param>
	/// <param name="whereClause">The row match (every key and concurrency token), without <c>WHERE</c>.</param>
	/// <param name="returned">The recomputed columns to return, in order.</param>
	/// <param name="keyCondition">The row's key matched with its values, without the concurrency tokens.</param>
	/// <exception cref="ArgumentNullException"><paramref name="table"/> or <paramref name="returned"/> is <see langword="null"/>.</exception>
	public SqlUpdateReturning(
		string table,
		SqlFragment setClause,
		SqlFragment whereClause,
		IReadOnlyList<SqlReturnedColumn> returned,
		SqlFragment keyCondition)
	{
		ArgumentNullException.ThrowIfNull(table);
		ArgumentNullException.ThrowIfNull(returned);
		Table = table;
		SetClause = setClause;
		WhereClause = whereClause;
		Returned = returned;
		KeyCondition = keyCondition;
	}

	/// <summary>Gets the quoted table name.</summary>
	public string Table { get; }

	/// <summary>Gets the assignments, without <c>SET</c>.</summary>
	public SqlFragment SetClause { get; }

	/// <summary>Gets the row match (every key and concurrency token), without <c>WHERE</c>.</summary>
	public SqlFragment WhereClause { get; }

	/// <summary>Gets the recomputed columns to return, in order.</summary>
	public IReadOnlyList<SqlReturnedColumn> Returned { get; }

	/// <summary>Gets the row's key matched with its values, without the concurrency tokens, for a dialect that selects the row again.</summary>
	public SqlFragment KeyCondition { get; }
}
