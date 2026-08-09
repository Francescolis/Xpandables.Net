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
	/// <inheritdoc />
	public override SqlDialect Dialect => SqlDialect.MySql;

	/// <inheritdoc />
	public override string ParameterPrefix => "@";

	/// <inheritdoc />
	protected override string LimitKeyword => "LIMIT";

	/// <inheritdoc />
	protected override bool LimitBeforeColumns => false;

	/// <inheritdoc />
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Remove any existing backticks and re-wrap
		identifier = identifier.Trim('`');
		return $"`{identifier}`";
	}

	/// <inheritdoc />
	protected override void AppendPaging(StringBuilder sql, int? skip, int? take)
	{
		// MySQL uses LIMIT/OFFSET
		// Note: MySQL requires LIMIT when using OFFSET
		if (take.HasValue || skip.HasValue)
		{
			if (take.HasValue)
			{
				sql.Append(CultureInfo.InvariantCulture, $" LIMIT {take.Value}");
			}
			else if (skip.HasValue)
			{
				// MySQL requires LIMIT when using OFFSET, use a very large number
				sql.Append(" LIMIT 18446744073709551615");
			}

			if (skip.HasValue && skip.Value > 0)
			{
				sql.Append(CultureInfo.InvariantCulture, $" OFFSET {skip.Value}");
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
		object? value = ExtractConstantValue(valueExpr);
		string escapedValue = EscapeLikePattern(value?.ToString() ?? string.Empty);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter { Name = paramName, Value = $"%{escapedValue}%" });
		string paramRef = $"{ParameterPrefix}{paramName}";
		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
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
		object? value = ExtractConstantValue(valueExpr);
		string escapedValue = EscapeLikePattern(value?.ToString() ?? string.Empty);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter { Name = paramName, Value = $"{escapedValue}%" });
		string paramRef = $"{ParameterPrefix}{paramName}";
		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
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
		object? value = ExtractConstantValue(valueExpr);
		string escapedValue = EscapeLikePattern(value?.ToString() ?? string.Empty);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter { Name = paramName, Value = $"%{escapedValue}" });
		string paramRef = $"{ParameterPrefix}{paramName}";
		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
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
