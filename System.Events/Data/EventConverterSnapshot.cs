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
using System.Events.DomainEvents;
using System.States;

namespace System.Events.Data;

/// <summary>
/// Converts between <see cref="ISnapshotEvent"/> and <see cref="DataEventSnapshot"/>.
/// </summary>
/// <remarks>The memento is written by its own type, under its cache name: the snapshot event only declares
/// <see cref="IMemento"/>, which System.Text.Json can neither write (it sees no members) nor read back. A memento is not a
/// versioned event: its row stores version 1, and a memento that no longer reads is replaced by a full replay.</remarks>
/// <param name="typeResolver">Resolves the stored memento names to types. Cannot be null.</param>
/// <param name="serializer">The serializer of the payloads. Cannot be null.</param>
public sealed class EventConverterSnapshot(ICacheTypeResolver typeResolver, EventSerializer serializer)
	: JsonEventConverter<DataEventSnapshot, ISnapshotEvent>(serializer)
{
	private readonly ICacheTypeResolver _typeResolver = typeResolver ?? throw new ArgumentNullException(nameof(typeResolver));

	/// <inheritdoc/>
	protected override DataEventSnapshot ToData(ISnapshotEvent source)
	{
		ArgumentNullException.ThrowIfNull(source.Memento);
		return new DataEventSnapshot
		{
			KeyId = source.EventId,
			OwnerId = source.OwnerId,
			StreamVersion = source.StreamVersion,
			BusinessVersion = source.BusinessVersion,
			EventName = CacheTypeNames.Of(source.Memento.GetType()),
			EventData = Serializer.Write(source.Memento),
			CausationId = source.CausationId,
			CorrelationId = source.CorrelationId
		};
	}

	/// <inheritdoc/>
	protected override ISnapshotEvent ToEvent(DataEventSnapshot entity)
	{
		Type mementoType = _typeResolver.TryResolve(entity.EventName)
			?? throw new InvalidOperationException(
				$"The snapshot memento type '{entity.EventName}' is not registered: mark it [CacheType] (or register it " +
				"with the ICacheTypeResolver) and add it to the JSON serializer context.");

		IMemento memento = Serializer.Read(mementoType, entity.EventData) as IMemento
			?? throw new InvalidOperationException($"Failed to deserialize the snapshot memento to {mementoType.Name}.");

		return new SnapshotEvent
		{
			EventId = entity.KeyId,
			OwnerId = entity.OwnerId,
			StreamVersion = entity.StreamVersion,
			BusinessVersion = entity.BusinessVersion,
			Memento = memento,
			OccurredOn = StoredTime.AsUtc(entity.CreatedOn),
			CausationId = entity.CausationId,
			CorrelationId = entity.CorrelationId
		};
	}
}
