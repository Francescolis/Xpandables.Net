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
/// Binds <see cref="SqlParameter"/> values onto a <see cref="DbCommand"/>.
/// </summary>
/// <remarks>
/// <see cref="SqlQueryResult.ApplyParameters(DbCommand, SqlDialect)"/> and the repository's raw-SQL
/// overloads both need this, and both used to carry their own copy of it — including a private
/// unwrapper cache each, so the reflection to find a wrapper type's implicit conversion was paid
/// twice for the same type. There is one copy and one cache here.
/// </remarks>
internal static class SqlParameterBinder
{
	private static readonly ConcurrentDictionary<Type, Func<object, object>?> _unwrapperCache = new();
	private static readonly ConcurrentDictionary<Type, Type?> _unwrappedTypes = new();

	/// <summary>
	/// Compiles a call to the static conversion <paramref name="method"/> over a boxed argument: a delegate call per
	/// value instead of a <see cref="MethodBase.Invoke(object?, object?[])"/>.
	/// </summary>
	internal static Func<object, object> CompileConversion(MethodInfo method)
	{
		System.Linq.Expressions.ParameterExpression value = System.Linq.Expressions.Expression.Parameter(typeof(object), "value");
		System.Linq.Expressions.Expression call = System.Linq.Expressions.Expression.Call(
			method,
			System.Linq.Expressions.Expression.Convert(value, method.GetParameters()[0].ParameterType));

		return System.Linq.Expressions.Expression
			.Lambda<Func<object, object>>(System.Linq.Expressions.Expression.Convert(call, typeof(object)), value)
			.Compile();
	}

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
		Apply(command.Parameters, command.CreateParameter, parameters, dialect);
	}

	/// <summary>
	/// Adds a parameter to <paramref name="command"/> for each entry in <paramref name="parameters"/>, as
	/// <see cref="Apply(DbCommand, IReadOnlyList{SqlParameter}, SqlDialect)"/> does for a command.
	/// </summary>
	/// <param name="command">The batch command to add parameters to. Its provider must be able to create them
	/// (<see cref="DbBatchCommand.CanCreateParameter"/>).</param>
	/// <param name="parameters">The parameters to bind.</param>
	/// <param name="dialect">The dialect that decides how a CLR type maps to a <see cref="DbType"/>.</param>
	public static void Apply(DbBatchCommand command, IReadOnlyList<SqlParameter> parameters, SqlDialect dialect)
	{
		ArgumentNullException.ThrowIfNull(command);
		Apply(command.Parameters, command.CreateParameter, parameters, dialect);
	}

	private static void Apply(
		DbParameterCollection target,
		Func<DbParameter> createParameter,
		IReadOnlyList<SqlParameter> parameters,
		SqlDialect dialect)
	{
		if (parameters.Count == 0)
		{
			return;
		}

		ISqlParameterTypeMapper typeMapper = SqlParameterTypeMapperFactory.GetMapper(dialect);

		foreach (SqlParameter param in parameters)
		{
			if (param.IsArgument)
			{
				throw new InvalidOperationException(
					$"Parameter '{param.Name}' is a compiled-query placeholder for argument {param.ArgumentIndex} " +
					"and has no value. Bind the compiled query with its arguments before executing it.");
			}

			DbParameter dbParam = createParameter();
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
				target.Add(dbParam);
				continue;
			}

			object? value = UnwrapValue(param.Value);
			dbParam.Value = value ?? DBNull.Value;

			// The type of what is sent: the value's once unwrapped — a wrapped identifier mapped from its own
			// type became DbType.Object (sql_variant on SQL Server) — or, for a null, the declared type, so
			// that a null byte[] is not sent as text. A type the dialect does not map is left to the
			// provider rather than forced to DbType.Object.
			Type? clrType = value is not null and not DBNull
				? value.GetType()
				: param.Type is { } declared ? UnwrapType(declared) : null;

			if (clrType is not null)
			{
				DbType dbType = typeMapper.MapClrTypeToDbType(clrType);
				if (dbType != DbType.Object)
				{
					dbParam.DbType = dbType;
				}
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

			target.Add(dbParam);
		}
	}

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

	private sealed record StructuredAccessor(MethodInvoker SetSqlDbType, MethodInvoker SetTypeName);

	// Keyed on the concrete parameter type rather than the dialect: the same dialect can be served by
	// Microsoft.Data.SqlClient, System.Data.SqlClient or ODBC. Negative results are cached too, so a
	// non-conforming provider does not re-run the lookup on every command.
	private static readonly ConcurrentDictionary<Type, StructuredAccessor?> _structuredAccessorCache = new();
	private static readonly object _structuredBoxed = SqlDbType.Structured;

	/// <summary>
	/// Binds a table-valued parameter by setting the provider's <c>SqlDbType</c> and <c>TypeName</c>.
	/// </summary>
	/// <remarks>
	/// <see cref="SqlDbType"/> itself lives in <c>System.Data.Common</c>, so only the properties need
	/// reflection: they are declared on <c>Microsoft.Data.SqlClient.SqlParameter</c>, not on
	/// <see cref="DbParameter"/>. <see cref="MethodInvoker"/> is used rather than a compiled delegate
	/// because this type is reachable from code that is not annotated <c>RequiresDynamicCode</c>.
	/// </remarks>
	private static void ApplyTableValued(DbParameter dbParam, in SqlParameter param, IReadOnlyList<object?> values)
	{
		string typeName = param.TypeName
			?? throw new InvalidOperationException(
				$"Table-valued parameter '{param.Name}' requires a TypeName naming a user-defined table type.");

		StructuredAccessor? accessor = _structuredAccessorCache.GetOrAdd(
			dbParam.GetType(), static type => ResolveStructuredAccessor(type));

		if (accessor is null)
		{
			// Deliberately a throw rather than a silent fallback: an inline IN list at this size would
			// breach the provider's parameter ceiling anyway, just later and with a worse message.
			// The fallback belongs at SQL-generation time, via DataSqlBuilderOptions.
			throw new NotSupportedException(
				$"Table-valued parameter '{param.Name}' (type '{typeName}') requires a provider whose " +
				$"DbParameter exposes settable 'SqlDbType' and 'TypeName' properties. " +
				$"'{dbParam.GetType().FullName}' does not. Use Microsoft.Data.SqlClient, or set " +
				$"DataSqlBuilderOptions.UseCollectionParameters to false to fall back to chunked IN lists.");
		}

		dbParam.Value = BuildStructuredTable(values, ResolveElementType(values, param.ElementType, param.Name));

		// TypeName first: SqlClient validates it when the metatype flips to Structured.
		_ = accessor.SetTypeName.Invoke(dbParam, typeName);
		_ = accessor.SetSqlDbType.Invoke(dbParam, _structuredBoxed);
	}

	[UnconditionalSuppressMessage("Trimming", "IL2070:DynamicallyAccessedMembers on Type.GetProperty",
		Justification = "Provider parameter types expose SqlDbType/TypeName as public instance properties; " +
			"a provider that trims them degrades to the documented NotSupportedException.")]
	private static StructuredAccessor? ResolveStructuredAccessor(Type parameterType)
	{
		PropertyInfo? sqlDbType = parameterType.GetProperty("SqlDbType", BindingFlags.Public | BindingFlags.Instance);
		PropertyInfo? typeName = parameterType.GetProperty("TypeName", BindingFlags.Public | BindingFlags.Instance);

		// The property types are checked strictly so that a provider carrying an unrelated SqlDbType
		// property of its own enum type is rejected here, rather than throwing from inside Invoke.
		if (sqlDbType?.PropertyType != typeof(SqlDbType)
			|| typeName?.PropertyType != typeof(string)
			|| sqlDbType.GetSetMethod() is not { } setSqlDbType
			|| typeName.GetSetMethod() is not { } setTypeName)
		{
			return null;
		}

		return new StructuredAccessor(MethodInvoker.Create(setSqlDbType), MethodInvoker.Create(setTypeName));
	}

	/// <summary>
	/// Materialises a single-column <see cref="DataTable"/> for a table-valued parameter.
	/// </summary>
	/// <remarks>
	/// The column name is cosmetic: table-valued parameter columns bind by ordinal, and the real name is
	/// fixed by the user-defined table type.
	/// </remarks>
	[UnconditionalSuppressMessage("Trimming", "IL2067:DynamicallyAccessedMembers on DataColumn.ctor",
		Justification = "elementType always comes from ResolveElementType, which admits a type only if " +
			"IsAdoNetCompatible accepts it and throws NotSupportedException otherwise. That set is the " +
			"primitives plus string, decimal, Guid, DateTime, DateTimeOffset, TimeSpan and byte[], whose " +
			"members the trimmer keeps. The constraint is enforced in code, not assumed.")]
	private static DataTable BuildStructuredTable(IReadOnlyList<object?> values, Type elementType)
	{
		var table = new DataTable { Locale = CultureInfo.InvariantCulture };
		table.Columns.Add(new DataColumn("Value", elementType) { AllowDBNull = true });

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
	/// arrive here — <see cref="ResolveElementType"/> and <see cref="UnwrapValue"/> reduce them to their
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
			: elementType == typeof(byte[]) ? new byte[values.Count][]
			: throw new NotSupportedException(
				$"Element type '{elementType}' cannot be bound as a native array parameter. " +
				$"Supported element types are the primitives, string, decimal, Guid, DateTime, " +
				$"DateTimeOffset, TimeSpan and byte[].");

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
	/// The ADO.NET type a value of <paramref name="type"/> is sent as: itself when compatible, the underlying
	/// integer type for an enum, the target of a wrapper's implicit conversion (a strongly-typed identifier).
	/// </summary>
	private static Type? UnwrapType(Type type) =>
		_unwrappedTypes.GetOrAdd(type, static type => FindUnwrappedType(type));

	[UnconditionalSuppressMessage("Trimming", "IL2070:DynamicallyAccessedMembers on Type.GetMethods",
		Justification = "Same as BuildUnwrapper: the declared type of a mapped property; a trimmed conversion leaves the type to the provider.")]
	private static Type? FindUnwrappedType(Type type)
	{
		type = Nullable.GetUnderlyingType(type) ?? type;

		if (IsAdoNetCompatible(type))
		{
			return type;
		}

		if (type.IsEnum)
		{
			return Enum.GetUnderlyingType(type);
		}

		foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
		{
			if (method.Name == "op_Implicit"
				&& method.GetParameters() is [{ ParameterType: var paramType }]
				&& paramType == type
				&& IsAdoNetCompatible(method.ReturnType))
			{
				return method.ReturnType;
			}
		}

		return null;
	}

	/// <summary>
	/// Unwraps a parameter value to an ADO.NET-compatible type. Handles enums (to their underlying
	/// integer) and wrapper types such as strongly-typed IDs that implement <c>IPrimitive</c>.
	/// </summary>
	private static object? UnwrapValue(object? value)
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

		Func<object, object>? unwrapper = _unwrapperCache.GetOrAdd(type, static t => BuildUnwrapper(t));

		return unwrapper?.Invoke(value) ?? value;
	}

	/// <remarks>
	/// The type comes from <c>value.GetType()</c> on a caller-supplied parameter value, so it cannot be
	/// annotated: there is no declaration site to put the requirement on.
	/// <para>
	/// What that costs is worth stating plainly, because the previous justification here ("wrapper types
	/// are expected to have public implicit conversion operators") described an expectation rather than a
	/// guarantee. If the trimmer removes <c>op_Implicit</c> from a wrapper type, this returns
	/// <see langword="null"/> and <see cref="UnwrapValue"/> passes the wrapper through unchanged; the
	/// provider then receives a value it cannot bind. The failure is the provider's, and it is not
	/// obviously traceable back to trimming.
	/// </para>
	/// <para>
	/// The pass-through is nonetheless deliberate rather than an oversight: some providers bind custom
	/// types directly through their own type handlers, so refusing an unrecognised type here would break
	/// a working configuration. A trimmed-away conversion operator and a provider-handled custom type are
	/// indistinguishable at this point.
	/// </para>
	/// </remarks>
	[UnconditionalSuppressMessage("Trimming", "IL2070:DynamicallyAccessedMembers on Type.GetMethods",
		Justification = "The type originates from value.GetType() and has no declaration site to annotate. " +
			"A trimmed-away op_Implicit degrades to passing the value through unwrapped, which the provider " +
			"then rejects. See the remarks above for why the pass-through is deliberate.")]
	private static Func<object, object>? BuildUnwrapper(Type type)
	{
		// Enum → underlying integer type
		if (type.IsEnum)
		{
			Type underlyingType = Enum.GetUnderlyingType(type);
			return v => Convert.ChangeType(v, underlyingType, CultureInfo.InvariantCulture);
		}

		// Implicit conversion to a known ADO.NET type (covers IPrimitive<T> types)
		foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
		{
			if (method.Name == "op_Implicit"
				&& method.GetParameters() is [{ ParameterType: var paramType }]
				&& paramType == type
				&& IsAdoNetCompatible(method.ReturnType))
			{
				return CompileConversion(method);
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
}
