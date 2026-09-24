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
using System.Reflection;

namespace System.Events;

/// <summary>
/// Declares the stable, persisted name of an event type.
/// </summary>
/// <remarks>
/// <para>Without this attribute an event is persisted under its simple CLR type name, which couples stored data to
/// two things it should not depend on. Renaming the class orphans every row already written — the name in the store
/// no longer resolves to any type, and those events can never be replayed. And two events with the same class name
/// in different namespaces collide: the type registry keeps whichever was registered first, so events of the other
/// type deserialize into the wrong CLR type or fail outright.</para>
/// <para>The name is a wire contract. Once events have been written under it, it must not change even if the class
/// is renamed or moved — that is the whole point of stating it separately from the type.</para>
/// <para>It is a <see cref="TypeRegistryNameAttribute"/>: every registration path of <see cref="CacheTypeResolver"/>
/// reads it, so an event is always resolved under the name it is written with. A whole-assembly
/// <c>AddXCacheTypeResolver</c> scan used to register it under its CLR name instead, and the event could not be
/// read back.</para>
/// </remarks>
/// <example>
/// <code>
/// [EventName("Ordering.OrderPlaced.v1")]
/// public sealed record OrderPlaced : EventBase { }
/// </code>
/// </example>
/// <param name="name">The stable name to persist. Must not be null or whitespace.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class EventNameAttribute(string name) : TypeRegistryNameAttribute(name);

/// <summary>
/// Resolves the persisted name of an event type.
/// </summary>
public static class EventNameResolver
{
	/// <summary>
	/// Gets the persisted name for <paramref name="eventType"/>: the value of its <see cref="EventNameAttribute"/>
	/// (or any <see cref="TypeRegistryNameAttribute"/>) when present, otherwise the simple type name — the same
	/// name <see cref="CacheTypeResolver"/> registers it under.
	/// </summary>
	/// <remarks>
	/// The attribute lookup is cached per type, so the reflection cost is paid once per event type for the life of
	/// the process rather than on every persisted event.
	/// </remarks>
	/// <param name="eventType">The event type.</param>
	/// <returns>The name under which events of this type are persisted.</returns>
	public static string GetName(Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);

		return CacheTypeResolver.GetRegisteredName(eventType);
	}

	/// <summary>
	/// Gets a value indicating whether <paramref name="eventType"/> declares a stable name.
	/// </summary>
	/// <remarks>
	/// Useful for a startup check: a store that already holds events is safer if every event type states its name
	/// explicitly, because then no rename can orphan a row.
	/// </remarks>
	/// <param name="eventType">The event type.</param>
	/// <returns><see langword="true"/> when the type carries an <see cref="EventNameAttribute"/>.</returns>
	public static bool HasDeclaredName(Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);

		return eventType.GetCustomAttribute<TypeRegistryNameAttribute>(inherit: false) is not null;
	}
}
