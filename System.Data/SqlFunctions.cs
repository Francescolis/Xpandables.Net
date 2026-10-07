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
/// Provides SQL aggregate function markers for use in <see cref="DataQuery"/> selector expressions.
/// These methods are never executed at runtime; they are translated to SQL aggregate functions
/// by <see cref="DataSqlBuilder"/>.
/// </summary>
/// <example>
/// <code>
/// var spec = DataQuery.For&lt;OrderData&gt;()
///     .GroupBy(o =&gt; o.Status)
///     .Select(o =&gt; new
///     {
///         Status = o.Status,
///         Total = SqlFunctions.Count(),
///         MaxAmount = SqlFunctions.Max(o.Amount)
///     });
/// </code>
/// </example>
public static class SqlFunctions
{
	private const string s_markerMethodError =
		"This method is a SQL translation marker and must only be used inside DataQuery selector expressions. " +
		"It cannot be invoked directly.";

	/// <summary>
	/// Translates to SQL <c>COUNT(*)</c>.
	/// </summary>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static int Count() => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>COUNT(column)</c>.
	/// </summary>
	/// <typeparam name="T">The type of the column expression.</typeparam>
	/// <param name="column">The column expression to count (non-null values).</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static int Count<T>(T column) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>COUNT(DISTINCT column)</c>.
	/// </summary>
	/// <typeparam name="T">The type of the column expression.</typeparam>
	/// <param name="column">The column expression to count distinct values of.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static int CountDistinct<T>(T column) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>SUM(column)</c>.
	/// </summary>
	/// <typeparam name="T">The numeric type of the column expression.</typeparam>
	/// <param name="column">The column expression to sum.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static T Sum<T>(T column) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>AVG(column)</c>.
	/// </summary>
	/// <typeparam name="T">The numeric type of the column expression.</typeparam>
	/// <param name="column">The column expression to average.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static T Avg<T>(T column) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>MIN(column)</c>.
	/// </summary>
	/// <typeparam name="T">The type of the column expression.</typeparam>
	/// <param name="column">The column expression to find the minimum of.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static T Min<T>(T column) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>MAX(column)</c>.
	/// </summary>
	/// <typeparam name="T">The type of the column expression.</typeparam>
	/// <param name="column">The column expression to find the maximum of.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static T Max<T>(T column) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>column LIKE pattern</c>.
	/// </summary>
	/// <param name="column">The column expression to match.</param>
	/// <param name="pattern">The LIKE pattern, with <c>%</c> and <c>_</c> wildcards. Bound as a parameter.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <remarks>
	/// Unlike <see cref="string.Contains(string)"/> and friends, the pattern is passed through verbatim:
	/// wildcards are the caller's to place, and are not escaped. Use
	/// <see cref="Like(string, string, string)"/> when the pattern contains literal wildcards.
	/// </remarks>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool Like(string column, string pattern) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>column LIKE pattern ESCAPE escape</c>.
	/// </summary>
	/// <param name="column">The column expression to match.</param>
	/// <param name="pattern">The LIKE pattern. Bound as a parameter.</param>
	/// <param name="escape">The single-character escape sequence. Emitted as a SQL literal, so it must
	/// be a constant and must not originate from untrusted input.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool Like(string column, string pattern, string escape) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>column NOT LIKE pattern</c>.
	/// </summary>
	/// <param name="column">The column expression to match.</param>
	/// <param name="pattern">The LIKE pattern. Bound as a parameter.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool NotLike(string column, string pattern) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>column BETWEEN low AND high</c> (both bounds inclusive).
	/// </summary>
	/// <typeparam name="T">The type of the column expression.</typeparam>
	/// <param name="column">The column expression to test.</param>
	/// <param name="low">The inclusive lower bound.</param>
	/// <param name="high">The inclusive upper bound.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool Between<T>(T column, T low, T high) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>column IN (...)</c>.
	/// </summary>
	/// <typeparam name="T">The element type.</typeparam>
	/// <param name="column">The column expression to test.</param>
	/// <param name="values">The values to test against.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <remarks>
	/// Equivalent to <c>values.Contains(column)</c>, with the same batching behaviour, but reads in the
	/// order the SQL does.
	/// </remarks>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool In<T>(T column, IEnumerable<T> values) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to a set membership test bound as a SQL Server table-valued parameter of the named
	/// user-defined table type.
	/// </summary>
	/// <typeparam name="T">The element type.</typeparam>
	/// <param name="column">The column expression to test.</param>
	/// <param name="values">The values to test against.</param>
	/// <param name="tableTypeName">
	/// A pre-existing SQL Server user-defined table type, for example <c>"dbo.IntList"</c>. The type must
	/// already exist in the database and expose a single column matching <typeparamref name="T"/>; this
	/// library never creates it. The name is emitted into the parameter metadata, not the SQL text.
	/// </param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <remarks>
	/// Supported on SQL Server. PostgreSQL honours the call by binding a native array instead, since it
	/// achieves the same result without a schema object. Every other dialect throws
	/// <see cref="NotSupportedException"/> during translation.
	/// </remarks>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool InTable<T>(T column, IEnumerable<T> values, string tableTypeName) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to a set membership test bound as a native provider array
	/// (PostgreSQL <c>column = ANY(@p)</c>).
	/// </summary>
	/// <typeparam name="T">The element type.</typeparam>
	/// <param name="column">The column expression to test.</param>
	/// <param name="values">The values to test against.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <remarks>
	/// Supported on PostgreSQL. Every other dialect throws <see cref="NotSupportedException"/> during
	/// translation.
	/// </remarks>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool InArray<T>(T column, IEnumerable<T> values) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to SQL <c>EXISTS (subquery)</c>.
	/// </summary>
	/// <param name="subquery">The raw SQL subquery, without the surrounding <c>EXISTS (...)</c>.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <remarks>
	/// <strong>SQL Injection Warning:</strong> the subquery is inserted into the generated SQL verbatim
	/// and without parameterization, exactly like <see cref="IDataQuery{TData, TResult}.Source"/>.
	/// Callers must ensure it is a constant and does not originate from untrusted input. Correlate it
	/// with the outer query using the table aliases the builder assigns (<c>t0</c> for the base entity,
	/// <c>t1</c>, <c>t2</c>, ... for joins in declaration order).
	/// </remarks>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static bool Exists(string subquery) => throw new InvalidOperationException(s_markerMethodError);

	/// <summary>
	/// Translates to the scalar subquery <c>COALESCE((SELECT ...), fallback)</c>: the value of the subquery's row, or
	/// <paramref name="fallback"/> when it has none or its value is <c>NULL</c>.
	/// </summary>
	/// <typeparam name="TData">The subquery's data type.</typeparam>
	/// <typeparam name="T">The value's type.</typeparam>
	/// <param name="subquery">A query of one column and at most one row — an aggregate such as
	/// <c>Select(e =&gt; SqlFunctions.Max(e.Version))</c>; a second row is the database's error. Built with the outer
	/// query: its values are parameters of the same statement. Capture it in a variable: it is then read without compiling.</param>
	/// <param name="fallback">The value when the subquery has none.</param>
	/// <returns>This method is never executed; it serves as a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always thrown if called directly.</exception>
	public static T Scalar<TData, T>(IDataQuery<TData, T> subquery, T fallback)
		where TData : class => throw new InvalidOperationException(s_markerMethodError);
}
