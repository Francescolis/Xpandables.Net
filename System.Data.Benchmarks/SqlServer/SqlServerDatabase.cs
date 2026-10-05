using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Benchmarks.SqlServer;

/// <summary>
/// The benchmark database on the SQL Server named by <c>XNET_BENCH_SQLSERVER</c> (started by
/// <c>.superpowers/sdd/data-benchmarks/bench.sh</c>): the tables are recreated and seeded with <see cref="SeededOrders"/>
/// orders (50 customers) by each benchmark class. Durability is delayed, so writes measure the statement, not the disk.
/// </summary>
internal sealed class SqlServerDatabase
{
	public const int SeededOrders = 1000;

	public SqlServerDatabase()
	{
		string server = Environment.GetEnvironmentVariable("XNET_BENCH_SQLSERVER")
			?? throw new InvalidOperationException("XNET_BENCH_SQLSERVER is not set: run .superpowers/sdd/data-benchmarks/bench.sh.");
		Master = server;
		ConnectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = "XDataBench" }.ConnectionString;
	}

	private string Master { get; }

	public string ConnectionString { get; }

	/// <summary>Counts the commands the repositories send.</summary>
	public CommandCounter Commands { get; } = new();

	public async Task<Guid[]> CreateAsync()
	{
		await using (var master = new SqlConnection(Master))
		{
			await master.OpenAsync().ConfigureAwait(false);
			await ExecuteAsync(master, "IF DB_ID('XDataBench') IS NULL CREATE DATABASE XDataBench").ConfigureAwait(false);

			// A commit does not wait for the log flush: the container's disk would otherwise make every write cost
			// milliseconds on both sides and hide the library's own work.
			await ExecuteAsync(master, "ALTER DATABASE XDataBench SET DELAYED_DURABILITY = FORCED").ConfigureAwait(false);
		}

		await using SqlConnection connection = await OpenAsync().ConfigureAwait(false);
		await ExecuteAsync(connection, """
			DROP TABLE IF EXISTS dbo.Orders;
			DROP TABLE IF EXISTS dbo.OrderLog;
			CREATE TABLE dbo.Orders (
				Id uniqueidentifier NOT NULL PRIMARY KEY,
				CustomerId int NOT NULL,
				Reference nvarchar(32) NOT NULL,
				Amount decimal(18, 2) NOT NULL,
				Status nvarchar(16) NOT NULL,
				CreatedOn datetime2 NOT NULL,
				UpdatedOn datetime2 NULL,
				Note nvarchar(200) NULL);
			CREATE INDEX IX_Orders_Customer ON dbo.Orders (CustomerId, CreatedOn);
			CREATE TABLE dbo.OrderLog (
				Id int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
				OrderId uniqueidentifier NOT NULL,
				Message nvarchar(200) NOT NULL,
				CreatedOn datetime2 NOT NULL);
			WITH n AS (SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
			INSERT INTO dbo.Orders (Id, CustomerId, Reference, Amount, Status, CreatedOn, UpdatedOn, Note)
			SELECT NEWID(), i % 50, CONCAT('REF-', i), CAST(i AS decimal(18, 2)), CASE WHEN i % 2 = 0 THEN N'OPEN' ELSE N'CLOSED' END,
				DATEADD(minute, i, '2026-01-01'), NULL, NULL FROM n;
			""").ConfigureAwait(false);

		await using SqlCommand ids = new("SELECT Id FROM dbo.Orders ORDER BY CreatedOn", connection);
		await using SqlDataReader reader = await ids.ExecuteReaderAsync().ConfigureAwait(false);
		var keys = new List<Guid>(SeededOrders);
		while (await reader.ReadAsync().ConfigureAwait(false))
		{
			keys.Add(reader.GetGuid(0));
		}

		return [.. keys];
	}

	public async Task<SqlConnection> OpenAsync()
	{
		var connection = new SqlConnection(ConnectionString);
		await connection.OpenAsync().ConfigureAwait(false);
		return connection;
	}

	public ServiceProvider CreateProvider()
	{
		IServiceCollection services = new ServiceCollection()
			.AddSingleton(Commands)
			.AddXData(data => data
				.UseDataSource(SqlClientFactory.Instance.CreateDataSource(ConnectionString), SqlDialect.SqlServer)
				.AddRepository<Order>()
				.AddRepository<OrderLog>()
				.AddInterceptor<CountingInterceptor>());
		return services.BuildServiceProvider();
	}

	private static async Task ExecuteAsync(SqlConnection connection, string sql)
	{
		await using SqlCommand command = new(sql, connection);
		_ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}
}

internal sealed class CommandCounter
{
	private int _count;

	public int Count => Volatile.Read(ref _count);

	public void Add() => Interlocked.Increment(ref _count);

	/// <summary>Runs <paramref name="operation"/> and returns how many commands it sent.</summary>
	public async Task<int> CountAsync(Func<Task> operation)
	{
		int before = Count;
		await operation().ConfigureAwait(false);
		return Count - before;
	}
}

internal sealed class CountingInterceptor(CommandCounter counter) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
	{
		counter.Add();
		return default;
	}

	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}
