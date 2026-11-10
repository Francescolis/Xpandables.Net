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
/// The SQL Server dialect: bracketed identifiers, <c>TOP</c> and <c>OFFSET … FETCH</c> paging, table-valued parameters for
/// large sets. Derive from it to adjust SQL Server's SQL; the shared instance is <see cref="SqlDialectDefinition.SqlServer"/>.
/// </summary>
public class SqlServerDialect : SqlDialectDefinition
{
	/// <inheritdoc/>
	public override SqlDialect Dialect => SqlDialect.SqlServer;

	/// <inheritdoc/>
	public override string ParameterPrefix => "@";

	/// <inheritdoc/>
	public override string LimitKeyword => "TOP";

	/// <inheritdoc/>
	public override bool LimitBeforeColumns => true;

	/// <inheritdoc/>
	/// <remarks>
	/// SQL Server's hard ceiling is the 2100-parameter limit per command, so this stays well below it and leaves room for
	/// other parameters in the same predicate.
	/// </remarks>
	public override int MaxInClauseValues => 2000;

	/// <inheritdoc/>
	public override int MaxSavepointNameLength => 32;

	/// <inheritdoc/>
	public override string QuoteIdentifier(string identifier) => Quote(identifier, '[', ']');

	/// <inheritdoc/>
	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);

		// A limit without an offset is TOP, written before the columns, unless a derived dialect turned TOP off: it is then
		// OFFSET 0 … FETCH. OFFSET/FETCH requires an ORDER BY clause.
		if (skip is null && take is null)
		{
			return;
		}

		if (!hasOrderBy)
		{
			writer.Write(" ORDER BY (SELECT NULL)");
		}

		writer.Write(" OFFSET ");
		_ = skip is SqlFragment offset ? writer.Write(offset) : writer.Write('0');
		writer.Write(" ROWS");
		if (take is SqlFragment fetch)
		{
			writer.Write(" FETCH NEXT ").Write(fetch).Write(" ROWS ONLY");
		}
	}

	/// <inheritdoc/>
	public override bool RowLockNeedsTable => true;

	/// <inheritdoc/>
	/// <remarks>SQL Server locks with table hints: an update lock, skipping the locked rows, at row granularity.</remarks>
	public override void WriteRowLock(SqlWriter writer, SqlRowLockPosition position)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (position == SqlRowLockPosition.AfterTable)
		{
			writer.Write(" WITH (UPDLOCK, READPAST, ROWLOCK)");
		}
	}

	/// <inheritdoc/>
	/// <remarks>An ordinal comparison uses a binary collation: the column's own collation may ignore case or accents.</remarks>
	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (comparison == StringComparison.Ordinal)
		{
			writer.Write('(').Write(operand).Write(" COLLATE Latin1_General_100_BIN2 LIKE ").Write(pattern).Write(')');
			return;
		}

		base.WriteLike(writer, kind, comparison, operand, pattern, value);
	}

	/// <inheritdoc/>
	/// <remarks>SQL Server escapes a wildcard by enclosing it in brackets.</remarks>
	public override string EscapeLikePattern(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value
			.Replace("[", "[[]", StringComparison.Ordinal)
			.Replace("%", "[%]", StringComparison.Ordinal)
			.Replace("_", "[_]", StringComparison.Ordinal);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// A set bound through <see cref="SqlFunctions.InTable{T}"/>, or reaching
	/// <see cref="DataSqlBuilderOptions.CollectionParameterThreshold"/> with a table type registered in
	/// <see cref="DataSqlBuilderOptions.TableTypeNames"/>, becomes one table-valued parameter; any other set is written as
	/// <c>IN</c> lists.
	/// </remarks>
	public override void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet values, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(values);
		ArgumentNullException.ThrowIfNull(options);

		string? resolved = values.TableTypeName;
		if (resolved is null && options.UseCollectionParameters && values.Values.Count >= options.CollectionParameterThreshold)
		{
			_ = options.TableTypeNames.TryGetValue(NormalizeElementType(values.ElementType), out resolved);
		}

		if (resolved is null)
		{
			if (values.RequireProviderBinding)
			{
				throw new NotSupportedException(
					"A table-valued parameter requires a user-defined table type name. Pass one to " +
					$"SqlFunctions.InTable, or register one for '{NormalizeElementType(values.ElementType)}' in " +
					"DataSqlBuilderOptions.TableTypeNames. SqlFunctions.InArray has no SQL Server equivalent.");
			}

			writer.WriteInLists(column, values, InClauseBatchSize(options));
			return;
		}

		Action<Common.DbParameter, string> configure = options.ConfigureTableValuedParameter
			?? throw new NotSupportedException(
				$"The set bound to the table type '{resolved}' needs DataSqlBuilderOptions.{nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter)}: " +
				"Xpandables.Data does not reference the provider, so the application sets the parameter's TypeName and " +
				"SqlDbType.Structured there." +
				(values.TableTypeName is null
					? $" Set DataSqlBuilderOptions.{nameof(DataSqlBuilderOptions.UseCollectionParameters)} to false for chunked IN lists instead."
					: " SqlFunctions.InTable always binds a table-valued parameter."));

		// SELECT * rather than a named column: the inner column name belongs to the user-defined table type, and
		// table-valued parameter columns bind by ordinal anyway.
		writer.Write('(').Write(column).Write(" IN (SELECT * FROM ")
			.WriteParameter(name => new SqlParameter
			{
				Name = name,
				Kind = SqlParameterKind.TableValued,
				TypeName = resolved,
				ConfigureTableValued = configure,
				ElementType = values.ElementType,
				Values = values.Values,
			})
			.Write("))");
	}

	private static Type NormalizeElementType(Type elementType)
	{
		Type type = Nullable.GetUnderlyingType(elementType) ?? elementType;
		return type.IsEnum ? Enum.GetUnderlyingType(type) : type;
	}
}
