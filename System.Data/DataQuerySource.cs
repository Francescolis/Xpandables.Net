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
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace System.Data;

#pragma warning disable CA1002 // Do not expose generic lists - the builder's parameter list is shared with DataSqlBuilderBase, which exposes it the same way

/// <summary>
/// The <c>FROM</c> source of a query when it is not the entity's own table: a table or view, a
/// piece of SQL such as a table-valued function, a derived subquery, or another query.
/// </summary>
/// <remarks>
/// <para>
/// Each factory states what the source <em>is</em>, so the SQL builder never has to guess from the
/// text. <see cref="Table"/> is quoted by the dialect; <see cref="Raw(FormattableString)"/> and
/// <see cref="Subquery(FormattableString)"/> keep their text as written and turn every
/// interpolated value into a parameter; <see cref="Subquery{TData, TResult}(IDataQuery{TData, TResult})"/>
/// translates the inner query with the same builder and merges its parameters.
/// </para>
/// <para>
/// Whatever the source, the columns it exposes must match the properties of the entity being
/// queried (by name, or by <see cref="ComponentModel.DataAnnotations.Schema.ColumnAttribute"/>), because
/// the outer statement selects them by name.
/// </para>
/// </remarks>
public abstract class DataQuerySource
{
	private protected DataQuerySource() { }

	/// <summary>
	/// A table or view, quoted by the dialect: <c>[dbo].[vw_ActiveProducts]</c>, <c>"vw_active"</c>, <c>`vw_active`</c>.
	/// </summary>
	/// <param name="name">The table or view name, without quotes.</param>
	/// <param name="schema">The schema, without quotes, or <see langword="null"/> for the default schema.</param>
	public static DataQuerySource Table(string name, string? schema = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		if (schema is not null)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(schema);
		}

		return new TableSource(name, schema);
	}

	/// <summary>
	/// SQL inserted as written, for what is neither a name nor a <c>SELECT</c>: a table-valued
	/// function, <c>OPENJSON</c>, a table hint, a temporary table. Every interpolated value becomes a
	/// parameter; only the literal text of the string reaches the statement.
	/// </summary>
	/// <param name="sql">The SQL, as an interpolated string: <c>$"dbo.GetOrders({customerId}, {since})"</c>.</param>
	/// <remarks>
	/// The text is the caller's responsibility and is dialect-specific by nature. A value that must
	/// vary per execution of a compiled query cannot be interpolated here — it would be fixed when
	/// the query is compiled; use <see cref="Subquery{TData, TResult}(IDataQuery{TData, TResult})"/>
	/// with argument slots instead.
	/// </remarks>
	public static DataQuerySource Raw(FormattableString sql)
	{
		ArgumentNullException.ThrowIfNull(sql);
		ArgumentException.ThrowIfNullOrWhiteSpace(sql.Format);
		return new RawSource(sql, parenthesize: false);
	}

	/// <summary>
	/// A derived table: the <c>SELECT</c> is wrapped in parentheses and aliased. Every interpolated
	/// value becomes a parameter.
	/// </summary>
	/// <param name="sql">The <c>SELECT</c>, as an interpolated string: <c>$"SELECT * FROM Products WHERE Region = {region}"</c>.</param>
	public static DataQuerySource Subquery(FormattableString sql)
	{
		ArgumentNullException.ThrowIfNull(sql);
		ArgumentException.ThrowIfNullOrWhiteSpace(sql.Format);
		return new RawSource(sql, parenthesize: true);
	}

	/// <summary>
	/// A derived table built from another query: it is translated by the same builder, with the
	/// same dialect, and its parameters — argument slots of a compiled query included — join the
	/// outer statement's.
	/// </summary>
	/// <typeparam name="TData">The inner query's entity type.</typeparam>
	/// <typeparam name="TResult">The inner query's projection; its columns are what the outer query reads.</typeparam>
	/// <param name="query">The inner query.</param>
	public static DataQuerySource Subquery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult>(
		IDataQuery<TData, TResult> query)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		return new QuerySource<TData, TResult>(query);
	}

	/// <summary>
	/// Renders the source as the operand of <c>FROM</c>, appending any parameter it needs.
	/// </summary>
	/// <param name="builder">The builder producing the statement; supplies quoting, parameter naming and subquery translation.</param>
	/// <param name="parameters">The statement's parameters, appended to in place.</param>
	protected internal abstract string Render(DataSqlBuilderBase builder, List<SqlParameter> parameters);

	private sealed class TableSource(string name, string? schema) : DataQuerySource
	{
		protected internal override string Render(DataSqlBuilderBase builder, List<SqlParameter> parameters) =>
			schema is null
				? builder.QuoteIdentifier(name)
				: $"{builder.QuoteIdentifier(schema)}.{builder.QuoteIdentifier(name)}";
	}

	private sealed class RawSource(FormattableString sql, bool parenthesize) : DataQuerySource
	{
		protected internal override string Render(DataSqlBuilderBase builder, List<SqlParameter> parameters)
		{
			object?[] arguments = sql.GetArguments();
			var references = new object[arguments.Length];
			for (int i = 0; i < arguments.Length; i++)
			{
				if (arguments[i] is int marker && DataQueryArgs.IsPagingMarker(marker))
				{
					throw new NotSupportedException(
						"A compiled-query argument slot cannot be interpolated into a raw source: its value would be " +
						"fixed when the query is compiled. Use DataQuerySource.Subquery(IDataQuery) with the slot instead.");
				}

				references[i] = builder.AddSourceParameter(arguments[i], parameters);
			}

			string text = string.Format(CultureInfo.InvariantCulture, sql.Format, references);
			return parenthesize ? $"({text})" : text;
		}
	}

	private sealed class QuerySource<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult>(IDataQuery<TData, TResult> query) : DataQuerySource
		where TData : class
	{
		protected internal override string Render(DataSqlBuilderBase builder, List<SqlParameter> parameters) =>
			$"({builder.BuildSelectInto(query, parameters)})";
	}
}
