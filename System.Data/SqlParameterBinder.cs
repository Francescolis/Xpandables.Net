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

		if (parameters.Count == 0)
		{
			return;
		}

		ISqlParameterTypeMapper typeMapper = SqlParameterTypeMapperFactory.GetMapper(dialect);

		foreach (SqlParameter param in parameters)
		{
			DbParameter dbParam = command.CreateParameter();
			dbParam.ParameterName = param.Name;
			dbParam.Value = UnwrapValue(param.Value) ?? DBNull.Value;

			// Apply direction (Input, Output, InputOutput, ReturnValue)
			dbParam.Direction = param.Direction;

			// Determine DbType
			if (param.Type is not null)
			{
				dbParam.DbType = typeMapper.MapClrTypeToDbType(param.Type);
			}
			else if (param.Value is not null)
			{
				dbParam.DbType = typeMapper.MapClrTypeToDbType(param.Value.GetType());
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

	[UnconditionalSuppressMessage("Trimming", "IL2070:DynamicallyAccessedMembers on Type.GetMethods",
		Justification = "Parameter wrapper types are expected to have public implicit conversion operators.")]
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
}
