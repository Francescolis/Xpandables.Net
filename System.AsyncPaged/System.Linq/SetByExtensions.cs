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
/// Provides key-based set operations for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// These mirror the <c>ExceptBy</c>, <c>IntersectBy</c> and <c>UnionBy</c> operators of
/// <see cref="AsyncEnumerable"/>, including the cancellation-aware asynchronous key selector
/// overloads, so that a keyed set operation does not drop the sequence back to a plain
/// <see cref="IAsyncEnumerable{T}"/>.
/// <para>
/// <b>Pagination Note:</b> the source pagination metadata is preserved as-is; it may no longer match
/// the element count once elements have been removed. Use
/// <see cref="MaterializationExtensions.MaterializeAsync{TSource}(IAsyncPagedEnumerable{TSource}, CancellationToken)"/>
/// when an accurate post-filter count is required.
/// </para>
/// </remarks>
[OwnsPagedOperators("ExceptBy", "IntersectBy", "UnionBy")]
public static partial class SetByExtensions
{
	#region ExceptBy

	/// <summary>
	/// Produces the set difference of two sequences according to a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The sequence whose elements are returned when their key is not present in <paramref name="other"/>.</param>
	/// <param name="other">The sequence of keys to exclude from the source sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the set difference.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> ExceptBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TKey> other,
		Func<TSource, TKey> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.ExceptBy(other, (element, _) => new ValueTask<TKey>(keySelector(element)), comparer);
	}

	/// <summary>
	/// Produces the set difference of two sequences according to an asynchronous key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The sequence whose elements are returned when their key is not present in <paramref name="other"/>.</param>
	/// <param name="other">The sequence of keys to exclude from the source sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the set difference.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> ExceptBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TKey> other,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);
		ArgumentNullException.ThrowIfNull(keySelector);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var excluded = new HashSet<TKey>(comparer);
			await foreach (TKey key in other.WithCancellation(ct).ConfigureAwait(false))
			{
				excluded.Add(key);
			}

			var yielded = new HashSet<TKey>(comparer);
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = await keySelector(item, ct).ConfigureAwait(false);
				if (!excluded.Contains(key) && yielded.Add(key))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region IntersectBy

	/// <summary>
	/// Produces the set intersection of two sequences according to a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The sequence whose distinct elements are returned when their key is present in <paramref name="other"/>.</param>
	/// <param name="other">The sequence of keys to intersect with.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the set intersection.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> IntersectBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TKey> other,
		Func<TSource, TKey> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.IntersectBy(other, (element, _) => new ValueTask<TKey>(keySelector(element)), comparer);
	}

	/// <summary>
	/// Produces the set intersection of two sequences according to an asynchronous key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The sequence whose distinct elements are returned when their key is present in <paramref name="other"/>.</param>
	/// <param name="other">The sequence of keys to intersect with.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the set intersection.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> IntersectBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TKey> other,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);
		ArgumentNullException.ThrowIfNull(keySelector);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var included = new HashSet<TKey>(comparer);
			await foreach (TKey key in other.WithCancellation(ct).ConfigureAwait(false))
			{
				included.Add(key);
			}

			var yielded = new HashSet<TKey>(comparer);
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = await keySelector(item, ct).ConfigureAwait(false);
				if (included.Contains(key) && yielded.Add(key))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region UnionBy

	/// <summary>
	/// Produces the set union of two sequences according to a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">The second sequence whose distinct elements form the union.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the set union.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> UnionBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TSource> other,
		Func<TSource, TKey> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.UnionBy(other, (element, _) => new ValueTask<TKey>(keySelector(element)), comparer);
	}

	/// <summary>
	/// Produces the set union of two sequences according to an asynchronous key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">The second sequence whose distinct elements form the union.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the set union.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> UnionBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TSource> other,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);
		ArgumentNullException.ThrowIfNull(keySelector);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var seen = new HashSet<TKey>(comparer);

			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (seen.Add(await keySelector(item, ct).ConfigureAwait(false)))
				{
					yield return item;
				}
			}

			await foreach (TSource item in other.WithCancellation(ct).ConfigureAwait(false))
			{
				if (seen.Add(await keySelector(item, ct).ConfigureAwait(false)))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
