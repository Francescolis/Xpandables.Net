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

namespace System.Events.Data;

/// <summary>
/// Base of the converters that store an event as JSON through the <see cref="EventSerializer"/>: an event is written under
/// its registered name and version, and read back by its name or alias, upcast to its type's version. Any failure other than
/// <see cref="InvalidOperationException"/>, <see cref="ValidationException"/> or <see cref="ArgumentException"/> is reported
/// as an <see cref="InvalidOperationException"/>.
/// </summary>
/// <typeparam name="TDataEvent">The entity type.</typeparam>
/// <typeparam name="TEvent">The event type.</typeparam>
/// <param name="serializer">The serializer of the payloads. Cannot be null.</param>
public abstract class JsonEventConverter<TDataEvent, TEvent>(EventSerializer serializer)
	: IEventConverter<TDataEvent, TEvent>
	where TDataEvent : class, IDataEvent
	where TEvent : class, IEvent
{
	/// <summary>Gets the serializer the payloads are written and read with.</summary>
	protected EventSerializer Serializer { get; } = serializer ?? throw new ArgumentNullException(nameof(serializer));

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

	/// <summary>Maps the event to its entity; <see cref="EventSerializer.Serialize"/> gives the name, the version and the
	/// payload.</summary>
	/// <param name="source">The event.</param>
	/// <returns>The entity.</returns>
	protected abstract TDataEvent ToData(TEvent source);

	/// <summary>Maps the entity back to its event; <see cref="EventSerializer.Deserialize(string, int, string)"/> reads the
	/// payload.</summary>
	/// <param name="entity">The entity.</param>
	/// <returns>The event.</returns>
	protected abstract TEvent ToEvent(TDataEvent entity);
}
