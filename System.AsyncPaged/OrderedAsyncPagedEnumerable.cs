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
/// Buffers a paged sequence and yields it sorted by an ordered chain of keys, preserving the
/// source pagination metadata.
/// </summary>
/// <remarks>
/// Each <c>ThenBy</c> appends a key rather than re-sorting, so a chain of N keys still performs a
/// single sort. The sort is stable: the source index breaks ties that every key considers equal,
/// which is what makes a subordinate key refine — rather than replace — the ordering before it.
/// </remarks>
/// <typeparam name="TElement">The element type of the sequence.</typeparam>
internal sealed class OrderedAsyncPagedEnumerable<TElement> : IOrderedAsyncPagedEnumerable<TElement>
{
    private readonly IAsyncPagedEnumerable<TElement> _source;
    private readonly Comparison<TElement>[] _keys;
    private readonly PaginationStrategy _strategy;

    internal OrderedAsyncPagedEnumerable(
        IAsyncPagedEnumerable<TElement> source,
        Comparison<TElement> primaryKey,
        PaginationStrategy strategy = PaginationStrategy.Manual)
        : this(source, [primaryKey], strategy)
    {
    }

    private OrderedAsyncPagedEnumerable(
        IAsyncPagedEnumerable<TElement> source,
        Comparison<TElement>[] keys,
        PaginationStrategy strategy)
    {
        _source = source;
        _keys = keys;
        _strategy = strategy;
    }

    /// <summary>
    /// Builds the comparison for a single sort key.
    /// </summary>
    /// <remarks>
    /// Descending is expressed by swapping the operands rather than negating the result, so that a
    /// comparer returning <see cref="int.MinValue"/> cannot overflow when negated.
    /// </remarks>
    internal static Comparison<TElement> CreateKeyComparison<TKey>(
        Func<TElement, TKey> keySelector,
        IComparer<TKey>? comparer,
        bool descending)
    {
        IComparer<TKey> effective = comparer ?? Comparer<TKey>.Default;

        return descending
            ? (x, y) => effective.Compare(keySelector(y), keySelector(x))
            : (x, y) => effective.Compare(keySelector(x), keySelector(y));
    }

    /// <inheritdoc/>
    public IOrderedAsyncPagedEnumerable<TElement> CreateOrderedEnumerable<TKey>(
        Func<TElement, TKey> keySelector,
        IComparer<TKey>? comparer,
        bool descending)
    {
        ArgumentNullException.ThrowIfNull(keySelector);

        return new OrderedAsyncPagedEnumerable<TElement>(
            _source,
            [.. _keys, CreateKeyComparison(keySelector, comparer, descending)],
            _strategy);
    }

    /// <inheritdoc/>
    public IAsyncPagedEnumerator<TElement> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        Build().GetAsyncEnumerator(cancellationToken);

    /// <inheritdoc/>
    public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
        _source.GetPaginationAsync(cancellationToken);

    /// <inheritdoc/>
    public IAsyncPagedEnumerable<TElement> WithStrategy(PaginationStrategy strategy) =>
        strategy == _strategy ? this : new OrderedAsyncPagedEnumerable<TElement>(_source, _keys, strategy);

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _source.DisposeAsync();

    private IAsyncPagedEnumerable<TElement> Build() =>
        AsyncPagedEnumerable.Create(
            Sorted(),
            ct => new ValueTask<Pagination>(_source.GetPaginationAsync(ct)),
            _strategy);

    private async IAsyncEnumerable<TElement> Sorted([EnumeratorCancellation] CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var buffer = new List<TElement>();
        await foreach (TElement item in _source.WithCancellation(ct).ConfigureAwait(false))
        {
            buffer.Add(item);
        }

        TElement[] items = [.. buffer];
        int[] order = new int[items.Length];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Comparison<TElement>[] keys = _keys;
        Array.Sort(order, (left, right) =>
        {
            foreach (Comparison<TElement> key in keys)
            {
                int result = key(items[left], items[right]);
                if (result != 0)
                {
                    return result;
                }
            }

            // Ties fall back to source position, which is what makes the sort stable.
            return left.CompareTo(right);
        });

        foreach (int index in order)
        {
            ct.ThrowIfCancellationRequested();
            yield return items[index];
        }
    }
}
