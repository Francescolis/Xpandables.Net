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
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;

namespace System.Data;

/// <summary>
/// Binds <see cref="SqlParameter"/> values onto a <see cref="DbCommand"/>.
/// </summary>
/// <remarks>
/// <see cref="SqlQueryResult.ApplyParameters(DbCommand, SqlDialect)"/> and the repository's raw-SQL
/// overloads both bind through this one implementation, so an enum or a data value
/// (<see cref="DataValueAttribute"/>) is unwrapped to the same primitive whichever path binds it.
/// </remarks>
internal static class SqlParameterBinder
{

	/// <summary>
	/// Adds a parameter to <paramref name="command"/> for each entry in <paramref name="parameters"/>,
	/// carrying direction, type, size, precision and scale.
	/// </summary>
	/// <param name="command">The command to add parameters to.</param>
	/// <param name="parameters">The parameters to bind.</param>
	/// <param name="dialect">The dialect that decides how a CLR type maps to a <see cref="DbType"/>.</param>
	public static void Apply(DbCommand command, IReadOnlyList<SqlParameter> parameters, SqlDialect dialect)
	{
		ArgumentNullException.ThrowIfNull(command);
		Apply(new CommandTarget(command), parameters, dialect);
	}

	/// <summary>Adds the parameters to a command of a <see cref="DbBatch"/>, as <see cref="Apply(DbCommand, IReadOnlyList{SqlParameter}, SqlDialect)"/> does to a command.</summary>
	public static void Apply(DbBatchCommand command, IReadOnlyList<SqlParameter> parameters, SqlDialect dialect)
	{
		ArgumentNullException.ThrowIfNull(command);
		Apply(new BatchCommandTarget(command), parameters, dialect);
	}

	// What receives the parameters: a command or a batch command, without a delegate or a box per call.
	private interface IParameterTarget
	{
		DbParameter CreateParameter();

		void Add(DbParameter parameter);
	}

	private readonly struct CommandTarget(DbCommand command) : IParameterTarget
	{
		public DbParameter CreateParameter() => command.CreateParameter();

		public void Add(DbParameter parameter) => command.Parameters.Add(parameter);
	}

	private readonly struct BatchCommandTarget(DbBatchCommand command) : IParameterTarget
	{
		public DbParameter CreateParameter() => command.CreateParameter();

		public void Add(DbParameter parameter) => command.Parameters.Add(parameter);
	}

	private static void Apply<TTarget>(TTarget target, IReadOnlyList<SqlParameter> parameters, SqlDialect dialect)
		where TTarget : struct, IParameterTarget
	{
		if (parameters.Count == 0)
		{
			return;
		}

		ISqlParameterTypeMapper typeMapper = SqlParameterTypeMapperFactory.GetMapper(dialect);

		// The parameters are read in place when the list is an array or a List<T> (a parameter is a 96-byte struct).
		ReadOnlySpan<SqlParameter> span = parameters switch
		{
			SqlParameter[] array => array,
			List<SqlParameter> list => CollectionsMarshal.AsSpan(list),
			_ => default,
		};

		if (span.IsEmpty)
		{
			for (int i = 0; i < parameters.Count; i++)
			{
				Apply(target, parameters[i], dialect, typeMapper);
			}

			return;
		}

		foreach (ref readonly SqlParameter param in span)
		{
			Apply(target, param, dialect, typeMapper);
		}
	}

	private static void Apply<TTarget>(TTarget target, in SqlParameter param, SqlDialect dialect, ISqlParameterTypeMapper typeMapper)
		where TTarget : struct, IParameterTarget
	{
		if (param.IsArgument)
		{
			throw new InvalidOperationException(
				$"Parameter '{param.Name}' is a compiled-query placeholder for argument {param.ArgumentIndex} " +
				"and has no value. Bind the compiled query with its arguments before executing it.");
		}

		DbParameter dbParam = target.CreateParameter();
		dbParam.ParameterName = param.Name;

		// Apply direction (Input, Output, InputOutput, ReturnValue)
		dbParam.Direction = param.Direction;

		if (param.Kind is not SqlParameterKind.Scalar)
		{
			// Collection payloads bypass UnwrapValue, DbType, Size, Precision and Scale entirely.
			// Setting DbType here would clobber SqlDbType.Structured on SqlClient — its setter
			// rewrites the internal metatype — and would defeat Npgsql's array inference, which
			// only runs when nothing has been set.
			ApplyCollection(dbParam, param);
			param.Configure?.Invoke(dbParam);
			target.Add(dbParam);
			return;
		}

		// The value's type is read once: it decides the unwrapping and, without a declared type, the DbType.
		object value = UnwrapValue(param.Value, out Type? valueType) ?? DBNull.Value;

		dbParam.Value = dialect == SqlDialect.Oracle ? OracleValue(value) : value;

		// An explicit DbType first, then the declared type, then the value's. ODP.NET binds INTERVAL DAY TO SECOND from a
		// TimeSpan only when no DbType is set: no DbType names it, a null of the type included.
		DbType? dbType = param.DbType
			?? (dialect == SqlDialect.Oracle && IsInterval(param.Type ?? valueType) ? null
				: param.Type is not null ? typeMapper.MapClrTypeToDbType(param.Type)
				: valueType is not null ? typeMapper.MapClrTypeToDbType(valueType)
				: null);
		if (dbType is DbType known)
		{
			dbParam.DbType = known;
		}

		// Npgsql maps DbType.DateTime to timestamptz, which accepts only UTC values, and DbType.DateTime2 to timestamp,
		// which rejects them: the kind of the value decides.
		if (dialect == SqlDialect.PostgreSql && dbParam.Value is DateTime { Kind: not DateTimeKind.Utc } && dbParam.DbType == DbType.DateTime)
		{
			dbParam.DbType = DbType.DateTime2;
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

		// SQL Server caches a plan per parameter size: a string gets its type's longest in-row size, 4000 (8000 single-byte),
		// or -1 (max) beyond it, so the plans do not multiply with the lengths of the values.
		if (dialect == SqlDialect.SqlServer && param.Size == 0 && dbParam.Value is string text)
		{
			int limit = dbParam.DbType is DbType.AnsiString or DbType.AnsiStringFixedLength ? 8000 : 4000;
			dbParam.Size = text.Length <= limit ? limit : -1;
		}

		param.Configure?.Invoke(dbParam);
		target.Add(dbParam);
	}

	/// <summary>Whether ODP.NET types the parameter itself: a <see cref="TimeSpan"/> or <see cref="TimeOnly"/>, nullable or not.</summary>
	private static bool IsInterval(Type? type) =>
		type is not null && (Nullable.GetUnderlyingType(type) ?? type) is var underlying && (underlying == typeof(TimeSpan) || underlying == typeof(TimeOnly));

	/// <summary>
	/// The value ODP.NET binds: it has no <see cref="Guid"/> (RAW(16) holds <see cref="Guid.ToByteArray()"/>, which the reader
	/// turns back into the Guid), binds a <see cref="DateOnly"/> as the DATE at midnight, and a <see cref="TimeOnly"/> as the
	/// INTERVAL DAY TO SECOND a <see cref="TimeSpan"/> binds to.
	/// </summary>
	private static object OracleValue(object value) => value switch
	{
		Guid guid => guid.ToByteArray(),
		DateOnly date => date.ToDateTime(TimeOnly.MinValue),
		TimeOnly time => time.ToTimeSpan(),
		_ => value,
	};

	/// <summary>
	/// Binds a set-valued parameter as a provider array or a table-valued parameter.
	/// </summary>
	private static void ApplyCollection(DbParameter dbParam, in SqlParameter param)
	{
		IReadOnlyList<object?> values = param.Values
			?? throw new InvalidOperationException(
				$"Parameter '{param.Name}' has Kind '{param.Kind}' but no Values.");

		switch (param.Kind)
		{
			case SqlParameterKind.Array:
				dbParam.Value = BuildTypedArray(values, ResolveElementType(values, param.ElementType, param.Name));
				return;

			case SqlParameterKind.TableValued:
				ApplyTableValued(dbParam, param, values);
				return;

			default:
				throw new NotSupportedException($"Parameter kind '{param.Kind}' is not supported.");
		}
	}

	/// <summary>
	/// Binds a table-valued parameter: its value is a single-column <see cref="DataTable"/>, and the application's
	/// <see cref="SqlParameter.ConfigureTableValued"/> sets the provider's table type name and structured type.
	/// </summary>
	private static void ApplyTableValued(DbParameter dbParam, in SqlParameter param, IReadOnlyList<object?> values)
	{
		string typeName = param.TypeName
			?? throw new InvalidOperationException(
				$"Table-valued parameter '{param.Name}' requires a TypeName naming a user-defined table type.");
		Action<DbParameter, string> configure = param.ConfigureTableValued
			?? throw new NotSupportedException(
				$"Table-valued parameter '{param.Name}' has no ConfigureTableValued: set " +
				$"DataSqlBuilderOptions.{nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter)}, or build it with " +
				"SqlParameter.ConfigureTableValued.");

		dbParam.Value = BuildStructuredTable(values, ResolveElementType(values, param.ElementType, param.Name));
		configure(dbParam, typeName);
	}

	/// <summary>
	/// Materialises a single-column <see cref="DataTable"/> for a table-valued parameter.
	/// </summary>
	/// <remarks>
	/// The column name is cosmetic: table-valued parameter columns bind by ordinal, and the real name is
	/// fixed by the user-defined table type.
	/// </remarks>
	private static DataTable BuildStructuredTable(IReadOnlyList<object?> values, Type elementType)
	{
		var table = new DataTable { Locale = CultureInfo.InvariantCulture };
		table.Columns.Add(new DataColumn("Value", ColumnType(elementType)) { AllowDBNull = true });

		// Reused across rows: DataRowCollection.Add copies the array, so one buffer avoids an
		// allocation per element on a large set.
		object?[] buffer = new object?[1];
		for (int i = 0; i < values.Count; i++)
		{
			buffer[0] = UnwrapValue(values[i]) ?? DBNull.Value;
			_ = table.Rows.Add(buffer);
		}

		return table;
	}

	/// <summary>
	/// Builds a typed array for a provider that maps CLR arrays natively.
	/// </summary>
	/// <remarks>
	/// Every element type is constructed statically. <see cref="Array.CreateInstance(Type, int)"/> would
	/// need the runtime to have <c>T[]</c> metadata, which NativeAOT only guarantees for statically
	/// reachable array types, so a reflective fallback here would throw at run time on a path the caller
	/// gets no warning about — <c>BuildTypedArray</c> is reachable from public API that is not annotated
	/// <see cref="RequiresDynamicCodeAttribute"/>.
	/// <para>
	/// The list below is exactly the set <see cref="IsAdoNetCompatible"/> admits: the primitives, plus
	/// <see cref="string"/>, <see cref="decimal"/>, <see cref="Guid"/>, <see cref="DateTime"/>,
	/// <see cref="DateTimeOffset"/>, <see cref="TimeSpan"/> and <see cref="byte"/><c>[]</c>. Enums never
	/// arrive here — <see cref="ResolveElementType"/> and <see cref="UnwrapValue(object?)"/> reduce them to their
	/// underlying integer first. Anything outside the set is rejected rather than reflected over.
	/// </para>
	/// </remarks>
	private static Array BuildTypedArray(IReadOnlyList<object?> values, Type elementType)
	{
		Array array =
			elementType == typeof(int) ? new int[values.Count]
			: elementType == typeof(long) ? new long[values.Count]
			: elementType == typeof(short) ? new short[values.Count]
			: elementType == typeof(Guid) ? new Guid[values.Count]
			: elementType == typeof(string) ? new string[values.Count]
			: elementType == typeof(DateTime) ? new DateTime[values.Count]
			: elementType == typeof(decimal) ? new decimal[values.Count]
			: elementType == typeof(double) ? new double[values.Count]
			: elementType == typeof(bool) ? new bool[values.Count]
			: elementType == typeof(byte) ? new byte[values.Count]
			: elementType == typeof(sbyte) ? new sbyte[values.Count]
			: elementType == typeof(char) ? new char[values.Count]
			: elementType == typeof(float) ? new float[values.Count]
			: elementType == typeof(uint) ? new uint[values.Count]
			: elementType == typeof(ulong) ? new ulong[values.Count]
			: elementType == typeof(ushort) ? new ushort[values.Count]
			: elementType == typeof(nint) ? new nint[values.Count]
			: elementType == typeof(nuint) ? new nuint[values.Count]
			: elementType == typeof(DateTimeOffset) ? new DateTimeOffset[values.Count]
			: elementType == typeof(TimeSpan) ? new TimeSpan[values.Count]
			: elementType == typeof(DateOnly) ? new DateOnly[values.Count]
			: elementType == typeof(TimeOnly) ? new TimeOnly[values.Count]
			: elementType == typeof(byte[]) ? new byte[values.Count][]
			: throw new NotSupportedException(
				$"Element type '{elementType}' cannot be bound as a native array parameter. " +
				$"Supported element types are the primitives, string, decimal, Guid, DateTime, " +
				$"DateTimeOffset, TimeSpan, DateOnly, TimeOnly and byte[].");

		for (int i = 0; i < values.Count; i++)
		{
			array.SetValue(UnwrapValue(values[i]), i);
		}

		return array;
	}

	/// <summary>
	/// Determines the database-side element type of a value set.
	/// </summary>
	/// <remarks>
	/// The unwrapped runtime type wins over the declared one: a strongly-typed ID must produce a
	/// <see cref="Guid"/> or <see cref="int"/> column and an enum its underlying integer, or the provider
	/// rejects every row against a column typed as the wrapper.
	/// </remarks>
	private static Type ResolveElementType(IReadOnlyList<object?> values, Type? declared, string paramName)
	{
		for (int i = 0; i < values.Count; i++)
		{
			if (UnwrapValue(values[i]) is { } unwrapped)
			{
				return unwrapped.GetType();
			}
		}

		Type fallback = declared
			?? throw new NotSupportedException(
				$"Parameter '{paramName}' carries only null values and no ElementType; " +
				$"the column type cannot be determined.");

		fallback = Nullable.GetUnderlyingType(fallback) ?? fallback;
		if (fallback.IsEnum)
		{
			fallback = Enum.GetUnderlyingType(fallback);
		}

		return IsAdoNetCompatible(fallback)
			? fallback
			: throw new NotSupportedException(
				$"Parameter '{paramName}' has element type '{fallback}', which has no ADO.NET representation.");
	}

	/// <summary>
	/// Unwraps a parameter value to an ADO.NET-compatible type: an enum to its underlying integer, a data value
	/// (<see cref="DataValueAttribute"/>) to its primitive through its generated conversion. Any other type is passed
	/// through: some providers bind custom types through their own type handlers.
	/// </summary>
	private static object? UnwrapValue(object? value) => UnwrapValue(value, out _);

	/// <summary>Unwraps <paramref name="value"/> for the provider; <paramref name="type"/> is the type of the value given.</summary>
	private static object? UnwrapValue(object? value, out Type? type)
	{
		if (value is null)
		{
			type = null;
			return null;
		}

		type = value.GetType();
		if (value is DBNull)
		{
			return value;
		}

		if (IsAdoNetCompatible(type))
		{
			return value;
		}

		if (type.IsEnum)
		{
			return Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture);
		}

		// A data value is bound as its primitive, typed as the primitive.
		return DataValues.TryUnwrap(value, out object? primitive) ? UnwrapValue(primitive, out type) : value;
	}

	/// <summary>
	/// The element types <see cref="IsAdoNetCompatible"/> admits, as <c>typeof</c> literals: the trimmer sees each column
	/// type a table-valued parameter can have, with nothing suppressed.
	/// </summary>
	[return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)]
	private static Type ColumnType(Type elementType) =>
		elementType == typeof(int) ? typeof(int)
		: elementType == typeof(long) ? typeof(long)
		: elementType == typeof(short) ? typeof(short)
		: elementType == typeof(Guid) ? typeof(Guid)
		: elementType == typeof(string) ? typeof(string)
		: elementType == typeof(DateTime) ? typeof(DateTime)
		: elementType == typeof(decimal) ? typeof(decimal)
		: elementType == typeof(double) ? typeof(double)
		: elementType == typeof(bool) ? typeof(bool)
		: elementType == typeof(byte) ? typeof(byte)
		: elementType == typeof(sbyte) ? typeof(sbyte)
		: elementType == typeof(char) ? typeof(char)
		: elementType == typeof(float) ? typeof(float)
		: elementType == typeof(uint) ? typeof(uint)
		: elementType == typeof(ulong) ? typeof(ulong)
		: elementType == typeof(ushort) ? typeof(ushort)
		: elementType == typeof(nint) ? typeof(nint)
		: elementType == typeof(nuint) ? typeof(nuint)
		: elementType == typeof(DateTimeOffset) ? typeof(DateTimeOffset)
		: elementType == typeof(TimeSpan) ? typeof(TimeSpan)
		: elementType == typeof(DateOnly) ? typeof(DateOnly)
		: elementType == typeof(TimeOnly) ? typeof(TimeOnly)
		: elementType == typeof(byte[]) ? typeof(byte[])
		: throw new NotSupportedException($"Element type '{elementType}' cannot be a table-valued parameter column.");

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
			|| t == typeof(DateOnly)
			|| t == typeof(TimeOnly)
			|| t == typeof(byte[]);
	}
}
