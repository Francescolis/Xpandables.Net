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
using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events;

/// <summary>
/// Provides functionalities for event-based publish-subscribe communication.
/// Manages subscriptions for various event types and facilitates publishing events
/// to the subscribed handlers.
/// </summary>
/// <param name="handlerRegistry">The registry of the DI consumers.</param>
/// <param name="scopeFactory">Without an ambient request scope, the consumers of one publish are resolved in one scope
/// created from it; without it, each consumer wrapper creates its own.</param>
public sealed class EventPublisherSubscriber(
	IEventConsumerRegistry handlerRegistry,
	IServiceScopeFactory? scopeFactory = null) : IDisposable, IEventPublisher, IEventSubscriber
{
	// Subscriptions change rarely and publishing is the hot path: the subscriptions are edited under a lock, and each
	// publish reads the invokers cached for its runtime event type. A snapshot is built and stored under the lock, and a
	// change removes, under the same lock, the snapshots of the event types it affects: no stale snapshot is kept.
	private readonly Lock _gate = new();
	private readonly Dictionary<Type, EventHandlerCollection> _subscribers = [];
	private readonly ConcurrentDictionary<Type, Func<IEvent, CancellationToken, Task>[]> _snapshots = new();

	/// <inheritdoc/>
	public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
		where TEvent : class, IEvent
	{
		ArgumentNullException.ThrowIfNull(@event);

		Type eventType = @event.GetType();

		// Handlers are keyed by the type they subscribed to, which is not necessarily the runtime type of the event: a
		// subscriber to a base type or interface is invoked for a derived instance too. Each handler carries an invoker
		// closed over its own subscribed type.
		Func<IEvent, CancellationToken, Task>[] invokers = InvokersOf(eventType);

		// The consumers of the event's type, base types and interfaces, most-derived first, one after another.
		IReadOnlyList<IEventConsumerWrapper> wrappers = handlerRegistry.GetWrappers(eventType);

		if (invokers.Length == 0)
		{
			if (wrappers.Count == 0)
			{
				Trace.WriteLine($"No handlers found for event type {eventType.Name}. Event ID: {@event.EventId}");
				return;
			}

			await ConsumeInOrderAsync(wrappers, @event, cancellationToken).ConfigureAwait(false);
			return;
		}

		var tasks = new Task[invokers.Length + (wrappers.Count > 0 ? 1 : 0)];
		for (int index = 0; index < invokers.Length; index++)
		{
			tasks[index] = Invoke(invokers[index], @event, cancellationToken);
		}

		if (wrappers.Count > 0)
		{
			tasks[^1] = ConsumeInOrderAsync(wrappers, @event, cancellationToken);
		}

		await (tasks.Length == 1 ? tasks[0] : Task.WhenAll(tasks)).ConfigureAwait(false);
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
		=> TryGetHandlersOf(typeof(TEvent), out EventHandlerCollection? handlers) && handlers.RemoveSyncHandler(consumer);

	/// <inheritdoc/>
	public bool Unsubscribe<TEvent>(Func<TEvent, CancellationToken, Task> consumer) where TEvent : class, IEvent
		=> TryGetHandlersOf(typeof(TEvent), out EventHandlerCollection? handlers) && handlers.RemoveAsyncHandler(consumer);

	/// <inheritdoc/>
	public bool Unsubscribe<TEvent>(IEventConsumer<TEvent> consumer) where TEvent : class, IEvent
		=> TryGetHandlersOf(typeof(TEvent), out EventHandlerCollection? handlers) && handlers.RemoveServiceHandler(consumer);

	/// <inheritdoc/>
	public void Dispose()
	{
		lock (_gate)
		{
			_subscribers.Clear();
			_snapshots.Clear();
		}
	}

	private async Task ConsumeInOrderAsync(IReadOnlyList<IEventConsumerWrapper> wrappers, IEvent @event, CancellationToken cancellationToken)
	{
		// Without an ambient scope, the wrappers of one publish share one scope: a consumer of a base type and a consumer
		// of the derived type see the same scoped services (each wrapper would otherwise create its own). Only wrappers
		// that may resolve from a scope count: the dynamic registry's hold their consumers.
		if (scopeFactory is not null && RequestScopeAccessor.Current is null && ScopedWrappers(wrappers) > 1)
		{
			AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				using (RequestScopeAccessor.BeginScope(scope.ServiceProvider))
				{
					await ConsumeEachAsync(wrappers, @event, cancellationToken).ConfigureAwait(false);
				}
			}

			return;
		}

		await ConsumeEachAsync(wrappers, @event, cancellationToken).ConfigureAwait(false);
	}

	private static int ScopedWrappers(IReadOnlyList<IEventConsumerWrapper> wrappers)
	{
		int count = 0;
		foreach (IEventConsumerWrapper wrapper in wrappers)
		{
			if (wrapper is not IDirectEventConsumerWrapper)
			{
				count++;
			}
		}

		return count;
	}

	private static async Task ConsumeEachAsync(IReadOnlyList<IEventConsumerWrapper> wrappers, IEvent @event, CancellationToken cancellationToken)
	{
		foreach (IEventConsumerWrapper wrapper in wrappers)
		{
			await wrapper.ConsumeAsync(@event, cancellationToken).ConfigureAwait(false);
		}
	}

	private EventHandlerCollection GetOrCreateHandlersOf<TEvent>() where TEvent : class, IEvent
	{
		lock (_gate)
		{
			if (!_subscribers.TryGetValue(typeof(TEvent), out EventHandlerCollection? handlers))
			{
				handlers = new EventHandlerCollection(this, typeof(TEvent));
				_subscribers.Add(typeof(TEvent), handlers);
			}

			return handlers;
		}
	}

	private bool TryGetHandlersOf(Type eventType, [Diagnostics.CodeAnalysis.NotNullWhen(true)] out EventHandlerCollection? handlers)
	{
		lock (_gate)
		{
			return _subscribers.TryGetValue(eventType, out handlers);
		}
	}

	// Applies a subscription change under the lock and drops the snapshots of the event types it reaches (the subscribed
	// type and the types derived from it); the others stay valid.
	private bool Change(Type subscribedType, Func<bool> change)
	{
		lock (_gate)
		{
			bool changed = change();
			if (changed)
			{
				foreach (Type eventType in _snapshots.Keys)
				{
					if (subscribedType.IsAssignableFrom(eventType))
					{
						_ = _snapshots.TryRemove(eventType, out _);
					}
				}
			}

			return changed;
		}
	}

	private Func<IEvent, CancellationToken, Task>[] InvokersOf(Type eventType)
	{
		if (_snapshots.TryGetValue(eventType, out Func<IEvent, CancellationToken, Task>[]? invokers))
		{
			return invokers;
		}

		lock (_gate)
		{
			if (_snapshots.TryGetValue(eventType, out invokers))
			{
				return invokers;
			}

			var built = new List<Func<IEvent, CancellationToken, Task>>();
			foreach (KeyValuePair<Type, EventHandlerCollection> entry in _subscribers)
			{
				if (entry.Key.IsAssignableFrom(eventType))
				{
					entry.Value.AppendInvokersTo(built);
				}
			}

			invokers = [.. built];
			_snapshots[eventType] = invokers;
			return invokers;
		}
	}

	// A handler that throws before returning its task (a synchronous one) must not stop the others.
	private static Task Invoke(Func<IEvent, CancellationToken, Task> invoker, IEvent @event, CancellationToken cancellationToken)
	{
		try
		{
			return invoker(@event, cancellationToken);
		}
#pragma warning disable CA1031 // Not swallowed: the faulted task is awaited with the others and surfaces the exception.
		catch (Exception exception)
#pragma warning restore CA1031
		{
			return Task.FromException(exception);
		}
	}

	/// <summary>
	/// Holds the handlers subscribed against one event type.
	/// </summary>
	/// <remarks>
	/// Each handler is stored as the original delegate or consumer (the identity used by Unsubscribe) paired
	/// with an invoker that casts the published event to the subscribed type. Keeping the cast at the
	/// subscription site is what makes dispatch by runtime type type-safe. The lists are only touched under the
	/// publisher's lock.
	/// </remarks>
	private sealed class EventHandlerCollection(EventPublisherSubscriber owner, Type subscribedType)
	{
		private readonly HandlerList _syncHandlers = new();
		private readonly HandlerList _asyncHandlers = new();
		private readonly HandlerList _serviceHandlers = new();

		public void AppendInvokersTo(List<Func<IEvent, CancellationToken, Task>> invokers)
		{
			Append(_syncHandlers, invokers);
			Append(_asyncHandlers, invokers);
			Append(_serviceHandlers, invokers);
		}

		public void AddSyncHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> owner.Change(subscribedType, () => _syncHandlers.Add(handler, invoker));

		public void AddAsyncHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> owner.Change(subscribedType, () => _asyncHandlers.Add(handler, invoker));

		public void AddServiceHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> owner.Change(subscribedType, () => _serviceHandlers.Add(handler, invoker));

		public bool RemoveSyncHandler(object handler) => owner.Change(subscribedType, () => _syncHandlers.Remove(handler));
		public bool RemoveAsyncHandler(object handler) => owner.Change(subscribedType, () => _asyncHandlers.Remove(handler));
		public bool RemoveServiceHandler(object handler) => owner.Change(subscribedType, () => _serviceHandlers.Remove(handler));

		private static void Append(HandlerList handlers, List<Func<IEvent, CancellationToken, Task>> invokers)
		{
			foreach (Func<IEvent, CancellationToken, Task> invoker in handlers.Invokers)
			{
				invokers.Add(invoker);
			}
		}
	}

	// The handlers of one kind in subscription order; a set of their identities makes a duplicate subscription an O(1) no-op.
	private sealed class HandlerList
	{
		private readonly List<(object Instance, Func<IEvent, CancellationToken, Task> Invoker)> _items = [];
		private readonly HashSet<object> _instances = [];

		public IEnumerable<Func<IEvent, CancellationToken, Task>> Invokers => _items.Select(static item => item.Invoker);

		// Subscribing the same handler twice keeps one subscription, as before.
		public bool Add(object instance, Func<IEvent, CancellationToken, Task> invoker)
		{
			if (!_instances.Add(instance))
			{
				return false;
			}

			_items.Add((instance, invoker));
			return true;
		}

		public bool Remove(object instance)
		{
			if (!_instances.Remove(instance))
			{
				return false;
			}

			_items.RemoveAt(_items.FindIndex(item => item.Instance.Equals(instance)));
			return true;
		}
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
		private volatile bool _disposed;

		public void Dispose()
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;

			bool success = _handlerType switch
			{
				HandlerType.Sync => _subscriber.Unsubscribe((Action<TEvent>)_handler),
				HandlerType.Async => _subscriber.Unsubscribe((Func<TEvent, CancellationToken, Task>)_handler),
				HandlerType.Service => _subscriber.Unsubscribe((IEventConsumer<TEvent>)_handler),
				_ => false
			};

			if (!success)
			{
				Trace.WriteLine($"Failed to unsubscribe handler of type {_handlerType} for event {typeof(TEvent).Name}.");
			}
		}
	}
}
