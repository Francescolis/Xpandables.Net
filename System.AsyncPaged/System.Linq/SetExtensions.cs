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
/// Provides set operation and joining extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("Append", "Cast", "Concat", "DefaultIfEmpty", "Distinct", "DistinctBy", "Except", "Intersect", "OfType", "Prepend", "Union", "Zip")]
public static partial class SetExtensions
{
	#region Union / Intersect / Except

	/// <summary>
	/// Produces the set union of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">The second sequence whose distinct elements form the union.</param>
	/// <returns>An async paged enumerable that contains the elements from both input sequences, excluding duplicates.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Union<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		return source.Union(other, EqualityComparer<TSource>.Default);
	}

	/// <summary>
	/// Produces the set union of two sequences by using a specified equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">The second sequence whose distinct elements form the union.</param>
	/// <param name="comparer">An equality comparer to compare values.</param>
	/// <returns>An async paged enumerable that contains the elements from both input sequences, excluding duplicates.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Union<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other, IEqualityComparer<TSource>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		comparer ??= EqualityComparer<TSource>.Default;

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var seen = new HashSet<TSource>(comparer);

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (seen.Add(item))
				{
					yield return item;
				}
			}

			await foreach (TSource? item in other.WithCancellation(ct).ConfigureAwait(false))
			{
				if (seen.Add(item))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Produces the set intersection of two sequences by using the default equality comparer.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="other">A sequence whose distinct elements that also appear in the first sequence will be returned.</param>
	/// <returns>An async paged enumerable that contains the elements that form the set intersection of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Intersect<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		return source.Intersect(other, EqualityComparer<TSource>.Default);
	}

	/// <summary>
	/// Produces the set intersection of two sequences by using the specified equality comparer.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="other">A sequence whose distinct elements that also appear in the first sequence will be returned.</param>
	/// <param name="comparer">An equality comparer to compare values.</param>
	/// <returns>An async paged enumerable that contains the elements that form the set intersection of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Intersect<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other, IEqualityComparer<TSource>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		comparer ??= EqualityComparer<TSource>.Default;

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var otherSet = new HashSet<TSource>(comparer);
			await foreach (TSource? item in other.WithCancellation(ct).ConfigureAwait(false))
			{
				otherSet.Add(item);
			}

			var yielded = new HashSet<TSource>(comparer);
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (otherSet.Contains(item) && yielded.Add(item))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Produces the set difference of two sequences by using the default equality comparer.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="other">A sequence whose elements that also occur in the first sequence will cause those elements to be removed from the returned sequence.</param>
	/// <returns>An async paged enumerable that contains the set difference of the elements of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Except<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		return source.Except(other, EqualityComparer<TSource>.Default);
	}

	/// <summary>
	/// Produces the set difference of two sequences by using the specified equality comparer.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="other">A sequence whose elements that also occur in the first sequence will cause those elements to be removed from the returned sequence.</param>
	/// <param name="comparer">An equality comparer to compare values.</param>
	/// <returns>An async paged enumerable that contains the set difference of the elements of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Except<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other, IEqualityComparer<TSource>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		comparer ??= EqualityComparer<TSource>.Default;

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var otherSet = new HashSet<TSource>(comparer);
			await foreach (TSource? item in other.WithCancellation(ct).ConfigureAwait(false))
			{
				otherSet.Add(item);
			}

			var yielded = new HashSet<TSource>(comparer);
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!otherSet.Contains(item) && yielded.Add(item))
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

	#region Concat / Prepend / Append

	/// <summary>
	/// Concatenates two sequences.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="other">The sequence to concatenate to the first sequence.</param>
	/// <returns>An async paged enumerable that contains the concatenated elements of the two input sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Concat<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return item;
			}

			await foreach (TSource? item in other.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Adds a value to the beginning of the sequence.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="element">The value to prepend to the source sequence.</param>
	/// <returns>An async paged enumerable that begins with the specified element.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Prepend<TSource>(this IAsyncPagedEnumerable<TSource> source, TSource element)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			yield return element;

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Adds a value to the end of the sequence.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="element">The value to append to the source sequence.</param>
	/// <returns>An async paged enumerable that ends with the specified element.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Append<TSource>(this IAsyncPagedEnumerable<TSource> source, TSource element)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return item;
			}

			yield return element;
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region Zip

	/// <summary>
	/// Applies a specified function to the corresponding elements of two sequences, producing a sequence of the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the first input sequence.</typeparam>
	/// <typeparam name="TOther">The type of the elements of the second input sequence.</typeparam>
	/// <typeparam name="TResult">The type of the elements of the result sequence.</typeparam>
	/// <param name="source"></param>
	/// <param name="other">The second sequence to merge.</param>
	/// <param name="resultSelector">A function that specifies how to merge the elements from the two sequences.</param>
	/// <returns>An async paged enumerable that contains merged elements of two input sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence, the other sequence, or the result selector is null.</exception>
	[SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task", Justification = "ConfigureAwait is not applicable to await using")]
	public static IAsyncPagedEnumerable<TResult> Zip<TSource, TOther, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TOther> other,
		Func<TSource, TOther, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await using IAsyncPagedEnumerator<TSource> sourceEnumerator = source.GetAsyncEnumerator(ct);
			await using IAsyncEnumerator<TOther> otherEnumerator = other.GetAsyncEnumerator(ct);

			while (await sourceEnumerator.MoveNextAsync().ConfigureAwait(false) &&
				   await otherEnumerator.MoveNextAsync().ConfigureAwait(false))
			{
				yield return resultSelector(sourceEnumerator.Current, otherEnumerator.Current);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Produces a sequence of tuples with elements from the two specified sequences.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the first input sequence.</typeparam>
	/// <typeparam name="TOther">The type of the elements of the second input sequence.</typeparam>
	/// <param name="source"></param>
	/// <param name="other">The second sequence to merge.</param>
	/// <returns>An async paged enumerable that contains merged elements of two input sequences as tuples.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	public static IAsyncPagedEnumerable<(TSource First, TOther Second)> Zip<TSource, TOther>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TOther> other)
	{
		return source.Zip(other, (first, second) => (first, second));
	}

	#endregion

	#region DefaultIfEmpty

	/// <summary>
	/// Returns the elements of the specified sequence or the type parameter's default value in a singleton collection if the sequence is empty.
	/// </summary>
	/// <returns>An async paged enumerable that contains the default value if the source sequence is empty; otherwise, the source sequence itself.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource?> DefaultIfEmpty<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		return source.DefaultIfEmpty(default);
	}

	/// <summary>
	/// Returns the elements of the specified sequence or the specified value in a singleton collection if the sequence is empty.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="defaultValue">The value to return if the sequence is empty.</param>
	/// <returns>An async paged enumerable that contains the default value if the source sequence is empty; otherwise, the source sequence itself.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence is null.</exception>
	public static IAsyncPagedEnumerable<TSource?> DefaultIfEmpty<TSource>(this IAsyncPagedEnumerable<TSource> source, TSource? defaultValue)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource?> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			bool hasElements = false;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				hasElements = true;
				yield return item;
			}

			if (!hasElements)
			{
				yield return defaultValue;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region Distinct

	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence using the default equality comparer to compare values.
	/// </summary>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Warning:</b> This operation buffers seen elements in a <see cref="HashSet{T}"/>,
	/// which may consume significant memory for large sequences with many distinct values.
	/// </para>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved, but may not accurately
	/// reflect the filtered result count. Use MaterializationExtensions.MaterializeAsync
	/// if accurate post-filter pagination is required.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Distinct<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		return source.Distinct(EqualityComparer<TSource>.Default);
	}

	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence using a specified equality comparer to compare values.
	/// </summary>
	/// <param name="source"></param>
	/// <param name="comparer">An equality comparer to compare values.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Warning:</b> This operation buffers seen elements in a <see cref="HashSet{T}"/>,
	/// which may consume significant memory for large sequences with many distinct values.
	/// </para>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved, but may not accurately
	/// reflect the filtered result count. Use MaterializationExtensions.MaterializeAsync
	/// if accurate post-filter pagination is required.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Distinct<TSource>(this IAsyncPagedEnumerable<TSource> source, IEqualityComparer<TSource>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var seen = new HashSet<TSource>(comparer);
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (seen.Add(item))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence using a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source"></param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Warning:</b> This operation buffers seen keys in a <see cref="HashSet{T}"/>,
	/// which may consume significant memory for large sequences with many distinct keys.
	/// </para>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved, but may not accurately
	/// reflect the filtered result count. Use MaterializationExtensions.MaterializeAsync
	/// if accurate post-filter pagination is required.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> DistinctBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector)
	{
		return source.DistinctBy(keySelector, EqualityComparer<TKey>.Default);
	}

	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence using a specified key selector function and equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source"></param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Warning:</b> This operation buffers seen keys in a <see cref="HashSet{T}"/>,
	/// which may consume significant memory for large sequences with many distinct keys.
	/// </para>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved, but may not accurately
	/// reflect the filtered result count. Use MaterializationExtensions.MaterializeAsync
	/// if accurate post-filter pagination is required.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> DistinctBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var seenKeys = new HashSet<TKey>(comparer);
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey? key = keySelector(item);
				if (seenKeys.Add(key))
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

	#region Cast / OfType

	/// <summary>
	/// Casts the elements of the asynchronous paged sequence to the specified type.
	/// </summary>
	/// <typeparam name="TResult">The type to cast the elements of source to.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that contains each element of the source sequence cast to the specified type.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="InvalidCastException">An element in the sequence cannot be cast to type <typeparamref name="TResult"/>.</exception>
	/// <remarks>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved since this operation
	/// does not change the number of elements.
	/// </para>
	/// <para>
	/// The signature mirrors <c>AsyncEnumerable.Cast</c>: a sequence of any element type binds here
	/// through the covariance of <see cref="IAsyncPagedEnumerable{T}"/>.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> Cast<TResult>(this IAsyncPagedEnumerable<object?> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (object? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return (TResult)item!;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Filters the elements of the asynchronous paged sequence based on a specified type.
	/// </summary>
	/// <typeparam name="TResult">The type to filter the elements of the sequence on.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that contains elements from the source sequence of type <typeparamref name="TResult"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved, but may not accurately
	/// reflect the filtered result count since elements of non-matching types are excluded.
	/// Use MaterializationExtensions.MaterializeAsync if accurate post-filter pagination is required.
	/// </para>
	/// <para>
	/// The signature mirrors <c>AsyncEnumerable.OfType</c>: a sequence of any element type binds here
	/// through the covariance of <see cref="IAsyncPagedEnumerable{T}"/>.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> OfType<TResult>(this IAsyncPagedEnumerable<object?> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (object? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (item is TResult result)
				{
					yield return result;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region BCL parity: asynchronous DistinctBy and additional Zip shapes

	/// <summary>
	/// Returns distinct elements using an asynchronously computed key.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the distinct elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IAsyncPagedEnumerable<TSource> DistinctBy<TSource, TKey>(
		this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var seenKeys = new HashSet<TKey>(comparer);
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (seenKeys.Add(await keySelector(item, ct).ConfigureAwait(false)))
				{
					yield return item;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Merges the corresponding elements of two sequences using a cancellation-aware asynchronous result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the first input sequence.</typeparam>
	/// <typeparam name="TOther">The type of the elements of the second input sequence.</typeparam>
	/// <typeparam name="TResult">The type of the elements of the result sequence.</typeparam>
	/// <param name="source">The first sequence to merge.</param>
	/// <param name="other">The second sequence to merge.</param>
	/// <param name="resultSelector">An asynchronous function that merges the elements from the two sequences.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> of merged elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, the other sequence, or the result selector is null.</exception>
	[SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task", Justification = "ConfigureAwait is not applicable to await using")]
	public static IAsyncPagedEnumerable<TResult> Zip<TSource, TOther, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TOther> other,
		Func<TSource, TOther, CancellationToken, ValueTask<TResult>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await using IAsyncPagedEnumerator<TSource> sourceEnumerator = source.GetAsyncEnumerator(ct);
			await using IAsyncEnumerator<TOther> otherEnumerator = other.GetAsyncEnumerator(ct);

			while (await sourceEnumerator.MoveNextAsync().ConfigureAwait(false) &&
				   await otherEnumerator.MoveNextAsync().ConfigureAwait(false))
			{
				yield return await resultSelector(sourceEnumerator.Current, otherEnumerator.Current, ct).ConfigureAwait(false);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Produces a sequence of triples with elements from three sequences.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the first input sequence.</typeparam>
	/// <typeparam name="TSecond">The type of the elements of the second input sequence.</typeparam>
	/// <typeparam name="TThird">The type of the elements of the third input sequence.</typeparam>
	/// <param name="source">The first sequence to merge.</param>
	/// <param name="second">The second sequence to merge.</param>
	/// <param name="third">The third sequence to merge.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of triples, ending when the shortest sequence ends.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the sequences is null.</exception>
	[SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task", Justification = "ConfigureAwait is not applicable to await using")]
	public static IAsyncPagedEnumerable<(TSource First, TSecond Second, TThird Third)> Zip<TSource, TSecond, TThird>(
		this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TSecond> second,
		IAsyncEnumerable<TThird> third)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(second);
		ArgumentNullException.ThrowIfNull(third);

		async IAsyncEnumerable<(TSource First, TSecond Second, TThird Third)> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await using IAsyncPagedEnumerator<TSource> firstEnumerator = source.GetAsyncEnumerator(ct);
			await using IAsyncEnumerator<TSecond> secondEnumerator = second.GetAsyncEnumerator(ct);
			await using IAsyncEnumerator<TThird> thirdEnumerator = third.GetAsyncEnumerator(ct);

			while (await firstEnumerator.MoveNextAsync().ConfigureAwait(false) &&
				   await secondEnumerator.MoveNextAsync().ConfigureAwait(false) &&
				   await thirdEnumerator.MoveNextAsync().ConfigureAwait(false))
			{
				yield return (firstEnumerator.Current, secondEnumerator.Current, thirdEnumerator.Current);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
