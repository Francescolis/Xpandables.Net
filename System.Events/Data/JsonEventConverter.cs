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
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace System.Events.Data;

/// <summary>
/// Base of the converters that store an event as JSON: writes a value by its runtime type, reads it back by its type or its
/// cache name, and reports any failure other than <see cref="InvalidOperationException"/>, <see cref="ValidationException"/>
/// or <see cref="ArgumentException"/> as an <see cref="InvalidOperationException"/>.
/// </summary>
/// <typeparam name="TDataEvent">The entity type.</typeparam>
/// <typeparam name="TEvent">The event type.</typeparam>
/// <param name="typeResolver">Resolves the stored event names to types. Cannot be null.</param>
/// <param name="converterContext">The JSON serializer context of the events. Cannot be null.</param>
public abstract class JsonEventConverter<TDataEvent, TEvent>(ICacheTypeResolver typeResolver, IJsonSerializerContext converterContext)
	: IEventConverter<TDataEvent, TEvent>
	where TDataEvent : class, IDataEvent
	where TEvent : class, IEvent
{
	private readonly ICacheTypeResolver _typeResolver = typeResolver ?? throw new ArgumentNullException(nameof(typeResolver));
	private readonly IJsonSerializerContext _context = converterContext ?? throw new ArgumentNullException(nameof(converterContext));

	/// <inheritdoc/>
	public TDataEvent ConvertEventToData(TEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);
		try
		{
			return ToData(@event);
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException and not ArgumentException)
		{
			throw new InvalidOperationException(
				$"Failed to convert the event {@event.GetType().Name} to data. See inner exception for details.",
				exception);
		}
	}

	/// <inheritdoc/>
	public TEvent ConvertDataToEvent(TDataEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);
		try
		{
			return ToEvent(@event);
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException and not ArgumentException)
		{
			throw new InvalidOperationException(
				$"Failed to convert the data event {@event.EventName} to an event. See inner exception for details.",
				exception);
		}
	}

	/// <summary>Maps the event to its entity; <see cref="Write"/> gives the JSON payload.</summary>
	/// <param name="source">The event.</param>
	/// <returns>The entity.</returns>
	protected abstract TDataEvent ToData(TEvent source);

	/// <summary>Maps the entity back to its event; <see cref="Read(string, string)"/> reads the JSON payload.</summary>
	/// <param name="entity">The entity.</param>
	/// <returns>The event.</returns>
	protected abstract TEvent ToEvent(TDataEvent entity);

	/// <summary>Writes the value by its runtime type.</summary>
	/// <param name="value">The value.</param>
	/// <returns>The JSON text.</returns>
	protected string Write(object value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return JsonSerializer.Serialize(value, _context.ResolveJsonTypeInfo(value.GetType()));
	}

	/// <summary>Reads a value of the type registered under <paramref name="eventName"/>.</summary>
	/// <param name="eventName">The stored event name.</param>
	/// <param name="data">The JSON text.</param>
	/// <returns>The value.</returns>
	protected object Read(string eventName, string data) => Read(_typeResolver.Resolve(eventName), data);

	/// <summary>Reads a value of <paramref name="type"/>.</summary>
	/// <param name="type">The type to read.</param>
	/// <param name="data">The JSON text.</param>
	/// <returns>The value.</returns>
	protected object Read(Type type, string data)
	{
		ArgumentNullException.ThrowIfNull(type);
		return JsonSerializer.Deserialize(data, _context.ResolveJsonTypeInfo(type))
			?? throw new InvalidOperationException($"Failed to deserialize the event data to {type.Name}.");
	}

	/// <summary>The type registered under <paramref name="eventName"/>, or <see langword="null"/>.</summary>
	/// <param name="eventName">The stored event name.</param>
	/// <returns>The type, or <see langword="null"/>.</returns>
	protected Type? TryResolve(string eventName) => _typeResolver.TryResolve(eventName);
}
