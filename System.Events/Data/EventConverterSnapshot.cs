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
using System.Events.DomainEvents;
using System.States;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Events.Data;

/// <summary>
/// Converts between <see cref="ISnapshotEvent"/> and <see cref="DataEventSnapshot"/>.
/// </summary>
/// <remarks>
/// <para>A snapshot is stored as its memento: <see cref="DataEvent.EventName"/> holds the memento's registered
/// name (<see cref="MementoNameAttribute"/>, or its type name) and <see cref="DataEventSnapshot.EventData"/>
/// the memento serialized with its own type, next to the stream version it was taken at.</para>
/// <para>The whole snapshot event used to be serialized instead. Its memento, declared as the empty
/// <see cref="IMemento"/> interface, was written with the interface's contract — <c>{}</c> — and reading it
/// back into an interface failed: no snapshot could ever be restored.</para>
/// </remarks>
/// <param name="typeResolver">The type resolver to use for resolving memento types. Cannot be null.</param>
/// <param name="converterContext">The context for event conversion. Cannot be null.</param>
public sealed class EventConverterSnapshot(ICacheTypeResolver typeResolver, IJsonSerializerContext converterContext) : IEventConverter<DataEventSnapshot, ISnapshotEvent>
{
	private readonly ICacheTypeResolver _typeResolver = typeResolver ?? throw new ArgumentNullException(nameof(typeResolver));
	private readonly IJsonSerializerContext _converterContext = converterContext ?? throw new ArgumentNullException(nameof(converterContext));

	/// <inheritdoc/>
	public DataEventSnapshot ConvertEventToData(ISnapshotEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		IMemento memento = @event.Memento
			?? throw new InvalidOperationException($"The snapshot of '{@event.OwnerId}' has no memento.");

		try
		{
			Type mementoType = memento.GetType();
			JsonTypeInfo typeInfo = _converterContext.ResolveJsonTypeInfo(mementoType);

			return new DataEventSnapshot
			{
				KeyId = @event.EventId,
				OwnerId = @event.OwnerId,
				EventName = CacheTypeResolver.GetRegisteredName(mementoType),
				EventData = JsonSerializer.Serialize(memento, typeInfo),
				StreamVersion = @event.StreamVersion,
				CausationId = @event.CausationId,
				CorrelationId = @event.CorrelationId
			};
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException)
		{
			throw new InvalidOperationException(
				$"Failed to convert the memento {memento.GetType().Name} to a snapshot. See inner exception for details.",
				exception);
		}
	}

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">The snapshot was written before 10.1, its memento type cannot be
	/// resolved, or its data cannot be read.</exception>
	public ISnapshotEvent ConvertDataToEvent(DataEventSnapshot entity)
	{
		ArgumentNullException.ThrowIfNull(entity);

		if (entity.StreamVersion is not { } streamVersion)
		{
			throw new InvalidOperationException(
				$"The snapshot {entity.KeyId} was written before 10.1: its memento was stored as an empty object and cannot be restored.");
		}

		try
		{
			Type mementoType = _typeResolver.Resolve(entity.EventName);
			if (!typeof(IMemento).IsAssignableFrom(mementoType))
			{
				throw new InvalidOperationException(
					$"The snapshot {entity.KeyId} names '{entity.EventName}', which resolves to {mementoType.Name}, not a memento.");
			}

			JsonTypeInfo typeInfo = _converterContext.ResolveJsonTypeInfo(mementoType);
			var memento = (IMemento)(JsonSerializer.Deserialize(entity.EventData, typeInfo)
				?? throw new InvalidOperationException($"The snapshot {entity.KeyId} holds no memento."));

			return new SnapshotEvent
			{
				EventId = entity.KeyId,
				OccurredOn = entity.CreatedOn,
				OwnerId = entity.OwnerId,
				Memento = memento,
				StreamVersion = streamVersion,
				CausationId = entity.CausationId,
				CorrelationId = entity.CorrelationId
			};
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException)
		{
			throw new InvalidOperationException(
				$"Failed to read the snapshot {entity.KeyId}. See inner exception for details.",
				exception);
		}
	}
}
