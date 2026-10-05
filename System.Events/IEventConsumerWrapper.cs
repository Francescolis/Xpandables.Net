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

using Microsoft.Extensions.DependencyInjection;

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
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "<Pending>")]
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
	// Resolved on the first publish made without an ambient scope, then kept: the wrapper is a singleton of the root.
	private IServiceScopeFactory? _scopeFactory;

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

		if (RequestScopeAccessor.Current is { } provider)
		{
			await ConsumeAsync(provider, instance, cancellationToken).ConfigureAwait(false);
			return;
		}

		// Without an ambient request scope (a publish from an endpoint, a background service or a broker callback), the
		// consumers get a scope of their own: resolving them from the root provider would capture their scoped services.
		IServiceScopeFactory scopeFactory = _scopeFactory ??= rootProvider.GetRequiredService<IServiceScopeFactory>();
		AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			using (RequestScopeAccessor.BeginScope(scope.ServiceProvider))
			{
				await ConsumeAsync(scope.ServiceProvider, instance, cancellationToken).ConfigureAwait(false);
			}
		}
	}

	private static async Task ConsumeAsync(IServiceProvider provider, TEvent instance, CancellationToken cancellationToken)
	{
		foreach (IEventConsumer<TEvent> handler in provider.GetServices<IEventConsumer<TEvent>>())
		{
			await handler.ConsumeAsync(instance, cancellationToken).ConfigureAwait(false);
		}
	}
}

/// <summary>
/// Provides a wrapper that holds a direct reference to a collection of event consumer instances.
/// Intended for use with <see cref="DynamicEventConsumerRegistry"/> where consumers are provided
/// at runtime rather than resolved from the DI container.
/// </summary>
/// <typeparam name="TEvent">The type of event to be consumed. Must implement <see cref="IEvent"/> and be a reference type.</typeparam>
/// <param name="handlers">The collection of event consumers that will be invoked to process events of type <typeparamref name="TEvent"/>.</param>
internal sealed class DirectEventConsumerWrapper<TEvent>(IEnumerable<IEventConsumer<TEvent>> handlers) : IDirectEventConsumerWrapper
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

		foreach (IEventConsumer<TEvent> handler in handlers)
		{
			await handler.ConsumeAsync(instance, cancellationToken).ConfigureAwait(false);
		}
	}
}

// A wrapper that holds its consumers: it resolves nothing from a service scope.
internal interface IDirectEventConsumerWrapper : IEventConsumerWrapper;
