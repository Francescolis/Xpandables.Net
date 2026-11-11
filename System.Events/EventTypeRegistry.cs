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

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace System.Events;

/// <summary>
/// The persisted name, version and former names of one event type.
/// </summary>
public sealed record EventTypeInfo
{
	/// <summary>Initializes the description of an event type.</summary>
	/// <param name="type">The event type.</param>
	/// <param name="name">The name its events are written under.</param>
	/// <param name="version">The version its events are written at; 1 or more.</param>
	/// <param name="aliases">The names its events were written under before.</param>
	/// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="aliases"/> is
	/// <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is null or whitespace.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="version"/> is less than 1.</exception>
	public EventTypeInfo(Type type, string name, int version, IReadOnlyList<string> aliases)
	{
		ArgumentNullException.ThrowIfNull(type);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
		ArgumentNullException.ThrowIfNull(aliases);

		Type = type;
		Name = name;
		Version = version;
		Aliases = aliases;
	}

	/// <summary>Gets the event type.</summary>
	public Type Type { get; }

	/// <summary>Gets the name its events are written under: its <see cref="EventNameAttribute"/> name, else its simple
	/// type name.</summary>
	public string Name { get; }

	/// <summary>Gets the version its events are written at (<see cref="EventNameAttribute.Version"/>).</summary>
	public int Version { get; }

	/// <summary>Gets the names its events were written under before (<see cref="EventNameAliasAttribute"/>).</summary>
	public IReadOnlyList<string> Aliases { get; }
}

/// <summary>
/// The persisted names, versions and aliases of the event types: an event is written under its name and version, and a
/// stored row is read back by its name or one of its aliases.
/// </summary>
/// <remarks>Xpandables.Generators builds it at compile time from <see cref="EventNameAttribute"/> and
/// <see cref="EventNameAliasAttribute"/> for every event of the application and of the Xpandables-referencing assemblies,
/// and the generated <c>AddXCacheTypesGenerated()</c> registers it as a singleton; nothing is read by reflection.</remarks>
public sealed class EventTypeRegistry
{
	private readonly FrozenDictionary<Type, EventTypeInfo> _byType;
	private readonly FrozenDictionary<string, EventTypeInfo> _byName;

	/// <summary>Initializes the registry.</summary>
	/// <param name="types">The event types.</param>
	/// <exception cref="ArgumentNullException"><paramref name="types"/> or one of its items is <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException">A type is given twice, or two types claim one name or alias.</exception>
	public EventTypeRegistry(IEnumerable<EventTypeInfo> types)
	{
		ArgumentNullException.ThrowIfNull(types);

		var byType = new Dictionary<Type, EventTypeInfo>();
		var byName = new Dictionary<string, EventTypeInfo>(StringComparer.Ordinal);
		foreach (EventTypeInfo info in types)
		{
			ArgumentNullException.ThrowIfNull(info, nameof(types));
			if (!byType.TryAdd(info.Type, info))
			{
				throw new ArgumentException($"The event type '{info.Type.FullName}' is registered twice.", nameof(types));
			}

			foreach (string name in info.Aliases.Prepend(info.Name))
			{
				if (byName.TryGetValue(name, out EventTypeInfo? owner))
				{
					if (!ReferenceEquals(owner, info))
					{
						throw new ArgumentException(
							$"'{owner.Type.FullName}' and '{info.Type.FullName}' both resolve the event name '{name}'.", nameof(types));
					}

					continue;
				}

				byName.Add(name, info);
			}
		}

		_byType = byType.ToFrozenDictionary();
		_byName = byName.ToFrozenDictionary(StringComparer.Ordinal);
	}

	/// <summary>Gets the registered event types.</summary>
	public IReadOnlyCollection<EventTypeInfo> Types => _byType.Values;

	/// <summary>Returns the name and the version an event of <paramref name="eventType"/> is written with.</summary>
	/// <param name="eventType">The event's runtime type.</param>
	/// <returns>The description of the type.</returns>
	/// <exception cref="InvalidOperationException">The type is not registered.</exception>
	public EventTypeInfo GetInfo(Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);

		return _byType.TryGetValue(eventType, out EventTypeInfo? info)
			? info
			: throw new InvalidOperationException(
				$"The event type '{eventType.FullName}' is not registered: the generated AddXCacheTypesGenerated() registers " +
				"every accessible event type of the application; a registry built by hand must list it.");
	}

	/// <summary>Returns the event type stored under <paramref name="eventName"/> (its name or an alias).</summary>
	/// <param name="eventName">The stored name.</param>
	/// <returns>The description of the type.</returns>
	/// <exception cref="UnknownEventTypeException">No type is registered under the name.</exception>
	public EventTypeInfo Resolve(string eventName) =>
		TryResolve(eventName, out EventTypeInfo? info)
			? info
			: throw new UnknownEventTypeException(
				$"No event type is registered under the name '{eventName}' (as its name or an alias).")
			{ EventName = eventName };

	/// <summary>Tries to find the event type stored under <paramref name="eventName"/> (its name or an alias).</summary>
	/// <param name="eventName">The stored name.</param>
	/// <param name="info">The description of the type, when found.</param>
	/// <returns><see langword="true"/> when a type is registered under the name.</returns>
	public bool TryResolve(string eventName, [NotNullWhen(true)] out EventTypeInfo? info)
	{
		ArgumentNullException.ThrowIfNull(eventName);

		return _byName.TryGetValue(eventName, out info);
	}
}

/// <summary>
/// Thrown when a stored event's name resolves to no registered event type (neither a name nor an alias).
/// </summary>
public sealed class UnknownEventTypeException : InvalidOperationException
{
	/// <summary>Initializes a new instance of the <see cref="UnknownEventTypeException"/> class.</summary>
	public UnknownEventTypeException()
	{
	}

	/// <summary>Initializes a new instance of the <see cref="UnknownEventTypeException"/> class with a message.</summary>
	/// <param name="message">The message.</param>
	public UnknownEventTypeException(string message)
		: base(message)
	{
	}

	/// <summary>Initializes a new instance of the <see cref="UnknownEventTypeException"/> class with a message and an inner
	/// exception.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The inner exception.</param>
	public UnknownEventTypeException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>Gets the stored name that resolved to no type.</summary>
	public string EventName { get; init; } = string.Empty;
}
