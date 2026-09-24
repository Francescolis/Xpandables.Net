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
using System.ComponentModel;
using System.Events.DomainEvents;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Represents an event intended for integration between different systems or services.
/// </summary>
/// <remarks>Integration events are typically used to communicate changes or actions across service boundaries in
/// distributed systems, such as in event-driven or microservices architectures. Implementations should ensure that
/// integration events are serializable and suitable for transport over messaging infrastructure.</remarks>
public interface IIntegrationEvent : IEvent
{
	/// <summary>
	/// Gets the key that orders this event relative to others, or <see langword="null"/> when its order
	/// does not matter. The scheduler delivers the events sharing a key one after another, in outbox order;
	/// events without a key may be delivered concurrently.
	/// </summary>
	/// <remarks>An event derived from a domain event is keyed by its stream, so that the events of one
	/// aggregate reach consumers in the order they happened.</remarks>
	[Text.Json.Serialization.JsonIgnore]
	string? OrderingKey => null;

	/// <summary>
	/// Sets the causation identifier of the event.
	/// </summary>
	/// <param name="causationId">The causation identifier to set.</param>
	/// <returns>The integration event with the specified causation identifier.</returns>
	IIntegrationEvent WithCausation(string causationId);

	/// <summary>
	/// Sets the correlation identifier of the event.
	/// </summary>
	/// <param name="correlationId">The correlation identifier to set.</param>
	/// <returns>The integration event with the specified correlation identifier.</returns>
	IIntegrationEvent WithCorrelation(string correlationId);
}

/// <summary>
/// Defines a contract for integration events that encapsulate a domain event of a specified type.
/// </summary>
/// <remarks>Implementations of this interface are used to propagate domain events across service or application
/// boundaries, enabling integration between distributed systems. The generic type parameter allows for strong typing of
/// the underlying domain event.</remarks>
/// <typeparam name="TDomainEvent">The type of domain event associated with the integration event. Must implement <see cref="IDomainEvent"/> and cannot
/// be null. Covariant: any integration event built from a domain event is an
/// <c>IIntegrationEvent&lt;IDomainEvent&gt;</c>.</typeparam>
public interface IIntegrationEvent<out TDomainEvent> : IIntegrationEvent
	where TDomainEvent : notnull, IDomainEvent
{
	/// <summary>
	/// Gets the domain event this integration event was built from.
	/// </summary>
	TDomainEvent DomainEvent { get; }

	/// <summary>
	/// Sets the causation identifier of the event.
	/// </summary>
	/// <param name="causationId">The causation identifier to set.</param>
	/// <returns>The integration event with the specified causation identifier.</returns>
	new IIntegrationEvent<TDomainEvent> WithCausation(string causationId);
	[EditorBrowsable(EditorBrowsableState.Never)]
	IIntegrationEvent IIntegrationEvent.WithCausation(string causationId) =>
		WithCausation(causationId);

	/// <summary>
	/// Sets the correlation identifier of the event.
	/// </summary>
	/// <param name="correlationId">The correlation identifier to set.</param>
	/// <returns>The integration event with the specified correlation identifier.</returns>
	new IIntegrationEvent<TDomainEvent> WithCorrelation(string correlationId);
	[EditorBrowsable(EditorBrowsableState.Never)]
	IIntegrationEvent IIntegrationEvent.WithCorrelation(string correlationId) =>
		WithCorrelation(correlationId);
}

/// <summary>
/// Represents the base type for events intended to be published across service boundaries in an integration scenario.
/// </summary>
/// <remarks>Integration events are used to communicate significant changes or actions between different systems
/// or microservices. Derive from this type to define events that should be handled by external subscribers.</remarks>
public abstract record IntegrationEvent : EventBase, IIntegrationEvent
{
	/// <inheritdoc />
	public virtual IIntegrationEvent WithCausation(string causationId) =>
		this with { CausationId = causationId };

	/// <inheritdoc />
	public virtual IIntegrationEvent WithCorrelation(string correlationId) =>
		this with { CorrelationId = correlationId };

	/// <inheritdoc />
	/// <remarks>Override it to deliver the events of one entity in order; the default is unordered.</remarks>
	[Text.Json.Serialization.JsonIgnore]
	public virtual string? OrderingKey => null;
}

/// <summary>
/// Represents the base integration event that encapsulates a domain event of the specified type for use in distributed
/// systems or event-driven architectures.
/// </summary>
/// <typeparam name="TDomainEvent">The type of the domain event associated with this integration event. Must implement <see cref="IDomainEvent"/> and
/// cannot be null.</typeparam>
public abstract record IntegrationEvent<TDomainEvent> : IntegrationEvent, IIntegrationEvent<TDomainEvent>
	where TDomainEvent : notnull, IDomainEvent
{
	/// <summary>
	/// Gets the domain event associated with this instance.
	/// </summary>
	public TDomainEvent DomainEvent { get; init; }

	/// <inheritdoc />
	/// <remarks>The stream of the domain event: the events of one aggregate are delivered in order.</remarks>
	[Text.Json.Serialization.JsonIgnore]
	public override string? OrderingKey =>
		DomainEvent is { } domainEvent && domainEvent.StreamId != Guid.Empty ? domainEvent.StreamId.ToString("N") : null;

	/// <summary>
	/// Initializes a new instance of the <see cref="IntegrationEvent{TDomainEvent}" /> class.
	/// </summary>
	/// <param name="domainEvent">The domain event.</param>
	protected IntegrationEvent(TDomainEvent domainEvent) =>
		DomainEvent = domainEvent ?? throw new ArgumentNullException(nameof(domainEvent));

	/// <inheritdoc/>
	[Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0047:Remove unnecessary parentheses", Justification = "<Pending>")]
	public override IIntegrationEvent<TDomainEvent> WithCausation(string causationId) =>
		(IIntegrationEvent<TDomainEvent>)(base.WithCausation(causationId));

	/// <inheritdoc/>
	[Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0047:Remove unnecessary parentheses", Justification = "<Pending>")]
	public override IIntegrationEvent<TDomainEvent> WithCorrelation(string correlationId) =>
		(IIntegrationEvent<TDomainEvent>)(base.WithCorrelation(correlationId));
}
