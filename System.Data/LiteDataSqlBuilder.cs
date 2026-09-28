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
using System.Reflection;
using System.Text;

namespace System.Data;

/// <summary>
/// Provides a SQLite implementation of <see cref="IDataSqlBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// This implementation generates SQLite compatible queries with:
/// <list type="bullet">
/// <item>Double-quote identifier quoting ("TableName")</item>
/// <item>@ parameter prefix</item>
/// <item>LIMIT/OFFSET for pagination</item>
/// <item>RETURNING clause for identity retrieval (SQLite 3.35+)</item>
/// </list>
/// </para>
/// </remarks>
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class LiteDataSqlBuilder : DataSqlBuilderBase
{
	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public LiteDataSqlBuilder()
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation.</param>
	public LiteDataSqlBuilder(DataSqlBuilderOptions? options)
		: base(options)
	{
	}

	/// <inheritdoc />
	public override SqlDialect Dialect => SqlDialect.SQLite;

	/// <inheritdoc />
	public override string ParameterPrefix => "@";

	/// <inheritdoc />
	/// <remarks>SQLite's <c>||</c> yields NULL for a NULL operand; C# treats a null string as empty.</remarks>
	protected override string TranslateConcat(string left, string right) => $"(COALESCE({left}, '') || COALESCE({right}, ''))";

	/// <inheritdoc />
	protected override string TranslateMathFunction(string methodName, IReadOnlyList<string> arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		return methodName switch
		{
			"Log" => $"LN({arguments[0]})",
			_ => base.TranslateMathFunction(methodName, arguments)
		};
	}

	/// <inheritdoc />
	protected override string LimitKeyword => "LIMIT";

	/// <inheritdoc />
	protected override bool LimitBeforeColumns => false;

	/// <inheritdoc />
	protected override string TranslateStringLength(string operand) => $"LENGTH({operand})";

	/// <inheritdoc />
	protected override string TranslateSubstring(string operand, string oneBasedStart, string? length)
		=> length is null
			? $"SUBSTR({operand}, {oneBasedStart})"
			: $"SUBSTR({operand}, {oneBasedStart}, {length})";

	/// <inheritdoc />
	protected override string TranslateIndexOf(string operand, string search)
		=> $"(INSTR({operand}, {search}) - 1)";

	/// <inheritdoc />
	protected override string TranslateTrim(string operand) => $"TRIM({operand})";

	/// <inheritdoc />
	protected override string TranslateTrim(string operand, string characters, int count) => $"trim({operand}, {characters})";

	/// <inheritdoc />
	protected override string TranslateTrimStart(string operand, string characters, int count) => $"ltrim({operand}, {characters})";

	/// <inheritdoc />
	protected override string TranslateTrimEnd(string operand, string characters, int count) => $"rtrim({operand}, {characters})";

	/// <inheritdoc />
	/// <remarks>
	/// <c>strftime</c> operates on ISO-8601 text, which is exactly how this library stores dates for
	/// SQLite — <c>SqlParameterTypeMapperFactory</c> maps <see cref="DateTime"/> to
	/// <see cref="DbType.String"/> for this dialect. That mapping is load-bearing here: changing it to a
	/// numeric type would break every date translation below. <c>strftime('%w', …)</c> already matches
	/// the CLR's <see cref="DayOfWeek"/> exactly.
	/// </remarks>
	protected override string TranslateDatePart(SqlDatePart part, string operand)
	{
		string format = part switch
		{
			SqlDatePart.Year => "%Y",
			SqlDatePart.Month => "%m",
			SqlDatePart.Day => "%d",
			SqlDatePart.Hour => "%H",
			SqlDatePart.Minute => "%M",
			SqlDatePart.Second => "%S",
			SqlDatePart.DayOfYear => "%j",
			SqlDatePart.DayOfWeek => "%w",
			SqlDatePart.Millisecond => string.Empty,
			SqlDatePart.Quarter => string.Empty,
			_ => throw new NotSupportedException($"Date part '{part}' is not supported.")
		};

		return part switch
		{
			SqlDatePart.Millisecond => $"CAST(ROUND((julianday({operand}) - CAST(julianday({operand}) AS INTEGER)) * 86400000) % 1000 AS INTEGER)",
			SqlDatePart.Quarter => $"((CAST(strftime('%m', {operand}) AS INTEGER) + 2) / 3)",
			_ => $"CAST(strftime('{format}', {operand}) AS INTEGER)"
		};
	}

	/// <inheritdoc />
	/// <remarks>
	/// <c>datetime(date(x))</c>, not <c>date(x)</c>: the result keeps the <c>yyyy-MM-dd HH:mm:ss</c> shape of stored and
	/// bound <see cref="DateTime"/> values, so comparing it with a parameter compares instants, as C# does.
	/// </remarks>
	protected override string TranslateDateTruncate(string operand) => $"datetime(date({operand}))";

	/// <inheritdoc />
	/// <remarks>
	/// The modifier is built by string concatenation, so only whole units round-trip: an
	/// <c>AddDays(1.5)</c> is truncated by SQLite rather than rejected.
	/// </remarks>
	protected override string TranslateDateAdd(SqlDateInterval interval, string operand, string amount)
	{
		string unit = interval switch
		{
			SqlDateInterval.Year => "years",
			SqlDateInterval.Month => "months",
			SqlDateInterval.Day => "days",
			SqlDateInterval.Hour => "hours",
			SqlDateInterval.Minute => "minutes",
			SqlDateInterval.Second => "seconds",
			SqlDateInterval.Millisecond => "seconds",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported.")
		};

		string value = interval == SqlDateInterval.Millisecond ? $"({amount}) / 1000.0" : amount;
		return $"datetime({operand}, CAST({value} AS TEXT) || ' {unit}')";
	}

	/// <inheritdoc />
	/// <remarks>SQLITE_MAX_VARIABLE_NUMBER defaulted to 999 before SQLite 3.32.</remarks>
	protected override int MaxInClauseValues => 900;

	/// <inheritdoc />
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Escape an inner quote so the identifier cannot end early.
		identifier = identifier.Trim('"').Replace("\"", "\"\"", StringComparison.Ordinal);
		return $"\"{identifier}\"";
	}

	/// <inheritdoc />
	protected override void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)
	{
		if (take is not null)
		{
			sql.Append(CultureInfo.InvariantCulture, $" LIMIT {take}");

			if (skip is not null)
			{
				sql.Append(CultureInfo.InvariantCulture, $" OFFSET {skip}");
			}
		}
		else if (skip is not null)
		{
			// SQLite requires LIMIT before OFFSET; -1 means no limit
			sql.Append(CultureInfo.InvariantCulture, $" LIMIT -1 OFFSET {skip}");
		}
	}

	/// <inheritdoc />
	/// <exception cref="NotSupportedException">
	/// Thrown when a join uses <see cref="SqlJoinType.Right"/> or <see cref="SqlJoinType.Full"/>,
	/// which are not supported by SQLite.
	/// </exception>
	protected override void AppendJoins(
		StringBuilder sql,
		IReadOnlyList<IJoinClause> joins,
		IReadOnlyList<TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		for (int i = 0; i < joins.Count; i++)
		{
			SqlJoinType joinType = joins[i].JoinType;
			if (joinType is SqlJoinType.Right or SqlJoinType.Full)
			{
				throw new NotSupportedException(
					$"SQLite does not support '{joinType}' joins. Use INNER JOIN, LEFT JOIN, or CROSS JOIN instead.");
			}
		}

		base.AppendJoins(sql, joins, bindings, parameters);
	}

	/// <inheritdoc />
	public override SqlQueryResult BuildInsertWithIdentity<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TIdentity>(TData data)
	{
		ArgumentNullException.ThrowIfNull(data);

		var parameters = new List<SqlParameter>();
		var sql = new StringBuilder();

		string tableName = GetTableName<TData>();
		IReadOnlyDictionary<string, ColumnBinding> columnMappings = GetColumnBindingsForType(typeof(TData));

		PropertyInfo identityProperty = typeof(TData)
			.GetProperties(BindingFlags.Public | BindingFlags.Instance)
			.FirstOrDefault(IsDatabaseGeneratedIdentity)
			?? throw new InvalidOperationException("No identity property found on data.");

		string identityColumnName = columnMappings.TryGetValue(identityProperty.Name, out ColumnBinding? mapped)
			? mapped.Name
			: identityProperty.Name;

		Type type = typeof(TData);
		var columns = new List<string>();
		var values = new List<string>();

		foreach ((string? propertyName, ColumnBinding? column) in columnMappings)
		{
			PropertyInfo? property = type.GetProperty(propertyName);
			if (property == null || !property.CanRead)
			{
				continue;
			}

			if (IsDatabaseGeneratedIdentity(property))
			{
				continue;
			}

			object? value = property.GetValue(data);
			string paramName = NextParameterName(parameters);

			columns.Add(QuoteIdentifier(column.Name));
			values.Add($"{ParameterPrefix}{paramName}");
			parameters.Add(CreateSqlParameter(paramName, value, column));
		}

		sql.Append("INSERT INTO ");
		sql.Append(tableName);
		sql.Append(" (");
		sql.Append(string.Join(", ", columns));
		sql.Append(") VALUES (");
		sql.Append(string.Join(", ", values));
		sql.Append(CultureInfo.InvariantCulture, $") RETURNING {QuoteIdentifier(identityColumnName)}; ");

		return new SqlQueryResult(sql.ToString(), parameters);
	}

	/// <summary>
	/// Translates string.Contains to SQLite LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringContains(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		if (IsCaseInsensitive(ExtractStringComparisonArgument(methodCall)))
		{
			// SQLite's LIKE is case-insensitive (ASCII letters only).
			string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}%", parameters);
			return $"({column} LIKE {paramRef} ESCAPE '\\')";
		}

		// SQLite's default collation is binary, like '=': LIKE would ignore case.
		string valueRef = AddPatternParameter(valueExpr, static value => value, parameters);
		return $"(instr({column}, {valueRef}) > 0)";
	}

	/// <summary>
	/// Translates string.StartsWith to SQLite LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringStartsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		if (IsCaseInsensitive(ExtractStringComparisonArgument(methodCall)))
		{
			// SQLite's LIKE is case-insensitive (ASCII letters only).
			string paramRef = AddPatternParameter(valueExpr, static value => $"{EscapeLikePattern(value)}%", parameters);
			return $"({column} LIKE {paramRef} ESCAPE '\\')";
		}

		// SQLite's default collation is binary, like '=': LIKE would ignore case.
		string valueRef = AddPatternParameter(valueExpr, static value => value, parameters);
		return $"(substr({column}, 1, length({valueRef})) = {valueRef})";
	}

	/// <summary>
	/// Translates string.EndsWith to SQLite LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringEndsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		if (IsCaseInsensitive(ExtractStringComparisonArgument(methodCall)))
		{
			// SQLite's LIKE is case-insensitive (ASCII letters only).
			string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}", parameters);
			return $"({column} LIKE {paramRef} ESCAPE '\\')";
		}

		// SQLite's default collation is binary, like '=': LIKE would ignore case.
		string valueRef = AddPatternParameter(valueExpr, static value => value, parameters);
		return $"(length({valueRef}) = 0 OR substr({column}, -length({valueRef})) = {valueRef})";
	}

	/// <summary>
	/// Escapes special characters in a LIKE pattern for SQLite.
	/// </summary>
	private static string EscapeLikePattern(string value)
	{
		return value
			.Replace("\\", "\\\\", StringComparison.Ordinal)
			.Replace("%", "\\%", StringComparison.Ordinal)
			.Replace("_", "\\_", StringComparison.Ordinal);
	}
}
