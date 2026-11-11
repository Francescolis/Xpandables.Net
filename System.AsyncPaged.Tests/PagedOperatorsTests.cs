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
using System.Collections.Concurrent;
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Covers <c>System.Linq.PagedOperators.Wrap</c>, the helper every reshaping paged sequence is built with: it reports the source's page size and current page without total or token, owns (disposes) the source but not the operator's result, and returns the source itself when the operator did (<c>Skip(0)</c>).
/// </summary>
/// <remarks>
/// The helper is internal and the library is strong-name signed, so it is reached through reflection.
/// </remarks>
public sealed class PagedOperatorsTests
{
	private static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TResult> result)
	{
		MethodInfo wrap = typeof(AsyncPagedEnumerable).Assembly
			.GetType("System.Linq.PagedOperators", throwOnError: true)!
			.GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static)!
			.MakeGenericMethod(typeof(TSource), typeof(TResult));

		return (IAsyncPagedEnumerable<TResult>)wrap.Invoke(null, [source, result])!;
	}

	[Fact] // deferred minor AP13 (owner): the operator's iterator is not the wrapper's to dispose (disposing a running BCL iterator throws)
	public async Task Wrap_Disposal_DoesNotDisposeTheOperatorResult()
	{
		var source = new TrackingPagedSource<int>([1, 2, 3]);
		var result = new DisposalProbe<int>();
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, result);

		await wrapped.DisposeAsync();

		Assert.Equal(0, result.DisposeCount);
		Assert.Equal(1, source.DisposeCount);
	}

	[Fact] // final review: disposing the wrapper disposed the operator's BCL iterator, which is the running enumerator
	public async Task Wrap_DisposedDuringAnEnumeration_ReleasesTheSourceAndLeavesTheRunningIterator()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new TrackingPagedSource<int>([1, 2]) { Gate = gate.Task };
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x * 10));
		IAsyncPagedEnumerator<int> enumerator = wrapped.GetAsyncEnumerator();
		ValueTask<bool> moving = enumerator.MoveNextAsync();
		Assert.False(moving.IsCompleted);

		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
		gate.SetResult();
		Assert.True(await moving);
		Assert.Equal(10, enumerator.Current);
		await enumerator.DisposeAsync();
	}

	[Fact] // deferred minor AP8: the message named ThenBy on the ThenByDescending path
	public void ThenByDescending_AsyncKeyOnAnUnorderedImplementation_NamesThenByDescending()
	{
		IOrderedAsyncPagedEnumerable<int> source = new NotOrdered(new TrackingPagedSource<int>([1]));

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() =>
			source.ThenByDescending((x, _) => ValueTask.FromResult(x)));

		Assert.Contains("ThenByDescending", exception.Message, StringComparison.Ordinal);
	}

	/// <summary>An ordered paged sequence that is not an IOrderedAsyncEnumerable.</summary>
	private sealed class NotOrdered(IAsyncPagedEnumerable<int> inner) : IOrderedAsyncPagedEnumerable<int>
	{
		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) => inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) => inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => inner.WithStrategy(strategy);

		public ValueTask DisposeAsync() => inner.DisposeAsync();

		public IOrderedAsyncPagedEnumerable<int> CreateOrderedEnumerable<TKey>(Func<int, TKey> keySelector, IComparer<TKey>? comparer, bool descending) =>
			throw new NotSupportedException();
	}

	[Fact]
	public async Task Wrap_Disposal_DisposesTheSource()
	{
		var source = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x > 1));

		Assert.Equal([2, 3], await wrapped.ToListAsync());
		Assert.Equal(0, source.DisposeCount);

		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public async Task Wrap_DisposedTwice_DisposesTheSourceOnce()
	{
		var source = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

		await wrapped.DisposeAsync();
		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public async Task Wrap_Chained_DisposesDownToTheRoot()
	{
		var root = new TrackingPagedSource<int>([1, 2]);
		IAsyncPagedEnumerable<int> first = Wrap(root, AsyncEnumerable.Where(root, x => x > 0));
		IAsyncPagedEnumerable<string> second = Wrap(first, AsyncEnumerable.Select(first, x => x.ToString()));

		await second.DisposeAsync();

		Assert.Equal(1, root.DisposeCount);
	}

	[Fact]
	public async Task Wrap_DoesNotOwnTheOtherSequenceArguments()
	{
		var source = new TrackingPagedSource<int>([1, 2]);
		var second = new TrackingPagedSource<string>(["a", "b"]);
		IAsyncPagedEnumerable<(int First, string Second)> wrapped = Wrap(source, AsyncEnumerable.Zip(source, second));

		Assert.Equal([(1, "a"), (2, "b")], await wrapped.ToListAsync());
		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
		Assert.Equal(0, second.DisposeCount);
	}

	[Fact]
	public void Wrap_SyncDispose_ReleasesADualInterfaceSourceThroughDisposeAsync()
	{
		// IAsyncDisposable is preferred, as on the asynchronous path: an owning paged sequence hands back its
		// shared disposal, which the synchronous release chains on.
		var source = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

		((IDisposable)wrapped).Dispose();

		Assert.Equal(1, source.DisposeCount);
		Assert.Equal(0, source.SyncDisposeCount);
	}

	[Fact]
	public void Wrap_SyncDispose_StartsTheDisposalOfAnAsyncOnlySource()
	{
		// Every IAsyncPagedEnumerable is IAsyncDisposable, not necessarily IDisposable: a synchronous Dispose of
		// the derived sequence must still release it, by starting its DisposeAsync.
		var tracking = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(tracking);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

		((IDisposable)wrapped).Dispose();
		((IDisposable)wrapped).Dispose();

		Assert.Equal(1, tracking.DisposeCount);
		Assert.Equal(0, tracking.SyncDisposeCount);
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalStillRunning_CompletesJoinersAfterIt()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var tracking = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(tracking) { OnDispose = async () => await gate.Task };
		var result = new DisposalProbe<int>();
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, result);

		((IDisposable)wrapped).Dispose();
		Task joiner = wrapped.DisposeAsync().AsTask();

		Assert.Equal(0, tracking.DisposeCount);
		Assert.False(joiner.IsCompleted);

		gate.SetResult();
		await joiner.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(1, tracking.DisposeCount);
		Assert.Equal(0, result.DisposeCount);
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalThrowsSynchronously_RecordsAndRethrowsTheFailure()
	{
		var failure = new InvalidOperationException("source release boom");
		IAsyncPagedEnumerable<int>? wrapped = null;
		Task? joiner = null;
		IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(new TrackingPagedSource<int>([1]))
		{
			OnDispose = () =>
			{
				// A joiner that arrives while the release is still running awaits the shared disposal.
				joiner = wrapped!.DisposeAsync().AsTask();
				throw failure;
			},
		};
		wrapped = Wrap(source, new DisposalProbe<int>());

		Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => ((IDisposable)wrapped).Dispose()));
		Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => joiner!));
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalFaultsLater_AJoinerObservesIt()
	{
		var failure = new InvalidOperationException("late release boom");
		List<UnobservedTaskExceptionEventArgs> unobserved = [];
		EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
		{
			if (e.Exception.InnerExceptions.Contains(failure))
			{
				unobserved.Add(e);
				e.SetObserved();
			}
		};

		TaskScheduler.UnobservedTaskException += handler;
		try
		{
			var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(new TrackingPagedSource<int>([1]))
			{
				OnDispose = async () =>
				{
					await gate.Task;
					throw failure;
				},
			};
			IAsyncPagedEnumerable<int> wrapped = Wrap(source, new DisposalProbe<int>());

			((IDisposable)wrapped).Dispose();
			Task joiner = wrapped.DisposeAsync().AsTask();
			gate.SetResult();

			Assert.Same(
				failure,
				await Assert.ThrowsAsync<InvalidOperationException>(() => joiner.WaitAsync(TimeSpan.FromSeconds(5))));

			for (int i = 0; i < 3; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}
		}
		finally
		{
			TaskScheduler.UnobservedTaskException -= handler;
		}

		// Best-effort, as in AsyncPagedDisposalTests: finalizers are not guaranteed to have run.
		Assert.Empty(unobserved);
	}

	[Fact]
	public async Task Wrap_SyncDispose_ChainOverAnAsyncOnlyRoot_DisposesEachSourceOnce()
	{
		var tracking = new TrackingPagedSource<int>([1, 2]);
		IAsyncPagedEnumerable<int> root = new AsyncOnlyPagedSource<int>(tracking);
		IAsyncPagedEnumerable<int> first = Wrap(root, AsyncEnumerable.Where(root, x => x > 0));
		IAsyncPagedEnumerable<string> second = Wrap(first, AsyncEnumerable.Select(first, x => x.ToString()));

		((IDisposable)second).Dispose();
		((IDisposable)second).Dispose();

		Assert.Equal(1, tracking.DisposeCount);
		Assert.Equal(0, tracking.SyncDisposeCount);
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => first.GetPaginationAsync());
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalCancelsSynchronously_RethrowsAndRecordsTheCancellation()
	{
		var cancellation = new OperationCanceledException("release cancelled");
		IAsyncPagedEnumerable<int>? wrapped = null;
		Task? joiner = null;
		IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(new TrackingPagedSource<int>([1]))
		{
			OnDispose = () =>
			{
				joiner = wrapped!.DisposeAsync().AsTask();
				throw cancellation;
			},
		};
		wrapped = Wrap(source, new DisposalProbe<int>());

		Assert.Same(cancellation, Assert.Throws<OperationCanceledException>(() => ((IDisposable)wrapped).Dispose()));
		Assert.Same(cancellation, await Assert.ThrowsAsync<OperationCanceledException>(() => joiner!));
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalCancelsLater_AJoinerObservesTheCancellation()
	{
		var cancellation = new OperationCanceledException("late release cancelled");
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(new TrackingPagedSource<int>([1]))
		{
			OnDispose = async () =>
			{
				await gate.Task;
				throw cancellation;
			},
		};
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, new DisposalProbe<int>());

		((IDisposable)wrapped).Dispose();
		Task joiner = wrapped.DisposeAsync().AsTask();
		gate.SetResult();

		Assert.Same(
			cancellation,
			await Assert.ThrowsAsync<OperationCanceledException>(() => joiner.WaitAsync(TimeSpan.FromSeconds(5))));
	}

	[Fact]
	public async Task Wrap_SyncDispose_ChainOverAGatedAsyncOnlyRoot_AJoinerWaitsForTheRoot()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var tracking = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> root = new AsyncOnlyPagedSource<int>(tracking) { OnDispose = async () => await gate.Task };
		var firstResult = new DisposalProbe<int>();
		IAsyncPagedEnumerable<int> first = Wrap(root, firstResult);
		var secondResult = new DisposalProbe<int>();
		IAsyncPagedEnumerable<int> second = Wrap(first, secondResult);

		((IDisposable)second).Dispose();
		Task joiner = second.DisposeAsync().AsTask();

		Assert.False(joiner.IsCompleted);
		Assert.Equal(0, tracking.DisposeCount);

		gate.SetResult();
		await joiner.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(0, secondResult.DisposeCount);
		Assert.Equal(0, firstResult.DisposeCount);
		Assert.Equal(1, tracking.DisposeCount);
		Assert.Equal(0, tracking.SyncDisposeCount);
	}

	[Fact]
	public async Task Wrap_WithStrategyView_StillDisposesTheSource()
	{
		var source = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> view = Wrap(source, AsyncEnumerable.Select(source, x => x))
			.WithStrategy(PaginationStrategy.ItemAware);

		await view.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public void Wrap_ResultIsTheSource_ReturnsTheSourceItself()
	{
		IAsyncPagedEnumerable<int> source = new TrackingPagedSource<int>([1, 2])
			.WithStrategy(PaginationStrategy.ItemAware);

		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Skip(source, 0));

		Assert.Same(source, wrapped);
	}

	[Fact]
	public async Task Wrap_DropsTheTotalAndTheToken()
	{
		var source = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x == 2));

		Pagination pagination = await wrapped.GetPaginationAsync();

		Assert.Equal(Pagination.Create(0, 0), pagination);
	}

	[Fact]
	public async Task Wrap_UsesTheManualStrategy()
	{
		IAsyncPagedEnumerable<int> source = new TrackingPagedSource<int>([1])
			.WithStrategy(PaginationStrategy.ItemAware);

		await using IAsyncPagedEnumerator<int> enumerator =
			Wrap(source, AsyncEnumerable.Where(source, x => x > 0)).GetAsyncEnumerator();

		Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
	}

	// Implements only what the interface requires: asynchronous disposal, no IDisposable.
	private sealed class AsyncOnlyPagedSource<T>(IAsyncPagedEnumerable<T> inner) : IAsyncPagedEnumerable<T>
	{
		// Runs before the inner disposal, so a test can hold the disposal open or fail it.
		public Func<ValueTask>? OnDispose { get; init; }

		public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
			new AsyncOnlyPagedSource<T>(inner.WithStrategy(strategy));

		// Not async: an OnDispose that throws synchronously throws from DisposeAsync itself, as a non-async
		// disposal does.
		public ValueTask DisposeAsync()
		{
			ValueTask before = OnDispose?.Invoke() ?? default;
			return before.IsCompletedSuccessfully ? inner.DisposeAsync() : ThenAsync(before);
		}

		private async ValueTask ThenAsync(ValueTask before)
		{
			await before;
			await inner.DisposeAsync();
		}
	}

	[Fact]
	public void OwnerAttribute_ExistsButIsNeverEmittedOnTheOwningClasses()
	{
		Type? attribute = typeof(AsyncPagedEnumerable).Assembly.GetType("System.Linq.OwnsPagedOperatorsAttribute");
		Type[] owners =
		[
			typeof(AggregationExtensions), typeof(GroupingExtensions), typeof(JoinExtensions), typeof(OuterJoinExtensions),
			typeof(OrderingExtensions), typeof(PaginationExtensions), typeof(ProjectionExtensions), typeof(SetByExtensions),
			typeof(SetExtensions), typeof(TransformationExtensions),
		];

		Assert.NotNull(attribute);
		Assert.All(owners, owner => Assert.DoesNotContain(owner.GetCustomAttributesData(), a => a.AttributeType == attribute));
	}

	// An IAsyncDisposable-only result sequence that counts its disposals.
	private sealed class DisposalProbe<T> : IAsyncEnumerable<T>, IAsyncDisposable
	{
		public int DisposeCount { get; private set; }

		public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			AsyncEnumerable.Empty<T>().GetAsyncEnumerator(cancellationToken);

		public ValueTask DisposeAsync()
		{
			DisposeCount++;
			return default;
		}
	}
}
