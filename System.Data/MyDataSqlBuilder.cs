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
/// Provides a MySQL implementation of <see cref="IDataSqlBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// This implementation generates MySQL compatible queries with:
/// <list type="bullet">
/// <item>Backtick identifier quoting (`TableName`)</item>
/// <item>@ parameter prefix (for MySqlConnector)</item>
/// <item>LIMIT/OFFSET for pagination</item>
/// </list>
/// </para>
/// </remarks>
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class MyDataSqlBuilder : DataSqlBuilderBase
{
	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public MyDataSqlBuilder()
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation.</param>
	public MyDataSqlBuilder(DataSqlBuilderOptions? options)
		: base(options)
	{
	}

	/// <inheritdoc />
	public override SqlDialect Dialect => SqlDialect.MySql;

	/// <inheritdoc />
	public override string ParameterPrefix => "@";

	/// <inheritdoc />
	/// <remarks>MySQL's <c>CONCAT</c> yields NULL for a NULL argument; <c>CONCAT_WS</c> skips it, as C# does.</remarks>
	protected override string TranslateConcat(string left, string right) => $"CONCAT_WS('', {left}, {right})";

	/// <inheritdoc />
	protected override string LimitKeyword => "LIMIT";

	/// <inheritdoc />
	protected override bool LimitBeforeColumns => false;

	/// <inheritdoc />
	protected override string TranslateStringLength(string operand) => $"CHAR_LENGTH({operand})";

	/// <inheritdoc />
	protected override string TranslateIndexOf(string operand, string search)
		=> $"(LOCATE({search}, {operand}) - 1)";

	/// <inheritdoc />
	protected override string TranslateTrim(string operand) => $"TRIM({operand})";

	/// <inheritdoc />
	/// <remarks>MySQL's <c>TRIM</c> removes a string, not a set of characters: only a single character is exact.</remarks>
	protected override string TranslateTrim(string operand, string characters, int count) =>
		$"TRIM(BOTH {SingleTrimCharacter(characters, count)} FROM {operand})";

	/// <inheritdoc />
	protected override string TranslateTrimStart(string operand, string characters, int count) =>
		$"TRIM(LEADING {SingleTrimCharacter(characters, count)} FROM {operand})";

	/// <inheritdoc />
	protected override string TranslateTrimEnd(string operand, string characters, int count) =>
		$"TRIM(TRAILING {SingleTrimCharacter(characters, count)} FROM {operand})";

	/// <inheritdoc />
	protected override string EscapeStringLiteral(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal);
	}

	private static string SingleTrimCharacter(string characters, int count) => count == 1
		? characters
		: throw new NotSupportedException("MySQL trims a single character only: trimming a set of characters has no exact translation.");

	/// <inheritdoc />
	/// <remarks>
	/// <c>DAYOFWEEK</c> is 1 = Sunday, hence the <c>- 1</c> to match the CLR's <see cref="DayOfWeek"/>.
	/// <c>WEEKDAY</c> is 0 = Monday and is the wrong function here.
	/// </remarks>
	protected override string TranslateDatePart(SqlDatePart part, string operand) => part switch
	{
		SqlDatePart.Year => $"YEAR({operand})",
		SqlDatePart.Month => $"MONTH({operand})",
		SqlDatePart.Day => $"DAYOFMONTH({operand})",
		SqlDatePart.Hour => $"HOUR({operand})",
		SqlDatePart.Minute => $"MINUTE({operand})",
		SqlDatePart.Second => $"SECOND({operand})",
		SqlDatePart.Millisecond => $"(MICROSECOND({operand}) DIV 1000)",
		SqlDatePart.DayOfYear => $"DAYOFYEAR({operand})",
		SqlDatePart.DayOfWeek => $"(DAYOFWEEK({operand}) - 1)",
		SqlDatePart.Quarter => $"QUARTER({operand})",
		_ => throw new NotSupportedException($"Date part '{part}' is not supported.")
	};

	/// <inheritdoc />
	protected override string TranslateDateTruncate(string operand) => $"DATE({operand})";

	/// <inheritdoc />
	protected override string TranslateDateAdd(SqlDateInterval interval, string operand, string amount)
	{
		string unit = interval switch
		{
			SqlDateInterval.Year => "YEAR",
			SqlDateInterval.Month => "MONTH",
			SqlDateInterval.Day => "DAY",
			SqlDateInterval.Hour => "HOUR",
			SqlDateInterval.Minute => "MINUTE",
			SqlDateInterval.Second => "SECOND",
			SqlDateInterval.Millisecond => "MICROSECOND",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported.")
		};

		string value = interval == SqlDateInterval.Millisecond ? $"({amount}) * 1000" : amount;
		return $"DATE_ADD({operand}, INTERVAL {value} {unit})";
	}

	/// <inheritdoc />
	/// <remarks>MySQL has no IN-list limit of its own; <c>max_allowed_packet</c> governs.</remarks>
	protected override int MaxInClauseValues => 10000;

	/// <inheritdoc />
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Remove any existing backticks, then escape an inner backtick so the identifier cannot end early.
		identifier = identifier.Trim('`').Replace("`", "``", StringComparison.Ordinal);
		return $"`{identifier}`";
	}

	/// <inheritdoc />
	protected override void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)
	{
		// MySQL uses LIMIT/OFFSET
		// Note: MySQL requires LIMIT when using OFFSET
		if (take is not null || skip is not null)
		{
			if (take is not null)
			{
				sql.Append(CultureInfo.InvariantCulture, $" LIMIT {take}");
			}
			else if (skip is not null)
			{
				// MySQL requires LIMIT when using OFFSET, use a very large number
				sql.Append(" LIMIT 18446744073709551615");
			}

			if (skip is not null && !IsZeroPagingValue(skip))
			{
				sql.Append(CultureInfo.InvariantCulture, $" OFFSET {skip}");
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
	/// Translates string.Contains to MySQL LIKE with escape handling.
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
				? $"({column} COLLATE utf8mb4_bin LIKE {paramRef})"
				: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.StartsWith to MySQL LIKE with escape handling.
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
				? $"({column} COLLATE utf8mb4_bin LIKE {paramRef})"
				: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.EndsWith to MySQL LIKE with escape handling.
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
				? $"({column} COLLATE utf8mb4_bin LIKE {paramRef})"
				: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Escapes special characters in a LIKE pattern for MySQL.
	/// </summary>
	private static string EscapeLikePattern(string value)
	{
		return value
			.Replace("\\", "\\\\", StringComparison.Ordinal)
			.Replace("%", "\\%", StringComparison.Ordinal)
			.Replace("_", "\\_", StringComparison.Ordinal);
	}
}
