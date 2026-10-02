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
    /// request and again after a failed attempt. If not specified, the source is materialized and the pagination
    /// reports its total only (<see cref="Pagination.FromTotalCount(int)"/>).</param>
    /// <param name="strategy">The pagination strategy to apply.</param>
    /// <returns>An asynchronous paged enumerable that iterates over the items in the source sequence according to the specified
    /// pagination strategy.</returns>
    public static IAsyncPagedEnumerable<T> Create<T>(
        IAsyncEnumerable<T> source,
        Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
        PaginationStrategy strategy = PaginationStrategy.Manual) =>
        new AsyncPagedEnumerable<T>(source, paginationFactory, strategy);

    /// <summary>
    /// Creates an asynchronous paged enumerable over the specified query, optionally using a custom pagination
    /// strategy.
    /// </summary>
    /// <remarks>The returned enumerable supports asynchronous iteration and paging, allowing efficient
    /// retrieval of large result sets. If a custom pagination factory is provided, it is called on the first
    /// pagination request, and again after a failed attempt. This method does not execute the query until
    /// enumeration begins.
    /// <para>Without a pagination factory, the total count is the synchronous <c>LongCount()</c> of the query with
    /// <c>Skip</c>/<c>Take</c> removed, which blocks the calling thread on a database provider. Use
    /// <see cref="Create{T}(IQueryable{T}, Func{IQueryable{T}, CancellationToken, ValueTask{long}}, CursorOptions{T}?, PaginationStrategy)"/>
    /// to count asynchronously.</para></remarks>
    /// <typeparam name="T">The type of elements contained in the query and returned by the paged enumerable.</typeparam>
    /// <param name="query">The source query to enumerate asynchronously in pages. Cannot be null.</param>
    /// <param name="cursorOptions">Optional cursor pagination configuration applied when deriving continuation tokens.</param>
    /// <param name="paginationFactory">An optional factory function that provides the pagination. If null, the
    /// pagination is derived from the query.</param>
    /// <param name="strategy">The pagination strategy to apply.</param>
    /// <returns>An asynchronous paged enumerable that yields elements of type T from the source query according to the specified
    /// or default pagination.</returns>
    public static IAsyncPagedEnumerable<T> Create<T>(
        IQueryable<T> query,
        CursorOptions<T>? cursorOptions = null,
        Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
        PaginationStrategy strategy = PaginationStrategy.Manual) =>
        new AsyncPagedEnumerable<T>(query, cursorOptions, paginationFactory, strategy);

    /// <summary>
    /// Creates an asynchronous paged enumerable over the specified query whose total count is computed
    /// asynchronously.
    /// </summary>
    /// <remarks><paramref name="totalCountAsync"/> receives the query with its <c>Skip</c>/<c>Take</c> removed, as
    /// the synchronous path counts it, for example <c>(q, ct) =&gt; new ValueTask&lt;long&gt;(q.LongCountAsync(ct))</c>
    /// with Entity Framework Core. It is called when the pagination is first requested, and again after a failed attempt,
    /// until one succeeds, with a token that is cancelled when the returned sequence is disposed. The page size, current
    /// page and continuation token are derived from the query as in
    /// <see cref="Create{T}(IQueryable{T}, CursorOptions{T}?, Func{CancellationToken, ValueTask{Pagination}}?, PaginationStrategy)"/>.
    /// </remarks>
    /// <typeparam name="T">The type of elements contained in the query and returned by the paged enumerable.</typeparam>
    /// <param name="query">The source query to enumerate asynchronously in pages. Cannot be null.</param>
    /// <param name="totalCountAsync">Counts the elements of the query without its <c>Skip</c>/<c>Take</c>. Cannot be null.</param>
    /// <param name="cursorOptions">Optional cursor pagination configuration applied when deriving continuation tokens.</param>
    /// <param name="strategy">The pagination strategy to apply.</param>
    /// <returns>An asynchronous paged enumerable that yields the elements of the query.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> or
    /// <paramref name="totalCountAsync"/> is null.</exception>
    public static IAsyncPagedEnumerable<T> Create<T>(
        IQueryable<T> query,
        Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync,
        CursorOptions<T>? cursorOptions = null,
        PaginationStrategy strategy = PaginationStrategy.Manual)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(totalCountAsync);

        return new AsyncPagedEnumerable<T>(query, cursorOptions, paginationFactory: null, strategy, totalCountAsync);
    }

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
    /// <param name="strategy">The strategy an enumerator of the returned enumerable reports until its first
    /// <c>MoveNextAsync</c>. It is not applied to the items: the returned enumerable enumerates the produced sequence
    /// with that sequence's own strategy, and a view <c>WithStrategy</c> returns with the strategy it was given.</param>
    /// <returns>An asynchronous paged enumerable of type T created by the specified factory.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="factory"/> is null.</exception>
    public static IAsyncPagedEnumerable<T> Create<T>(
        Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory,
        PaginationStrategy strategy = PaginationStrategy.Manual) =>
        new AsyncPagedFactoryEnumerable<T>(factory, strategy);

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
        Pagination p = pagination ?? Pagination.Empty;
        return new AsyncPagedEnumerable<T>(
            AsyncEnumerable.Empty<T>(),
            _ => ValueTask.FromResult(p));
    }
}
