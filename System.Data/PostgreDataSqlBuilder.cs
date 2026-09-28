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
/// Provides a PostgreSQL implementation of <see cref="IDataSqlBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// This implementation generates PostgreSQL compatible queries with:
/// <list type="bullet">
/// <item>Double quote identifier quoting ("TableName")</item>
/// <item>$ parameter prefix with positional parameters ($1, $2)</item>
/// <item>LIMIT/OFFSET for pagination</item>
/// <item>ILIKE for case-insensitive pattern matching (optional)</item>
/// </list>
/// </para>
/// </remarks>
[RequiresDynamicCode("Expression compilation requires dynamic code generation.")]
public sealed class PostgreDataSqlBuilder : DataSqlBuilderBase
{
	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public PostgreDataSqlBuilder()
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation.</param>
	public PostgreDataSqlBuilder(DataSqlBuilderOptions? options)
		: base(options)
	{
	}

	/// <inheritdoc />
	public override SqlDialect Dialect => SqlDialect.PostgreSql;

	/// <inheritdoc />
	public override string ParameterPrefix => "@";

	/// <inheritdoc />
	protected override string LimitKeyword => "LIMIT";

	/// <inheritdoc />
	protected override bool LimitBeforeColumns => false;

	/// <inheritdoc />
	protected override string TrueBooleanLiteral => "TRUE";

	/// <inheritdoc />
	protected override string FalseBooleanLiteral => "FALSE";

	/// <inheritdoc />
	/// <remarks>PostgreSQL spells bitwise exclusive-or <c>#</c>; <c>^</c> is exponentiation.</remarks>
	protected override string TranslateBitwiseXor(string left, string right) => $"({left} # {right})";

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
	protected override string TranslateStringLength(string operand) => $"LENGTH({operand})";

	/// <inheritdoc />
	protected override string TranslateSubstring(string operand, string oneBasedStart, string? length)
		=> length is null
			? $"SUBSTRING({operand} FROM {oneBasedStart})"
			: $"SUBSTRING({operand} FROM {oneBasedStart} FOR {length})";

	/// <inheritdoc />
	protected override string TranslateIndexOf(string operand, string search)
		=> $"(STRPOS({operand}, {search}) - 1)";

	/// <inheritdoc />
	protected override string TranslateTrim(string operand) => $"BTRIM({operand})";

	/// <inheritdoc />
	protected override string TranslateTrim(string operand, string characters, int count) => $"BTRIM({operand}, {characters})";

	/// <inheritdoc />
	/// <remarks>
	/// The explicit integer cast is not cosmetic: PostgreSQL 14 changed <c>EXTRACT</c> to return
	/// <c>numeric</c> rather than <c>double precision</c>, and without the cast a comparison against an
	/// <c>int</c> parameter picks up a numeric coercion. <c>EXTRACT(DOW …)</c> already matches the CLR's
	/// <see cref="DayOfWeek"/> exactly, so no adjustment is needed there.
	/// </remarks>
	protected override string TranslateDatePart(SqlDatePart part, string operand)
	{
		// EXTRACT(MILLISECONDS) is seconds * 1000 plus the fraction, and EXTRACT(SECOND) keeps the fraction and rounds
		// when cast: both are truncated to C#'s Millisecond (0-999) and Second.
		if (part == SqlDatePart.Millisecond)
		{
			return $"(CAST(FLOOR(EXTRACT(MILLISECONDS FROM {operand})) AS integer) % 1000)";
		}

		if (part == SqlDatePart.Second)
		{
			return $"CAST(FLOOR(EXTRACT(SECOND FROM {operand})) AS integer)";
		}

		string field = part switch
		{
			SqlDatePart.DayOfYear => "DOY",
			SqlDatePart.DayOfWeek => "DOW",
			SqlDatePart.Millisecond => "MILLISECONDS",
			_ => part.ToString().ToUpperInvariant()
		};

		return $"CAST(EXTRACT({field} FROM {operand}) AS integer)";
	}

	/// <inheritdoc />
	protected override string TranslateDateTruncate(string operand) => $"DATE_TRUNC('day', {operand})";

	/// <inheritdoc />
	/// <remarks>
	/// <c>make_interval</c> is preferred over <c>n * INTERVAL '1 day'</c> because the multiplication
	/// overload is ambiguous for an untyped parameter.
	/// </remarks>
	protected override string TranslateDateAdd(SqlDateInterval interval, string operand, string amount)
	{
		string field = interval switch
		{
			SqlDateInterval.Year => "years",
			SqlDateInterval.Month => "months",
			SqlDateInterval.Day => "days",
			SqlDateInterval.Hour => "hours",
			SqlDateInterval.Minute => "mins",
			SqlDateInterval.Second => "secs",
			SqlDateInterval.Millisecond => "secs",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported.")
		};

		// make_interval has no milliseconds parameter; scale into fractional seconds instead.
		string value = interval == SqlDateInterval.Millisecond ? $"({amount}) / 1000.0" : amount;
		return $"({operand} + make_interval({field} => {value}))";
	}

	/// <inheritdoc />
	/// <remarks>PostgreSQL's extended-query protocol carries the parameter count in an Int16 (65535).</remarks>
	protected override int MaxInClauseValues => 10000;

	/// <inheritdoc />
	/// <remarks>
	/// <para>
	/// PostgreSQL is the only dialect where the automatic threshold works with no schema changes: an
	/// array is a wire-level construct rather than a database object, so <c>= ANY(@p)</c> needs no DDL.
	/// A <see cref="SqlFunctions.InTable{T}"/> call is honoured the same way — the table type name is
	/// meaningless here, but binding an array achieves the same result, so it is not an error.
	/// </para>
	/// <para>
	/// A <c>NULL</c> element behaves per SQL: <c>x = ANY(ARRAY[1, NULL])</c> yields <c>NULL</c> rather
	/// than false for a non-matching <c>x</c>. That matches the inline <c>IN</c> list it replaces.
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

		bool useArray = requireProviderBinding
			|| (Options.UseCollectionParameters && values.Count >= Options.CollectionParameterThreshold);

		if (!useArray)
		{
			return base.TranslateInCollection(
				column, values, elementType, targetColumn, tableTypeName: null, requireProviderBinding: false, parameters);
		}

		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter
		{
			Name = paramName,
			Kind = SqlParameterKind.Array,
			ElementType = elementType,
			Values = values
		});

		return $"({column} = ANY({ParameterPrefix}{paramName}))";
	}

	/// <inheritdoc />
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Remove any existing quotes, then escape an inner quote so the identifier cannot end early.
		identifier = identifier.Trim('"').Replace("\"", "\"\"", StringComparison.Ordinal);
		return $"\"{identifier}\"";
	}

	/// <inheritdoc />
	protected override void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)
	{
		// PostgreSQL uses LIMIT/OFFSET
		if (take is not null)
		{
			sql.Append(CultureInfo.InvariantCulture, $" LIMIT {take}");
		}

		if (skip is not null && !IsZeroPagingValue(skip))
		{
			sql.Append(CultureInfo.InvariantCulture, $" OFFSET {skip}");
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
	/// Translates string.Contains to PostgreSQL LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringContains(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}%", parameters);
		string op = caseInsensitive ? "ILIKE" : "LIKE";
		return $"({column} {op} {paramRef})";
	}

	/// <summary>
	/// Translates string.StartsWith to PostgreSQL LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringStartsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramRef = AddPatternParameter(valueExpr, static value => $"{EscapeLikePattern(value)}%", parameters);
		string op = caseInsensitive ? "ILIKE" : "LIKE";
		return $"({column} {op} {paramRef})";
	}

	/// <summary>
	/// Translates string.EndsWith to PostgreSQL LIKE with escape handling.
	/// </summary>
	protected override string TranslateStringEndsWith(
		Linq.Expressions.MethodCallExpression methodCall,
		IReadOnlyDictionary<Linq.Expressions.ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Linq.Expressions.Expression? columnExpr, Linq.Expressions.Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{EscapeLikePattern(value)}", parameters);
		string op = caseInsensitive ? "ILIKE" : "LIKE";
		return $"({column} {op} {paramRef})";
	}

	/// <summary>
	/// Escapes special characters in a LIKE pattern for PostgreSQL.
	/// </summary>
	private static string EscapeLikePattern(string value)
	{
		return value
			.Replace("\\", "\\\\", StringComparison.Ordinal)
			.Replace("%", "\\%", StringComparison.Ordinal)
			.Replace("_", "\\_", StringComparison.Ordinal);
	}
}
