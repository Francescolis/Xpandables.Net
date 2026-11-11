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
using System.Reflection;

namespace System.Events;

/// <summary>
/// The name a non-event type is registered under in the <see cref="ICacheTypeResolver"/> (a snapshot's memento): the name
/// its <see cref="CacheTypeAttribute"/> declares, else its simple name — the rule the generated registration applies. The
/// attribute is read once per type. Event names come from the <see cref="EventTypeRegistry"/>.
/// </summary>
internal static class CacheTypeNames
{
	/// <summary>Returns the cache name of <paramref name="type"/>.</summary>
	/// <param name="type">The type.</param>
	/// <returns>The name.</returns>
	public static string Of(Type type) => Of<CacheTypeAttribute>(type, static attribute => attribute.Name);

	/// <summary>Returns the name <typeparamref name="TAttribute"/> declares on <paramref name="type"/>, else its simple
	/// name.</summary>
	/// <typeparam name="TAttribute">The attribute declaring the name.</typeparam>
	/// <param name="type">The type.</param>
	/// <param name="name">Reads the name from the attribute.</param>
	/// <returns>The name.</returns>
	public static string Of<TAttribute>(Type type, Func<TAttribute, string?> name)
		where TAttribute : Attribute =>
		Names<TAttribute>.Cache.GetOrAdd(
			type,
			static (type, name) => (type.GetCustomAttribute<TAttribute>(inherit: false) is { } attribute ? name(attribute) : null) ?? type.Name,
			name);

	private static class Names<TAttribute>
		where TAttribute : Attribute
	{
		public static readonly ConcurrentDictionary<Type, string> Cache = new();
	}
}
