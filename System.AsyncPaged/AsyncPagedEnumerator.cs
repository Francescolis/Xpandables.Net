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
/// Provides asynchronous, paged enumeration over a sequence of elements, supporting various pagination strategies.
/// </summary>
/// <remarks>Wraps a source enumerator: the items are the source's, and the pagination starts from the value given at
/// creation and follows the items read according to the strategy (it is brought up to date when it is read). Create one with
/// <see cref="AsyncPagedEnumerator.Create{T}"/> or <see cref="AsyncPagedEnumerator.Empty{T}"/>. Disposing it disposes the source enumerator; a
/// <see cref="MoveNextAsync"/> after disposal throws <see cref="ObjectDisposedException"/>.</remarks>
/// <typeparam name="T">The type of elements to enumerate.</typeparam>
public sealed class AsyncPagedEnumerator<T> : IAsyncPagedEnumerator<T>
{
    private readonly IAsyncEnumerator<T>? _sourceEnumerator;
    private readonly CancellationToken _cancellationToken;
    private readonly PaginationStrategy _strategy;
    private Pagination _pagination;
    private bool _disposed;
    private bool _ended;
    private long _itemIndex;
    private long _paginatedIndex;

    /// <inheritdoc/>
    public PaginationStrategy Strategy => _strategy;

    /// <inheritdoc/>
    public ref readonly Pagination Pagination
    {
        get
        {
            // The items read since the last access are applied here rather than after each item: reading an item
            // costs an increment, whatever the strategy.
            if (_strategy != PaginationStrategy.Manual && (_paginatedIndex != _itemIndex || _ended))
            {
                UpdatePagination();
            }

            return ref _pagination;
        }
    }

    /// <summary>
    /// Gets the current element.
    /// </summary>
    public T Current { get; private set; } = default!;

    /// <summary>
    /// Initializes a new instance for an empty enumerator.
    /// </summary>
    /// <param name="pagination">The initial pagination context.</param>
    internal AsyncPagedEnumerator(Pagination pagination)
    {
        _sourceEnumerator = null;
        _cancellationToken = default;
        _pagination = pagination;
        _strategy = PaginationStrategy.Manual;
    }

    /// <summary>
    /// Initializes a new instance with a source enumerator.
    /// </summary>
    /// <param name="sourceEnumerator">The source enumerator to wrap.</param>
    /// <param name="pagination">The initial pagination context.</param>
    /// <param name="strategy">The pagination strategy to apply.</param>
    /// <param name="cancellationToken">The cancellation token to observe.</param>
    internal AsyncPagedEnumerator(
        IAsyncEnumerator<T> sourceEnumerator,
        Pagination pagination,
        PaginationStrategy strategy,
        CancellationToken cancellationToken)
    {
        _sourceEnumerator = sourceEnumerator;
        _cancellationToken = cancellationToken;
        _pagination = pagination;
        _strategy = strategy;
    }

    /// <inheritdoc/>
    [Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Not handled: handed to the returned task, as an async method would.")]
    public ValueTask<bool> MoveNextAsync()
    {
        // Every exception leaves through the returned task, as from an async method.
        if (_disposed)
        {
            return AsyncPagedEnumerator.FromExceptionAsync(new ObjectDisposedException(GetType().FullName));
        }

        if (_cancellationToken.IsCancellationRequested)
        {
            return AsyncPagedEnumerator.FromExceptionAsync(new OperationCanceledException(_cancellationToken));
        }

        if (_sourceEnumerator is null)
        {
            Current = default!;
            return new ValueTask<bool>(false);
        }

        // No state machine when the source answers synchronously, which a buffered or in-memory source does for
        // nearly every item.
        ValueTask<bool> next;
        try
        {
            next = _sourceEnumerator.MoveNextAsync();
        }
        catch (Exception exception)
        {
            return AsyncPagedEnumerator.FromExceptionAsync(exception);
        }

        return next.IsCompletedSuccessfully
            ? new ValueTask<bool>(OnMoved(next.Result))
            : AwaitMoveNextAsync(next);
    }

    private async ValueTask<bool> AwaitMoveNextAsync(ValueTask<bool> next) =>
        OnMoved(await next.ConfigureAwait(false));

    private bool OnMoved(bool moved)
    {
        if (!moved)
        {
            _ended = true;
            Current = default!;
            return false;
        }

        Current = _sourceEnumerator!.Current;
        _itemIndex++;
        return true;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (_sourceEnumerator is not null)
        {
            await _sourceEnumerator.DisposeAsync().ConfigureAwait(false);
        }

        _disposed = true;
    }

    private void UpdatePagination()
    {
        long index = _itemIndex;
        if (index != _paginatedIndex)
        {
            _paginatedIndex = index;
            UpdatePagination(index);
        }

        if (_ended && _strategy == PaginationStrategy.ItemAware && _pagination.TotalCount is null)
        {
            // A count past int.MaxValue does not fit TotalCount: it stays unknown.
            _pagination = _pagination with { TotalCount = index <= int.MaxValue ? (int)index : null };
        }
    }

    private void UpdatePagination(long index)
    {
        // Pagination holds ints: past int.MaxValue items the page saturates instead of overflowing (checked
        // arithmetic).
        if (_strategy == PaginationStrategy.ItemAware)
        {
            if (_pagination.PageSize == 0)
            {
                _pagination = _pagination with { PageSize = 1, CurrentPage = (int)Math.Min(index, int.MaxValue) };
            }
            else
            {
                _pagination = _pagination with { CurrentPage = (int)Math.Min(index, int.MaxValue) };
            }
            return;
        }

        if (_strategy == PaginationStrategy.PageAware)
        {
            int pageSize = _pagination.PageSize;
            int currentPage = pageSize > 0 ? (int)Math.Min(((index - 1) / pageSize) + 1, int.MaxValue) : 1;
            if (currentPage != _pagination.CurrentPage)
            {
                _pagination = _pagination with { CurrentPage = currentPage };
            }
        }
    }
}
