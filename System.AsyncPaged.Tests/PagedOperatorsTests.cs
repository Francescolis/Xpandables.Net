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
/// Covers <c>System.Linq.PagedOperators.Wrap</c>, the helper every derived paged sequence is built with: it
/// forwards the source's pagination unchanged, owns (disposes) the source, and returns the source itself when the
/// operator did (<c>Skip(0)</c>).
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
	public async Task Wrap_SyncDispose_SourceDisposalStillRunning_ReleasesTheOwnerAndCompletesJoinersAfterIt()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var owner = new TrackingPagedSource<int>([1]);
		int ownerReleasesWhenTheSourceEnded = -1;
		var result = new DisposalProbe<int>
		{
			OnDispose = async () =>
			{
				await gate.Task;
				ownerReleasesWhenTheSourceEnded = owner.DisposeCount;
			},
		};
		IAsyncPagedEnumerable<int> wrapped = Wrap(owner, result);

		((IDisposable)wrapped).Dispose();
		Task joiner = wrapped.DisposeAsync().AsTask();

		Assert.Equal(0, owner.DisposeCount);
		Assert.False(joiner.IsCompleted);

		gate.SetResult();
		await joiner.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(0, ownerReleasesWhenTheSourceEnded);
		Assert.Equal(1, owner.DisposeCount);
		Assert.Equal(1, result.DisposeCount);
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalThrowsSynchronously_RecordsAndRethrowsTheFailure()
	{
		var failure = new InvalidOperationException("source release boom");
		var owner = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int>? wrapped = null;
		Task? joiner = null;
		var result = new DisposalProbe<int>
		{
			OnDispose = () =>
			{
				// A joiner that arrives while the release is still running awaits the shared disposal.
				joiner = wrapped!.DisposeAsync().AsTask();
				throw failure;
			},
		};
		wrapped = Wrap(owner, result);

		Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => ((IDisposable)wrapped).Dispose()));
		Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => joiner!));
		Assert.Equal(1, owner.DisposeCount);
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
			var owner = new TrackingPagedSource<int>([1]);
			var result = new DisposalProbe<int>
			{
				OnDispose = async () =>
				{
					await gate.Task;
					throw failure;
				},
			};
			IAsyncPagedEnumerable<int> wrapped = Wrap(owner, result);

			((IDisposable)wrapped).Dispose();
			Task joiner = wrapped.DisposeAsync().AsTask();
			gate.SetResult();

			Assert.Same(
				failure,
				await Assert.ThrowsAsync<InvalidOperationException>(() => joiner.WaitAsync(TimeSpan.FromSeconds(5))));
			Assert.Equal(1, owner.DisposeCount);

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
		var owner = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int>? wrapped = null;
		Task? joiner = null;
		var result = new DisposalProbe<int>
		{
			OnDispose = () =>
			{
				joiner = wrapped!.DisposeAsync().AsTask();
				throw cancellation;
			},
		};
		wrapped = Wrap(owner, result);

		Assert.Same(cancellation, Assert.Throws<OperationCanceledException>(() => ((IDisposable)wrapped).Dispose()));
		Assert.Same(cancellation, await Assert.ThrowsAsync<OperationCanceledException>(() => joiner!));
		Assert.Equal(1, owner.DisposeCount);
	}

	[Fact]
	public async Task Wrap_SyncDispose_SourceDisposalCancelsLater_AJoinerObservesTheCancellation()
	{
		var cancellation = new OperationCanceledException("late release cancelled");
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var owner = new TrackingPagedSource<int>([1]);
		var result = new DisposalProbe<int>
		{
			OnDispose = async () =>
			{
				await gate.Task;
				throw cancellation;
			},
		};
		IAsyncPagedEnumerable<int> wrapped = Wrap(owner, result);

		((IDisposable)wrapped).Dispose();
		Task joiner = wrapped.DisposeAsync().AsTask();
		gate.SetResult();

		Assert.Same(
			cancellation,
			await Assert.ThrowsAsync<OperationCanceledException>(() => joiner.WaitAsync(TimeSpan.FromSeconds(5))));
		Assert.Equal(1, owner.DisposeCount);
	}

	[Fact]
	public async Task Wrap_SyncDispose_ChainOverAGatedAsyncOnlyRoot_AJoinerWaitsForTheRoot()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		ConcurrentQueue<string> log = [];
		var tracking = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> root = new AsyncOnlyPagedSource<int>(tracking)
		{
			OnDispose = async () =>
			{
				await gate.Task;
				log.Enqueue("root");
			},
		};
		var firstResult = new DisposalProbe<int> { OnDispose = () => { log.Enqueue("first"); return default; } };
		IAsyncPagedEnumerable<int> first = Wrap(root, firstResult);
		var secondResult = new DisposalProbe<int> { OnDispose = () => { log.Enqueue("second"); return default; } };
		IAsyncPagedEnumerable<int> second = Wrap(first, secondResult);

		((IDisposable)second).Dispose();
		Task joiner = second.DisposeAsync().AsTask();

		Assert.False(joiner.IsCompleted);
		Assert.Equal(0, tracking.DisposeCount);

		gate.SetResult();
		await joiner.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(["second", "first", "root"], log);
		Assert.Equal(1, secondResult.DisposeCount);
		Assert.Equal(1, firstResult.DisposeCount);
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
	public async Task Wrap_ForwardsTheSourcePaginationUnchanged()
	{
		var source = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x == 2));

		Pagination pagination = await wrapped.GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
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
		// Runs before the inner disposal, so a test can hold the disposal open.
		public Func<ValueTask>? OnDispose { get; init; }

		public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
			new AsyncOnlyPagedSource<T>(inner.WithStrategy(strategy));

		public async ValueTask DisposeAsync()
		{
			if (OnDispose is not null)
			{
				await OnDispose();
			}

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

	// An IAsyncDisposable-only result sequence whose disposal the test scripts.
	private sealed class DisposalProbe<T> : IAsyncEnumerable<T>, IAsyncDisposable
	{
		public Func<ValueTask>? OnDispose { get; init; }

		public int DisposeCount { get; private set; }

		public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			AsyncEnumerable.Empty<T>().GetAsyncEnumerator(cancellationToken);

		public ValueTask DisposeAsync()
		{
			DisposeCount++;
			return OnDispose?.Invoke() ?? default;
		}
	}
}
