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
namespace System;

/// <summary>
/// Registers the decorated type, under a name, in the <see cref="ICacheTypeResolver"/> built by the generated
/// <c>AddX{Assembly}CacheTypes()</c> of its project (package <c>Xpandables.Generators</c>).
/// </summary>
/// <remarks>
/// <para>The name is what gets persisted in place of the type, so it is a wire contract: once values have been
/// stored under it, it must not change even if the type is renamed or moved. When no name is given, the type's simple
/// name (<see cref="Reflection.MemberInfo.Name"/>) is used.</para>
/// <para>Two types sharing a name, or an empty name, are reported by the generator as build errors.</para>
/// </remarks>
/// <example>
/// <code>
/// [CacheType("Ordering.OrderSnapshot.v1")]
/// public sealed record OrderSnapshot(Guid Id, decimal Total);
/// </code>
/// </example>
/// <param name="name">The stable registration name, or <see langword="null"/> to use the type's simple name. Must not
/// be empty or whitespace when supplied.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class CacheTypeAttribute(string? name = null) : Attribute
{
	/// <summary>
	/// Gets the registration name, or <see langword="null"/> when the type's simple name is used.
	/// </summary>
	public string? Name { get; } = name is not null && string.IsNullOrWhiteSpace(name)
		? throw new ArgumentException("A cache type name must not be empty or whitespace.", nameof(name))
		: name;
}
