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
/// Provides an Oracle Database implementation of <see cref="IDataSqlBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// This implementation generates Oracle SQL compatible queries with:
/// <list type="bullet">
/// <item>Double quote identifier quoting ("TableName")</item>
/// <item>: parameter prefix (for ODP.NET / Oracle.ManagedDataAccess)</item>
/// <item>OFFSET/FETCH for pagination (Oracle 12c+)</item>
/// <item>RETURNING INTO for identity retrieval</item>
/// </list>
/// </para>
/// </remarks>
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class OracleDataSqlBuilder : DataSqlBuilderBase
{
	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public OracleDataSqlBuilder()
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation.</param>
	public OracleDataSqlBuilder(DataSqlBuilderOptions? options)
		: base(options)
	{
	}

	/// <inheritdoc />
	public override SqlDialect Dialect => SqlDialect.Oracle;

	/// <inheritdoc />
	public override string ParameterPrefix => ":";

	/// <inheritdoc />
	protected override string LimitKeyword => "FETCH FIRST";

	/// <inheritdoc />
	protected override bool LimitBeforeColumns => false;

	/// <inheritdoc />
	/// <remarks>Oracle has no bitwise exclusive-or operator, only the <c>BITXOR</c> function (12c+).</remarks>
	protected override string TranslateBitwiseXor(string left, string right) => $"BITXOR({left}, {right})";

	/// <inheritdoc />
	/// <remarks>Oracle's <c>||</c> treats NULL as the empty string, as C# does.</remarks>
	protected override string TranslateConcat(string left, string right) => $"({left} || {right})";

	/// <inheritdoc />
	protected override string TranslateModulo(string left, string right) => $"MOD({left}, {right})";

	/// <inheritdoc />
	protected override string TranslateBitwiseAnd(string left, string right) => $"BITAND({left}, {right})";

	/// <inheritdoc />
	protected override string TranslateBitwiseOr(string left, string right) => $"({left} + {right} - BITAND({left}, {right}))";

	/// <inheritdoc />
	protected override string TranslateMathFunction(string methodName, IReadOnlyList<string> arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		return methodName switch
		{
			"Ceiling" => $"CEIL({arguments[0]})",
			"Log" => $"LN({arguments[0]})",
			"Log10" => $"LOG(10, {arguments[0]})",
			_ => base.TranslateMathFunction(methodName, arguments)
		};
	}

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
	/// <remarks>Oracle's <c>TRIM</c> removes one character only; <c>LTRIM</c>/<c>RTRIM</c> take a set.</remarks>
	protected override string TranslateTrim(string operand, string characters, int count) => $"LTRIM(RTRIM({operand}, {characters}), {characters})";

	/// <inheritdoc />
	/// <remarks>
	/// <c>TO_CHAR(x, 'D')</c> depends on <c>NLS_TERRITORY</c> and must not be used for the day of week.
	/// 1970-01-04 was a Sunday, so the modulo form below is territory-independent and matches the CLR's
	/// <see cref="DayOfWeek"/>. Sub-day parts require a <c>TIMESTAMP</c>, hence the cast.
	/// </remarks>
	protected override string TranslateDatePart(SqlDatePart part, string operand) => part switch
	{
		SqlDatePart.Year => $"EXTRACT(YEAR FROM {operand})",
		SqlDatePart.Month => $"EXTRACT(MONTH FROM {operand})",
		SqlDatePart.Day => $"EXTRACT(DAY FROM {operand})",
		SqlDatePart.Hour => $"EXTRACT(HOUR FROM CAST({operand} AS TIMESTAMP))",
		SqlDatePart.Minute => $"EXTRACT(MINUTE FROM CAST({operand} AS TIMESTAMP))",
		SqlDatePart.Second => $"FLOOR(EXTRACT(SECOND FROM CAST({operand} AS TIMESTAMP)))",
		SqlDatePart.Millisecond => $"FLOOR(MOD(EXTRACT(SECOND FROM CAST({operand} AS TIMESTAMP)), 1) * 1000)",
		SqlDatePart.DayOfYear => $"TO_NUMBER(TO_CHAR({operand}, 'DDD'))",
		SqlDatePart.DayOfWeek => $"MOD(TRUNC({operand}) - DATE '1970-01-04', 7)",
		SqlDatePart.Quarter => $"TO_NUMBER(TO_CHAR({operand}, 'Q'))",
		_ => throw new NotSupportedException($"Date part '{part}' is not supported.")
	};

	/// <inheritdoc />
	protected override string TranslateDateTruncate(string operand) => $"TRUNC({operand})";

	/// <inheritdoc />
	/// <remarks>
	/// Day and finer offsets use <c>NUMTODSINTERVAL</c> rather than plain addition: <c>x + n</c> is
	/// correct for a <c>DATE</c> but silently loses sub-second precision on a <c>TIMESTAMP</c>.
	/// </remarks>
	protected override string TranslateDateAdd(SqlDateInterval interval, string operand, string amount) => interval switch
	{
		SqlDateInterval.Year => $"ADD_MONTHS({operand}, ({amount}) * 12)",
		SqlDateInterval.Month => $"ADD_MONTHS({operand}, {amount})",
		SqlDateInterval.Day => $"({operand} + NUMTODSINTERVAL({amount}, 'DAY'))",
		SqlDateInterval.Hour => $"({operand} + NUMTODSINTERVAL({amount}, 'HOUR'))",
		SqlDateInterval.Minute => $"({operand} + NUMTODSINTERVAL({amount}, 'MINUTE'))",
		SqlDateInterval.Second => $"({operand} + NUMTODSINTERVAL({amount}, 'SECOND'))",
		SqlDateInterval.Millisecond => $"({operand} + NUMTODSINTERVAL(({amount}) / 1000.0, 'SECOND'))",
		_ => throw new NotSupportedException($"Date interval '{interval}' is not supported.")
	};

	/// <inheritdoc />
	/// <remarks>ORA-01795 caps an IN list at 1000 expressions. This is a hard limit.</remarks>
	protected override int MaxInClauseValues => 1000;

	/// <inheritdoc />
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Remove any existing double quotes, then escape an inner quote so the identifier cannot end early.
		identifier = identifier.Trim('"').Replace("\"", "\"\"", StringComparison.Ordinal);
		return $"\"{identifier}\"";
	}

	/// <inheritdoc />
	protected override string ExistsFromClause => " FROM DUAL";

	/// <inheritdoc />
	protected override void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)
	{
		// Oracle 12c+ uses OFFSET/FETCH NEXT (requires ORDER BY)
		if (skip is not null || take is not null)
		{
			// OFFSET/FETCH requires an ORDER BY clause in Oracle
			if (!hasOrderBy)
			{
				sql.Append(" ORDER BY NULL");
			}

			if (skip is not null && !IsZeroPagingValue(skip))
			{
				sql.Append(CultureInfo.InvariantCulture, $" OFFSET {skip} ROWS");
			}
			else if (take is not null)
			{
				sql.Append(" OFFSET 0 ROWS");
			}

			if (take is not null)
			{
				sql.Append(CultureInfo.InvariantCulture, $" FETCH NEXT {take} ROWS ONLY");
			}
		}
	}

	/// <inheritdoc />
	public override SqlQueryResult BuildInsertWithIdentity<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TIdentity>(TData data)
	{
		ArgumentNullException.ThrowIfNull(data);

		var parameters = new List<SqlParameter>();
		var sql = new StringBuilder();

		string tableName = GetTableName<TData>();
		IReadOnlyDictionary<string, ColumnBinding> columnMappings = GetColumnBindingsForType(typeof(TData));
		PropertyInfo identityProperty = typeof(TData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
			.FirstOrDefault(IsDatabaseGeneratedIdentity)
			?? throw new InvalidOperationException("No identity property found on data.");

		string columnKey = columnMappings.TryGetValue(identityProperty.Name, out ColumnBinding? mappedColumn)
			? mappedColumn.Name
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

		string returnParamName = NextParameterName(parameters);

		sql.Append("INSERT INTO ");
		sql.Append(tableName);
		sql.Append(" (");
		sql.Append(string.Join(", ", columns));
		sql.Append(") VALUES (");
		sql.Append(string.Join(", ", values));
		sql.Append(CultureInfo.InvariantCulture, $") RETURNING {QuoteIdentifier(columnKey)} INTO {ParameterPrefix}{returnParamName}");

		parameters.Add(new SqlParameter { Name = returnParamName, Value = null });

		return new SqlQueryResult(sql.ToString(), parameters);
	}

	/// <summary>
	/// Translates string.Contains to Oracle LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringContains(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}%", parameters);
		return IsCaseInsensitive(ExtractStringComparisonArgument(methodCall))
			? $"(UPPER({column}) LIKE UPPER({paramRef}) ESCAPE '\\')"
			: $"({column} LIKE {paramRef} ESCAPE '\\')";
	}

	/// <summary>
	/// Translates string.StartsWith to Oracle LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringStartsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		string paramRef = AddPatternParameter(valueExpr, static value => $"{EscapeLikePattern(value)}%", parameters);
		return IsCaseInsensitive(ExtractStringComparisonArgument(methodCall))
			? $"(UPPER({column}) LIKE UPPER({paramRef}) ESCAPE '\\')"
			: $"({column} LIKE {paramRef} ESCAPE '\\')";
	}

	/// <summary>
	/// Translates string.EndsWith to Oracle LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringEndsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}", parameters);
		return IsCaseInsensitive(ExtractStringComparisonArgument(methodCall))
			? $"(UPPER({column}) LIKE UPPER({paramRef}) ESCAPE '\\')"
			: $"({column} LIKE {paramRef} ESCAPE '\\')";
	}

	/// <summary>
	/// Escapes special characters in a LIKE pattern for Oracle.
	/// </summary>
	private static string EscapeLikePattern(string value)
	{
		return value
			.Replace("\\", "\\\\", StringComparison.Ordinal)
			.Replace("%", "\\%", StringComparison.Ordinal)
			.Replace("_", "\\_", StringComparison.Ordinal);
	}
}
