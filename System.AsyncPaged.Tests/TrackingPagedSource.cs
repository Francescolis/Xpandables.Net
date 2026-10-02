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

namespace System.AsyncPaged.Tests;

/// <summary>
/// A paged test source over an array that counts its asynchronous and synchronous disposals.
/// <see cref="WithStrategy"/> returns a view sharing the counters, like the library's own views.
/// </summary>
internal sealed class TrackingPagedSource<T>(T[] items) : IAsyncPagedEnumerable<T>, IDisposable
{
	private readonly PaginationStrategy _strategy = PaginationStrategy.Manual;
	private readonly TrackingPagedSource<T>? _root;

	private TrackingPagedSource(TrackingPagedSource<T> root, PaginationStrategy strategy)
		: this(root.Items)
	{
		_root = root;
		_strategy = strategy;
	}

	private T[] Items { get; } = items;

	public int DisposeCount { get; private set; }

	public int SyncDisposeCount { get; private set; }

	// When set, every enumeration waits on it before its first item.
	public Task? Gate { get; init; }

	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerator.Create(
			Enumerate(cancellationToken).GetAsyncEnumerator(cancellationToken),
			Pagination.FromTotalCount(Items.Length),
			_strategy,
			cancellationToken);

	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		Task.FromResult(Pagination.FromTotalCount(Items.Length));

	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		new TrackingPagedSource<T>(_root ?? this, strategy);

	public ValueTask DisposeAsync()
	{
		(_root ?? this).DisposeCount++;
		return default;
	}

	public void Dispose() => (_root ?? this).SyncDisposeCount++;

	private async IAsyncEnumerable<T> Enumerate([EnumeratorCancellation] CancellationToken cancellationToken)
	{
		if (Gate is not null)
		{
			await Gate;
		}

		foreach (T item in Items)
		{
			await Task.Yield();
			cancellationToken.ThrowIfCancellationRequested();
			yield return item;
		}
	}
}
