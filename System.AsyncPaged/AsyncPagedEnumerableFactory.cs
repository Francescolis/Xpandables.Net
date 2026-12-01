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
namespace System.Collections.Generic;

/// <summary>
/// Provides static methods for creating asynchronous paged enumerables from various data sources, enabling efficient
/// asynchronous iteration and paging over large sequences.
/// </summary>
/// <remarks>Use the methods in this class to construct paged asynchronous enumerables from an asynchronous sequence,
/// a queryable source or a deferred factory. A pagination factory delegate supplies the pagination, computed on the
/// first pagination request; the <see cref="PaginationStrategy"/> sets how an enumerator updates it while items are
/// read.</remarks>
public static class AsyncPagedEnumerable
{
	/// <summary>
	/// Creates an asynchronous paged enumerable that yields the items of the specified source with the pagination of
	/// an optional factory.
	/// </summary>
	/// <remarks>The source is enumerated as is; the pagination factory only supplies the pagination the sequence
	/// reports.</remarks>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
	/// <typeparam name="T">The type of elements in the source sequence.</typeparam>
	/// <param name="source">The asynchronous sequence of items to be paged.</param>
	/// <param name="paginationFactory">An optional delegate that provides the pagination, called on the first pagination
	/// request and again after a failed attempt. If not specified, the pagination is <see cref="Pagination.Empty"/>
	/// (an unknown total) and the source is streamed.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <returns>An asynchronous paged enumerable that iterates over the items in the source sequence according to the specified
	/// pagination strategy.</returns>
	public static IAsyncPagedEnumerable<T> Create<T>(
		IAsyncEnumerable<T> source,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.Manual) =>
		new AsyncPagedEnumerable<T>(source, paginationFactory, strategy);

	/// <summary>
	/// Creates an asynchronous paged enumerable over one page of a query.
	/// </summary>
	/// <remarks>Without <paramref name="cursorOptions"/> the page is the query's <c>Skip</c>/<c>Take</c> and the query is
	/// enumerated as written, or, when the total is not counted (<see cref="PaginationOptions.SkipTotal"/>), read once with
	/// one extra row that proves the next page and is not yielded; with them it is a keyset page (see
	/// <see cref="CursorOptions{TSource}"/>). The total is the count of the query without its page: an in-memory query
	/// (<c>AsQueryable()</c>) is counted with <c>LongCount()</c>; any other provider needs
	/// <see cref="Create{T}(IQueryable{T}, Func{IQueryable{T}, CancellationToken, ValueTask{long}}, CursorOptions{T}?, PaginationOptions?, PaginationStrategy)"/>
	/// or <see cref="PaginationOptions.SkipTotal"/>. The query is not executed until enumeration or the first pagination
	/// request.</remarks>
	/// <typeparam name="T">The type of elements contained in the query.</typeparam>
	/// <param name="query">The source query. Cannot be null.</param>
	/// <param name="cursorOptions">The keyset cursor of the page, or <see langword="null"/> for an offset page.</param>
	/// <param name="options">Whether the total is counted and how the continuation token is signed; <see langword="null"/>
	/// for <see cref="PaginationOptions.Default"/>.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <returns>An asynchronous paged enumerable over the page.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The query's provider is not in memory and
	/// <see cref="PaginationOptions.SkipTotal"/> is not set, or <paramref name="cursorOptions"/> is set and the query has a
	/// <c>Skip</c> or does not end with <c>Take(pageSize)</c>.</exception>
	public static IAsyncPagedEnumerable<T> Create<T>(
		IQueryable<T> query,
		CursorOptions<T>? cursorOptions = null,
		PaginationOptions? options = null,
		PaginationStrategy strategy = PaginationStrategy.Manual) =>
		new AsyncPagedEnumerable<T>(query, cursorOptions, options, strategy, totalCountAsync: null);

	/// <summary>
	/// Creates an asynchronous paged enumerable over one page of a query whose total is counted asynchronously.
	/// </summary>
	/// <remarks><paramref name="totalCountAsync"/> receives the query without its page, for example
	/// <c>(q, ct) =&gt; new ValueTask&lt;long&gt;(q.LongCountAsync(ct))</c> with Entity Framework Core (whose
	/// <c>ToAsyncPagedEnumerable</c> overloads in Xpandables.EntityFramework read each page with its total instead, in one
	/// command). It is called on the first pagination request, or when the enumeration of an offset page starts, before the
	/// page's reader opens (so a pagination asked during the enumeration never sends a second command on a connection the
	/// reader holds; a failed count then fails the enumeration), and again after a failed attempt, with a token cancelled
	/// when the sequence is disposed; it is not called when <see cref="PaginationOptions.SkipTotal"/> is set. A negative count is an unknown total: the continuation
	/// token is then offered on every page, an empty one included, so a chain over such a source ends only with
	/// <see cref="PaginationOptions.SkipTotal"/> or a non-negative count.</remarks>
	/// <typeparam name="T">The type of elements contained in the query.</typeparam>
	/// <param name="query">The source query. Cannot be null.</param>
	/// <param name="totalCountAsync">Counts the query without its page. Cannot be null.</param>
	/// <param name="cursorOptions">The keyset cursor of the page, or <see langword="null"/> for an offset page.</param>
	/// <param name="options">Whether the total is counted and how the continuation token is signed.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <returns>An asynchronous paged enumerable over the page.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="query"/> or <paramref name="totalCountAsync"/> is null.</exception>
	/// <exception cref="InvalidOperationException"><paramref name="cursorOptions"/> is set and the query has a <c>Skip</c> or
	/// does not end with <c>Take(pageSize)</c>.</exception>
	public static IAsyncPagedEnumerable<T> Create<T>(
		IQueryable<T> query,
		Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync,
		CursorOptions<T>? cursorOptions = null,
		PaginationOptions? options = null,
		PaginationStrategy strategy = PaginationStrategy.Manual)
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(totalCountAsync);

		return new AsyncPagedEnumerable<T>(query, cursorOptions, options, strategy, totalCountAsync);
	}

	/// <summary>
	/// Like <see cref="Create{T}(IQueryable{T}, Func{IQueryable{T}, CancellationToken, ValueTask{long}}, CursorOptions{T}?, PaginationOptions?, PaginationStrategy)"/>,
	/// for a provider that reads the page and its total in one command when each row carries the count of the query without
	/// its page (EF Core inlines that scalar subquery). <paramref name="totalCountAsync"/> then counts only an empty page
	/// beyond the first. Used by Xpandables.EntityFramework.
	/// </summary>
	internal static IAsyncPagedEnumerable<T> CreateWithTotalInRow<T>(
		IQueryable<T> query,
		Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync,
		CursorOptions<T>? cursorOptions,
		PaginationOptions? options,
		PaginationStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(totalCountAsync);

		return new AsyncPagedEnumerable<T>(query, cursorOptions, options, strategy, totalCountAsync, totalInRow: true);
	}

	/// <summary>
	/// Creates an asynchronous paged enumerable over a query enumerated as written, whose pagination a factory provides.
	/// </summary>
	/// <remarks>The factory is called on the first pagination request, and again after a failed attempt; nothing is
	/// counted and the query's <c>Skip</c>/<c>Take</c> are not read.</remarks>
	/// <typeparam name="T">The type of elements contained in the query.</typeparam>
	/// <param name="query">The source query. Cannot be null.</param>
	/// <param name="paginationFactory">Provides the pagination. Cannot be null.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <returns>An asynchronous paged enumerable over the query.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="query"/> or <paramref name="paginationFactory"/> is null.</exception>
	public static IAsyncPagedEnumerable<T> Create<T>(
		IQueryable<T> query,
		Func<CancellationToken, ValueTask<Pagination>> paginationFactory,
		PaginationStrategy strategy = PaginationStrategy.Manual) =>
		new AsyncPagedEnumerable<T>(query, paginationFactory, strategy);

	/// <summary>
	/// Creates a new asynchronous paged enumerable using the specified factory and pagination strategy.
	/// </summary>
	/// <remarks>Use this method to construct an <see cref="IAsyncPagedEnumerable{T}"/> when you need to defer creation or
	/// customize pagination behavior. The factory function is invoked on first use (enumeration or a pagination
	/// request) by the returned enumerable or any view <c>WithStrategy</c> returns, and again after a failed attempt,
	/// until one succeeds; its result is shared by all of them, and disposing any of them disposes it.</remarks>
	/// <typeparam name="T">The type of the elements in the paged enumerable.</typeparam>
	/// <param name="factory">A factory function that, given a cancellation token, returns a task that produces an asynchronous paged
	/// enumerable of type T. Cannot be null.</param>
	/// <returns>An asynchronous paged enumerable of type T created by the specified factory. It enumerates the produced
	/// sequence with that sequence's own strategy; <c>WithStrategy</c> returns a view enumerated with another.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="factory"/> is null.</exception>
	public static IAsyncPagedEnumerable<T> Create<T>(
		Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory) =>
		new AsyncPagedFactoryEnumerable<T>(factory);

	/// <summary>
	/// Creates an empty asynchronous paged enumerable of the specified type.
	/// </summary>
	/// <remarks>Use this method to obtain an empty paged enumerable when no items are available or as a
	/// default value. The returned enumerable yields no elements and supports pagination according to the provided or
	/// default settings.</remarks>
	/// <typeparam name="T">The type of elements in the paged enumerable.</typeparam>
	/// <param name="pagination">The pagination settings to use for the enumerable. If null, default pagination is applied.</param>
	/// <returns>An empty <see cref="IAsyncPagedEnumerable{T}"/> instance with the specified pagination settings.</returns>
	public static IAsyncPagedEnumerable<T> Empty<T>(Pagination? pagination = null)
	{
		return new AsyncPagedEnumerable<T>(AsyncEnumerable.Empty<T>(), pagination ?? Pagination.Empty,
			PaginationStrategy.Manual);
	}
}
