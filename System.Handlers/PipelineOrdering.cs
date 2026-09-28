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

namespace System.Handlers;

/// <summary>
/// Orders pipeline behaviors by their configured <see cref="HandlerOptions.PipelineOrder"/>.
/// Shared by the request, stream and paged stream pipeline caches.
/// </summary>
internal static class PipelineOrdering
{
	/// <summary>
	/// The number of order keys held on the stack before falling back to the heap.
	/// A pipeline with more than this many behaviors of a single kind is not expected.
	/// </summary>
	private const int StackKeyCapacity = 16;

	/// <summary>
	/// Sorts <paramref name="behaviors"/> in place by configured order, ascending.
	/// Behaviors without a configured order sort last, and behaviors sharing an order
	/// keep their registration order.
	/// </summary>
	/// <typeparam name="TBehavior">The behavior type.</typeparam>
	/// <param name="behaviors">The behaviors to sort, in registration order.</param>
	/// <param name="orders">The configured orders to match behavior types, then type names, against.</param>
	/// <param name="defaults">
	/// The orders a behavior falls back to when <paramref name="orders"/> does not match it: the built-in behaviors keep
	/// their relative order (authorization before caching) under options that do not list them.
	/// </param>
	internal static void Sort<TBehavior>(
		TBehavior[] behaviors,
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
		IReadOnlyCollection<HandlerOptions.PipelineOrder>? defaults = null)
		where TBehavior : class
	{
		if (ReferenceEquals(defaults, orders))
		{
			defaults = null;
		}

		// Nothing to reorder, or nothing configured to reorder it by.
		if (behaviors.Length < 2 || (orders.Count == 0 && (defaults is null || defaults.Count == 0)))
		{
			return;
		}

		IReadOnlyList<HandlerOptions.PipelineOrder> ordered =
			orders as IReadOnlyList<HandlerOptions.PipelineOrder> ?? [.. orders];
		IReadOnlyList<HandlerOptions.PipelineOrder> fallback =
			defaults as IReadOnlyList<HandlerOptions.PipelineOrder> ?? [.. defaults ?? []];

		Span<int> keys = behaviors.Length <= StackKeyCapacity
			? stackalloc int[StackKeyCapacity]
			: new int[behaviors.Length];

		keys = keys[..behaviors.Length];

		// The order of a behavior is resolved once per behavior, not once per comparison.
		for (int i = 0; i < behaviors.Length; i++)
		{
			Type behaviorType = behaviors[i].GetType();
			int order = GetOrder(ordered, behaviorType);
			keys[i] = order == int.MaxValue ? GetOrder(fallback, behaviorType) : order;
		}

		// Insertion sort: allocation-free, stable (so registration order breaks ties),
		// and faster than introsort at the handful of behaviors a pipeline actually has.
		for (int i = 1; i < behaviors.Length; i++)
		{
			int key = keys[i];
			TBehavior behavior = behaviors[i];
			int j = i - 1;

			while (j >= 0 && keys[j] > key)
			{
				keys[j + 1] = keys[j];
				behaviors[j + 1] = behaviors[j];
				j--;
			}

			keys[j + 1] = key;
			behaviors[j + 1] = behavior;
		}
	}

	/// <summary>
	/// Resolves the configured order for a behavior type, or <see cref="int.MaxValue"/>
	/// when the type is not configured.
	/// </summary>
	private static int GetOrder(
		IReadOnlyList<HandlerOptions.PipelineOrder> orders,
		Type behaviorType)
	{
		// Generic type names carry an arity suffix ("CachingBehavior`2") that the
		// configured name does not; compare against the span before the backtick
		// rather than splitting into a new string.
		ReadOnlySpan<char> name = behaviorType.Name;
		int arity = name.IndexOf('`');

		if (arity >= 0)
		{
			name = name[..arity];
		}

		Type? definition = behaviorType.IsGenericType ? behaviorType.GetGenericTypeDefinition() : null;

		for (int i = 0; i < orders.Count; i++)
		{
			HandlerOptions.PipelineOrder order = orders[i];

			bool matches = order.BehaviorType is { } type
				? type == behaviorType || type == definition
				: name.SequenceEqual(order.PipelineName);

			if (matches)
			{
				return order.Order;
			}
		}

		return int.MaxValue;
	}
}
