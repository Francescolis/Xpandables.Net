using System.Data.Common;

using BenchmarkDotNet.Attributes;

namespace System.Data.Benchmarks;

/// <summary>
/// The mapper's per-row API (<see cref="IDataSqlMapper.MapToResult{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader)"/>)
/// over a provider-like reader, whose <see cref="DbDataReader.GetValue"/> boxes on every call.
/// </summary>
[MemoryDiagnoser]
[MediumRunJob]
public class MapPerRowBenchmarks
{
	private const int RowCount = 100;

	private readonly DataSqlMapper _mapper = new();
	private readonly DataQuery<Product, Product> _identity = DataQuery.For<Product>().Where(p => p.IsActive).Build();
	private readonly DataQuery<Product, ProductDto> _server = DataQuery.For<Product>().Select(p => new ProductDto(p.Id, p.Name, p.Price));
	private FakeDataSource _dataSource = null!;
	private DbConnection _connection = null!;

	[GlobalSetup]
	public void Setup()
	{
		_dataSource = new FakeDataSource(RowCount);
		_connection = _dataSource.OpenConnection();
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_connection.Dispose();
		_dataSource.Dispose();
	}

	[Benchmark(Description = "Per row, provider reader: identity (entity)")]
	public int Identity() => MapAll(_identity);

	[Benchmark(Description = "Per row, provider reader: server projection")]
	public int ServerProjection() => MapAll(_server);

	private int MapAll<TResult>(IDataQuery<Product, TResult> query)
	{
		using DbCommand command = _connection.CreateCommand();
		using DbDataReader reader = command.ExecuteReader();
		int count = 0;
		while (reader.Read())
		{
			_ = _mapper.MapToResult(query, reader);
			count++;
		}

		return count;
	}
}
