using System.Data.Common;
using System.Globalization;

using BenchmarkDotNet.Attributes;

namespace System.Data.Benchmarks;

/// <summary>
/// Measures the per-call cost of the query pipeline, excluding the database round-trip:
/// building the query, translating it to SQL, and materialising rows.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class QueryBenchmarks
{
	private const int RowCount = 100;

	private readonly MsDataSqlBuilder _builder = new();
	private readonly DataSqlMapper _mapper = new();

	private DataQuery<Product, ProductDto> _serverQuery = null!;
	private DataQuery<Product, ProductDto> _clientQuery = null!;
	private DataQuery<Product, Product> _identityQuery = null!;
	private DataTable _table = null!;

	private static readonly CompiledDataQuery<Product, decimal, int, int, int, ProductDto> CompiledServer =
		DataQuery.Compile<Product, decimal, int, int, int, ProductDto>(args =>
			DataQuery.For<Product>()
				.Where(p => p.IsActive && p.Price > args.Value1 && p.CategoryId == args.Value2)
				.OrderBy(p => p.Name)
				.Page(args.Value3, args.Value4)
				.Select(p => new ProductDto(p.Id, p.Name, p.Price)));

	private static readonly CompiledDataQuery<Product, ProductFilter, ProductDto> CompiledTyped =
		DataQuery.Compile<Product, ProductFilter, ProductDto>(args =>
			DataQuery.For<Product>()
				.Where(p => p.IsActive && p.Price > args.MinPrice && p.CategoryId == args.CategoryId)
				.OrderBy(p => p.Name)
				.Page(args.PageIndex, args.PageSize)
				.Select(p => new ProductDto(p.Id, p.Name, p.Price)));

	private static readonly CompiledDataQuery<Product, ProductFilterGenerated, ProductDto> CompiledGenerated =
		DataQuery.Compile<Product, ProductFilterGenerated, ProductDto>(args =>
			DataQuery.For<Product>()
				.Where(p => p.IsActive && p.Price > args.MinPrice && p.CategoryId == args.CategoryId)
				.OrderBy(p => p.Name)
				.Page(args.PageIndex, args.PageSize)
				.Select(p => new ProductDto(p.Id, p.Name, p.Price)));

	private static readonly CompiledDataQuery<Product, decimal, int, ProductDto> CompiledClient =
		DataQuery.Compile<Product, decimal, int, ProductDto>(args =>
			DataQuery.For<Product>()
				.Where(p => p.IsActive && p.Price > args.Value1 && p.CategoryId == args.Value2)
				.OrderBy(p => p.Name)
				.Page(2, 20)
				.Select(p => new ProductDto(p.Id, Normalize(p.Name), p.Price)));

	private static readonly decimal MinPrice = 10m;
	private static readonly int CategoryId = 3;

	[GlobalSetup]
	public void Setup()
	{
		_serverQuery = BuildServerQuery();
		_clientQuery = BuildClientQuery();
		_identityQuery = DataQuery.For<Product>().Where(p => p.IsActive).Build();

		_table = new DataTable { Locale = CultureInfo.InvariantCulture };
		_table.Columns.Add("Id", typeof(int));
		_table.Columns.Add("Name", typeof(string));
		_table.Columns.Add("Price", typeof(decimal));
		_table.Columns.Add("IsActive", typeof(bool));
		_table.Columns.Add("CategoryId", typeof(int));
		_table.Columns.Add("CreatedAt", typeof(DateTime));
		for (int i = 0; i < RowCount; i++)
		{
			_table.Rows.Add(i, $"Product {i}", 10m + i, true, 3, DateTime.UtcNow);
		}
	}

	private static DataQuery<Product, ProductDto> BuildServerQuery() =>
		DataQuery.For<Product>()
			.Where(p => p.IsActive && p.Price > MinPrice && p.CategoryId == CategoryId)
			.OrderBy(p => p.Name)
			.Page(2, 20)
			.Select(p => new ProductDto(p.Id, p.Name, p.Price));

	private static DataQuery<Product, ProductDto> BuildClientQuery() =>
		DataQuery.For<Product>()
			.Where(p => p.IsActive && p.Price > MinPrice && p.CategoryId == CategoryId)
			.OrderBy(p => p.Name)
			.Page(2, 20)
			// A user method is not translatable, so the selector is evaluated client-side.
			.Select(p => new ProductDto(p.Id, Normalize(p.Name), p.Price));

	private static string Normalize(string name) => name.ToUpperInvariant();

	// ---- Builder ---------------------------------------------------------------------------

	[Benchmark(Description = "Builder: For().Where().OrderBy().Page().Select()")]
	public DataQuery<Product, ProductDto> Builder_Only() => BuildServerQuery();

	// ---- SQL translation -------------------------------------------------------------------

	[Benchmark(Description = "BuildSelect: pre-built query")]
	public SqlQueryResult BuildSelect_PreBuilt() => _builder.BuildSelect(_serverQuery);

	[Benchmark(Description = "BuildSelect: build + translate")]
	public SqlQueryResult BuildSelect_FromScratch() => _builder.BuildSelect(BuildServerQuery());

	[Benchmark(Description = "BuildCount: pre-built query")]
	public SqlQueryResult BuildCount_PreBuilt() => _builder.BuildCount(_serverQuery);

	// ---- UPDATE ----------------------------------------------------------------------------

	private static readonly CompiledDataQuery<Product, int, Product> CompiledCategory =
		DataQuery.Compile<Product, int, Product>(args =>
			DataQuery.For<Product>().Where(p => p.IsActive && p.CategoryId == args.Value).Build());

	private static readonly CompiledDataUpdate<Product, int, decimal> CompiledReprice =
		DataUpdater.Compile<Product, int, decimal>(args => (
			DataQuery.For<Product>().Where(p => p.IsActive && p.CategoryId == args.Value1).Build(),
			DataUpdater.For<Product>()
				.SetProperty(p => p.Price, p => p.Price * args.Value2)
				.SetProperty(p => p.CreatedAt, p => p.CreatedAt)));

	[Benchmark(Description = "BuildUpdate: query and updater built per call")]
	public SqlQueryResult BuildUpdate_PerCall() => _builder.BuildUpdate(
		DataQuery.For<Product>().Where(p => p.IsActive && p.CategoryId == CategoryId).Build(),
		DataUpdater.For<Product>().SetProperty(p => p.Price, p => p.Price * 1.1m).SetProperty(p => p.CreatedAt, p => p.CreatedAt));

	[Benchmark(Description = "BuildUpdate: compiled query + updater built per call")]
	public SqlQueryResult BuildUpdate_CompiledQuery() =>
		((IBoundDataQuery<Product, Product>)CompiledCategory.Bind(CategoryId)).BuildUpdate(
			_builder, DataUpdater.For<Product>().SetProperty(p => p.Price, p => p.Price * 1.1m).SetProperty(p => p.CreatedAt, p => p.CreatedAt));

	[Benchmark(Description = "Compiled update: Bind(2 args) + BuildUpdate")]
	public SqlQueryResult BuildUpdate_CompiledUpdate() => CompiledReprice.Bind(CategoryId, 1.1m).BuildUpdate(_builder);

	[Benchmark(Description = "Compiled: Bind(4 args incl. paging) + BuildSelect")]
	public SqlQueryResult BuildSelect_Compiled() => CompiledServer.Bind(MinPrice, CategoryId, 2, 20).BuildSelect(_builder);

	[Benchmark(Description = "Compiled: Bind(ProductFilter record) + BuildSelect")]
	public SqlQueryResult BuildSelect_CompiledTyped() =>
		CompiledTyped.Bind(new ProductFilter(MinPrice, CategoryId, 2, 20)).BuildSelect(_builder);

	[Benchmark(Description = "Compiled: Bind([DataQueryArgs] generated record) + BuildSelect")]
	public SqlQueryResult BuildSelect_CompiledGenerated() =>
		CompiledGenerated.Bind(new ProductFilterGenerated(MinPrice, CategoryId, 2, 20)).BuildSelect(_builder);

	// ---- Materialisation (100 rows, one reader per call as in QueryAsync) ---------------------

	[Benchmark(Description = "Map 100 rows: identity (entity)")]
	public int Map_Identity() => MapAll(_identityQuery);

	[Benchmark(Description = "Map 100 rows: server-side projection")]
	public int Map_ServerProjection() => MapAll(_serverQuery);

	[Benchmark(Description = "Map 100 rows: client-side projection, query rebuilt per call")]
	public int Map_ClientProjection() => MapAll(BuildClientQuery());

	[Benchmark(Description = "Map 100 rows: client-side projection, static query instance")]
	public int Map_ClientProjection_Static() => MapAll(_clientQuery);

	[Benchmark(Description = "Map 100 rows: client-side projection, compiled query")]
	public int Map_ClientProjection_Compiled() => MapAll(CompiledClient.Bind(MinPrice, CategoryId));

	private int MapAll<TResult>(IDataQuery<Product, TResult> query)
	{
		using DbDataReader reader = _table.CreateDataReader();
		int count = 0;
		while (reader.Read())
		{
			_ = _mapper.MapToResult(query, reader);
			count++;
		}

		return count;
	}
}
