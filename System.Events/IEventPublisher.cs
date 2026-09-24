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
namespace System.Events;

/// <summary>
/// Specifies the available modes for event registry behavior.
/// </summary>
/// <remarks>Use this enumeration to select how events are registered and managed within the system. The mode
/// determines whether event handlers are registered statically, dynamically, or as a composite of multiple strategies.
/// The default mode provides standard registry behavior as defined by the implementation.</remarks>
public enum EventRegistryMode
{
	/// <summary>
	/// Use the default event registry behavior: the static registry, which indexes the consumer wrappers
	/// registered at startup once.
	/// </summary>
	Default,

	/// <summary>
	/// Use static event registration where handlers are registered at compile-time and do not change at runtime.
	/// </summary>
	Static,

	/// <summary>
	/// Use dynamic event registration where handlers can be added or removed at runtime.
	/// </summary>
	Dynamic,

	/// <summary>
	/// Use a composite approach that combines both static and dynamic event registration strategies.
	/// </summary>
	Composite
}

/// <summary>
/// Defines a contract for asynchronously publishing events to all registered event handlers.
/// </summary>
/// <remarks>Implementations of this interface are responsible for delivering events to all appropriate
/// subscribers. Thread safety and delivery guarantees may vary depending on the implementation. Events are dispatched
/// based on their type, and only handlers registered for the specific event type will be invoked.</remarks>
public interface IEventPublisher
{
	/// <summary>
	/// Publishes an event asynchronously to all subscribed handlers.
	/// </summary>
	/// <typeparam name="TEvent">The type of the event being published.</typeparam>
	/// <param name="event">The event to be published.</param>
	/// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
	/// <returns>A task that represents the asynchronous publishing operation.</returns>
	/// <remarks>The built-in publishers run every handler of the event, one after another, even when one of them
	/// fails. A single failure is rethrown as it was thrown — an
	/// <see cref="IntegrationEvents.EventDeferredException"/> stays one — and several are reported together as an
	/// <see cref="AggregateException"/>.</remarks>
	/// <exception cref="AggregateException">Several handlers failed.</exception>
	[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "'event' is the domain term for this parameter, written @event in C#; renaming a parameter of a shipped public member breaks every caller that passes it by name.")]
	Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
		where TEvent : class, IEvent;
}

/// <summary>
/// Provides extension methods for publishing events asynchronously using an <see cref="IEventPublisher"/>.
/// </summary>
/// <remarks>This static class contains helper methods that simplify the process of dispatching multiple events to
/// subscribers via an event bus. All methods are thread-safe and intended for use with implementations of <see
/// cref="IEventPublisher"/>.</remarks>
public static partial class IEventPublisherExtensions
{
	/// <summary>
	/// Extension methods for <see cref="IEventPublisher"/> to simplify event publishing.
	/// </summary>
	/// <param name="eventPublisher">The event publisher instance to extend.</param>
	extension(IEventPublisher eventPublisher)
	{
		/// <summary>
		/// Publishes a collection of events, one after another, in order.
		/// </summary>
		/// <remarks>
		/// Publishing stops at the first event that fails, and its failure is rethrown as the publisher reported
		/// it: later events often depend on earlier ones. The events used to be published all at once — in no
		/// particular order, sharing the scope's services concurrently — and every failure was rewrapped in an
		/// <see cref="InvalidOperationException"/>, hiding its type.
		/// </remarks>
		/// <param name="events">The events to be published. Cannot be null. Each event in the collection will be dispatched to subscribers.</param>
		/// <param name="cancellationToken">A cancellation token that can be used to cancel the publish operation.</param>
		/// <returns>A task that represents the asynchronous publish operation.</returns>
		public async Task PublishAsync(IEnumerable<IEvent> events, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(eventPublisher);
			ArgumentNullException.ThrowIfNull(events);

			foreach (IEvent @event in events)
			{
				await eventPublisher.PublishAsync(@event, cancellationToken).ConfigureAwait(false);
			}
		}
	}
}
