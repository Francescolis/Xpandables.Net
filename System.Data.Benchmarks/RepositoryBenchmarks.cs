using BenchmarkDotNet.Attributes;

namespace System.Data.Benchmarks;

/// <summary>
/// The repository's paths end to end — SQL building, parameter binding, reading and mapping — over
/// <see cref="FakeDataSource"/>, whose reader boxes like a real provider's. The database round trip is excluded;
/// what is measured is the library's own work per call.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class RepositoryBenchmarks
{
	private const int RowCount = 1000;

	private static readonly decimal MinPrice = 10m;
	private static readonly int[] Categories = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

	private readonly DataSqlServiceAccessor _accessor = new(new PostgreDataSqlBuilder(), new DataSqlMapper());
	private readonly Product _product = new() { Id = 1, Name = "one", Price = 1m, IsActive = true, CategoryId = 3, CreatedAt = DateTime.UtcNow };
	private FakeDataSource _dataSource = null!;
	private DataConnectionScope _scope = null!;
	private DataRepository<Product> _repository = null!;

	[GlobalSetup]
	public void Setup()
	{
		_dataSource = new FakeDataSource(RowCount);
		_scope = new DataConnectionScope(_dataSource, SqlDialect.PostgreSql);
		_repository = new DataRepository<Product>(_scope, _accessor);
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_repository.Dispose();
		_scope.Dispose();
		_dataSource.Dispose();
	}

	[Benchmark(Description = "Query 1 000 entities")]
	public Task<int> Query_Entities() =>
		CountAsync(_repository.QueryAsync(DataQuery.For<Product>().Where(p => p.IsActive).Select(p => p)));

	[Benchmark(Description = "Query 1 000 rows: server projection")]
	public Task<int> Query_ServerProjection() =>
		CountAsync(_repository.QueryAsync(DataQuery.For<Product>().Where(p => p.Price > MinPrice).Select(p => new ProductDto(p.Id, p.Name, p.Price))));

	[Benchmark(Description = "Query 1 000 rows: client projection, query rebuilt per call")]
	public Task<int> Query_ClientProjection() =>
		CountAsync(_repository.QueryAsync(DataQuery.For<Product>().Where(p => p.IsActive).Select(p => new ProductDto(p.Id, Normalize(p.Name), p.Price))));

	[Benchmark(Description = "First")]
	public Task<Product> Query_First() =>
		_repository.QueryFirstAsync(DataQuery.For<Product>().Where(p => p.CategoryId == 3).OrderBy(p => p.Id).Select(p => p));

	[Benchmark(Description = "Page of 20 + total")]
	public async Task<int?> Query_Paged()
	{
		IAsyncPagedEnumerable<ProductDto> paged = _repository.QueryPagedAsync(
			DataQuery.For<Product>().Where(p => p.IsActive).OrderBy(p => p.Name).Page(2, 20).Select(p => new ProductDto(p.Id, p.Name, p.Price)));
		_ = await CountAsync(paged).ConfigureAwait(false);
		return (await paged.GetPaginationAsync().ConfigureAwait(false)).TotalCount;
	}

	[Benchmark(Description = "Query with IN over 10 values")]
	public Task<int> Query_InList() =>
		CountAsync(_repository.QueryAsync(DataQuery.For<Product>().Where(p => Categories.Contains(p.CategoryId)).Select(p => p.Id)));

	[Benchmark(Description = "Insert one entity")]
	public Task<int> Insert() => _repository.InsertAsync(_product);

	[Benchmark(Description = "Update two columns")]
	public Task<int> Update() =>
		_repository.UpdateAsync(
			DataQuery.For<Product>().Where(p => p.Id == 1).Build(),
			DataUpdater.For<Product>().SetProperty(p => p.Price, 2m).SetProperty(p => p.IsActive, false));

	private static string Normalize(string name) => name.ToUpperInvariant();

	private static async Task<int> CountAsync<T>(IAsyncEnumerable<T> source)
	{
		int count = 0;
		await foreach (T _ in source.ConfigureAwait(false))
		{
			count++;
		}

		return count;
	}
}
