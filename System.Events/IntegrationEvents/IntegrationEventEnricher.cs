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

namespace System.Events.IntegrationEvents;

/// <summary>
/// Provides a default implementation of the integration event enricher that populates correlation and causation
/// identifiers on integration events using the current event context and any wrapped domain events.
/// </summary>
/// <remarks>This enricher ensures that integration events have their CorrelationId and CausationId properties
/// set, preferring values already present on the event, then those from a wrapped domain event, and finally those from
/// the ambient event context. This is useful for maintaining event traceability across distributed systems.</remarks>
/// <param name="accessor">The accessor used to retrieve the current event context. Cannot be null.</param>
public sealed class IntegrationEventEnricher(ICorrelationContextAccessor accessor) : IIntegrationEventEnricher
{
	private readonly ICorrelationContextAccessor _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));

	/// <inheritdoc/>
	public TIntegrationEvent Enrich<TIntegrationEvent>(TIntegrationEvent @event)
		where TIntegrationEvent : class, IIntegrationEvent
	{
		ArgumentNullException.ThrowIfNull(@event);

		// Prefer values already set on the integration event
		string? correlationId = @event.CorrelationId;
		string? causationId = @event.CausationId;

		// If it wraps a domain event, prefer that next. Tested through the covariant interface: a test against
		// the class IntegrationEvent<IDomainEvent> never matched, generic classes being invariant, so the
		// domain event's identifiers were always ignored.
		if (@event is IIntegrationEvent<IDomainEvent> { DomainEvent: { } domainEvent })
		{
			correlationId ??= domainEvent.CorrelationId;
			causationId ??= domainEvent.CausationId;
		}

		// Finally fallback to ambient context
		CorrelationContext context = _accessor.Current;
		correlationId ??= context.CorrelationId;
		causationId ??= context.CausationId;

		if (correlationId == @event.CorrelationId && causationId == @event.CausationId)
		{
			return @event;
		}

		if (!string.IsNullOrWhiteSpace(correlationId))
		{
			@event = (TIntegrationEvent)@event.WithCorrelation(correlationId);
		}

		if (!string.IsNullOrWhiteSpace(causationId))
		{
			@event = (TIntegrationEvent)@event.WithCausation(causationId);
		}

		return @event;
	}
}
