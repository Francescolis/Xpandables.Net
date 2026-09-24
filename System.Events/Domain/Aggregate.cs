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
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Events.DomainEvents;

namespace System.Events.Domain;

/// <summary>
/// Represents the base class for an aggregate in a domain-driven design (DDD) context.
/// </summary>
/// <remarks>The <see cref="Aggregate"/> class provides a foundation for implementing aggregates, which are the 
/// central concept in DDD for encapsulating domain logic and ensuring consistency within a bounded context.  It manages
/// the state of the aggregate, tracks uncommitted domain events, and provides mechanisms for  replaying and applying
/// events to maintain the aggregate's state. <para> This class is designed to be extended by specific aggregate
/// implementations, which define the domain-specific  behavior and event handling logic. It enforces key invariants
/// such as monotonic stream versioning and ensures  that the aggregate's identity is properly initialized.
/// </para></remarks>
/// <remarks>An aggregate is owned by one unit of work at a time and is not safe for concurrent use.</remarks>
public abstract class Aggregate : IAggregate
{
	private readonly Dictionary<Type, Action<IDomainEvent>> _eventHandlers = [];
	private readonly List<IDomainEvent> _uncommittedEvents = [];
	private readonly HashSet<Guid> _uncommittedEventIds = [];

	/// <summary>
	/// Initializes a new instance of the <see cref="Aggregate" /> class.
	/// </summary>
	protected Aggregate() { }

	/// <inheritdoc />
	public Guid StreamId { get; protected set; } = Guid.Empty;

	/// <inheritdoc />
	public virtual string StreamName => GetType().Name;

	/// <inheritdoc />
	public long StreamVersion { get; protected set; } = -1;

	/// <inheritdoc />
	public int BusinessVersion { get; protected set; } = 1;

	/// <inheritdoc />
	public bool IsEmpty => StreamId == Guid.Empty;

	/// <inheritdoc />
	public long ExpectedStreamVersion => StreamVersion;

	/// <inheritdoc />
	public IReadOnlyCollection<IDomainEvent> GetUncommittedEvents() =>
		[.. _uncommittedEvents];

	/// <inheritdoc />
	public IReadOnlyCollection<IDomainEvent> DequeueUncommittedEvents()
	{
		IReadOnlyCollection<IDomainEvent> events = GetUncommittedEvents();
		if (events.Count > 0)
		{
			MarkEventsAsCommitted();
		}

		return events;
	}

	/// <inheritdoc />
	public void Replay(IEnumerable<IDomainEvent> history)
	{
		ArgumentNullException.ThrowIfNull(history);
		LoadFromHistory(history);
	}

	/// <inheritdoc />
	public void LoadFromHistory(IEnumerable<IDomainEvent> events)
	{
		ArgumentNullException.ThrowIfNull(events);

		IDomainEvent[] eventsArray = events as IDomainEvent[] ?? [.. events];
		if (eventsArray.Length == 0)
		{
			return;
		}

		Span<IDomainEvent> span = eventsArray.AsSpan();
		span.Sort(static (a, b) => a.StreamVersion.CompareTo(b.StreamVersion));

		foreach (ref readonly IDomainEvent domainEvent in span)
		{
			LoadFromHistory(domainEvent);
		}
	}

	/// <inheritdoc />
	public void LoadFromHistory(IDomainEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		Mutate(@event);
		StreamVersion = @event.StreamVersion;
		UpdateBusinessVersionFromEvent(@event);
	}

	/// <summary>
	/// Positions a freshly created aggregate at the version a snapshot was taken at, after its state was
	/// restored from the snapshot's memento.
	/// </summary>
	/// <remarks>The store owns the identity and version of a restored aggregate, so that an originator only
	/// restores its own state.</remarks>
	internal void RestorePosition(Guid streamId, long streamVersion)
	{
		StreamId = streamId;
		StreamVersion = streamVersion;
	}

	/// <inheritdoc />
	public void MarkEventsAsCommitted()
	{
		_uncommittedEvents.Clear();
		_uncommittedEventIds.Clear();
	}

	/// <inheritdoc />
	public void AppendEvent(IDomainEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);
		AppendVersioningEvent(@event);
	}

	/// <inheritdoc />
	public void AppendVersioningEvent(IDomainEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		long nextStreamVersion = StreamVersion + 1;

		// Enforce identity for the very first event.
		if (@event.StreamId == Guid.Empty && StreamId == Guid.Empty)
		{
			throw new InvalidOperationException(
				"Aggregate is not initialized. The first event must carry a non-empty StreamId.");
		}

		// Propagate existing StreamId when event didn't carry one.
		if (@event.StreamId == Guid.Empty && StreamId != Guid.Empty)
		{
			@event = @event.WithStreamId(StreamId);
		}

		if (string.IsNullOrWhiteSpace(@event.StreamName))
		{
			@event = @event.WithStreamName(StreamName);
		}

		@event = @event.WithStreamVersion(nextStreamVersion);
		Apply(@event);
	}

	/// <inheritdoc />
	public void AppendVersioningEvent<TEvent>(Func<long, TEvent> eventFactory)
		where TEvent : notnull, IDomainEvent
	{
		ArgumentNullException.ThrowIfNull(eventFactory);

		long nextStreamVersion = StreamVersion + 1;
		TEvent domainEvent = eventFactory(nextStreamVersion);

		if (domainEvent.StreamId == Guid.Empty && StreamId == Guid.Empty)
		{
			throw new InvalidOperationException(
				"Aggregate is not initialized. The first event must carry a non-empty StreamId.");
		}

		if (domainEvent.StreamId == Guid.Empty && StreamId != Guid.Empty)
		{
			domainEvent = (TEvent)domainEvent.WithStreamId(StreamId);
		}

		if (string.IsNullOrWhiteSpace(domainEvent.StreamName))
		{
			domainEvent = (TEvent)domainEvent.WithStreamName(StreamName);
		}

		domainEvent = (TEvent)domainEvent.WithStreamVersion(nextStreamVersion);
		Apply(domainEvent);
	}

	/// <summary>
	/// When receiving an event of type <typeparamref name="TEvent"/>, invokes the specified delegate.
	/// </summary>
	/// <typeparam name="TEvent">The type of domain event to handle. Must implement IDomainEvent and cannot be null.</typeparam>
	/// <param name="handler">The delegate to invoke when an event of type TEvent is raised. Cannot be null.</param>
	protected void On<TEvent>(Action<TEvent> handler)
		where TEvent : notnull, IDomainEvent
	{
		ArgumentNullException.ThrowIfNull(handler);

		// A typed call: no reflection, and the handler's exceptions keep their type.
		Register(typeof(TEvent), @event => handler((TEvent)@event));
	}

	/// <summary>
	/// When receiving an event of type <typeparamref name="TEvent"/>, invokes the specified delegate.
	/// </summary>
	/// <typeparam name="TEvent">The type of the event.</typeparam>
	/// <param name="handler">The event handler.</param>
	protected void On<TEvent>(Delegate handler)
		where TEvent : notnull, IDomainEvent
	{
		ArgumentNullException.ThrowIfNull(handler);
		On(typeof(TEvent), handler);
	}

	/// <summary>
	/// when receiving an event of the specified <paramref name="eventType"/>, invokes the specified <paramref name="handler"/>.
	/// </summary>
	/// <param name="eventType">The type of the event.</param>
	/// <param name="handler">The event handler.</param>
	/// <exception cref="ArgumentException">Thrown when the type is not an <see cref="IDomainEvent"/>.</exception>
	protected void On(Type eventType, Delegate handler)
	{
		ArgumentNullException.ThrowIfNull(eventType);
		ArgumentNullException.ThrowIfNull(handler);

		if (!typeof(IDomainEvent).IsAssignableFrom(eventType))
		{
			throw new ArgumentException($"The type {eventType.Name} is not an event domain.");
		}

		Register(eventType, handler as Action<IDomainEvent> ?? (@event => InvokeUntyped(handler, @event)));
	}

	private void Register(Type eventType, Action<IDomainEvent> handler) =>
		_ = _eventHandlers.TryAdd(eventType, handler);

	/// <summary>
	/// Invokes a handler registered as an untyped <see cref="Delegate"/>.
	/// </summary>
	/// <remarks><see cref="Delegate.DynamicInvoke(object[])"/> wraps whatever the handler throws in a
	/// <see cref="TargetInvocationException"/>; the original exception is rethrown with its stack trace,
	/// so that callers catching <see cref="InvalidOperationException"/> or a validation exception still
	/// see it.</remarks>
	private static void InvokeUntyped(Delegate handler, IDomainEvent @event)
	{
		try
		{
			_ = handler.DynamicInvoke(@event);
		}
		catch (TargetInvocationException exception) when (exception.InnerException is not null)
		{
			ExceptionDispatchInfo.Throw(exception.InnerException);
		}
	}

	/// <summary>
	/// Override to implement custom business version logic based on events.
	/// </summary>
	/// <param name="event">The domain event being applied.</param>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
	protected virtual void UpdateBusinessVersionFromEvent(IDomainEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		if (IsSignificantBusinessEvent(@event))
		{
			BusinessVersion++;
		}
	}

	/// <summary>
	/// Determines if an event represents a significant business change.
	/// </summary>
	/// <param name="event">The domain event to evaluate.</param>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
	protected virtual bool IsSignificantBusinessEvent(IDomainEvent @event) => false;

	private void Apply(IDomainEvent @event)
	{
		// Idempotency for current unit: ignore duplicate event Ids.
		if (_uncommittedEventIds.Contains(@event.EventId))
		{
			return;
		}

		// Ensure monotonic versioning for newly raised events.
		if (@event.StreamVersion <= StreamVersion)
		{
			long nextStreamVersion = StreamVersion + 1;
			@event = @event.WithStreamVersion(nextStreamVersion);
		}

		Mutate(@event);
		StreamVersion = @event.StreamVersion;
		_uncommittedEvents.Add(@event);
		_ = _uncommittedEventIds.Add(@event.EventId);
	}

	private void Mutate(IDomainEvent @event)
	{
		if (_eventHandlers.TryGetValue(@event.GetType(), out Action<IDomainEvent>? handler))
		{
			// Capture identity at first application.
			if (StreamId == Guid.Empty && @event.StreamId != Guid.Empty)
			{
				StreamId = @event.StreamId;
			}

			handler(@event);
		}
		else
		{
			throw new UnauthorizedAccessException(
				$"The submitted event {@event.GetType().Name} is not authorized.");
		}
	}
}
