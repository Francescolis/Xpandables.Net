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
using System.Collections.Frozen;

namespace System;

/// <summary>
/// Resolves .NET types from the names they were registered under, using an immutable name → type map.
/// </summary>
/// <remarks>
/// <para>The map is copied at construction into a <see cref="FrozenDictionary{TKey, TValue}"/> compared with
/// <see cref="StringComparer.Ordinal"/>; later changes to the source dictionary are not observed. There is no static
/// state: two instances built from different maps are independent.</para>
/// <para>Applications normally let the <c>Xpandables.Generators</c> package build the map at compile time from the
/// types marked with <see cref="CacheTypeAttribute"/> (and from <c>System.Events.IEvent</c> implementations) and
/// register it with the generated <c>AddX{Assembly}CacheTypes()</c> of each project, which merges every project's map
/// (internal types included). No reflection is involved, so the
/// resolver is trimming- and Native AOT-safe.</para>
/// </remarks>
public sealed class CacheTypeResolver : ICacheTypeResolver
{
	private readonly FrozenDictionary<string, Type> _types;

	/// <summary>
	/// Initializes a new instance of the <see cref="CacheTypeResolver"/> class with the specified map.
	/// </summary>
	/// <param name="types">The registration names and the types they resolve to.</param>
	/// <exception cref="ArgumentNullException"><paramref name="types"/> is <see langword="null"/>.</exception>
	public CacheTypeResolver(IReadOnlyDictionary<string, Type> types)
	{
		ArgumentNullException.ThrowIfNull(types);

		_types = types.ToFrozenDictionary(StringComparer.Ordinal);
	}

	/// <inheritdoc/>
	public Type Resolve(string typeName) =>
		TryResolve(typeName)
			?? throw new InvalidOperationException($"The type '{typeName}' could not be resolved.");

	/// <inheritdoc/>
	public Type? TryResolve(string typeName)
	{
		ArgumentNullException.ThrowIfNull(typeName);

		return _types.TryGetValue(typeName, out Type? type) ? type : null;
	}
}
