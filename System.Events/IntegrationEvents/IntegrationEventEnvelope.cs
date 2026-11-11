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
namespace System.Events.IntegrationEvents;

/// <summary>
/// An integration event as it travels between processes: the outbox relay hands it to the <see cref="IEventBus"/>, and a
/// broker adapter hands the messages it receives to the <see cref="IIntegrationEventReceiver"/>. It is the wire contract of
/// the adapters: the payload is the event's UTF-8 JSON, read back by its name and version.
/// </summary>
public sealed record IntegrationEventEnvelope
{
	/// <summary>Gets the event's id: the inbox's idempotency key.</summary>
	public required Guid EventId { get; init; }

	/// <summary>Gets the event's stored name, which resolves its type.</summary>
	public required string EventName { get; init; }

	/// <summary>Gets the version of the payload's shape: a version below the type's runs the upcasters before the payload is
	/// read. The default is 1: a broker adapter must carry the version the outbox stored (<c>EventVersion</c>), or a payload
	/// of a later shape is read as version 1 and run through the upcasters.</summary>
	public int EventVersion { get; init; } = 1;

	/// <summary>Gets the key that orders the event's delivery (<see cref="IIntegrationEvent.PartitionKey"/>): a broker adapter
	/// maps it to its ordering key (a partition, a session, a message group); <see langword="null"/> for an event delivered
	/// without order.</summary>
	public string? PartitionKey { get; init; }

	/// <summary>Gets the correlation id of the flow the event belongs to.</summary>
	public string? CorrelationId { get; init; }

	/// <summary>Gets the id of what caused the event.</summary>
	public string? CausationId { get; init; }

	/// <summary>Gets the W3C <c>traceparent</c> of the operation that enqueued the event; <see langword="null"/> when none
	/// was recorded.</summary>
	public string? TraceParent { get; init; }

	/// <summary>Gets the W3C <c>tracestate</c> that goes with <see cref="TraceParent"/>.</summary>
	public string? TraceState { get; init; }

	/// <summary>Gets the event, serialized as UTF-8 JSON.</summary>
	public required ReadOnlyMemory<byte> Payload { get; init; }

	/// <summary>Gets when the event was written to the outbox (UTC).</summary>
	public required DateTime OccurredOn { get; init; }
}
