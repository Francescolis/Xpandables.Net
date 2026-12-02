using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// The views returned by <c>WithStrategy</c> on a factory-based enumerable share one factory call and apply their own
/// strategy (System.AsyncPaged re-review).
/// </summary>
public sealed class FactoryViewTests
{
	private static IAsyncPagedEnumerable<int> Items(PaginationStrategy strategy = PaginationStrategy.Manual) =>
		AsyncPagedEnumerable.Create(new[] { 1, 2, 3 }.ToAsyncEnumerable(), static _ => new ValueTask<Pagination>(Pagination.FromTotalCount(3)), strategy);

	private sealed class CountingFactory(Func<IAsyncPagedEnumerable<int>> create)
	{
		private int _calls;

		public int Calls => Volatile.Read(ref _calls);

		public ValueTask<IAsyncPagedEnumerable<int>> Invoke(CancellationToken cancellationToken)
		{
			_ = Interlocked.Increment(ref _calls);
			return new ValueTask<IAsyncPagedEnumerable<int>>(create());
		}
	}

	[Fact]
	public async Task TwoViews_OneFactoryCall()
	{
		var factory = new CountingFactory(static () => Items());
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(factory.Invoke);
		IAsyncPagedEnumerable<int> view = root.WithStrategy(PaginationStrategy.ItemAware);

		_ = await root.GetPaginationAsync();
		int[] items = await view.ToArrayAsync();

		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, factory.Calls);
	}

	[Fact] // a disposed enumerator does not call the factory nor enumerate
	public async Task Enumerator_MoveNextAfterDispose_ThrowsWithoutCallingTheFactory()
	{
		var factory = new CountingFactory(static () => Items());
		IAsyncPagedEnumerator<int> enumerator = AsyncPagedEnumerable.Create<int>(factory.Invoke).GetAsyncEnumerator();
		await enumerator.DisposeAsync();

		await Assert.ThrowsAsync<ObjectDisposedException>(async () => await enumerator.MoveNextAsync());
		Assert.Equal(0, factory.Calls);
	}

	[Fact]
	public async Task View_AppliesItsStrategy()
	{
		IAsyncPagedEnumerable<int> view = AsyncPagedEnumerable.Create<int>(static _ => new ValueTask<IAsyncPagedEnumerable<int>>(Items()))
			.WithStrategy(PaginationStrategy.ItemAware);

		await using IAsyncPagedEnumerator<int> enumerator = view.GetAsyncEnumerator();
		Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
		Assert.True(await enumerator.MoveNextAsync());

		Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
	}

	[Fact]
	public async Task Strategy_IsTheOverrideOrManual_UntilTheFirstMove_ThenTheSequences()
	{
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(static _ => new ValueTask<IAsyncPagedEnumerable<int>>(Items(PaginationStrategy.ItemAware)));

		await using IAsyncPagedEnumerator<int> enumerator = root.GetAsyncEnumerator();

		Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
		Assert.True(await enumerator.MoveNextAsync());
		Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
	}

	[Fact]
	public async Task Root_KeepsTheInnerStrategy()
	{
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(static _ => new ValueTask<IAsyncPagedEnumerable<int>>(Items(PaginationStrategy.PageAware)));

		await using IAsyncPagedEnumerator<int> enumerator = root.GetAsyncEnumerator();
		Assert.True(await enumerator.MoveNextAsync());

		Assert.Equal(PaginationStrategy.PageAware, enumerator.Strategy);
	}

	[Fact]
	public async Task ConcurrentFirstUse_OneFactoryCall()
	{
		var factory = new CountingFactory(static () => Items());
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(factory.Invoke);
		IAsyncPagedEnumerable<int>[] views = [root, .. Enumerable.Range(0, 9).Select(i => root.WithStrategy(i % 2 == 0 ? PaginationStrategy.ItemAware : PaginationStrategy.PageAware))];

		_ = await Task.WhenAll(views.Select(view => Task.Run(() => view.GetPaginationAsync())));

		Assert.Equal(1, factory.Calls);
	}

	[Fact] // deferred minor AP18: the factory still running when every view asks
	public async Task ConcurrentFirstUse_PendingFactory_OneFactoryCall()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		int calls = 0;
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(async token =>
		{
			_ = Interlocked.Increment(ref calls);
			await gate.Task;
			return new TrackingPagedSource<int>([1, 2, 3]);
		});
		IAsyncPagedEnumerable<int>[] views = [root, .. Enumerable.Range(0, 9).Select(i => root.WithStrategy(i % 2 == 0 ? PaginationStrategy.ItemAware : PaginationStrategy.PageAware))];

		// Every view asks while the factory is still running.
		Task<Pagination>[] waiting = [.. views.Select(view => view.GetPaginationAsync())];
		gate.SetResult();
		_ = await Task.WhenAll(waiting).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(1, Volatile.Read(ref calls));
	}

	[Fact] // deferred minor AP18: the synchronous Dispose of an initialised factory sequence releases its inner sequence
	public async Task SyncDispose_AfterFirstUse_DisposesTheInnerSequence()
	{
		var inner = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(_ => new ValueTask<IAsyncPagedEnumerable<int>>(inner));
		_ = await root.GetPaginationAsync();

		((IDisposable)root).Dispose();

		Assert.Equal(1, inner.DisposeCount);
		Assert.Equal(0, inner.SyncDisposeCount);
	}

	[Fact] // final review: a synchronous Dispose skipped an inner sequence that is only IAsyncDisposable
	public async Task SyncDispose_AfterFirstUse_ReleasesAnAsyncOnlyInnerSequence()
	{
		var tracking = new TrackingPagedSource<int>([3, 1, 2]);
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(_ => new ValueTask<IAsyncPagedEnumerable<int>>(tracking.OrderBy(x => x)));
		_ = await root.GetPaginationAsync();

		((IDisposable)root).Dispose();

		Assert.Equal(1, tracking.DisposeCount);
	}

	[Fact] // deferred minor AP21: the exception named the private nested Source type
	public async Task Disposed_ObjectDisposedException_NamesThePublicSequenceType()
	{
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(_ => new ValueTask<IAsyncPagedEnumerable<int>>(new TrackingPagedSource<int>([1])));
		await root.DisposeAsync();

		ObjectDisposedException exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => root.GetPaginationAsync());

		Assert.DoesNotContain("+Source", exception.ObjectName, StringComparison.Ordinal);
		Assert.Contains("AsyncPagedFactoryEnumerable", exception.ObjectName, StringComparison.Ordinal);
	}

	[Fact]
	public async Task DisposedView_OtherViewThrows()
	{
		var inner = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(_ => new ValueTask<IAsyncPagedEnumerable<int>>(inner));
		IAsyncPagedEnumerable<int> view = root.WithStrategy(PaginationStrategy.ItemAware);
		_ = await view.GetPaginationAsync();

		await view.DisposeAsync();

		Assert.Equal(1, inner.DisposeCount);
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => root.GetPaginationAsync());
	}

	[Fact]
	public async Task DisposedDuringFirstUse_WaitersFail_AndTheLateSequenceIsDisposed()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var inner = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> root = AsyncPagedEnumerable.Create<int>(async _ =>
		{
			await gate.Task;
			return inner;
		});
		IAsyncPagedEnumerable<int> view = root.WithStrategy(PaginationStrategy.ItemAware);

		Task<Pagination> first = root.GetPaginationAsync();
		Task<Pagination> waiting = view.GetPaginationAsync();
		((IDisposable)root).Dispose();
		gate.SetResult();

		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => first).WaitAsync(TimeSpan.FromSeconds(10));
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting).WaitAsync(TimeSpan.FromSeconds(10));
		Assert.Equal(1, inner.DisposeCount);
	}

	[Fact]
	public async Task HttpContent_TwoViews_ReadOnce()
	{
		using var buffer = new MemoryStream();
		await JsonSerializer.SerializeAsyncPaged(buffer, Items(), TestItemJsonContext.Default.Int32);
		using var content = new StreamContent(new ForwardOnlyStream(buffer.ToArray()));

		IAsyncPagedEnumerable<int> root = content.ReadFromJsonAsAsyncPagedEnumerable(TestItemJsonContext.Default.Int32);
		IAsyncPagedEnumerable<int> view = root.WithStrategy(PaginationStrategy.ItemAware);

		Pagination pagination = await root.GetPaginationAsync();
		int[] items = await view.ToArrayAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], items);
	}

	/// <summary>A stream that can be read once, front to back: a second reader finds it exhausted.</summary>
	private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
	{
		public override bool CanSeek => false;

		public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();

		public override long Position
		{
			get => base.Position;
			set => throw new NotSupportedException();
		}
	}
}
