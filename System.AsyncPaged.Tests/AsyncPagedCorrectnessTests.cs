using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Defects of the paged sequences fixed in 10.1.0: the JSON reader consuming the items when the pagination
/// was requested first, a single-shot source read a second time to compute the pagination, strategy
/// views re-reading their source or re-running their factory, and disposal racing with waiters.
/// </summary>
public sealed class AsyncPagedCorrectnessTests
{
	private static readonly JsonTypeInfo<JsonExtensionsTests.TestItem> s_typeInfo =
		(JsonTypeInfo<JsonExtensionsTests.TestItem>)TestItemJsonContext.Default
			.GetTypeInfo(typeof(JsonExtensionsTests.TestItem))!;

	private const string ItemsJson = """[{"Id":1,"Name":"A"},{"Id":2,"Name":"B"},{"Id":3,"Name":"C"}]""";

	private const string PaginationJson =
		"""{"TotalCount":3,"PageSize":3,"CurrentPage":1,"ContinuationToken":null}""";

	// ---------------------------------------------------------------- JSON reader

	[Fact]
	public async Task Json_TopLevelArray_PaginationFirst_KeepsTheItems()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged = Deserialize(ItemsJson, topLevelValues: true);

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(Pagination.Empty, pagination);
		Assert.Equal([1, 2, 3], await IdsAsync(paged));
	}

	[Fact]
	public async Task Json_NoPaginationProperty_PaginationFirst_KeepsTheItems()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged = Deserialize($$"""{"items":{{ItemsJson}}}""");

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(Pagination.Empty, pagination);
		Assert.Equal([1, 2, 3], await IdsAsync(paged));
	}

	[Fact]
	public async Task Json_PaginationAfterTheItems_PaginationFirst_FindsBoth()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged =
			Deserialize($$"""{"items":{{ItemsJson}},"pagination":{{PaginationJson}}}""");

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], await IdsAsync(paged));
	}

	[Fact]
	public async Task Json_PaginationRequestedMidEnumeration_KeepsTheRemainingItems()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged =
			Deserialize($$"""{"items":{{ItemsJson}},"pagination":{{PaginationJson}}}""");

		List<int> ids = [];
		await using IAsyncPagedEnumerator<JsonExtensionsTests.TestItem?> enumerator = paged.GetAsyncEnumerator();
		Assert.True(await enumerator.MoveNextAsync());
		ids.Add(enumerator.Current!.Id);

		Pagination pagination = await paged.GetPaginationAsync();

		while (await enumerator.MoveNextAsync())
		{
			ids.Add(enumerator.Current!.Id);
		}

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], ids);
	}

	[Fact]
	public async Task Json_PaginationPropertyInsideAnItem_IsNotThePageMetadata()
	{
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged = Deserialize(
			"""{"items":[{"Id":1,"Name":"A","pagination":{"TotalCount":99}}],"pagination":{"TotalCount":1,"PageSize":1,"CurrentPage":1,"ContinuationToken":null}}""");

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(1, pagination.TotalCount);
		Assert.Equal([1], await IdsAsync(paged));
	}

	public static TheoryData<int> EverySplitPoint
	{
		get
		{
			TheoryData<int> data = [];
			string payload = $$"""{"items":{{ItemsJson}},"pagination":{{PaginationJson}}}""";
			for (int split = 1; split < Encoding.UTF8.GetByteCount(payload); split++)
			{
				data.Add(split);
			}

			return data;
		}
	}

	[Theory]
	[MemberData(nameof(EverySplitPoint))]
	public async Task Json_PaginationFirst_SurvivesASplitAnywhere(int firstChunkLength)
	{
		byte[] body = Encoding.UTF8.GetBytes($$"""{"items":{{ItemsJson}},"pagination":{{PaginationJson}}}""");
		Pipe pipe = new();
		IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged =
			JsonSerializer.DeserializeAsyncPagedEnumerable(pipe.Reader, s_typeInfo);

		Task writer = Task.Run(async () =>
		{
			await pipe.Writer.WriteAsync(body.AsMemory(0, firstChunkLength));
			await pipe.Writer.FlushAsync();
			await Task.Yield();
			await pipe.Writer.WriteAsync(body.AsMemory(firstChunkLength));
			await pipe.Writer.CompleteAsync();
		});

		Pagination pagination = await paged.GetPaginationAsync();
		List<int> ids = await IdsAsync(paged);
		await writer;

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], ids);
	}

	// ---------------------------------------------------------------- AsyncPagedEnumerable

	[Fact]
	public async Task SingleShotSource_EnumeratedThenPaginated_IsReadOnce()
	{
		SingleShotSource source = new(1, 2, 3);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		List<int> items = await paged.ToListAsync();
		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal([1, 2, 3], items);
		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal(1, source.Opened);
	}

	[Fact]
	public async Task SingleShotSource_PaginatedMidEnumeration_IsReadOnce()
	{
		SingleShotSource source = new(1, 2, 3);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		List<int> items = [];
		await using (IAsyncPagedEnumerator<int> enumerator = paged.GetAsyncEnumerator())
		{
			Assert.True(await enumerator.MoveNextAsync());
			items.Add(enumerator.Current);

			Pagination pagination = await paged.GetPaginationAsync();
			Assert.Equal(3, pagination.TotalCount);

			while (await enumerator.MoveNextAsync())
			{
				items.Add(enumerator.Current);
			}
		}

		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Opened);
	}

	[Fact]
	public async Task SingleShotSource_PaginatedFirst_IsReadOnce()
	{
		SingleShotSource source = new(1, 2, 3);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		Pagination pagination = await paged.GetPaginationAsync();
		List<int> items = await paged.ToListAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Opened);
	}

	[Fact]
	public async Task StrategyView_OfAPaginatedSequence_DoesNotReadTheSourceAgain()
	{
		SingleShotSource source = new(1, 2, 3);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		await paged.GetPaginationAsync();
		List<int> items = await paged.WithStrategy(PaginationStrategy.ItemAware).ToListAsync();

		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Opened);
	}

	[Fact]
	public async Task Dispose_WhilePaginationIsComputed_ReleasesEveryWaiter()
	{
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			new[] { 1 }.ToAsyncEnumerable(),
			async ct =>
			{
				started.TrySetResult();
				await Task.Delay(Timeout.Infinite, ct);
				return Pagination.Empty;
			});

		Task<Pagination> first = paged.GetPaginationAsync();
		await started.Task;
		Task<Pagination> second = paged.GetPaginationAsync();

		await paged.DisposeAsync();

		await AssertEveryWaiterCompletesAsync(first, second);
	}

	[Fact]
	public void SyncDispose_ReleasesAnAsyncOnlySource()
	{
		AsyncOnlyDisposableSource source = new();
		var paged = (IDisposable)AsyncPagedEnumerable.Create(source, _ => ValueTask.FromResult(Pagination.Empty));

		paged.Dispose();

		Assert.True(source.Disposed);
	}

	// ---------------------------------------------------------------- AsyncPagedFactoryEnumerable

	[Fact]
	public async Task FactoryStrategyView_DoesNotRunTheFactoryAgain()
	{
		int runs = 0;
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create<int>(_ =>
		{
			Interlocked.Increment(ref runs);
			return ValueTask.FromResult(AsyncPagedEnumerable.Create(
				new[] { 1, 2 }.ToAsyncEnumerable(), _ => ValueTask.FromResult(Pagination.FromTotalCount(2))));
		});

		Pagination pagination = await paged.GetPaginationAsync();
		List<int> items = await paged.WithStrategy(PaginationStrategy.ItemAware).ToListAsync();

		Assert.Equal(2, pagination.TotalCount);
		Assert.Equal([1, 2], items);
		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task FactoryDispose_WhileInitializing_ReleasesEveryWaiter()
	{
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource<IAsyncPagedEnumerable<int>> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create<int>(async ct =>
		{
			started.TrySetResult();
			return await gate.Task.WaitAsync(ct);
		});

		Task<Pagination> first = paged.GetPaginationAsync();
		await started.Task;
		Task<Pagination> second = paged.GetPaginationAsync();

		await paged.DisposeAsync();
		gate.TrySetResult(AsyncPagedEnumerable.Empty<int>());

		await AssertEveryWaiterCompletesAsync(first, second);
	}

	[Fact]
	public void FactorySyncDispose_ReleasesTheInnerSequence()
	{
		AsyncOnlyDisposableSource source = new();
		IAsyncPagedEnumerable<int> inner = AsyncPagedEnumerable.Create(source, _ => ValueTask.FromResult(Pagination.Empty));
		var paged = (AsyncPagedFactoryEnumerable<int>)AsyncPagedEnumerable.Create<int>(_ => ValueTask.FromResult(inner));

		_ = paged.GetPaginationAsync().GetAwaiter().GetResult();
		paged.Dispose();

		Assert.True(source.Disposed);
	}

	// ---------------------------------------------------------------- helpers

	private static async Task AssertEveryWaiterCompletesAsync(params Task[] waiters)
	{
		Task all = Task.WhenAll(waiters).ContinueWith(static _ => { }, TaskScheduler.Default);

		Assert.True(
			await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(10))) == all,
			"A caller waiting on the sequence never completed after it was disposed.");

		foreach (Task waiter in waiters)
		{
			Assert.False(
				waiter.Exception?.InnerException is ObjectDisposedException disposed
					&& disposed.Message.Contains("semaphore", StringComparison.OrdinalIgnoreCase),
				"A caller observed the disposal of the sequence's internal lock instead of the sequence's.");
		}
	}

	private static IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> Deserialize(string json, bool topLevelValues = false) =>
		JsonSerializer.DeserializeAsyncPagedEnumerable(
			new MemoryStream(Encoding.UTF8.GetBytes(json)), topLevelValues, s_typeInfo);

	private static async Task<List<int>> IdsAsync(IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> paged)
	{
		List<int> ids = [];
		await foreach (JsonExtensionsTests.TestItem? item in paged)
		{
			ids.Add(item!.Id);
		}

		return ids;
	}

	/// <summary>A source that can be read once, like a channel or a network stream.</summary>
	private sealed class SingleShotSource(params int[] items) : IAsyncEnumerable<int>
	{
		private int _opened;

		public int Opened => Volatile.Read(ref _opened);

		public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			if (Interlocked.Increment(ref _opened) > 1)
			{
				throw new InvalidOperationException("This source can be read only once.");
			}

			return Read(cancellationToken).GetAsyncEnumerator(cancellationToken);
		}

		private async IAsyncEnumerable<int> Read([EnumeratorCancellation] CancellationToken cancellationToken)
		{
			foreach (int item in items)
			{
				cancellationToken.ThrowIfCancellationRequested();
				await Task.Yield();
				yield return item;
			}
		}
	}

	private sealed class AsyncOnlyDisposableSource : IAsyncEnumerable<int>, IAsyncDisposable
	{
		public bool Disposed { get; private set; }

		public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			new[] { 1 }.ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken);

		public ValueTask DisposeAsync()
		{
			Disposed = true;
			return ValueTask.CompletedTask;
		}
	}
}
