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
using System.Text.Json;

namespace System.Events.Tests.Support;

/// <summary>Envelopes of test events, as the outbox hands them to the relay.</summary>
internal static class TestEnvelopes
{
	/// <summary>An envelope of <paramref name="event"/> whose payload is an empty JSON object: for the fakes that never read it.</summary>
	public static IntegrationEventEnvelope Of(IIntegrationEvent @event, string? partitionKey = null) => new()
	{
		EventId = @event.EventId,
		EventName = @event.GetType().Name,
		PartitionKey = partitionKey ?? @event.PartitionKey,
		Payload = "{}"u8.ToArray(),
		OccurredOn = @event.OccurredOn,
	};

	/// <summary>An envelope of a SQLite test event with its JSON payload, readable by the outbox's converter.</summary>
	public static IntegrationEventEnvelope Serialized(SqliteShipped shipped) => new()
	{
		EventId = shipped.EventId,
		EventName = nameof(SqliteShipped),
		PartitionKey = shipped.PartitionKey,
		Payload = JsonSerializer.SerializeToUtf8Bytes(shipped, SqliteEventsJsonContext.Default.SqliteShipped),
		OccurredOn = shipped.OccurredOn,
	};
}
