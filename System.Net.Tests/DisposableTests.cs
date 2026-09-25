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
