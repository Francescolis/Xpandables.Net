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
namespace System.Handlers;

/// <summary>
/// A paged sequence whose source is composed on first use: the first enumeration step or pagination request runs
/// the paged request's pre-behaviors, then builds the pipeline. The paged API returns synchronously, so the
/// asynchronous pre-behaviors cannot run at the call.
/// </summary>
/// <remarks>
/// The source is composed once and shared by every <see cref="WithStrategy"/> view; each view applies its strategy
/// to the composed source. Disposing any view disposes the composed source, once.
/// </remarks>
/// <typeparam name="T">The element type.</typeparam>
internal sealed class DeferredPagedEnumerable<T> : IAsyncPagedEnumerable<T>
{
	private readonly Shared _shared;
	private readonly PaginationStrategy? _strategy;
	private IAsyncPagedEnumerable<T>? _view;

	/// <summary>Creates a sequence that composes its source with <paramref name="compose"/> on first use.</summary>
	/// <param name="compose">Runs the pre-behaviors and builds the pipeline's sequence.</param>
	internal DeferredPagedEnumerable(Func<Task<IAsyncPagedEnumerable<T>>> compose)
		: this(new Shared(compose), null)
	{
	}

	private DeferredPagedEnumerable(Shared shared, PaginationStrategy? strategy)
	{
		_shared = shared;
		_strategy = strategy;
	}

	/// <inheritdoc />
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		new Enumerator(this, cancellationToken);

	/// <inheritdoc />
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		IAsyncPagedEnumerable<T> source = await SourceAsync(cancellationToken).ConfigureAwait(false);
		return await source.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		_strategy == strategy ? this : new DeferredPagedEnumerable<T>(_shared, strategy);

	/// <inheritdoc />
	public ValueTask DisposeAsync() => _shared.DisposeAsync();

	private async Task<IAsyncPagedEnumerable<T>> SourceAsync(CancellationToken cancellationToken)
	{
		if (_view is { } view)
		{
			return view;
		}

		IAsyncPagedEnumerable<T> source = await _shared.SourceAsync(cancellationToken).ConfigureAwait(false);

		// A benign race: two callers may both build the view; views of one source share its state.
		return _view = _strategy is { } strategy ? source.WithStrategy(strategy) : source;
	}

	private sealed class Shared(Func<Task<IAsyncPagedEnumerable<T>>> compose)
	{
		private readonly Lazy<Task<IAsyncPagedEnumerable<T>>> _source = new(compose);
		private int _disposed;

		public Task<IAsyncPagedEnumerable<T>> SourceAsync(CancellationToken cancellationToken)
		{
			ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, typeof(DeferredPagedEnumerable<T>));
			return _source.Value.WaitAsync(cancellationToken);
		}

		public async ValueTask DisposeAsync()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0 || !_source.IsValueCreated)
			{
				return;
			}

			Task<IAsyncPagedEnumerable<T>> source = _source.Value;

			// A composition that failed produced nothing to dispose; its failure belongs to the caller that awaited it.
			await ((Task)source).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

			if (source.IsCompletedSuccessfully)
			{
				await (await source.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
			}
		}
	}

	private sealed class Enumerator(DeferredPagedEnumerable<T> parent, CancellationToken cancellationToken)
		: IAsyncPagedEnumerator<T>
	{
		private readonly Pagination _empty = Pagination.Empty;
		private IAsyncPagedEnumerator<T>? _inner;

		public T Current => _inner is null ? default! : _inner.Current;

		public ref readonly Pagination Pagination => ref (_inner is null ? ref _empty : ref _inner.Pagination);

		public PaginationStrategy Strategy => _inner?.Strategy ?? parent._strategy ?? PaginationStrategy.None;

		public async ValueTask<bool> MoveNextAsync()
		{
			if (_inner is null)
			{
				IAsyncPagedEnumerable<T> source = await parent.SourceAsync(cancellationToken).ConfigureAwait(false);
				_inner = source.GetAsyncEnumerator(cancellationToken);
			}

			return await _inner.MoveNextAsync().ConfigureAwait(false);
		}

		public ValueTask DisposeAsync() => _inner?.DisposeAsync() ?? ValueTask.CompletedTask;
	}
}
