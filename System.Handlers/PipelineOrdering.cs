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
	/// Resolves the services of <typeparamref name="TService"/> as an array, calling the container
	/// once.
	/// </summary>
	/// <remarks>
	/// The returned array may be the container's own cached array — Microsoft.Extensions.DependencyInjection
	/// hands the same instance to every caller in a scope, and to every scope for singletons. It is
	/// therefore read-only for the caller: see <see cref="Order{TBehavior}"/>.
	/// </remarks>
	internal static TService[] Resolve<TService>(IServiceProvider provider)
		where TService : class
	{
		// One call: a container that does not return an array would otherwise construct every
		// transient service twice, once for the type test and once for the copy.
		IEnumerable<TService> services = provider.GetServices<TService>();
		return services as TService[] ?? [.. services];
	}

	/// <summary>
	/// Returns <paramref name="behaviors"/> in configured order, ascending. Behaviors without a
	/// configured order come last, and behaviors sharing an order keep their registration order.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <paramref name="behaviors"/> is never modified. It is normally the container's cached array,
	/// shared by concurrent dispatches: sorting it in place let two first dispatches interleave
	/// their writes, so that one behavior ran twice and another — possibly authorization or
	/// validation — not at all, with the corrupted order then cached for the scope.
	/// </para>
	/// <para>
	/// When the behaviors are already in order, which is the case whenever registration follows
	/// configuration, the input is returned as is and nothing is allocated. Otherwise a sorted
	/// copy is returned.
	/// </para>
	/// </remarks>
	/// <typeparam name="TBehavior">The behavior type.</typeparam>
	/// <param name="behaviors">The behaviors, in registration order. Not modified.</param>
	/// <param name="orders">The configured orders to match behavior type names against.</param>
	internal static TBehavior[] Order<TBehavior>(
		TBehavior[] behaviors,
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders)
		where TBehavior : class
	{
		// Nothing to reorder, or nothing configured to reorder it by.
		if (behaviors.Length < 2 || orders.Count == 0)
		{
			return behaviors;
		}

		IReadOnlyList<HandlerOptions.PipelineOrder> ordered =
			orders as IReadOnlyList<HandlerOptions.PipelineOrder> ?? [.. orders];

		Span<int> keys = behaviors.Length <= StackKeyCapacity
			? stackalloc int[StackKeyCapacity]
			: new int[behaviors.Length];

		keys = keys[..behaviors.Length];

		// The order of a behavior is resolved once per behavior, not once per comparison.
		bool alreadyOrdered = true;
		for (int i = 0; i < behaviors.Length; i++)
		{
			keys[i] = GetOrder(ordered, behaviors[i].GetType());
			alreadyOrdered &= i == 0 || keys[i - 1] <= keys[i];
		}

		if (alreadyOrdered)
		{
			return behaviors;
		}

		var sorted = new TBehavior[behaviors.Length];
		behaviors.CopyTo(sorted, 0);

		// Insertion sort on the private copy: stable (so registration order breaks ties) and
		// faster than introsort at the handful of behaviors a pipeline actually has.
		for (int i = 1; i < sorted.Length; i++)
		{
			int key = keys[i];
			TBehavior behavior = sorted[i];
			int j = i - 1;

			while (j >= 0 && keys[j] > key)
			{
				keys[j + 1] = keys[j];
				sorted[j + 1] = sorted[j];
				j--;
			}

			keys[j + 1] = key;
			sorted[j + 1] = behavior;
		}

		return sorted;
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

		for (int i = 0; i < orders.Count; i++)
		{
			HandlerOptions.PipelineOrder order = orders[i];

			if (name.SequenceEqual(order.PipelineName))
			{
				return order.Order;
			}
		}

		return int.MaxValue;
	}
}
