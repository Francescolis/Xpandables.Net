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

namespace System.Events.Data;

/// <summary>
/// Converts between <see cref="IDomainEvent"/> and <see cref="DataEventDomain"/>.
/// </summary>
/// <param name="serializer">The serializer of the payloads. Cannot be null.</param>
public sealed class EventConverterDomain(EventSerializer serializer)
	: JsonEventConverter<DataEventDomain, IDomainEvent>(serializer)
{
	/// <inheritdoc/>
	protected override DataEventDomain ToData(IDomainEvent source)
	{
		SerializedEvent payload = Serializer.Serialize(source);
		return new()
		{
			KeyId = source.EventId,
			StreamId = source.StreamId,
			StreamName = source.StreamName,
			StreamVersion = source.StreamVersion,
			CorrelationId = source.CorrelationId,
			CausationId = source.CausationId,
			EventName = payload.Name,
			EventVersion = payload.Version,
			EventData = payload.Data
		};
	}

	/// <inheritdoc/>
	protected override IDomainEvent ToEvent(DataEventDomain entity) =>
		(IDomainEvent)Serializer.Deserialize(entity.EventName, entity.EventVersion, entity.EventData);
}
