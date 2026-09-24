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
using System.Runtime.CompilerServices;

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
	private static readonly Lock s_gate = new();
	private static readonly ConcurrentDictionary<string, Type> s_types = new(StringComparer.Ordinal);
	private static readonly ConcurrentDictionary<string, Type[]> s_ambiguous = new(StringComparer.Ordinal);
	private static readonly ConcurrentDictionary<Type, string> s_names = new();
	private static readonly HashSet<string> s_dedicated = new(StringComparer.Ordinal);
	private static readonly string[] s_legacyPrefixes =
		["System.", "Microsoft.", "netstandard", "WindowsBase", "PresentationCore", "PresentationFramework", "Xpandables"];

	/// <summary>
	/// Gets the name <paramref name="type"/> is registered under: the value of its
	/// <see cref="TypeRegistryNameAttribute"/> (or of a derived attribute) when present, otherwise its simple
	/// name.
	/// </summary>
	/// <param name="type">The type.</param>
	/// <returns>The registered name.</returns>
	public static string GetRegisteredName(Type type)
	{
		ArgumentNullException.ThrowIfNull(type);

		return s_names.GetOrAdd(
			type,
			static t => t.GetCustomAttribute<TypeRegistryNameAttribute>(inherit: false)?.Name ?? t.Name);
	}

	/// <summary>
	/// Registers the specified assemblies for type resolution. If no assemblies are provided, registers all assemblies
	/// in the current application domain except those with legacy prefixes.
	/// </summary>
	/// <remarks>Types are registered under <see cref="GetRegisteredName(Type)"/>. See
	/// <see cref="RegisterAssemblies(Predicate{Type}, IEnumerable{Assembly})"/> for how name collisions are handled.</remarks>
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
	/// <remarks>
	/// <para>Types are registered under <see cref="GetRegisteredName(Type)"/>, so a type carrying a
	/// <see cref="TypeRegistryNameAttribute"/> resolves under the name it is written with. Registering by CLR
	/// name only made such a type unreadable. Compiler-generated types and open generic definitions are
	/// skipped: they cannot be resolved by name, and their simple names (<c>&lt;&gt;c</c>) collide in every
	/// assembly — which made a whole-assembly scan throw at startup.</para>
	/// <para>Two types declaring the same name throw. Two types that merely share a simple name — common in
	/// a whole-assembly scan — make that name ambiguous: resolving it fails with both types named. A name
	/// registered through a dedicated registration (such as the event types) is kept.</para>
	/// </remarks>
	/// <param name="predicate">A delegate that defines the conditions each type must satisfy to be registered. The predicate is applied to each
	/// exported type in the provided assemblies.</param>
	/// <param name="assemblies">An array of assemblies from which types will be considered for registration. If no assemblies are specified, all
	/// currently loaded assemblies in the application domain are used.</param>
	/// <exception cref="InvalidOperationException">Two different types declare the same name.</exception>
	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	public static void RegisterAssemblies(Predicate<Type> predicate, params IEnumerable<Assembly> assemblies)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		Register(predicate, GetRegisteredName, dedicated: false, assemblies);
	}

	/// <summary>
	/// Registers types from the specified assemblies under a caller-chosen name.
	/// </summary>
	/// <remarks>
	/// <para>The name selector exists so that a caller can register a type under a stable discriminator rather
	/// than its CLR name — persisted events being the motivating case, where a class rename must not orphan
	/// stored rows.</para>
	/// <para>This is a dedicated registration: registering two different types under one name throws, and
	/// the names it registers take precedence over the simple names of a whole-assembly scan.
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
		Register(predicate, nameSelector, dedicated: true, assemblies);
	}

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">The name is unknown, or shared by several types.</exception>
	public Type Resolve(string typeName)
	{
		ArgumentNullException.ThrowIfNull(typeName);

		if (s_types.TryGetValue(typeName, out Type? type))
		{
			return type;
		}

		if (s_ambiguous.TryGetValue(typeName, out Type[]? candidates))
		{
			throw new InvalidOperationException(
				$"The type name '{typeName}' is ambiguous: it is the simple name of " +
				$"{string.Join(", ", candidates.Select(static t => $"'{t.FullName}'"))}. Give the type to resolve a " +
				$"stable name with {nameof(RegisteredTypeNameAttribute)}, or register only the assemblies that contain it.");
		}

		throw new InvalidOperationException($"The type '{typeName}' could not be resolved.");
	}

	/// <inheritdoc/>
	public Type? TryResolve(string typeName)
	{
		ArgumentNullException.ThrowIfNull(typeName);

		return s_types.TryGetValue(typeName, out Type? cachedType) ? cachedType : null;
	}

	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	private static void Register(
		Predicate<Type> predicate,
		Func<Type, string> nameSelector,
		bool dedicated,
		IEnumerable<Assembly> assemblies)
	{
		Assembly[] assembliesArray = assemblies as Assembly[] ?? [.. assemblies];

		if (assembliesArray.Length == 0)
		{
			assembliesArray = [.. AppDomain.CurrentDomain
				.GetAssemblies()
				.Where(a =>
				{
					string? name = a.GetName().Name;
					return name is not null
						&& !s_legacyPrefixes.Any(prefix =>
							name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
				})];
		}

		// Registrations run at startup, possibly from several hosts in one process; serialising them keeps
		// the collision rules consistent. Resolution never takes the lock.
		lock (s_gate)
		{
			foreach (Assembly assembly in assembliesArray)
			{
				foreach (Type type in LoadableTypes(assembly))
				{
					if (!IsResolvable(type) || !predicate(type))
					{
						continue;
					}

					Add(nameSelector(type), type, dedicated);
				}
			}
		}
	}

	private static void Add(string name, Type type, bool dedicated)
	{
		if (s_types.TryGetValue(name, out Type? registered))
		{
			if (registered == type)
			{
				if (dedicated)
				{
					_ = s_dedicated.Add(name);
				}

				return;
			}

			bool existingIsDeliberate = s_dedicated.Contains(name) || HasDeclaredName(registered);
			bool newIsDeliberate = dedicated || HasDeclaredName(type);

			if (existingIsDeliberate && newIsDeliberate)
			{
				throw new InvalidOperationException(
					$"Two types are registered under the name '{name}': '{registered.FullName}' and " +
					$"'{type.FullName}'. A name must identify exactly one type, otherwise values stored " +
					"under one of them cannot be resolved. Give one of the types a distinct name — for a " +
					$"persisted event, apply EventNameAttribute; for any other type, {nameof(RegisteredTypeNameAttribute)}.");
			}

			if (existingIsDeliberate)
			{
				// A type that only shares the simple name of a deliberate registration does not displace it.
				return;
			}

			if (newIsDeliberate)
			{
				s_types[name] = type;
				if (dedicated)
				{
					_ = s_dedicated.Add(name);
				}

				return;
			}

			_ = s_types.TryRemove(name, out _);
			s_ambiguous[name] = [registered, type];
			return;
		}

		if (s_ambiguous.TryGetValue(name, out Type[]? candidates))
		{
			if (dedicated || HasDeclaredName(type))
			{
				// A deliberate registration settles the ambiguity.
				_ = s_ambiguous.TryRemove(name, out _);
				s_types[name] = type;
				if (dedicated)
				{
					_ = s_dedicated.Add(name);
				}
			}
			else if (Array.IndexOf(candidates, type) < 0)
			{
				s_ambiguous[name] = [.. candidates, type];
			}

			return;
		}

		s_types[name] = type;
		if (dedicated)
		{
			_ = s_dedicated.Add(name);
		}
	}

	private static bool HasDeclaredName(Type type) =>
		type.GetCustomAttribute<TypeRegistryNameAttribute>(inherit: false) is not null;

	private static bool IsResolvable(Type type) =>
		!type.ContainsGenericParameters
		&& !type.Name.Contains('<', StringComparison.Ordinal)
		&& !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

	[RequiresUnreferencedCode("Uses reflection to load types from assemblies.")]
	private static IEnumerable<Type> LoadableTypes(Assembly assembly)
	{
		try
		{
			return assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException exception)
		{
			// A type whose dependencies are missing cannot be resolved anyway; the others still can.
			return exception.Types.OfType<Type>();
		}
	}
}
