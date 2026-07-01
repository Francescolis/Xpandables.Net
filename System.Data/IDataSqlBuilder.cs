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
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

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
	/// Applies the parameters to a <see cref="DbCommand"/>, setting all parameter metadata including type, direction, size, precision, and scale.
	/// </summary>
	/// <param name="command">The command to add parameters to.</param>
	/// <param name="dialect">The SQL dialect used for type mapping.</param>
	public void ApplyParameters(DbCommand command, SqlDialect dialect)
	{
		ArgumentNullException.ThrowIfNull(command);

		ISqlParameterTypeMapper typeMapper = SqlParameterTypeMapperFactory.GetMapper(dialect);

		foreach (SqlParameter param in Parameters)
		{
			DbParameter dbParam = command.CreateParameter();
			dbParam.ParameterName = param.Name;
			dbParam.Value = UnwrapParameterValue(param.Value) ?? DBNull.Value;

			// Apply direction (Input, Output, InputOutput, ReturnValue)
			dbParam.Direction = param.Direction;

			// Determine DbType
			if (param.Type is not null)
			{
				dbParam.DbType = typeMapper.MapClrTypeToDbType(param.Type);
			}
			else if (param.Value is not null)
			{
				Type valueType = param.Value.GetType();
				dbParam.DbType = typeMapper.MapClrTypeToDbType(valueType);
			}

			// Apply optional metadata only if explicitly set
			if (param.Size > 0)
			{
				dbParam.Size = param.Size;
			}

			if (param.Precision > 0)
			{
				dbParam.Precision = param.Precision;
			}

			if (param.Scale > 0)
			{
				dbParam.Scale = param.Scale;
			}

			command.Parameters.Add(dbParam);
		}
	}

	/// <summary>
	/// Unwraps a parameter value to an ADO.NET-compatible type.
	/// Handles enums (to underlying integer) and custom wrapper types
	/// such as strongly-typed IDs that implement <c>IPrimitive</c>.
	/// </summary>
	private static object? UnwrapParameterValue(object? value)
	{
		if (value is null or DBNull)
		{
			return value;
		}

		Type type = value.GetType();

		if (IsAdoNetCompatible(type))
		{
			return value;
		}

		Func<object, object>? unwrapper = s_unwrapperCache.GetOrAdd(type, static t => BuildUnwrapper(t));

		return unwrapper?.Invoke(value) ?? value;
	}

	[UnconditionalSuppressMessage("Trimming", "IL2070:DynamicallyAccessedMembers on Type.GetMethods",
		Justification = "Parameter wrapper types are expected to have public implicit conversion operators.")]
	private static Func<object, object>? BuildUnwrapper(Type t)
	{
		// Enum → underlying integer type
		if (t.IsEnum)
		{
			Type underlyingType = Enum.GetUnderlyingType(t);
			return v => Convert.ChangeType(v, underlyingType, CultureInfo.InvariantCulture);
		}

		// Implicit conversion to a known ADO.NET type (covers IPrimitive<T> types)
		foreach (MethodInfo method in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
		{
			if (method.Name == "op_Implicit"
				&& method.GetParameters() is [{ ParameterType: var paramType }]
				&& paramType == t
				&& IsAdoNetCompatible(method.ReturnType))
			{
				return v => method.Invoke(null, [v])!;
			}
		}

		// No unwrapping found
		return null;
	}

	private static bool IsAdoNetCompatible(Type type)
	{
		Type t = Nullable.GetUnderlyingType(type) ?? type;
		return t.IsPrimitive
			|| t == typeof(string)
			|| t == typeof(decimal)
			|| t == typeof(Guid)
			|| t == typeof(DateTime)
			|| t == typeof(DateTimeOffset)
			|| t == typeof(TimeSpan)
			|| t == typeof(byte[]);
	}

	private static readonly ConcurrentDictionary<Type, Func<object, object>?> s_unwrapperCache = new();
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
	/// Gets the parameter direction (Input, Output, InputOutput, or ReturnValue).
	/// Defaults to <see cref="ParameterDirection.Input"/>.
	/// </summary>
	public ParameterDirection Direction { get; init; } = ParameterDirection.Input;

	/// <summary>
	/// Gets the size of the parameter in bytes (for string or binary types).
	/// Defaults to 0, meaning the size is not limited or is inferred from the value.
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
/// Provides SQL Server (T-SQL) specific parameter type mapping.
/// </summary>
internal sealed class SqlServerParameterTypeMapper : ISqlParameterTypeMapper
{
	private static readonly Dictionary<Type, DbType> s_typeMap = new()
	{
		{ typeof(bool), DbType.Boolean },
		{ typeof(byte), DbType.Byte },
		{ typeof(sbyte), DbType.SByte },
		{ typeof(short), DbType.Int16 },
		{ typeof(ushort), DbType.UInt16 },
		{ typeof(int), DbType.Int32 },
		{ typeof(uint), DbType.UInt32 },
		{ typeof(long), DbType.Int64 },
		{ typeof(ulong), DbType.UInt64 },
		{ typeof(float), DbType.Single },
		{ typeof(double), DbType.Double },
		{ typeof(decimal), DbType.Decimal },
		{ typeof(string), DbType.String },
		{ typeof(char), DbType.StringFixedLength },
		{ typeof(byte[]), DbType.Binary },
		{ typeof(Guid), DbType.Guid },
		{ typeof(DateTime), DbType.DateTime2 },
		{ typeof(DateTimeOffset), DbType.DateTimeOffset },
		{ typeof(TimeSpan), DbType.Time },
	};

	public DbType MapClrTypeToDbType(Type? clrType)
	{
		if (clrType is null)
		{
			return DbType.Object;
		}

		Type t = Nullable.GetUnderlyingType(clrType) ?? clrType;

		if (t.IsEnum)
		{
			t = Enum.GetUnderlyingType(t);
		}

		return s_typeMap.TryGetValue(t, out DbType dbType) ? dbType : DbType.Object;
	}
}

/// <summary>
/// Provides PostgreSQL specific parameter type mapping.
/// </summary>
internal sealed class PostgreSqlParameterTypeMapper : ISqlParameterTypeMapper
{
	private static readonly Dictionary<Type, DbType> s_typeMap = new()
	{
		{ typeof(bool), DbType.Boolean },
		{ typeof(byte), DbType.Byte },
		{ typeof(sbyte), DbType.SByte },
		{ typeof(short), DbType.Int16 },
		{ typeof(ushort), DbType.UInt16 },
		{ typeof(int), DbType.Int32 },
		{ typeof(uint), DbType.UInt32 },
		{ typeof(long), DbType.Int64 },
		{ typeof(ulong), DbType.UInt64 },
		{ typeof(float), DbType.Single },
		{ typeof(double), DbType.Double },
		{ typeof(decimal), DbType.Decimal },
		{ typeof(string), DbType.String },
		{ typeof(char), DbType.StringFixedLength },
		{ typeof(byte[]), DbType.Binary },
		{ typeof(Guid), DbType.Guid },
		{ typeof(DateTime), DbType.DateTime },
		{ typeof(DateTimeOffset), DbType.DateTimeOffset },
		{ typeof(TimeSpan), DbType.Time },
	};

	public DbType MapClrTypeToDbType(Type? clrType)
	{
		if (clrType is null)
		{
			return DbType.Object;
		}

		Type t = Nullable.GetUnderlyingType(clrType) ?? clrType;

		if (t.IsEnum)
		{
			t = Enum.GetUnderlyingType(t);
		}

		return s_typeMap.TryGetValue(t, out DbType dbType) ? dbType : DbType.Object;
	}
}

/// <summary>
/// Provides MySQL specific parameter type mapping.
/// </summary>
internal sealed class MySqlParameterTypeMapper : ISqlParameterTypeMapper
{
	private static readonly Dictionary<Type, DbType> s_typeMap = new()
	{
		{ typeof(bool), DbType.Boolean },
		{ typeof(byte), DbType.Byte },
		{ typeof(sbyte), DbType.SByte },
		{ typeof(short), DbType.Int16 },
		{ typeof(ushort), DbType.UInt16 },
		{ typeof(int), DbType.Int32 },
		{ typeof(uint), DbType.UInt32 },
		{ typeof(long), DbType.Int64 },
		{ typeof(ulong), DbType.UInt64 },
		{ typeof(float), DbType.Single },
		{ typeof(double), DbType.Double },
		{ typeof(decimal), DbType.Decimal },
		{ typeof(string), DbType.String },
		{ typeof(char), DbType.StringFixedLength },
		{ typeof(byte[]), DbType.Binary },
		{ typeof(Guid), DbType.Guid },
		{ typeof(DateTime), DbType.DateTime },
		{ typeof(DateTimeOffset), DbType.DateTime },
		{ typeof(TimeSpan), DbType.Time },
	};

	public DbType MapClrTypeToDbType(Type? clrType)
	{
		if (clrType is null)
		{
			return DbType.Object;
		}

		Type t = Nullable.GetUnderlyingType(clrType) ?? clrType;

		if (t.IsEnum)
		{
			t = Enum.GetUnderlyingType(t);
		}

		return s_typeMap.TryGetValue(t, out DbType dbType) ? dbType : DbType.Object;
	}
}

/// <summary>
/// Provides Oracle Database (PL/SQL) specific parameter type mapping.
/// </summary>
internal sealed class OracleParameterTypeMapper : ISqlParameterTypeMapper
{
	private static readonly Dictionary<Type, DbType> s_typeMap = new()
	{
		{ typeof(bool), DbType.Boolean },
		{ typeof(byte), DbType.Byte },
		{ typeof(sbyte), DbType.SByte },
		{ typeof(short), DbType.Int16 },
		{ typeof(ushort), DbType.UInt16 },
		{ typeof(int), DbType.Int32 },
		{ typeof(uint), DbType.UInt32 },
		{ typeof(long), DbType.Int64 },
		{ typeof(ulong), DbType.UInt64 },
		{ typeof(float), DbType.Single },
		{ typeof(double), DbType.Double },
		{ typeof(decimal), DbType.Decimal },
		{ typeof(string), DbType.String },
		{ typeof(char), DbType.StringFixedLength },
		{ typeof(byte[]), DbType.Binary },
		{ typeof(Guid), DbType.String },
		{ typeof(DateTime), DbType.DateTime },
		{ typeof(DateTimeOffset), DbType.DateTimeOffset },
		{ typeof(TimeSpan), DbType.Decimal },
	};

	public DbType MapClrTypeToDbType(Type? clrType)
	{
		if (clrType is null)
		{
			return DbType.Object;
		}

		Type t = Nullable.GetUnderlyingType(clrType) ?? clrType;

		if (t.IsEnum)
		{
			t = Enum.GetUnderlyingType(t);
		}

		return s_typeMap.TryGetValue(t, out DbType dbType) ? dbType : DbType.Object;
	}
}

/// <summary>
/// Provides SQLite specific parameter type mapping.
/// </summary>
internal sealed class SQLiteParameterTypeMapper : ISqlParameterTypeMapper
{
	private static readonly Dictionary<Type, DbType> s_typeMap = new()
	{
		{ typeof(bool), DbType.Int32 },
		{ typeof(byte), DbType.Int32 },
		{ typeof(sbyte), DbType.Int32 },
		{ typeof(short), DbType.Int32 },
		{ typeof(ushort), DbType.Int32 },
		{ typeof(int), DbType.Int32 },
		{ typeof(uint), DbType.Int64 },
		{ typeof(long), DbType.Int64 },
		{ typeof(ulong), DbType.Decimal },
		{ typeof(float), DbType.Double },
		{ typeof(double), DbType.Double },
		{ typeof(decimal), DbType.Decimal },
		{ typeof(string), DbType.String },
		{ typeof(char), DbType.String },
		{ typeof(byte[]), DbType.Binary },
		{ typeof(Guid), DbType.String },
		{ typeof(DateTime), DbType.String },
		{ typeof(DateTimeOffset), DbType.String },
		{ typeof(TimeSpan), DbType.String },
	};

	public DbType MapClrTypeToDbType(Type? clrType)
	{
		if (clrType is null)
		{
			return DbType.Object;
		}

		Type t = Nullable.GetUnderlyingType(clrType) ?? clrType;

		if (t.IsEnum)
		{
			t = Enum.GetUnderlyingType(t);
		}

		return s_typeMap.TryGetValue(t, out DbType dbType) ? dbType : DbType.Object;
	}
}

/// <summary>
/// Factory for creating dialect-specific <see cref="ISqlParameterTypeMapper"/> instances.
/// </summary>
internal static class SqlParameterTypeMapperFactory
{
	private static readonly Dictionary<SqlDialect, ISqlParameterTypeMapper> s_mappers = new()
	{
		{ SqlDialect.SqlServer, new SqlServerParameterTypeMapper() },
		{ SqlDialect.PostgreSql, new PostgreSqlParameterTypeMapper() },
		{ SqlDialect.MySql, new MySqlParameterTypeMapper() },
		{ SqlDialect.Oracle, new OracleParameterTypeMapper() },
		{ SqlDialect.SQLite, new SQLiteParameterTypeMapper() },
	};

	/// <summary>
	/// Gets the type mapper for the specified dialect.
	/// </summary>
	/// <param name="dialect">The SQL dialect.</param>
	/// <returns>The corresponding <see cref="ISqlParameterTypeMapper"/> instance.</returns>
	public static ISqlParameterTypeMapper GetMapper(SqlDialect dialect)
	{
		return s_mappers.TryGetValue(dialect, out ISqlParameterTypeMapper? mapper)
			? mapper
			: new SqlServerParameterTypeMapper(); // Default to SQL Server
	}
}



/// <summary>
/// Defines a contract for building SQL queries from specifications and entity operations.
/// </summary>
/// <remarks>
/// <para>
/// Implementations of this interface translate <see cref="IDataSpecification{TEntity, TResult}"/>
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
	/// Builds a SELECT query from a query specification.
	/// </summary>
	/// <typeparam name="TEntity">The entity type to query.</typeparam>
	/// <typeparam name="TResult">The result type after projection.</typeparam>
	/// <param name="specification">The query specification.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildSelect<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataSpecification<TEntity, TResult> specification)
		where TEntity : class;

	/// <summary>
	/// Builds a COUNT query from a query specification.
	/// </summary>
	/// <typeparam name="TEntity">The entity type to query.</typeparam>
	/// <typeparam name="TResult">The result type (used for specification compatibility).</typeparam>
	/// <param name="specification">The query specification.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildCount<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity, TResult>(
		IDataSpecification<TEntity, TResult> specification)
		where TEntity : class;

	/// <summary>
	/// Builds an INSERT statement for a single entity.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="entity">The entity to insert.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildInsert<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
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
	SqlQueryResult BuildInsertWithIdentity<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TIdentity>(TData data)
		where TData : class;

	/// <summary>
	/// Builds an INSERT statement for multiple entities.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="entities">The entities to insert.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildInsertBatch<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		IEnumerable<TEntity> entities)
		where TEntity : class;

	/// <summary>
	/// Builds an UPDATE statement from a specification and updater.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="specification">The specification defining which entities to update.</param>
	/// <param name="updater">The updater defining the SET clauses.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildUpdate<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		IDataSpecification<TEntity, TEntity> specification,
		DataUpdater<TEntity> updater)
		where TEntity : class;

	/// <summary>
	/// Builds a DELETE statement from a specification.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <param name="specification">The specification defining which entities to delete.</param>
	/// <returns>The SQL query result with parameterized query.</returns>
	SqlQueryResult BuildDelete<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>(
		IDataSpecification<TEntity, TEntity> specification)
		where TEntity : class;
}
