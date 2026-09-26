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
/// Provides projection extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("Select")]
public static partial class ProjectionExtensions
{
	#region Select / Projection

	/// <summary>
	/// Projects each element of the asynchronous paged sequence into a new form using a synchronous selector.
	/// </summary>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="selector">Synchronous projection function.</param>
	public static IAsyncPagedEnumerable<TResult> Select<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TResult> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		// Bind explicitly to the BCL operator: `source.Select(...)` would resolve back to this
		// method, because the paged overload wins on the receiver conversion.
		return AsyncPagedEnumerable.Create(
			AsyncEnumerable.Select((IAsyncEnumerable<TSource>)source, selector),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element of the asynchronous paged sequence into a new form using a synchronous selector that incorporates the element's index.
	/// </summary>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="selector">Synchronous projection function that receives the element and its zero-based index.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> whose elements are the result of invoking the selector on each element of the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> Select<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, TResult> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return selector(item, index);
				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element using an asynchronous selector supporting cancellation.
	/// </summary>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="selectorAsync">Cancellation-aware asynchronous projection function.</param>
	public static IAsyncPagedEnumerable<TResult> Select<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TResult>> selectorAsync)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selectorAsync);

		async IAsyncEnumerable<TResult> ProjectAsync([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return await selectorAsync(item, ct).ConfigureAwait(false);
			}
		}

		return AsyncPagedEnumerable.Create(
			ProjectAsync(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region BCL parity: indexed asynchronous projection

	/// <summary>
	/// Projects each element using a cancellation-aware asynchronous selector that incorporates the element's index.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="selector">An asynchronous projection receiving the element, its zero-based index, and a cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> of projected elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> Select<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, int, CancellationToken, ValueTask<TResult>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				yield return await selector(item, index, ct).ConfigureAwait(false);
				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion
}
