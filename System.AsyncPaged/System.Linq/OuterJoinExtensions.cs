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
/// Provides outer join operations for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// These mirror the <c>LeftJoin</c> and <c>RightJoin</c> operators of <see cref="AsyncEnumerable"/>.
/// As in the BCL, the unmatched side is passed to the result selector as <see langword="default"/>,
/// so a result selector must be prepared to receive a null (or default) element.
/// <para>
/// <b>Pagination Note:</b> the source pagination metadata is preserved as-is. A right join is driven
/// by the inner sequence, so the retained metadata describes the source, not the produced count.
/// </para>
/// </remarks>
[OwnsPagedOperators("LeftJoin", "RightJoin")]
public static partial class OuterJoinExtensions
{
	#region LeftJoin

	/// <summary>
	/// Correlates elements of two sequences, producing a result for every source element even when it has no match.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the source sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each source element.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each inner element.</param>
	/// <param name="resultSelector">A function to create a result element; the inner element is <see langword="default"/> when unmatched.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one result per source element, or one per match.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> LeftJoin<TSource, TInner, TKey, TResult>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, TInner?, TResult> resultSelector,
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

			Dictionary<TKey, List<TInner>> lookup = await BuildLookupAsync(inner, innerKeySelector, comparer, ct).ConfigureAwait(false);

			await foreach (TSource outerElement in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey outerKey = outerKeySelector(outerElement)
					?? throw new InvalidOperationException($"Outer key selector returned null for element of type '{typeof(TSource).Name}'.");

				if (lookup.TryGetValue(outerKey, out List<TInner>? matches))
				{
					foreach (TInner innerElement in matches)
					{
						ct.ThrowIfCancellationRequested();
						yield return resultSelector(outerElement, innerElement);
					}
				}
				else
				{
					yield return resultSelector(outerElement, default);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region RightJoin

	/// <summary>
	/// Correlates elements of two sequences, producing a result for every inner element even when it has no match.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the source sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each source element.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each inner element.</param>
	/// <param name="resultSelector">A function to create a result element; the source element is <see langword="default"/> when unmatched.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one result per inner element, or one per match.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	/// <remarks>
	/// <b>Warning:</b> the source sequence is buffered into a lookup before any element is produced,
	/// because a right join is driven by the inner sequence.
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> RightJoin<TSource, TInner, TKey, TResult>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource?, TInner, TResult> resultSelector,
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

			Dictionary<TKey, List<TSource>> lookup = await BuildLookupAsync(source, outerKeySelector, comparer, ct).ConfigureAwait(false);

			await foreach (TInner innerElement in inner.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey innerKey = innerKeySelector(innerElement)
					?? throw new InvalidOperationException($"Inner key selector returned null for element of type '{typeof(TInner).Name}'.");

				if (lookup.TryGetValue(innerKey, out List<TSource>? matches))
				{
					foreach (TSource outerElement in matches)
					{
						ct.ThrowIfCancellationRequested();
						yield return resultSelector(outerElement, innerElement);
					}
				}
				else
				{
					yield return resultSelector(default, innerElement);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	/// <summary>
	/// Buffers a sequence into a key lookup, preserving the encounter order within each key.
	/// </summary>
	private static async ValueTask<Dictionary<TKey, List<TElement>>> BuildLookupAsync<TElement, TKey>(
		IAsyncEnumerable<TElement> source,
		Func<TElement, TKey> keySelector,
		IEqualityComparer<TKey> comparer,
		CancellationToken ct)
		where TKey : notnull
	{
		var lookup = new Dictionary<TKey, List<TElement>>(comparer);

		await foreach (TElement element in source.WithCancellation(ct).ConfigureAwait(false))
		{
			TKey key = keySelector(element)
				?? throw new InvalidOperationException($"Key selector returned null for element of type '{typeof(TElement).Name}'.");

			if (!lookup.TryGetValue(key, out List<TElement>? bucket))
			{
				bucket = [];
				lookup[key] = bucket;
			}

			bucket.Add(element);
		}

		return lookup;
	}

	#region BCL parity: asynchronous outer joins

	/// <summary>
	/// Correlates elements of two sequences using asynchronous selectors, producing a result for every source element.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the source sequence.</param>
	/// <param name="outerKeySelector">A cancellation-aware asynchronous function to extract the join key from each source element.</param>
	/// <param name="innerKeySelector">A cancellation-aware asynchronous function to extract the join key from each inner element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous result selector; the inner element is <see langword="default"/> when unmatched.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one result per source element, or one per match.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> LeftJoin<TSource, TInner, TKey, TResult>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, CancellationToken, ValueTask<TKey>> outerKeySelector,
		Func<TInner, CancellationToken, ValueTask<TKey>> innerKeySelector,
		Func<TSource, TInner?, CancellationToken, ValueTask<TResult>> resultSelector,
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

			Dictionary<TKey, List<TInner>> lookup = await BuildLookupAsync(inner, innerKeySelector, comparer, ct).ConfigureAwait(false);

			await foreach (TSource outerElement in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey outerKey = await outerKeySelector(outerElement, ct).ConfigureAwait(false);

				if (lookup.TryGetValue(outerKey, out List<TInner>? matches))
				{
					foreach (TInner innerElement in matches)
					{
						yield return await resultSelector(outerElement, innerElement, ct).ConfigureAwait(false);
					}
				}
				else
				{
					yield return await resultSelector(outerElement, default, ct).ConfigureAwait(false);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Correlates elements of two sequences using asynchronous selectors, producing a result for every inner element.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the source sequence.</param>
	/// <param name="outerKeySelector">A cancellation-aware asynchronous function to extract the join key from each source element.</param>
	/// <param name="innerKeySelector">A cancellation-aware asynchronous function to extract the join key from each inner element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous result selector; the source element is <see langword="default"/> when unmatched.</param>
	/// <param name="comparer">An equality comparer to hash and compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one result per inner element, or one per match.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	public static IAsyncPagedEnumerable<TResult> RightJoin<TSource, TInner, TKey, TResult>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, CancellationToken, ValueTask<TKey>> outerKeySelector,
		Func<TInner, CancellationToken, ValueTask<TKey>> innerKeySelector,
		Func<TSource?, TInner, CancellationToken, ValueTask<TResult>> resultSelector,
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

			Dictionary<TKey, List<TSource>> lookup = await BuildLookupAsync(source, outerKeySelector, comparer, ct).ConfigureAwait(false);

			await foreach (TInner innerElement in inner.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey innerKey = await innerKeySelector(innerElement, ct).ConfigureAwait(false);

				if (lookup.TryGetValue(innerKey, out List<TSource>? matches))
				{
					foreach (TSource outerElement in matches)
					{
						yield return await resultSelector(outerElement, innerElement, ct).ConfigureAwait(false);
					}
				}
				else
				{
					yield return await resultSelector(default, innerElement, ct).ConfigureAwait(false);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Buffers a sequence into a key lookup using an asynchronous key selector, preserving encounter order within each key.
	/// </summary>
	private static async ValueTask<Dictionary<TKey, List<TElement>>> BuildLookupAsync<TElement, TKey>(
		IAsyncEnumerable<TElement> source,
		Func<TElement, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey> comparer,
		CancellationToken ct)
		where TKey : notnull
	{
		var lookup = new Dictionary<TKey, List<TElement>>(comparer);

		await foreach (TElement element in source.WithCancellation(ct).ConfigureAwait(false))
		{
			TKey key = await keySelector(element, ct).ConfigureAwait(false);

			if (!lookup.TryGetValue(key, out List<TElement>? bucket))
			{
				bucket = [];
				lookup[key] = bucket;
			}

			bucket.Add(element);
		}

		return lookup;
	}

	#endregion
}
