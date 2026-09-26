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
/// Provides pagination and filtering extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("Chunk", "Skip", "SkipLast", "SkipWhile", "Take", "TakeLast", "TakeWhile", "Where")]
public static partial class PaginationExtensions
{
	#region Take / Skip

	/// <summary>
	/// Returns a specified number of contiguous elements from the start of the asynchronous paged sequence.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="count">The number of elements to return.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the specified number of elements from the start of the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is negative.</exception>
	public static IAsyncPagedEnumerable<TSource> Take<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfNegative(count);

		if (count == 0)
		{
			return AsyncPagedEnumerable.Create(
				AsyncEnumerable.Empty<TSource>(),
				ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
		}

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int taken = 0;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return item;

				// Stop as soon as the quota is met, rather than testing on the following iteration.
				// The old order pulled one element past the limit before breaking, so Take(n)
				// over a database-backed sequence fetched n+1 rows.
				if (++taken >= count)
				{
					yield break;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Bypasses a specified number of elements in the asynchronous paged sequence and returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="count">The number of elements to skip before returning the remaining elements.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements that occur after the specified index in the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is negative.</exception>
	public static IAsyncPagedEnumerable<TSource> Skip<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfNegative(count);

		if (count == 0)
		{
			return source;
		}

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int skipped = 0;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (skipped < count)
				{
					skipped++;
					continue;
				}
				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns elements from the asynchronous paged sequence as long as a specified condition is true.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that occur before the element at which the test no longer passes.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!predicate(item))
				{
					yield break;
				}

				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns elements from the asynchronous paged sequence as long as a specified condition is true, with the predicate also receiving the element's index.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A function to test each element for a condition; the second parameter represents the index of the element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that occur before the element at which the test no longer passes.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!predicate(item, index))
				{
					yield break;
				}

				yield return item;
				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Bypasses elements in the asynchronous paged sequence as long as a specified condition is true and then returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements from the source sequence starting at the first element in the linear series that does not pass the test specified by predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			bool yielding = false;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!yielding && !predicate(item))
				{
					yielding = true;
				}

				if (yielding)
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
	/// Bypasses elements in the asynchronous paged sequence as long as a specified condition is true and then returns the remaining elements, with the predicate also receiving the element's index.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A function to test each element for a condition; the second parameter represents the index of the element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements from the source sequence starting at the first element in the linear series that does not pass the test specified by predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			bool yielding = false;
			int index = 0;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!yielding && !predicate(item, index))
				{
					yielding = true;
				}

				if (yielding)
				{
					yield return item;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns the last specified number of contiguous elements from the end of the asynchronous paged sequence.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="count">The number of elements to return from the end of the sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the specified number of elements from the end of the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is negative.</exception>
	public static IAsyncPagedEnumerable<TSource> TakeLast<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfNegative(count);

		if (count == 0)
		{
			return AsyncPagedEnumerable.Create(
				AsyncEnumerable.Empty<TSource>(),
				ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
		}

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			// The capacity is a hint, not a bound: pre-sizing to 'count' attempted a huge allocation
			// for a large argument even when the sequence was short. The queue grows as needed.
			var buffer = new Queue<TSource>(InitialBufferCapacity(count));
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (buffer.Count == count)
				{
					_ = buffer.Dequeue();
				}

				buffer.Enqueue(item);
			}

			while (buffer.Count > 0)
			{
				ct.ThrowIfCancellationRequested();
				yield return buffer.Dequeue();
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Bypasses the last specified number of elements in the asynchronous paged sequence and returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="count">The number of elements to omit from the end of the sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements that occur before the omitted elements at the end of the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is negative.</exception>
	public static IAsyncPagedEnumerable<TSource> SkipLast<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfNegative(count);

		if (count == 0)
		{
			return source;
		}

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			// See SkipLast: the capacity is only a hint. 'count + 1' also overflowed for
			// int.MaxValue, which the project's CheckForOverflowUnderflow turns into an exception.
			var buffer = new Queue<TSource>(InitialBufferCapacity(count));
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				buffer.Enqueue(item);
				if (buffer.Count > count)
				{
					yield return buffer.Dequeue();
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region Chunk / Batch

	/// <summary>
	/// Splits the elements of the asynchronous paged sequence into chunks of a specified size.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="size">The size of each chunk.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains arrays of elements from the source sequence, each with the specified size except potentially the last chunk.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="size"/> is less than 1.</exception>
	public static IAsyncPagedEnumerable<TSource[]> Chunk<TSource>(this IAsyncPagedEnumerable<TSource> source, int size)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

		async IAsyncEnumerable<TSource[]> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			var chunk = new List<TSource>(size);
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				chunk.Add(item);
				if (chunk.Count == size)
				{
					yield return [.. chunk];
					chunk.Clear();
				}
			}

			if (chunk.Count > 0)
			{
				yield return [.. chunk];
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region Where / Filter

	/// <summary>
	/// Filters the elements of the asynchronous paged sequence based on a predicate.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that satisfy the condition.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>
	/// <b>Pagination Note:</b> The original pagination metadata is preserved, but may not accurately
	/// reflect the filtered result count. Use MaterializationExtensions.MaterializeAsync
	/// if accurate post-filter pagination is required.
	/// </para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (predicate(item))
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
	/// Filters the elements of the asynchronous paged sequence based on a predicate that also uses the element's index.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A function to test each element for a condition; the second parameter represents the index of the element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that satisfy the condition.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (predicate(item, index))
				{
					yield return item;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Filters the elements of the asynchronous paged sequence based on an asynchronous predicate.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that satisfy the condition.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// Use this overload when the predicate requires asynchronous evaluation, such as database lookups or API calls.
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (await predicate(item).ConfigureAwait(false))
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
	/// Filters the elements of the asynchronous paged sequence based on a cancellation-aware asynchronous predicate.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A cancellation-aware asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that satisfy the condition.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// Use this overload when the predicate requires asynchronous evaluation with cancellation support.
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (await predicate(item, ct).ConfigureAwait(false))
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
	/// Returns elements from the asynchronous paged sequence as long as an asynchronous condition is true.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that occur before the element at which the test no longer passes.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!await predicate(item).ConfigureAwait(false))
				{
					yield break;
				}

				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns elements from the asynchronous paged sequence as long as a cancellation-aware asynchronous condition is true.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A cancellation-aware asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that occur before the element at which the test no longer passes.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!await predicate(item, ct).ConfigureAwait(false))
				{
					yield break;
				}

				yield return item;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Bypasses elements in the asynchronous paged sequence as long as an asynchronous condition is true and then returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements from the source sequence starting at the first element in the linear series that does not pass the test specified by predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			bool yielding = false;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!yielding && !await predicate(item).ConfigureAwait(false))
				{
					yielding = true;
				}

				if (yielding)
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
	/// Bypasses elements in the asynchronous paged sequence as long as a cancellation-aware asynchronous condition is true and then returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">A cancellation-aware asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements from the source sequence starting at the first element in the linear series that does not pass the test specified by predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			bool yielding = false;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!yielding && !await predicate(item, ct).ConfigureAwait(false))
				{
					yielding = true;
				}

				if (yielding)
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

	/// <summary>
	/// Chooses a starting capacity for a sliding-window buffer without trusting the caller's count.
	/// </summary>
	/// <remarks>
	/// The window may be far larger than the sequence, so the requested count is only a hint. Pre-sizing
	/// to it attempted an enormous allocation for a large argument — and <c>count + 1</c> additionally
	/// overflowed at <see cref="int.MaxValue"/>, which this project's <c>CheckForOverflowUnderflow</c>
	/// turns into an <see cref="OverflowException"/>.
	/// </remarks>
	private static int InitialBufferCapacity(int count) => Math.Min(count, 1024);

	#region BCL parity: indexed asynchronous predicates and Take(Range)

	/// <summary>
	/// Filters the sequence using a cancellation-aware asynchronous predicate that incorporates the element's index.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous predicate receiving the element, its zero-based index, and a cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the elements that satisfy the predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, CancellationToken, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (await predicate(item, index, ct).ConfigureAwait(false))
				{
					yield return item;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns elements while a cancellation-aware asynchronous predicate that incorporates the element's index holds.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous predicate receiving the element, its zero-based index, and a cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the leading elements that satisfy the predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, CancellationToken, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (!await predicate(item, index, ct).ConfigureAwait(false))
				{
					yield break;
				}

				yield return item;
				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Skips elements while a cancellation-aware asynchronous predicate that incorporates the element's index holds.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous predicate receiving the element, its zero-based index, and a cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the elements from the first one that fails the predicate.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, CancellationToken, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(predicate);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			bool skipping = true;
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				if (skipping && !await predicate(item, index, ct).ConfigureAwait(false))
				{
					skipping = false;
				}

				if (!skipping)
				{
					yield return item;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Returns the elements that fall within the specified range.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="range">The range of positions to return. Out-of-bounds positions are clamped, matching <c>Enumerable.Take(Range)</c>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the requested slice.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <b>Warning:</b> a range with an endpoint counted from the end cannot be resolved without knowing
	/// the length, so such a range buffers the whole sequence. Ranges counted from the start stream.
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Take<TSource>(this IAsyncPagedEnumerable<TSource> source, Range range)
	{
		ArgumentNullException.ThrowIfNull(source);

		async IAsyncEnumerable<TSource> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			if (!range.Start.IsFromEnd && !range.End.IsFromEnd)
			{
				int start = range.Start.Value;
				int end = range.End.Value;

				if (end <= start)
				{
					yield break;
				}

				int position = 0;
				await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
				{
					if (position >= end)
					{
						yield break;
					}

					if (position >= start)
					{
						yield return item;
					}

					position++;
				}

				yield break;
			}

			var buffer = new List<TSource>();
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				buffer.Add(item);
			}

			int count = buffer.Count;
			int first = Math.Clamp(range.Start.IsFromEnd ? count - range.Start.Value : range.Start.Value, 0, count);
			int last = Math.Clamp(range.End.IsFromEnd ? count - range.End.Value : range.End.Value, 0, count);

			for (int i = first; i < last; i++)
			{
				ct.ThrowIfCancellationRequested();
				yield return buffer[i];
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
