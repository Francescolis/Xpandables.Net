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

using Microsoft.Extensions.Logging;

namespace System.Events;

/// <summary>The ambient scopes the event pipeline opens around a consumer.</summary>
internal static class EventScopes
{
	// The accessor's storage is static: this instance reads and writes the context every AsyncLocal accessor sees.
	private static readonly AsyncLocalCorrelationContextAccessor Accessor = new();

	private static readonly AsyncLocal<IntegrationEventEnvelope?> _delivery = new();

	private static readonly Func<ILogger, string?, Guid, string, IDisposable?> FailureScope =
		LoggerMessage.DefineScope<string?, Guid, string>("CorrelationId:{CorrelationId} EventId:{EventId} EventName:{EventName}");

	/// <summary>Opens the log scope of a per-event failure: the event's correlation id, id and name.</summary>
	internal static IDisposable? Failure(ILogger logger, string? correlationId, Guid eventId, string eventName) =>
		FailureScope(logger, correlationId, eventId, eventName);

	/// <summary>
	/// Makes <paramref name="correlationId"/> the ambient correlation and the event the cause, until disposed: the events
	/// a consumer appends or enqueues, and the calls it makes, carry them.
	/// </summary>
	internal static IDisposable Correlation(string? correlationId, Guid eventId) =>
		Accessor.BeginScope(new CorrelationContext { CorrelationId = correlationId, CausationId = eventId.ToString() });

	/// <summary>
	/// Makes the envelope being delivered visible to the consumers below the caller: their spans continue its trace and
	/// are named after it. The caller is an async method: the value flows into what it awaits and ends when it returns.
	/// </summary>
	internal static void FlowDelivery(IntegrationEventEnvelope envelope) => _delivery.Value = envelope;

	/// <summary>The envelope the receiver is delivering, when it carries the event <paramref name="eventId"/>; otherwise
	/// <see langword="null"/> (a consumer run outside a delivery, or for another event).</summary>
	internal static IntegrationEventEnvelope? CurrentDelivery(Guid eventId) =>
		_delivery.Value is { } envelope && envelope.EventId == eventId ? envelope : null;
}
