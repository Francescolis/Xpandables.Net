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
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// The registry of data values (<see cref="DataValueAttribute"/>): how each value object wraps and unwraps the primitive
/// stored in its column. The source generator registers every <c>[DataValue]</c> type from a module initializer.
/// </summary>
public static class DataValues
{
	private static readonly ConcurrentDictionary<Type, Converter> _converters = new();
	private static readonly ConcurrentDictionary<Type, bool> _probed = new();

	/// <summary>
	/// Registers the conversions of the value object <typeparamref name="TValue"/>. The first registration of a type wins.
	/// </summary>
	/// <typeparam name="TValue">The value object type.</typeparam>
	/// <typeparam name="TPrimitive">The scalar stored in the column.</typeparam>
	/// <param name="unwrap">Reads the primitive of a value.</param>
	/// <param name="wrap">Creates a value from its primitive.</param>
	/// <param name="valueProperty">The property of <typeparamref name="TValue"/> holding the primitive, which a query may
	/// name (<c>o.Id.Value</c>) to mean the column itself.</param>
	/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
	public static void Register<TValue, TPrimitive>(Func<TValue, TPrimitive> unwrap, Func<TPrimitive, TValue> wrap, string valueProperty = "Value")
	{
		ArgumentNullException.ThrowIfNull(unwrap);
		ArgumentNullException.ThrowIfNull(wrap);
		ArgumentNullException.ThrowIfNull(valueProperty);
		_ = _converters.TryAdd(
			typeof(TValue),
			new Converter(typeof(TPrimitive), valueProperty, value => unwrap((TValue)value), primitive => wrap((TPrimitive)primitive)!));
	}

	/// <summary>Determines whether <paramref name="valueType"/> (or the type a <see cref="Nullable{T}"/> wraps) is a registered data value.</summary>
	/// <param name="valueType">The type to test.</param>
	/// <returns><see langword="true"/> when the type is registered.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="valueType"/> is <see langword="null"/>.</exception>
	public static bool IsRegistered(Type valueType)
	{
		ArgumentNullException.ThrowIfNull(valueType);
		return TryGet(valueType, out _);
	}

	/// <summary>Reads the primitive of <paramref name="value"/> when its type is a registered data value.</summary>
	internal static bool TryUnwrap(object value, out object? primitive)
	{
		if (TryGet(value.GetType(), out Converter? converter))
		{
			primitive = converter.Unwrap(value);
			return true;
		}

		primitive = null;
		return false;
	}

	/// <summary>Gets the property of a registered data value that holds its primitive.</summary>
	internal static string? ValuePropertyOf(Type valueType) => TryGet(valueType, out Converter? converter) ? converter.ValueProperty : null;

	/// <summary>Gets the primitive type of a registered data value.</summary>
	internal static bool TryGetPrimitiveType(Type valueType, [NotNullWhen(true)] out Type? primitive)
	{
		primitive = TryGet(valueType, out Converter? converter) ? converter.Primitive : null;
		return primitive is not null;
	}

	/// <summary>Creates the data value <paramref name="valueType"/> from a database value, converted to the primitive first.</summary>
	/// <exception cref="InvalidOperationException"><paramref name="valueType"/> is not a registered data value.</exception>
	internal static object? Wrap(object? primitive, Type valueType)
	{
		if (primitive is null || primitive == DBNull.Value)
		{
			return null;
		}

		Converter converter = TryGet(valueType, out Converter? found)
			? found
			: throw new InvalidOperationException($"'{valueType.Name}' is not a data value: mark it [DataValue].");
		return converter.Wrap(DataScalarConverter.Convert(primitive, converter.Primitive)!);
	}

	private static bool TryGet(Type type, [NotNullWhen(true)] out Converter? converter)
	{
		type = Nullable.GetUnderlyingType(type) ?? type;
		if (_converters.TryGetValue(type, out converter))
		{
			return true;
		}

		// A module initializer runs before the first method of its module runs, not when one of its types is merely named:
		// run it once per type, then look again.
		// Marked once the module constructor returned: a concurrent lookup still runs it (the runtime runs it once and
		// waits for it), so no caller answers "not registered" while the registrations are being made.
		if (!_probed.ContainsKey(type))
		{
			RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
			_ = _probed.TryAdd(type, true);
			return _converters.TryGetValue(type, out converter);
		}

		return false;
	}

	private sealed record Converter(Type Primitive, string ValueProperty, Func<object, object?> Unwrap, Func<object, object> Wrap);
}
