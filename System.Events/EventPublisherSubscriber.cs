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
using System.Collections.Concurrent;

namespace System.Events;

/// <summary>
/// Provides functionalities for event-based publish-subscribe communication.
/// Manages subscriptions for various event types and facilitates publishing events
/// to the subscribed handlers.
/// </summary>
public sealed class EventPublisherSubscriber(
	IEventConsumerRegistry handlerRegistry) : IDisposable, IEventPublisher, IEventSubscriber
{
	private readonly ConcurrentDictionary<Type, EventHandlerCollection> _subscribers = new();

	/// <inheritdoc/>
	public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
		where TEvent : class, IEvent
	{
		ArgumentNullException.ThrowIfNull(@event);

		Type eventType = @event.GetType();
		List<Exception>? failures = null;

		// Subscribers and consumers run one after another. They were started together, although consumers
		// resolved from one scope share its services (a unit of work, a connection) that are not safe for
		// concurrent use; and a subscriber throwing synchronously left the tasks already started unobserved.
		// Every handler runs even when another fails, and every failure is reported.

		// Handlers are keyed by the type they subscribed to, which is not necessarily the runtime type
		// of the event: a subscriber to a base type or interface must still be invoked for a derived
		// instance. Looking up the runtime type alone missed those subscribers entirely, and casting
		// whatever it did find to the publish-site's TEvent threw InvalidCastException when the two
		// differed. Each handler therefore carries an invoker closed over its own subscribed type.
		foreach (KeyValuePair<Type, EventHandlerCollection> entry in _subscribers)
		{
			if (!entry.Key.IsAssignableFrom(eventType))
			{
				continue;
			}

			foreach (Func<IEvent, CancellationToken, Task> invoker in entry.Value.Invokers)
			{
				failures = await EventDispatch.InvokeAsync(invoker, @event, failures, cancellationToken).ConfigureAwait(false);
			}
		}

		// Consumers of the event's type and of each of its base types and interfaces: an exact-type lookup
		// never reached a consumer of IIntegrationEvent or of a base event.
		foreach (IEventConsumerWrapper wrapper in handlerRegistry.GetWrappers(eventType))
		{
			failures = await EventDispatch.InvokeAsync(wrapper.ConsumeAsync, (object)@event, failures, cancellationToken).ConfigureAwait(false);
		}

		EventDispatch.ThrowIfAny(failures);
	}

	/// <inheritdoc/>
	public void Subscribe<TEvent>(Action<TEvent> consumer) where TEvent : class, IEvent
	{
		ArgumentNullException.ThrowIfNull(consumer);

		GetOrCreateHandlersOf<TEvent>().AddSyncHandler(consumer, (@event, _) =>
		{
			consumer((TEvent)@event);
			return Task.CompletedTask;
		});
	}

	/// <inheritdoc/>
	public void Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> consumer) where TEvent : class, IEvent
	{
		ArgumentNullException.ThrowIfNull(consumer);

		GetOrCreateHandlersOf<TEvent>().AddAsyncHandler(
			consumer,
			(@event, cancellationToken) => consumer((TEvent)@event, cancellationToken));
	}

	/// <inheritdoc/>
	public void Subscribe<TEvent>(IEventConsumer<TEvent> consumer) where TEvent : class, IEvent
	{
		ArgumentNullException.ThrowIfNull(consumer);

		GetOrCreateHandlersOf<TEvent>().AddServiceHandler(
			consumer,
			(@event, cancellationToken) => consumer.ConsumeAsync((TEvent)@event, cancellationToken));
	}

	/// <inheritdoc/>
	public IDisposable SubscribeDisposable<TEvent>(Action<TEvent> consumer) where TEvent : class, IEvent
	{
		Subscribe(consumer);
		return new SubscriptionToken<TEvent>(this, consumer, HandlerType.Sync);
	}

	/// <inheritdoc/>
	public IDisposable SubscribeDisposable<TEvent>(Func<TEvent, CancellationToken, Task> consumer) where TEvent : class, IEvent
	{
		Subscribe(consumer);
		return new SubscriptionToken<TEvent>(this, consumer, HandlerType.Async);
	}

	/// <inheritdoc/>
	public IDisposable SubscribeDisposable<TEvent>(IEventConsumer<TEvent> consumer) where TEvent : class, IEvent
	{
		Subscribe(consumer);
		return new SubscriptionToken<TEvent>(this, consumer, HandlerType.Service);
	}

	/// <inheritdoc/>
	public bool Unsubscribe<TEvent>(Action<TEvent> consumer) where TEvent : class, IEvent
		=> _subscribers.TryGetValue(typeof(TEvent), out EventHandlerCollection? handlers) && handlers.RemoveSyncHandler(consumer);

	/// <inheritdoc/>
	public bool Unsubscribe<TEvent>(Func<TEvent, CancellationToken, Task> consumer) where TEvent : class, IEvent
		=> _subscribers.TryGetValue(typeof(TEvent), out EventHandlerCollection? handlers) && handlers.RemoveAsyncHandler(consumer);

	/// <inheritdoc/>
	public bool Unsubscribe<TEvent>(IEventConsumer<TEvent> consumer) where TEvent : class, IEvent
		=> _subscribers.TryGetValue(typeof(TEvent), out EventHandlerCollection? handlers) && handlers.RemoveServiceHandler(consumer);

	/// <inheritdoc/>
	public void Dispose()
	{
		_subscribers.Clear();
	}

	private EventHandlerCollection GetOrCreateHandlersOf<TEvent>() where TEvent : class, IEvent
		=> _subscribers.GetOrAdd(typeof(TEvent), static _ => new EventHandlerCollection());

	/// <summary>
	/// Holds the handlers subscribed against one event type.
	/// </summary>
	/// <remarks>
	/// Each handler is stored as the original delegate or consumer (the identity used by Unsubscribe) paired
	/// with an invoker that casts the published event to the subscribed type. Keeping the cast at the
	/// subscription site is what makes dispatch by runtime type type-safe.
	/// </remarks>
	private sealed class EventHandlerCollection
	{
		private readonly ConcurrentDictionary<object, Func<IEvent, CancellationToken, Task>> _syncHandlers = new();
		private readonly ConcurrentDictionary<object, Func<IEvent, CancellationToken, Task>> _asyncHandlers = new();
		private readonly ConcurrentDictionary<object, Func<IEvent, CancellationToken, Task>> _serviceHandlers = new();

		public IEnumerable<Func<IEvent, CancellationToken, Task>> Invokers =>
			_syncHandlers.Values.Concat(_asyncHandlers.Values).Concat(_serviceHandlers.Values);

		public void AddSyncHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> _syncHandlers.TryAdd(handler, invoker);

		public void AddAsyncHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> _asyncHandlers.TryAdd(handler, invoker);

		public void AddServiceHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> _serviceHandlers.TryAdd(handler, invoker);

		public bool RemoveSyncHandler(object handler) => _syncHandlers.TryRemove(handler, out _);
		public bool RemoveAsyncHandler(object handler) => _asyncHandlers.TryRemove(handler, out _);
		public bool RemoveServiceHandler(object handler) => _serviceHandlers.TryRemove(handler, out _);
	}

	private enum HandlerType { Sync, Async, Service }

	private sealed class SubscriptionToken<TEvent>(
		EventPublisherSubscriber subscriber,
		object handler,
		HandlerType handlerType) : IDisposable
		where TEvent : class, IEvent
	{
#pragma warning disable CA2213 // Disposable fields should be disposed
		private readonly EventPublisherSubscriber _subscriber = subscriber;
#pragma warning restore CA2213 // Disposable fields should be disposed
		private readonly object _handler = handler;
		private readonly HandlerType _handlerType = handlerType;
		private int _disposed;

		public void Dispose()
		{
			// Atomic: two concurrent disposals both passed a check-then-set flag.
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			// False when the handler was already unsubscribed explicitly, which is not an error.
			_ = _handlerType switch
			{
				HandlerType.Sync => _subscriber.Unsubscribe((Action<TEvent>)_handler),
				HandlerType.Async => _subscriber.Unsubscribe((Func<TEvent, CancellationToken, Task>)_handler),
				HandlerType.Service => _subscriber.Unsubscribe((IEventConsumer<TEvent>)_handler),
				_ => false
			};
		}
	}
}
