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
using System.Runtime.CompilerServices;
using System.Reflection;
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

	/// <summary>Registers the JSON converter of <c>Optional&lt;T&gt;</c>; registering a type again has no effect.</summary>
	/// <typeparam name="T">The wrapped value type.</typeparam>
	/// <remarks>The generated code of every project that names <c>Optional&lt;T&gt;</c> calls it. Call it yourself for an
	/// <c>Optional&lt;T&gt;</c> your code never names closed (the <c>Optional&lt;T&gt; Item</c> of a generic
	/// <c>Page&lt;T&gt;</c> serialized as <c>Page&lt;Money&gt;</c>), or for a <c>T</c> reported as <c>XOJ001</c>: the
	/// converter factory's <see cref="NotSupportedException"/> names the call to make.</remarks>
	public static void Register<T>() => _ = _factories.TryAdd(typeof(T), static () => new OptionalJsonConverter<T>());

	/// <summary>Creates the registered converter of <c>Optional&lt;<paramref name="valueType"/>&gt;</c>, or <see langword="null"/>.</summary>
	internal static JsonConverter? TryCreate(Type valueType)
	{
		if (_factories.TryGetValue(valueType, out Func<JsonConverter>? factory))
		{
			return factory();
		}

		// A module initializer runs before the first method of its module runs, not when one of its types is merely
		// named: run the modules of the value type and of every type in it (Point? and List<Money> are declared by
		// CoreLib, their arguments elsewhere) once, then look again. The type is marked only after the calls return, so
		// a concurrent caller runs them too (each waits for its initializer to finish) instead of missing the registration.
		if (!_probed.ContainsKey(valueType))
		{
			foreach (Module module in ModulesOf(valueType))
			{
				RuntimeHelpers.RunModuleConstructor(module.ModuleHandle);
			}

			_ = _probed.TryAdd(valueType, true);
			if (_factories.TryGetValue(valueType, out factory))
			{
				return factory();
			}
		}

		return null;
	}

	/// <summary>The modules declaring <paramref name="type"/> and every type argument and array element type in it.</summary>
	private static HashSet<Module> ModulesOf(Type type)
	{
		var modules = new HashSet<Module>();
		var pending = new Stack<Type>([type]);
		while (pending.TryPop(out Type? current))
		{
			if (!modules.Add(current.Module) && !current.IsGenericType && !current.HasElementType)
			{
				continue;
			}

			if (current.HasElementType)
			{
				pending.Push(current.GetElementType()!);
			}

			if (current.IsGenericType)
			{
				foreach (Type argument in current.GetGenericArguments())
				{
					pending.Push(argument);
				}
			}
		}

		return modules;
	}
}
