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
	/// Gets the time before which the event is not delivered: written with the command that causes it, it waits in the
	/// outbox and is published once the time is reached. <see langword="null"/>, or a time already past, delivers it on
	/// the next run.
	/// </summary>
	DateTimeOffset? NotBefore => null;

	/// <summary>
	/// Gets the key that orders the event's delivery: the outbox delivers the events of one key one after another, in the
	/// order they were enqueued, and an event waits while an earlier event of its key is not delivered (pending, failing,
	/// claimed or parked). <see langword="null"/> delivers it without order. At most 100 characters.
	/// </summary>
	/// <remarks>The aggregate store gives an event without a key and without <see cref="NotBefore"/> the stream id of the
	/// aggregate it appends.</remarks>
	string? PartitionKey => null;

	/// <summary>
	/// Sets the partition key of the event.
	/// </summary>
	/// <param name="partitionKey">The key; at most 100 characters.</param>
	/// <returns>The integration event with the specified partition key.</returns>
	IIntegrationEvent WithPartitionKey(string partitionKey);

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
/// be null.</typeparam>
public interface IIntegrationEvent<TDomainEvent> : IIntegrationEvent
	where TDomainEvent : notnull, IDomainEvent
{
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
	public DateTimeOffset? NotBefore { get; init; }

	/// <inheritdoc />
	public string? PartitionKey { get; init; }

	/// <inheritdoc />
	public virtual IIntegrationEvent WithPartitionKey(string partitionKey) =>
		this with { PartitionKey = partitionKey };

	/// <inheritdoc />
	public virtual IIntegrationEvent WithCausation(string causationId) =>
		this with { CausationId = causationId };

	/// <inheritdoc />
	public virtual IIntegrationEvent WithCorrelation(string correlationId) =>
		this with { CorrelationId = correlationId };

}

/// <summary>
/// Represents the base integration event that encapsulates a domain event of the specified type for use in distributed
/// systems or event-driven architectures.
/// </summary>
/// <typeparam name="TDomainEvent">The type of the domain event associated with this integration event. Must implement <see cref="IDomainEvent"/> and
/// cannot be null.</typeparam>
public abstract record IntegrationEvent<TDomainEvent> : IntegrationEvent, IIntegrationEvent<TDomainEvent>, IDomainEventCarrier
	where TDomainEvent : notnull, IDomainEvent
{
	/// <summary>
	/// Gets the domain event associated with this instance.
	/// </summary>
	public TDomainEvent DomainEvent { get; init; }

	/// <summary>
	/// Initializes a new instance of the <see cref="IntegrationEvent{TDomainEvent}" /> class.
	/// </summary>
	/// <param name="domainEvent">The domain event.</param>
	protected IntegrationEvent(TDomainEvent domainEvent) =>
		DomainEvent = domainEvent ?? throw new ArgumentNullException(nameof(domainEvent));

	/// <inheritdoc/>
	IDomainEvent IDomainEventCarrier.CarriedDomainEvent => DomainEvent;

	/// <inheritdoc/>
	public override IIntegrationEvent<TDomainEvent> WithCausation(string causationId) =>
		(IIntegrationEvent<TDomainEvent>)base.WithCausation(causationId);

	/// <inheritdoc/>
	public override IIntegrationEvent<TDomainEvent> WithCorrelation(string correlationId) =>
		(IIntegrationEvent<TDomainEvent>)base.WithCorrelation(correlationId);
}

/// <summary>
/// An integration event that carries the domain event it was raised for, whatever that domain event's type: lets the
/// enricher read it without knowing <c>TDomainEvent</c>.
/// </summary>
internal interface IDomainEventCarrier
{
	/// <summary>Gets the carried domain event.</summary>
	IDomainEvent CarriedDomainEvent { get; }
}
