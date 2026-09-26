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

}
