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

using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace System.Events;

/// <summary>
/// Turns a stored payload of one event version into the next version, before the payload is deserialized.
/// </summary>
/// <remarks>Register it with <c>AddXEventUpcaster&lt;TUpcaster&gt;()</c>. A payload stored at version <c>n</c> of an event
/// whose type is at version <c>m &gt; n</c> runs the upcasters of versions <c>n</c> to <c>m - 1</c> in order; each reads the
/// JSON of its version from <c>source</c> and writes the JSON of the next version to <c>target</c>. The work is done on
/// JSON only (<see cref="System.Text.Json.Nodes.JsonNode"/> is convenient and AOT-safe): the payload's type at an older
/// version does not exist any more.</remarks>
public interface IEventUpcaster
{
	/// <summary>Gets the event's current name (<see cref="EventTypeInfo.Name"/>), never one of its aliases.</summary>
	string EventName { get; }

	/// <summary>Gets the version this upcaster reads; it writes version <c>FromVersion + 1</c>.</summary>
	int FromVersion { get; }

	/// <summary>Writes the payload of version <see cref="FromVersion"/> + 1 from the payload of version
	/// <see cref="FromVersion"/>.</summary>
	/// <param name="source">The payload, positioned before its first token.</param>
	/// <param name="target">The writer of the upcast payload.</param>
	void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target);
}

/// <summary>An event written for storage: its persisted name, its version and its JSON payload.</summary>
/// <param name="Name">The name the event is stored under (<see cref="EventTypeInfo.Name"/>).</param>
/// <param name="Version">The version it is stored at (<see cref="EventTypeInfo.Version"/>).</param>
/// <param name="Data">The JSON payload.</param>
public readonly record struct SerializedEvent(string Name, int Version, string Data);

/// <summary>
/// Writes an event as JSON under its persisted name and version, and reads a stored payload back by its name (or an alias)
/// and version, upcasting a payload stored at an older version first.
/// </summary>
/// <remarks>Registered as a singleton by <c>AddXEventConverters()</c>; the built-in converters store events through it, and
/// a broker adapter reads received payloads with it. It needs the <see cref="EventTypeRegistry"/> (registered by the
/// generated <c>AddX{Assembly}CacheTypes()</c> of each project), the <see cref="IJsonSerializerContext"/> of the events and the registered
/// <see cref="IEventUpcaster"/>s.</remarks>
public sealed class EventSerializer
{
	private readonly IJsonSerializerContext _context;
	private readonly FrozenDictionary<(string EventName, int FromVersion), IEventUpcaster> _upcasters;

	/// <summary>Initializes the serializer.</summary>
	/// <param name="types">The persisted names and versions of the events.</param>
	/// <param name="context">The JSON serializer context of the events.</param>
	/// <param name="upcasters">The upcasters of the stored payloads.</param>
	/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
	/// <exception cref="InvalidOperationException">Two upcasters read the same version of the same event.</exception>
	public EventSerializer(EventTypeRegistry types, IJsonSerializerContext context, IEnumerable<IEventUpcaster> upcasters)
	{
		ArgumentNullException.ThrowIfNull(types);
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(upcasters);

		Types = types;
		_context = context;

		var map = new Dictionary<(string EventName, int FromVersion), IEventUpcaster>();
		foreach (IEventUpcaster upcaster in upcasters)
		{
			ArgumentNullException.ThrowIfNull(upcaster, nameof(upcasters));
			if (!types.TryResolve(upcaster.EventName, out EventTypeInfo? info) || info.Name != upcaster.EventName
				|| upcaster.FromVersion < 1 || upcaster.FromVersion >= info.Version)
			{
				throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
					$"{upcaster.GetType().Name} reads version {upcaster.FromVersion} of '{upcaster.EventName}', which is not the current name of a registered event or has no such version to upcast from; it would never run."));
			}

			if (!map.TryAdd((upcaster.EventName, upcaster.FromVersion), upcaster))
			{
				throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
					$"Two upcasters read version {upcaster.FromVersion} of '{upcaster.EventName}': " +
					$"{map[(upcaster.EventName, upcaster.FromVersion)].GetType().Name} and {upcaster.GetType().Name}."));
			}
		}

		_upcasters = map.ToFrozenDictionary();
	}

	/// <summary>Gets the persisted names and versions of the events.</summary>
	public EventTypeRegistry Types { get; }

	/// <summary>Writes <paramref name="event"/> by its runtime type, under its registered name and version.</summary>
	/// <param name="event">The event.</param>
	/// <returns>The name, the version and the JSON payload.</returns>
	/// <exception cref="InvalidOperationException">The event's type is not registered.</exception>
	public SerializedEvent Serialize(IEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		EventTypeInfo info = Types.GetInfo(@event.GetType());
		return new SerializedEvent(info.Name, info.Version, JsonSerializer.Serialize(@event, _context.ResolveJsonTypeInfo(info.Type)));
	}

	/// <summary>Reads a stored payload back as its event, upcast to its type's version.</summary>
	/// <param name="eventName">The stored name: the type's name or one of its aliases.</param>
	/// <param name="eventVersion">The version the payload was stored at.</param>
	/// <param name="data">The JSON payload.</param>
	/// <returns>The event.</returns>
	/// <exception cref="UnknownEventTypeException">No type is registered under <paramref name="eventName"/>.</exception>
	/// <exception cref="EventUpcastException">The stored version is above the type's, or an upcaster of the chain is
	/// missing.</exception>
	public IEvent Deserialize(string eventName, int eventVersion, string data)
	{
		ArgumentNullException.ThrowIfNull(data);

		EventTypeInfo info = Types.Resolve(eventName);
		return eventVersion == info.Version
			? AsEvent(JsonSerializer.Deserialize(data, _context.ResolveJsonTypeInfo(info.Type)), info)
			: AsEvent(JsonSerializer.Deserialize(Upcast(info, eventVersion, Encoding.UTF8.GetBytes(data)), _context.ResolveJsonTypeInfo(info.Type)), info);
	}

	/// <summary>Reads a stored UTF-8 payload back as its event, upcast to its type's version.</summary>
	/// <param name="eventName">The stored name: the type's name or one of its aliases.</param>
	/// <param name="eventVersion">The version the payload was stored at.</param>
	/// <param name="utf8Data">The JSON payload, UTF-8 encoded.</param>
	/// <returns>The event.</returns>
	/// <exception cref="UnknownEventTypeException">No type is registered under <paramref name="eventName"/>.</exception>
	/// <exception cref="EventUpcastException">The stored version is above the type's, or an upcaster of the chain is
	/// missing.</exception>
	public IEvent Deserialize(string eventName, int eventVersion, ReadOnlySpan<byte> utf8Data)
	{
		EventTypeInfo info = Types.Resolve(eventName);
		return eventVersion == info.Version
			? AsEvent(JsonSerializer.Deserialize(utf8Data, _context.ResolveJsonTypeInfo(info.Type)), info)
			: AsEvent(JsonSerializer.Deserialize(Upcast(info, eventVersion, utf8Data), _context.ResolveJsonTypeInfo(info.Type)), info);
	}

	/// <summary>Writes a value by its runtime type, without a name or a version (a snapshot's memento).</summary>
	/// <param name="value">The value.</param>
	/// <returns>The JSON text.</returns>
	public string Write(object value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return JsonSerializer.Serialize(value, _context.ResolveJsonTypeInfo(value.GetType()));
	}

	/// <summary>Reads a value of <paramref name="type"/>.</summary>
	/// <param name="type">The type to read.</param>
	/// <param name="data">The JSON text.</param>
	/// <returns>The value.</returns>
	/// <exception cref="InvalidOperationException">The JSON is <c>null</c>.</exception>
	public object Read(Type type, string data)
	{
		ArgumentNullException.ThrowIfNull(type);
		ArgumentNullException.ThrowIfNull(data);
		return JsonSerializer.Deserialize(data, _context.ResolveJsonTypeInfo(type))
			?? throw new InvalidOperationException($"Failed to deserialize the data to {type.Name}.");
	}

	private static IEvent AsEvent(object? value, EventTypeInfo info) =>
		value as IEvent ?? throw new InvalidOperationException($"The payload of '{info.Name}' did not deserialize to {info.Type.Name}.");

	private byte[] Upcast(EventTypeInfo info, int storedVersion, ReadOnlySpan<byte> payload)
	{
		if (storedVersion < 1 || storedVersion > info.Version)
		{
			throw new EventUpcastException(info.Name, storedVersion, info.Version);
		}

		var buffer = new ArrayBufferWriter<byte>(payload.Length + 256);
		ReadOnlySpan<byte> input = payload;
		byte[] current = [];
		for (int version = storedVersion; version < info.Version; version++)
		{
			if (!_upcasters.TryGetValue((info.Name, version), out IEventUpcaster? upcaster))
			{
				throw new EventUpcastException(info.Name, version, info.Version);
			}

			buffer.ResetWrittenCount();
			var reader = new Utf8JsonReader(input);
			using (var writer = new Utf8JsonWriter(buffer))
			{
				upcaster.Upcast(ref reader, writer);
			}

			current = buffer.WrittenSpan.ToArray();
			input = current;
		}

		return current;
	}
}

/// <summary>
/// Thrown when a stored event payload cannot be brought to its type's version: an upcaster of the chain is missing, or the
/// payload was stored at a version above the type's.
/// </summary>
public sealed class EventUpcastException : InvalidOperationException
{
	/// <summary>Initializes a new instance of the <see cref="EventUpcastException"/> class.</summary>
	/// <param name="eventName">The event's current name.</param>
	/// <param name="fromVersion">The version no upcaster reads, or the stored version above the type's.</param>
	/// <param name="toVersion">The type's version.</param>
	public EventUpcastException(string eventName, int fromVersion, int toVersion)
		: base(fromVersion < 1
			? string.Create(CultureInfo.InvariantCulture, $"'{eventName}' is stored at invalid version {fromVersion}: versions start at 1.")
			: fromVersion > toVersion
			? string.Create(CultureInfo.InvariantCulture,
				$"'{eventName}' is stored at version {fromVersion}, above its type's version {toVersion}: the data is newer than the application.")
			: string.Create(CultureInfo.InvariantCulture,
				$"No upcaster reads version {fromVersion} of '{eventName}' on the way to version {toVersion}: register one with AddXEventUpcaster."))
	{
		EventName = eventName;
		FromVersion = fromVersion;
		ToVersion = toVersion;
	}

	/// <summary>Initializes a new instance of the <see cref="EventUpcastException"/> class.</summary>
	public EventUpcastException()
	{
	}

	/// <summary>Initializes a new instance of the <see cref="EventUpcastException"/> class with a message.</summary>
	/// <param name="message">The message.</param>
	public EventUpcastException(string message)
		: base(message)
	{
	}

	/// <summary>Initializes a new instance of the <see cref="EventUpcastException"/> class with a message and an inner
	/// exception.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The inner exception.</param>
	public EventUpcastException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>Gets the event's current name.</summary>
	public string EventName { get; } = string.Empty;

	/// <summary>Gets the version no upcaster reads, or the stored version above the type's.</summary>
	public int FromVersion { get; }

	/// <summary>Gets the type's version.</summary>
	public int ToVersion { get; }
}
