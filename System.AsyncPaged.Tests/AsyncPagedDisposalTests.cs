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
/// Covers resource release through <see cref="IAsyncPagedEnumerable{T}"/>.
/// </summary>
/// <remarks>
/// The interface did not extend <see cref="IAsyncDisposable"/>, so a wrapper had no way to release what it
/// wrapped. <c>AsyncPagedFactoryEnumerable</c> in particular disposed only its own lock and left the inner
/// sequence — frequently an HTTP response body or a pipe over one — permanently open.
/// </remarks>
public sealed class AsyncPagedDisposalTests
{
    [Fact]
    public async Task FactoryEnumerable_DisposesTheInnerSequence()
    {
        var inner = new TrackingPagedEnumerable<int>([1, 2, 3]);

        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create<int>(
            _ => ValueTask.FromResult<IAsyncPagedEnumerable<int>>(inner));

        List<int> seen = [];
        await foreach (int item in sut)
        {
            seen.Add(item);
        }

        Assert.Equal([1, 2, 3], seen);
        Assert.False(inner.Disposed);

        await sut.DisposeAsync();

        Assert.True(inner.Disposed);
    }

    [Fact]
    public async Task FactoryEnumerable_DisposeIsIdempotent()
    {
        var inner = new TrackingPagedEnumerable<int>([1]);

        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create<int>(
            _ => ValueTask.FromResult<IAsyncPagedEnumerable<int>>(inner));

        _ = await sut.GetPaginationAsync();

        await sut.DisposeAsync();
        await sut.DisposeAsync();

        Assert.Equal(1, inner.DisposeCount);
    }

    [Fact]
    public async Task FactoryEnumerable_NeverInitialised_DisposesCleanly()
    {
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create<int>(
            _ => throw new InvalidOperationException("factory must not run"));

        await sut.DisposeAsync();
    }

    [Fact]
    public async Task PagedEnumerable_DisposesADisposableSource()
    {
        var source = new TrackingAsyncEnumerable<int>([1, 2]);

        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

        await sut.DisposeAsync();

        Assert.True(source.Disposed);
    }

    [Fact]
    public async Task PagedEnumerable_DisposeIsIdempotent()
    {
        var source = new TrackingAsyncEnumerable<int>([1]);

        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

        await sut.DisposeAsync();
        await sut.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task GetPaginationAsync_AfterDispose_Throws()
    {
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(new TrackingAsyncEnumerable<int>([1]));

        await sut.DisposeAsync();

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => sut.GetPaginationAsync());
    }

    [Fact]
    public async Task GetPaginationAsync_FirstCallerCancelling_DoesNotPoisonLaterCallers()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sut = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(
            new TrackingAsyncEnumerable<int>([1, 2, 3]),
            async token =>
            {
                await gate.Task.WaitAsync(token);
                return Pagination.FromTotalCount(3);
            });

        using var cts = new CancellationTokenSource();

        Task<Pagination> first = sut.GetPaginationAsync(cts.Token);

        // Let the first caller reach the shared task before cancelling it.
        await Task.Delay(50);
        await cts.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // The shared task must not have inherited the cancelled token: a second caller with a live
        // token has to still get a result.
        gate.SetResult();

        Pagination second = await sut.GetPaginationAsync();

        Assert.Equal(3, second.TotalCount);
    }

    [Fact]
    public async Task DisposeAsync_SharedCoreAcrossViews_LaterDisposeAsyncJoinsAnInFlightDisposeAsync()
    {
        var source = new TrackingAsyncEnumerable<int>([1, 2, 3]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        IAsyncPagedEnumerable<int> viewA = AsyncPagedEnumerable.Create(
            source,
            async token =>
            {
                started.TrySetResult();
                // Ignoring the token here mirrors GatedStream in JsonExtensionsTests: the read must stay
                // genuinely blocked until the gate is released, regardless of the cancellation DisposeAsync()
                // below triggers, or this test would not be exercising the in-flight window it targets.
                await gate.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return Pagination.FromTotalCount(3);
            });
        IAsyncPagedEnumerable<int> viewB = viewA.WithStrategy(PaginationStrategy.PageAware);

        Task<Pagination> pagination = viewA.GetPaginationAsync();
        await started.Task;

        // View A's own DisposeAsync is deliberately not awaited: Core.DisposeAsync cancels the computation
        // but only releases the source once that computation ends - the in-flight window this test needs to
        // catch view B racing ahead in.
        _ = viewA.DisposeAsync();

        Task viewBDispose = viewB.DisposeAsync().AsTask();
        Task winner = await Task.WhenAny(viewBDispose, Task.Delay(TimeSpan.FromMilliseconds(200)));

        // Before the fix, view B's DisposeAsync found Core already "disposed" (view A's flag) and returned
        // immediately, racing the still-in-flight computation below.
        Assert.NotSame(viewBDispose, winner);
        Assert.False(source.Disposed);

        gate.SetResult();
        _ = await Record.ExceptionAsync(() => pagination);

        await viewBDispose.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task Dispose_SharedCoreAcrossViews_LaterDisposeAsyncJoinsAnInFlightSyncDispose()
    {
        // An IDisposable-only source, released synchronously by the sync path - unlike TrackingAsyncEnumerable,
        // which is IAsyncDisposable-only and used by the DisposeAsync-initiated test above.
        var source = new TrackingSyncDisposableAsyncEnumerable<int>([1, 2, 3]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        IAsyncPagedEnumerable<int> viewA = AsyncPagedEnumerable.Create(
            source,
            async token =>
            {
                started.TrySetResult();
                await gate.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return Pagination.FromTotalCount(3);
            });
        IAsyncPagedEnumerable<int> viewB = viewA.WithStrategy(PaginationStrategy.PageAware);

        Task<Pagination> pagination = viewA.GetPaginationAsync();
        await started.Task;

        // View A's synchronous Dispose() only cancels the computation and schedules the actual release as a
        // background continuation once it ends; it does not wait for it. This exercises the Core.Dispose /
        // Release background-continuation path specifically, as opposed to the DisposeAsync-initiated path
        // covered above.
        ((IDisposable)viewA).Dispose();

        Task viewBDispose = viewB.DisposeAsync().AsTask();
        Task winner = await Task.WhenAny(viewBDispose, Task.Delay(TimeSpan.FromMilliseconds(200)));

        Assert.NotSame(viewBDispose, winner);
        Assert.False(source.Disposed);

        gate.SetResult();
        _ = await Record.ExceptionAsync(() => pagination);

        await viewBDispose.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task GetPaginationAsync_ConcurrentCallers_AllObserveTheComputedValue()
    {
        await using var sut = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(
            new TrackingAsyncEnumerable<int>([1, 2, 3]),
            async token =>
            {
                await Task.Delay(20, token);
                return Pagination.FromTotalCount(42);
            });

        Pagination[] results = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => sut.GetPaginationAsync()));

        // The completed task is the source of truth. Reading a separately-assigned field let a caller
        // that arrived between completion and assignment observe Pagination.Empty.
        Assert.All(results, r => Assert.Equal(42, r.TotalCount));
    }

    [Fact]
    public async Task Dispose_TokenCallbackThrows_LaterDisposeAsyncStillCompletes()
    {
        // An IDisposable-only source, released synchronously by the sync path, so DisposeCount == 1 holds as
        // soon as Dispose() returns.
        var source = new TrackingSyncDisposableAsyncEnumerable<int>([1]);
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
            source,
            token =>
            {
                _ = token.Register(() => throw new InvalidOperationException("token callback boom"));
                return ValueTask.FromResult(Pagination.FromTotalCount(1));
            });

        _ = await sut.GetPaginationAsync();

        // CancellationTokenSource.Cancel() runs every registered callback synchronously and, when one
        // throws, wraps every callback failure into one AggregateException once they have all run - the
        // token itself still ends up cancelled. Before the fix, the shared disposal TaskCompletionSource
        // was never completed when Cancel() itself threw this way, so it - and every later call joining
        // it - hung forever. A second fix made Dispose() still perform the release (RULING: skipping it
        // would leak the source) instead of bailing out before it, and only then rethrow.
        _ = Assert.Throws<AggregateException>(() => ((IDisposable)sut).Dispose());
        Assert.Equal(1, source.DisposeCount);

        // A later call, after that first (failed) disposal has already completed, is an idempotent no-op
        // per .NET's Dispose guideline - it must not hang, and must not keep rethrowing that failure.
        await sut.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task DisposeAsync_TokenCallbackThrows_SourceStillReleased()
    {
        var source = new TrackingAsyncEnumerable<int>([1]);
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
            source,
            token =>
            {
                _ = token.Register(() => throw new InvalidOperationException("token callback boom"));
                return ValueTask.FromResult(Pagination.FromTotalCount(1));
            });

        _ = await sut.GetPaginationAsync();

        // CancellationTokenSource.CancelAsync() runs every registered callback and, when one throws, faults
        // its returned Task with an AggregateException once they have all run - the token itself still ends
        // up cancelled. RunDisposeCoreAsync must still await the in-flight computation and release the
        // source (RULING: skipping it would leak the source, same reasoning as Dispose()'s own Cancel()
        // failure) instead of bailing out before it, and only then fault the shared disposal
        // TaskCompletionSource.
        _ = await Assert.ThrowsAsync<AggregateException>(() => sut.DisposeAsync().AsTask());
        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task DisposeAsync_FailureAwaitedAndCaught_DoesNotReportAnUnobservedTaskException()
    {
        List<UnobservedTaskExceptionEventArgs> unobserved = [];
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            unobserved.Add(e);
            e.SetObserved();
        };

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            var source = new FaultingAsyncEnumerable<int>([1], new InvalidOperationException("dispose boom"));
            IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

            try
            {
                await sut.DisposeAsync();
            }
            catch (InvalidOperationException)
            {
                // Expected: the winning DisposeAsync call's own await is how it observes the shared
                // disposal task's failure - this try/catch is the "awaited-and-caught failure" the fix
                // targets.
            }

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

        // Best-effort: the CLR raises UnobservedTaskException only from a faulted task's finalizer, which
        // is not guaranteed to have run within any bounded number of GC passes on every runtime - so this
        // assertion is not fully deterministic. The deterministic part, and what the fix is actually
        // about, is architectural: DisposeAsync's winner now returns/awaits the very same task it
        // completes (Core.DisposeAsync/RunDisposeCoreAsync share one task instead of two), so there is no
        // longer a *second*, separate faulted task that this await never touches. Absent that second task,
        // there is nothing left for the GC to ever report here.
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task DisposeAsync_RepeatedAfterAFailedDisposal_IsANoOp()
    {
        var source = new FaultingAsyncEnumerable<int>([1], new InvalidOperationException("dispose boom"));
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.DisposeAsync().AsTask());

        // A later call, after the first disposal has already completed (with a failure), is a no-op per
        // .NET's Dispose idempotency guideline - it must not rethrow that same failure again.
        await sut.DisposeAsync();

        Assert.Equal(1, source.DisposeAttempts);
    }

    [Fact]
    public async Task DisposeAsync_ConcurrentJoinerWhileDisposalIsInProgress_ObservesTheFailure()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new FaultingAsyncEnumerable<int>([1], new InvalidOperationException("dispose boom"))
        {
            Started = started,
            Gate = gate,
        };
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

        Task first = sut.DisposeAsync().AsTask();
        await started.Task;

        // Genuinely concurrent: the first disposal has not completed yet, so this joiner must observe its
        // real outcome instead of the idempotent no-op a call made after completion gets.
        Task second = sut.DisposeAsync().AsTask();

        gate.SetResult();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        Assert.Equal(1, source.DisposeAttempts);
    }

    [Fact]
    public async Task Dispose_BackgroundReleaseFailureObservedByAJoiner_DoesNotReportAnUnobservedTaskException()
    {
        List<UnobservedTaskExceptionEventArgs> unobserved = [];
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            unobserved.Add(e);
            e.SetObserved();
        };

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new ThrowingDisposeSyncEnumerable<int>([1], new InvalidOperationException("release boom"));

            IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
                source,
                async token =>
                {
                    started.TrySetResult();
                    await gate.Task.ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return Pagination.FromTotalCount(1);
                });
            IAsyncPagedEnumerable<int> view = sut.WithStrategy(PaginationStrategy.PageAware);

            Task<Pagination> pagination = sut.GetPaginationAsync();
            await started.Task;

            // Sync Dispose(): the computation is genuinely in flight, so this schedules the background
            // continuation - probe F's target - instead of running Release() inline.
            ((IDisposable)sut).Dispose();

            // A concurrent joiner via the other view's DisposeAsync, so the release's own failure IS
            // observed by someone - the scenario probe F specifically called out ("even when a joiner
            // caught the failure").
            Task viewDisposeAsync = view.DisposeAsync().AsTask();

            gate.SetResult();
            _ = await Record.ExceptionAsync(() => pagination);

            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => viewDisposeAsync);
            Assert.Equal(1, source.DisposeAttempts);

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

        // Best-effort, as DisposeAsync_FailureAwaitedAndCaught_DoesNotReportAnUnobservedTaskException above
        // already notes: not fully deterministic, but a real regression signal for the fix - the background
        // ContinueWith continuation now always completes successfully (Release's own exception is caught
        // and swallowed inside it, already recorded on the shared TaskCompletionSource beforehand and
        // properly observed above through the joiner's own await), so there is no second,
        // always-discarded-while-faulted Task left for the GC to ever report here.
        Assert.Empty(unobserved);
    }

    [Fact]
    public void Dispose_BackgroundReleaseFailureNobodyJoins_IsNotReportedAsUnobserved()
    {
        var failure = new InvalidOperationException("unjoined release boom");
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
            DisposeWhileThePaginationIsComputing(failure);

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

        // The failed shared disposal becomes unreachable once the helper returns, so its finalizer runs in the
        // collections above; before the fix it reported the failure nobody could observe.
        Assert.Empty(unobserved);
    }

    // Not inlined, so nothing in the calling frame keeps the sequence - and its shared disposal - reachable.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DisposeWhileThePaginationIsComputing(Exception failure)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ThrowingDisposeSyncEnumerable<int>([1], failure);
        IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
            source,
            async token =>
            {
                await gate.Task.ConfigureAwait(false);
                return Pagination.FromTotalCount(1);
            });

        _ = sut.GetPaginationAsync();

        // The computation is in flight, so the release runs later, on ContinueRelease; nobody joins it.
        ((IDisposable)sut).Dispose();
        gate.SetResult();

        // A call made once the disposal has ended completes at once without observing it.
        Assert.True(SpinWait.SpinUntil(() => sut.DisposeAsync().IsCompleted, TimeSpan.FromSeconds(5)));
        Assert.Equal(1, source.DisposeAttempts);
    }

    private sealed class ThrowingDisposeSyncEnumerable<T>(T[] items, Exception exception) : IAsyncEnumerable<T>, IDisposable
    {
        public int DisposeAttempts { get; private set; }

        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (T item in items)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }

        public void Dispose()
        {
            DisposeAttempts++;
            throw exception;
        }
    }

    private sealed class FaultingAsyncEnumerable<T>(T[] items, Exception exception) : IAsyncEnumerable<T>, IAsyncDisposable
    {
        public TaskCompletionSource? Started { get; init; }
        public TaskCompletionSource? Gate { get; init; }
        public int DisposeAttempts { get; private set; }

        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (T item in items)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }

        public async ValueTask DisposeAsync()
        {
            DisposeAttempts++;
            Started?.TrySetResult();
            if (Gate is not null)
            {
                await Gate.Task.ConfigureAwait(false);
            }

            throw exception;
        }
    }

    private sealed class TrackingPagedEnumerable<T>(T[] items) : IAsyncPagedEnumerable<T>
    {
        public int DisposeCount { get; private set; }
        public bool Disposed => DisposeCount > 0;

        public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            AsyncPagedEnumerator.Create(
                Enumerate(cancellationToken).GetAsyncEnumerator(cancellationToken),
                Pagination.FromTotalCount(items.Length),
                PaginationStrategy.Manual,
                cancellationToken);

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Pagination.FromTotalCount(items.Length));

        public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) => this;

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return default;
        }

        private async IAsyncEnumerable<T> Enumerate([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (T item in items)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }
    }

    private sealed class TrackingAsyncEnumerable<T>(T[] items) : IAsyncEnumerable<T>, IAsyncDisposable
    {
        public int DisposeCount { get; private set; }
        public bool Disposed => DisposeCount > 0;

        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (T item in items)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return default;
        }
    }

    private sealed class TrackingSyncDisposableAsyncEnumerable<T>(T[] items) : IAsyncEnumerable<T>, IDisposable
    {
        public int DisposeCount { get; private set; }
        public bool Disposed => DisposeCount > 0;

        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (T item in items)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }

        public void Dispose() => DisposeCount++;
    }
}
