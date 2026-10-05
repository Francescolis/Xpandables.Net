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
public abstract class Aggregate : IAggregate
{
	private readonly Dictionary<Type, Action<IDomainEvent>> _eventHandlers = [];
	private readonly List<IDomainEvent> _uncommittedEvents = [];
	private long _persistedVersion = -1;
	private bool _replaying;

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
	public long ExpectedStreamVersion => _persistedVersion;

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

		// The store reads a stream in order: sort only a history that is not, and never the caller's array.
		Span<IDomainEvent> span = eventsArray.AsSpan();
		for (int index = 1; index < span.Length; index++)
		{
			if (span[index - 1].StreamVersion > span[index].StreamVersion)
			{
				span = ((IDomainEvent[])eventsArray.Clone()).AsSpan();
				span.Sort(static (a, b) => a.StreamVersion.CompareTo(b.StreamVersion));
				break;
			}
		}

		bool replaying = _replaying;
		_replaying = true;
		try
		{
			foreach (ref readonly IDomainEvent domainEvent in span)
			{
				LoadFromHistory(domainEvent);
			}
		}
		finally
		{
			_replaying = replaying;
		}
	}

	/// <inheritdoc />
	public void LoadFromHistory(IDomainEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);

		bool replaying = _replaying;
		_replaying = true;
		try
		{
			Mutate(@event);
		}
		finally
		{
			_replaying = replaying;
		}

		StreamVersion = @event.StreamVersion;
		_persistedVersion = StreamVersion;
		UpdateBusinessVersionFromEvent(@event);
	}

	/// <inheritdoc />
	public void MarkEventsAsCommitted()
	{
		_uncommittedEvents.Clear();
		_persistedVersion = StreamVersion;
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

		// Replaying runs the handlers again: an event a handler raised is already in the history, in order.
		if (_replaying)
		{
			return;
		}

		// An event of another stream would be stored under this one.
		if (StreamId != Guid.Empty && @event.StreamId != Guid.Empty && @event.StreamId != StreamId)
		{
			throw new ArgumentException(
				$"The event belongs to stream {@event.StreamId}, not to {StreamId}.",
				nameof(@event));
		}

		long nextStreamVersion = StreamVersion + 1;

		// Enforce identity for the very first event.
		if (@event.StreamId == Guid.Empty && StreamId == Guid.Empty)
		{
			throw new InvalidOperationException(
				"Aggregate is not initialized. The first event must carry a non-empty StreamId.");
		}

		// The event carries the stream: the aggregate's id when it has none, the aggregate's name when it has none, and the
		// next version. One copy stamps all three; an event that carries them already is kept as it is.
		Guid streamId = @event.StreamId == Guid.Empty ? StreamId : @event.StreamId;
		string streamName = string.IsNullOrWhiteSpace(@event.StreamName) ? StreamName : @event.StreamName;
		if (@event.StreamId != streamId
			|| !string.Equals(@event.StreamName, streamName, StringComparison.Ordinal)
			|| @event.StreamVersion != nextStreamVersion)
		{
			@event = @event.WithStream(streamId, streamName, nextStreamVersion);
		}

		Apply(@event);
	}

	/// <inheritdoc />
	public void AppendVersioningEvent<TEvent>(Func<long, TEvent> eventFactory)
		where TEvent : notnull, IDomainEvent
	{
		ArgumentNullException.ThrowIfNull(eventFactory);
		if (_replaying)
		{
			return;
		}
		AppendVersioningEvent(eventFactory(StreamVersion + 1));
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
		_ = _eventHandlers.TryAdd(typeof(TEvent), @event => handler((TEvent)@event));
	}

	/// <summary>
	/// Override to implement custom business version logic based on events. It runs for appended events (after the
	/// event's handler, so after the events that handler raised) and for replayed ones (in stream order): the logic must
	/// not depend on the order, as a count does.
	/// </summary>
	/// <param name="event">The domain event being applied.</param>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "<Pending>")]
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
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "<Pending>")]
	protected virtual bool IsSignificantBusinessEvent(IDomainEvent @event) => false;

	private void Apply(IDomainEvent @event)
	{
		// Idempotency for current unit: ignore duplicate event Ids.
		for (int i = 0; i < _uncommittedEvents.Count; i++)
		{
			if (_uncommittedEvents[i].EventId == @event.EventId)
			{
				return;
			}
		}

		if (!_eventHandlers.TryGetValue(@event.GetType(), out Action<IDomainEvent>? handler))
		{
			throw new UnauthorizedAccessException(
				$"The submitted event {@event.GetType().Name} is not authorized.");
		}

		// The version is taken and the event queued before the handler runs, so that an event the handler raises gets
		// the next version, after this one. A handler that throws takes back this event and everything it raised.
		long previousVersion = StreamVersion;
		int previousBusinessVersion = BusinessVersion;
		Guid previousId = StreamId;
		int mark = _uncommittedEvents.Count;
		if (StreamId == Guid.Empty && @event.StreamId != Guid.Empty)
		{
			StreamId = @event.StreamId;
		}

		StreamVersion = @event.StreamVersion;
		_uncommittedEvents.Add(@event);
		try
		{
			handler(@event);

			// As a replay does: the business version counts every significant event, appended or loaded.
			UpdateBusinessVersionFromEvent(@event);
		}
		catch
		{
			_uncommittedEvents.RemoveRange(mark, _uncommittedEvents.Count - mark);
			StreamVersion = previousVersion;
			BusinessVersion = previousBusinessVersion;
			StreamId = previousId;
			throw;
		}
	}

	/// <summary>Sets the identity and the persisted version of an aggregate restored from a snapshot.</summary>
	/// <param name="streamId">The stream identifier of the snapshot.</param>
	/// <param name="streamVersion">The stream version the snapshot was taken at.</param>
	/// <param name="businessVersion">The business version the snapshot was taken at.</param>
	internal void RestoreStreamPosition(Guid streamId, long streamVersion, int businessVersion)
	{
		BusinessVersion = businessVersion;
		StreamId = streamId;
		StreamVersion = streamVersion;
		_persistedVersion = streamVersion;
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
