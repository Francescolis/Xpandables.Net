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
	#region TakeWhile / SkipWhile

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

	#region BCL parity: indexed asynchronous predicates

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

	#endregion
}
