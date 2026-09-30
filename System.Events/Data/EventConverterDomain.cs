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
/// <param name="typeResolver">The type resolver to use for resolving event types. Cannot be null.</param>
/// <param name="converterContext">The context for event conversion. Cannot be null.</param>
public sealed class EventConverterDomain(ICacheTypeResolver typeResolver, IJsonSerializerContext converterContext)
	: JsonEventConverter<DataEventDomain, IDomainEvent>(typeResolver, converterContext)
{
	/// <inheritdoc/>
	protected override DataEventDomain ToData(IDomainEvent source) => new()
	{
		KeyId = source.EventId,
		StreamId = source.StreamId,
		StreamName = source.StreamName,
		StreamVersion = source.StreamVersion,
		CorrelationId = source.CorrelationId,
		CausationId = source.CausationId,
		EventName = source.GetEventName(),
		EventData = Write(source)
	};

	/// <inheritdoc/>
	protected override IDomainEvent ToEvent(DataEventDomain entity) =>
		(IDomainEvent)Read(entity.EventName, entity.EventData);
}
