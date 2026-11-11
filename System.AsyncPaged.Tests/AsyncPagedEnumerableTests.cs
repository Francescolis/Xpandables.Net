namespace System.AsyncPaged.Tests;

public sealed class AsyncPagedEnumerableTests
{
	[Fact] // ConfigureAwait binds to the paged sequence, not ambiguously to IAsyncEnumerable<T> or IAsyncDisposable
	public async Task ConfigureAwait_ConfiguresTheEnumeration()
	{
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(AsyncEnumerable.Range(1, 3));

		var items = new List<int>();
		await foreach (int item in paged.ConfigureAwait(false))
		{
			items.Add(item);
		}

		Assert.Equal([1, 2, 3], items);
		Assert.Throws<ArgumentNullException>(() => ((IAsyncPagedEnumerable<int>)null!).ConfigureAwait(false));
	}

	[Fact]
	public async Task Create_FromAsyncEnumerable_EnumeratesAllItems()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 10);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		var items = new List<int>();
		await foreach (int item in paged)
		{
			items.Add(item);
		}

		Assert.Equal(10, items.Count);
		Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], items);
	}

	[Fact]
	public async Task Create_FromAsyncEnumerable_PaginationIsUnknown()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(1, 5);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(Pagination.Empty, pagination);
		Assert.Equal(0, pagination.PageSize);
		Assert.Equal(0, pagination.CurrentPage);
	}

	[Fact]
	public async Task Create_FromAsyncEnumerable_WithCustomPaginationFactory()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 3);
		var expected = Pagination.Create(10, 1, totalCount: 100);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			source, _ => ValueTask.FromResult(expected));

		Pagination pagination = await paged.GetPaginationAsync();
		Assert.Equal(100, pagination.TotalCount);
		Assert.Equal(10, pagination.PageSize);
	}

	[Fact]
	public async Task Create_FromQueryable_EnumeratesAllItems()
	{
		IQueryable<int> queryable = new[] { 1, 2, 3, 4, 5 }.AsQueryable();
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(queryable);

		var items = new List<int>();
		await foreach (int item in paged)
		{
			items.Add(item);
		}

		Assert.Equal(5, items.Count);
	}

	[Fact]
	public async Task Create_FromQueryable_GetPaginationAsyncReturnsCorrectMetadata()
	{
		IQueryable<int> queryable = new[] { 10, 20, 30, 40, 50 }.AsQueryable();
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			queryable, paginationFactory: ct => ValueTask.FromResult(Pagination.Create(5, 1, totalCount: 5)));

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(5, pagination.TotalCount);
		Assert.Equal(5, pagination.PageSize);
		Assert.Equal(1, pagination.CurrentPage);
	}

	[Fact]
	public async Task Create_FromQueryable_WithSkipTake_ComputesCorrectContinuationToken()
	{
		IQueryable<int> queryable = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }.AsQueryable().Skip(2).Take(3);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(queryable);

		var items = new List<int>();
		await foreach (int item in paged)
		{
			items.Add(item);
		}

		Assert.Equal([3, 4, 5], items);

		Pagination pagination = await paged.GetPaginationAsync();
		Assert.Equal(10, pagination.TotalCount);
		Assert.Equal(3, pagination.PageSize);
		Assert.Equal(1, pagination.CurrentPage);
		Assert.Equal(ContinuationToken.ForOffset(5).Format(), pagination.ContinuationToken);
	}

	[Fact]
	public async Task Create_FromFactory_EnumeratesItems()
	{
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			ct => ValueTask.FromResult(AsyncPagedEnumerable.Create(AsyncEnumerable.Range(0, 4))));

		var items = new List<int>();
		await foreach (int item in paged)
		{
			items.Add(item);
		}

		Assert.Equal(4, items.Count);
	}

	[Fact]
	public async Task Empty_ReturnsNoItems()
	{
		IAsyncPagedEnumerable<int> empty = AsyncPagedEnumerable.Empty<int>();

		var items = new List<int>();
		await foreach (int item in empty)
		{
			items.Add(item);
		}

		Assert.Empty(items);
	}

	[Fact]
	public async Task Empty_WithPagination_ReturnsPaginationOnGetPaginationAsync()
	{
		var pagination = Pagination.Create(20, 1, totalCount: 100);
		IAsyncPagedEnumerable<int> empty = AsyncPagedEnumerable.Empty<int>(pagination);

		Pagination result = await empty.GetPaginationAsync();
		Assert.Equal(100, result.TotalCount);
		Assert.Equal(20, result.PageSize);
	}

	[Fact]
	public void Create_FromAsyncEnumerable_SourceNull_ThrowsArgumentNull()
	{
		IAsyncEnumerable<int> source = null!;
		Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerable.Create(source));
	}

	[Fact]
	public void Create_FromQueryable_SourceNull_ThrowsArgumentNull()
	{
		IQueryable<int> query = null!;
		Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerable.Create(query));
	}

	[Fact]
	public void Create_FromFactory_Null_ThrowsArgumentNull()
	{
		Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<int>>> factory = null!;
		Assert.Throws<ArgumentNullException>(() => AsyncPagedEnumerable.Create(factory));
	}

	[Fact]
	public void Dispose_DoesNotThrow()
	{
		var enumerable = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(AsyncEnumerable.Range(0, 1));
		enumerable.Dispose();
	}

	[Fact]
	public async Task DisposeAsync_DoesNotThrow()
	{
		var enumerable = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(AsyncEnumerable.Range(0, 1));
		await enumerable.DisposeAsync();
	}

	[Fact]
	public async Task GetPaginationAsync_CanBeCalledMultipleTimes_ReturnsSameResult()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(1, 3);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		Pagination first = await paged.GetPaginationAsync();
		Pagination second = await paged.GetPaginationAsync();

		Assert.Equal(first.TotalCount, second.TotalCount);
	}

	[Fact]
	public async Task WithStrategy_ReturnsNewInstanceWithDifferentStrategy()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
		IAsyncPagedEnumerable<int> original = AsyncPagedEnumerable.Create(source, strategy: PaginationStrategy.Manual);
		IAsyncPagedEnumerable<int> changed = original.WithStrategy(PaginationStrategy.ItemAware);

		Assert.NotSame(original, changed);

		var items = new List<int>();
		await foreach (int item in changed)
		{
			items.Add(item);
		}
		Assert.Equal(5, items.Count);
	}

	[Fact]
	public async Task WithStrategy_SameStrategy_ReturnsSameInstance()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 5);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source, strategy: PaginationStrategy.Manual);
		IAsyncPagedEnumerable<int> same = paged.WithStrategy(PaginationStrategy.Manual);

		Assert.Same(paged, same);
	}

	[Fact]
	public async Task EnumerationWithCancellationToken_Cancelled_ThrowsOperationCanceled()
	{
		IAsyncEnumerable<int> source = AsyncEnumerable.Range(0, 100);
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(source);

		using var cts = new CancellationTokenSource();
		cts.Cancel();

		IAsyncPagedEnumerator<int> enumerator = paged.GetAsyncEnumerator(cts.Token);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			while (await enumerator.MoveNextAsync())
			{
			}
		});
	}

	[Fact]
	public async Task Create_FromQueryable_WithAsyncCount_CountsTheNormalizedQueryOnce()
	{
		IQueryable<int> query = Enumerable.Range(1, 10).AsQueryable().Skip(2).Take(3);
		int calls = 0;
		IQueryable<int>? counted = null;

		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			query,
			(normalized, _) =>
			{
				calls++;
				counted = normalized;
				return new ValueTask<long>(normalized.LongCount());
			});

		Pagination first = await sut.GetPaginationAsync();
		Pagination second = await sut.GetPaginationAsync();
		Pagination synchronous = await AsyncPagedEnumerable.Create(query).GetPaginationAsync();

		Assert.Equal(1, calls);
		Assert.Equal(10, counted!.Count());
		Assert.Equal(synchronous, first);
		Assert.Equal(first, second);
		Assert.Equal([3, 4, 5], await sut.ToListAsync());
	}

	[Fact]
	public void Create_FromQueryable_WithNullAsyncCount_ThrowsArgumentNull()
	{
		Func<IQueryable<int>, CancellationToken, ValueTask<long>> totalCountAsync = null!;

		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
			() => AsyncPagedEnumerable.Create(new[] { 1 }.AsQueryable(), totalCountAsync));

		Assert.Equal("totalCountAsync", exception.ParamName);
	}

	[Fact]
	public async Task Create_FromAsyncQueryable_EnumeratesItsAsyncEnumerator_WithTheToken()
	{
		using var cancellation = new CancellationTokenSource();
		var query = new AsyncOnlyQueryable<int>([1, 2, 3]);

		List<int> items = await AsyncPagedEnumerable.Create((IQueryable<int>)query).ToListAsync(cancellation.Token);

		Assert.Equal([1, 2, 3], items);
		Assert.Equal(cancellation.Token, query.EnumeratedWith);
	}

	/// <summary>A query that, as an EF Core query, is enumerated asynchronously; enumerating it synchronously fails.</summary>
	private sealed class AsyncOnlyQueryable<T>(T[] items) : IQueryable<T>, IAsyncEnumerable<T>
	{
		private readonly IQueryable<T> _inner = items.AsQueryable();

		public CancellationToken? EnumeratedWith { get; private set; }

		public Type ElementType => _inner.ElementType;

		public System.Linq.Expressions.Expression Expression => _inner.Expression;

		public IQueryProvider Provider => _inner.Provider;

		public IEnumerator<T> GetEnumerator() => throw new InvalidOperationException("Enumerated synchronously.");

		Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

		public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			EnumeratedWith = cancellationToken;
			return items.ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken);
		}
	}
}
