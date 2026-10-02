namespace System.Net.Tests;

public sealed class DisposableTests
{
	[Fact]
	public async Task Dispose_CalledConcurrently_RunsDisposalOnce()
	{
		using var barrier = new Barrier(2);
		var disposable = new CountingDisposable(barrier);

		await Task.WhenAll(Task.Run(disposable.Dispose), Task.Run(disposable.Dispose));

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact]
	public void Dispose_CalledTwice_RunsDisposalOnce()
	{
		using var barrier = new Barrier(1);
		var disposable = new CountingDisposable(barrier);

		disposable.Dispose();
		disposable.Dispose();

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact]
	public async Task DisposeAsync_CalledConcurrently_RunsDisposalOnce()
	{
		using var barrier = new Barrier(2);
		var disposable = new CountingDisposableAsync(barrier);

		await Task.WhenAll(
			Task.Run(async () => await disposable.DisposeAsync()),
			Task.Run(async () => await disposable.DisposeAsync()));

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact]
	public async Task DisposeAsync_CalledTwice_RunsDisposalOnce()
	{
		using var barrier = new Barrier(1);
		var disposable = new CountingDisposableAsync(barrier);

		await disposable.DisposeAsync();
		await disposable.DisposeAsync();

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact] // deferred minor N6: every other call overlaps the one running disposal, deterministically
	public async Task Dispose_CallsWhileTheDisposalRuns_ReturnAtOnceAndDisposeOnce()
	{
		using var gate = new ManualResetEventSlim();
		var disposable = new GatedDisposable(gate);

		Task first = Task.Run(disposable.Dispose);
		await disposable.Entered.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(disposable.Dispose))).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.False(first.IsCompleted);
		gate.Set();
		await first;
		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact] // deferred minor N6: the same for DisposeAsync, without blocking a thread
	public async Task DisposeAsync_CallsWhileTheDisposalRuns_ReturnAtOnceAndDisposeOnce()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var disposable = new GatedDisposableAsync(gate.Task);

		Task first = disposable.DisposeAsync().AsTask();
		await disposable.Entered.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => disposable.DisposeAsync().AsTask())).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.False(first.IsCompleted);
		gate.SetResult();
		await first;
		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact] // deferred minor N6: a disposal that threw is not run again
	public void Dispose_AfterADisposalThatThrew_DoesNothing()
	{
		var disposable = new ThrowingDisposable();

		Assert.Throws<InvalidOperationException>(disposable.Dispose);
		disposable.Dispose();

		Assert.Equal(1, disposable.Attempts);
		Assert.False(disposable.Disposed);
	}

	[Fact] // deferred minor N6: the same for DisposeAsync
	public async Task DisposeAsync_AfterADisposalThatThrew_DoesNothing()
	{
		var disposable = new ThrowingDisposableAsync();

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await disposable.DisposeAsync());
		await disposable.DisposeAsync();

		Assert.Equal(1, disposable.Attempts);
		Assert.False(disposable.Disposed);
	}

	private sealed class GatedDisposable(ManualResetEventSlim gate) : Disposable
	{
		private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _disposeCount;

		public Task Entered => _entered.Task;

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public bool Disposed => IsDisposed;

		protected override void Dispose(bool disposing)
		{
			if (IsDisposed)
			{
				return;
			}

			_ = Interlocked.Increment(ref _disposeCount);
			_entered.TrySetResult();
			_ = gate.Wait(TimeSpan.FromSeconds(10));
			base.Dispose(disposing);
		}
	}

	private sealed class GatedDisposableAsync(Task gate) : DisposableAsync
	{
		private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _disposeCount;

		public Task Entered => _entered.Task;

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public bool Disposed => IsDisposed;

		protected override async ValueTask DisposeAsync(bool disposing)
		{
			if (IsDisposed)
			{
				return;
			}

			_ = Interlocked.Increment(ref _disposeCount);
			_entered.TrySetResult();
			await gate;
			await base.DisposeAsync(disposing);
		}
	}

	private sealed class ThrowingDisposable : Disposable
	{
		public int Attempts { get; private set; }

		public bool Disposed => IsDisposed;

		protected override void Dispose(bool disposing)
		{
			Attempts++;
			throw new InvalidOperationException("release failed");
		}
	}

	private sealed class ThrowingDisposableAsync : DisposableAsync
	{
		public int Attempts { get; private set; }

		public bool Disposed => IsDisposed;

		protected override ValueTask DisposeAsync(bool disposing)
		{
			Attempts++;
			throw new InvalidOperationException("release failed");
		}
	}

	// Same shape as the derived classes in the repository (System.Rests Response): check IsDisposed,
	// release, call base. The barrier holds the first caller inside the release section until a
	// second caller arrives, so an unguarded Dispose releases twice every time.
	private sealed class CountingDisposable(Barrier barrier) : Disposable
	{
		private int _disposeCount;

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public bool Disposed => IsDisposed;

		protected override void Dispose(bool disposing)
		{
			if (IsDisposed)
			{
				return;
			}

			_ = Interlocked.Increment(ref _disposeCount);
			_ = barrier.SignalAndWait(TimeSpan.FromMilliseconds(500));
			base.Dispose(disposing);
		}
	}

	private sealed class CountingDisposableAsync(Barrier barrier) : DisposableAsync
	{
		private int _disposeCount;

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public bool Disposed => IsDisposed;

		protected override async ValueTask DisposeAsync(bool disposing)
		{
			if (IsDisposed)
			{
				return;
			}

			_ = Interlocked.Increment(ref _disposeCount);
			_ = barrier.SignalAndWait(TimeSpan.FromMilliseconds(500));
			await base.DisposeAsync(disposing);
		}
	}
}
