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
/// <param name="typeResolver">The type resolver to use for resolving event types. Cannot be null.</param>
/// <param name="converterContext">The context for event conversion. Cannot be null.</param>
public sealed class EventConverterSnapshot(ICacheTypeResolver typeResolver, IJsonSerializerContext converterContext) : IEventConverter<DataEventSnapshot, ISnapshotEvent>
{
	private readonly ICacheTypeResolver _typeResolver = typeResolver ?? throw new ArgumentNullException(nameof(typeResolver));
	private readonly IJsonSerializerContext _converterContext = converterContext ?? throw new ArgumentNullException(nameof(converterContext));

	/// <inheritdoc/>
	public DataEventSnapshot ConvertEventToData(ISnapshotEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);
		ArgumentNullException.ThrowIfNull(@event.Memento);

		// The memento is written by its own type, under its cache name: the snapshot event only declares IMemento,
		// which System.Text.Json can neither write (it sees no members) nor read back.
		Type mementoType = @event.Memento.GetType();
		try
		{
			JsonTypeInfo typeInfo = _converterContext.ResolveJsonTypeInfo(mementoType);
			string data = JsonSerializer.Serialize(@event.Memento, typeInfo);

			return new DataEventSnapshot
			{
				KeyId = @event.EventId,
				OwnerId = @event.OwnerId,
				StreamVersion = @event.StreamVersion,
				EventName = CacheTypeNames.Of(mementoType),
				EventData = data,
				CausationId = @event.CausationId,
				CorrelationId = @event.CorrelationId
			};
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException)
		{
			throw new InvalidOperationException(
				$"Failed to convert the snapshot of {mementoType.Name} to data event. " +
				"See inner exception for details.",
				exception);
		}
	}

	/// <inheritdoc/>
	public ISnapshotEvent ConvertDataToEvent(DataEventSnapshot entity)
	{
		ArgumentNullException.ThrowIfNull(entity);

		Type mementoType = _typeResolver.TryResolve(entity.EventName)
			?? throw new InvalidOperationException(
				$"The snapshot memento type '{entity.EventName}' is not registered: mark it [CacheType] (or register it " +
				"with the ICacheTypeResolver) and add it to the JSON serializer context.");
		try
		{
			JsonTypeInfo typeInfo = _converterContext.ResolveJsonTypeInfo(mementoType);
			IMemento memento = JsonSerializer.Deserialize(entity.EventData, typeInfo) as IMemento
				?? throw new InvalidOperationException(
					$"Failed to deserialize the snapshot memento to {mementoType.Name}.");

			return new SnapshotEvent
			{
				EventId = entity.KeyId,
				OwnerId = entity.OwnerId,
				StreamVersion = entity.StreamVersion,
				Memento = memento,
				OccurredOn = entity.CreatedOn,
				CausationId = entity.CausationId,
				CorrelationId = entity.CorrelationId
			};
		}
		catch (Exception exception)
			when (exception is not InvalidOperationException and not ValidationException)
		{
			throw new InvalidOperationException(
				"Failed to convert the data event to a snapshot. See inner exception for details.",
				exception);
		}
	}
}
