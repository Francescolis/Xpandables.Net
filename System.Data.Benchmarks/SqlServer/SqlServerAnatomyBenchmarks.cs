using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Benchmarks.SqlServer;

/// <summary>
/// The parts of a repository operation on SQL Server, timed one by one: the rows of one reader mapped by hand, by the
/// library's mapper and through the repository; a command repeated in one scope (no scope per operation); and the work
/// done without the database (scope and repository, SQL building, parameter binding).
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class SqlServerAnatomyBenchmarks
{
	private const int Repeats = 10;

	private static readonly CompiledDataQuery<Order, Guid, Order> ByKey =
		DataQuery.Compile<Order, Guid, Order>(args => DataQuery.For<Order>().Where(o => o.Id == args.Value).Build());

	private static readonly DataQuery<Order, Order> All = DataQuery.For<Order>().Build();

	private readonly SqlServerDatabase _database = new();
	private readonly MsDataSqlBuilder _builder = new();
	private readonly DataSqlMapper _mapper = new();
	private ServiceProvider _provider = null!;
	private Guid[] _ids = null!;
	private Order[] _batch = null!;
	private SqlQueryResult _insert;
	private DataTable _rows = null!;
	private int _next;

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_ids = await _database.CreateAsync().ConfigureAwait(false);
		_provider = _database.CreateProvider();
		_batch = [.. Enumerable.Range(0, 100).Select(i => new Order
		{
			Id = Guid.CreateVersion7(), CustomerId = i % 50, Reference = "REF-NEW", Amount = 10m, Status = "OPEN", CreatedOn = DateTime.UtcNow,
		})];
		_insert = _builder.BuildInsert(_batch[0]);

		_rows = new DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
		_rows.Columns.Add("Id", typeof(Guid));
		_rows.Columns.Add("CustomerId", typeof(int));
		_rows.Columns.Add("Reference", typeof(string));
		_rows.Columns.Add("Amount", typeof(decimal));
		_rows.Columns.Add("Status", typeof(string));
		_rows.Columns.Add("CreatedOn", typeof(DateTime));
		_rows.Columns.Add("UpdatedOn", typeof(DateTime));
		_rows.Columns.Add("Note", typeof(string));
		for (int i = 0; i < 1000; i++)
		{
			_ = _rows.Rows.Add(Guid.CreateVersion7(), i % 50, "REF-" + i, (decimal)i, "OPEN", DateTime.UtcNow, DBNull.Value, DBNull.Value);
		}
	}

	[GlobalCleanup]
	public Task CleanupAsync() => _provider.DisposeAsync().AsTask();

	private Guid NextId() => _ids[_next++ % _ids.Length];

	// ---- 1000 rows of one reader -----------------------------------------------------------

	[BenchmarkCategory("Rows"), Benchmark(Baseline = true)]
	public async Task<int> RowsReadByHandAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new($"SELECT {SqlServerReadBenchmarks.Columns} FROM dbo.Orders", connection);
		await using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
		int count = 0;
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			_ = SqlServerReadBenchmarks.ReadOrder(reader);
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Rows"), Benchmark]
	public async Task<int> RowsMappedByTheLibraryMapperAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new($"SELECT {SqlServerReadBenchmarks.Columns} FROM dbo.Orders", connection);
		await using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
		int count = 0;
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			_ = _mapper.MapToResult(All, reader);
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Rows"), Benchmark]
	public async Task<int> RowsThroughTheRepositoryAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		int count = 0;
		await foreach (Order _ in scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>().QueryAsync(All).ConfigureAwait(false))
		{
			count++;
		}

		return count;
	}

	// ---- 1000 rows of an in-memory reader: the mapping alone, without the network -----------

	[BenchmarkCategory("Map"), Benchmark(Baseline = true)]
	public int MapRowsByHand()
	{
		using DataTableReader reader = _rows.CreateDataReader();
		int count = 0;
		while (reader.Read())
		{
			_ = new Order
			{
				Id = reader.GetGuid(0),
				CustomerId = reader.GetInt32(1),
				Reference = reader.GetString(2),
				Amount = reader.GetDecimal(3),
				Status = reader.GetString(4),
				CreatedOn = reader.GetDateTime(5),
				UpdatedOn = reader.IsDBNull(6) ? null : reader.GetDateTime(6),
				Note = reader.IsDBNull(7) ? null : reader.GetString(7),
			};
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Map"), Benchmark]
	public int MapRowsByTheLibraryMapper()
	{
		using DataTableReader reader = _rows.CreateDataReader();
		int count = 0;
		while (reader.Read())
		{
			_ = _mapper.MapToResult(All, reader);
			count++;
		}

		return count;
	}

	// ---- A command repeated on one connection / in one scope -----------------------------

	[BenchmarkCategory("Command"), Benchmark(Baseline = true, OperationsPerInvoke = Repeats)]
	public async Task RawByKeyOnOneConnectionAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		for (int i = 0; i < Repeats; i++)
		{
			await using SqlCommand command = new($"SELECT {SqlServerReadBenchmarks.Columns} FROM dbo.Orders WHERE Id = @id", connection);
			_ = command.Parameters.AddWithValue("@id", NextId());
			await using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
			_ = await reader.ReadAsync().ConfigureAwait(false) ? SqlServerReadBenchmarks.ReadOrder(reader) : null;
		}
	}

	[BenchmarkCategory("Command"), Benchmark(OperationsPerInvoke = Repeats)]
	public async Task RepositoryByKeyInOneScopeAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IDataRepository<Order> orders = scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>();
		for (int i = 0; i < Repeats; i++)
		{
			_ = await orders.QueryFirstOrDefaultAsync(ByKey.Bind(NextId())).ConfigureAwait(false);
		}
	}

	// ---- Without the database --------------------------------------------------------------

	[BenchmarkCategory("Scope"), Benchmark]
	public async Task ScopeAndRepositoryAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		_ = scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>();
	}

	[BenchmarkCategory("Build"), Benchmark]
	public SqlQueryResult BuildSelectByKey()
	{
		Guid id = NextId();
		return _builder.BuildSelect(DataQuery.For<Order>().Where(o => o.Id == id).Build());
	}

	[BenchmarkCategory("Build"), Benchmark]
	public SqlQueryResult BuildSelectByKeyCompiled() => _builder.BuildSelect(ByKey.Bind(NextId()));

	[BenchmarkCategory("Build"), Benchmark]
	public SqlQueryResult BuildUpdateByKey()
	{
		Guid id = NextId();
		return _builder.BuildUpdate(
			DataQuery.For<Order>().Where(o => o.Id == id).Build(),
			DataUpdater.For<Order>().SetProperty(o => o.Status, "CLOSED").SetProperty(o => o.UpdatedOn, (DateTime?)DateTime.UtcNow));
	}

	[BenchmarkCategory("Build"), Benchmark]
	public SqlQueryResult BuildInsertOne() => _builder.BuildInsert(_batch[0]);

	[BenchmarkCategory("Build"), Benchmark]
	public SqlQueryResult BuildInsertBatchOfHundred() => _builder.BuildInsertBatch(_batch);

	[BenchmarkCategory("Bind"), Benchmark(Baseline = true)]
	public int BindEightParametersByHand()
	{
		using var command = new SqlCommand();
		Order order = _batch[0];
		_ = command.Parameters.AddWithValue("@p0", order.Id);
		_ = command.Parameters.AddWithValue("@p1", order.CustomerId);
		_ = command.Parameters.AddWithValue("@p2", order.Reference);
		_ = command.Parameters.AddWithValue("@p3", order.Amount);
		_ = command.Parameters.AddWithValue("@p4", order.Status);
		_ = command.Parameters.AddWithValue("@p5", order.CreatedOn);
		_ = command.Parameters.AddWithValue("@p6", DBNull.Value);
		_ = command.Parameters.AddWithValue("@p7", DBNull.Value);
		return command.Parameters.Count;
	}

	[BenchmarkCategory("Bind"), Benchmark]
	public int BindEightParametersByTheLibrary()
	{
		using var command = new SqlCommand();
		_insert.ApplyParameters(command, SqlDialect.SqlServer);
		return command.Parameters.Count;
	}
}
