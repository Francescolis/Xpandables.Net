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
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace System.Optionals;

/// <summary>
/// The registry of <see cref="OptionalJsonConverter{T}"/> factories used by <see cref="OptionalJsonConverterFactory"/>
/// for every <c>Optional&lt;T&gt;</c> outside its built-in value types. Xpandables.Generators fills it: each assembly
/// that names an <c>Optional&lt;T&gt;</c> registers that <c>T</c> from a module initializer, so no converter is ever
/// built by reflection.
/// </summary>
public static class OptionalJsonConverters
{
	private static readonly ConcurrentDictionary<Type, Func<JsonConverter>> _factories = new();
	private static readonly ConcurrentDictionary<Type, bool> _probed = new();

	/// <summary>Registers the JSON converter of <c>Optional&lt;T&gt;</c>. The first registration of a type wins.</summary>
	/// <typeparam name="T">The wrapped value type.</typeparam>
	/// <remarks>Called by generated code; call it yourself only for a type no project of yours names as
	/// <c>Optional&lt;T&gt;</c>.</remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static void Register<T>() => _ = _factories.TryAdd(typeof(T), static () => new OptionalJsonConverter<T>());

	/// <summary>Creates the registered converter of <c>Optional&lt;<paramref name="valueType"/>&gt;</c>, or <see langword="null"/>.</summary>
	internal static JsonConverter? TryCreate(Type valueType)
	{
		if (_factories.TryGetValue(valueType, out Func<JsonConverter>? factory))
		{
			return factory();
		}

		// A module initializer runs before the first method of its module runs, not when one of its types is merely
		// named: run the value type's module once, then look again. The type is marked only after the call returns, so a
		// concurrent caller runs it too (it waits for the initializer to finish) instead of missing the registration.
		if (!_probed.ContainsKey(valueType))
		{
			RuntimeHelpers.RunModuleConstructor(valueType.Module.ModuleHandle);
			_ = _probed.TryAdd(valueType, true);
			if (_factories.TryGetValue(valueType, out factory))
			{
				return factory();
			}
		}

		return null;
	}
}
