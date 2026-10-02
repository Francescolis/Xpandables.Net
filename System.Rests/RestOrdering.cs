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
namespace System.Rests;

/// <summary>Orders composers and interceptors by their <c>Order</c>, keeping registration order among equals.</summary>
internal static class RestOrdering
{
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
