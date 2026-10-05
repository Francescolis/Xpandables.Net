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
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Rests;

/// <summary>Resolves composers and interceptors from the caller's services and orders them by their <c>Order</c>,
/// keeping registration order among equals.</summary>
internal static class RestOrdering
{
	/// <summary>Resolves every registered <typeparamref name="T"/>. A service the container cannot build (the JSON
	/// serializer context a composer needs, an interceptor's missing dependency) is a configuration error, reported
	/// before anything is sent; a provider already disposed is not.</summary>
	internal static T[] Resolve<T>(IServiceProvider services)
		where T : notnull
	{
		try
		{
			// The container's array when it is one (only read): no copy per call.
			IEnumerable<T> items = services.GetServices<T>();
			return items as T[] ?? [.. items];
		}
		catch (InvalidOperationException exception) when (exception is not ObjectDisposedException)
		{
			throw NotBuilt<T>(services, exception);
		}
	}

	/// <summary>Resolves every registered <typeparamref name="T"/> (see <see cref="Resolve{T}"/>) in ascending order.</summary>
	internal static T[] ResolveSorted<T>(IServiceProvider services, Func<T, int> order)
		where T : notnull
	{
		try
		{
			return Sort(services.GetServices<T>(), order);
		}
		catch (InvalidOperationException exception) when (exception is not ObjectDisposedException)
		{
			throw NotBuilt<T>(services, exception);
		}
	}

	// The JSON context hint only when it is the missing piece; otherwise the container's message says what is wrong.
	private static RestConfigurationException NotBuilt<T>(IServiceProvider services, InvalidOperationException exception) =>
		new(
			services.GetService<IJsonSerializerContext>() is null
				? $"The {typeof(T).Name} services could not be built: {exception.Message} The built-in composers need the " +
					"JSON serializer context: register it with AddXJsonSerializerContext()."
				: $"The {typeof(T).Name} services could not be built: {exception.Message}",
			exception);

	/// <summary>The items in ascending order, stable. The container hands out one array for services that are all
	/// singletons, the same on every call: returned as it is when already in order, otherwise sorted into a copy, kept
	/// for that array once it comes on two calls in a row (an array of transient services, new on every call, is sorted
	/// per call and not kept). Never sorted in place, and never changed by the caller.</summary>
	internal static T[] Sort<T>(IEnumerable<T> items, Func<T, int> order)
	{
		if (items is T[] source)
		{
			if (InOrder(source, order))
			{
				return source;
			}

			if (Sorted<T>.Last is { } last && ReferenceEquals(last.Source, source))
			{
				return last.Ordered;
			}

			T[] ordered = InsertionSort([.. source], order);
			int identity = RuntimeHelpers.GetHashCode(source);
			if (Sorted<T>.LastSeen == identity)
			{
				Sorted<T>.Last = new(source, ordered);
			}

			Sorted<T>.LastSeen = identity;
			return ordered;
		}

		return InsertionSort([.. items], order);
	}

	private static bool InOrder<T>(T[] items, Func<T, int> order)
	{
		for (int i = 1; i < items.Length; i++)
		{
			if (order(items[i - 1]) > order(items[i]))
			{
				return false;
			}
		}

		return true;
	}

	// The last array kept per item type, with its sorted copy: one reference, read and replaced whole. LastSeen is the
	// identity of the last array sorted (a hash: a collision only keeps a copy that is checked by reference).
	private static class Sorted<T>
	{
		internal static volatile Pair<T>? Last;
		internal static volatile int LastSeen;
	}

	private sealed record Pair<T>(T[] Source, T[] Ordered);

	/// <summary>A stable insertion sort in place: the lists hold a handful of items, and LINQ's OrderBy would allocate an
	/// ordered enumerable, keys and a map.</summary>
	private static T[] InsertionSort<T>(T[] array, Func<T, int> order)
	{
		for (int i = 1; i < array.Length; i++)
		{
			T current = array[i];
			int key = order(current);
			int j = i - 1;
			while (j >= 0 && order(array[j]) > key)
			{
				array[j + 1] = array[j];
				j--;
			}

			array[j + 1] = current;
		}

		return array;
	}
}
