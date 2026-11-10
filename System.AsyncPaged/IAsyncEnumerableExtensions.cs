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

namespace System.Collections.Generic;

/// <summary>
/// Provides extension methods for working with asynchronous enumerables.
/// </summary>
/// <remarks>This static class contains helper methods that extend the functionality of types implementing <see
/// cref="IAsyncEnumerable{T}"/>. Use these methods to simplify common operations, such as retrieving type information
/// or manipulating paged asynchronous sequences.</remarks>
public static class IAsyncEnumerableExtensions
{
	/// <summary>
	/// Creates an asynchronous paged enumerable over the source, whose total is unknown.
	/// </summary>
	/// <remarks>The source is streamed: the pagination is <see cref="Pagination.Empty"/>, and nothing is read to
	/// count it. The <see cref="PaginationStrategy.ItemAware"/> strategy counts the items as they are read.</remarks>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous sequence.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> that provides asynchronous, paged access to the source collection.</returns>
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, PaginationStrategy strategy = PaginationStrategy.Manual)
	{
		ArgumentNullException.ThrowIfNull(source);
		return AsyncPagedEnumerable.Create(source, strategy: strategy);
	}

	/// <summary>
	/// Converts an <see cref="IAsyncEnumerable{T}"/> to an <see cref="IAsyncPagedEnumerable{T}"/> with pagination metadata.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous sequence.</param>
	/// <param name="paginationFactory">Factory to create pagination metadata.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <returns>An async paged enumerable.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="paginationFactory"/> is null.</exception>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source,
		Func<CancellationToken, ValueTask<Pagination>> paginationFactory,
		PaginationStrategy strategy = PaginationStrategy.Manual)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(paginationFactory);

		return AsyncPagedEnumerable.Create(source, paginationFactory, strategy);
	}

	/// <summary>
	/// Converts an <see cref="IAsyncEnumerable{T}"/> to an <see cref="IAsyncPagedEnumerable{T}"/> with explicit pagination.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous sequence.</param>
	/// <param name="pagination">The pagination metadata.</param>
	/// <returns>An async paged enumerable.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, Pagination pagination)
	{
		ArgumentNullException.ThrowIfNull(source);

		return new AsyncPagedEnumerable<TSource>(source, pagination, PaginationStrategy.Manual);
	}

	/// <summary>
	/// Converts an <see cref="IAsyncEnumerable{T}"/> to an <see cref="IAsyncPagedEnumerable{T}"/> with total count.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous sequence.</param>
	/// <param name="totalCount">The total count of items across all pages. Must be zero or greater.</param>
	/// <returns>An async paged enumerable.</returns>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="totalCount"/> is negative.</exception>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, int totalCount)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfNegative(totalCount);

		return new AsyncPagedEnumerable<TSource>(source, Pagination.FromTotalCount(totalCount), PaginationStrategy.Manual);
	}

	/// <summary>
	/// Converts an <see cref="IQueryable{T}"/> to an <see cref="IAsyncPagedEnumerable{T}"/>.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source query.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <param name="cursorOptions">Optional cursor configuration used when generating continuation tokens.</param>
	/// <returns>An async paged enumerable.</returns>
	/// <remarks>
	/// This method extracts the Skip/Take operations from the query expression and computes the total count with the
	/// synchronous <c>LongCount()</c> of the query without them, which blocks the calling thread on a database
	/// provider. To count asynchronously, use
	/// <see cref="AsyncPagedEnumerable.Create{T}(IQueryable{T}, Func{IQueryable{T}, CancellationToken, ValueTask{long}}, CursorOptions{T}?, PaginationStrategy)"/>;
	/// to supply the pagination yourself, use the overload that takes a pagination factory.
	/// </remarks>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		CursorOptions<TSource>? cursorOptions = null)
	{
		ArgumentNullException.ThrowIfNull(source);

		return AsyncPagedEnumerable.Create(source, cursorOptions, strategy: strategy);
	}

	/// <summary>
	/// Converts an <see cref="IQueryable{T}"/> to an <see cref="IAsyncPagedEnumerable{T}"/> with a custom pagination factory.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source query.</param>
	/// <param name="paginationFactory">Factory to compute the pagination metadata asynchronously.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <param name="cursorOptions">Not used: the factory's pagination replaces the derivation from the query,
	/// continuation token included.</param>
	/// <returns>An async paged enumerable.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="paginationFactory"/> is null.</exception>
	/// <remarks>
	/// Use this overload when the automatic count computation might fail 
	/// (e.g., for complex queries or non-database sources).
	/// </remarks>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source,
		Func<CancellationToken, ValueTask<Pagination>> paginationFactory,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		CursorOptions<TSource>? cursorOptions = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(paginationFactory);

		return AsyncPagedEnumerable.Create(source, cursorOptions, paginationFactory, strategy);
	}
}
