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
/// The name a type is registered under in the <see cref="ICacheTypeResolver"/>: its <see cref="CacheTypeAttribute"/>
/// name, else its simple name — the rule the generated <c>AddXCacheTypesGenerated()</c> applies.
/// </summary>
internal static class CacheTypeNames
{
	private static readonly ConcurrentDictionary<Type, string> s_names = new();

	/// <summary>Returns the cache name of <paramref name="type"/>.</summary>
	/// <param name="type">The type.</param>
	/// <returns>The name.</returns>
	public static string Of(Type type) =>
		s_names.GetOrAdd(type, static t => t.GetCustomAttribute<CacheTypeAttribute>(inherit: false)?.Name ?? t.Name);
}
