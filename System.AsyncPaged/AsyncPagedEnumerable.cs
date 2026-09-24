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
/// Represents an asynchronous, paged enumerable over a sequence with lazy pagination metadata computation.
/// </summary>
/// <remarks>
/// <para>Each enumeration reads the source, as with any <see cref="IAsyncEnumerable{T}"/>. The pagination is
/// computed once and shared. For an asynchronous source without a pagination factory, the pagination is the
/// number of items, and computing it never reads the source a second time: it reuses the count of an
/// enumeration that completed, joins an enumeration in progress (the items it reads ahead are handed to that
/// enumeration in order), or reads the source once and keeps the items for the enumerations that follow.</para>
/// <para>The views returned by <see cref="WithStrategy"/> share the source, the pagination and the lifetime of
/// this instance; disposing any of them disposes the source.</para>
/// </remarks>
/// <typeparam name="T">The type of elements in the sequence.</typeparam>
public sealed class AsyncPagedEnumerable<T> : IAsyncPagedEnumerable<T>, IAsyncDisposable, IDisposable
{
	private readonly SharedState _state;
	private readonly PaginationStrategy _strategy;

	/// <summary>
	/// Initializes a new instance of the <see cref="AsyncPagedEnumerable{T}"/> class with an async enumerable source.
	/// </summary>
	/// <remarks>
	/// This constructor is designed for scenarios where pagination metadata can be provided via a factory function.
	/// The pagination state is computed lazily when <see cref="GetPaginationAsync"/> is called.
	/// </remarks>
	/// <param name="source">The asynchronous enumerable representing the data source. Cannot be <see langword="null"/>.</param>
	/// <param name="paginationFactory">A factory function that creates <see cref="Pagination"/> metadata.
	/// If null, the pagination is the number of items in the source.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IAsyncEnumerable<T> source,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None)
	{
		ArgumentNullException.ThrowIfNull(source);

		_state = new SharedState(source, paginationFactory);
		_strategy = strategy;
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

		_state = new SharedState(query, paginationFactory ?? QueryablePaginationFactory(query, cursorOptions));
		_strategy = strategy;
	}

	private AsyncPagedEnumerable(SharedState state, PaginationStrategy strategy)
	{
		_state = state;
		_strategy = strategy;
	}

	/// <inheritdoc/>
	/// <remarks>The view shares this instance's source, pagination and lifetime: a source that was already read
	/// to compute the pagination is not read again.</remarks>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		_strategy == strategy ? this : new AsyncPagedEnumerable<T>(_state, strategy);

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		_state.ThrowIfDisposed(this);

		return AsyncPagedEnumerator.Create(
			_state.OpenSource(cancellationToken),
			_state.KnownPagination,
			_strategy,
			cancellationToken);
	}

	/// <inheritdoc/>
	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		_state.GetPaginationAsync(this, cancellationToken);

	/// <inheritdoc/>
	/// <remarks>A source that is only <see cref="IAsyncDisposable"/> is disposed synchronously.</remarks>
	public void Dispose() => _state.Dispose();

	/// <inheritdoc/>
	public ValueTask DisposeAsync() => _state.DisposeAsync();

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

	private static Pagination CountPagination(int count) =>
		Pagination.Create(pageSize: count, currentPage: count > 0 ? 1 : 0, totalCount: count);

	/// <summary>
	/// The source, the pagination and the lifetime shared by an instance and its strategy views.
	/// </summary>
	/// <remarks>
	/// The locks are never disposed: a <see cref="SemaphoreSlim"/> disposed under a waiter leaves that waiter
	/// hanging and makes the holder's release throw. They hold no unmanaged resource
	/// (<see cref="SemaphoreSlim.AvailableWaitHandle"/> is never read), so collection is enough. Disposal
	/// cancels the lifetime token, which ends the pagination computation in progress; every caller that then
	/// acquires the lock observes the disposal.
	/// </remarks>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Usage",
		"CA2213:Disposable fields should be disposed",
		Justification = "Disposing the locks under waiters is the defect this type avoids; see the remarks. The lifetime source is cancelled, and has no timer or linked registration to release.")]
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Design",
		"CA1001:Types that own disposable fields should be disposable",
		Justification = "Disposed through Dispose/DisposeAsync, called by the owning sequence; the locks are deliberately never disposed (see the remarks).")]
	private sealed class SharedState
	{
		private readonly IAsyncEnumerable<T>? _source;
		private readonly IQueryable<T>? _queryable;
		private readonly Func<CancellationToken, ValueTask<Pagination>> _paginationFactory;
		private readonly SemaphoreSlim _paginationLock = new(1, 1);
		private readonly CancellationTokenSource _lifetime = new();
		private Task<Pagination>? _paginationTask;
		private int _disposed;

		// Counting a source without a pagination factory (all under _sync).
		private readonly bool _countsSource;
		private readonly Lock _sync = new();
		private Task<List<T>>? _materialization;
		private TrackedEnumerator? _tracked;
		private int? _completedCount;

		internal SharedState(IAsyncEnumerable<T> source, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory)
		{
			_source = source;
			_countsSource = paginationFactory is null;
			_paginationFactory = paginationFactory ?? CountSourceAsync;
		}

		internal SharedState(IQueryable<T> queryable, Func<CancellationToken, ValueTask<Pagination>> paginationFactory)
		{
			_queryable = queryable;
			_paginationFactory = paginationFactory;
		}

		/// <summary>
		/// The pagination if it has been computed, otherwise <see cref="Pagination.Empty"/>.
		/// </summary>
		/// <remarks>Read from the completed task, a reference published once, never from a copy of the struct
		/// that a concurrent writer could be halfway through.</remarks>
		internal Pagination KnownPagination =>
			Volatile.Read(ref _paginationTask) is { IsCompletedSuccessfully: true } task ? task.Result : Pagination.Empty;

		internal void ThrowIfDisposed(object owner) =>
			ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, owner);

		internal IAsyncEnumerator<T> OpenSource(CancellationToken cancellationToken)
		{
			if (_queryable is not null)
			{
				return _queryable.ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken);
			}

			if (!_countsSource)
			{
				return _source!.GetAsyncEnumerator(cancellationToken);
			}

			lock (_sync)
			{
				if (_materialization is not null)
				{
					return ReplayAsync(_materialization, cancellationToken).GetAsyncEnumerator(cancellationToken);
				}

				// The first enumeration is tracked, so that a pagination request can count through it
				// instead of reading the source again. Later ones read the source as usual.
				if (_tracked is null && _completedCount is null)
				{
					_tracked = new TrackedEnumerator(this, _source!.GetAsyncEnumerator(cancellationToken));
					return _tracked;
				}
			}

			return _source!.GetAsyncEnumerator(cancellationToken);
		}

		internal async Task<Pagination> GetPaginationAsync(object owner, CancellationToken cancellationToken)
		{
			ThrowIfDisposed(owner);

			// Fast path: already computed successfully. The completed task is the source of truth.
			Task<Pagination>? existing = Volatile.Read(ref _paginationTask);
			if (existing is { IsCompletedSuccessfully: true })
			{
				return existing.GetAwaiter().GetResult();
			}

			await _paginationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				ThrowIfDisposed(owner);

				// Double-check inside the lock; allow retry on faulted/cancelled.
				if (_paginationTask is null or { IsFaulted: true } or { IsCanceled: true })
				{
					// The shared task must not inherit the first caller's token, or that caller cancelling
					// would hand every later caller an OperationCanceledException from a poisoned task.
					// Callers observe their own token through the WaitAsync above and the wait below.
					Volatile.Write(ref _paginationTask, _paginationFactory(_lifetime.Token).AsTask());
				}

				existing = _paginationTask!;
			}
			finally
			{
				_ = _paginationLock.Release();
			}

			return await existing.WaitAsync(cancellationToken).ConfigureAwait(false);
		}

		private async ValueTask<Pagination> CountSourceAsync(CancellationToken cancellationToken)
		{
			Task<List<T>> materialization;
			TrackedEnumerator? tracked;

			lock (_sync)
			{
				if (_completedCount is { } count)
				{
					return CountPagination(count);
				}

				tracked = _tracked;
				materialization = tracked is null
					? _materialization ??= MaterializeAsync(cancellationToken)
					: null!;
			}

			if (tracked is not null)
			{
				return CountPagination(await tracked.CountAllAsync(cancellationToken).ConfigureAwait(false));
			}

			List<T> items = await materialization.ConfigureAwait(false);
			return CountPagination(items.Count);
		}

		private async Task<List<T>> MaterializeAsync(CancellationToken cancellationToken)
		{
			await Task.Yield();
			return await _source!.ToListAsync(cancellationToken).ConfigureAwait(false);
		}

		private static async IAsyncEnumerable<T> ReplayAsync(
			Task<List<T>> materialization,
			[EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			List<T> items = await materialization.WaitAsync(cancellationToken).ConfigureAwait(false);

			for (int i = 0; i < items.Count; i++)
			{
				cancellationToken.ThrowIfCancellationRequested();
				yield return items[i];
			}
		}

		private void OnTrackedCompleted(int count)
		{
			lock (_sync)
			{
				_completedCount ??= count;
			}
		}

		private void OnTrackedAbandoned(TrackedEnumerator tracked)
		{
			lock (_sync)
			{
				if (ReferenceEquals(_tracked, tracked) && _completedCount is null)
				{
					_tracked = null;
				}
			}
		}

		internal void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			_lifetime.Cancel();

			switch (_source)
			{
				case IDisposable disposable:
					disposable.Dispose();
					break;
				case IAsyncDisposable asyncDisposable:
					// Only asynchronously disposable (an async iterator, a sequence over a pipe): released
					// all the same, synchronously, rather than left to the finalizer.
					asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
					break;
				default:
					break;
			}
		}

		internal async ValueTask DisposeAsync()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			await _lifetime.CancelAsync().ConfigureAwait(false);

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
		}

		/// <summary>
		/// The first enumeration of a source without a pagination factory. A pagination request counts through
		/// it: it reads the remaining items ahead, and the enumeration then takes them from its look-ahead in
		/// order, so the source is read once.
		/// </summary>
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Usage",
			"CA2213:Disposable fields should be disposed",
			Justification = "The gate is never disposed, for the same reason as the shared state's locks.")]
		private sealed class TrackedEnumerator(SharedState owner, IAsyncEnumerator<T> inner) : IAsyncEnumerator<T>
		{
			private readonly SemaphoreSlim _gate = new(1, 1);
			private readonly Queue<T> _lookAhead = new();
			private int _yielded;
			private bool _exhausted;
			private bool _disposed;

			public T Current { get; private set; } = default!;

			public async ValueTask<bool> MoveNextAsync()
			{
				await _gate.WaitAsync().ConfigureAwait(false);
				try
				{
					ObjectDisposedException.ThrowIf(_disposed, this);

					if (_lookAhead.TryDequeue(out T? next))
					{
						Current = next;
						_yielded++;
						return true;
					}

					if (_exhausted)
					{
						return false;
					}

					if (!await inner.MoveNextAsync().ConfigureAwait(false))
					{
						_exhausted = true;
						owner.OnTrackedCompleted(_yielded);
						return false;
					}

					Current = inner.Current;
					_yielded++;
					return true;
				}
				finally
				{
					_ = _gate.Release();
				}
			}

			internal async ValueTask<int> CountAllAsync(CancellationToken cancellationToken)
			{
				await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
				try
				{
					ObjectDisposedException.ThrowIf(_disposed, this);

					while (!_exhausted)
					{
						if (await inner.MoveNextAsync().ConfigureAwait(false))
						{
							_lookAhead.Enqueue(inner.Current);
						}
						else
						{
							_exhausted = true;
						}
					}

					int total = _yielded + _lookAhead.Count;
					owner.OnTrackedCompleted(total);
					return total;
				}
				finally
				{
					_ = _gate.Release();
				}
			}

			public async ValueTask DisposeAsync()
			{
				await _gate.WaitAsync().ConfigureAwait(false);
				try
				{
					if (_disposed)
					{
						return;
					}

					_disposed = true;
					_lookAhead.Clear();

					if (!_exhausted)
					{
						owner.OnTrackedAbandoned(this);
					}

					await inner.DisposeAsync().ConfigureAwait(false);
				}
				finally
				{
					_ = _gate.Release();
				}
			}
		}
	}
}

/// <summary>
/// Provides an asynchronously paged enumerable that uses a factory function to lazily initialize the underlying
/// enumerable sequence.
/// </summary>
/// <remarks>
/// <para>The factory function is invoked once when enumeration begins or when pagination information is first
/// requested. Initialization is thread-safe and the result is cached for subsequent operations; a failed or
/// cancelled initialization is retried by the next caller.</para>
/// <para>The views returned by <see cref="WithStrategy"/> share the initialization: the factory runs once for
/// all of them, and disposing any of them disposes the sequence it created.</para>
/// </remarks>
/// <typeparam name="T">The type of elements in the enumerable sequence.</typeparam>
public sealed class AsyncPagedFactoryEnumerable<T> : IAsyncPagedEnumerable<T>, IDisposable
{
	private readonly FactoryState _state;
	private readonly PaginationStrategy _strategy;
	private readonly bool _overridesStrategy;

	internal AsyncPagedFactoryEnumerable(
		Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory,
		PaginationStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(factory);
		_state = new FactoryState(factory);
		_strategy = strategy;
	}

	private AsyncPagedFactoryEnumerable(FactoryState state, PaginationStrategy strategy)
	{
		_state = state;
		_strategy = strategy;
		_overridesStrategy = true;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		new Enumerator(this, cancellationToken);

	/// <inheritdoc/>
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		IAsyncPagedEnumerable<T>? inner = await _state.GetInnerAsync(this, cancellationToken).ConfigureAwait(false);

		return inner is null
			? Pagination.Empty
			: await inner.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks>The view shares this instance's initialization: the factory is not run again.</remarks>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		_strategy == strategy ? this : new AsyncPagedFactoryEnumerable<T>(_state, strategy);

	/// <inheritdoc/>
	/// <remarks>The created sequence is only <see cref="IAsyncDisposable"/>; it is disposed synchronously.</remarks>
	public void Dispose() => _state.Dispose();

	/// <inheritdoc/>
	public ValueTask DisposeAsync() => _state.DisposeAsync();

	/// <summary>
	/// The sequence to enumerate: the created one, with this view's strategy when the view was obtained through
	/// <see cref="WithStrategy"/>.
	/// </summary>
	private IAsyncPagedEnumerable<T>? Apply(IAsyncPagedEnumerable<T>? inner) =>
		inner is not null && _overridesStrategy ? inner.WithStrategy(_strategy) : inner;

	/// <summary>
	/// The factory and the sequence it created, shared by an instance and its strategy views.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Usage",
		"CA2213:Disposable fields should be disposed",
		Justification = "Disposing the lock under a waiter leaves it hanging and makes the holder's release throw; it holds no unmanaged resource. The lifetime source is cancelled and has nothing else to release.")]
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Design",
		"CA1001:Types that own disposable fields should be disposable",
		Justification = "Disposed through Dispose/DisposeAsync, called by the owning sequence; the lock is deliberately never disposed.")]
	private sealed class FactoryState(Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory)
	{
		private readonly SemaphoreSlim _initializationLock = new(1, 1);
		private readonly CancellationTokenSource _lifetime = new();
		private IAsyncPagedEnumerable<T>? _inner;
		private volatile bool _initialized;
		private int _disposed;

		internal async ValueTask<IAsyncPagedEnumerable<T>?> GetInnerAsync(object owner, CancellationToken cancellationToken)
		{
			ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, owner);

			if (_initialized)
			{
				return _inner;
			}

			using CancellationTokenSource linked =
				CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);

			await _initializationLock.WaitAsync(linked.Token).ConfigureAwait(false);
			try
			{
				ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, owner);

				if (!_initialized)
				{
					_inner = await factory(linked.Token).ConfigureAwait(false);
					_initialized = true;
				}
			}
			finally
			{
				_ = _initializationLock.Release();
			}

			// A sequence created while this instance was being disposed is released here, since the disposal
			// could not see it.
			if (Volatile.Read(ref _disposed) != 0)
			{
				await ReleaseInnerAsync().ConfigureAwait(false);
				ObjectDisposedException.ThrowIf(true, owner);
			}

			return _inner;
		}

		internal void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			_lifetime.Cancel();

			// The inner sequence is what actually owns the expensive resource - typically an HTTP response
			// or a PipeReader over its body. It is an IAsyncDisposable; a synchronous disposal releases it too.
			if (Interlocked.Exchange(ref _inner, null) is { } inner)
			{
				if (inner is IDisposable disposable)
				{
					disposable.Dispose();
				}
				else
				{
					inner.DisposeAsync().AsTask().GetAwaiter().GetResult();
				}
			}
		}

		internal async ValueTask DisposeAsync()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			await _lifetime.CancelAsync().ConfigureAwait(false);
			await ReleaseInnerAsync().ConfigureAwait(false);
		}

		private async ValueTask ReleaseInnerAsync()
		{
			if (Interlocked.Exchange(ref _inner, null) is { } inner)
			{
				await inner.DisposeAsync().ConfigureAwait(false);
			}
		}
	}

	private sealed class Enumerator(AsyncPagedFactoryEnumerable<T> parent, CancellationToken token) : IAsyncPagedEnumerator<T>
	{
		private IAsyncPagedEnumerator<T>? _inner;
		private readonly Pagination _fallbackPagination = Pagination.Empty;
		private bool _exhausted;

		public T Current => _inner is not null ? _inner.Current : default!;

		public ref readonly Pagination Pagination => ref (_inner is not null ? ref _inner.Pagination : ref _fallbackPagination);

		public PaginationStrategy Strategy => _inner?.Strategy ?? parent._strategy;

		public async ValueTask<bool> MoveNextAsync()
		{
			token.ThrowIfCancellationRequested();

			if (_inner is null)
			{
				if (_exhausted)
				{
					return false;
				}

				IAsyncPagedEnumerable<T>? sequence = parent.Apply(
					await parent._state.GetInnerAsync(parent, token).ConfigureAwait(false));

				if (sequence is null)
				{
					_exhausted = true;
					return false;
				}

				_inner = sequence.GetAsyncEnumerator(token);
			}

			return await _inner.MoveNextAsync().ConfigureAwait(false);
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
