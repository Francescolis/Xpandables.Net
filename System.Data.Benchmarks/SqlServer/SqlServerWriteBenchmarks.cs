using System.Globalization;
using System.Text;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Benchmarks.SqlServer;

/// <summary>
/// Writes on SQL Server: each process through <see cref="IDataRepository{TData}"/> and <see cref="IDataUnitOfWork"/> (a
/// scope per operation) against the same statement written by hand on <see cref="SqlClient"/>, with the same columns
/// bound as parameters.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class SqlServerWriteBenchmarks
{
	private const int Batch = 100;
	private const string InsertColumns = "Id, CustomerId, Reference, Amount, Status, CreatedOn, UpdatedOn, Note";
	private static readonly DateTime Now = new(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc);

	private readonly SqlServerDatabase _database = new();
	private ServiceProvider _provider = null!;
	private Order[] _orders = null!;
	private int _next;

	[GlobalSetup]
	public async Task SetupAsync()
	{
		Guid[] ids = await _database.CreateAsync().ConfigureAwait(false);
		_orders = [.. ids.Select((id, i) => new Order
		{
			Id = id,
			CustomerId = (i + 1) % 50,
			Reference = $"REF-{i + 1}",
			Amount = i + 1,
			Status = "OPEN",
			CreatedOn = Now,
		})];
		_provider = _database.CreateProvider();
		Func<Task>[] library = [RepositoryInsertOneAsync, RepositoryInsertBatchAsync, RepositoryInsertIdentityAsync, RepositoryUpdateByKeyAsync,
			RepositoryUpdateEntityAsync, RepositoryDeleteByKeyAsync, UnitOfWorkTransactionAsync];
		foreach (Func<Task> operation in library)
		{
			Console.WriteLine($"// {operation.Method.Name}: {await _database.Commands.CountAsync(operation).ConfigureAwait(false)} command(s)");
		}
	}

	[GlobalCleanup]
	public Task CleanupAsync() => _provider.DisposeAsync().AsTask();

	private Order NextOrder() => _orders[_next++ % _orders.Length];

	private static Order NewOrder(int i) => new()
	{
		Id = Guid.CreateVersion7(),
		CustomerId = i % 50,
		Reference = "REF-NEW",
		Amount = 10m,
		Status = "OPEN",
		CreatedOn = Now,
	};

	[BenchmarkCategory("InsertOne"), Benchmark(Baseline = true)]
	public async Task<int> RawInsertOneAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new($"INSERT INTO dbo.Orders ({InsertColumns}) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)", connection);
		AddOrder(command, NewOrder(0), "");
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	/// <summary>The same row with its null columns written as <c>NULL</c> rather than bound.</summary>
	[BenchmarkCategory("InsertOne"), Benchmark]
	public async Task<int> RawInsertOneNullsInlineAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new($"INSERT INTO dbo.Orders ({InsertColumns}) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, NULL, NULL)", connection);
		AddOrderValues(command, NewOrder(0), "");
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("InsertOne"), Benchmark]
	public async Task<int> RepositoryInsertOneAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>().InsertAsync(NewOrder(0)).ConfigureAwait(false);
	}

	[BenchmarkCategory("InsertBatch"), Benchmark(Baseline = true)]
	public async Task<int> RawInsertBatchAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = connection.CreateCommand();
		var sql = new StringBuilder($"INSERT INTO dbo.Orders ({InsertColumns}) VALUES ");
		for (int i = 0; i < Batch; i++)
		{
			string r = i.ToString(CultureInfo.InvariantCulture);
			_ = sql.Append(i == 0 ? "(" : ", (")
				.Append(CultureInfo.InvariantCulture, $"@p0_{r}, @p1_{r}, @p2_{r}, @p3_{r}, @p4_{r}, @p5_{r}, @p6_{r}, @p7_{r})");
			AddOrder(command, NewOrder(i), "_" + r);
		}

		command.CommandText = sql.ToString();
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	/// <summary>The same rows with their null columns written as <c>NULL</c> rather than bound.</summary>
	[BenchmarkCategory("InsertBatch"), Benchmark]
	public async Task<int> RawInsertBatchNullsInlineAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = connection.CreateCommand();
		var sql = new StringBuilder($"INSERT INTO dbo.Orders ({InsertColumns}) VALUES ");
		for (int i = 0; i < Batch; i++)
		{
			string r = i.ToString(CultureInfo.InvariantCulture);
			_ = sql.Append(i == 0 ? "(" : ", (")
				.Append(CultureInfo.InvariantCulture, $"@p0_{r}, @p1_{r}, @p2_{r}, @p3_{r}, @p4_{r}, @p5_{r}, NULL, NULL)");
			AddOrderValues(command, NewOrder(i), "_" + r);
		}

		command.CommandText = sql.ToString();
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("InsertBatch"), Benchmark]
	public async Task<int> RepositoryInsertBatchAsync()
	{
		var orders = new Order[Batch];
		for (int i = 0; i < orders.Length; i++)
		{
			orders[i] = NewOrder(i);
		}

		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>().InsertAsync(orders).ConfigureAwait(false);
	}

	[BenchmarkCategory("InsertIdentity"), Benchmark(Baseline = true)]
	public async Task<int> RawInsertIdentityAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new("INSERT INTO dbo.OrderLog (OrderId, Message, CreatedOn) OUTPUT INSERTED.Id VALUES (@o, @m, @c)", connection);
		_ = command.Parameters.AddWithValue("@o", NextOrder().Id);
		_ = command.Parameters.AddWithValue("@m", "shipped");
		_ = command.Parameters.AddWithValue("@c", Now);
		return (int)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
	}

	[BenchmarkCategory("InsertIdentity"), Benchmark]
	public async Task<int> RepositoryInsertIdentityAsync()
	{
		var log = new OrderLog { OrderId = NextOrder().Id, Message = "shipped", CreatedOn = Now };
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<OrderLog>>().InsertAsync<int>(log).ConfigureAwait(false);
	}

	[BenchmarkCategory("UpdateByKey"), Benchmark(Baseline = true)]
	public async Task<int> RawUpdateByKeyAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new("UPDATE dbo.Orders SET Status = @s, UpdatedOn = @u WHERE Id = @id", connection);
		_ = command.Parameters.AddWithValue("@s", "CLOSED");
		_ = command.Parameters.AddWithValue("@u", Now);
		_ = command.Parameters.AddWithValue("@id", NextOrder().Id);
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("UpdateByKey"), Benchmark]
	public async Task<int> RepositoryUpdateByKeyAsync()
	{
		Guid id = NextOrder().Id;
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>().UpdateAsync(
			DataQuery.For<Order>().Where(o => o.Id == id).Build(),
			DataUpdater.For<Order>().SetProperty(o => o.Status, "CLOSED").SetProperty(o => o.UpdatedOn, (DateTime?)Now)).ConfigureAwait(false);
	}

	[BenchmarkCategory("UpdateEntity"), Benchmark(Baseline = true)]
	public async Task<int> RawUpdateEntityAsync()
	{
		Order order = NextOrder();
		order.Amount++;
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new(
			"UPDATE dbo.Orders SET CustomerId = @p1, Reference = @p2, Amount = @p3, Status = @p4, CreatedOn = @p5, UpdatedOn = @p6, Note = @p7 WHERE Id = @p0",
			connection);
		AddOrder(command, order, "");
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("UpdateEntity"), Benchmark]
	public async Task RepositoryUpdateEntityAsync()
	{
		Order order = NextOrder();
		order.Amount++;
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>().UpdateAsync(order).ConfigureAwait(false);
	}

	/// <summary>A key that matches no row: both sides send the statement, neither removes a row.</summary>
	[BenchmarkCategory("DeleteByKey"), Benchmark(Baseline = true)]
	public async Task<int> RawDeleteByKeyAsync()
	{
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlCommand command = new("DELETE FROM dbo.Orders WHERE Id = @id", connection);
		_ = command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
		return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("DeleteByKey"), Benchmark]
	public async Task<int> RepositoryDeleteByKeyAsync()
	{
		Guid id = Guid.CreateVersion7();
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataRepository<Order>>()
			.DeleteAsync(DataQuery.For<Order>().Where(o => o.Id == id).Build()).ConfigureAwait(false);
	}

	/// <summary>A transaction holding one insert and one update, committed.</summary>
	[BenchmarkCategory("Transaction"), Benchmark(Baseline = true)]
	public async Task RawTransactionAsync()
	{
		Order order = NextOrder();
		await using SqlConnection connection = await _database.OpenAsync().ConfigureAwait(false);
		await using SqlTransaction transaction = (SqlTransaction)await connection.BeginTransactionAsync().ConfigureAwait(false);
		await using (SqlCommand insert = new("INSERT INTO dbo.OrderLog (OrderId, Message, CreatedOn) VALUES (@o, @m, @c)", connection, transaction))
		{
			_ = insert.Parameters.AddWithValue("@o", order.Id);
			_ = insert.Parameters.AddWithValue("@m", "closed");
			_ = insert.Parameters.AddWithValue("@c", Now);
			_ = await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		await using (SqlCommand update = new("UPDATE dbo.Orders SET Status = @s WHERE Id = @id", connection, transaction))
		{
			_ = update.Parameters.AddWithValue("@s", "CLOSED");
			_ = update.Parameters.AddWithValue("@id", order.Id);
			_ = await update.ExecuteNonQueryAsync().ConfigureAwait(false);
		}

		await transaction.CommitAsync().ConfigureAwait(false);
	}

	[BenchmarkCategory("Transaction"), Benchmark]
	public async Task UnitOfWorkTransactionAsync()
	{
		Guid id = NextOrder().Id;
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync().ConfigureAwait(false);
		_ = await unitOfWork.GetRepository<OrderLog>()
			.InsertAsync(new OrderLog { OrderId = id, Message = "closed", CreatedOn = Now }).ConfigureAwait(false);
		_ = await unitOfWork.GetRepository<Order>().UpdateAsync(
			DataQuery.For<Order>().Where(o => o.Id == id).Build(),
			DataUpdater.For<Order>().SetProperty(o => o.Status, "CLOSED")).ConfigureAwait(false);
		await transaction.CommitAsync().ConfigureAwait(false);
	}

	// The non-null columns of a new order: the two last ones are null.
	private static void AddOrderValues(SqlCommand command, Order order, string suffix)
	{
		_ = command.Parameters.AddWithValue("@p0" + suffix, order.Id);
		_ = command.Parameters.AddWithValue("@p1" + suffix, order.CustomerId);
		_ = command.Parameters.AddWithValue("@p2" + suffix, order.Reference);
		_ = command.Parameters.AddWithValue("@p3" + suffix, order.Amount);
		_ = command.Parameters.AddWithValue("@p4" + suffix, order.Status);
		_ = command.Parameters.AddWithValue("@p5" + suffix, order.CreatedOn);
	}

	private static void AddOrder(SqlCommand command, Order order, string suffix)
	{
		_ = command.Parameters.AddWithValue("@p0" + suffix, order.Id);
		_ = command.Parameters.AddWithValue("@p1" + suffix, order.CustomerId);
		_ = command.Parameters.AddWithValue("@p2" + suffix, order.Reference);
		_ = command.Parameters.AddWithValue("@p3" + suffix, order.Amount);
		_ = command.Parameters.AddWithValue("@p4" + suffix, order.Status);
		_ = command.Parameters.AddWithValue("@p5" + suffix, order.CreatedOn);
		_ = command.Parameters.AddWithValue("@p6" + suffix, (object?)order.UpdatedOn ?? DBNull.Value);
		_ = command.Parameters.AddWithValue("@p7" + suffix, (object?)order.Note ?? DBNull.Value);
	}
}
