using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using BenchmarkDotNet.Attributes;

using Npgsql;

using Testcontainers.PostgreSql;

namespace System.Data.Benchmarks;

/// <summary>
/// Concurrent requests against a real PostgreSQL server behind a pool smaller than the concurrency: each request
/// reads rows, does some work that is not the database's (an HTTP call, say), then counts. A scope pinned to one
/// connection for the request — what every scope did before 10.1 — keeps a pool slot through that work; a scope
/// that leases a connection per command gives it back between commands.
/// </summary>
/// <remarks>
/// <para>Needs Docker. Run with <c>dotnet run -c Release -- --filter *ConnectionLease*</c>.</para>
/// <para>Npgsql resets a connection returned to its pool (<c>DISCARD ALL</c>, sent with the next command). A lease per
/// command pays that reset per command rather than per request, which shows when a request does nothing but
/// database work on a saturated pool; add <c>No Reset On Close=true</c> to the connection string to measure without
/// it.</para>
/// </remarks>
[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 15)]
public class ConnectionLeaseBenchmarks
{
	private const int Requests = 64;

	private static readonly DataQuery<LeaseRow, LeaseRow> Rows =
		DataQuery.For<LeaseRow>().Where(r => r.Quantity > 0).OrderBy(r => r.Id).Take(20).Select(r => r);

	private readonly DataSqlServiceAccessor _accessor = new(new PostgreDataSqlBuilder(), new DataSqlMapper());
	private PostgreSqlContainer _container = null!;
	private NpgsqlDataSource _dataSource = null!;

	/// <summary>Gets or sets the time each request spends outside the database between its two commands.</summary>
	[Params(0, 20)]
	public int OtherWorkMs { get; set; }

	/// <summary>Gets or sets the size of the connection pool: below the concurrency, or equal to it.</summary>
	[Params(8, 64)]
	public int PoolSize { get; set; }

	[GlobalSetup]
	public async Task StartAsync()
	{
		_container = new PostgreSqlBuilder("postgres:17-alpine").Build();
		await _container.StartAsync().ConfigureAwait(false);
		_dataSource = NpgsqlDataSource.Create($"{_container.GetConnectionString()};Maximum Pool Size={PoolSize};Timeout=60");

		await using NpgsqlCommand command = _dataSource.CreateCommand(
			"""
			CREATE TABLE "LeaseRows" ("Id" SERIAL PRIMARY KEY, "Name" TEXT NOT NULL, "Quantity" INTEGER NOT NULL);
			INSERT INTO "LeaseRows" ("Name", "Quantity") SELECT 'row-' || i, i FROM generate_series(1, 200) AS i;
			""");
		_ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	[GlobalCleanup]
	public async Task StopAsync()
	{
		await _dataSource.DisposeAsync().ConfigureAwait(false);
		await _container.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark(Baseline = true, Description = "Pinned per request (10.0)")]
	public Task PinnedPerRequest() => RunAsync(pinConnection: true);

	[Benchmark(Description = "Leased per command (10.1)")]
	public Task LeasedPerCommand() => RunAsync(pinConnection: false);

	private Task RunAsync(bool pinConnection)
	{
		var requests = new Task[Requests];
		for (int i = 0; i < requests.Length; i++)
		{
			requests[i] = Task.Run(() => RequestAsync(pinConnection));
		}

		return Task.WhenAll(requests);
	}

	private async Task RequestAsync(bool pinConnection)
	{
		await using DataConnectionScope scope = new(_dataSource, SqlDialect.PostgreSql, pinConnection);
		await using DataRepository<LeaseRow> repository = new(scope, _accessor);

		await foreach (LeaseRow _ in repository.QueryAsync(Rows).ConfigureAwait(false))
		{
		}

		if (OtherWorkMs > 0)
		{
			await Task.Delay(OtherWorkMs).ConfigureAwait(false);
		}

		_ = await repository.CountAsync(Rows).ConfigureAwait(false);
	}
}

[Table("LeaseRows")]
public sealed class LeaseRow
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Name { get; set; } = string.Empty;

	public int Quantity { get; set; }
}
