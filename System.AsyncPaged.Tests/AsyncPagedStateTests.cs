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
namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the shared pagination state of <see cref="AsyncPagedEnumerable{T}"/>: computed once, shared by the views
/// of <see cref="IAsyncPagedEnumerable{T}.WithStrategy"/>, and released only after the computation has ended.
/// </summary>
/// <remarks>
/// Every test is ordered by <see cref="TaskCompletionSource"/> gates, never by delays.
/// </remarks>
public sealed class AsyncPagedStateTests
{
	[Fact]
	public async Task GetPagination_ConcurrentCallers_EnumerateTheSourceOnce()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new GatedSource([1, 2, 3], gate.Task);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

		// Every caller is released at once, after all of them have started, so their calls overlap. The barrier is
		// awaited, never blocked on: blocking 32 pool threads starved the tests running in parallel.
		TaskCompletionSource allStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
		int arrived = 0;
		Task<Pagination>[] callers = [.. Enumerable.Range(0, 32).Select(_ => Task.Run(async () =>
		{
			if (Interlocked.Increment(ref arrived) == 32)
			{
				allStarted.SetResult();
			}

			await allStarted.Task;
			return await sut.GetPaginationAsync();
		}))];
		await allStarted.Task;
		await source.Started;
		gate.SetResult();

		Pagination[] results = await Task.WhenAll(callers);

		Assert.All(results, result => Assert.Equal(3, result.TotalCount));
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task GetPagination_ThenEnumerate_EnumeratesTheSourceOnce()
	{
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

		Pagination pagination = await sut.GetPaginationAsync();
		List<int> items = await ReadAllAsync(sut);

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task Enumerate_WhilePaginationIsPending_EnumeratesTheSourceOnce()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new GatedSource([1, 2, 3], gate.Task);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await source.Started;

		// The materialization holds the source's first MoveNextAsync: the enumeration starts while it is pending.
		Task<List<int>> items = ReadAllAsync(sut);
		gate.SetResult();

		Assert.Equal([1, 2, 3], await items);
		Assert.Equal(3, (await pagination).TotalCount);
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task WithStrategy_View_SharesTheMaterializedItems()
	{
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> view = AsyncPagedEnumerable.Create(source).WithStrategy(PaginationStrategy.ItemAware);

		Pagination pagination = await view.GetPaginationAsync();
		List<int> items = await ReadAllAsync(view);

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task WithStrategy_DisposingTheViewAndTheOriginal_DisposesTheSourceOnce()
	{
		var source = new GatedSource([1]);
		IAsyncPagedEnumerable<int> original = AsyncPagedEnumerable.Create(source);
		IAsyncPagedEnumerable<int> view = original.WithStrategy(PaginationStrategy.PageAware);

		await view.DisposeAsync();
		await original.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => original.GetPaginationAsync());
	}

	[Fact]
	public async Task GetPagination_AfterAFaultedAttempt_Recomputes()
	{
		int calls = 0;
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			AsyncEnumerable.Range(0, 3),
			_ =>
			{
				if (++calls == 1)
				{
					throw new InvalidOperationException("first attempt");
				}

				return ValueTask.FromResult(Pagination.FromTotalCount(3));
			});

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetPaginationAsync());
		Pagination second = await sut.GetPaginationAsync();

		Assert.Equal(3, second.TotalCount);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task DisposeAsync_CancelsThenWaitsForTheInFlightComputation()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CancellationToken factoryToken = default;
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			source,
			async token =>
			{
				factoryToken = token;
				started.SetResult();

				// Ignores the token on purpose: the computation outlives the cancellation request.
				await gate.Task;
				return Pagination.FromTotalCount(3);
			});

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await started.Task;

		ValueTask disposal = sut.DisposeAsync();

		Assert.True(factoryToken.IsCancellationRequested);
		Assert.False(disposal.IsCompleted);
		Assert.Equal(0, source.DisposeCount);

		gate.SetResult();
		await disposal;

		Assert.Equal(1, source.DisposeCount);
		Assert.Null(await Record.ExceptionAsync(() => pagination));
	}

	[Fact] // deferred minor AP1(b): a computation that honours the cancellation DisposeAsync requests
	public async Task DisposeAsync_ComputationHonouringCancellation_EndsAndReleasesTheSource()
	{
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			source,
			async token =>
			{
				started.SetResult();
				await Task.Delay(Timeout.Infinite, token);
				return Pagination.FromTotalCount(3);
			});

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await started.Task;

		await sut.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(1, source.DisposeCount);
		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pagination);
	}

	[Fact] // deferred minor AP1(c): a view joining a pending release sees that release fail
	public async Task DisposeAsync_JoinedWhilePending_ObservesTheReleaseFailure()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new FailingDisposeSource(gate.Task);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source, static _ => ValueTask.FromResult(Pagination.FromTotalCount(0)));
		IAsyncPagedEnumerable<int> view = sut.WithStrategy(PaginationStrategy.PerItem);

		Task first = sut.DisposeAsync().AsTask();
		Task joined = view.DisposeAsync().AsTask();
		Assert.False(first.IsCompleted);
		Assert.False(joined.IsCompleted);

		gate.SetResult();

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => first);
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => joined);
	}

	[Fact] // deferred minor AP14 (owner: the total only): a sequence without a pagination factory has no pages
	public async Task GetPagination_WithoutAFactory_ReportsTheTotalOnly()
	{
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(AsyncEnumerable.Range(0, 3));

		Pagination pagination = await sut.GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal(0, pagination.PageSize);
		Assert.Equal(0, pagination.CurrentPage);
	}

	[Fact]
	public async Task GetPagination_WithACancelledTokenBeforeComputing_ThrowsAndDoesNotStartTheComputation()
	{
		int calls = 0;
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			AsyncEnumerable.Range(0, 3),
			_ =>
			{
				calls++;
				return ValueTask.FromResult(Pagination.FromTotalCount(3));
			});

		using CancellationTokenSource cts = new();
		cts.Cancel();

		_ = await Assert.ThrowsAsync<OperationCanceledException>(() => sut.GetPaginationAsync(cts.Token));

		Assert.Equal(0, calls);
	}

	[Fact]
	public async Task GetPagination_WithACancelledTokenAfterComputing_ReturnsTheCachedPagination()
	{
		int calls = 0;
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			AsyncEnumerable.Range(0, 3),
			_ =>
			{
				calls++;
				return ValueTask.FromResult(Pagination.FromTotalCount(3));
			});

		Pagination first = await sut.GetPaginationAsync();

		using CancellationTokenSource cts = new();
		cts.Cancel();

		// A cached pagination is returned regardless of the token, matching the pre-rewrite fast path: only a
		// caller that would actually start or wait for the computation is denied by a pre-cancelled token.
		Pagination second = await sut.GetPaginationAsync(cts.Token);

		Assert.Equal(first, second);
		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task DisposeAsync_SourceDisposalThrows_StillReleasesTheLifetime()
	{
		var source = new ThrowingDisposeSource();
		CancellationToken capturedToken = default;
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			source,
			token =>
			{
				capturedToken = token;
				return ValueTask.FromResult(Pagination.FromTotalCount(0));
			});

		// Computes first so Dispose takes the "nothing in flight, release now" path straight into the
		// source's throwing DisposeAsync, exercising the try/finally around it.
		_ = await sut.GetPaginationAsync();

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.DisposeAsync().AsTask());

		// The lifetime CancellationTokenSource backing capturedToken was disposed in the finally, despite the
		// source's DisposeAsync throwing: accessing WaitHandle on a token whose source is disposed throws.
		// (On the pre-fix code, the throw from the source's DisposeAsync exited the method before this line
		// was ever reached, so the token's source was never disposed and this assertion failed.)
		_ = Assert.Throws<ObjectDisposedException>(() => capturedToken.WaitHandle);
	}

	[Fact]
	public async Task Dispose_SourceDisposalThrows_StillReleasesTheLifetime()
	{
		var source = new ThrowingDisposeSource();
		CancellationToken capturedToken = default;
		var sut = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(
			source,
			token =>
			{
				capturedToken = token;
				return ValueTask.FromResult(Pagination.FromTotalCount(0));
			});

		_ = await sut.GetPaginationAsync();

		_ = Assert.Throws<InvalidOperationException>(sut.Dispose);

		// Same guarantee as the async path, pinned through the synchronous Release() path.
		_ = Assert.Throws<ObjectDisposedException>(() => capturedToken.WaitHandle);
	}

	[Fact]
	public async Task Dispose_ReleasesTheSourceAfterTheInFlightComputation()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CancellationToken factoryToken = default;
		var source = new GatedSource([1, 2, 3]);
		var sut = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(
			source,
			async token =>
			{
				factoryToken = token;
				started.SetResult();
				await gate.Task;
				return Pagination.FromTotalCount(3);
			});

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await started.Task;

		sut.Dispose();

		Assert.True(factoryToken.IsCancellationRequested);
		Assert.Equal(0, source.DisposeCount);

		gate.SetResult();
		await source.Disposed.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(1, source.DisposeCount);
		Assert.Null(await Record.ExceptionAsync(() => pagination));
	}

	private static async Task<List<int>> ReadAllAsync(IAsyncPagedEnumerable<int> source)
	{
		List<int> items = [];
		await foreach (int item in source)
		{
			items.Add(item);
		}

		return items;
	}

	/// <summary>
	/// Counts its enumerations and disposals; when given a gate, every enumeration waits on it (ignoring the
	/// token) before yielding its first item.
	/// </summary>
	/// <summary>A source whose disposal waits for <paramref name="gate"/>, then fails.</summary>
	private sealed class FailingDisposeSource(Task gate) : IAsyncEnumerable<int>, IAsyncDisposable
	{
		public async IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			await Task.Yield();
			yield break;
		}

		public async ValueTask DisposeAsync()
		{
			await gate;
			throw new InvalidOperationException("release failed");
		}
	}

	private sealed class GatedSource(int[] items, Task? gate = null) : IAsyncEnumerable<int>, IAsyncDisposable, IDisposable
	{
		private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _enumerations;
		private int _disposeCount;

		public int Enumerations => Volatile.Read(ref _enumerations);

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public Task Started => _started.Task;

		public Task Disposed => _disposed.Task;

		public async IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _enumerations);
			_started.TrySetResult();

			if (gate is not null)
			{
				await gate;
			}

			foreach (int item in items)
			{
				yield return item;
			}
		}

		public ValueTask DisposeAsync()
		{
			Dispose();
			return default;
		}

		public void Dispose()
		{
			_ = Interlocked.Increment(ref _disposeCount);
			_disposed.TrySetResult();
		}
	}

	/// <summary>
	/// A source whose own disposal always throws, used to pin that releasing it does not skip the rest of
	/// <c>Core</c>'s cleanup (owner, lifetime <see cref="CancellationTokenSource"/>).
	/// </summary>
	private sealed class ThrowingDisposeSource : IAsyncEnumerable<int>, IAsyncDisposable, IDisposable
	{
		public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			AsyncEnumerable.Empty<int>().GetAsyncEnumerator(cancellationToken);

		public ValueTask DisposeAsync() => throw new InvalidOperationException("DisposeAsync failed.");

		public void Dispose() => throw new InvalidOperationException("Dispose failed.");
	}
}
