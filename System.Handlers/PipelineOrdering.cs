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
	/// Returns the positions of <paramref name="types"/> in pipeline order: by configured order, ascending; types
	/// without a configured order last; types sharing an order in registration order.
	/// </summary>
	/// <param name="types">The run-time types of the behaviors, in registration order.</param>
	/// <param name="orders">The configured orders to match behavior types, then type names, against.</param>
	/// <param name="defaults">
	/// The orders a behavior falls back to when <paramref name="orders"/> does not match it: the built-in behaviors keep
	/// their relative order (authorization before caching) under options that do not list them.
	/// </param>
	/// <param name="boundary">
	/// The order the pre-behaviors run at; <see cref="int.MaxValue"/> for a stage that has none.
	/// </param>
	/// <param name="before">
	/// The number of behaviors, outermost first, whose order is lower than <paramref name="boundary"/>.
	/// </param>
	/// <returns>The positions in pipeline order, or <see langword="null"/> when it is the registration order.</returns>
	internal static int[]? Order(
		Type[] types,
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
		IReadOnlyCollection<HandlerOptions.PipelineOrder>? defaults,
		int boundary,
		out int before)
	{
		before = 0;

		if (ReferenceEquals(defaults, orders))
		{
			defaults = null;
		}

		// Nothing to order, or nothing configured to order it by: every behavior is unordered, after the pre-behaviors.
		if (types.Length == 0 || (orders.Count == 0 && (defaults is null || defaults.Count == 0)))
		{
			return null;
		}

		IReadOnlyList<HandlerOptions.PipelineOrder> ordered =
			orders as IReadOnlyList<HandlerOptions.PipelineOrder> ?? [.. orders];
		IReadOnlyList<HandlerOptions.PipelineOrder> fallback =
			defaults as IReadOnlyList<HandlerOptions.PipelineOrder> ?? [.. defaults ?? []];

		int[] keys = new int[types.Length];
		int[] positions = new int[types.Length];
		for (int i = 0; i < types.Length; i++)
		{
			int order = GetOrder(ordered, types[i]);
			keys[i] = order == int.MaxValue ? GetOrder(fallback, types[i]) : order;
			positions[i] = i;
		}

		// Insertion sort: stable (so registration order breaks ties), and faster than introsort at the handful of
		// behaviors a pipeline actually has.
		bool moved = false;
		for (int i = 1; i < positions.Length; i++)
		{
			int key = keys[i];
			int position = positions[i];
			int j = i - 1;

			while (j >= 0 && keys[j] > key)
			{
				keys[j + 1] = keys[j];
				positions[j + 1] = positions[j];
				moved = true;
				j--;
			}

			keys[j + 1] = key;
			positions[j + 1] = position;
		}

		// The keys are now ascending: the behaviors before the pre-behaviors come first.
		while (before < keys.Length && keys[before] < boundary)
		{
			before++;
		}

		return moved ? positions : null;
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
