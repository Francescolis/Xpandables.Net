using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Benchmarks.SqlServer;

/// <summary>
/// Reads on SQL Server: each process through <see cref="IDataRepository{TData}"/> (a scope per operation, as a request
/// runs) against the minimal <see cref="SqlClient"/> work (a pooled connection, one command, ordinal reads).
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class SqlServerReadBenchmarks
{
	internal const string Columns = "Id, CustomerId, Reference, Amount, Status, CreatedOn, UpdatedOn, Note";

	private static readonly CompiledDataQuery<Order, Guid, Order> ByKey =
		DataQuery.Compile<Order, Guid, Order>(args => DataQuery.For<Order>().Where(o => o.Id == args.Value).Build());

	private static readonly CompiledDataQuery<Order, int, OrderSummary> PageOfCustomer =
		DataQuery.Compile<Order, int, OrderSummary>(args => DataQuery.For<Order>()
			.Where(o => o.CustomerId == args.Value)
			.OrderBy(o => o.CreatedOn)
			.Take(20)
			.Select(o => new OrderSummary(o.Id, o.Reference, o.Amount)));

	private readonly SqlServerDatabase _database = new();
	private ServiceProvider _provider = null!;
	private Guid[] _ids = null!;
	private int _next;

	[GlobalSetup]
	public async Task SetupAsync()
	{
		_ids = await _database.CreateAsync().ConfigureAwait(false);
		_provider = _database.CreateProvider();
		Func<Task>[] library = [RepositoryByKeyAsync, RepositoryByKeyCompiledAsync, RepositoryPageAsync, RepositoryPageCompiledAsync, RepositoryAllAsync, RepositoryCountAsync];
		foreach (Func<Task> operation in library)
		{
			Console.WriteLine($"// {operation.Method.Name}: {await _database.Commands.CountAsync(operation).ConfigureAwait(false)} command(s)");
		}
	}

	[GlobalCleanup]
	public Task CleanupAsync() => _provider.DisposeAsync().AsTask();

	private Guid NextId() => _ids[_next++ % _ids.Length];

	private int NextCustomer() => _next++ % 50;

	[BenchmarkCategory("ByKey"), Benchmark(Baseline = true)]
	public async Task<Order?> RawByKeyAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new($"SELECT {Columns} FROM dbo.Orders WHERE Id = @id", connection);
		_ = command.Parameters.AddWithValue("@id", NextId());
		await using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
		return await reader.ReadAsync().ConfigureAwait(false) ? ReadOrder(reader) : null;
	}

	[BenchmarkCategory("ByKey"), Benchmark]
	public async Task<Order?> RepositoryByKeyAsync()
	{
		Guid id = NextId();
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.QueryFirstOrDefaultAsync(DataQuery.For<Order>().Where(o => o.Id == id).Build()).ConfigureAwait(false);
	}

	[BenchmarkCategory("ByKey"), Benchmark]
	public async Task<Order?> RepositoryByKeyCompiledAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.QueryFirstOrDefaultAsync(ByKey.Bind(NextId())).ConfigureAwait(false);
	}

	[BenchmarkCategory("Page"), Benchmark(Baseline = true)]
	public async Task<int> RawPageAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new("SELECT TOP (20) Id, Reference, Amount FROM dbo.Orders WHERE CustomerId = @c ORDER BY CreatedOn", connection);
		_ = command.Parameters.AddWithValue("@c", NextCustomer());
		await using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
		int count = 0;
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			_ = new OrderSummary(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2));
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Page"), Benchmark]
	public async Task<int> RepositoryPageAsync()
	{
		int customer = NextCustomer();
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		int count = 0;
		await foreach (OrderSummary _ in scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.QueryAsync(DataQuery.For<Order>()
				.Where(o => o.CustomerId == customer)
				.OrderBy(o => o.CreatedOn)
				.Take(20)
				.Select(o => new OrderSummary(o.Id, o.Reference, o.Amount)))
			.ConfigureAwait(false))
		{
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Page"), Benchmark]
	public async Task<int> RepositoryPageCompiledAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		int count = 0;
		await foreach (OrderSummary _ in scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.QueryAsync(PageOfCustomer.Bind(NextCustomer())).ConfigureAwait(false))
		{
			count++;
		}

		return count;
	}

	[BenchmarkCategory("All"), Benchmark(Baseline = true)]
	public async Task<int> RawAllAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new($"SELECT {Columns} FROM dbo.Orders", connection);
		await using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
		int count = 0;
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			_ = ReadOrder(reader);
			count++;
		}

		return count;
	}

	[BenchmarkCategory("All"), Benchmark]
	public async Task<int> RepositoryAllAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		int count = 0;
		await foreach (Order _ in scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.QueryAsync(DataQuery.For<Order>().Build()).ConfigureAwait(false))
		{
			count++;
		}

		return count;
	}

	[BenchmarkCategory("Count"), Benchmark(Baseline = true)]
	public async Task<long> RawCountAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new("SELECT COUNT_BIG(*) FROM dbo.Orders WHERE Status = @s", connection);
		_ = command.Parameters.AddWithValue("@s", "OPEN");
		return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
	}

	[BenchmarkCategory("Count"), Benchmark]
	public async Task<long> RepositoryCountAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.CountAsync(DataQuery.For<Order>().Where(o => o.Status == "OPEN").Build()).ConfigureAwait(false);
	}

	internal static Order ReadOrder(SqlDataReader reader) => new()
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
}
