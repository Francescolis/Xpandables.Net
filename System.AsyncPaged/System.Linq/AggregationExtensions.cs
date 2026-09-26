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

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides keyed aggregation, indexing and shuffling operations for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// <c>CountBy</c>, <c>AggregateBy</c>, <c>Index</c> and <c>Shuffle</c> are deferred operators in
/// <see cref="AsyncEnumerable"/> — they return a sequence rather than a scalar — so a paged
/// counterpart is needed for pagination metadata to survive them.
/// <para>
/// <b>Pagination Note:</b> <c>CountBy</c> and <c>AggregateBy</c> produce one element per distinct key,
/// so the retained metadata describes the source sequence and no longer matches the produced count.
/// </para>
/// </remarks>
[OwnsPagedOperators("AggregateBy", "CountBy", "Index", "Shuffle")]
public static partial class AggregationExtensions
{
	#region CountBy

	/// <summary>
	/// Counts the elements of the sequence grouped by a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of key/count pairs, in first-encounter order of the keys.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IAsyncPagedEnumerable<KeyValuePair<TKey, int>> CountBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.CountBy((element, _) => new ValueTask<TKey>(keySelector(element)), comparer);
	}

	/// <summary>
	/// Counts the elements of the sequence grouped by an asynchronously computed key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of key/count pairs, in first-encounter order of the keys.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IAsyncPagedEnumerable<KeyValuePair<TKey, int>> CountBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		async IAsyncEnumerable<KeyValuePair<TKey, int>> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var counts = new Dictionary<TKey, int>(comparer);
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = await keySelector(item, ct).ConfigureAwait(false);
				counts[key] = counts.TryGetValue(key, out int count) ? count + 1 : 1;
			}

			foreach (KeyValuePair<TKey, int> entry in counts)
			{
				ct.ThrowIfCancellationRequested();
				yield return entry;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region AggregateBy

	/// <summary>
	/// Aggregates the elements of the sequence grouped by a key, starting from a shared seed.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TAccumulate">The type of the accumulated value.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="seed">The initial accumulator value used for every key.</param>
	/// <param name="func">An accumulator function applied to each element of a key.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of key/accumulate pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or accumulator function is null.</exception>
	public static IAsyncPagedEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateBy<TSource, TKey, TAccumulate>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		TAccumulate seed,
		Func<TAccumulate, TSource, TAccumulate> func,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.AggregateBy(keySelector, _ => seed, func, comparer);
	}

	/// <summary>
	/// Aggregates the elements of the sequence grouped by a key, with a seed computed per key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TAccumulate">The type of the accumulated value.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="seedSelector">A function producing the initial accumulator value for a key.</param>
	/// <param name="func">An accumulator function applied to each element of a key.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of key/accumulate pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, seed selector, or accumulator function is null.</exception>
	public static IAsyncPagedEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateBy<TSource, TKey, TAccumulate>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TKey, TAccumulate> seedSelector,
		Func<TAccumulate, TSource, TAccumulate> func,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(seedSelector);
		ArgumentNullException.ThrowIfNull(func);

		async IAsyncEnumerable<KeyValuePair<TKey, TAccumulate>> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var accumulators = new Dictionary<TKey, TAccumulate>(comparer);
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = keySelector(item)
					?? throw new InvalidOperationException($"Key selector returned null for element of type '{typeof(TSource).Name}'.");

				TAccumulate current = accumulators.TryGetValue(key, out TAccumulate? existing) ? existing : seedSelector(key);
				accumulators[key] = func(current, item);
			}

			foreach (KeyValuePair<TKey, TAccumulate> entry in accumulators)
			{
				ct.ThrowIfCancellationRequested();
				yield return entry;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region Index

	/// <summary>
	/// Pairs every element of the sequence with its zero-based position.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of index/item tuples.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	public static IAsyncPagedEnumerable<(int Index, TSource Item)> Index<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<(int Index, TSource Item)> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return (index, item);
				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region Shuffle

	/// <summary>
	/// Returns the elements of the sequence in a random order.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the same elements in random order.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <b>Warning:</b> This operation buffers all elements in memory before yielding,
	/// which may cause memory pressure for large sequences.
	/// </remarks>
	[SuppressMessage("Security", "CA5394:Do not use insecure randomness",
		Justification = "Presentation-order shuffling, matching AsyncEnumerable.Shuffle. Not used for any security decision.")]
	public static IAsyncPagedEnumerable<TSource> Shuffle<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var buffer = new List<TSource>();
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				buffer.Add(item);
			}

			TSource[] items = [.. buffer];
			Random.Shared.Shuffle(items);

			foreach (TSource item in items)
			{
				ct.ThrowIfCancellationRequested();
				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region BCL parity: asynchronous AggregateBy

	/// <summary>
	/// Aggregates the elements of the sequence grouped by an asynchronously computed key, starting from a shared seed.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TAccumulate">The type of the accumulated value.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="seed">The initial accumulator value used for every key.</param>
	/// <param name="func">A cancellation-aware asynchronous accumulator function.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of key/accumulate pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or accumulator function is null.</exception>
	public static IAsyncPagedEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateBy<TSource, TKey, TAccumulate>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		TAccumulate seed,
		Func<TAccumulate, TSource, CancellationToken, ValueTask<TAccumulate>> func,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.AggregateBy(keySelector, (_, _) => new ValueTask<TAccumulate>(seed), func, comparer);
	}

	/// <summary>
	/// Aggregates the elements of the sequence grouped by an asynchronously computed key, with a seed computed per key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TAccumulate">The type of the accumulated value.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="seedSelector">A cancellation-aware asynchronous function producing the initial accumulator value for a key.</param>
	/// <param name="func">A cancellation-aware asynchronous accumulator function.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of key/accumulate pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, seed selector, or accumulator function is null.</exception>
	public static IAsyncPagedEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateBy<TSource, TKey, TAccumulate>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		Func<TKey, CancellationToken, ValueTask<TAccumulate>> seedSelector,
		Func<TAccumulate, TSource, CancellationToken, ValueTask<TAccumulate>> func,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(seedSelector);
		ArgumentNullException.ThrowIfNull(func);

		async IAsyncEnumerable<KeyValuePair<TKey, TAccumulate>> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var accumulators = new Dictionary<TKey, TAccumulate>(comparer);
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = await keySelector(item, ct).ConfigureAwait(false);

				TAccumulate current = accumulators.TryGetValue(key, out TAccumulate? existing)
					? existing
					: await seedSelector(key, ct).ConfigureAwait(false);

				accumulators[key] = await func(current, item, ct).ConfigureAwait(false);
			}

			foreach (KeyValuePair<TKey, TAccumulate> entry in accumulators)
			{
				ct.ThrowIfCancellationRequested();
				yield return entry;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
