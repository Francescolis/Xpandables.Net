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
/// Provides transformation extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("SelectMany")]
public static partial class TransformationExtensions
{
	#region SelectMany / Flatten
	/// <summary>
	/// Projects each element of the source sequence to an <see cref="IEnumerable{TCollection}"/> and flattens the resulting sequences.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">The element type of the inner collections.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="collectionSelector">A transform function to apply to each source element that returns an inner (synchronous) sequence.</param>
	/// <returns>An async paged enumerable whose elements are the concatenation of the inner sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or <paramref name="collectionSelector"/> is null.</exception>
	public static IAsyncPagedEnumerable<TCollection> SelectMany<TSource, TCollection>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, IEnumerable<TCollection>> collectionSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);

		async IAsyncEnumerable<TCollection> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = collectionSelector(outer) ?? throw new InvalidOperationException("Collection selector returned null.");
				foreach (TCollection? inner in innerSeq)
				{
					ct.ThrowIfCancellationRequested();
					yield return inner;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element of the source to an <see cref="IEnumerable{TCollection}"/> and flattens the results, invoking a result selector for each pair.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source"></param>
	/// <param name="collectionSelector">Selector producing inner (synchronous) sequence.</param>
	/// <param name="resultSelector">Selector applied to each source element and each inner element.</param>
	/// <returns>A flattened async paged enumerable of projected elements.</returns>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, IEnumerable<TCollection>> collectionSelector,
		Func<TSource, TCollection, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = collectionSelector(outer) ?? throw new InvalidOperationException("Collection selector returned null.");
				foreach (TCollection? inner in innerSeq)
				{
					ct.ThrowIfCancellationRequested();
					yield return resultSelector(outer, inner);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element of the source sequence to an asynchronous inner sequence and flattens the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner async collection element type.</typeparam>
	/// <param name="source"></param>
	/// <param name="asyncCollectionSelector">Selector producing an async sequence for each source element.</param>
	/// <returns>A flattened async paged enumerable.</returns>
	public static IAsyncPagedEnumerable<TCollection> SelectMany<TSource, TCollection>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, IAsyncEnumerable<TCollection>> asyncCollectionSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(asyncCollectionSelector);

		async IAsyncEnumerable<TCollection> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IAsyncEnumerable<TCollection> innerAsync = asyncCollectionSelector(outer) ?? throw new InvalidOperationException("Collection selector returned null.");
				await foreach (TCollection? inner in innerAsync.WithCancellation(ct).ConfigureAwait(false))
				{
					yield return inner;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element of the source sequence to an asynchronous inner sequence and flattens the results using a result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner async collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source"></param>
	/// <param name="asyncCollectionSelector">Selector producing an async sequence for each source element.</param>
	/// <param name="resultSelector">Selector applied to each outer and inner element.</param>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, IAsyncEnumerable<TCollection>> asyncCollectionSelector,
		Func<TSource, TCollection, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(asyncCollectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource? outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IAsyncEnumerable<TCollection> innerAsync = asyncCollectionSelector(outer) ?? throw new InvalidOperationException("Collection selector returned null.");
				await foreach (TCollection? inner in innerAsync.WithCancellation(ct).ConfigureAwait(false))
				{
					yield return resultSelector(outer, inner);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}
	#endregion

	#region BCL parity: indexed and asynchronous flattening

	/// <summary>
	/// Projects each element to a synchronous inner sequence produced asynchronously, and flattens the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A cancellation-aware asynchronous selector producing an inner sequence for each element.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TCollection}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	public static IAsyncPagedEnumerable<TCollection> SelectMany<TSource, TCollection>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<IEnumerable<TCollection>>> collectionSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);

		async IAsyncEnumerable<TCollection> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = await collectionSelector(outer, ct).ConfigureAwait(false)
					?? throw new InvalidOperationException("Collection selector returned null.");

				foreach (TCollection inner in innerSeq)
				{
					ct.ThrowIfCancellationRequested();
					yield return inner;
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element and its index to a synchronous inner sequence, and flattens the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A selector receiving the element and its zero-based index.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TCollection}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	public static IAsyncPagedEnumerable<TCollection> SelectMany<TSource, TCollection>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, int, IEnumerable<TCollection>> collectionSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);

		async IAsyncEnumerable<TCollection> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = collectionSelector(outer, index)
					?? throw new InvalidOperationException("Collection selector returned null.");

				foreach (TCollection inner in innerSeq)
				{
					ct.ThrowIfCancellationRequested();
					yield return inner;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element and its index to an asynchronous inner sequence, and flattens the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A selector receiving the element and its zero-based index.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TCollection}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	public static IAsyncPagedEnumerable<TCollection> SelectMany<TSource, TCollection>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, int, IAsyncEnumerable<TCollection>> collectionSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);

		async IAsyncEnumerable<TCollection> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IAsyncEnumerable<TCollection> innerSeq = collectionSelector(outer, index)
					?? throw new InvalidOperationException("Collection selector returned null.");

				await foreach (TCollection inner in innerSeq.WithCancellation(ct).ConfigureAwait(false))
				{
					yield return inner;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element and its index to a synchronous inner sequence produced asynchronously, and flattens the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A cancellation-aware asynchronous selector receiving the element and its zero-based index.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TCollection}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	public static IAsyncPagedEnumerable<TCollection> SelectMany<TSource, TCollection>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, int, CancellationToken, ValueTask<IEnumerable<TCollection>>> collectionSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);

		async IAsyncEnumerable<TCollection> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = await collectionSelector(outer, index, ct).ConfigureAwait(false)
					?? throw new InvalidOperationException("Collection selector returned null.");

				foreach (TCollection inner in innerSeq)
				{
					ct.ThrowIfCancellationRequested();
					yield return inner;
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element to an asynchronous inner sequence and flattens the results using an asynchronous result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A selector producing an inner sequence for each element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous selector applied to each outer and inner element.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TResult}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, IAsyncEnumerable<TCollection>> collectionSelector,
		Func<TSource, TCollection, CancellationToken, ValueTask<TResult>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IAsyncEnumerable<TCollection> innerSeq = collectionSelector(outer)
					?? throw new InvalidOperationException("Collection selector returned null.");

				await foreach (TCollection inner in innerSeq.WithCancellation(ct).ConfigureAwait(false))
				{
					yield return await resultSelector(outer, inner, ct).ConfigureAwait(false);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element to a synchronous inner sequence produced asynchronously, and flattens the results using an asynchronous result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A cancellation-aware asynchronous selector producing an inner sequence for each element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous selector applied to each outer and inner element.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TResult}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<IEnumerable<TCollection>>> collectionSelector,
		Func<TSource, TCollection, CancellationToken, ValueTask<TResult>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = await collectionSelector(outer, ct).ConfigureAwait(false)
					?? throw new InvalidOperationException("Collection selector returned null.");

				foreach (TCollection inner in innerSeq)
				{
					yield return await resultSelector(outer, inner, ct).ConfigureAwait(false);
				}
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element and its index to a synchronous inner sequence, and flattens the results using a result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A selector receiving the element and its zero-based index.</param>
	/// <param name="resultSelector">A selector applied to each outer and inner element.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TResult}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, int, IEnumerable<TCollection>> collectionSelector,
		Func<TSource, TCollection, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = collectionSelector(outer, index)
					?? throw new InvalidOperationException("Collection selector returned null.");

				foreach (TCollection inner in innerSeq)
				{
					ct.ThrowIfCancellationRequested();
					yield return resultSelector(outer, inner);
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element and its index to an asynchronous inner sequence, and flattens the results using an asynchronous result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A selector receiving the element and its zero-based index.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous selector applied to each outer and inner element.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TResult}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, int, IAsyncEnumerable<TCollection>> collectionSelector,
		Func<TSource, TCollection, CancellationToken, ValueTask<TResult>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IAsyncEnumerable<TCollection> innerSeq = collectionSelector(outer, index)
					?? throw new InvalidOperationException("Collection selector returned null.");

				await foreach (TCollection inner in innerSeq.WithCancellation(ct).ConfigureAwait(false))
				{
					yield return await resultSelector(outer, inner, ct).ConfigureAwait(false);
				}

				index++;
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Projects each element and its index to a synchronous inner sequence produced asynchronously, and flattens the results using an asynchronous result selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TCollection">Inner collection element type.</typeparam>
	/// <typeparam name="TResult">Result element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="collectionSelector">A cancellation-aware asynchronous selector receiving the element and its zero-based index.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous selector applied to each outer and inner element.</param>
	/// <returns>A flattened <see cref="IAsyncPagedEnumerable{TResult}"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, int, CancellationToken, ValueTask<IEnumerable<TCollection>>> collectionSelector,
		Func<TSource, TCollection, CancellationToken, ValueTask<TResult>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(collectionSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			int index = 0;
			await foreach (TSource outer in source.WithCancellation(ct).ConfigureAwait(false))
			{
				IEnumerable<TCollection> innerSeq = await collectionSelector(outer, index, ct).ConfigureAwait(false)
					?? throw new InvalidOperationException("Collection selector returned null.");

				foreach (TCollection inner in innerSeq)
				{
					yield return await resultSelector(outer, inner, ct).ConfigureAwait(false);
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
