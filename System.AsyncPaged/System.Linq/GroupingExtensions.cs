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

using System.ComponentModel;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides grouping extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("GroupBy")]
public static partial class GroupingExtensions
{
	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TSource}"/> object containing a sequence of objects and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupBy(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>;
	/// a <see langword="null"/> key forms its own group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.GroupBy(keySelector, comparer: null);

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and projects the elements for each group by using a specified function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the elements in the <see cref="IGrouping{TKey, TElement}"/>.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="elementSelector">A function to map each source element to an element in the <see cref="IGrouping{TKey, TElement}"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TElement}"/> object containing a collection of objects of type <typeparamref name="TElement"/> and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or element selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupBy(source, keySelector, elementSelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>;
	/// a <see langword="null"/> key forms its own group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TSource, TElement> elementSelector) =>
		source.GroupBy(keySelector, elementSelector, comparer: null);

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and creates a result value from each group and its key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TResult">The type of the result value returned by the result selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="resultSelector">A function to create a result value from each group.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has a type argument of <typeparamref name="TResult"/> and contains one element for each group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or result selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupBy(source, keySelector, resultSelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>;
	/// a <see langword="null"/> key forms its own group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TKey, IEnumerable<TSource>, TResult> resultSelector) =>
		source.GroupBy(keySelector, resultSelector, comparer: null);
}
