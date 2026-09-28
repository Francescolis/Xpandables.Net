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
using System.Text;

namespace System.Data;

/// <summary>
/// Provides a SQL Server (T-SQL) implementation of <see cref="IDataSqlBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// This implementation generates T-SQL compatible queries with:
/// <list type="bullet">
/// <item>Square bracket identifier quoting ([TableName])</item>
/// <item>@ parameter prefix</item>
/// <item>OFFSET/FETCH for pagination (SQL Server 2012+)</item>
/// <item>TOP for simple limit without offset</item>
/// </list>
/// </para>
/// </remarks>
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class MsDataSqlBuilder : DataSqlBuilderBase
{
	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public MsDataSqlBuilder()
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation.</param>
	public MsDataSqlBuilder(DataSqlBuilderOptions? options)
		: base(options)
	{
	}

	/// <inheritdoc />
	public override SqlDialect Dialect => SqlDialect.SqlServer;

	/// <inheritdoc />
	public override string ParameterPrefix => "@";

	/// <inheritdoc />
	protected override string LimitKeyword => "TOP";

	/// <inheritdoc />
	protected override bool LimitBeforeColumns => true;

	/// <inheritdoc />
	protected override string TrueBooleanLiteral => "1";

	/// <inheritdoc />
	protected override string FalseBooleanLiteral => "0";

	/// <inheritdoc />
	/// <remarks>
	/// A T-SQL command accepts at most 2100 parameters; the margin leaves room for the rest of the
	/// statement's parameters.
	/// </remarks>
	protected override int MaxInClauseValues => 2000;

	/// <inheritdoc />
	/// <remarks>
	/// <para>
	/// A table-valued parameter requires a user-defined table type that already exists in the database,
	/// bound to exactly one column type — there is no polymorphic table type, and this library never
	/// creates one. There is therefore no defensible default type name: inventing one would emit SQL that
	/// fails at execution with <c>Msg 2715</c>, invisibly, until the data crosses the threshold.
	/// </para>
	/// <para>
	/// So a table-valued parameter is used only when the call site named the type through
	/// <see cref="SqlFunctions.InTable{T}"/>, or when the element type is registered in
	/// <see cref="DataSqlBuilderOptions.TableTypeNames"/>. Otherwise the set degrades to chunked
	/// <c>IN</c> lists.
	/// </para>
	/// </remarks>
	protected override string TranslateInCollection(
		string column,
		IReadOnlyList<object?> values,
		Type elementType,
		ColumnBinding? targetColumn,
		string? tableTypeName,
		bool requireProviderBinding,
		List<SqlParameter> parameters)
	{
		ArgumentNullException.ThrowIfNull(values);
		ArgumentNullException.ThrowIfNull(parameters);

		string? resolved = tableTypeName;

		if (resolved is null
			&& Options.UseCollectionParameters
			&& values.Count >= Options.CollectionParameterThreshold)
		{
			_ = Options.TableTypeNames.TryGetValue(NormalizeElementType(elementType), out resolved);
		}

		if (resolved is null)
		{
			if (requireProviderBinding)
			{
				throw new NotSupportedException(
					"A table-valued parameter requires a user-defined table type name. Pass one to " +
					$"SqlFunctions.InTable, or register one for '{NormalizeElementType(elementType)}' in " +
					"DataSqlBuilderOptions.TableTypeNames. SqlFunctions.InArray has no SQL Server equivalent.");
			}

			return base.TranslateInCollection(
				column, values, elementType, targetColumn, tableTypeName: null, requireProviderBinding: false, parameters);
		}

		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter
		{
			Name = paramName,
			Kind = SqlParameterKind.TableValued,
			TypeName = resolved,
			ElementType = elementType,
			Values = values
		});

		// SELECT * rather than a named column: the inner column name belongs to the user-defined table
		// type, and table-valued parameter columns bind by ordinal anyway.
		return $"({column} IN (SELECT * FROM {ParameterPrefix}{paramName}))";
	}

	/// <summary>
	/// Reduces an element type to the key used to look up a user-defined table type: nullable and enum
	/// wrappers resolve to the type actually stored in the table.
	/// </summary>
	private static Type NormalizeElementType(Type elementType)
	{
		Type type = Nullable.GetUnderlyingType(elementType) ?? elementType;
		return type.IsEnum ? Enum.GetUnderlyingType(type) : type;
	}

	/// <inheritdoc />
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Remove any existing brackets, then escape a closing bracket inside the name so the
		// identifier cannot end early: [a]]b] is the identifier a]b.
		identifier = identifier.Trim('[', ']').Replace("]", "]]", StringComparison.Ordinal);
		return $"[{identifier}]";
	}

	/// <inheritdoc />
	protected override void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)
	{
		// SQL Server uses OFFSET/FETCH (requires ORDER BY)
		// For TOP without offset, it's already handled in BuildSelect
		if (skip is not null)
		{
			// OFFSET/FETCH requires an ORDER BY clause
			if (!hasOrderBy)
			{
				sql.Append(" ORDER BY (SELECT NULL)");
			}

			sql.Append(CultureInfo.InvariantCulture, $" OFFSET {skip} ROWS");

			if (take is not null)
			{
				sql.Append(CultureInfo.InvariantCulture, $" FETCH NEXT {take} ROWS ONLY");
			}
		}
	}

	/// <summary>
	/// Translates string.Contains to SQL Server LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringContains(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		StringComparison? comparison = ExtractStringComparisonArgument(methodCall);
		bool caseInsensitive = IsCaseInsensitive(comparison);
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}%", parameters);

		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
			: comparison == StringComparison.Ordinal
				? $"({column} COLLATE Latin1_General_100_BIN2 LIKE {paramRef})"
				: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.StartsWith to SQL Server LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringStartsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		StringComparison? comparison = ExtractStringComparisonArgument(methodCall);
		bool caseInsensitive = IsCaseInsensitive(comparison);
		string paramRef = AddPatternParameter(valueExpr, static value => $"{EscapeLikePattern(value)}%", parameters);

		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
			: comparison == StringComparison.Ordinal
				? $"({column} COLLATE Latin1_General_100_BIN2 LIKE {paramRef})"
				: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.EndsWith to SQL Server LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringEndsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		StringComparison? comparison = ExtractStringComparisonArgument(methodCall);
		bool caseInsensitive = IsCaseInsensitive(comparison);
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}", parameters);

		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
			: comparison == StringComparison.Ordinal
				? $"({column} COLLATE Latin1_General_100_BIN2 LIKE {paramRef})"
				: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Escapes special characters in a LIKE pattern for SQL Server.
	/// </summary>
	private static string EscapeLikePattern(string value)
	{
		return value
			.Replace("[", "[[]", StringComparison.Ordinal)
			.Replace("%", "[%]", StringComparison.Ordinal)
			.Replace("_", "[_]", StringComparison.Ordinal);
	}
}
