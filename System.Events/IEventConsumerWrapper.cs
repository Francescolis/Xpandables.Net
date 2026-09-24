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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Events;

/// <summary>
/// Defines a wrapper for consuming events of a specific type asynchronously.
/// </summary>
/// <remarks>Implementations of this interface are responsible for processing events represented by the type
/// specified in <see cref="EventType"/>. This abstraction allows event consumer logic to be decoupled from the event
/// dispatching mechanism. Implementations should ensure thread safety if they are intended to be used
/// concurrently.</remarks>
public interface IEventConsumerWrapper
{
	/// <summary>
	/// Gets the runtime type of the event associated with this instance.
	/// </summary>
	Type EventType { get; }

	/// <summary>
	/// Consumes the specified instance asynchronously, allowing cancellation via a token.
	/// </summary>
	/// <param name="event">The object instance to be consumed. Cannot be null.</param>
	/// <param name="cancellationToken">A token that can be used to request cancellation of the asynchronous operation.</param>
	/// <returns>A task that represents the asynchronous consumption operation.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
	Task ConsumeAsync(object @event, CancellationToken cancellationToken = default);
}

/// <summary>
/// Provides a singleton-safe wrapper that resolves event consumers from the ambient service scope.
/// </summary>
/// <typeparam name="TEvent">The type of event to be consumed. Must implement <see cref="IEvent"/> and be a reference type.</typeparam>
/// <param name="rootProvider">The service provider used to resolve event consumers and create service.</param>
public sealed class EventConsumerWrapper<TEvent>(IServiceProvider rootProvider) : IEventConsumerWrapper
	where TEvent : class, IEvent
{
	private const string InboxLoggerCategory = "System.Events.Inbox";

	/// <inheritdoc />
	public Type EventType => typeof(TEvent);

	/// <inheritdoc />
	public async Task ConsumeAsync(object @event, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		if (@event is not TEvent instance)
		{
			throw new ArgumentException(
				$"Invalid event type. Expected {typeof(TEvent).Name}, but got {@event.GetType().Name}.", nameof(@event));
		}

		IServiceProvider provider = RequestScopeAccessor.Current ?? rootProvider;

		// Inbox consumption is decided here, at dispatch, rather than by rewriting registrations: the
		// rewrite only reached consumers registered before it ran, and later ones silently had no inbox.
		bool inboxEnabled = instance is IIntegrationEvent
			&& provider.GetService<InboxConsumptionMarker>() is not null;

		// One after another — they share the scope and its services — and every one of them runs: a failing
		// consumer no longer keeps the next ones from processing the event.
		List<Exception>? failures = null;

		foreach (IEventConsumer<TEvent> handler in provider.GetServices<IEventConsumer<TEvent>>())
		{
			failures = inboxEnabled && handler is IInboxConsumer
				? await EventDispatch.InvokeAsync(
					(consumer, token) => ConsumeThroughInboxAsync(provider, consumer, instance, token),
					handler, failures, cancellationToken).ConfigureAwait(false)
				: await EventDispatch.InvokeAsync(
					(consumer, token) => consumer.ConsumeAsync(instance, token),
					handler, failures, cancellationToken).ConfigureAwait(false);
		}

		EventDispatch.ThrowIfAny(failures);
	}

	private static Task ConsumeThroughInboxAsync(
		IServiceProvider provider,
		IEventConsumer<TEvent> handler,
		TEvent instance,
		CancellationToken cancellationToken)
	{
		// The store is scoped: resolving it per consumer returns the scope's instance.
		ILogger logger = provider.GetService<ILoggerFactory>()?.CreateLogger(InboxLoggerCategory) ?? NullLogger.Instance;

		return InboxConsumption.ConsumeAsync(
			handler,
			InboxConsumption.ResolveName(handler),
			instance,
			(IIntegrationEvent)instance,
			provider.GetRequiredService<IInboxStore>(),
			logger,
			cancellationToken);
	}
}

/// <summary>
/// Provides a wrapper that holds a direct reference to a collection of event consumer instances.
/// Intended for use with <see cref="DynamicEventConsumerRegistry"/> where consumers are provided
/// at runtime rather than resolved from the DI container.
/// </summary>
/// <typeparam name="TEvent">The type of event to be consumed. Must implement <see cref="IEvent"/> and be a reference type.</typeparam>
/// <param name="handlers">The collection of event consumers that will be invoked to process events of type <typeparamref name="TEvent"/>.</param>
internal sealed class DirectEventConsumerWrapper<TEvent>(IEnumerable<IEventConsumer<TEvent>> handlers) : IEventConsumerWrapper
	where TEvent : class, IEvent
{
	/// <inheritdoc />
	public Type EventType => typeof(TEvent);

	/// <inheritdoc />
	public async Task ConsumeAsync(object @event, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(@event);

		if (@event is not TEvent instance)
		{
			throw new ArgumentException($"Invalid event type. Expected {typeof(TEvent).Name}, but got {@event.GetType().Name}.", nameof(@event));
		}

		List<Exception>? failures = null;

		foreach (IEventConsumer<TEvent> handler in handlers)
		{
			failures = await EventDispatch.InvokeAsync(
				(consumer, token) => consumer.ConsumeAsync(instance, token),
				handler, failures, cancellationToken).ConfigureAwait(false);
		}

		EventDispatch.ThrowIfAny(failures);
	}
}
