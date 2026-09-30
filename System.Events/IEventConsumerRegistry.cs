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
	/// Returns the wrappers whose consumers receive an event of <paramref name="eventType"/>, in dispatch order. By default,
	/// the wrapper of that exact type; <see cref="StaticEventConsumerRegistry"/> also returns those of its base types and
	/// interfaces, most-derived first.
	/// </summary>
	/// <param name="eventType">The runtime type of the event.</param>
	/// <returns>The wrappers, possibly none.</returns>
	IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) =>
		TryGetWrapper(eventType, out IEventConsumerWrapper? wrapper) ? [wrapper] : [];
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
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);
		return _resolved.GetOrAdd(eventType, static (type, mapper) => ResolveWrappers(mapper, type), _mapper);
	}

	private readonly ConcurrentDictionary<Type, IEventConsumerWrapper[]> _resolved = new();

	/// <summary>
	/// The wrappers of <paramref name="eventType"/>, its base classes and its interfaces: the exact type first, then the
	/// base classes from the most derived, then the interfaces. Built from the registered wrappers' types, without walking
	/// the event type's interfaces by reflection.
	/// </summary>
	internal static IEventConsumerWrapper[] ResolveWrappers(IReadOnlyDictionary<Type, IEventConsumerWrapper> wrappers, Type eventType) =>
		InDispatchOrder(wrappers.Values.Where(wrapper => wrapper.EventType.IsAssignableFrom(eventType)), eventType);

	// The consumers of the event's own type first, then of its base types (most derived first), then of its interfaces;
	// stable, so wrappers of one rank keep their order.
	internal static IEventConsumerWrapper[] InDispatchOrder(IEnumerable<IEventConsumerWrapper> wrappers, Type eventType) =>
		[.. wrappers
			.OrderBy(wrapper => wrapper.EventType == eventType ? 0 : wrapper.EventType.IsInterface ? 2 : 1)
			.ThenByDescending(wrapper => Depth(wrapper.EventType))];

	private static int Depth(Type type)
	{
		int depth = 0;
		for (Type? current = type.BaseType; current is not null; current = current.BaseType)
		{
			depth++;
		}

		return depth;
	}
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
	private readonly ConcurrentDictionary<Type, Resolved> _resolved = new();
	private long _version;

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
		Invalidate();
	}

	/// <summary>
	/// Unregisters the mapping for the specified event type.
	/// </summary>
	/// <remarks>Use this method to remove an event type mapping when it is no longer needed. If the event
	/// type was not previously registered, the method returns false and no action is taken.</remarks>
	/// <typeparam name="TEvent">The event type to unregister. Must be a reference type that implements <see cref="IEvent"/>.</typeparam>
	/// <returns>true if the mapping for the specified event type was successfully removed; otherwise, false.</returns>
	public bool Unregister<TEvent>()
		where TEvent : class, IEvent
	{
		bool removed = _mapper.TryRemove(typeof(TEvent), out _);
		Invalidate();
		return removed;
	}

	/// <summary>
	/// Gets the wrappers of the consumers of <paramref name="eventType"/>, its base types and its interfaces, most-derived
	/// first (as <see cref="StaticEventConsumerRegistry.GetWrappers"/>).
	/// </summary>
	/// <param name="eventType">The runtime type of the published event.</param>
	/// <returns>The wrappers to dispatch to, in order.</returns>
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);

		// Entries carry the version they were resolved at: one resolved while a registration changed is superseded, never
		// kept (a lookup racing Register could otherwise store the old list after the change cleared the cache).
		long version = Interlocked.Read(ref _version);
		if (_resolved.TryGetValue(eventType, out Resolved? resolved) && resolved.Version == version)
		{
			return resolved.Wrappers;
		}

		IEventConsumerWrapper[] wrappers = StaticEventConsumerRegistry.ResolveWrappers(_mapper, eventType);
		_resolved[eventType] = new Resolved(version, wrappers);
		return wrappers;
	}

	/// <summary>Changes on every <see cref="Register{TEvent}"/> and <see cref="Unregister{TEvent}"/>.</summary>
	internal long Version => Interlocked.Read(ref _version);

	// Called after the mapper changed: entries resolved before are superseded by the new version.
	private void Invalidate() => Interlocked.Increment(ref _version);

	private sealed record Resolved(long Version, IEventConsumerWrapper[] Wrappers);

	/// <inheritdoc/>
	public bool TryGetWrapper(Type eventType, [NotNullWhen(true)] out IEventConsumerWrapper? wrapper) =>
		_mapper.TryGetValue(eventType, out wrapper);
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
	public IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType)
	{
		ArgumentNullException.ThrowIfNull(eventType);

		long version = dynamicRegistry.Version;
		if (_merged.TryGetValue(eventType, out Merged? merged) && merged.Version == version)
		{
			return merged.Wrappers;
		}

		IReadOnlyList<IEventConsumerWrapper> dynamic = dynamicRegistry.GetWrappers(eventType);
		IEventConsumerWrapper[] wrappers = dynamic.Count == 0
			? [.. staticRegistry.GetWrappers(eventType)]
			: StaticEventConsumerRegistry.InDispatchOrder(
				[.. dynamic, .. staticRegistry.GetWrappers(eventType).Where(wrapper => !dynamic.Any(d => d.EventType == wrapper.EventType))],
				eventType);
		_merged[eventType] = new Merged(version, wrappers);
		return wrappers;
	}

	private readonly ConcurrentDictionary<Type, Merged> _merged = new();

	private sealed record Merged(long Version, IEventConsumerWrapper[] Wrappers);
}
