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
/// An ordered paged sequence: a BCL <see cref="IOrderedAsyncEnumerable{TElement}"/> over a paged source, carrying
/// that source's page size and current page (an ordering moves the items: the total and the continuation token are
/// not carried) and forwarding its disposal.
/// </summary>
/// <remarks>
/// Sorting is delegated to <see cref="AsyncEnumerable"/>: each key is computed once per element, the sort is
/// stable, and every subordinate key is evaluated for every element, exactly as in the BCL. Subordinate keys, sync
/// or async, keep the root source and the strategy along the chain.
/// </remarks>
/// <typeparam name="TElement">The element type of the sequence.</typeparam>
internal sealed class OrderedAsyncPagedEnumerable<TElement> : IOrderedAsyncPagedEnumerable<TElement>, IOrderedAsyncEnumerable<TElement>
{
	private readonly IAsyncPagedEnumerable<TElement> _source;
	private readonly IOrderedAsyncEnumerable<TElement> _ordered;
	private readonly PaginationStrategy _strategy;

	// The pagination read through GetPaginationAsync, shared by every view of the chain (ThenBy, WithStrategy): an
	// enumerator starts from it, as with the other sequences (Pagination.Empty before it is read).
	private readonly StrongBox<StrongBox<Pagination>?> _computed;

	internal OrderedAsyncPagedEnumerable(
		IAsyncPagedEnumerable<TElement> source,
		IOrderedAsyncEnumerable<TElement> ordered,
		PaginationStrategy strategy)
		: this(source, ordered, strategy, new StrongBox<StrongBox<Pagination>?>())
	{
	}

	private OrderedAsyncPagedEnumerable(
		IAsyncPagedEnumerable<TElement> source,
		IOrderedAsyncEnumerable<TElement> ordered,
		PaginationStrategy strategy,
		StrongBox<StrongBox<Pagination>?> computed)
	{
		_source = source;
		_ordered = ordered;
		_strategy = strategy;
		_computed = computed;
	}

	/// <inheritdoc/>
	public IOrderedAsyncPagedEnumerable<TElement> CreateOrderedEnumerable<TKey>(
		Func<TElement, TKey> keySelector,
		IComparer<TKey>? comparer,
		bool descending) =>
		ThenBy(keySelector, comparer, descending);

	/// <inheritdoc/>
	IOrderedAsyncEnumerable<TElement> IOrderedAsyncEnumerable<TElement>.CreateOrderedAsyncEnumerable<TKey>(
		Func<TElement, TKey> keySelector,
		IComparer<TKey>? comparer,
		bool descending) =>
		ThenBy(keySelector, comparer, descending);

	/// <inheritdoc/>
	IOrderedAsyncEnumerable<TElement> IOrderedAsyncEnumerable<TElement>.CreateOrderedAsyncEnumerable<TKey>(
		Func<TElement, CancellationToken, ValueTask<TKey>> keySelector,
		IComparer<TKey>? comparer,
		bool descending)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return new OrderedAsyncPagedEnumerable<TElement>(
			_source,
			_ordered.CreateOrderedAsyncEnumerable(keySelector, comparer, descending),
			_strategy,
			_computed);
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<TElement> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerator.Create(
			_ordered.GetAsyncEnumerator(cancellationToken),
			Volatile.Read(ref _computed.Value)?.Value ?? Pagination.Empty,
			_strategy,
			cancellationToken);

	/// <inheritdoc/>
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		Pagination pagination = System.Linq.PagedOperators.Reshaped(await _source.GetPaginationAsync(cancellationToken).ConfigureAwait(false));
		Volatile.Write(ref _computed.Value, new StrongBox<Pagination>(pagination));
		return pagination;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerable<TElement> WithStrategy(PaginationStrategy strategy) =>
		strategy == _strategy ? this : new OrderedAsyncPagedEnumerable<TElement>(_source, _ordered, strategy, _computed);

	/// <inheritdoc/>
	public ValueTask DisposeAsync() => _source.DisposeAsync();

	private OrderedAsyncPagedEnumerable<TElement> ThenBy<TKey>(
		Func<TElement, TKey> keySelector,
		IComparer<TKey>? comparer,
		bool descending)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return new OrderedAsyncPagedEnumerable<TElement>(
			_source,
			_ordered.CreateOrderedAsyncEnumerable(keySelector, comparer, descending),
			_strategy,
			_computed);
	}
}
