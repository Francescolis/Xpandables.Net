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
/// Configuration options governing how <see cref="DataSqlBuilder"/> translates queries to SQL.
/// </summary>
/// <remarks>
/// <para>
/// Register via <c>AddXDataSqlBuilderOptions(options => { ... })</c> or
/// <c>services.Configure&lt;DataSqlBuilderOptions&gt;(options => { ... })</c>.
/// </para>
/// <para>
/// The builders are registered as singletons, so these options are read once at construction and are
/// expected to be immutable after application startup.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// services.AddXDataSqlBuilderOptions(options =>
/// {
///     options.NullSemantics = NullSemantics.CSharp;
///     options.TableTypeNames[typeof(int)] = "dbo.IntList";
/// });
/// </code>
/// </example>
public sealed class DataSqlBuilderOptions
{
	/// <summary>
	/// Gets the immutable fallback used by builders constructed without explicit options.
	/// </summary>
	internal static DataSqlBuilderOptions Default { get; } = new();

	/// <summary>Returns why <paramref name="options"/> is invalid, or <see langword="null"/>.</summary>
	internal static string? Validate(DataSqlBuilderOptions options) =>
		options.CollectionParameterThreshold <= 0
			? $"{nameof(CollectionParameterThreshold)} must be greater than zero (was {options.CollectionParameterThreshold})."
			: options.InClauseBatchSize is <= 0
				? $"{nameof(InClauseBatchSize)} must be greater than zero when set (was {options.InClauseBatchSize})."
				: null;

	/// <summary>
	/// Gets or sets how <c>==</c> and <c>!=</c> treat NULL. Defaults to <see cref="NullSemantics.Relational"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// With <see cref="NullSemantics.Relational"/>, <c>a != b</c> translates to <c>(a &lt;&gt; b)</c>, which SQL's
	/// three-valued logic evaluates to <c>NULL</c> — and therefore excludes — whenever either side is <c>NULL</c>.
	/// </para>
	/// <para>
	/// With <see cref="NullSemantics.CSharp"/>, comparisons between nullable columns — and between a nullable column and a
	/// non-null value — are expanded so that <c>NULL</c> behaves as C# does. This matches Entity Framework Core's default
	/// behaviour. The expansion applies uniformly to <c>WHERE</c>, <c>HAVING</c> and <c>JOIN ... ON</c>, so it can change
	/// join cardinality, not only filter results; the expanded predicate is also longer and less SARGable.
	/// </para>
	/// </remarks>
	public NullSemantics NullSemantics { get; set; }

	/// <summary>
	/// Gets or sets whether large <c>Contains</c> sets may be bound as a single table-valued or array
	/// parameter instead of one scalar parameter per element.
	/// </summary>
	/// <remarks>
	/// Defaults to <see langword="true"/>. Set to <see langword="false"/> to always emit inline
	/// <c>IN</c> lists, batched at the dialect's limit.
	/// </remarks>
	public bool UseCollectionParameters { get; set; } = true;

	/// <summary>
	/// Gets or sets the element count at or above which a set is considered for a table-valued or array
	/// parameter. Defaults to <c>200</c>.
	/// </summary>
	/// <remarks>
	/// Below the threshold the set is always expanded into an inline <c>IN</c> list, which avoids
	/// requiring a user-defined table type for the common small case.
	/// </remarks>
	public int CollectionParameterThreshold { get; set; } = 200;

	/// <summary>
	/// Gets the map from CLR element type to the SQL Server user-defined table type used by the
	/// automatic threshold path.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Empty by default. A SQL Server table-valued parameter requires a table type that already exists in
	/// the database and is bound to exactly one column type — there is no polymorphic table type, and this
	/// library never creates one. Registering an entry here is the caller's assertion that the DDL has
	/// been deployed:
	/// </para>
	/// <code>
	/// CREATE TYPE dbo.IntList AS TABLE (Value int NOT NULL PRIMARY KEY);
	/// GRANT EXECUTE ON TYPE::dbo.IntList TO [app_user];
	/// </code>
	/// <para>
	/// When the element type is absent from this map, SQL Server falls back to chunked <c>IN</c> lists.
	/// PostgreSQL ignores this map entirely: an array is a wire-level construct there, so the automatic
	/// path needs no schema object.
	/// </para>
	/// </remarks>
	public IDictionary<Type, string> TableTypeNames { get; } = new Dictionary<Type, string>();

	/// <summary>
	/// Gets or sets how a SQL Server table-valued parameter is configured on the provider's parameter. Xpandables.Data
	/// does not reference the provider, so the application, which does, sets the table type name and the structured
	/// type: <c>(parameter, typeName) =&gt; { var p = (SqlParameter)parameter; p.TypeName = typeName; p.SqlDbType = SqlDbType.Structured; }</c>.
	/// </summary>
	/// <remarks>Without it, a set that resolves to a table type (<see cref="TableTypeNames"/>,
	/// <see cref="SqlFunctions.InTable{T}"/>) throws <see cref="NotSupportedException"/> when the SQL is built; set
	/// <see cref="UseCollectionParameters"/> to <see langword="false"/> for chunked <c>IN</c> lists instead.</remarks>
	public Action<System.Data.Common.DbParameter, string>? ConfigureTableValuedParameter { get; set; }

	/// <summary>
	/// Gets or sets an upper bound on the number of values placed in a single <c>IN</c> list.
	/// </summary>
	/// <remarks>
	/// When <see langword="null"/> (default), the dialect's own limit is used. A value set here is applied
	/// as a minimum against the dialect limit, so it can lower the batch size but never raise it past a
	/// hard provider ceiling such as Oracle's ORA-01795.
	/// </remarks>
	public int? InClauseBatchSize { get; set; }

	/// <summary>
	/// Gets or sets whether <c>Skip</c> and <c>Take</c> are accepted without <c>OrderBy</c>. Defaults to
	/// <see langword="false"/>: without an ordering the database returns rows in any order, so pages overlap and miss rows,
	/// and building such a SELECT throws <see cref="InvalidOperationException"/>. <c>Top</c> takes any rows by design and is
	/// always accepted.
	/// </summary>
	public bool AllowUnorderedPaging { get; set; }
}

/// <summary>Validates <see cref="DataSqlBuilderOptions"/> when the options are resolved from the container.</summary>
internal sealed class DataSqlBuilderOptionsValidator : Microsoft.Extensions.Options.IValidateOptions<DataSqlBuilderOptions>
{
	public Microsoft.Extensions.Options.ValidateOptionsResult Validate(string? name, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);
		return DataSqlBuilderOptions.Validate(options) is { } error
			? Microsoft.Extensions.Options.ValidateOptionsResult.Fail(error)
			: Microsoft.Extensions.Options.ValidateOptionsResult.Success;
	}
}
