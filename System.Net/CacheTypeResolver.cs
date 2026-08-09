/*******************************************************************************
 * Copyright (C) 2024 Kamersoft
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
using System.Reflection;

namespace System;

/// <summary>
/// Provides functionality to resolve .NET types by name, using a process-wide registry populated by
/// <see cref="RegisterAssemblies(System.Predicate{Type}, System.Collections.Generic.IEnumerable{Assembly})"/>
/// to avoid repeated reflection over loaded assemblies.
/// </summary>
/// <remarks>
/// <para>This class filters out common system and Microsoft assemblies when searching for types, focusing on
/// application-specific assemblies. It is thread-safe and intended for use in scenarios where type resolution by
/// name is required, such as deserialization or dynamic type loading.</para>
/// <para>The registry holds strong references and is never evicted. <see cref="Type"/> instances for loaded
/// assemblies are not collectable in practice, so a weak, expiring cache offered no memory benefit while making
/// resolution failures possible long after registration — a resolver instance being disposed, or an entry being
/// swept, would silently break every persisted type name.</para>
/// </remarks>
public sealed class CacheTypeResolver : ICacheTypeResolver
{
	private static readonly ConcurrentDictionary<string, Type> s_types = new(StringComparer.Ordinal);
	private static Assembly[] s_assemblies = [];
	private static readonly string[] s_legacyPrefixes =
		["System.", "Microsoft.", "netstandard", "WindowsBase", "PresentationCore", "PresentationFramework", "Xpandables"];

	/// <summary>
	/// Registers the specified assemblies for type resolution. If no assemblies are provided, registers all assemblies
	/// in the current application domain except those with legacy prefixes.
	/// </summary>
	/// <remarks>This method replaces any previously registered assemblies. Assemblies with names starting
	/// with legacy prefixes are excluded when registering all assemblies from the application domain.</remarks>
	/// <param name="assemblies">An array of assemblies to register for type resolution. If the array is empty or not specified, all non-legacy
	/// assemblies in the current application domain are registered.</param>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static void RegisterAssemblies(params IEnumerable<Assembly> assemblies)
	{
		RegisterAssemblies(_ => true, assemblies);
	}

	/// <summary>
	/// Registers types from the specified assemblies that match the given predicate. If no assemblies are provided, registers all assemblies
	/// in the current application domain except those with legacy prefixes.
	/// </summary>
	/// <remarks>This method uses reflection to enumerate exported types from the specified assemblies. Types
	/// that satisfy the predicate are registered in the internal cache. Avoid passing assemblies that may contain types
	/// with sensitive or unwanted side effects, as all matching types will be registered. This method requires
	/// unreferenced code and may not be compatible with trimming scenarios.</remarks>
	/// <param name="predicate">A delegate that defines the conditions each type must satisfy to be registered. The predicate is applied to each
	/// exported type in the provided assemblies.</param>
	/// <param name="assemblies">An array of assemblies from which types will be considered for registration. If no assemblies are specified, all
	/// currently loaded assemblies in the application domain are used.</param>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static void RegisterAssemblies(Predicate<Type> predicate, params IEnumerable<Assembly> assemblies) =>
		RegisterAssemblies(predicate, static type => type.Name, assemblies);

	/// <summary>
	/// Registers types from the specified assemblies under a caller-chosen name.
	/// </summary>
	/// <remarks>
	/// <para>The name selector exists so that a caller can register a type under a stable discriminator rather
	/// than its CLR name — persisted events being the motivating case, where a class rename must not orphan
	/// stored rows.</para>
	/// <para>Registering two different types under one name throws. It previously used <c>TryAdd</c>, which kept
	/// whichever type happened to be enumerated first and discarded the other silently; every value stored under
	/// the losing type then resolved to the wrong CLR type or failed to resolve at all, far from the cause.
	/// Re-registering the same type under the same name remains a no-op, so calling this more than once is
	/// safe.</para>
	/// </remarks>
	/// <param name="predicate">Selects which types to register.</param>
	/// <param name="nameSelector">Produces the registration name for a type.</param>
	/// <param name="assemblies">The assemblies to scan; all non-legacy loaded assemblies when empty.</param>
	/// <exception cref="InvalidOperationException">Two different types map to the same name.</exception>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static void RegisterAssemblies(
		Predicate<Type> predicate,
		Func<Type, string> nameSelector,
		params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		ArgumentNullException.ThrowIfNull(nameSelector);

		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];

		s_assemblies = assembliesArray is { Length: > 0 }
			? assembliesArray
			: [.. AppDomain.CurrentDomain
				.GetAssemblies()
				.Where(a =>
				{
					string? name = a.GetName().Name;
					return name is not null
						&& !s_legacyPrefixes.Any(prefix =>
							name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
				})];

		foreach (Assembly assembly in s_assemblies)
		{
			foreach (Type type in assembly.GetTypes())
			{
				if (!predicate(type))
				{
					continue;
				}

				string name = nameSelector(type);

				Type registered = s_types.GetOrAdd(name, type);

				if (registered != type)
				{
					throw new InvalidOperationException(
						$"Two types are registered under the name '{name}': '{registered.FullName}' and " +
						$"'{type.FullName}'. A name must identify exactly one type, otherwise values stored " +
						"under one of them cannot be resolved. Give one of the types a distinct name — for a " +
						"persisted event, apply EventNameAttribute.");
				}
			}
		}
	}

	/// <inheritdoc/>
	public Type Resolve(string typeName)
	{
		return TryResolve(typeName)
			?? throw new InvalidOperationException($"The type '{typeName}' could not be resolved.");
	}

	/// <inheritdoc/>
	public Type? TryResolve(string typeName)
	{
		ArgumentNullException.ThrowIfNull(typeName);

		return s_types.TryGetValue(typeName, out Type? cachedType) ? cachedType : null;
	}
}
