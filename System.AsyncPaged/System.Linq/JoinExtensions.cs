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
/// Provides join extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("GroupJoin", "Join")]
public static partial class JoinExtensions
{
	#region Join

	/// <summary>
	/// Correlates the elements of two sequences based on matching keys.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from two matching elements.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has elements of type <typeparamref name="TResult"/> that are obtained by performing an inner join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> Join<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, TInner, TResult> resultSelector)
		where TKey : notnull
	{
		return source.Join(inner, outerKeySelector, innerKeySelector, resultSelector, EqualityComparer<TKey>.Default);
	}

	/// <summary>
	/// Correlates the elements of two sequences based on matching keys. A specified equality comparer is used to compare keys.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from two matching elements.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has elements of type <typeparamref name="TResult"/> that are obtained by performing an inner join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> Join<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, TInner, TResult> resultSelector,
		IEqualityComparer<TKey>? comparer)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(inner);
		ArgumentNullException.ThrowIfNull(outerKeySelector);
		ArgumentNullException.ThrowIfNull(innerKeySelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested(); // Check cancellation before starting

			// Build lookup from inner sequence  
			var innerLookup = new Dictionary<TKey, List<TInner>>(comparer!);
			await foreach (TInner? innerElement in inner.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey innerKey = innerKeySelector(innerElement)
					?? throw new InvalidOperationException($"Inner key selector returned null for element of type '{typeof(TInner).Name}'.");
				if (!innerLookup.TryGetValue(innerKey, out List<TInner>? list))
				{
					list = [];
					innerLookup[innerKey] = list;
				}
				list.Add(innerElement);
			}

			// Join with outer sequence
			await foreach (TSource? outerElement in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey outerKey = outerKeySelector(outerElement)
					?? throw new InvalidOperationException($"Outer key selector returned null for element of type '{typeof(TSource).Name}'.");
				if (innerLookup.TryGetValue(outerKey, out List<TInner>? matchingInnerElements))
				{
					foreach (TInner? innerElement in matchingInnerElements)
					{
						ct.ThrowIfCancellationRequested();
						yield return resultSelector(outerElement, innerElement);
					}
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region GroupJoin

	/// <summary>
	/// Correlates the elements of two sequences based on equality of keys and groups the results.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from an element from the first sequence and a collection of matching elements from the second sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that contains elements of type <typeparamref name="TResult"/> that are obtained by performing a grouped join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupJoin<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, IEnumerable<TInner>, TResult> resultSelector)
		where TKey : notnull
	{
		return source.GroupJoin(inner, outerKeySelector, innerKeySelector, resultSelector, EqualityComparer<TKey>.Default);
	}

	/// <summary>
	/// Correlates the elements of two sequences based on key equality and groups the results. A specified equality comparer is used to compare keys.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from an element from the first sequence and a collection of matching elements from the second sequence.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that contains elements of type <typeparamref name="TResult"/> that are obtained by performing a grouped join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupJoin<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, IEnumerable<TInner>, TResult> resultSelector,
		IEqualityComparer<TKey>? comparer)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(inner);
		ArgumentNullException.ThrowIfNull(outerKeySelector);
		ArgumentNullException.ThrowIfNull(innerKeySelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested(); // Check cancellation before starting

			// Build lookup from inner sequence
			var innerLookup = new Dictionary<TKey, List<TInner>>(comparer!);
			await foreach (TInner? innerElement in inner.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey innerKey = innerKeySelector(innerElement)
					?? throw new InvalidOperationException($"Inner key selector returned null for element of type '{typeof(TInner).Name}'.");
				if (!innerLookup.TryGetValue(innerKey, out List<TInner>? list))
				{
					list = [];
					innerLookup[innerKey] = list;
				}
				list.Add(innerElement);
			}

			// Group join with outer sequence
			await foreach (TSource? outerElement in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey outerKey = outerKeySelector(outerElement)
					?? throw new InvalidOperationException($"Outer key selector returned null for element of type '{typeof(TSource).Name}'.");
				List<TInner> matchingInnerElements = innerLookup.TryGetValue(outerKey, out List<TInner>? list) ? list : [];
				yield return resultSelector(outerElement, matchingInnerElements);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region BCL parity: asynchronous Join and GroupJoin

	/// <summary>
	/// Correlates the elements of two sequences based on matching keys, using asynchronous selectors.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the source sequence.</param>
	/// <param name="outerKeySelector">A cancellation-aware asynchronous function to extract the join key from each source element.</param>
	/// <param name="innerKeySelector">A cancellation-aware asynchronous function to extract the join key from each inner element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous function to create a result element from two matching elements.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> of inner-join results.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> Join<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, CancellationToken, ValueTask<TKey>> outerKeySelector,
		Func<TInner, CancellationToken, ValueTask<TKey>> innerKeySelector,
		Func<TSource, TInner, CancellationToken, ValueTask<TResult>> resultSelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(inner);
		ArgumentNullException.ThrowIfNull(outerKeySelector);
		ArgumentNullException.ThrowIfNull(innerKeySelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var innerLookup = new Dictionary<TKey, List<TInner>>(comparer);
			await foreach (TInner innerElement in inner.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey innerKey = await innerKeySelector(innerElement, ct).ConfigureAwait(false);
				if (!innerLookup.TryGetValue(innerKey, out List<TInner>? bucket))
				{
					bucket = [];
					innerLookup[innerKey] = bucket;
				}

				bucket.Add(innerElement);
			}

			await foreach (TSource outerElement in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey outerKey = await outerKeySelector(outerElement, ct).ConfigureAwait(false);
				if (innerLookup.TryGetValue(outerKey, out List<TInner>? matches))
				{
					foreach (TInner innerElement in matches)
					{
						yield return await resultSelector(outerElement, innerElement, ct).ConfigureAwait(false);
					}
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Correlates the elements of two sequences based on matching keys and groups the results, using asynchronous selectors.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the source sequence.</param>
	/// <param name="outerKeySelector">A cancellation-aware asynchronous function to extract the join key from each source element.</param>
	/// <param name="innerKeySelector">A cancellation-aware asynchronous function to extract the join key from each inner element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous function to create a result element from a source element and its matches.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> of group-join results.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupJoin<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, CancellationToken, ValueTask<TKey>> outerKeySelector,
		Func<TInner, CancellationToken, ValueTask<TKey>> innerKeySelector,
		Func<TSource, IEnumerable<TInner>, CancellationToken, ValueTask<TResult>> resultSelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(inner);
		ArgumentNullException.ThrowIfNull(outerKeySelector);
		ArgumentNullException.ThrowIfNull(innerKeySelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var innerLookup = new Dictionary<TKey, List<TInner>>(comparer);
			await foreach (TInner innerElement in inner.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey innerKey = await innerKeySelector(innerElement, ct).ConfigureAwait(false);
				if (!innerLookup.TryGetValue(innerKey, out List<TInner>? bucket))
				{
					bucket = [];
					innerLookup[innerKey] = bucket;
				}

				bucket.Add(innerElement);
			}

			await foreach (TSource outerElement in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey outerKey = await outerKeySelector(outerElement, ct).ConfigureAwait(false);
				IEnumerable<TInner> matches = innerLookup.TryGetValue(outerKey, out List<TInner>? bucket)
					? bucket
					: [];

				yield return await resultSelector(outerElement, matches, ct).ConfigureAwait(false);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
