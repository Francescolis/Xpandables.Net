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
using System.Events.IntegrationEvents;

namespace System.Events.Data;

/// <summary>
/// Converts between <see cref="IIntegrationEvent"/> and <see cref="DataEventOutbox"/>.
/// </summary>
/// <param name="serializer">The serializer of the payloads. Cannot be null.</param>
public sealed class EventConverterOutbox(EventSerializer serializer)
	: JsonEventConverter<DataEventOutbox, IIntegrationEvent>(serializer)
{
	/// <inheritdoc/>
	protected override DataEventOutbox ToData(IIntegrationEvent source)
	{
		SerializedEvent payload = Serializer.Serialize(source);
		return new()
		{
			KeyId = source.EventId,
			EventName = payload.Name,
			EventVersion = payload.Version,
			CorrelationId = source.CorrelationId,
			CausationId = source.CausationId,
			PartitionKey = source.PartitionKey,
			EventData = payload.Data
		};
	}

	/// <inheritdoc/>
	protected override IIntegrationEvent ToEvent(DataEventOutbox entity) =>
		(IIntegrationEvent)Serializer.Deserialize(entity.EventName, entity.EventVersion, entity.EventData);
}
