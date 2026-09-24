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
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events;

/// <summary>
/// Defines a registry for retrieving event consumer wrappers based on event type.
/// </summary>
/// <remarks>Implementations of this interface allow consumers to query for registered event consumer wrappers
/// associated with a specific event type. This is typically used in event-driven architectures to resolve consumers
/// dynamically at runtime.</remarks>
public interface IEventConsumerRegistry
{
	/// <summary>
	/// Attempts to retrieve an event consumer wrapper associated with the specified event type.
	/// </summary>
	/// <param name="eventType">The type of the event for which to obtain the consumer wrapper. Cannot be null.</param>
	/// <param name="wrapper">When this method returns, contains the event consumer wrapper for the specified event type if found; otherwise,
	/// null. This parameter is passed uninitialized.</param>
	/// <returns>true if a consumer wrapper for the specified event type was found; otherwise, false.</returns>
	bool TryGetWrapper(Type eventType, [NotNullWhen(true)] out IEventConsumerWrapper? wrapper);

	/// <summary>
	/// Gets every consumer wrapper that applies to an event of runtime type <paramref name="eventType"/>: the
	/// wrappers of that type and of each of its base types and interfaces.
	/// </summary>
	/// <remarks>
	/// <see cref="TryGetWrapper"/> matches the exact type only, so a consumer of a base event type or of an
	/// interface — <c>IEventConsumer&lt;IIntegrationEvent&gt;</c>, say — was never invoked. The default
	/// implementation keeps that exact-type behaviour for registries that do not override it.
	/// </remarks>
	/// <param name="eventType">The runtime type of the event.</param>
	/// <returns>The applicable wrappers, the most specific first; empty when there are none.</returns>
	IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) =>
		TryGetWrapper(eventType, out IEventConsumerWrapper? wrapper) ? [wrapper] : [];
}

/// <summary>
/// Selects the wrappers that apply to an event type.
/// </summary>
internal static class EventConsumerWrappers
{
	/// <summary>
	/// Returns the wrappers whose event type is <paramref name="eventType"/> or one of its base types or
	/// interfaces, one per event type, the most specific first.
	/// </summary>
	public static IEventConsumerWrapper[] Applicable(IEnumerable<IEventConsumerWrapper> wrappers, Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);

		var byType = new Dictionary<Type, IEventConsumerWrapper>();
		foreach (IEventConsumerWrapper wrapper in wrappers)
		{
			if (wrapper.EventType.IsAssignableFrom(eventType))
			{
				// Last registration wins, as for an exact-type lookup.
				byType[wrapper.EventType] = wrapper;
			}
		}

		return byType.Count == 0
			? []
			: [.. byType.Values.OrderByDescending(static w => Depth(w.EventType))];
	}

	private static int Depth(Type type)
	{
		if (type.IsInterface)
		{
			return -1;
		}

		int depth = 0;
		for (Type? current = type.BaseType; current is not null; current = current.BaseType)
		{
			depth++;
		}

		return depth;
	}
}

/// <summary>
/// Provides a registry for event consumer wrappers, enabling efficient lookup of consumers by event type.
/// </summary>
/// <remarks>This registry queries the service provider for wrappers on each call, preferring the ambient
/// request scope provider (via <see cref="RequestScopeAccessor.Current"/>) when available, and falling back
/// to the root provider. This avoids captive dependency issues when scoped wrappers are registered.</remarks>
/// <param name="rootProvider">The root service provider used as fallback when no ambient request scope exists.</param>
public sealed class EventConsumerRegistry(IServiceProvider rootProvider) : IEventConsumerRegistry
{
	/// <inheritdoc/>
	public bool TryGetWrapper(Type eventType, [NotNullWhen(true)] out IEventConsumerWrapper? wrapper)
	{
		IServiceProvider provider = RequestScopeAccessor.Current ?? rootProvider;
		wrapper = provider.GetServices<IEventConsumerWrapper>()
			.LastOrDefault(w => w.EventType == eventType);
		return wrapper is not null;
	}

	/// <inheritdoc/>
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) =>
		EventConsumerWrappers.Applicable(
			(RequestScopeAccessor.Current ?? rootProvider).GetServices<IEventConsumerWrapper>(),
			eventType);
}

/// <summary>
/// Provides a thread-safe registry for event consumer wrappers, allowing lookup of consumers by event type.
/// </summary>
/// <remarks>This registry is immutable after construction and is safe for concurrent access. Wrappers are
/// resolved from the service provider at construction time. Attempting to register multiple wrappers for
/// the same event type will result in only one being stored.</remarks>
/// <param name="serviceProvider">The service provider used to resolve registered <see cref="IEventConsumerWrapper"/> instances.</param>
public sealed class StaticEventConsumerRegistry(IServiceProvider serviceProvider) : IEventConsumerRegistry
{
	// Last registration wins. ToImmutableDictionary throws on a duplicate key, so registering two
	// wrappers for one event type failed at construction rather than being resolvable.
	private readonly FrozenDictionary<Type, IEventConsumerWrapper> _mapper =
		BuildMap(serviceProvider);

	// The applicable wrappers per runtime event type, computed once: the set of wrappers never changes.
	private readonly ConcurrentDictionary<Type, IEventConsumerWrapper[]> _applicable = new();

	private static FrozenDictionary<Type, IEventConsumerWrapper> BuildMap(IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(serviceProvider);

		Dictionary<Type, IEventConsumerWrapper> map = [];

		foreach (IEventConsumerWrapper wrapper in serviceProvider.GetServices<IEventConsumerWrapper>())
		{
			map[wrapper.EventType] = wrapper;
		}

		return map.ToFrozenDictionary();
	}

	/// <inheritdoc/>
	public bool TryGetWrapper(Type eventType, [NotNullWhen(true)] out IEventConsumerWrapper? wrapper) =>
		_mapper.TryGetValue(eventType, out wrapper);

	/// <inheritdoc/>
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) =>
		_applicable.GetOrAdd(eventType, static (type, map) => EventConsumerWrappers.Applicable(map.Values, type), _mapper);
}

/// <summary>
/// Provides a thread-safe registry for associating event types with their corresponding event consumer wrappers.
/// </summary>
/// <remarks>This class enables dynamic registration and unregistration of event consumers for specific event types
/// at runtime. It is designed for concurrent access and can be safely used in multi-threaded environments. Typically,
/// consumers use this registry to manage event consumer lifetimes and to resolve consumers for event
/// dispatching.</remarks>
public sealed class DynamicEventConsumerRegistry : IEventConsumerRegistry
{
	private readonly ConcurrentDictionary<Type, IEventConsumerWrapper> _mapper = [];

	/// <summary>
	/// Registers a collection of event consumers for the specified event type.
	/// </summary>
	/// <typeparam name="TEvent">The type of event to associate with the consumers. Must implement <see cref="IEvent"/>.</typeparam>
	/// <param name="handlers">An enumerable collection of event consumers to be registered for the event type <typeparamref name="TEvent"/>.
	/// Cannot be null.</param>
	public void Register<TEvent>(IEnumerable<IEventConsumer<TEvent>> handlers)
		where TEvent : class, IEvent
	{
		var wrapper = new DirectEventConsumerWrapper<TEvent>(handlers);
		_mapper[typeof(TEvent)] = wrapper;
	}

	/// <summary>
	/// Unregisters the mapping for the specified event type.
	/// </summary>
	/// <remarks>Use this method to remove an event type mapping when it is no longer needed. If the event
	/// type was not previously registered, the method returns false and no action is taken.</remarks>
	/// <typeparam name="TEvent">The event type to unregister. Must be a reference type that implements <see cref="IEvent"/>.</typeparam>
	/// <returns>true if the mapping for the specified event type was successfully removed; otherwise, false.</returns>
	public bool Unregister<TEvent>()
		where TEvent : class, IEvent =>
		_mapper.TryRemove(typeof(TEvent), out _);

	/// <inheritdoc/>
	public bool TryGetWrapper(Type eventType, [NotNullWhen(true)] out IEventConsumerWrapper? wrapper) =>
		_mapper.TryGetValue(eventType, out wrapper);

	/// <inheritdoc/>
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) =>
		EventConsumerWrappers.Applicable(_mapper.Values, eventType);
}

/// <summary>
/// Provides a composite event consumer registry that delegates event consumer lookups to both static and dynamic
/// registries.
/// </summary>
/// <remarks>This registry attempts to retrieve event consumer wrappers from the dynamic registry first, then falls
/// back to the static registry if not found. It is useful when both static and dynamic event consumer
/// registration mechanisms are required in an application.</remarks>
/// <param name="staticRegistry">The static event consumer registry used for resolving event consumers registered at compile time. Cannot be null.</param>
/// <param name="dynamicRegistry">The dynamic event consumer registry used for resolving event consumers registered at runtime. Cannot be null.</param>
public sealed class CompositeEventConsumerRegistry(
	StaticEventConsumerRegistry staticRegistry,
	DynamicEventConsumerRegistry dynamicRegistry) : IEventConsumerRegistry
{
	/// <inheritdoc/>
	public bool TryGetWrapper(Type eventType, [NotNullWhen(true)] out IEventConsumerWrapper? wrapper) =>
		dynamicRegistry.TryGetWrapper(eventType, out wrapper)
		|| staticRegistry.TryGetWrapper(eventType, out wrapper);

	/// <inheritdoc/>
	/// <remarks>For an event type registered in both, the dynamic wrapper replaces the static one, as in
	/// <see cref="TryGetWrapper"/>.</remarks>
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType)
	{
		IReadOnlyList<IEventConsumerWrapper> dynamicWrappers = dynamicRegistry.GetWrappers(eventType);
		IReadOnlyList<IEventConsumerWrapper> staticWrappers = staticRegistry.GetWrappers(eventType);

		if (dynamicWrappers.Count == 0)
		{
			return staticWrappers;
		}

		// Dynamic wrappers are listed last so that they win over a static one of the same type.
		return EventConsumerWrappers.Applicable([.. staticWrappers, .. dynamicWrappers], eventType);
	}
}
