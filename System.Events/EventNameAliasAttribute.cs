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

namespace System.Events;

/// <summary>
/// Declares a name the event type was persisted under before: rows stored under it are read back as this type.
/// </summary>
/// <remarks>
/// <para>Rename an event by giving <see cref="EventNameAttribute"/> the new name and keeping the former one here; the type
/// is written under its new name only. The attribute is repeatable.</para>
/// <para>An alias that repeats the name or an alias of another event fails the build (<c>XCT003</c>), an empty one too
/// (<c>XCT002</c>). Aliases are read at compile time by Xpandables.Generators, never by reflection.</para>
/// </remarks>
/// <example>
/// <code>
/// [EventName("Ordering.OrderPlaced", Version = 2)]
/// [EventNameAlias("Ordering.OrderPlaced.v1")]
/// public sealed record OrderPlaced : EventBase { }
/// </code>
/// </example>
/// <param name="name">The former name. Must not be null or whitespace.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = true)]
public sealed class EventNameAliasAttribute(string name) : Attribute
{
	/// <summary>Gets the former name.</summary>
	public string Name { get; } = string.IsNullOrWhiteSpace(name)
		? throw new ArgumentException("An event name alias must not be null or whitespace.", nameof(name))
		: name;
}
