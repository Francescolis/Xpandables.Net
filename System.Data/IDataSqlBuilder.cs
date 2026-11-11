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
using System.Collections.Frozen;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace System.Data;

/// <summary>
/// Represents the result of building a SQL query, containing the SQL text and parameters.
/// </summary>
/// <param name="Sql">The generated SQL query text.</param>
/// <param name="Parameters">The parameters to use with the query.</param>
public readonly record struct SqlQueryResult(string Sql, IReadOnlyList<SqlParameter> Parameters)
{
	/// <summary>
	/// Creates an empty result with no SQL and no parameters.
	/// </summary>
	public static SqlQueryResult Empty => new(string.Empty, []);

	/// <summary>
	/// Gets, for a client-evaluated selector over joined entities, the ordinal of the first column of each selector
	/// parameter, in parameter order (each parameter's columns run up to the next start, or to the last column).
	/// <see langword="null"/> for every other statement. The mapper uses it to read each entity from its own columns
	/// when joined tables share column names.
	/// </summary>
	public IReadOnlyList<int>? ProjectionLayout { get; init; }

	/// <summary>
	/// Gets, for an INSERT or an UPDATE by key that returns the columns the database generates, the index in
	/// <see cref="DataRecordMetadata.Columns"/> of each returned column, in the order the statement returns them (as the
	/// first row of a result set, or as its output parameters). <see langword="null"/> for every other statement.
	/// </summary>
	public IReadOnlyList<int>? GeneratedColumns { get; init; }

	/// <summary>
	/// Applies the parameters to a <see cref="DbCommand"/>, setting all parameter metadata including type, direction, size, precision, and scale.
	/// </summary>
	/// <param name="command">The command to add parameters to.</param>
	/// <param name="dialect">The SQL dialect used for type mapping.</param>
	public void ApplyParameters(DbCommand command, SqlDialect dialect) =>
		SqlParameterBinder.Apply(command, Parameters, dialect);
}

/// <summary>
/// Represents a SQL parameter with name, value, and optional metadata for database type mapping and parameter direction.
/// </summary>
/// <remarks>
/// <para>
/// This struct uses init-only properties to ensure immutability and provide optional metadata for advanced parameter configuration.
/// The <see cref="Name"/> property is required; all other properties are optional and default to sensible values.
/// </para>
/// <para>
/// When <see cref="Direction"/> is <see cref="ParameterDirection.Output"/>, <see cref="ParameterDirection.InputOutput"/>,
/// or <see cref="ParameterDirection.ReturnValue"/>, the parameter is configured as an output-style parameter
/// and the underlying <see cref="DbParameter"/> direction is set accordingly by <see cref="SqlQueryResult.ApplyParameters(DbCommand, SqlDialect)"/>.
/// </para>
/// </remarks>
public readonly record struct SqlParameter
{
	/// <summary>
	/// Initializes a new instance of the <see cref="SqlParameter"/> struct.
	/// </summary>
	public SqlParameter() { }

	/// <summary>
	/// Gets the parameter name (without dialect-specific prefix like @ or :).
	/// </summary>
	public required string Name { get; init; }

	/// <summary>
	/// Gets the parameter value.
	/// </summary>
	public object? Value { get; init; }

	/// <summary>
	/// Gets the CLR type for this parameter, used to determine the <see cref="DbType"/> if not explicitly set.
	/// If not provided, the type is inferred from <see cref="Value"/> at apply time.
	/// </summary>
	public Type? Type { get; init; }

	/// <summary>
	/// Gets the <see cref="System.Data.DbType"/> the parameter is bound with, before the one <see cref="Type"/> or the value
	/// implies: <see cref="System.Data.DbType.AnsiString"/> for a <c>varchar</c> column, for instance. <see langword="null"/> (the
	/// default) lets the type decide.
	/// </summary>
	public DbType? DbType { get; init; }

	/// <summary>
	/// Gets the parameter direction (Input, Output, InputOutput, or ReturnValue).
	/// Defaults to <see cref="ParameterDirection.Input"/>.
	/// </summary>
	public ParameterDirection Direction { get; init; } = ParameterDirection.Input;

	/// <summary>
	/// Gets the size of the parameter in bytes (for string or binary types).
	/// Defaults to 0, meaning the provider infers it from the value; on SQL Server a string of size 0 is bound with 4000 (8000 single-byte), or -1 (max) when longer, so one plan serves every length.
	/// </summary>
	public int Size { get; init; }

	/// <summary>
	/// Gets the decimal precision for numeric parameters.
	/// Defaults to 0, meaning precision is not explicitly set.
	/// </summary>
	public byte Precision { get; init; }

	/// <summary>
	/// Gets the decimal scale for numeric parameters.
	/// Defaults to 0, meaning scale is not explicitly set.
	/// </summary>
	public byte Scale { get; init; }

	/// <summary>
	/// Gets an action applied to the provider's parameter after every other setting: for what a <see cref="DbType"/>
	/// cannot express — an Oracle ref cursor (<c>p =&gt; ((OracleParameter)p).OracleDbType = OracleDbType.RefCursor</c>), a
	/// provider-specific type or option. The application references its provider; nothing is resolved by reflection.
	/// </summary>
	public Action<DbParameter>? Configure { get; init; }

	/// <summary>
	/// Gets the zero-based index of the compiled-query argument that supplies this parameter's value
	/// at execution time, or <c>-1</c> when <see cref="Value"/> is already final.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A parameter with an argument index is a placeholder: it is emitted when a query built with
	/// <see cref="DataQuery.Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})"/>
	/// references one of its <see cref="DataQueryArgs{T1}"/> slots. The placeholder is resolved by
	/// <see cref="CompiledDataQuery{TData, TArg, TResult}.Bind(TArg)"/>; applying it to a command
	/// before that throws, because the SQL would otherwise run with a <see langword="null"/> value.
	/// </para>
	/// </remarks>
	public int ArgumentIndex { get; init; } = -1;

	/// <summary>
	/// Gets the function that computes the parameter value from the bound arguments, when the
	/// argument is not used as-is: wrapping and escaping a <c>LIKE</c> pattern, rendering an enum
	/// under its name for a text column, or multiplying a page index by a page size.
	/// <see langword="null"/> when the value is the argument at <see cref="ArgumentIndex"/> itself.
	/// </summary>
	/// <remarks>Only meaningful when <see cref="ArgumentIndex"/> is not <c>-1</c>.</remarks>
	public Func<IReadOnlyList<object?>, object?>? ArgumentTransform { get; init; }

	/// <summary>
	/// Gets a value indicating whether this parameter is an unresolved compiled-query placeholder.
	/// </summary>
	public bool IsArgument => ArgumentIndex >= 0;

	/// <summary>
	/// Gets the kind of payload this parameter carries.
	/// </summary>
	/// <remarks>
	/// Defaults to <see cref="SqlParameterKind.Scalar"/>, in which case <see cref="Value"/> holds the
	/// payload and <see cref="TypeName"/>, <see cref="ElementType"/> and <see cref="Values"/> are ignored.
	/// </remarks>
	public SqlParameterKind Kind { get; init; } = SqlParameterKind.Scalar;

	/// <summary>
	/// Gets the provider-side type name for a table-valued parameter, such as the SQL Server
	/// user-defined table type <c>"dbo.IntList"</c>.
	/// </summary>
	/// <remarks>
	/// Required when <see cref="Kind"/> is <see cref="SqlParameterKind.TableValued"/>; ignored otherwise.
	/// </remarks>
	public string? TypeName { get; init; }

	/// <summary>
	/// Gets the declared CLR element type when <see cref="Kind"/> is not
	/// <see cref="SqlParameterKind.Scalar"/>.
	/// </summary>
	/// <remarks>
	/// Used only as a fallback for an all-null value set; otherwise the column or array element type is
	/// derived from the first non-null value after unwrapping, so that enums and strongly-typed IDs
	/// produce the underlying database type rather than the wrapper type.
	/// </remarks>
	public Type? ElementType { get; init; }

	/// <summary>
	/// Gets the element values when <see cref="Kind"/> is not <see cref="SqlParameterKind.Scalar"/>.
	/// </summary>
	/// <remarks>
	/// Deliberately a plain list rather than a materialised <see cref="DataTable"/> or provider array:
	/// it keeps <see cref="SqlQueryResult"/> provider-neutral and cheap to log, and only the binder needs
	/// the provider-specific shape.
	/// </remarks>
	public IReadOnlyList<object?>? Values { get; init; }

	/// <summary>
	/// Gets how the application configures a table-valued parameter on the provider's parameter, given the table type
	/// name (<see cref="TypeName"/>): Xpandables.Data does not reference the provider. Set from
	/// <see cref="DataSqlBuilderOptions.ConfigureTableValuedParameter"/>.
	/// </summary>
	public Action<DbParameter, string>? ConfigureTableValued { get; init; }
}

/// <summary>
/// Identifies how a <see cref="SqlParameter"/>'s payload is bound to the provider.
/// </summary>
public enum SqlParameterKind
{
	/// <summary>
	/// A single value carried in <see cref="SqlParameter.Value"/>.
	/// </summary>
	/// <remarks>
	/// This must remain the zero value: <see cref="SqlParameter"/> is a struct, so
	/// <c>default(SqlParameter)</c> bypasses the property initializer.
	/// </remarks>
	Scalar = 0,

	/// <summary>
	/// A set of values bound as a native provider array, as used by PostgreSQL's <c>= ANY(@p)</c>.
	/// </summary>
	Array = 1,

	/// <summary>
	/// A set of values bound as a SQL Server table-valued parameter of the user-defined table type named
	/// by <see cref="SqlParameter.TypeName"/>.
	/// </summary>
	TableValued = 2
}

/// <summary>
/// Provides dialect-aware mapping from CLR types to ADO.NET <see cref="DbType"/> values.
/// </summary>
public interface ISqlParameterTypeMapper
{
	/// <summary>
	/// Maps a CLR type to a <see cref="DbType"/> for the configured SQL dialect.
	/// </summary>
	/// <param name="clrType">The CLR type to map. Can be nullable.</param>
	/// <returns>The mapped <see cref="DbType"/>, or <see cref="DbType.Object"/> if no mapping is found.</returns>
	DbType MapClrTypeToDbType(Type? clrType);
}

/// <summary>
/// Maps CLR types to <see cref="DbType"/> values through a per-dialect table.
/// </summary>
/// <remarks>
/// The mapping logic is the same for every dialect; only the table differs, so one class serves them all
/// over a table per dialect.
/// </remarks>
/// <param name="typeMap">The dialect's CLR type to <see cref="DbType"/> table.</param>
internal sealed class SqlParameterTypeMapper(FrozenDictionary<Type, DbType> typeMap) : ISqlParameterTypeMapper
{
	/// <inheritdoc/>
	public DbType MapClrTypeToDbType(Type? clrType)
	{
		if (clrType is null)
		{
			return DbType.Object;
		}

		Type type = Nullable.GetUnderlyingType(clrType) ?? clrType;

		if (type.IsEnum)
		{
			type = Enum.GetUnderlyingType(type);
		}

		return typeMap.TryGetValue(type, out DbType dbType) ? dbType : DbType.Object;
	}
}

/// <summary>
/// Factory for the dialect-specific <see cref="ISqlParameterTypeMapper"/> instances.
/// </summary>
internal static class SqlParameterTypeMapperFactory
{
	/// <summary>SQL Server (T-SQL) parameter type mapping, and the fallback for an unknown dialect.</summary>
	private static readonly SqlParameterTypeMapper _sqlServer = new(FrozenDictionary.ToFrozenDictionary(
	[
		KeyValuePair.Create(typeof(bool), DbType.Boolean),
		KeyValuePair.Create(typeof(byte), DbType.Byte),
		KeyValuePair.Create(typeof(sbyte), DbType.SByte),
		KeyValuePair.Create(typeof(short), DbType.Int16),
		KeyValuePair.Create(typeof(ushort), DbType.UInt16),
		KeyValuePair.Create(typeof(int), DbType.Int32),
		KeyValuePair.Create(typeof(uint), DbType.UInt32),
		KeyValuePair.Create(typeof(long), DbType.Int64),
		KeyValuePair.Create(typeof(ulong), DbType.UInt64),
		KeyValuePair.Create(typeof(float), DbType.Single),
		KeyValuePair.Create(typeof(double), DbType.Double),
		KeyValuePair.Create(typeof(decimal), DbType.Decimal),
		KeyValuePair.Create(typeof(string), DbType.String),
		KeyValuePair.Create(typeof(char), DbType.StringFixedLength),
		KeyValuePair.Create(typeof(byte[]), DbType.Binary),
		KeyValuePair.Create(typeof(Guid), DbType.Guid),
		KeyValuePair.Create(typeof(DateTime), DbType.DateTime2),
		KeyValuePair.Create(typeof(DateTimeOffset), DbType.DateTimeOffset),
		KeyValuePair.Create(typeof(TimeSpan), DbType.Time),
		KeyValuePair.Create(typeof(DateOnly), DbType.Date),
		KeyValuePair.Create(typeof(TimeOnly), DbType.Time),
	]));

	/// <summary>PostgreSQL parameter type mapping.</summary>
	private static readonly SqlParameterTypeMapper _postgreSql = new(FrozenDictionary.ToFrozenDictionary(
	[
		KeyValuePair.Create(typeof(bool), DbType.Boolean),
		KeyValuePair.Create(typeof(byte), DbType.Byte),
		KeyValuePair.Create(typeof(sbyte), DbType.SByte),
		KeyValuePair.Create(typeof(short), DbType.Int16),
		KeyValuePair.Create(typeof(ushort), DbType.UInt16),
		KeyValuePair.Create(typeof(int), DbType.Int32),
		KeyValuePair.Create(typeof(uint), DbType.UInt32),
		KeyValuePair.Create(typeof(long), DbType.Int64),
		KeyValuePair.Create(typeof(ulong), DbType.UInt64),
		KeyValuePair.Create(typeof(float), DbType.Single),
		KeyValuePair.Create(typeof(double), DbType.Double),
		KeyValuePair.Create(typeof(decimal), DbType.Decimal),
		KeyValuePair.Create(typeof(string), DbType.String),
		KeyValuePair.Create(typeof(char), DbType.StringFixedLength),
		KeyValuePair.Create(typeof(byte[]), DbType.Binary),
		KeyValuePair.Create(typeof(Guid), DbType.Guid),
		KeyValuePair.Create(typeof(DateTime), DbType.DateTime),
		KeyValuePair.Create(typeof(DateTimeOffset), DbType.DateTimeOffset),
		KeyValuePair.Create(typeof(TimeSpan), DbType.Time),
		KeyValuePair.Create(typeof(DateOnly), DbType.Date),
		KeyValuePair.Create(typeof(TimeOnly), DbType.Time),
	]));

	/// <summary>MySQL parameter type mapping.</summary>
	private static readonly SqlParameterTypeMapper _mySql = new(FrozenDictionary.ToFrozenDictionary(
	[
		KeyValuePair.Create(typeof(bool), DbType.Boolean),
		KeyValuePair.Create(typeof(byte), DbType.Byte),
		KeyValuePair.Create(typeof(sbyte), DbType.SByte),
		KeyValuePair.Create(typeof(short), DbType.Int16),
		KeyValuePair.Create(typeof(ushort), DbType.UInt16),
		KeyValuePair.Create(typeof(int), DbType.Int32),
		KeyValuePair.Create(typeof(uint), DbType.UInt32),
		KeyValuePair.Create(typeof(long), DbType.Int64),
		KeyValuePair.Create(typeof(ulong), DbType.UInt64),
		KeyValuePair.Create(typeof(float), DbType.Single),
		KeyValuePair.Create(typeof(double), DbType.Double),
		KeyValuePair.Create(typeof(decimal), DbType.Decimal),
		KeyValuePair.Create(typeof(string), DbType.String),
		KeyValuePair.Create(typeof(char), DbType.StringFixedLength),
		KeyValuePair.Create(typeof(byte[]), DbType.Binary),
		KeyValuePair.Create(typeof(Guid), DbType.Guid),
		KeyValuePair.Create(typeof(DateTime), DbType.DateTime),
		KeyValuePair.Create(typeof(DateTimeOffset), DbType.DateTime),
		KeyValuePair.Create(typeof(TimeSpan), DbType.Time),
		KeyValuePair.Create(typeof(DateOnly), DbType.Date),
		KeyValuePair.Create(typeof(TimeOnly), DbType.Time),
	]));

	/// <summary>Oracle Database (PL/SQL) parameter type mapping.</summary>
	private static readonly SqlParameterTypeMapper _oracle = new(FrozenDictionary.ToFrozenDictionary(
	[
		KeyValuePair.Create(typeof(bool), DbType.Boolean),
		KeyValuePair.Create(typeof(byte), DbType.Byte),
		KeyValuePair.Create(typeof(sbyte), DbType.SByte),
		KeyValuePair.Create(typeof(short), DbType.Int16),
		KeyValuePair.Create(typeof(ushort), DbType.UInt16),
		KeyValuePair.Create(typeof(int), DbType.Int32),
		KeyValuePair.Create(typeof(uint), DbType.UInt32),
		KeyValuePair.Create(typeof(long), DbType.Int64),
		KeyValuePair.Create(typeof(ulong), DbType.UInt64),
		KeyValuePair.Create(typeof(float), DbType.Single),
		KeyValuePair.Create(typeof(double), DbType.Double),
		KeyValuePair.Create(typeof(decimal), DbType.Decimal),
		KeyValuePair.Create(typeof(string), DbType.String),
		KeyValuePair.Create(typeof(char), DbType.StringFixedLength),
		KeyValuePair.Create(typeof(byte[]), DbType.Binary),
		KeyValuePair.Create(typeof(Guid), DbType.Binary),
		KeyValuePair.Create(typeof(DateTime), DbType.DateTime),
		KeyValuePair.Create(typeof(DateTimeOffset), DbType.DateTimeOffset),
		KeyValuePair.Create(typeof(DateOnly), DbType.Date),
	]));

	/// <summary>SQLite parameter type mapping.</summary>
	private static readonly SqlParameterTypeMapper _sqlite = new(FrozenDictionary.ToFrozenDictionary(
	[
		KeyValuePair.Create(typeof(bool), DbType.Int32),
		KeyValuePair.Create(typeof(byte), DbType.Int32),
		KeyValuePair.Create(typeof(sbyte), DbType.Int32),
		KeyValuePair.Create(typeof(short), DbType.Int32),
		KeyValuePair.Create(typeof(ushort), DbType.Int32),
		KeyValuePair.Create(typeof(int), DbType.Int32),
		KeyValuePair.Create(typeof(uint), DbType.Int64),
		KeyValuePair.Create(typeof(long), DbType.Int64),
		KeyValuePair.Create(typeof(ulong), DbType.Decimal),
		KeyValuePair.Create(typeof(float), DbType.Double),
		KeyValuePair.Create(typeof(double), DbType.Double),
		KeyValuePair.Create(typeof(decimal), DbType.Decimal),
		KeyValuePair.Create(typeof(string), DbType.String),
		KeyValuePair.Create(typeof(char), DbType.String),
		KeyValuePair.Create(typeof(byte[]), DbType.Binary),
		KeyValuePair.Create(typeof(Guid), DbType.String),
		KeyValuePair.Create(typeof(DateTime), DbType.String),
		KeyValuePair.Create(typeof(DateTimeOffset), DbType.String),
		KeyValuePair.Create(typeof(TimeSpan), DbType.String),
		KeyValuePair.Create(typeof(DateOnly), DbType.Date),
		KeyValuePair.Create(typeof(TimeOnly), DbType.Time),
	]));

	/// <summary>
	/// Gets the type mapper for the specified dialect, falling back to SQL Server for an unknown one.
	/// </summary>
	/// <param name="dialect">The SQL dialect.</param>
	/// <returns>The corresponding <see cref="ISqlParameterTypeMapper"/> instance.</returns>
	public static ISqlParameterTypeMapper GetMapper(SqlDialect dialect) => dialect switch
	{
		SqlDialect.PostgreSql => _postgreSql,
		SqlDialect.MySql => _mySql,
		SqlDialect.Oracle => _oracle,
		SqlDialect.SQLite => _sqlite,
		_ => _sqlServer
	};
}

/// <summary>
/// Defines a contract for building SQL queries from queries and entity operations.
/// </summary>
/// <remarks>
/// <para>
/// Implementations of this interface translate <see cref="IDataQuery{TEntity, TResult}"/>
/// and entity operations into provider-specific SQL statements with parameterized queries.
/// </para>
/// <para>
/// The builder handles:
/// <list type="bullet">
/// <item>SELECT queries with filtering, ordering, and paging</item>
/// <item>INSERT statements for single and batch operations</item>
/// <item>UPDATE statements with SET clauses</item>
/// <item>DELETE statements with WHERE clauses</item>
/// </list>
/// </para>
/// </remarks>
public interface IDataSqlBuilder
{

	/// <summary>
	/// Gets the SQL dialect this builder targets.
	/// </summary>
	SqlDialect Dialect { get; }

	/// <summary>
	/// Builds a SELECT query from a query.
	/// </summary>
	/// <typeparam name="TEntity">The entity type to query.</typeparam>
	/// <typeparam name="TResult">The result type after projection.</typeparam>
	/// <param name="query">The query.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildSelect<TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class;

	/// <summary>
	/// Builds a SELECT query that returns at most <paramref name="limit"/> rows. A <c>Take</c> or <c>Top</c> of the
	/// query that is smaller wins. The default implementation ignores the limit.
	/// </summary>
	/// <typeparam name="TEntity">The entity type to query.</typeparam>
	/// <typeparam name="TResult">The result type after projection.</typeparam>
	/// <param name="query">The query.</param>
	/// <param name="limit">The maximum number of rows, or <see langword="null"/> for no limit.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildSelect<TEntity, TResult>(
		IDataQuery<TEntity, TResult> query,
		int? limit)
		where TEntity : class => BuildSelect(query);

	/// <summary>
	/// Builds a query returning <c>1</c> when the query matches at least one row and <c>0</c> otherwise, without
	/// counting the rows.
	/// </summary>
	/// <typeparam name="TEntity">The entity type to query.</typeparam>
	/// <typeparam name="TResult">The result type after projection.</typeparam>
	/// <param name="query">The query.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildExists<TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		SqlQueryResult select = BuildSelect(query);
		return select with { Sql = $"SELECT CASE WHEN EXISTS ({select.Sql}) THEN 1 ELSE 0 END" };
	}

	/// <summary>
	/// Builds a COUNT query from a query.
	/// </summary>
	/// <typeparam name="TEntity">The entity type to query.</typeparam>
	/// <typeparam name="TResult">The result type (used for query compatibility).</typeparam>
	/// <param name="query">The query.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildCount<TEntity, TResult>(
		IDataQuery<TEntity, TResult> query)
		where TEntity : class;

	/// <summary>
	/// Builds an INSERT statement for a single entity.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="entity">The entity to insert.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildInsert<TEntity>(
		TEntity entity)
		where TEntity : class;

	/// <summary>
	/// Builds a SQL insert statement for the specified data and returns a query result that retrieves the generated
	/// identity value.
	/// </summary>
	/// <typeparam name="TData">The type of the data to insert. Must be a reference type with public properties.</typeparam>
	/// <typeparam name="TIdentity">The type of the identity value to be returned. Can be any type (struct or reference) supported by the backing data store.</typeparam>
	/// <param name="data">The data instance to insert into the database. Cannot be null.</param>
	/// <returns>A SqlQueryResult representing the insert statement and the retrieval of the generated identity value.</returns>
	SqlQueryResult BuildInsertWithIdentity<TData, TIdentity>(TData data)
		where TData : class;

	/// <summary>
	/// Builds an INSERT statement for multiple entities.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="entities">The entities to insert.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildInsertBatch<TEntity>(
		IEnumerable<TEntity> entities)
		where TEntity : class;

	/// <summary>
	/// Builds one statement that inserts each entity or updates the row that has its conflict key: the entity's key, or the
	/// properties <paramref name="conflictKey"/> selects. The default implementation throws.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="entities">The entities.</param>
	/// <param name="conflictKey">Selects the unique properties a row is matched on (<c>x =&gt; x.Code</c>,
	/// <c>x =&gt; new { x.Tenant, x.Code }</c>), or <see langword="null"/> for the entity's key.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	/// <exception cref="NotSupportedException">The builder writes no upserts.</exception>
	SqlQueryResult BuildUpsert<TEntity>(IReadOnlyList<TEntity> entities, LambdaExpression? conflictKey = null)
		where TEntity : class =>
		throw new NotSupportedException($"{GetType().Name} does not write upserts.");

	/// <summary>
	/// Builds an UPDATE statement from a query and updater.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="query">The query defining which entities to update.</param>
	/// <param name="updater">The updater defining the SET clauses.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	/// <remarks>The statement is written from the query's predicate only (no predicate: every row).</remarks>
	/// <exception cref="NotSupportedException">The query has a join, <c>Skip</c>, <c>Take</c>, <c>Top</c>, an ordering, a
	/// grouping, <c>Having</c> or <c>Distinct</c>: the statement would reach rows the query excludes. Select the keys with
	/// the query, then filter on them.</exception>
	SqlQueryResult BuildUpdate<TEntity>(
		IDataQuery<TEntity, TEntity> query,
		DataUpdater<TEntity> updater)
		where TEntity : class;

	/// <summary>
	/// Builds a DELETE statement from a query.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="query">The query defining which entities to delete.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	/// <remarks>The statement is written from the query's predicate only (no predicate: every row).</remarks>
	/// <exception cref="NotSupportedException">The query has a join, <c>Skip</c>, <c>Take</c>, <c>Top</c>, an ordering, a
	/// grouping, <c>Having</c> or <c>Distinct</c>: the statement would reach rows the query excludes. Select the keys with
	/// the query, then filter on them.</exception>
	SqlQueryResult BuildDelete<TEntity>(
		IDataQuery<TEntity, TEntity> query)
		where TEntity : class;

	/// <summary>
	/// Builds the UPDATE of one entity by its key: every mapped column that is not a key, not generated by the database
	/// and not a concurrency token is written; each <c>[ConcurrencyCheck]</c> version is incremented; the row is matched
	/// by every key and every concurrency token (<c>[Timestamp]</c>, <c>[ConcurrencyCheck]</c>) the entity holds.
	/// </summary>
	/// <typeparam name="TEntity">The data record type.</typeparam>
	/// <param name="entity">The entity.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	/// <exception cref="InvalidOperationException">The record has no key, or nothing to update.</exception>
	SqlQueryResult BuildUpdateByKey<TEntity>(TEntity entity)
		where TEntity : class;

	/// <summary>
	/// Builds the DELETE of one entity by its key, matched by every key and every concurrency token the entity holds.
	/// </summary>
	/// <typeparam name="TEntity">The data record type.</typeparam>
	/// <param name="entity">The entity.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	/// <exception cref="InvalidOperationException">The record has no key.</exception>
	SqlQueryResult BuildDeleteByKey<TEntity>(TEntity entity)
		where TEntity : class;
}
