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
#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides ordering extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("Order", "OrderDescending", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Reverse")]
public static partial class OrderingExtensions
{
	#region OrderBy / OrderByDescending

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in ascending order according to a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.OrderBy(keySelector, comparer: null);

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in ascending order by using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer) =>
		PagedOperators.WrapOrdered(source, AsyncEnumerable.OrderBy(source, keySelector, comparer));

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in descending order according to a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.OrderByDescending(keySelector, comparer: null);

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in descending order by using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer) =>
		PagedOperators.WrapOrdered(source, AsyncEnumerable.OrderByDescending(source, keySelector, comparer));

	#endregion

	#region Order / OrderDescending

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in ascending order using the default comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> Order<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
		source.Order(comparer: null);

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in ascending order using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="comparer">A comparer to compare elements, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> Order<TSource>(this IAsyncPagedEnumerable<TSource> source, IComparer<TSource>? comparer) =>
		source.OrderBy(static element => element, comparer);

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in descending order using the default comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> OrderDescending<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
		source.OrderDescending(comparer: null);

	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in descending order using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="comparer">A comparer to compare elements, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> OrderDescending<TSource>(this IAsyncPagedEnumerable<TSource> source, IComparer<TSource>? comparer) =>
		source.OrderByDescending(static element => element, comparer);

	#endregion

	#region ThenBy / ThenByDescending

	/// <summary>
	/// Performs a subsequent ascending ordering of the elements of an already ordered paged sequence.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.ThenBy(keySelector, comparer: null);

	/// <summary>
	/// Performs a subsequent ascending ordering of the elements of an already ordered paged sequence using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.CreateOrderedEnumerable(keySelector, comparer, descending: false);
	}

	/// <summary>
	/// Performs a subsequent descending ordering of the elements of an already ordered paged sequence.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.ThenByDescending(keySelector, comparer: null);

	/// <summary>
	/// Performs a subsequent descending ordering of the elements of an already ordered paged sequence using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.CreateOrderedEnumerable(keySelector, comparer, descending: true);
	}

	/// <summary>
	/// Performs a subsequent ascending ordering of the elements of an already ordered paged sequence according to
	/// a key computed asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">An asynchronous function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <exception cref="NotSupportedException">Thrown when <paramref name="source"/> does not also implement
	/// <see cref="IOrderedAsyncEnumerable{TElement}"/> (a third-party implementation); every sequence returned by
	/// this library does.</exception>
	/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not
	/// the items this operator yields.</remarks>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) =>
		ThenByAsyncKey(source, keySelector, comparer, descending: false);

	/// <summary>
	/// Performs a subsequent descending ordering of the elements of an already ordered paged sequence according to
	/// a key computed asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">An asynchronous function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <exception cref="NotSupportedException">Thrown when <paramref name="source"/> does not also implement
	/// <see cref="IOrderedAsyncEnumerable{TElement}"/> (a third-party implementation); every sequence returned by
	/// this library does.</exception>
	/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not
	/// the items this operator yields.</remarks>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) =>
		ThenByAsyncKey(source, keySelector, comparer, descending: true);

	private static IOrderedAsyncPagedEnumerable<TSource> ThenByAsyncKey<TSource, TKey>(
		IOrderedAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IComparer<TKey>? comparer,
		bool descending)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		if (source is not IOrderedAsyncEnumerable<TSource> ordered)
		{
			throw new NotSupportedException(
				$"'{source.GetType()}' does not implement IOrderedAsyncEnumerable<T>, which an asynchronous ThenBy key requires.");
		}

		// The BCL delegates to ordered.CreateOrderedAsyncEnumerable, so for this library's ordered type the result
		// is already paged and keeps the root source and the strategy, like the synchronous ThenBy.
		IOrderedAsyncEnumerable<TSource> result = descending
			? AsyncEnumerable.ThenByDescending(ordered, keySelector, comparer)
			: AsyncEnumerable.ThenBy(ordered, keySelector, comparer);

		return result as IOrderedAsyncPagedEnumerable<TSource> ?? PagedOperators.WrapOrdered(source, result);
	}

	#endregion

	#region Reverse

	/// <summary>
	/// Inverts the order of the elements in the asynchronous paged sequence.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> whose elements correspond to those of the source sequence in reverse order.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Warning:</b> This operation buffers all elements in memory before reversing,
	/// which may cause memory pressure for large sequences.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Reverse<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var list = new List<TSource>();
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				list.Add(item);
			}

			for (int i = list.Count - 1; i >= 0; i--)
			{
				ct.ThrowIfCancellationRequested();
				yield return list[i];
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
