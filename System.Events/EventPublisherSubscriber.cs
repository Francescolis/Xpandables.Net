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
	// publish reads the invokers cached for its runtime event type, rebuilt only after a subscription changed.
	private readonly Lock _gate = new();
	private readonly Dictionary<Type, EventHandlerCollection> _subscribers = [];
	private readonly ConcurrentDictionary<Type, Snapshot> _snapshots = new();
	private long _version;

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
			_ = Interlocked.Increment(ref _version);
		}

		_snapshots.Clear();
	}

	private async Task ConsumeInOrderAsync(IReadOnlyList<IEventConsumerWrapper> wrappers, IEvent @event, CancellationToken cancellationToken)
	{
		// Without an ambient scope, the wrappers of one publish share one scope: a consumer of a base type and a consumer
		// of the derived type see the same scoped services (each wrapper would otherwise create its own).
		if (wrappers.Count > 1 && RequestScopeAccessor.Current is null && scopeFactory is not null)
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
				handlers = new EventHandlerCollection(this);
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

	// Applies a subscription change under the lock; a change invalidates every cached snapshot.
	private bool Change(Func<bool> change)
	{
		lock (_gate)
		{
			bool changed = change();
			if (changed)
			{
				_ = Interlocked.Increment(ref _version);
			}

			return changed;
		}
	}

	private Func<IEvent, CancellationToken, Task>[] InvokersOf(Type eventType)
	{
		if (_snapshots.TryGetValue(eventType, out Snapshot? snapshot) && snapshot.Version == Interlocked.Read(ref _version))
		{
			return snapshot.Invokers;
		}

		lock (_gate)
		{
			var invokers = new List<Func<IEvent, CancellationToken, Task>>();
			foreach (KeyValuePair<Type, EventHandlerCollection> entry in _subscribers)
			{
				if (entry.Key.IsAssignableFrom(eventType))
				{
					entry.Value.AppendInvokersTo(invokers);
				}
			}

			// Read under the lock: no change can happen between the build and its version.
			snapshot = new Snapshot(Interlocked.Read(ref _version), [.. invokers]);
		}

		_snapshots[eventType] = snapshot;
		return snapshot.Invokers;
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

	private sealed record Snapshot(long Version, Func<IEvent, CancellationToken, Task>[] Invokers);

	/// <summary>
	/// Holds the handlers subscribed against one event type.
	/// </summary>
	/// <remarks>
	/// Each handler is stored as the original delegate or consumer (the identity used by Unsubscribe) paired
	/// with an invoker that casts the published event to the subscribed type. Keeping the cast at the
	/// subscription site is what makes dispatch by runtime type type-safe. The lists are only touched under the
	/// publisher's lock.
	/// </remarks>
	private sealed class EventHandlerCollection(EventPublisherSubscriber owner)
	{
		private readonly List<Handler> _syncHandlers = [];
		private readonly List<Handler> _asyncHandlers = [];
		private readonly List<Handler> _serviceHandlers = [];

		public void AppendInvokersTo(List<Func<IEvent, CancellationToken, Task>> invokers)
		{
			Append(_syncHandlers, invokers);
			Append(_asyncHandlers, invokers);
			Append(_serviceHandlers, invokers);
		}

		public void AddSyncHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> owner.Change(() => Add(_syncHandlers, handler, invoker));

		public void AddAsyncHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> owner.Change(() => Add(_asyncHandlers, handler, invoker));

		public void AddServiceHandler(object handler, Func<IEvent, CancellationToken, Task> invoker)
			=> owner.Change(() => Add(_serviceHandlers, handler, invoker));

		public bool RemoveSyncHandler(object handler) => owner.Change(() => Remove(_syncHandlers, handler));
		public bool RemoveAsyncHandler(object handler) => owner.Change(() => Remove(_asyncHandlers, handler));
		public bool RemoveServiceHandler(object handler) => owner.Change(() => Remove(_serviceHandlers, handler));

		private static void Append(List<Handler> handlers, List<Func<IEvent, CancellationToken, Task>> invokers)
		{
			foreach (Handler handler in handlers)
			{
				invokers.Add(handler.Invoker);
			}
		}

		// Subscribing the same handler twice keeps one subscription, as before.
		private static bool Add(List<Handler> handlers, object handler, Func<IEvent, CancellationToken, Task> invoker)
		{
			if (handlers.Exists(existing => existing.Instance.Equals(handler)))
			{
				return false;
			}

			handlers.Add(new Handler(handler, invoker));
			return true;
		}

		private static bool Remove(List<Handler> handlers, object handler)
		{
			int index = handlers.FindIndex(existing => existing.Instance.Equals(handler));
			if (index < 0)
			{
				return false;
			}

			handlers.RemoveAt(index);
			return true;
		}

		private readonly record struct Handler(object Instance, Func<IEvent, CancellationToken, Task> Invoker);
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
