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
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;

using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Provides a base implementation of <see cref="IDataSqlBuilder"/> with common SQL generation logic.
/// </summary>
/// <remarks>
/// <para>
/// This base class implements expression translation for predicates, ordering, and property updates.
/// Derived classes must implement dialect-specific formatting such as identifier quoting and pagination.
/// </para>
/// <para>
/// Supported expression types:
/// <list type="bullet">
/// <item>Binary comparisons (==, !=, &lt;, &gt;, &lt;=, &gt;=)</item>
/// <item>Logical operators (&amp;&amp;, ||, !)</item>
/// <item>Member access (property access)</item>
/// <item>Constant values</item>
/// <item>String methods (Contains, StartsWith, EndsWith)</item>
/// <item>Nullable comparisons</item>
/// </list>
/// </para>
/// </remarks>
#pragma warning disable CA1062 // Validate arguments of public methods - protected methods are called from validated public methods
#pragma warning disable CA1002 // Do not expose generic lists - internal implementation detail
public abstract class DataSqlBuilderBase : IDataSqlBuilder
{
	private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, string>> _columnMappingsCache = new();
	private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, ColumnBinding>> _columnBindingsCache = new();
	private readonly ConcurrentDictionary<Type, InsertColumn[]> _insertColumnsCache = new();
	private readonly ConcurrentDictionary<Type, string> _tableNameCache = new();

	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	protected DataSqlBuilderBase()
		: this(DataSqlBuilderOptions.Default)
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation. When <see langword="null"/>, defaults are used.</param>
	protected DataSqlBuilderBase(DataSqlBuilderOptions? options)
	{
		Options = options ?? DataSqlBuilderOptions.Default;
		if (DataSqlBuilderOptions.Validate(Options) is { } error)
		{
			throw new ArgumentOutOfRangeException(nameof(options), error);
		}
	}

	/// <summary>
	/// Gets the options governing how expressions are translated to SQL.
	/// </summary>
	protected DataSqlBuilderOptions Options { get; }

	/// <inheritdoc />
	public abstract SqlDialect Dialect { get; }

	/// <inheritdoc />
	public abstract string ParameterPrefix { get; }

	/// <inheritdoc />
	public abstract string QuoteIdentifier(string identifier);

	/// <summary>
	/// Gets the SQL keyword for limiting results (e.g., "TOP" for SQL Server, "LIMIT" for PostgreSQL/MySQL).
	/// </summary>
	protected abstract string LimitKeyword { get; }

	/// <summary>
	/// Gets a value indicating whether the limit clause comes before the columns (SQL Server TOP).
	/// </summary>
	protected abstract bool LimitBeforeColumns { get; }

	/// <summary>
	/// Gets the SQL literal used for a true boolean value.
	/// </summary>
	protected virtual string TrueBooleanLiteral => "1";

	/// <summary>
	/// Gets the SQL literal used for a false boolean value.
	/// </summary>
	protected virtual string FalseBooleanLiteral => "0";

	/// <summary>
	/// Translates a bitwise exclusive-or between two integral operands.
	/// </summary>
	/// <remarks>
	/// The base implementation emits the T-SQL/MySQL/SQLite <c>^</c> operator. PostgreSQL spells it
	/// <c>#</c> and Oracle has no operator at all, only <c>BITXOR</c>.
	/// </remarks>
	/// <param name="left">The already-translated left operand.</param>
	/// <param name="right">The already-translated right operand.</param>
	protected virtual string TranslateBitwiseXor(string left, string right) => $"({left} ^ {right})";

	/// <summary>
	/// Translates string concatenation (<c>a + b</c> on strings). A <see langword="null"/> operand counts as the empty
	/// string, as in C#. The default, <c>CONCAT</c>, ignores NULL arguments on SQL Server and PostgreSQL.
	/// </summary>
	/// <param name="left">The already-translated left operand.</param>
	/// <param name="right">The already-translated right operand.</param>
	protected virtual string TranslateConcat(string left, string right) => $"CONCAT({left}, {right})";

	/// <summary>Translates the remainder operator (<c>%</c>).</summary>
	/// <param name="left">The already-translated dividend.</param>
	/// <param name="right">The already-translated divisor.</param>
	protected virtual string TranslateModulo(string left, string right) => $"({left} % {right})";

	/// <summary>Translates bitwise AND on integers (as used by <c>[Flags]</c> enums).</summary>
	/// <param name="left">The already-translated left operand.</param>
	/// <param name="right">The already-translated right operand.</param>
	protected virtual string TranslateBitwiseAnd(string left, string right) => $"({left} & {right})";

	/// <summary>Translates bitwise OR on integers (as used by <c>[Flags]</c> enums).</summary>
	/// <param name="left">The already-translated left operand.</param>
	/// <param name="right">The already-translated right operand.</param>
	protected virtual string TranslateBitwiseOr(string left, string right) => $"({left} | {right})";

	/// <summary>
	/// Translates a <see cref="Math"/> method with the same meaning as in C#: <c>Abs</c>, <c>Ceiling</c>, <c>Floor</c>,
	/// <c>Round</c>, <c>Sqrt</c>, <c>Pow</c>, <c>Exp</c>, <c>Log</c> (natural logarithm), <c>Log10</c>, <c>Sign</c>.
	/// </summary>
	/// <param name="methodName">The <see cref="Math"/> method name.</param>
	/// <param name="arguments">The already-translated arguments.</param>
	protected virtual string TranslateMathFunction(string methodName, IReadOnlyList<string> arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		string function = methodName switch
		{
			"Abs" => "ABS",
			"Ceiling" => "CEILING",
			"Floor" => "FLOOR",
			"Round" => "ROUND",
			"Sqrt" => "SQRT",
			"Pow" => "POWER",
			"Exp" => "EXP",
			"Log" => "LOG",
			"Log10" => "LOG10",
			"Sign" => "SIGN",
			_ => throw new NotSupportedException($"Math.{methodName} is not supported.")
		};

		return $"{function}({string.Join(", ", arguments)})";
	}

	// The hooks below take and return already-translated SQL fragments, so a dialect override never
	// re-enters expression translation and cannot accidentally emit a parameter twice.

	/// <summary>
	/// Translates the length of a string expression.
	/// </summary>
	/// <remarks>
	/// The T-SQL default, <c>LEN</c>, ignores trailing spaces; <c>LENGTH</c> and <c>CHAR_LENGTH</c> do
	/// not. <c>string.Length</c> is therefore not strictly identical across dialects for values with
	/// trailing whitespace. <c>DATALENGTH</c> counts bytes, so it is not the fix.
	/// </remarks>
	/// <param name="operand">The already-translated string expression.</param>
	protected virtual string TranslateStringLength(string operand) => $"LEN({operand})";

	/// <summary>
	/// Translates a substring of a string expression.
	/// </summary>
	/// <param name="operand">The already-translated string expression.</param>
	/// <param name="oneBasedStart">The start offset, already adjusted to SQL's 1-based indexing.</param>
	/// <param name="length">The length expression, or <see langword="null"/> for "to end of string".</param>
	protected virtual string TranslateSubstring(string operand, string oneBasedStart, string? length)
		=> $"SUBSTRING({operand}, {oneBasedStart}, {length ?? TranslateStringLength(operand)})";

	/// <summary>
	/// Translates the 0-based index of <paramref name="search"/> within <paramref name="operand"/>,
	/// or <c>-1</c> when absent.
	/// </summary>
	/// <remarks>
	/// The arguments are declared in logical order (haystack, then needle) precisely because the
	/// dialects disagree: <c>CHARINDEX</c> and <c>LOCATE</c> take (needle, haystack) while <c>STRPOS</c>
	/// and <c>INSTR</c> take (haystack, needle). Absorbing that flip is the point of this hook.
	/// </remarks>
	/// <param name="operand">The already-translated string being searched.</param>
	/// <param name="search">The already-translated value being searched for.</param>
	protected virtual string TranslateIndexOf(string operand, string search)
		=> $"(CHARINDEX({search}, {operand}) - 1)";

	/// <summary>
	/// Translates removal of leading and trailing whitespace.
	/// </summary>
	/// <param name="operand">The already-translated string expression.</param>
	/// <remarks>
	/// The base implementation uses <c>LTRIM(RTRIM(x))</c> rather than <c>TRIM(x)</c>, which SQL Server
	/// only gained in 2017.
	/// </remarks>
	protected virtual string TranslateTrim(string operand) => $"LTRIM(RTRIM({operand}))";

	/// <summary>
	/// Translates removal of leading whitespace.
	/// </summary>
	/// <param name="operand">The already-translated string expression.</param>
	protected virtual string TranslateTrimStart(string operand) => $"LTRIM({operand})";

	/// <summary>
	/// Translates removal of trailing whitespace.
	/// </summary>
	/// <param name="operand">The already-translated string expression.</param>
	protected virtual string TranslateTrimEnd(string operand) => $"RTRIM({operand})";

	/// <summary>
	/// Translates <see cref="string.Trim(char[])"/> with characters: removes every leading and trailing character that is
	/// one of <paramref name="characters"/>. The default is SQL Server's <c>TRIM(chars FROM x)</c>.
	/// </summary>
	/// <param name="operand">The already-translated string expression.</param>
	/// <param name="characters">The rendered parameter holding the characters, as one string.</param>
	/// <param name="count">The number of characters, for dialects that trim a single character only.</param>
	protected virtual string TranslateTrim(string operand, string characters, int count) => $"TRIM({characters} FROM {operand})";

	/// <summary>Translates <see cref="string.TrimStart(char[])"/> with characters (SQL Server 2022: <c>LTRIM(x, chars)</c>).</summary>
	/// <param name="operand">The already-translated string expression.</param>
	/// <param name="characters">The rendered parameter holding the characters, as one string.</param>
	/// <param name="count">The number of characters.</param>
	protected virtual string TranslateTrimStart(string operand, string characters, int count) => $"LTRIM({operand}, {characters})";

	/// <summary>Translates <see cref="string.TrimEnd(char[])"/> with characters (SQL Server 2022: <c>RTRIM(x, chars)</c>).</summary>
	/// <param name="operand">The already-translated string expression.</param>
	/// <param name="characters">The rendered parameter holding the characters, as one string.</param>
	/// <param name="count">The number of characters.</param>
	protected virtual string TranslateTrimEnd(string operand, string characters, int count) => $"RTRIM({operand}, {characters})";

	/// <summary>
	/// Translates extraction of an integer component from a date or time expression.
	/// </summary>
	/// <param name="part">The component to extract.</param>
	/// <param name="operand">The already-translated date expression.</param>
	/// <remarks>
	/// <see cref="SqlDatePart.DayOfWeek"/> must match the CLR's <see cref="System.DayOfWeek"/>
	/// (0 = Sunday). T-SQL's <c>DATEPART(weekday, …)</c> is 1-based and depends on the session's
	/// <c>SET DATEFIRST</c>, so the <c>@@DATEFIRST</c> arithmetic below is the only deterministic
	/// rendering — at the cost of not being SARGable.
	/// </remarks>
	protected virtual string TranslateDatePart(SqlDatePart part, string operand) => part switch
	{
		SqlDatePart.DayOfWeek => $"((DATEPART(weekday, {operand}) + @@DATEFIRST - 1) % 7)",
		SqlDatePart.DayOfYear => $"DATEPART(dayofyear, {operand})",
		SqlDatePart.Quarter => $"DATEPART(quarter, {operand})",
		_ => $"DATEPART({part.ToString().ToUpperInvariant()}, {operand})"
	};

	/// <summary>
	/// Translates truncation of a date or time expression to midnight (<see cref="DateTime.Date"/>).
	/// </summary>
	/// <param name="operand">The already-translated date expression.</param>
	protected virtual string TranslateDateTruncate(string operand) => $"CAST({operand} AS date)";

	/// <summary>
	/// Translates addition of an offset to a date or time expression.
	/// </summary>
	/// <param name="interval">The unit of the offset.</param>
	/// <param name="operand">The already-translated date expression.</param>
	/// <param name="amount">The already-translated offset amount.</param>
	protected virtual string TranslateDateAdd(SqlDateInterval interval, string operand, string amount)
		=> $"DATEADD({interval.ToString().ToUpperInvariant()}, {amount}, {operand})";

	/// <summary>
	/// Gets the maximum number of values placed in a single <c>IN</c> list before the predicate is split
	/// into OR-ed batches.
	/// </summary>
	/// <remarks>
	/// This bounds the length of one <c>IN</c> list, not the total parameter count of a command. Several
	/// batched <c>Contains</c> calls in one predicate can still exceed a provider's per-command limit.
	/// </remarks>
	protected virtual int MaxInClauseValues => 1000;

	/// <inheritdoc />
	public virtual IReadOnlyDictionary<string, string> GetColumnMappings<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>()
		where TEntity : class
	{
		return _columnMappingsCache.GetOrAdd(typeof(TEntity), _ => BuildColumnMappings<TEntity>());
	}

	private static Dictionary<string, string> BuildColumnMappings<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>()
		where TEntity : class
	{
		var mappings = new Dictionary<string, string>();
		foreach (PropertyInfo property in typeof(TEntity).GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (EntityColumns.GetColumnName(property) is { } column)
			{
				mappings[property.Name] = column;
			}
		}

		return mappings;
	}

	private static Dictionary<string, ColumnBinding> BuildColumnBindingsFromType(
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
	{
		PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
		var mappings = new Dictionary<string, ColumnBinding>();

		foreach (PropertyInfo property in properties)
		{
			if (EntityColumns.GetColumnName(property) is { } columnName)
			{
				string? typeName = property.GetCustomAttribute<ColumnAttribute>()?.TypeName;
				mappings[property.Name] = new(columnName, property.PropertyType, typeName, IsNullableProperty(property));
			}
		}

		return mappings;
	}

	// NullabilityInfoContext is not thread-safe, and this runs inside a ConcurrentDictionary.GetOrAdd
	// that can execute concurrently for different entity types on a cold cache.
	[ThreadStatic]
	private static NullabilityInfoContext? _nullabilityContext;

	/// <summary>
	/// Determines whether a mapped property can hold <c>NULL</c>.
	/// </summary>
	/// <remarks>
	/// Reference-type nullability is a compile-time construct: an entity assembly compiled with
	/// <c>&lt;Nullable&gt;disable&lt;/Nullable&gt;</c> reports <see cref="NullabilityState.Unknown"/> for every
	/// reference-typed property. Unknown is treated as nullable, which over-expands a comparison into a
	/// longer, less SARGable predicate but never returns wrong rows. <c>[Required]</c> is the explicit
	/// escape hatch.
	/// </remarks>
	private static bool IsNullableProperty(PropertyInfo property)
	{
		if (property.GetCustomAttribute<RequiredAttribute>() is not null)
		{
			return false;
		}

		if (property.PropertyType.IsValueType)
		{
			return Nullable.GetUnderlyingType(property.PropertyType) is not null;
		}

		_nullabilityContext ??= new NullabilityInfoContext();
		return _nullabilityContext.Create(property).ReadState != NullabilityState.NotNull;
	}

	/// <summary>
	/// Resolves mapped column metadata for a runtime entity type.
	/// </summary>
	/// <remarks>
	/// The value is built before it is handed to the cache rather than passing
	/// <see cref="BuildColumnBindingsFromType"/> as a factory delegate. A delegate cannot carry the
	/// parameter's <see cref="DynamicallyAccessedMembersAttribute"/> through to its invocation, so the
	/// method-group form drops the annotation and the trimmer reports IL2111. Building eagerly keeps the
	/// requirement flowing from this method's own annotated parameter.
	/// </remarks>
	protected virtual IReadOnlyDictionary<string, ColumnBinding> GetColumnBindingsForType(
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type entityType)
	{
		if (_columnBindingsCache.TryGetValue(entityType, out IReadOnlyDictionary<string, ColumnBinding>? cached))
		{
			return cached;
		}

		return _columnBindingsCache.GetOrAdd(entityType, BuildColumnBindingsFromType(entityType));
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildSelect<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		var parameters = new List<SqlParameter>();
		string sql = BuildSelectInto(query, parameters, limit: null, forExists: false, out IReadOnlyList<int>? layout);
		return new SqlQueryResult(sql, parameters) { ProjectionLayout = layout };
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildSelect<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query,
		int? limit)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		if (limit is < 0)
		{
			throw new ArgumentOutOfRangeException(nameof(limit), limit, "The row limit must be non-negative.");
		}

		var parameters = new List<SqlParameter>();
		string sql = BuildSelectInto(query, parameters, limit, forExists: false, out IReadOnlyList<int>? layout);
		return new SqlQueryResult(sql, parameters) { ProjectionLayout = layout };
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildExists<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		var parameters = new List<SqlParameter>();
		string select = BuildSelectInto(query, parameters, limit: null, forExists: true, out _);
		return new SqlQueryResult($"SELECT CASE WHEN EXISTS ({select}) THEN 1 ELSE 0 END{ExistsFromClause}", parameters);
	}

	/// <summary>
	/// Gets the clause a dialect needs after a SELECT without a table (Oracle before 23ai: <c> FROM DUAL</c>).
	/// </summary>
	protected virtual string ExistsFromClause => string.Empty;

	/// <summary>
	/// Translates a SELECT statement, appending its parameters to a list the caller owns. This is
	/// how a query becomes the derived table of another (<see cref="DataQuerySource.Subquery{TData, TResult}(IDataQuery{TData, TResult})"/>):
	/// sharing the list keeps parameter names unique across the outer and inner statements.
	/// </summary>
	/// <param name="query">The query to translate.</param>
	/// <param name="parameters">The parameter list to append to.</param>
	/// <returns>The SELECT statement text.</returns>
	protected internal string BuildSelectInto<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query,
		List<SqlParameter> parameters) where TEntity : class =>
		BuildSelectInto(query, parameters, limit: null, forExists: false, out _);

	/// <summary>
	/// The column that <see cref="BuildSelectWithTotal"/> adds last to the SELECT: the number of rows the query matches
	/// before paging.
	/// </summary>
	internal const string TotalCountColumn = "xpandables_total_count";

	/// <summary>
	/// Builds the SELECT of a paged query with the total of matching rows as its last column
	/// (<c>COUNT(*) OVER()</c>, evaluated before OFFSET/LIMIT), so the page carries its own total.
	/// </summary>
	internal SqlQueryResult BuildSelectWithTotal<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		var parameters = new List<SqlParameter>();
		string sql = BuildSelectInto(query, parameters, limit: null, forExists: false, out IReadOnlyList<int>? layout, withTotal: true);
		return new SqlQueryResult(sql, parameters) { ProjectionLayout = layout };
	}

	private string BuildSelectInto<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query,
		List<SqlParameter> parameters,
		int? limit,
		bool forExists,
		out IReadOnlyList<int>? projectionLayout,
		bool withTotal = false)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(parameters);
		var sql = new StringBuilder();

		// A row limit merges with a literal Take/Top (the smaller wins); a Take/Top read from a compiled-query argument
		// is a placeholder whose value is unknown here, so it is kept and the limit is not applied.
		int? top = query.Top;
		int? take = query.Take;
		if (limit is int rows)
		{
			if (top is null && take is null)
			{
				take = rows;
			}
			else if (top is int t && !DataQueryArgs.IsPagingMarker(t))
			{
				top = Math.Min(t, rows);
			}
			else if (take is int k && !DataQueryArgs.IsPagingMarker(k))
			{
				take = Math.Min(k, rows);
			}
		}

		string tableName = GetTableName<TEntity>();
		IReadOnlyDictionary<string, ColumnBinding> baseColumns = GetColumnBindingsForType(typeof(TEntity));
		List<TableBinding> bindings = BuildTableBindings<TEntity, TResult>(query, baseColumns);
		IReadOnlyDictionary<ParameterExpression, TableBinding> selectorParameters = BuildParameterBindings(query.Selector, bindings);
		string columns = BuildSelectColumns(query.Selector, selectorParameters, parameters, query.SelectorEvaluation);
		projectionLayout = query.SelectorEvaluation == SelectorEvaluation.Client && query.Selector.Parameters.Count > 1
			? ClientProjectionLayout(selectorParameters)
			: null;

		// SELECT
		sql.Append("SELECT ");

		if (query.IsDistinct)
		{
			sql.Append("DISTINCT ");
		}

		// Handle TOP for SQL Server
		bool limitBeforeColumns = LimitBeforeColumns && (top.HasValue || take.HasValue && !query.Skip.HasValue);
		if (limitBeforeColumns)
		{
			string rendered = RenderPagingValue(top ?? take!.Value, parameters, out bool isParameter);
			// TOP 10 is valid; TOP @p0 is not — a parameter needs the parenthesised form.
			sql.Append(CultureInfo.InvariantCulture, $"{LimitKeyword} {(isParameter ? $"({rendered})" : rendered)} ");
		}

		sql.Append(FormatColumnList(columns));
		if (withTotal)
		{
			sql.Append(CultureInfo.InvariantCulture, $", COUNT(*) OVER() AS {QuoteIdentifier(TotalCountColumn)}");
		}

		sql.Append("\nFROM ");
		AppendFromSource(sql, query.Source, tableName, bindings[0].Alias, parameters);

		AppendJoins(sql, query.Joins, bindings, parameters);

		// WHERE
		if (query.Predicate != null)
		{
			IReadOnlyDictionary<ParameterExpression, TableBinding> predicateBindings = BuildParameterBindings(query.Predicate, bindings);
			string whereClause = TranslateBooleanOperand(query.Predicate.Body, predicateBindings, parameters);
			if (whereClause != "(1 = 1)")
			{
				sql.Append("\nWHERE ");
				sql.Append(whereClause);
			}
		}

		if (query.GroupBy.Count > 0)
		{
			sql.Append("\nGROUP BY ");
			IEnumerable<string> groupClauses = query.GroupBy.SelectMany(group =>
			{
				IReadOnlyDictionary<ParameterExpression, TableBinding> groupBindings = BuildParameterBindings(group, bindings);
				return ExpandExpressionColumns(group.Body, groupBindings, parameters);
			});
			sql.Append(string.Join(", ", groupClauses));
		}

		if (query.Having != null)
		{
			sql.Append("\nHAVING ");
			IReadOnlyDictionary<ParameterExpression, TableBinding> havingBindings = BuildParameterBindings(query.Having, bindings);
			string havingClause = TranslateBooleanOperand(query.Having.Body, havingBindings, parameters);
			sql.Append(havingClause);
		}

		// ORDER BY — omitted inside EXISTS when nothing is paged: it cannot change the answer, and SQL Server rejects
		// ORDER BY in a subquery without TOP/OFFSET.
		bool paged = query.Skip.HasValue || take.HasValue || top.HasValue;
		bool hasOrderBy = query.OrderBy.Count > 0 && (!forExists || paged);
		if (hasOrderBy)
		{
			sql.Append("\nORDER BY ");
			IEnumerable<string> orderClauses = query.OrderBy.Select(o => BuildOrderClause(o, bindings, parameters));
			sql.Append(string.Join(", ", orderClauses));
		}

		// OFFSET/FETCH or LIMIT/OFFSET (depending on dialect)
		// A limit already emitted before the columns is not rendered again: a second placeholder
		// for the same slot would leave a parameter the SQL never references.
		AppendPaging(
			sql,
			query.Skip is int skip ? RenderPagingValue(skip, parameters, out _) : null,
			!limitBeforeColumns && (take ?? top) is int fetch ? RenderPagingValue(fetch, parameters, out _) : null,
			hasOrderBy);

		return sql.ToString();
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildCount<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);

		var parameters = new List<SqlParameter>();
		var sql = new StringBuilder();

		string tableName = GetTableName<TEntity>();
		IReadOnlyDictionary<string, ColumnBinding> baseColumns = GetColumnBindingsForType(typeof(TEntity));
		List<TableBinding> bindings = BuildTableBindings<TEntity, TResult>(query, baseColumns);

		bool requiresSubquery = query.GroupBy.Count > 0 || query.IsDistinct;

		if (requiresSubquery)
		{
			sql.Append("SELECT COUNT(*) FROM (");
		}

		sql.Append("SELECT ");
		if (query.IsDistinct)
		{
			// DISTINCT applies to the projected columns: counting "SELECT 1" rows would count duplicates.
			IReadOnlyDictionary<ParameterExpression, TableBinding> selectorParameters = BuildParameterBindings(query.Selector, bindings);
			sql.Append("DISTINCT ");
			sql.Append(FormatColumnList(NameDerivedColumns(BuildSelectColumns(query.Selector, selectorParameters, parameters, query.SelectorEvaluation))));
		}
		else
		{
			sql.Append(requiresSubquery ? "1 AS c0" : "COUNT(*)");
		}

		sql.Append("\nFROM ");
		AppendFromSource(sql, query.Source, tableName, bindings[0].Alias, parameters);
		AppendJoins(sql, query.Joins, bindings, parameters);

		if (query.Predicate != null)
		{
			IReadOnlyDictionary<ParameterExpression, TableBinding> predicateBindings = BuildParameterBindings(query.Predicate, bindings);
			string whereClause = TranslateBooleanOperand(query.Predicate.Body, predicateBindings, parameters);
			if (whereClause != "(1 = 1)")
			{
				sql.Append("\nWHERE ");
				sql.Append(whereClause);
			}
		}

		if (query.GroupBy.Count > 0)
		{
			sql.Append("\nGROUP BY ");
			IEnumerable<string> groupClauses = query.GroupBy.SelectMany(group =>
			{
				IReadOnlyDictionary<ParameterExpression, TableBinding> groupBindings = BuildParameterBindings(group, bindings);
				return ExpandExpressionColumns(group.Body, groupBindings, parameters);
			});
			sql.Append(string.Join(", ", groupClauses));
		}

		if (query.Having != null)
		{
			sql.Append("\nHAVING ");
			IReadOnlyDictionary<ParameterExpression, TableBinding> havingBindings = BuildParameterBindings(query.Having, bindings);
			string havingClause = TranslateBooleanOperand(query.Having.Body, havingBindings, parameters);
			sql.Append(havingClause);
		}

		// Without AS: Oracle rejects it before a table alias, and every dialect accepts its absence.
		if (requiresSubquery)
		{
			sql.Append(") CountQuery");
		}

		return new SqlQueryResult(sql.ToString(), parameters);
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildInsert<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		TEntity entity)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entity);
		return RenderInsert([entity], 0, 1, GetInsertColumns(typeof(TEntity)));
	}

	/// <inheritdoc/>
	public virtual SqlQueryResult BuildInsertWithIdentity<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TIdentity>(TData data)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(data);

		// This default emits T-SQL (OUTPUT INSERTED), which is dialect-specific despite living on the
		// dialect-agnostic base. Every shipped non-SQL-Server builder overrides it, so the behaviour is
		// correct today — but a new builder that forgot to would have silently produced T-SQL against
		// another engine. Refusing is the safe default; retrieving a generated key has no portable form.
		if (Dialect is not SqlDialect.SqlServer)
		{
			throw new NotSupportedException(
				$"{nameof(BuildInsertWithIdentity)} has no dialect-agnostic form. " +
				$"The {Dialect} builder must override it with the syntax that engine uses to return a " +
				"generated key (for example RETURNING, LAST_INSERT_ID, or an OUTPUT parameter).");
		}

		IdentityInsert insert = PrepareIdentityInsert(data);
		return new SqlQueryResult(
			$"INSERT INTO {insert.Table} {insert.Columns} OUTPUT INSERTED.{insert.IdentityColumn} VALUES {insert.Values}; ",
			insert.Parameters);
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildInsertBatch<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		IEnumerable<TEntity> entities)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entities);

		TEntity[] entityList = [.. entities];
		return entityList.Length == 0
			? SqlQueryResult.Empty
			: RenderInsert(entityList, 0, entityList.Length, GetInsertColumns(typeof(TEntity)));
	}

	/// <summary>
	/// Gets the most parameters one command may carry on this database. A batch insert run by the repository is split
	/// into commands that stay below it. The default is SQL Server's 2100.
	/// </summary>
	public virtual int MaxParametersPerCommand => 2100;

	/// <summary>
	/// Gets the most rows one multi-row <c>INSERT … VALUES</c> may carry. The default is SQL Server's 1000.
	/// </summary>
	public virtual int MaxRowsPerInsert => 1000;

	/// <summary>
	/// Splits a batch insert into statements that stay within <see cref="MaxParametersPerCommand"/> and
	/// <see cref="MaxRowsPerInsert"/>.
	/// </summary>
	internal IEnumerable<SqlQueryResult> BuildInsertBatches<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(IReadOnlyList<TEntity> entities)
		where TEntity : class
	{
		InsertColumn[] columns = GetInsertColumns(typeof(TEntity));

		// Strictly below the parameter limit: SQL Server counts the statement text as one more parameter.
		int rowsPerStatement = Math.Min(MaxRowsPerInsert, Math.Max(1, (MaxParametersPerCommand - 1) / Math.Max(1, columns.Length)));
		for (int start = 0; start < entities.Count; start += rowsPerStatement)
		{
			yield return RenderInsert(entities, start, Math.Min(rowsPerStatement, entities.Count - start), columns);
		}
	}

	/// <summary>
	/// Renders one statement inserting several rows. Oracle has no multi-row <c>VALUES</c> before 23ai and overrides
	/// it with <c>INSERT ALL</c>.
	/// </summary>
	internal virtual string RenderInsertBatch(string table, string columns, IReadOnlyList<string> rows) =>
		$"INSERT INTO {table} {columns} VALUES {string.Join(", ", rows)}";

	private SqlQueryResult RenderInsert<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(IReadOnlyList<TEntity> entities, int start, int count, InsertColumn[] columns)
		where TEntity : class
	{
		var parameters = new List<SqlParameter>(count * columns.Length);
		string[] rows = new string[count];
		for (int i = 0; i < count; i++)
		{
			rows[i] = RenderInsertValues(entities[start + i], columns, parameters);
		}

		string table = GetTableName<TEntity>();
		string columnList = RenderInsertColumns(columns);
		string sql = count == 1
			? $"INSERT INTO {table} {columnList} VALUES {rows[0]}"
			: RenderInsertBatch(table, columnList, rows);
		return new SqlQueryResult(sql, parameters);
	}

	/// <summary>A column an INSERT writes, with the property that supplies its value.</summary>
	private protected readonly record struct InsertColumn(PropertyInfo Property, ColumnBinding Column);

	/// <summary>The parts of a single-row INSERT whose generated key the statement returns.</summary>
	internal readonly record struct IdentityInsert(
		string Table,
		string Columns,
		string Values,
		string IdentityColumn,
		Type IdentityType,
		List<SqlParameter> Parameters);

	/// <summary>
	/// The columns an INSERT writes: readable and mapped, and not generated by the database — an identity, a
	/// <see cref="DatabaseGeneratedOption.Computed"/> column or a <see cref="TimestampAttribute"/> row version.
	/// </summary>
	private protected InsertColumn[] GetInsertColumns([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
	{
		if (_insertColumnsCache.TryGetValue(type, out InsertColumn[]? cached))
		{
			return cached;
		}

		var columns = new List<InsertColumn>();
		foreach ((string propertyName, ColumnBinding column) in GetColumnBindingsForType(type))
		{
			PropertyInfo? property = type.GetProperty(propertyName);
			if (property is { CanRead: true } && !IsDatabaseGeneratedIdentity(property) && !IsGeneratedOnWrite(property))
			{
				columns.Add(new InsertColumn(property, column));
			}
		}

		return _insertColumnsCache.GetOrAdd(type, [.. columns]);

		static bool IsGeneratedOnWrite(PropertyInfo property) =>
			property.IsDefined(typeof(TimestampAttribute), inherit: true)
			|| property.GetCustomAttribute<DatabaseGeneratedAttribute>()?.DatabaseGeneratedOption == DatabaseGeneratedOption.Computed;
	}

	/// <summary>Renders the parenthesized column list of an INSERT.</summary>
	private protected string RenderInsertColumns(InsertColumn[] columns) =>
		$"({string.Join(", ", columns.Select(column => QuoteIdentifier(column.Column.Name)))})";

	/// <summary>Adds one parameter per column for <paramref name="entity"/> and renders the parenthesized value list.</summary>
	private protected string RenderInsertValues(object entity, InsertColumn[] columns, List<SqlParameter> parameters)
	{
		string[] values = new string[columns.Length];
		for (int i = 0; i < columns.Length; i++)
		{
			string name = NextParameterName(parameters);
			parameters.Add(CreateSqlParameter(name, columns[i].Property.GetValue(entity), columns[i].Column));
			values[i] = $"{ParameterPrefix}{name}";
		}

		return $"({string.Join(", ", values)})";
	}

	/// <summary>Renders the INSERT of <paramref name="data"/> and names its identity column, for the dialect to add the clause that returns it.</summary>
	internal IdentityInsert PrepareIdentityInsert<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>(TData data)
		where TData : class
	{
		PropertyInfo identity = typeof(TData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
			.FirstOrDefault(IsDatabaseGeneratedIdentity)
			?? throw new InvalidOperationException(
				$"'{typeof(TData).Name}' has no property marked [DatabaseGenerated(DatabaseGeneratedOption.Identity)].");
		string identityColumn = GetColumnBindingsForType(typeof(TData)).TryGetValue(identity.Name, out ColumnBinding? mapped)
			? mapped.Name
			: identity.Name;

		InsertColumn[] columns = GetInsertColumns(typeof(TData));
		var parameters = new List<SqlParameter>();
		string values = RenderInsertValues(data, columns, parameters);
		return new IdentityInsert(
			GetTableName<TData>(),
			RenderInsertColumns(columns),
			values,
			QuoteIdentifier(identityColumn),
			identity.PropertyType,
			parameters);
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildUpdate<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		IDataQuery<TEntity, TEntity> query,
		DataUpdater<TEntity> updater)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(updater);

		if (query.Source is not null)
		{
			throw new InvalidOperationException("UPDATE operations are not supported when a custom source is specified. Use the default table name instead.");
		}

		if (updater.Updates.Count == 0)
		{
			throw new InvalidOperationException("The updater must contain at least one property update.");
		}

		var parameters = new List<SqlParameter>();
		var sql = new StringBuilder();

		string tableName = GetTableName<TEntity>();
		IReadOnlyDictionary<string, ColumnBinding> columnMappings = GetColumnBindingsForType(typeof(TEntity));
		var bindings = new List<TableBinding> { new(typeof(TEntity), "", columnMappings) };

		sql.Append("UPDATE ");
		sql.Append(tableName);
		sql.Append(" SET ");

		var setClauses = new List<string>();
		foreach (IDataPropertyUpdate<TEntity> update in updater.Updates)
		{
			string setClause = BuildSetClause(update, bindings, parameters);
			setClauses.Add(setClause);
		}
		sql.Append(string.Join(",\n    ", setClauses));

		if (query.Predicate != null)
		{
			IReadOnlyDictionary<ParameterExpression, TableBinding> predicateBindings = BuildParameterBindings(query.Predicate, bindings);
			string whereClause = TranslateBooleanOperand(query.Predicate.Body, predicateBindings, parameters);
			if (whereClause != "(1 = 1)")
			{
				sql.Append("\nWHERE ");
				sql.Append(whereClause);
			}
		}

		return new SqlQueryResult(sql.ToString(), parameters);
	}

	/// <inheritdoc />
	public virtual SqlQueryResult BuildDelete<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		IDataQuery<TEntity, TEntity> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);

		if (query.Source is not null)
		{
			throw new InvalidOperationException("DELETE operations are not supported when a custom source is specified. Use the default table name instead.");
		}

		var parameters = new List<SqlParameter>();
		var sql = new StringBuilder();

		string tableName = GetTableName<TEntity>();
		IReadOnlyDictionary<string, ColumnBinding> columnMappings = GetColumnBindingsForType(typeof(TEntity));
		var bindings = new List<TableBinding> { new(typeof(TEntity), "", columnMappings) };

		sql.Append("DELETE FROM ");
		sql.Append(tableName);

		if (query.Predicate != null)
		{
			IReadOnlyDictionary<ParameterExpression, TableBinding> predicateBindings = BuildParameterBindings(query.Predicate, bindings);
			string whereClause = TranslateBooleanOperand(query.Predicate.Body, predicateBindings, parameters);
			if (whereClause != "(1 = 1)")
			{
				sql.Append("\nWHERE ");
				sql.Append(whereClause);
			}
		}

		return new SqlQueryResult(sql.ToString(), parameters);
	}

	/// <summary>
	/// Determines whether the specified property is configured to have a database-generated identity value.
	/// </summary>
	/// <remarks>This method inspects the DatabaseGeneratedAttribute applied to the property to determine its
	/// configuration. It specifically checks if the DatabaseGeneratedOption is set to Identity, which indicates that
	/// the database will generate the value for this property.</remarks>
	/// <param name="property">The property to check for database generation configuration. This should be a valid PropertyInfo object
	/// representing a property of an entity.</param>
	/// <returns>true if the property is configured to use a database-generated identity; otherwise, false.</returns>
	[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'property' is a keyword in Visual Basic only; renaming the parameter of a public virtual method breaks named arguments.")]
	protected virtual bool IsDatabaseGeneratedIdentity(PropertyInfo property)
	{
		ArgumentNullException.ThrowIfNull(property);
		DatabaseGeneratedAttribute? attribute = property.GetCustomAttribute<DatabaseGeneratedAttribute>();
		return attribute?.DatabaseGeneratedOption == DatabaseGeneratedOption.Identity;
	}

	/// <summary>
	/// Appends the dialect's paging clause. Each operand is already rendered: a literal such as
	/// <c>"20"</c>, or a parameter reference such as <c>"@p2"</c> when the value comes from a
	/// compiled-query argument. <see langword="null"/> means the value was not set.
	/// </summary>
	/// <param name="sql">The statement being built.</param>
	/// <param name="skip">The rendered number of rows to skip, or <see langword="null"/>.</param>
	/// <param name="take">The rendered maximum number of rows, or <see langword="null"/>.</param>
	/// <param name="hasOrderBy"><see langword="true"/> when the statement has an <c>ORDER BY</c> clause, which a
	/// dialect whose paging requires one does not have to search for in the text (a subquery source may contain its
	/// own).</param>
	protected abstract void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy);

	/// <summary>
	/// Renders a paging value as a SQL operand: the literal itself, or — when the value is the
	/// marker of a compiled-query argument slot — a parameter placeholder bound at execution time.
	/// </summary>
	/// <param name="value">The <c>Skip</c>, <c>Take</c> or <c>Top</c> value.</param>
	/// <param name="parameters">The parameter list to append a placeholder to.</param>
	/// <param name="isParameter"><see langword="true"/> when a placeholder was emitted.</param>
	protected string RenderPagingValue(int value, List<SqlParameter> parameters, out bool isParameter)
	{
		ArgumentNullException.ThrowIfNull(parameters);

		if (!DataQueryArgs.TryGetPagingSlot(value, out int slot, out int multiplierSlot))
		{
			isParameter = false;
			return value.ToString(CultureInfo.InvariantCulture);
		}

		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter
		{
			Name = paramName,
			Type = typeof(int),
			ArgumentIndex = slot,
			ArgumentTransform = multiplierSlot < 0
				? null
				: arguments => DataQueryArgs.ResolvePaging(value, arguments)
		});

		isParameter = true;
		return $"{ParameterPrefix}{paramName}";
	}

	/// <summary>
	/// Returns <see langword="true"/> when a rendered paging operand is the literal zero, so that a
	/// dialect can omit an <c>OFFSET 0</c> exactly as it did for a literal value.
	/// </summary>
	protected static bool IsZeroPagingValue(string? operand) => operand == "0";

	/// <summary>
	/// Appends the FROM operand: the entity's table, or the query's <see cref="DataQuerySource"/>
	/// rendered the way its kind dictates — the source says what it is, nothing is inferred from text.
	/// </summary>
	private void AppendFromSource(StringBuilder sql, DataQuerySource? source, string tableName, string alias, List<SqlParameter> parameters)
	{
		sql.Append(source is null ? tableName : source.Render(this, parameters));
		sql.Append(' ');
		sql.Append(alias);
	}

	/// <summary>
	/// Appends a parameter for a value interpolated into a <see cref="DataQuerySource"/> and
	/// returns its reference, so the value never becomes SQL text.
	/// </summary>
	protected internal string AddSourceParameter(object? value, List<SqlParameter> parameters)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		string paramName = NextParameterName(parameters);
		parameters.Add(CreateSqlParameter(paramName, value, null));
		return $"{ParameterPrefix}{paramName}";
	}

	/// <summary>
	/// Represents a binding between a CLR type and a SQL table alias.
	/// </summary>
	protected sealed record TableBinding
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="TableBinding"/> record.
		/// </summary>
		public TableBinding(Type entityType, string alias, IReadOnlyDictionary<string, ColumnBinding> columns)
		{
			EntityType = entityType;
			Alias = alias;
			Columns = columns;
		}

		/// <summary>
		/// Gets the CLR type represented by the binding.
		/// </summary>
		public Type EntityType { get; }

		/// <summary>
		/// Gets the SQL alias for the bound table.
		/// </summary>
		public string Alias { get; }

		/// <summary>
		/// Gets the column mappings for the bound type.
		/// </summary>
		public IReadOnlyDictionary<string, ColumnBinding> Columns { get; }
	}

	/// <summary>
	/// Stores CLR and database metadata for a mapped property.
	/// </summary>
	/// <param name="Name">The database column name.</param>
	/// <param name="ClrType">The declared CLR type of the property.</param>
	/// <param name="SqlTypeName">The database type name from <see cref="ColumnAttribute.TypeName"/>, if any.</param>
	/// <param name="IsNullable">Whether the column can hold <c>NULL</c>. Consumed only by
	/// <see cref="DataSqlBuilderOptions.UseRelationalNullSemantics"/>. Defaults to <see langword="true"/>,
	/// which over-expands comparisons rather than silently dropping rows.</param>
	protected sealed record ColumnBinding(string Name, Type ClrType, string? SqlTypeName, bool IsNullable = true);

	/// <summary>
	/// Builds table bindings for the base entity and joined entities.
	/// </summary>
	protected virtual List<TableBinding> BuildTableBindings<TEntity, TResult>(
		IDataQuery<TEntity, TResult> query,
		IReadOnlyDictionary<string, ColumnBinding> baseColumns)
		where TEntity : class
	{
		var bindings = new List<TableBinding>
		{
			new(typeof(TEntity), "t0", baseColumns)
		};
		var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "t0" };

		for (int i = 0; i < query.Joins.Count; i++)
		{
			IJoinClause join = query.Joins[i];
			string alias = join.TableAlias ?? $"t{i + 1}";
			if (!aliases.Add(alias))
			{
				throw new ArgumentException(
					$"The table alias '{alias}' is used twice in the query; every joined table needs its own alias.",
					nameof(query));
			}

			IReadOnlyDictionary<string, ColumnBinding> columns = GetColumnBindingsForType(join.RightType);
			bindings.Add(new TableBinding(join.RightType, alias, columns));
		}

		return bindings;
	}

	/// <summary>
	/// Maps lambda parameters to table bindings.
	/// </summary>
	protected virtual IReadOnlyDictionary<ParameterExpression, TableBinding> BuildParameterBindings(
		LambdaExpression expression,
		IReadOnlyList<TableBinding> bindings,
		IJoinClause? join = null)
	{
		var map = new Dictionary<ParameterExpression, TableBinding>();

		if (join != null && expression.Parameters.Count == 2)
		{
			TableBinding? leftBinding = bindings.FirstOrDefault(b => b.EntityType == join.LeftType);
			TableBinding? rightBinding = bindings.FirstOrDefault(b => b.EntityType == join.RightType);

			if (leftBinding != null && rightBinding != null)
			{
				map[expression.Parameters[0]] = leftBinding;
				map[expression.Parameters[1]] = rightBinding;
				return map;
			}
		}

		if (expression.Parameters.Count > bindings.Count)
		{
			throw new InvalidOperationException("Not enough bindings available to map expression parameters.");
		}

		for (int i = 0; i < expression.Parameters.Count; i++)
		{
			ParameterExpression param = expression.Parameters[i];
			Type paramType = param.Type;

			// First parameter is always the base entity (bindings[0])
			if (i == 0)
			{
				map[param] = bindings[0];
				continue;
			}

			// A parameter in the same position as a binding of its type is that binding (join order): this is what
			// lets a self-join tell its two sides apart. Otherwise resolve by type.
			if (i < bindings.Count && bindings[i].EntityType == paramType)
			{
				map[param] = bindings[i];
				continue;
			}

			TableBinding[] candidates = [.. bindings.Where(b => b.EntityType == paramType)];

			map[param] = candidates.Length switch
			{
				1 => candidates[0],
				0 => throw new InvalidOperationException(
					$"No table binding found for parameter '{param.Name}' of type '{paramType.Name}'."),
				_ => throw new InvalidOperationException(
					$"Ambiguous table binding for parameter '{param.Name}' of type '{paramType.Name}'. " +
					$"Multiple joins reference the same entity type. Self-join GROUP BY/ORDER BY with multiple parameters is not supported.")
			};
		}

		return map;
	}

	/// <summary>
	/// Appends join clauses to the SQL statement.
	/// </summary>
	protected virtual void AppendJoins(
		StringBuilder sql,
		IReadOnlyList<IJoinClause> joins,
		IReadOnlyList<TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		for (int i = 0; i < joins.Count; i++)
		{
			IJoinClause join = joins[i];
			TableBinding binding = bindings[i + 1];
			string joinKeyword = join.JoinType switch
			{
				SqlJoinType.Inner => "INNER JOIN",
				SqlJoinType.Left => "LEFT JOIN",
				SqlJoinType.Right => "RIGHT JOIN",
				SqlJoinType.Full => "FULL OUTER JOIN",
				SqlJoinType.Cross => "CROSS JOIN",
				_ => throw new NotSupportedException($"Join type '{join.JoinType}' is not supported.")
			};

			sql.Append(' ');
			sql.Append(joinKeyword);
			sql.Append(' ');
			sql.Append(GetTableNameForType(binding.EntityType));
			sql.Append(' ');
			sql.Append(binding.Alias);

			if (join.JoinType != SqlJoinType.Cross)
			{
				if (join.OnExpression is null)
				{
					throw new InvalidOperationException("Join predicate is required for non-cross joins.");
				}

				IReadOnlyDictionary<ParameterExpression, TableBinding> onBindings = BuildJoinBindings(join, i, bindings);
				string onClause = TranslateBooleanOperand(join.OnExpression.Body, onBindings, parameters);
				sql.Append(" ON ");
				sql.Append(onClause);
			}
		}
	}

	/// <summary>
	/// Maps the two parameters of the <c>ON</c> predicate of the join at <paramref name="joinIndex"/>: the right side
	/// is that join's own table, the left side the closest table before it of the join's left type (the base table,
	/// or an earlier join). Resolving by position, not by type alone, keeps the sides of a self-join apart.
	/// </summary>
	/// <param name="join">The join.</param>
	/// <param name="joinIndex">The zero-based index of the join in the query.</param>
	/// <param name="bindings">The table bindings: the base table, then one per join.</param>
	/// <returns>The parameter bindings of the <c>ON</c> predicate.</returns>
	protected virtual IReadOnlyDictionary<ParameterExpression, TableBinding> BuildJoinBindings(
		IJoinClause join,
		int joinIndex,
		IReadOnlyList<TableBinding> bindings)
	{
		ArgumentNullException.ThrowIfNull(join);
		ArgumentNullException.ThrowIfNull(bindings);
		LambdaExpression on = join.OnExpression ?? throw new InvalidOperationException("Join predicate is required for non-cross joins.");

		if (on.Parameters.Count != 2)
		{
			return BuildParameterBindings(on, bindings, join);
		}

		// The first parameter of every ON predicate is the query's root entity: a later join of the root's type (a
		// self-join) must not capture the joins that follow it.
		TableBinding left = bindings[0].EntityType == join.LeftType
			? bindings[0]
			: throw new InvalidOperationException(
				$"The join to '{join.RightType.Name}' starts from '{join.LeftType.Name}', which is not the query's root entity.");

		return new Dictionary<ParameterExpression, TableBinding>
		{
			[on.Parameters[0]] = left,
			[on.Parameters[1]] = bindings[joinIndex + 1],
		};
	}

	/// <summary>
	/// Resolves a member expression to a qualified SQL column.
	/// </summary>
	protected virtual string ResolveMemberColumn(
		MemberExpression member,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings)
	{
		if (member.Expression is not ParameterExpression parameter)
		{
			throw new InvalidOperationException("Member expressions must target a query parameter.");
		}

		if (!bindings.TryGetValue(parameter, out TableBinding? binding))
		{
			throw new InvalidOperationException("Parameter binding could not be resolved.");
		}

		string propertyName = member.Member.Name;
		if (!binding.Columns.TryGetValue(propertyName, out ColumnBinding? column))
		{
			throw new InvalidOperationException($"Property '{propertyName}' is not mapped to a column.");
		}

		return string.IsNullOrEmpty(binding.Alias)
			? QuoteIdentifier(column.Name)
			: $"{binding.Alias}.{QuoteIdentifier(column.Name)}";
	}

	/// <summary>
	/// Builds a SELECT projection expression with an optional alias.
	/// </summary>
	protected virtual string BuildSelectColumnExpression(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		string? columnAlias)
	{
		string column = expression is MemberExpression member
			? ResolveMemberColumn(member, bindings)
			: TranslateExpression(expression, bindings, parameters);

		if (!string.IsNullOrWhiteSpace(columnAlias))
		{
			return $"{column} AS {QuoteIdentifier(columnAlias)}";
		}

		return column;
	}

	/// <inheritdoc />
	public virtual string GetTableName<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>()
		where TEntity : class =>
		GetTableNameForType(typeof(TEntity));

	/// <summary>
	/// Resolves a table name for a runtime type.
	/// </summary>
	protected virtual string GetTableNameForType(Type entityType)
	{
		return _tableNameCache.GetOrAdd(entityType, type =>
		{
			TableAttribute? tableAttr = type.GetCustomAttribute<TableAttribute>();
			if (tableAttr != null)
			{
				string schema = string.IsNullOrEmpty(tableAttr.Schema) ? string.Empty : $"{QuoteIdentifier(tableAttr.Schema)}.";
				return $"{schema}{QuoteIdentifier(tableAttr.Name)}";
			}

			return QuoteIdentifier(type.Name);
		});
	}

	/// <summary>
	/// Builds the SELECT column list from a selector expression.
	/// </summary>
	protected virtual string BuildSelectColumns(
		LambdaExpression selector,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		SelectorEvaluation evaluation)
	{
		// Client-side evaluation: select all mapped columns and let the mapper apply the projection.
		if (evaluation == SelectorEvaluation.Client)
		{
			return BuildAllColumns(bindings);
		}

		// Server-side evaluation: translate the selector to SQL column projections.
		if (selector.Body is ParameterExpression parameter && bindings.TryGetValue(parameter, out TableBinding? binding))
		{
			return string.Join(", ", binding.Columns.Values.Select(column =>
				$"{binding.Alias}.{QuoteIdentifier(column.Name)}"));
		}

		if (selector.Body is MemberExpression memberExpr && memberExpr.Expression is ParameterExpression)
		{
			return ResolveMemberColumn(memberExpr, bindings);
		}

		if (selector.Body is NewExpression newExpr)
		{
			var selectedColumns = new List<string>();
			for (int i = 0; i < newExpr.Arguments.Count; i++)
			{
				Expression arg = newExpr.Arguments[i];
				string? alias = newExpr.Members?[i].Name;
				selectedColumns.Add(BuildSelectColumnExpression(arg, bindings, parameters, alias));
			}
			if (selectedColumns.Count > 0)
			{
				return string.Join(", ", selectedColumns);
			}
		}

		if (selector.Body is MemberInitExpression memberInit)
		{
			var selectedColumns = new List<string>();

			// Include constructor argument columns (e.g., new Dto(o.Id) { Name = o.Name })
			for (int i = 0; i < memberInit.NewExpression.Arguments.Count; i++)
			{
				Expression arg = memberInit.NewExpression.Arguments[i];
				string? alias = memberInit.NewExpression.Members?[i].Name
					?? memberInit.NewExpression.Constructor?.GetParameters()[i].Name;
				selectedColumns.Add(BuildSelectColumnExpression(arg, bindings, parameters, alias));
			}

			foreach (MemberAssignment bindingInfo in memberInit.Bindings.OfType<MemberAssignment>())
			{
				if (bindingInfo.Expression is ParameterExpression param && bindings.TryGetValue(param, out TableBinding? tb))
				{
					// Expand all columns for this entity parameter
					foreach (ColumnBinding col in tb.Columns.Values)
					{
						selectedColumns.Add($"{tb.Alias}.{QuoteIdentifier(col.Name)}");
					}
				}
				else
				{
					selectedColumns.Add(BuildSelectColumnExpression(bindingInfo.Expression, bindings, parameters, bindingInfo.Member.Name));
				}
			}
			if (selectedColumns.Count > 0)
			{
				return string.Join(", ", selectedColumns);
			}
		}

		string expressionColumn = TranslateExpression(selector.Body, bindings, parameters);
		return expressionColumn;
	}

	/// <summary>
	/// Builds a SELECT column list containing all mapped columns from all table bindings.
	/// Used for client-side selector evaluation.
	/// </summary>
	/// <summary>
	/// The start ordinal of each binding's columns in <see cref="BuildAllColumns"/>, which lists them binding by binding
	/// in selector-parameter order.
	/// </summary>
	private static int[] ClientProjectionLayout(IReadOnlyDictionary<ParameterExpression, TableBinding> bindings)
	{
		int[] starts = new int[bindings.Count];
		int next = 0;
		int index = 0;
		foreach (TableBinding binding in bindings.Values)
		{
			starts[index++] = next;
			next += binding.Columns.Count;
		}

		return starts;
	}

	private string BuildAllColumns(IReadOnlyDictionary<ParameterExpression, TableBinding> bindings)
	{
		var columns = new List<string>();
		foreach (TableBinding binding in bindings.Values)
		{
			foreach (ColumnBinding column in binding.Columns.Values)
			{
				columns.Add($"{binding.Alias}.{QuoteIdentifier(column.Name)}");
			}
		}
		return string.Join(", ", columns);
	}

	/// <summary>
	/// Names every column of a derived table <c>c0</c>, <c>c1</c>… SQL Server requires a derived table's columns to be
	/// named and unique; an expression, or the same column read from two joined tables, is neither.
	/// </summary>
	private static string NameDerivedColumns(string columns)
	{
		var named = new List<string>();
		int depth = 0;
		int start = 0;
		char quote = '\0';
		for (int i = 0; i <= columns.Length; i++)
		{
			char c = i < columns.Length ? columns[i] : ',';
			if (quote != '\0')
			{
				quote = c == quote ? '\0' : quote;
				continue;
			}

			switch (c)
			{
				case '\'' or '"' or '`':
					quote = c;
					break;
				case '[':
					quote = ']';
					break;
				case '(':
					depth++;
					break;
				case ')':
					depth--;
					break;
				case ',' when depth == 0:
					string column = _existingAlias.Replace(columns[start..i].Trim(), string.Empty);
					named.Add($"{column} AS c{named.Count}");
					start = i + 1;
					break;
			}
		}

		return string.Join(", ", named);
	}

	private static readonly System.Text.RegularExpressions.Regex _existingAlias = new(
		@"\s+AS\s+(\[[^\]]*\]|""[^""]*""|`[^`]*`|\w+)$",
		System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

	private static string FormatColumnList(string columns)
		=> columns.Contains(", ", StringComparison.Ordinal)
			? columns.Replace(", ", ",\n    ", StringComparison.Ordinal)
			: columns;

	/// <summary>
	/// Expands an expression into one or more SQL column references.
	/// A <see cref="NewExpression"/> (e.g. anonymous type) is flattened to its individual arguments;
	/// all other expressions are translated as a single column.
	/// </summary>
	private IEnumerable<string> ExpandExpressionColumns(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		if (expression is NewExpression newExpr)
		{
			foreach (Expression arg in newExpr.Arguments)
			{
				yield return TranslateExpression(arg, bindings, parameters);
			}
		}
		else if (expression is MemberExpression { Expression: ParameterExpression } member)
		{
			yield return ResolveMemberColumn(member, bindings);
		}
		else
		{
			yield return TranslateExpression(expression, bindings, parameters);
		}
	}

	/// <summary>
	/// Builds an ORDER BY clause from an ordering clause.
	/// </summary>
	protected virtual string BuildOrderClause(
		OrderClause orderSpec,
		IReadOnlyList<TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindingMap = BuildParameterBindings(orderSpec.KeySelector, bindings);
		Expression orderExpression = orderSpec.KeySelector.Body;
		string direction = orderSpec.Descending ? "DESC" : "ASC";

		IEnumerable<string> columns = ExpandExpressionColumns(orderExpression, bindingMap, parameters);
		return string.Join(", ", columns.Select(c => $"{c} {direction}"));
	}

	/// <summary>
	/// Builds a SET clause from a property update.
	/// </summary>
	protected virtual string BuildSetClause<TEntity>(
		IDataPropertyUpdate<TEntity> update,
		IReadOnlyList<TableBinding> bindings,
		List<SqlParameter> parameters)
		where TEntity : class
	{
		// Get the property name from the property expression
		if (update.PropertyExpression.Body is not MemberExpression memberExpr)
		{
			throw new NotSupportedException($"Unsupported property expression: {update.PropertyExpression}");
		}

		IReadOnlyDictionary<ParameterExpression, TableBinding> propBindings = BuildParameterBindings(update.PropertyExpression, bindings);
		string quotedColumn = ResolveMemberColumn(memberExpr, propBindings);
		ColumnBinding targetColumn = propBindings.First(pair => pair.Key == update.PropertyExpression.Parameters[0]).Value.Columns[memberExpr.Member.Name];

		if (update.IsConstant)
		{
			// Constant value - extract and parameterize
			object? value = ExtractConstantValue(update.ValueExpression);
			string paramName = NextParameterName(parameters);
			parameters.Add(CreateSqlParameter(paramName, value, targetColumn));
			return $"{quotedColumn} = {ParameterPrefix}{paramName}";
		}
		else
		{
			// Computed value - translate the expression
			Expression valueExpr = update.ValueExpression;
			if (valueExpr is LambdaExpression lambda)
			{
				IReadOnlyDictionary<ParameterExpression, TableBinding> valueBindings = BuildParameterBindings(lambda, bindings);
				string translatedValue = TranslateExpression(lambda.Body, valueBindings, parameters);
				return $"{quotedColumn} = {translatedValue}";
			}

			// Non-lambda expressions (e.g. constant expression wrapped directly)
			string translatedExpr = TranslateExpression(valueExpr, propBindings, parameters);
			return $"{quotedColumn} = {translatedExpr}";
		}
	}

	/// <summary>
	/// Translates a LINQ expression to SQL using table bindings.
	/// </summary>
	protected virtual string TranslateExpression(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		ColumnBinding? targetColumn = null)
	{
		if (DataQueryArgs.TryGetSlot(expression, out int slot, out Type? slotType))
		{
			return TranslateArgumentSlot(slot, slotType, parameters, targetColumn);
		}

		if (TryEvaluateConstant(expression, out object? evaluated))
		{
			return TranslateConstantValue(evaluated, parameters, targetColumn);
		}

		return expression switch
		{
			BinaryExpression binary => TranslateBinaryExpression(binary, bindings, parameters),
			UnaryExpression unary => TranslateUnaryExpression(unary, bindings, parameters),
			MemberExpression member => TranslateMemberExpression(member, bindings, parameters, targetColumn),
			ConstantExpression constant => TranslateConstantExpression(constant, parameters, targetColumn),
			ConditionalExpression conditional => TranslateConditionalExpression(conditional, bindings, parameters),
			MethodCallExpression methodCall => TranslateMethodCallExpression(methodCall, bindings, parameters, targetColumn),
			ParameterExpression => throw new NotSupportedException("Parameter expressions must be accessed through member expressions."),
			_ => throw new NotSupportedException($"Expression type '{expression.NodeType}' is not supported.")
		};
	}

	/// <summary>
	/// Translates a binary expression using table bindings.
	/// </summary>
	protected virtual string TranslateBinaryExpression(
		BinaryExpression binary,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		if (binary.NodeType == ExpressionType.Coalesce)
		{
			string coalesceLeft = TranslateExpression(binary.Left, bindings, parameters);
			string coalesceRight = TranslateExpression(binary.Right, bindings, parameters);
			return $"COALESCE({coalesceLeft}, {coalesceRight})";
		}

		// For logical operators, ensure bare boolean members are wrapped as SQL conditions.
		// Non-short-circuit & and | over booleans mean exactly the same thing in SQL, which has no
		// evaluation-order guarantee to lose.
		if (binary.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse
			|| (binary.NodeType is ExpressionType.And or ExpressionType.Or && IsBooleanExpression(binary.Left)))
		{
			return TranslateLogicalExpression(binary, bindings, parameters);
		}

		if (binary.NodeType == ExpressionType.ExclusiveOr && IsBooleanExpression(binary.Left))
		{
			// SQL has no boolean XOR that is portable, and the operands are conditions rather than
			// values, so they cannot simply be compared with <>. (a OR b) AND NOT (a AND b) is the
			// standard equivalent. Re-interpolating the translated strings is safe: each already
			// appended its parameters, and repeating a placeholder name does not add another.
			string xorLeft = TranslateBooleanOperand(binary.Left, bindings, parameters);
			string xorRight = TranslateBooleanOperand(binary.Right, bindings, parameters);
			return $"(({xorLeft} OR {xorRight}) AND NOT ({xorLeft} AND {xorRight}))";
		}

		if (TryEvaluateConstant(binary, out object? evaluated))
		{
			return evaluated is bool boolean ? (boolean ? "(1 = 1)" : "(1 = 0)") : TranslateConstantValue(evaluated, parameters, null);
		}

		if (binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual
			&& TryTranslateEnumNameComparison(binary, bindings, parameters, out string? enumComparison))
		{
			return enumComparison;
		}

		// `e.Flag == true` / `e.Flag != false` against a boolean column: emit the dialect's boolean
		// literal directly rather than a parameter, so PostgreSQL gets TRUE/FALSE and not 1/0.
		if (binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual
			&& TryTranslateBooleanColumnComparison(binary, bindings, out string? booleanComparison))
		{
			return booleanComparison;
		}

		string left = TranslateExpression(binary.Left, bindings, parameters);
		ColumnBinding? targetColumn = TryGetColumnBinding(binary.Left, bindings);
		string right = TranslateExpression(binary.Right, bindings, parameters, targetColumn);

		string op = binary.NodeType switch
		{
			ExpressionType.Equal => "=",
			ExpressionType.NotEqual => "<>",
			ExpressionType.GreaterThan => ">",
			ExpressionType.GreaterThanOrEqual => ">=",
			ExpressionType.LessThan => "<",
			ExpressionType.LessThanOrEqual => "<=",
			ExpressionType.AndAlso => "AND",
			ExpressionType.OrElse => "OR",
			ExpressionType.Add or ExpressionType.AddChecked => "+",
			ExpressionType.Subtract or ExpressionType.SubtractChecked => "-",
			ExpressionType.Multiply or ExpressionType.MultiplyChecked => "*",
			ExpressionType.Divide => "/",
			ExpressionType.Modulo => "%",
			// Non-boolean operands: these are genuine bitwise operators, as used by [Flags] enums.
			ExpressionType.And => "&",
			ExpressionType.Or => "|",
			ExpressionType.ExclusiveOr => string.Empty,
			_ => throw new NotSupportedException($"Binary operator '{binary.NodeType}' is not supported.")
		};

		if (binary.NodeType == ExpressionType.ExclusiveOr)
		{
			return TranslateBitwiseXor(left, right);
		}

		// C# compiles string + string to Add with string.Concat as its method; SQL's + is arithmetic.
		if (binary.NodeType is ExpressionType.Add or ExpressionType.AddChecked && binary.Method?.DeclaringType == typeof(string))
		{
			ThrowIfNotConcatenable(binary.Left);
			ThrowIfNotConcatenable(binary.Right);
			return TranslateConcat(left, right);
		}

		switch (binary.NodeType)
		{
			case ExpressionType.Modulo:
				return TranslateModulo(left, right);
			case ExpressionType.And:
				return TranslateBitwiseAnd(left, right);
			case ExpressionType.Or:
				return TranslateBitwiseOr(left, right);
		}

		if (right == "NULL" && op == "=")
		{
			return $"({left} IS NULL)";
		}

		if (right == "NULL" && op == "<>")
		{
			return $"({left} IS NOT NULL)";
		}

		if (left == "NULL" && op == "=")
		{
			return $"({right} IS NULL)";
		}

		if (left == "NULL" && op == "<>")
		{
			return $"({right} IS NOT NULL)";
		}

		// A nullable compiled-query argument may be bound to null at execution time; it then compares like a null
		// constant (IS NULL), which a plain `col = @p` would not do.
		if (binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual
			&& IsNullableArgumentSlot(binary.Left) != IsNullableArgumentSlot(binary.Right))
		{
			bool slotOnLeft = IsNullableArgumentSlot(binary.Left);
			string slot = slotOnLeft ? left : right;
			string other = slotOnLeft ? right : left;
			return binary.NodeType == ExpressionType.Equal
				? $"(({other} = {slot}) OR ({other} IS NULL AND {slot} IS NULL))"
				: $"(({other} <> {slot}) OR ({other} IS NULL AND {slot} IS NOT NULL) OR ({other} IS NOT NULL AND {slot} IS NULL))";
		}

		if (Options.UseRelationalNullSemantics
			&& binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual)
		{
			// left/right were produced above, and producing them appended their parameters to the list.
			// Re-interpolating the strings repeats the same placeholder names; calling the translator
			// again would silently duplicate parameters and shift every subsequent name.
			bool leftNullable = IsNullableColumnOperand(binary.Left, bindings);
			bool rightNullable = IsNullableColumnOperand(binary.Right, bindings);

			if (leftNullable && rightNullable)
			{
				return binary.NodeType == ExpressionType.Equal
					? $"(({left} = {right}) OR ({left} IS NULL AND {right} IS NULL))"
					: $"(({left} <> {right}) OR ({left} IS NULL AND {right} IS NOT NULL)"
						+ $" OR ({left} IS NOT NULL AND {right} IS NULL))";
			}

			// Nullable column against a non-null value. Only <> loses rows to three-valued logic:
			// `col = @p` already excludes NULL, which is what C# does too.
			if (binary.NodeType == ExpressionType.NotEqual && leftNullable != rightNullable)
			{
				return leftNullable
					? $"(({left} <> {right}) OR {left} IS NULL)"
					: $"(({left} <> {right}) OR {right} IS NULL)";
			}
		}

		return $"({left} {op} {right})";
	}

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="operand"/> reads a compiled-query argument slot that can be
	/// bound to <see langword="null"/>: a <see cref="Nullable{T}"/> slot, a reference-type slot of a generic argument
	/// holder, or a reference-type slot whose property is not annotated as non-nullable.
	/// </summary>
	private static bool IsNullableArgumentSlot(Expression operand)
	{
		while (operand is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
		{
			operand = convert.Operand;
		}

		if (operand is not MemberExpression { Member: PropertyInfo property } || !DataQueryArgs.TryGetSlot(property, out _))
		{
			return false;
		}

		Type type = property.PropertyType;
		if (type.IsValueType)
		{
			return Nullable.GetUnderlyingType(type) is not null;
		}

		return property.DeclaringType is { IsGenericType: true }
			|| new NullabilityInfoContext().Create(property).ReadState != NullabilityState.NotNull;
	}

	/// <summary>
	/// Translates <c>e.Status.ToString() == "Active"</c> as a comparison of the enum column with the enum value the name
	/// denotes. A name that <see cref="Enum.ToString()"/> never returns makes the comparison false for every row.
	/// </summary>
	private bool TryTranslateEnumNameComparison(
		BinaryExpression binary,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		[NotNullWhen(true)] out string? sql)
	{
		sql = null;
		(Expression? call, Expression? other) = IsEnumToString(binary.Left) ? (binary.Left, binary.Right)
			: IsEnumToString(binary.Right) ? (binary.Right, binary.Left)
			: (null, null);

		if (call is not MethodCallExpression { Object: { } enumOperand }
			|| !TryEvaluateConstant(other!, out object? constant)
			|| constant is not string name)
		{
			return false;
		}

		bool equal = binary.NodeType == ExpressionType.Equal;
		Type enumType = Nullable.GetUnderlyingType(enumOperand.Type) ?? enumOperand.Type;
		if (!Enum.TryParse(enumType, name, ignoreCase: false, out object? value)
			|| !string.Equals(value.ToString(), name, StringComparison.Ordinal))
		{
			sql = equal ? "(1 = 0)" : "(1 = 1)";
			return true;
		}

		string column = TranslateExpression(enumOperand, bindings, parameters);
		string operand = TranslateConstantValue(value, parameters, TryGetColumnBinding(enumOperand, bindings));
		sql = equal ? $"({column} = {operand})" : $"({column} <> {operand})";
		return true;

		static bool IsEnumToString(Expression expression) =>
			expression is MethodCallExpression { Method.Name: "ToString", Arguments.Count: 0, Object: { } target }
			&& (Nullable.GetUnderlyingType(target.Type) ?? target.Type).IsEnum;
	}

	/// <summary>
	/// Translates a comparison between a boolean column and a boolean constant into a direct comparison
	/// against the dialect's boolean literal.
	/// </summary>
	private bool TryTranslateBooleanColumnComparison(
		BinaryExpression binary,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		[NotNullWhen(true)] out string? sql)
	{
		sql = null;

		(Expression columnSide, Expression constantSide) = (binary.Left, binary.Right);

		if (!IsBooleanExpression(columnSide) || !IsBooleanExpression(constantSide))
		{
			return false;
		}

		if (!TryResolveColumnReference(columnSide, bindings, out string? column))
		{
			(columnSide, constantSide) = (binary.Right, binary.Left);
			if (!TryResolveColumnReference(columnSide, bindings, out column))
			{
				return false;
			}
		}

		if (!TryEvaluateConstant(UnwrapToColumnAccess(constantSide), out object? value) || value is not bool expected)
		{
			return false;
		}

		bool matchTrue = binary.NodeType == ExpressionType.Equal ? expected : !expected;
		sql = $"({column} = {(matchTrue ? TrueBooleanLiteral : FalseBooleanLiteral)})";
		return true;
	}

	/// <summary>
	/// Determines whether an operand denotes a mapped column that can hold <c>NULL</c>.
	/// </summary>
	/// <remarks>
	/// <see cref="TryGetColumnBinding"/> resolves only genuine entity columns, so constants and closure
	/// captures answer <see langword="false"/> without any inspection of the generated SQL text.
	/// </remarks>
	private static bool IsNullableColumnOperand(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings)
		=> TryGetColumnBinding(expression, bindings) is { IsNullable: true };

	private string TranslateLogicalExpression(
		BinaryExpression binary,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		// && and & (likewise || and |) mean the same thing once translated: SQL guarantees no
		// evaluation order, so the short-circuit distinction has nothing to preserve.
		bool isAnd = binary.NodeType is ExpressionType.AndAlso or ExpressionType.And;

		var operands = new List<Expression>();
		CollectLogicalOperands(binary, binary.NodeType, operands);
		var translated = new List<string>(operands.Count);
		foreach (Expression operand in operands)
		{
			if (TryEvaluateConstant(operand, out object? evaluated) && evaluated is bool boolean)
			{
				if (isAnd && !boolean)
				{
					return "(1 = 0)";
				}

				if (!isAnd && boolean)
				{
					return "(1 = 1)";
				}

				continue;
			}

			string translatedOperand = TranslateBooleanOperand(operand, bindings, parameters);
			if (isAnd)
			{
				if (translatedOperand == "(1 = 0)")
				{
					return "(1 = 0)";
				}

				if (translatedOperand == "(1 = 1)")
				{
					continue;
				}
			}
			else
			{
				if (translatedOperand == "(1 = 1)")
				{
					return "(1 = 1)";
				}

				if (translatedOperand == "(1 = 0)")
				{
					continue;
				}
			}

			translated.Add(translatedOperand);
		}

		if (translated.Count == 0)
		{
			return isAnd ? "(1 = 1)" : "(1 = 0)";
		}

		string op = isAnd ? " AND " : " OR ";
		return translated.Count == 1 ? translated[0] : $"({string.Join(op, translated)})";
	}

	private static void CollectLogicalOperands(
		Expression expression,
		ExpressionType nodeType,
		List<Expression> operands)
	{
		if (expression is BinaryExpression binary && binary.NodeType == nodeType)
		{
			CollectLogicalOperands(binary.Left, nodeType, operands);
			CollectLogicalOperands(binary.Right, nodeType, operands);
			return;
		}

		operands.Add(expression);
	}

	private static bool TryEvaluateConstant(Expression expression, out object? value)
	{
		value = null;
		if (ContainsParameter(expression))
		{
			return false;
		}

		// A captured local reaches here as a field read off the closure object, and a literal as a
		// constant. Both are the overwhelmingly common shapes, and reading them directly avoids
		// building and compiling a lambda for every constant in every predicate of every query.
		if (TryReadWithoutCompiling(expression, out value))
		{
			return true;
		}

		try
		{
			value = Expression.Lambda<Func<object?>>(
				Expression.Convert(expression, typeof(object))).Compile(preferInterpretation: true)();
			return true;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
	}

	/// <summary>
	/// Reads a parameter-free expression whose value is a constant, a static member, or a chain of
	/// member accesses rooted in one — without compiling anything. Returns <see langword="false"/>
	/// for any other shape, leaving the caller to fall back to compiling the expression.
	/// </summary>
	/// <remarks>
	/// A numeric conversion is deliberately not folded away: the value produced here becomes a SQL
	/// parameter, and skipping a <c>(long)</c> would hand the provider an <see cref="int"/> instead.
	/// Only conversions the CLR performs by reference or boxing are transparent.
	/// </remarks>
	private static bool TryReadWithoutCompiling(Expression expression, out object? value)
	{
		switch (expression)
		{
			case ConstantExpression constant:
				value = constant.Value;
				return true;

			case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary
				when unary.Type.IsAssignableFrom(unary.Operand.Type):
				return TryReadWithoutCompiling(unary.Operand, out value);

			// A static field or property has no instance to read it from.
			case MemberExpression { Expression: null } staticMember:
				return TryReadMember(staticMember.Member, instance: null, out value);

			case MemberExpression member
				when TryReadWithoutCompiling(member.Expression!, out object? instance) && instance is not null:
				return TryReadMember(member.Member, instance, out value);

			default:
				value = null;
				return false;
		}
	}

	private static bool TryReadMember(MemberInfo member, object? instance, out object? value)
	{
		switch (member)
		{
			case FieldInfo field:
				value = field.GetValue(instance);
				return true;

			case PropertyInfo { CanRead: true } property when property.GetIndexParameters().Length == 0:
				value = property.GetValue(instance);
				return true;

			default:
				value = null;
				return false;
		}
	}

	// Expression trees are immutable: whether a node contains a parameter is computed once per node, bottom-up, and
	// remembered. Asking the question at every node of a translation was a walk per node — quadratic in the tree size.
	private static bool ContainsParameter(Expression expression)
	{
		if (!ParameterMarker.Known.TryGetValue(expression, out StrongBox<bool>? known))
		{
			_ = new ParameterMarker().Visit(expression);
			known = ParameterMarker.Known.GetValue(expression, static _ => new StrongBox<bool>(false));
		}

		return known.Value;
	}

	/// <summary>Records, for every node of a tree, whether its subtree contains a parameter or an argument slot.</summary>
	private sealed class ParameterMarker : ExpressionVisitor
	{
		internal static readonly ConditionalWeakTable<Expression, StrongBox<bool>> Known = [];

		private bool _found;

		public override Expression? Visit(Expression? node)
		{
			if (node is null)
			{
				return null;
			}

			if (Known.TryGetValue(node, out StrongBox<bool>? known))
			{
				_found |= known.Value;
				return node;
			}

			bool outer = _found;

			// An argument slot of a compiled query is a value supplied at execution time, so any
			// expression containing one is no more a constant than one containing a lambda parameter.
			_found = node is ParameterExpression
				|| (node is MemberExpression member && DataQueryArgs.TryGetSlot(member.Member, out _));
			_ = base.Visit(node);

			bool result = _found;
			_ = Known.GetValue(node, _ => new StrongBox<bool>(result));
			_found = outer || result;
			return node;
		}
	}

	private static ColumnBinding? TryGetColumnBinding(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings)
	{
		Expression unwrapped = UnwrapToColumnAccess(expression);
		if (unwrapped is MemberExpression { Expression: ParameterExpression parameter } member
			&& bindings.TryGetValue(parameter, out TableBinding? binding)
			&& binding.Columns.TryGetValue(member.Member.Name, out ColumnBinding? column))
		{
			return column;
		}

		return null;
	}

	/// <summary>
	/// Translates a <see cref="SqlFunctions"/> aggregate marker method call to the corresponding SQL aggregate function.
	/// </summary>
	protected virtual string TranslateSqlAggregate(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string methodName = methodCall.Method.Name;

		if (methodName == "Count" && methodCall.Arguments.Count == 0)
		{
			return "COUNT(*)";
		}

		if (methodCall.Arguments.Count != 1)
		{
			throw new NotSupportedException($"Sql.{methodName} requires exactly one column argument.");
		}

		string column = TranslateExpression(methodCall.Arguments[0], bindings, parameters);

		return methodName switch
		{
			"Count" => $"COUNT({column})",
			"CountDistinct" => $"COUNT(DISTINCT {column})",
			"Sum" => $"SUM({column})",
			"Avg" => $"AVG({column})",
			"Min" => $"MIN({column})",
			"Max" => $"MAX({column})",
			_ => throw new NotSupportedException($"Sql aggregate function '{methodName}' is not supported.")
		};
	}

	/// <summary>
	/// Translates an expression that must produce a SQL boolean condition.
	/// Wraps bare boolean member references with = 1 for SQL Server compatibility.
	/// </summary>
	protected virtual string TranslateBooleanOperand(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		Expression unwrapped = UnwrapToColumnAccess(expression);

		if (TryEvaluateConstant(unwrapped, out object? evaluated) && evaluated is bool boolean)
		{
			return boolean ? "(1 = 1)" : "(1 = 0)";
		}

		if (DataQueryArgs.TryGetSlot(unwrapped, out int slot, out Type? slotType))
		{
			return $"({TranslateArgumentSlot(slot, slotType, parameters, null)} = {TrueBooleanLiteral})";
		}

		if (IsBooleanExpression(unwrapped)
			&& TryResolveColumnReference(unwrapped, bindings, out string? column))
		{
			return $"({column} = {TrueBooleanLiteral})";
		}

		return TranslateExpression(expression, bindings, parameters);
	}

	/// <summary>
	/// Strips the wrappers the C# compiler inserts around a column access in an expression tree:
	/// <c>Convert</c>/<c>ConvertChecked</c>/<c>Quote</c> nodes, <c>Nullable&lt;T&gt;.Value</c> reads, and
	/// <c>Nullable&lt;T&gt;.GetValueOrDefault()</c> calls with no fallback argument.
	/// </summary>
	/// <remarks>
	/// A <c>bool?</c> column reaches a predicate as <c>e.Flag.Value</c>, <c>e.Flag.GetValueOrDefault()</c>
	/// or <c>(bool)e.Flag</c> depending on how the caller wrote it. All three denote the same column, and
	/// the boolean coercion below must recognise every one of them.
	/// </remarks>
	protected static Expression UnwrapToColumnAccess(Expression expression)
	{
		while (true)
		{
			switch (expression)
			{
				case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.Quote } unary:
					expression = unary.Operand;
					continue;

				case MemberExpression { Member.Name: "Value", Expression: { } inner }
					when Nullable.GetUnderlyingType(inner.Type) is not null:
					expression = inner;
					continue;

				case MethodCallExpression { Method.Name: "GetValueOrDefault", Arguments.Count: 0, Object: { } target }
					when Nullable.GetUnderlyingType(target.Type) is not null:
					expression = target;
					continue;

				default:
					return expression;
			}
		}
	}

	/// <summary>
	/// Determines whether an expression yields a boolean, ignoring nullability.
	/// </summary>
	protected static bool IsBooleanExpression(Expression expression)
	{
		ArgumentNullException.ThrowIfNull(expression);
		return (Nullable.GetUnderlyingType(expression.Type) ?? expression.Type) == typeof(bool);
	}

	/// <summary>
	/// Resolves an expression to a qualified, quoted column reference when it denotes a mapped column of
	/// a query parameter, looking through the wrappers <see cref="UnwrapToColumnAccess"/> removes.
	/// </summary>
	/// <returns><see langword="true"/> when <paramref name="column"/> was resolved; otherwise
	/// <see langword="false"/>, leaving the caller to translate the expression normally.</returns>
	protected bool TryResolveColumnReference(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		[NotNullWhen(true)] out string? column)
	{
		column = null;

		if (UnwrapToColumnAccess(expression) is not MemberExpression { Expression: ParameterExpression parameter } member
			|| !bindings.TryGetValue(parameter, out TableBinding? binding)
			|| !binding.Columns.TryGetValue(member.Member.Name, out ColumnBinding? mapped))
		{
			return false;
		}

		column = string.IsNullOrEmpty(binding.Alias)
			? QuoteIdentifier(mapped.Name)
			: $"{binding.Alias}.{QuoteIdentifier(mapped.Name)}";

		return true;
	}

	/// <summary>
	/// Translates a unary expression using table bindings.
	/// </summary>
	protected virtual string TranslateUnaryExpression(
		UnaryExpression unary,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		// Handle !Nullable.HasValue ? column IS NULL
		if (unary.NodeType == ExpressionType.Not
			&& unary.Operand is MemberExpression { Member.Name: "HasValue" } hasValueMember
			&& hasValueMember.Expression is MemberExpression nullableInner
			&& Nullable.GetUnderlyingType(nullableInner.Type) != null)
		{
			string column = TranslateExpression(nullableInner, bindings, parameters);
			return $"({column} IS NULL)";
		}

		// Handle !p.BoolProperty ? column = 0, including bool? written as .Value,
		// .GetValueOrDefault() or an explicit (bool) cast.
		if (unary.NodeType == ExpressionType.Not
			&& IsBooleanExpression(unary.Operand)
			&& TryResolveColumnReference(unary.Operand, bindings, out string? boolColumn))
		{
			return $"({boolColumn} = {FalseBooleanLiteral})";
		}

		// A logical NOT over a composite predicate must negate a SQL *condition*, not a value: the
		// operand has to go through the boolean coercion or `NOT [Flag]` reaches the server.
		if (unary.NodeType == ExpressionType.Not && IsBooleanExpression(unary.Operand))
		{
			return $"(NOT {TranslateBooleanOperand(unary.Operand, bindings, parameters)})";
		}

		string operand = TranslateExpression(unary.Operand, bindings, parameters);

		return unary.NodeType switch
		{
			// A bitwise complement on an integer arrives as Not as well; SQL spells it the same way.
			ExpressionType.Not => $"(NOT {operand})",
			ExpressionType.Negate or ExpressionType.NegateChecked => $"(-{operand})",
			ExpressionType.UnaryPlus => operand,
			ExpressionType.Convert or ExpressionType.ConvertChecked => operand,
			ExpressionType.Quote => operand,
			_ => throw new NotSupportedException($"Unary operator '{unary.NodeType}' is not supported.")
		};
	}

	/// <summary>
	/// Translates a member expression using table bindings.
	/// </summary>
	protected virtual string TranslateMemberExpression(
		MemberExpression member,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		ColumnBinding? targetColumn = null)
	{
		// Handle Nullable<T>.HasValue ? column IS NOT NULL
		if (member.Member.Name == "HasValue"
			&& member.Expression is MemberExpression nullableMember
			&& Nullable.GetUnderlyingType(nullableMember.Type) != null)
		{
			string column = TranslateExpression(nullableMember, bindings, parameters);
			return $"({column} IS NOT NULL)";
		}

		// Handle Nullable<T>.Value ? unwrap to column
		if (member.Member.Name == "Value"
			&& member.Expression is MemberExpression nullableValueMember
			&& Nullable.GetUnderlyingType(nullableValueMember.Type) != null)
		{
			return TranslateExpression(nullableValueMember, bindings, parameters);
		}

		// Handle string.Length ? LEN(column)
		if (member.Member.Name == "Length" && member.Expression?.Type == typeof(string))
		{
			string column = TranslateExpression(member.Expression, bindings, parameters);
			return TranslateStringLength(column);
		}

		// Date/time components: p.Created.Year, p.Created.Date, ...
		// For a DateTime? column the compiler emits p.Created.Value.Year; the Nullable<T>.Value unwrap
		// above has already collapsed the inner node, so both shapes land here.
		if (member.Expression is not null
			&& IsDateTimeLike(member.Expression.Type)
			&& TryMapDateMember(member.Member.Name, out SqlDatePart datePart, out bool isTruncation))
		{
			string operand = TranslateExpression(member.Expression, bindings, parameters);
			return isTruncation ? TranslateDateTruncate(operand) : TranslateDatePart(datePart, operand);
		}

		if (member.Expression is ParameterExpression)
		{
			return ResolveMemberColumn(member, bindings);
		}

		object? value = ExtractValueFromMemberExpression(member);
		if (value is null)
		{
			return "NULL";
		}

		string paramName = NextParameterName(parameters);
		parameters.Add(CreateSqlParameter(paramName, value, targetColumn));
		return $"{ParameterPrefix}{paramName}";
	}

	/// <summary>
	/// Creates a parameter while respecting the mapped SQL type of an entity column.
	/// </summary>
	protected virtual SqlParameter CreateSqlParameter(string name, object? value, ColumnBinding? column)
	{
		if (value is not null && column is not null && column.ClrType.IsEnum)
		{
			if (IsStringSqlType(column.SqlTypeName))
			{
				if (value is string enumText && Enum.TryParse(column.ClrType, enumText, ignoreCase: true, out object? parsed))
				{
					value = parsed;
				}

				// A text column stores the NAME. That is what DataScalarConverter reads back with
				// Enum.Parse, and what anyone querying the table by hand expects to see. Writing the
				// underlying integer into a varchar ("0" rather than "Individual") round-tripped only
				// because Enum.Parse also accepts numeric text, and it leaked into every hand-written
				// query, every report and every raw-SQL filter against the column.
				//
				// A value with no declared name - a flags combination, or an integer outside the enum
				// - still renders as its number, because that is what ToString() gives it. Nothing
				// else can represent such a value, and Enum.Parse reads it back unchanged.
				Type enumType = value.GetType().IsEnum ? value.GetType() : column.ClrType;
				object enumValue = value.GetType().IsEnum ? value : Enum.ToObject(enumType, value);
				value = enumValue.ToString();
			}
			else if (value is string enumText && Enum.TryParse(column.ClrType, enumText, ignoreCase: true, out object? parsed))
			{
				value = parsed;
			}
		}

		return new SqlParameter
		{
			Name = name,
			Value = value,
			Type = value?.GetType().IsEnum == true ? value.GetType() : null
		};
	}

	private static bool IsStringSqlType(string? sqlTypeName)
	{
		if (string.IsNullOrWhiteSpace(sqlTypeName))
		{
			return false;
		}

		string type = sqlTypeName.Trim().ToUpperInvariant();
		return type.Contains("CHAR", StringComparison.Ordinal)
			|| type.Contains("TEXT", StringComparison.Ordinal)
			|| type.Contains("CLOB", StringComparison.Ordinal)
			|| type.Contains("STRING", StringComparison.Ordinal);
	}

	/// <summary>
	/// Translates a method call expression using table bindings.
	/// </summary>
	protected virtual string TranslateMethodCallExpression(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		ColumnBinding? targetColumn = null)
	{
		string methodName = methodCall.Method.Name;

		if (methodName == "Contains" && methodCall.Method.DeclaringType != typeof(string))
		{
			return TranslateCollectionContains(methodCall, bindings, parameters);
		}

		if (methodCall.Method.DeclaringType == typeof(string))
		{
			return methodName switch
			{
				"Contains" => TranslateStringContains(methodCall, bindings, parameters),
				"StartsWith" => TranslateStringStartsWith(methodCall, bindings, parameters),
				"EndsWith" => TranslateStringEndsWith(methodCall, bindings, parameters),
				"Equals" => TranslateStringEquals(methodCall, bindings, parameters),
				"ToLower" or "ToLowerInvariant" => TranslateStringToLower(methodCall, bindings, parameters),
				"ToUpper" or "ToUpperInvariant" => TranslateStringToUpper(methodCall, bindings, parameters),
				"Trim" => TranslateStringTrim(methodCall, bindings, parameters),
				"TrimStart" => TranslateStringTrimStart(methodCall, bindings, parameters),
				"TrimEnd" => TranslateStringTrimEnd(methodCall, bindings, parameters),
				"Substring" => TranslateStringSubstring(methodCall, bindings, parameters),
				"Replace" => TranslateStringReplace(methodCall, bindings, parameters),
				"IndexOf" when methodCall.Arguments.Any(argument => argument.Type == typeof(int)) => throw new NotSupportedException(
					"string.IndexOf with a start index or a count is not supported: SQL has no exact equivalent."),
				"IndexOf" => TranslateStringIndexOf(methodCall, bindings, parameters),
				"Concat" => TranslateStringConcat(methodCall, bindings, parameters),
				"IsNullOrEmpty" => TranslateStringIsNullOrEmpty(methodCall, bindings, parameters),
				"IsNullOrWhiteSpace" => TranslateStringIsNullOrWhiteSpace(methodCall, bindings, parameters),
				_ => throw new NotSupportedException($"String method '{methodName}' is not supported.")
			};
		}

		// Handle Equals on non-string types (e.g., object.Equals, Guid.Equals)
		if (methodName == "Equals" && methodCall.Object != null && methodCall.Arguments.Count == 1)
		{
			string equalsLeft = TranslateExpression(methodCall.Object, bindings, parameters);
			string equalsRight = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
			return $"({equalsLeft} = {equalsRight})";
		}

		// Handle Nullable<T>.GetValueOrDefault()
		if (methodName == "GetValueOrDefault"
			&& methodCall.Object is MemberExpression nullableMember
			&& Nullable.GetUnderlyingType(nullableMember.Type) != null)
		{
			string column = TranslateExpression(nullableMember, bindings, parameters);
			if (methodCall.Arguments.Count == 1)
			{
				string defaultValue = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
				return $"COALESCE({column}, {defaultValue})";
			}
			return column;
		}

		// Handle SqlFunctions markers: predicate constructs first, then the aggregates.
		// None of these is named "Contains", so the collection-Contains dispatch above cannot claim them,
		// and TryEvaluateConstant will not fold them away because their first argument is a column.
		if (methodCall.Method.DeclaringType == typeof(SqlFunctions))
		{
			return methodName switch
			{
				"Like" => TranslateLikeMarker(methodCall, bindings, parameters, negated: false),
				"NotLike" => TranslateLikeMarker(methodCall, bindings, parameters, negated: true),
				"Between" => TranslateBetweenMarker(methodCall, bindings, parameters),
				"In" or "InTable" or "InArray" => TranslateInMarker(methodCall, bindings, parameters),
				"Exists" => TranslateExistsMarker(methodCall),
				_ => TranslateSqlAggregate(methodCall, bindings, parameters)
			};
		}

		// Enum.ToString() is the enum's name. A text column (ColumnAttribute.TypeName) stores that name; a numeric column
		// stores the number, whose text is not the name — outside `== "Name"` (translated above) that has no exact form.
		if (methodName == "ToString"
			&& methodCall.Object != null
			&& methodCall.Arguments.Count == 0
			&& methodCall.Object.Type is { } objectType
			&& (Nullable.GetUnderlyingType(objectType) ?? objectType).IsEnum)
		{
			return IsStringSqlType(TryGetColumnBinding(methodCall.Object, bindings)?.SqlTypeName)
				? TranslateExpression(methodCall.Object, bindings, parameters, targetColumn)
				: throw new NotSupportedException(
					"enum.ToString() over a numeric column is translated only compared with a constant name " +
					"(e.Status.ToString() == \"Active\"); compare the enum value instead.");
		}

		// Date arithmetic: p.Created.AddDays(7), p.Created.AddMonths(-1), ...
		if (methodCall.Object is not null
			&& methodCall.Arguments.Count == 1
			&& IsDateTimeLike(methodCall.Object.Type)
			&& TryMapDateAdd(methodName, out SqlDateInterval interval))
		{
			string dateOperand = TranslateExpression(methodCall.Object, bindings, parameters);
			string amount = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
			return TranslateDateAdd(interval, dateOperand, amount);
		}

		if (methodCall.Method.DeclaringType == typeof(Math)
			&& TryTranslateMathCall(methodCall, bindings, parameters, out string? math))
		{
			return math;
		}

		throw new NotSupportedException($"Method '{methodCall.Method.DeclaringType?.Name}.{methodName}' is not supported.");
	}

	/// <summary>
	/// Determines whether a type is a date/time type whose components can be extracted in SQL.
	/// </summary>
	protected static bool IsDateTimeLike(Type type)
	{
		ArgumentNullException.ThrowIfNull(type);
		Type underlying = Nullable.GetUnderlyingType(type) ?? type;
		return underlying == typeof(DateTime)
			|| underlying == typeof(DateTimeOffset)
			|| underlying == typeof(DateOnly);
	}

	private static bool TryMapDateMember(string memberName, out SqlDatePart part, out bool isTruncation)
	{
		isTruncation = memberName == "Date";
		part = default;

		if (isTruncation)
		{
			return true;
		}

		switch (memberName)
		{
			case "Year": part = SqlDatePart.Year; return true;
			case "Month": part = SqlDatePart.Month; return true;
			case "Day": part = SqlDatePart.Day; return true;
			case "Hour": part = SqlDatePart.Hour; return true;
			case "Minute": part = SqlDatePart.Minute; return true;
			case "Second": part = SqlDatePart.Second; return true;
			case "Millisecond": part = SqlDatePart.Millisecond; return true;
			case "DayOfYear": part = SqlDatePart.DayOfYear; return true;
			case "DayOfWeek": part = SqlDatePart.DayOfWeek; return true;
			default: return false;
		}
	}

	private static bool TryMapDateAdd(string methodName, out SqlDateInterval interval)
	{
		switch (methodName)
		{
			case "AddYears": interval = SqlDateInterval.Year; return true;
			case "AddMonths": interval = SqlDateInterval.Month; return true;
			case "AddDays": interval = SqlDateInterval.Day; return true;
			case "AddHours": interval = SqlDateInterval.Hour; return true;
			case "AddMinutes": interval = SqlDateInterval.Minute; return true;
			case "AddSeconds": interval = SqlDateInterval.Second; return true;
			case "AddMilliseconds": interval = SqlDateInterval.Millisecond; return true;
			default: interval = default; return false;
		}
	}

	/// <summary>
	/// Translates the <see cref="Math"/> methods that map one-to-one onto standard SQL functions.
	/// </summary>
	private bool TryTranslateMathCall(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		[NotNullWhen(true)] out string? sql)
	{
		sql = null;

		string name = methodCall.Method.Name;
		bool known = name is "Abs" or "Ceiling" or "Floor" or "Round" or "Sqrt" or "Pow" or "Exp" or "Log10" or "Sign"
			|| (name == "Log" && methodCall.Arguments.Count == 1);

		if (name == "Round")
		{
			return TryTranslateRound(methodCall, bindings, parameters, out sql);
		}

		if (!known || methodCall.Arguments.Count is not (1 or 2))
		{
			return false;
		}

		var arguments = new List<string>(methodCall.Arguments.Count);
		foreach (Expression argument in methodCall.Arguments)
		{
			arguments.Add(TranslateExpression(argument, bindings, parameters));
		}

		// T-SQL's ROUND requires the precision argument; every other dialect defaults it to 0 anyway.
		if (name == "Round" && arguments.Count == 1)
		{
			arguments.Add("0");
		}

		sql = TranslateMathFunction(name, arguments);
		return true;
	}

	/// <summary>
	/// Translates <see cref="Math.Round(double, MidpointRounding)"/> and <see cref="Math.Round(double, int, MidpointRounding)"/>
	/// with <see cref="MidpointRounding.AwayFromZero"/>, which is how SQL's <c>ROUND</c> rounds. Every other form throws:
	/// C# rounds half to even by default.
	/// </summary>
	private bool TryTranslateRound(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		[NotNullWhen(true)] out string? sql)
	{
		Expression? mode = methodCall.Arguments.FirstOrDefault(argument => argument.Type == typeof(MidpointRounding));
		if (mode is null
			|| !TryEvaluateConstant(mode, out object? rounding)
			|| rounding is not MidpointRounding.AwayFromZero)
		{
			throw new NotSupportedException(
				"Math.Round is translated only with MidpointRounding.AwayFromZero, which is how SQL's ROUND rounds; " +
				"C# rounds half to even by default. Use Math.Round(x, MidpointRounding.AwayFromZero) or Math.Round(x, digits, MidpointRounding.AwayFromZero).");
		}

		// ROUND rounds half away from zero on exact numerics only: floating-point ROUND is half-to-even on MySQL and
		// Oracle, and PostgreSQL has no round(double precision, integer).
		if ((Nullable.GetUnderlyingType(methodCall.Arguments[0].Type) ?? methodCall.Arguments[0].Type) != typeof(decimal))
		{
			throw new NotSupportedException(
				"Math.Round is translated for decimal values only: databases round floating-point values differently.");
		}

		var arguments = new List<string>(2) { TranslateExpression(methodCall.Arguments[0], bindings, parameters) };
		arguments.Add(methodCall.Arguments.Count == 3 ? TranslateExpression(methodCall.Arguments[1], bindings, parameters) : "0");
		sql = TranslateMathFunction("Round", arguments);
		return true;
	}

	/// <summary>
	/// Translates a collection Contains method call using table bindings.
	/// </summary>
	protected virtual string TranslateCollectionContains(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Expression? collectionExpr, Expression? itemExpr) = GetCollectionContainsOperands(methodCall);
		return TranslateSetMembership(itemExpr, collectionExpr, tableTypeName: null, requireProviderBinding: false, bindings, parameters);
	}

	/// <summary>
	/// Shared translation for every set-membership form: <c>Contains</c>, <see cref="SqlFunctions.In{T}"/>,
	/// <see cref="SqlFunctions.InTable{T}"/> and <see cref="SqlFunctions.InArray{T}"/>.
	/// </summary>
	/// <param name="itemExpr">The column expression being tested.</param>
	/// <param name="collectionExpr">The expression yielding the values to test against.</param>
	/// <param name="tableTypeName">The user-supplied SQL Server table type name, or <see langword="null"/>.</param>
	/// <param name="requireProviderBinding">
	/// <see langword="true"/> when the caller explicitly asked for a table-valued or array parameter, so a
	/// dialect that cannot provide one must throw rather than silently fall back to an <c>IN</c> list.
	/// </param>
	/// <param name="bindings">The parameter-to-table bindings in scope.</param>
	/// <param name="parameters">The parameter list being accumulated for the current statement.</param>
	private string TranslateSetMembership(
		Expression itemExpr,
		Expression collectionExpr,
		string? tableTypeName,
		bool requireProviderBinding,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		Expression unwrappedItem = UnwrapToColumnAccess(itemExpr);

		if (!IsEntityMemberExpression(unwrappedItem))
		{
			throw new NotSupportedException("Collection Contains expects an entity member as the item expression.");
		}

		string column = TranslateExpression(unwrappedItem, bindings, parameters);
		ColumnBinding? targetColumn = TryGetColumnBinding(unwrappedItem, bindings);
		IReadOnlyList<object?> values = ExtractCollectionValues(collectionExpr);

		// SQL never finds NULL in an IN list (NULL = NULL is unknown), while a C# collection holding null contains a
		// null item: the null is tested with IS NULL, like a null constant.
		bool hasNull = values.Contains(null);
		if (hasNull)
		{
			values = [.. values.Where(value => value is not null)];
		}

		Type elementType = Nullable.GetUnderlyingType(unwrappedItem.Type) ?? unwrappedItem.Type;
		string? membership = values.Count == 0
			? null
			: TranslateInCollection(column, values, elementType, targetColumn, tableTypeName, requireProviderBinding, parameters);

		return (membership, hasNull) switch
		{
			(null, false) => "(1 = 0)",
			(null, true) => $"({column} IS NULL)",
			(_, false) => membership,
			_ => $"({membership} OR {column} IS NULL)",
		};
	}

	/// <summary>
	/// Emits a set-membership predicate. The base implementation produces one or more <c>IN</c> lists,
	/// batched at <see cref="MaxInClauseValues"/>; dialects override to bind a table-valued parameter or
	/// a native array instead.
	/// </summary>
	/// <param name="column">The already-translated, quoted column reference.</param>
	/// <param name="values">The extracted values. Never empty.</param>
	/// <param name="elementType">The CLR element type of the column.</param>
	/// <param name="targetColumn">The column metadata, used to type the parameters.</param>
	/// <param name="tableTypeName">The user-supplied SQL Server table type name, or <see langword="null"/>
	/// when the call site did not name one.</param>
	/// <param name="requireProviderBinding">
	/// <see langword="true"/> when the caller explicitly requested a table-valued or array parameter.
	/// A dialect that cannot honour that must throw rather than degrade.
	/// </param>
	/// <param name="parameters">The parameter list being accumulated for the current statement.</param>
	/// <remarks>
	/// Batching bounds the length of a single <c>IN</c> list. It does not bound the total parameter count
	/// of the command, so several batched sets in one predicate can still exceed a provider's ceiling.
	/// </remarks>
	protected virtual string TranslateInCollection(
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

		if (requireProviderBinding)
		{
			throw new NotSupportedException(
				$"Table-valued and array parameters are not supported for dialect '{Dialect}'. Use a plain " +
				$"Contains or SqlFunctions.In, which is batched into IN lists of {MaxInClauseValues} values, " +
				$"or stage the values in a temporary table.");
		}

		int batchSize = Math.Min(MaxInClauseValues, Options.InClauseBatchSize ?? int.MaxValue);
		var batches = new List<string>((values.Count / batchSize) + 1);

		for (int offset = 0; offset < values.Count; offset += batchSize)
		{
			int count = Math.Min(batchSize, values.Count - offset);
			var placeholders = new List<string>(count);
			for (int i = 0; i < count; i++)
			{
				string paramName = NextParameterName(parameters);
				parameters.Add(CreateSqlParameter(paramName, values[offset + i], targetColumn));
				placeholders.Add($"{ParameterPrefix}{paramName}");
			}

			batches.Add($"({column} IN ({string.Join(", ", placeholders)}))");
		}

		// NOT composition stays correct: TranslateUnaryExpression wraps this in (NOT ...), and
		// NOT (A OR B) is De Morgan-equivalent to (NOT A) AND (NOT B).
		return batches.Count == 1 ? batches[0] : $"({string.Join(" OR ", batches)})";
	}

	/// <summary>
	/// Translates <see cref="SqlFunctions.Like(string, string)"/> and its overloads.
	/// </summary>
	private string TranslateLikeMarker(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters,
		bool negated)
	{
		string column = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
		object? pattern = ExtractConstantValue(methodCall.Arguments[1]);

		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter { Name = paramName, Value = pattern });

		string op = negated ? "NOT LIKE" : "LIKE";
		string sql = $"({column} {op} {ParameterPrefix}{paramName}";

		if (methodCall.Arguments.Count == 3)
		{
			object? escape = ExtractConstantValue(methodCall.Arguments[2]);
			string escapeText = escape?.ToString() ?? string.Empty;

			if (escapeText.Length != 1)
			{
				throw new NotSupportedException(
					"SqlFunctions.Like requires a single-character escape sequence.");
			}

			// The escape character is a SQL literal rather than a parameter because no dialect accepts a
			// parameter after ESCAPE. It is validated to one character and doubled if it is a quote.
			sql += $" ESCAPE '{EscapeStringLiteral(escapeText)}'";
		}

		return sql + ")";
	}

	/// <summary>
	/// Escapes <paramref name="value"/> for a single-quoted SQL string literal. The default doubles single quotes;
	/// a dialect whose literals treat the backslash as an escape character (MySQL) doubles it too.
	/// </summary>
	/// <param name="value">The literal text.</param>
	protected virtual string EscapeStringLiteral(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value.Replace("'", "''", StringComparison.Ordinal);
	}

	/// <summary>
	/// Translates <see cref="SqlFunctions.Between{T}"/> to a SQL <c>BETWEEN</c> predicate.
	/// </summary>
	private string TranslateBetweenMarker(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
		ColumnBinding? targetColumn = TryGetColumnBinding(methodCall.Arguments[0], bindings);
		string low = TranslateExpression(methodCall.Arguments[1], bindings, parameters, targetColumn);
		string high = TranslateExpression(methodCall.Arguments[2], bindings, parameters, targetColumn);

		return $"({column} BETWEEN {low} AND {high})";
	}

	/// <summary>
	/// Translates <see cref="SqlFunctions.In{T}"/>, <see cref="SqlFunctions.InTable{T}"/> and
	/// <see cref="SqlFunctions.InArray{T}"/>.
	/// </summary>
	private string TranslateInMarker(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string methodName = methodCall.Method.Name;
		string? tableTypeName = methodName == "InTable"
			? ExtractConstantValue(methodCall.Arguments[2])?.ToString()
			: null;

		if (methodName == "InTable" && string.IsNullOrWhiteSpace(tableTypeName))
		{
			throw new NotSupportedException(
				"SqlFunctions.InTable requires a constant, non-empty user-defined table type name.");
		}

		return TranslateSetMembership(
			methodCall.Arguments[0],
			methodCall.Arguments[1],
			tableTypeName,
			requireProviderBinding: methodName is "InTable" or "InArray",
			bindings,
			parameters);
	}

	/// <summary>
	/// Translates <see cref="SqlFunctions.Exists(string)"/> to a SQL <c>EXISTS</c> predicate.
	/// </summary>
	private string TranslateExistsMarker(MethodCallExpression methodCall)
	{
		// The text is written into the SQL as is: only a literal in the query can be trusted not to come from input.
		if (methodCall.Arguments[0] is not ConstantExpression)
		{
			throw new NotSupportedException(
				"SqlFunctions.Exists requires a string literal: its text is written into the SQL as is. " +
				"Use a query source (DataQuerySource.Subquery) for a value computed at run time.");
		}

		if (ExtractConstantValue(methodCall.Arguments[0]) is not string subquery
			|| string.IsNullOrWhiteSpace(subquery))
		{
			throw new NotSupportedException(
				"SqlFunctions.Exists requires a constant, non-empty subquery.");
		}

		return $"EXISTS ({subquery})";
	}

	/// <summary>
	/// Translates string.Contains using table bindings.
	/// Supports optional <see cref="StringComparison"/> for case-insensitive matching.
	/// </summary>
	protected virtual string TranslateStringContains(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Expression? columnExpr, Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{value}%", parameters);

		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
			: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.StartsWith using table bindings.
	/// Supports optional <see cref="StringComparison"/> for case-insensitive matching.
	/// </summary>
	protected virtual string TranslateStringStartsWith(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Expression? columnExpr, Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramRef = AddPatternParameter(valueExpr, static value => $"{value}%", parameters);

		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
			: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.EndsWith using table bindings.
	/// Supports optional <see cref="StringComparison"/> for case-insensitive matching.
	/// </summary>
	protected virtual string TranslateStringEndsWith(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		(Expression? columnExpr, Expression? valueExpr) = GetStringMethodOperands(methodCall);
		string column = TranslateExpression(columnExpr, bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));
		string paramRef = AddPatternParameter(valueExpr, static value => $"%{value}", parameters);

		return caseInsensitive
			? $"(LOWER({column}) LIKE LOWER({paramRef}))"
			: $"({column} LIKE {paramRef})";
	}

	/// <summary>
	/// Translates string.Equals using table bindings.
	/// Supports both instance and static overloads with optional <see cref="StringComparison"/>.
	/// </summary>
	protected virtual string TranslateStringEquals(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));

		Expression leftExpr;
		Expression rightExpr;

		if (methodCall.Object != null)
		{
			leftExpr = methodCall.Object;
			rightExpr = methodCall.Arguments[0];
		}
		else
		{
			leftExpr = methodCall.Arguments[0];
			rightExpr = methodCall.Arguments[1];
		}

		string left = TranslateExpression(leftExpr, bindings, parameters);
		string right = TranslateExpression(rightExpr, bindings, parameters);

		if (right == "NULL")
		{
			return $"({left} IS NULL)";
		}

		if (left == "NULL")
		{
			return $"({right} IS NULL)";
		}

		return caseInsensitive
			? $"(LOWER({left}) = LOWER({right}))"
			: $"({left} = {right})";
	}

	/// <summary>
	/// Translates string.Trim to LTRIM(RTRIM(column)).
	/// </summary>
	protected virtual string TranslateStringTrim(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		string? characters = ExtractTrimCharacters(methodCall);
		return string.IsNullOrEmpty(characters)
			? TranslateTrim(column)
			: TranslateTrim(column, AddValueParameter(characters, parameters), characters.Length);
	}

	/// <summary>
	/// Reads the characters of <c>Trim(chars)</c>, <c>TrimStart(chars)</c> or <c>TrimEnd(chars)</c> as one string, or
	/// <see langword="null"/> when the call trims white space.
	/// </summary>
	private static string? ExtractTrimCharacters(MethodCallExpression methodCall)
	{
		if (methodCall.Arguments.Count == 0)
		{
			return null;
		}

		if (!TryEvaluateConstant(methodCall.Arguments[0], out object? value))
		{
			throw new NotSupportedException($"The characters of string.{methodCall.Method.Name} must not be read from a row.");
		}

		return value switch
		{
			null => null,
			char single => single.ToString(),
			char[] set => new string(set),
			_ => throw new NotSupportedException($"string.{methodCall.Method.Name}({value.GetType().Name}) is not supported.")
		};
	}

	/// <summary>Adds a parameter holding <paramref name="value"/> and returns its placeholder.</summary>
	private string AddValueParameter(object value, List<SqlParameter> parameters)
	{
		string name = NextParameterName(parameters);
		parameters.Add(new SqlParameter { Name = name, Value = value });
		return $"{ParameterPrefix}{name}";
	}

	/// <summary>
	/// Translates string.TrimStart to LTRIM(column).
	/// </summary>
	protected virtual string TranslateStringTrimStart(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		string? characters = ExtractTrimCharacters(methodCall);
		return string.IsNullOrEmpty(characters)
			? TranslateTrimStart(column)
			: TranslateTrimStart(column, AddValueParameter(characters, parameters), characters.Length);
	}

	/// <summary>
	/// Translates string.TrimEnd to RTRIM(column).
	/// </summary>
	protected virtual string TranslateStringTrimEnd(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		string? characters = ExtractTrimCharacters(methodCall);
		return string.IsNullOrEmpty(characters)
			? TranslateTrimEnd(column)
			: TranslateTrimEnd(column, AddValueParameter(characters, parameters), characters.Length);
	}

	/// <summary>
	/// Translates string.Substring to SUBSTRING(column, start + 1, length).
	/// Adjusts from 0-based C# indexing to 1-based SQL indexing.
	/// </summary>
	protected virtual string TranslateStringSubstring(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		string startIndex = TranslateExpression(methodCall.Arguments[0], bindings, parameters);

		string? length = methodCall.Arguments.Count == 2
			? TranslateExpression(methodCall.Arguments[1], bindings, parameters)
			: null;

		return TranslateSubstring(column, $"{startIndex} + 1", length);
	}

	/// <summary>
	/// Translates string.Replace to REPLACE(column, oldValue, newValue).
	/// </summary>
	protected virtual string TranslateStringReplace(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		string oldValue = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
		string newValue = TranslateExpression(methodCall.Arguments[1], bindings, parameters);
		return $"REPLACE({column}, {oldValue}, {newValue})";
	}

	/// <summary>
	/// Translates string.IndexOf to (CHARINDEX(value, column) - 1).
	/// Adjusts from 1-based SQL result to 0-based C# convention.
	/// </summary>
	protected virtual string TranslateStringIndexOf(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		string searchValue = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
		bool caseInsensitive = IsCaseInsensitive(ExtractStringComparisonArgument(methodCall));

		return caseInsensitive
			? TranslateIndexOf($"LOWER({column})", $"LOWER({searchValue})")
			: TranslateIndexOf(column, searchValue);
	}

	/// <summary>
	/// Translates string.Concat (and string interpolation over strings) through <see cref="TranslateConcat"/>, pairwise,
	/// so every dialect concatenates with the C# meaning.
	/// </summary>
	protected virtual string TranslateStringConcat(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		ArgumentNullException.ThrowIfNull(methodCall);
		IEnumerable<Expression> operands = methodCall.Arguments.SelectMany(argument =>
			argument is NewArrayExpression array ? array.Expressions : [argument]);

		string? sql = null;
		foreach (Expression operand in operands)
		{
			ThrowIfNotConcatenable(operand);
			string translated = TranslateExpression(operand, bindings, parameters);
			sql = sql is null ? translated : TranslateConcat(sql, translated);
		}

		return sql ?? "''";
	}

	/// <summary>
	/// Throws when a concatenated operand's SQL text would differ from its C# text: SQL formats booleans, dates,
	/// floating-point numbers, decimals, GUIDs and enums differently from <see cref="object.ToString"/>.
	/// </summary>
	private static void ThrowIfNotConcatenable(Expression operand)
	{
		Expression value = operand is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert
			&& operand.Type == typeof(object)
				? convert.Operand
				: operand;
		Type type = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
		bool exact = type == typeof(string) || type == typeof(char)
			|| (type.IsPrimitive && !type.IsEnum && type != typeof(bool) && type != typeof(float) && type != typeof(double)
				&& type != typeof(IntPtr) && type != typeof(UIntPtr));
		if (!exact)
		{
			throw new NotSupportedException(
				$"Concatenating a {type.Name} is not supported: SQL formats it differently from C#. Format it in C# first " +
				"or compare the value itself.");
		}
	}

	/// <summary>
	/// Translates a constant expression.
	/// </summary>
	protected virtual string TranslateConstantExpression(
		ConstantExpression constant,
		List<SqlParameter> parameters,
		ColumnBinding? targetColumn = null)
	{
		return TranslateConstantValue(constant.Value, parameters, targetColumn);
	}

	/// <summary>
	/// Emits a parameter placeholder for a compiled-query argument slot. The value is not known
	/// here; <see cref="CompiledDataQueryBase{TData, TResult}"/> fills it in at execution time.
	/// </summary>
	/// <remarks>
	/// An enum bound to a text column is stored under its name, as <see cref="CreateSqlParameter"/>
	/// does for a constant; here that conversion is deferred through the parameter's transform.
	/// </remarks>
	protected virtual string TranslateArgumentSlot(int slot, Type slotType, List<SqlParameter> parameters, ColumnBinding? targetColumn)
	{
		ArgumentNullException.ThrowIfNull(slotType);
		ArgumentNullException.ThrowIfNull(parameters);

		Type valueType = Nullable.GetUnderlyingType(slotType) ?? slotType;
		bool enumAsText = valueType.IsEnum && targetColumn is not null && IsStringSqlType(targetColumn.SqlTypeName);

		string paramName = NextParameterName(parameters);
		parameters.Add(new SqlParameter
		{
			Name = paramName,
			Type = enumAsText ? typeof(string) : valueType,
			ArgumentIndex = slot,
			ArgumentTransform = enumAsText ? arguments => arguments[slot]?.ToString() : null
		});

		return $"{ParameterPrefix}{paramName}";
	}

	/// <summary>
	/// Adds the parameter carrying a <c>LIKE</c> pattern. <paramref name="pattern"/> escapes the raw
	/// text and wraps it in wildcards; it is applied now to a constant, and at execution time to a
	/// compiled-query argument.
	/// </summary>
	/// <param name="valueExpr">The expression supplying the text to match.</param>
	/// <param name="pattern">Builds the final <c>LIKE</c> value from the raw text.</param>
	/// <param name="parameters">The parameter list to append to.</param>
	/// <returns>The parameter reference to splice into the SQL.</returns>
	protected string AddPatternParameter(Expression valueExpr, Func<string, string> pattern, List<SqlParameter> parameters)
	{
		ArgumentNullException.ThrowIfNull(valueExpr);
		ArgumentNullException.ThrowIfNull(pattern);
		ArgumentNullException.ThrowIfNull(parameters);

		string paramName = NextParameterName(parameters);

		if (DataQueryArgs.TryGetSlot(valueExpr, out int slot, out _))
		{
			parameters.Add(new SqlParameter
			{
				Name = paramName,
				Type = typeof(string),
				ArgumentIndex = slot,
				ArgumentTransform = arguments => pattern(arguments[slot]?.ToString() ?? string.Empty)
			});
		}
		else
		{
			object? value = ExtractConstantValue(valueExpr);
			parameters.Add(new SqlParameter { Name = paramName, Value = pattern(value?.ToString() ?? string.Empty) });
		}

		return $"{ParameterPrefix}{paramName}";
	}

	private string TranslateConstantValue(object? value, List<SqlParameter> parameters, ColumnBinding? targetColumn)
	{
		if (value is null)
		{
			return "NULL";
		}

		string paramName = NextParameterName(parameters);
		parameters.Add(CreateSqlParameter(paramName, value, targetColumn));
		return $"{ParameterPrefix}{paramName}";
	}

	private static (Expression Collection, Expression Item) GetCollectionContainsOperands(MethodCallExpression methodCall)
	{
		if (methodCall.Object != null && methodCall.Arguments.Count == 1)
		{
			return (methodCall.Object, methodCall.Arguments[0]);
		}

		if (methodCall.Object == null && methodCall.Arguments.Count == 2)
		{
			return (methodCall.Arguments[0], methodCall.Arguments[1]);
		}

		// C# 14 binds array.Contains(x) to MemoryExtensions.Contains(ReadOnlySpan<T>, T, IEqualityComparer<T>? = null)
		// when T is not IEquatable<T> (enums, Nullable<T>): the default comparer is the equality SQL applies.
		if (methodCall.Object == null
			&& methodCall.Arguments.Count == 3
			&& methodCall.Arguments[2] is ConstantExpression { Value: null })
		{
			return (methodCall.Arguments[0], methodCall.Arguments[1]);
		}

		throw new NotSupportedException("Unsupported Contains signature for collection translation.");
	}

	/// <summary>
	/// Gets the column/value expressions for string method translations.
	/// </summary>
	protected virtual (Expression ColumnExpression, Expression ValueExpression) GetStringMethodOperands(
		MethodCallExpression methodCall)
	{
		Expression objectExpr = methodCall.Object ?? throw new NotSupportedException("String methods must be instance calls.");
		Expression argumentExpr = methodCall.Arguments[0];

		Expression unwrappedObject = UnwrapConversion(objectExpr);
		Expression unwrappedArgument = UnwrapConversion(argumentExpr);

		if (IsEntityMemberExpression(unwrappedObject))
		{
			return (unwrappedObject, argumentExpr);
		}

		if (IsEntityMemberExpression(unwrappedArgument))
		{
			return (unwrappedArgument, objectExpr);
		}

		return (objectExpr, argumentExpr);
	}

	/// <summary>
	/// Extracts values from a constant enumerable expression for IN clause usage.
	/// </summary>
	protected virtual IReadOnlyList<object?> ExtractCollectionValues(Expression expression)
	{
		ArgumentNullException.ThrowIfNull(expression);
		if (DataQueryArgs.ContainsSlot(expression))
		{
			throw new NotSupportedException(
				"A compiled-query argument cannot supply the collection of an IN clause: the SQL text " +
				"depends on how many values there are. Build the query with the values, or query per value.");
		}

		return ExtractCollectionValuesInternal(UnwrapConversion(expression));
	}

	private IReadOnlyList<object?> ExtractCollectionValuesInternal(Expression expression)
	{
		return expression switch
		{
			ConstantExpression constant => ExtractEnumerableValues(constant.Value),
			MemberExpression member => ExtractEnumerableValues(ExtractValueFromMemberExpression(member)),
			NewArrayExpression newArray => newArray.Expressions.Select(ExtractConstantValue).ToList(),
			ListInitExpression listInit => listInit.Initializers
				.SelectMany(init => init.Arguments)
				.Select(ExtractConstantValue)
				.ToList(),
			MethodCallExpression methodCall when IsReadOnlySpanImplicitConversion(methodCall)
				=> ExtractCollectionValuesInternal(methodCall.Arguments[0]),
			MethodCallExpression methodCall when !ContainsEntityParameter(methodCall)
				=> ExtractEnumerableValues(EvaluateExpression(methodCall)),
			UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.Quote } unary
				=> ExtractCollectionValuesInternal(unary.Operand),
			_ => throw new NotSupportedException("Contains requires a constant enumerable collection expression.")
		};
	}

	private static bool IsReadOnlySpanImplicitConversion(MethodCallExpression methodCall)
	{
		return methodCall.Method.Name == "op_Implicit"
			&& methodCall.Method.ReturnType.IsGenericType
			&& methodCall.Method.ReturnType.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>)
			&& methodCall.Arguments.Count == 1;
	}

	private static object? EvaluateExpression(Expression expression)
	{
		try
		{
			UnaryExpression converted = Expression.Convert(expression, typeof(object));
			return Expression.Lambda<Func<object?>>(converted).Compile(preferInterpretation: true)();
		}
		catch (Exception exception)
		{
			throw new NotSupportedException("Contains requires a constant enumerable collection expression.", exception);
		}
	}

	private static bool ContainsEntityParameter(Expression expression)
		=> new ParameterExpressionVisitor().HasParameter(expression);

	private sealed class ParameterExpressionVisitor : ExpressionVisitor
	{
		private bool _hasParameter;

		public bool HasParameter(Expression expression)
		{
			_hasParameter = false;
			Visit(expression);
			return _hasParameter;
		}

		public override Expression? Visit(Expression? node)
		{
			if (node is ParameterExpression)
			{
				_hasParameter = true;
			}

			return base.Visit(node);
		}
	}

	/// <summary>
	/// Translates a conditional expression to SQL CASE WHEN using table bindings.
	/// </summary>
	protected virtual string TranslateConditionalExpression(
		ConditionalExpression conditional,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string test = TranslateBooleanOperand(conditional.Test, bindings, parameters);
		string ifTrue = TranslateExpression(conditional.IfTrue, bindings, parameters);
		string ifFalse = TranslateExpression(conditional.IfFalse, bindings, parameters);
		return $"(CASE WHEN {test} THEN {ifTrue} ELSE {ifFalse} END)";
	}

	/// <summary>
	/// Translates string.IsNullOrEmpty to SQL using table bindings.
	/// </summary>
	protected virtual string TranslateStringIsNullOrEmpty(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
		return $"({column} IS NULL OR {column} = '')";
	}

	/// <summary>
	/// Translates string.IsNullOrWhiteSpace to SQL using table bindings.
	/// </summary>
	protected virtual string TranslateStringIsNullOrWhiteSpace(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Arguments[0], bindings, parameters);
		return $"({column} IS NULL OR {TranslateTrim(column)} = '')";
	}

	[SuppressMessage("Performance", "CA1859:Use concrete types when possible for improved performance", Justification = "The branches return arrays and lists; the interface is the common type.")]
	private static IReadOnlyList<object?> ExtractEnumerableValues(object? value)
	{
		if (value == null)
		{
			return [];
		}

		if (value is string)
		{
			throw new NotSupportedException("A string value cannot be used as a collection for Contains translation. Use a List<string> or string[] instead.");
		}

		if (value is Collections.IEnumerable enumerable)
		{
			var list = new List<object?>();
			foreach (object? item in enumerable)
			{
				list.Add(item);
			}

			return list;
		}

		throw new NotSupportedException("Contains requires an enumerable collection value.");
	}

	private static Expression UnwrapConversion(Expression expression)
	{
		while (expression is UnaryExpression unary
			   && (unary.NodeType == ExpressionType.Convert || unary.NodeType == ExpressionType.Quote))
		{
			expression = unary.Operand;
		}

		return expression;
	}

	private static bool IsEntityMemberExpression(Expression expression)
		=> expression is MemberExpression { Expression: ParameterExpression };

	/// <summary>
	/// Translates string.ToLower to LOWER(column) using bindings.
	/// </summary>
	protected virtual string TranslateStringToLower(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		return $"LOWER({column})";
	}

	/// <summary>
	/// Translates string.ToUpper to UPPER(column) using bindings.
	/// </summary>
	protected virtual string TranslateStringToUpper(
		MethodCallExpression methodCall,
		IReadOnlyDictionary<ParameterExpression, TableBinding> bindings,
		List<SqlParameter> parameters)
	{
		string column = TranslateExpression(methodCall.Object!, bindings, parameters);
		return $"UPPER({column})";
	}

	/// <summary>
	/// Extracts a constant value from an expression.
	/// </summary>
	protected virtual object? ExtractConstantValue(Expression expression)
	{
		if (DataQueryArgs.ContainsSlot(expression))
		{
			throw new NotSupportedException(
				"A compiled-query argument cannot be used here. An argument slot stands for one scalar " +
				"value; it cannot supply a collection for an IN clause or a value the SQL text is built from.");
		}

		return expression switch
		{
			ConstantExpression constant => constant.Value,
			MemberExpression member => ExtractValueFromMemberExpression(member),
			UnaryExpression { NodeType: ExpressionType.Convert } unary => ExtractConstantValue(unary.Operand),
			_ when TryReadWithoutCompiling(expression, out object? read) => read,
			_ => Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile(preferInterpretation: true)()
		};
	}

	/// <summary>
	/// Extracts a value from a member expression (e.g., closure variable).
	/// </summary>
	protected virtual object? ExtractValueFromMemberExpression(MemberExpression member)
	{
		// Handle nested member access
		if (member.Expression is ConstantExpression constant)
		{
			object? container = constant.Value;
			if (container is null)
			{
				return null;
			}

			return member.Member switch
			{
				FieldInfo field => field.GetValue(container),
				PropertyInfo property => property.GetValue(container),
				_ => throw new NotSupportedException($"Member type '{member.Member.MemberType}' is not supported.")
			};
		}

		if (member.Expression is MemberExpression innerMember)
		{
			object? container = ExtractValueFromMemberExpression(innerMember);
			if (container is null)
			{
				return null;
			}

			return member.Member switch
			{
				FieldInfo field => field.GetValue(container),
				PropertyInfo property => property.GetValue(container),
				_ => throw new NotSupportedException($"Member type '{member.Member.MemberType}' is not supported.")
			};
		}

		// Static member
		if (member.Expression == null)
		{
			return member.Member switch
			{
				FieldInfo field => field.GetValue(null),
				PropertyInfo property => property.GetValue(null),
				_ => throw new NotSupportedException($"Member type '{member.Member.MemberType}' is not supported.")
			};
		}

		throw new NotSupportedException($"Cannot extract value from member expression: {member}");
	}

	/// <summary>
	/// Extracts a <see cref="StringComparison"/> argument from a method call, if present.
	/// </summary>
	protected static StringComparison? ExtractStringComparisonArgument(MethodCallExpression methodCall)
	{
		foreach (Expression argument in methodCall.Arguments)
		{
			if (argument.Type == typeof(StringComparison))
			{
				// Enum values in expression trees may be represented as Convert(Constant(int), EnumType).
				// ExtractConstantValue strips the Convert, returning the raw int, so we cast explicitly.
				Expression unwrapped = argument;
				while (unwrapped is UnaryExpression { NodeType: ExpressionType.Convert } conv)
				{
					unwrapped = conv.Operand;
				}

				if (unwrapped is ConstantExpression constant && constant.Value != null)
				{
					return (StringComparison)(int)Convert.ChangeType(constant.Value, typeof(int), CultureInfo.InvariantCulture);
				}

				// A comparison held in a variable or a field is evaluated; one computed from a column cannot be.
				if (TryEvaluateConstant(argument, out object? evaluated) && evaluated is StringComparison fromVariable)
				{
					return fromVariable;
				}

				throw new NotSupportedException(
					"The StringComparison of a string method must be a constant, a variable or a field, not a value read from a row.");
			}
		}
		return null;
	}

	/// <summary>
	/// Determines whether the specified <see cref="StringComparison"/> represents a case-insensitive comparison.
	/// </summary>
	protected static bool IsCaseInsensitive(StringComparison? comparison) =>
		comparison is StringComparison.OrdinalIgnoreCase
			or StringComparison.CurrentCultureIgnoreCase
			or StringComparison.InvariantCultureIgnoreCase;

	/// <summary>
	/// Gets the next parameter name for the statement being built.
	/// </summary>
	/// <remarks>
	/// The name is derived from the number of parameters collected so far, which makes it a pure function of
	/// the statement under construction. It previously came from a <see cref="ThreadStaticAttribute"/> counter
	/// shared by every builder instance on the thread — and the builders are singletons, so any nesting or
	/// recursion re-seeded the counter mid-statement and emitted duplicate parameter names.
	/// </remarks>
	/// <param name="parameters">The parameter list being accumulated for the current statement. Every caller
	/// appends the corresponding parameter immediately after obtaining a name.</param>
	protected static string NextParameterName(List<SqlParameter> parameters)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		return $"p{parameters.Count}";
	}
}
