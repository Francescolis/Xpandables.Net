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
			return [.. services.GetServices<T>()];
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

	/// <summary>A stable insertion sort into a new array (never the container's): the lists hold a handful of items,
	/// and LINQ's OrderBy would allocate an ordered enumerable, keys and a map on every send.</summary>
	internal static T[] Sort<T>(IEnumerable<T> items, Func<T, int> order)
	{
		T[] array = [.. items];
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
