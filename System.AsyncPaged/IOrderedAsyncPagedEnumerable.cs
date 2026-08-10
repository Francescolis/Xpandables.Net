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

namespace System.Collections.Generic;

/// <summary>
/// Represents a paged asynchronous sequence whose elements are sorted, and which can accept
/// additional subordinate sort keys.
/// </summary>
/// <remarks>
/// This is the paged counterpart of <see cref="Linq.IOrderedEnumerable{TElement}"/>. It exists so that
/// <c>ThenBy</c> and <c>ThenByDescending</c> can refine an ordering established by <c>OrderBy</c>
/// or <c>OrderByDescending</c> without the sequence losing its pagination metadata.
/// <para>
/// Sorting is stable: elements that compare equal under every applied key keep their source order.
/// </para>
/// <para>
/// Unlike <see cref="IAsyncPagedEnumerable{T}"/>, the element type cannot be a ref struct, because a
/// sort key selector is a <see cref="Func{T, TResult}"/>.
/// </para>
/// </remarks>
/// <typeparam name="TElement">The element type of the sequence.</typeparam>
public interface IOrderedAsyncPagedEnumerable<out TElement> : IAsyncPagedEnumerable<TElement>
{
    /// <summary>
    /// Performs a subsequent ordering of the elements using the specified key.
    /// </summary>
    /// <remarks>
    /// The new key is subordinate to every key already applied: it only breaks ties between
    /// elements the existing keys consider equal. This is the primitive that <c>ThenBy</c> and
    /// <c>ThenByDescending</c> are built on; prefer those operators in application code.
    /// </remarks>
    /// <typeparam name="TKey">The type of the key produced by <paramref name="keySelector"/>.</typeparam>
    /// <param name="keySelector">A function to extract the subordinate key from an element.</param>
    /// <param name="comparer">A comparer for the key, or <see langword="null"/> to use <see cref="Comparer{T}.Default"/>.</param>
    /// <param name="descending"><see langword="true"/> to sort the subordinate key in descending order.</param>
    /// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TElement}"/> carrying the additional key.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keySelector"/> is null.</exception>
    IOrderedAsyncPagedEnumerable<TElement> CreateOrderedEnumerable<TKey>(
        Func<TElement, TKey> keySelector,
        IComparer<TKey>? comparer,
        bool descending);
}
