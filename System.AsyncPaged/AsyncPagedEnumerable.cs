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
/// Represents an asynchronous, paged enumerable over a sequence with lazy pagination metadata computation.
/// </summary>
/// <typeparam name="T">The type of elements in the sequence.</typeparam>
public sealed class AsyncPagedEnumerable<T> : IAsyncPagedEnumerable<T>, IAsyncDisposable, IDisposable
{
	private readonly IAsyncEnumerable<T>? _source;
	private readonly IQueryable<T>? _queryable;
	private readonly Func<CancellationToken, ValueTask<Pagination>> _paginationFactory;
	private readonly PaginationStrategy _strategy;
	private readonly CursorOptions<T>? _cursorOptions;

	// Lazy materialization
	private List<T>? _materializedItems;
	private readonly SemaphoreSlim _materializationLock = new(1, 1);

	// Lazy pagination - SemaphoreSlim double-check pattern
	private readonly SemaphoreSlim _paginationLock = new(1, 1);
	private Task<Pagination>? _paginationTask;
	private Pagination _pagination;

	// Scopes the shared pagination task to this instance's lifetime rather than to whichever caller
	// happened to trigger it first.
	private readonly CancellationTokenSource _lifetimeCts = new();
	private int _disposed;

	/// <summary>
	/// Initializes a new instance of the <see cref="AsyncPagedEnumerable{T}"/> class with an async enumerable source.
	/// </summary>
	/// <remarks>
	/// This constructor is designed for scenarios where pagination metadata can be provided via a factory function.
	/// The pagination state is computed lazily when <see cref="GetPaginationAsync"/> is called.
	/// </remarks>
	/// <param name="source">The asynchronous enumerable representing the data source. Cannot be <see langword="null"/>.</param>
	/// <param name="paginationFactory">A factory function that creates <see cref="Pagination"/> metadata.
	/// If null, pagination defaults to <see cref="Pagination.Empty"/>.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IAsyncEnumerable<T> source,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None)
	{
		ArgumentNullException.ThrowIfNull(source);

		_source = source;
		_paginationFactory = paginationFactory ?? AsyncEnumerablePaginationFactory(source);
		_pagination = Pagination.Empty;
		_strategy = strategy;
		_cursorOptions = null;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="AsyncPagedEnumerable{T}"/> class with a queryable source.
	/// </summary>
	/// <remarks>
	/// This constructor is designed for IQueryable sources where pagination metadata can be extracted from
	/// the query expression or via a custom factory.
	/// </remarks>
	/// <param name="query">The queryable data source. Cannot be <see langword="null"/>.</param>
	/// <param name="cursorOptions">Optional cursor metadata used to drive continuation token formatting.</param>
	/// <param name="paginationFactory">A factory function that creates <see cref="Pagination"/> metadata. 
	/// If null, pagination will be inferred from the query.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IQueryable<T> query,
		CursorOptions<T>? cursorOptions = null,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None)
	{
		ArgumentNullException.ThrowIfNull(query);

		_queryable = query;
		_cursorOptions = cursorOptions;
		_paginationFactory = paginationFactory ?? QueryablePaginationFactory(query, cursorOptions);
		_pagination = Pagination.Empty;
		_strategy = strategy;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy)
	{
		// Return a new instance with the updated strategy but sharing the same source definition.
		// Note: This creates a new view. If the source is an IAsyncEnumerable that cannot be iterated twice,
		// this should be used with caution. However, for IQueryable or List-based sources, it is safe.

		if (_strategy == strategy)
		{
			return this;
		}

		if (_source is not null)
		{
			return new AsyncPagedEnumerable<T>(_source, _paginationFactory, strategy);
		}

		if (_queryable is not null)
		{
			return new AsyncPagedEnumerable<T>(_queryable, _cursorOptions, _paginationFactory, strategy);
		}

		return this;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		Pagination initial = _pagination;

		IAsyncEnumerator<T> enumerator = (_source, _queryable) switch
		{
			(not null, _) when _materializedItems is not null => _materializedItems.ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken),
			(not null, _) => _source.GetAsyncEnumerator(cancellationToken),
			(null, not null) => _queryable.ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken),
			_ => AsyncPagedEnumerator.Empty<T>(initial)
		};

		return AsyncPagedEnumerator.Create(enumerator, initial, _strategy, cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

		// Fast path: already computed successfully. The completed task is the source of truth, not the
		// cached struct: a task reaches IsCompletedSuccessfully before the continuation that assigns
		// the field runs, so a concurrent caller landing in that window used to read a stale
		// Pagination.Empty.
		Task<Pagination>? existing = Volatile.Read(ref _paginationTask);
		if (existing is { IsCompletedSuccessfully: true })
		{
			return existing.GetAwaiter().GetResult();
		}

		await _paginationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			// Double-check inside the lock; allow retry on faulted/cancelled.
			if (_paginationTask is null or { IsFaulted: true } or { IsCanceled: true })
			{
				// The shared task must not inherit the first caller's token, or that caller cancelling
				// would hand every later caller an OperationCanceledException from a poisoned task.
				// Callers observe their own token through the WaitAsync above and the wait below.
				_paginationTask = _paginationFactory(_lifetimeCts.Token).AsTask();
			}

			existing = _paginationTask;
		}
		finally
		{
			_paginationLock.Release();
		}

		Pagination result = await existing.WaitAsync(cancellationToken).ConfigureAwait(false);
		_pagination = result;
		return result;
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		_lifetimeCts.Cancel();
		(_source as IDisposable)?.Dispose();
		_materializationLock.Dispose();
		_paginationLock.Dispose();
		_lifetimeCts.Dispose();
	}

	/// <inheritdoc/>
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		await _lifetimeCts.CancelAsync().ConfigureAwait(false);

		// The source may itself own an HTTP response or a pipe; releasing it is the whole point of
		// making this type disposable.
		switch (_source)
		{
			case IAsyncDisposable asyncDisposable:
				await asyncDisposable.DisposeAsync().ConfigureAwait(false);
				break;
			case IDisposable disposable:
				disposable.Dispose();
				break;
			default:
				break;
		}

		_materializationLock.Dispose();
		_paginationLock.Dispose();
		_lifetimeCts.Dispose();
	}

	private static Func<CancellationToken, ValueTask<Pagination>> QueryablePaginationFactory(
		IQueryable<T> queryable,
		CursorOptions<T>? cursorOptions)
	{
		(IQueryable<T>? normalizedQuery, int? skip, int? take) = QueryPaginationNormalizer.Normalize(queryable);
		return async cancellationToken =>
		{
			cancellationToken.ThrowIfCancellationRequested();
			long totalCountLong = normalizedQuery.LongCount();
			int? totalCount = totalCountLong switch
			{
				< 0 => null,
				> int.MaxValue => int.MaxValue,
				_ => (int)totalCountLong
			};

			int pageSize = take ?? 0;
			string? cursorToken = cursorOptions?.FormatAppliedToken();
			string? continuationToken = !string.IsNullOrWhiteSpace(cursorToken)
				? $"cursor:{cursorToken}"
				: (skip, take) switch
				{
					(not null and > 0, not null and > 0) => $"offset:{skip.Value + take.Value}",
					_ => null
				};

			int currentPage = (take, skip) switch
			{
				(not null and > 0, not null and >= 0) => (skip.Value / take.Value) + 1,
				_ => pageSize > 0 ? 1 : 0
			};

			return Pagination.Create(pageSize, currentPage, continuationToken: continuationToken, totalCount);
		};
	}

	private Func<CancellationToken, ValueTask<Pagination>> AsyncEnumerablePaginationFactory(IAsyncEnumerable<T> source)
	{
		return async cancellationToken =>
		{
			await _materializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				if (_materializedItems is not null)
				{
					int count = _materializedItems.Count;
					return Pagination.Create(pageSize: count, currentPage: count > 0 ? 1 : 0, totalCount: count);
				}

				_materializedItems = await source.ToListAsync(cancellationToken).ConfigureAwait(false);
				int totalCount = _materializedItems.Count;

				return Pagination.Create(pageSize: totalCount, currentPage: totalCount > 0 ? 1 : 0, totalCount: totalCount);
			}
			finally
			{
				_materializationLock.Release();
			}
		};
	}

}

/// <summary>
/// Provides an asynchronously paged enumerable that uses a factory function to lazily initialize the underlying
/// enumerable sequence.
/// </summary>
/// <remarks>The factory function is invoked once when enumeration begins or when pagination information is first
/// requested. Initialization is thread-safe and the result is cached for subsequent operations.</remarks>
/// <typeparam name="T">The type of elements in the enumerable sequence.</typeparam>
public sealed class AsyncPagedFactoryEnumerable<T> : IAsyncPagedEnumerable<T>, IDisposable
{
	private readonly Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> _factory;
	private readonly PaginationStrategy _strategy;
	private readonly SemaphoreSlim _initializationLock = new(1, 1);
	private int _disposed;
	private IAsyncPagedEnumerable<T>? _inner;
	private Pagination _pagination = Pagination.Empty;
	private volatile bool _initialized;

	internal AsyncPagedFactoryEnumerable(
		Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory,
		PaginationStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(factory);
		_factory = factory;
		_strategy = strategy;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		new Enumerator(this, cancellationToken);

	/// <inheritdoc/>
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		if (_initialized)
		{
			if (_inner is null)
			{
				return _pagination;
			}

			_pagination = await _inner.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
			return _pagination;
		}

		await _initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (!_initialized)
			{
				_inner = await _factory(cancellationToken).ConfigureAwait(false);
				_initialized = true;
			}
		}
		finally
		{
			_initializationLock.Release();
		}

		if (_inner is null)
		{
			return _pagination;
		}

		_pagination = await _inner.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
		return _pagination;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy)
	{
		if (_strategy == strategy)
		{
			return this;
		}

		return new AsyncPagedFactoryEnumerable<T>(_factory, strategy);
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		// The inner sequence is what actually owns the expensive resource - typically an HTTP response
		// or a PipeReader over its body. Disposing only the lock leaked one per created sequence.
		(_inner as IDisposable)?.Dispose();
		_initializationLock.Dispose();
	}

	/// <inheritdoc/>
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		if (_inner is not null)
		{
			await _inner.DisposeAsync().ConfigureAwait(false);
		}

		_initializationLock.Dispose();
	}

	private sealed class Enumerator(AsyncPagedFactoryEnumerable<T> parent, CancellationToken token) : IAsyncPagedEnumerator<T>
	{
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Usage",
			"CA2213:Disposable fields should be disposed",
			Justification = "The enumerator borrows its parent; the parent owns and disposes the inner sequence.")]
		private readonly AsyncPagedFactoryEnumerable<T> _parent = parent;
		private readonly CancellationToken _token = token;
		private IAsyncPagedEnumerator<T>? _inner;
		private readonly Pagination _fallbackPagination = Pagination.Empty;

		public T Current => _inner is not null ? _inner.Current : default!;

		public ref readonly Pagination Pagination => ref (_inner is not null ? ref _inner.Pagination : ref _fallbackPagination);

		public PaginationStrategy Strategy => _inner?.Strategy ?? _parent._strategy;

		public async ValueTask<bool> MoveNextAsync()
		{
			_token.ThrowIfCancellationRequested();

			if (!_parent._initialized)
			{
				await _parent._initializationLock.WaitAsync(_token).ConfigureAwait(false);
				try
				{
					if (!_parent._initialized)
					{
						_parent._inner = await _parent._factory(_token).ConfigureAwait(false);
						_parent._initialized = true;
					}
				}
				finally
				{
					_parent._initializationLock.Release();
				}
			}

			_inner ??= _parent._inner!.GetAsyncEnumerator(_token);
			bool moved = await _inner.MoveNextAsync().ConfigureAwait(false);
			_parent._pagination = _inner.Pagination;
			return moved;
		}

		public async ValueTask DisposeAsync()
		{
			if (_inner is not null)
			{
				await _inner.DisposeAsync().ConfigureAwait(false);
			}
		}
	}
}
