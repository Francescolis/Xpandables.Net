using System.Collections.Concurrent;
using System.Data.Common;

using Npgsql;

using Testcontainers.PostgreSql;

using static System.Data.Tests.DataConnectionLeaseTests;

namespace System.Data.Tests;

/// <summary>A disposable PostgreSQL server with the lease tests' table, behind a pool of four connections.</summary>
public sealed class PostgreSqlDataFixture : IAsyncLifetime
{
	public const int PoolSize = 4;

	private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

	public NpgsqlDataSource DataSource { get; private set; } = null!;

	public async Task InitializeAsync()
	{
		await _container.StartAsync();
		DataSource = NpgsqlDataSource.Create($"{_container.GetConnectionString()};Maximum Pool Size={PoolSize};Timeout=5");
		await ExecuteAsync("""CREATE TABLE "LeaseItems" ("Id" SERIAL PRIMARY KEY, "Name" TEXT NOT NULL, "Quantity" INTEGER NOT NULL)""");
	}

	public async Task DisposeAsync()
	{
		await DataSource.DisposeAsync();
		await _container.DisposeAsync();
	}

	public async Task ExecuteAsync(string sql)
	{
		await using NpgsqlCommand command = DataSource.CreateCommand(sql);
		_ = await command.ExecuteNonQueryAsync();
	}
}

/// <summary>
/// Leases on a real server: concurrency a single connection could not serve, a pool smaller than the concurrency,
/// and the paged count batched with the rows inside a transaction.
/// </summary>
public sealed class DataConnectionPostgreSqlTests(PostgreSqlDataFixture database) : IClassFixture<PostgreSqlDataFixture>, IAsyncLifetime
{
	private readonly RecordingInterceptor _interceptor = new();

	private DataRepository<LeaseItem> CreateRepository(IDataConnectionScope scope) =>
		new(scope, new DataSqlServiceAccessor(new PostgreDataSqlBuilder(), new DataSqlMapper()), _interceptor);

	public async Task InitializeAsync()
	{
		await database.ExecuteAsync("""TRUNCATE "LeaseItems" RESTART IDENTITY""");
		await database.ExecuteAsync("""INSERT INTO "LeaseItems" ("Name", "Quantity") SELECT 'item-' || i, i FROM generate_series(0, 4) AS i""");
	}

	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task WhenAll_OutsideATransaction_RunsOnMoreConnectionsThanThePoolHasAtOnce()
	{
		await using DataConnectionScope scope = new(database.DataSource, SqlDialect.PostgreSql);
		await using DataRepository<LeaseItem> repository = CreateRepository(scope);

		// Four times the pool: each command returns its connection, so the others wait for one instead of failing.
		long[] counts = await Task.WhenAll(Enumerable.Range(0, PostgreSqlDataFixture.PoolSize * 4)
			.Select(_ => Task.Run(() => repository.CountAsync(AllItems()))));

		Assert.All(counts, count => Assert.Equal(5, count));
	}

	[Fact]
	public async Task AReaderAndACount_OutsideATransaction_RunTogether()
	{
		await using DataConnectionScope scope = new(database.DataSource, SqlDialect.PostgreSql);
		await using DataRepository<LeaseItem> repository = CreateRepository(scope);

		int read = 0;
		await foreach (LeaseItem item in repository.QueryAsync(AllItems()))
		{
			// On one connection PostgreSQL rejects a command while a reader is open.
			Assert.Equal(5, await repository.CountAsync(AllItems()));
			read++;
		}

		Assert.Equal(5, read);
	}

	[Fact]
	public async Task ConcurrentCommands_InsideATransaction_FailLoudly()
	{
		await using DataConnectionScope scope = new(database.DataSource, SqlDialect.PostgreSql);
		await using DataRepository<LeaseItem> repository = CreateRepository(scope);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		await using (DataConnectionLease held = await scope.LeaseAsync())
		{
			Task<long>[] counts = [.. Enumerable.Range(0, 8).Select(_ => Task.Run(() => repository.CountAsync(AllItems())))];

			InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.WhenAll(counts));
			Assert.Contains("transaction", exception.Message, StringComparison.OrdinalIgnoreCase);
			Assert.All(counts, count => Assert.True(count.IsFaulted));
		}

		// Once the connection is free again, the transaction goes on.
		Assert.Equal(5, await repository.CountAsync(AllItems()));
		await transaction.CommitAsync();
	}

	[Fact]
	public async Task PagedTotal_OutsideATransaction_IsCountedOnItsOwnLease()
	{
		await using DataConnectionScope scope = new(database.DataSource, SqlDialect.PostgreSql);
		await using DataRepository<LeaseItem> repository = CreateRepository(scope);

		IAsyncPagedEnumerable<string> paged = repository.QueryPagedAsync(
			DataQuery.For<LeaseItem>().OrderBy(i => i.Id).Take(2).Select(i => i.Name));

		await using IAsyncEnumerator<string> reader = paged.GetAsyncEnumerator();
		Assert.True(await reader.MoveNextAsync());

		Assert.Equal(5, (await paged.GetPaginationAsync()).TotalCount);
	}

	[Fact]
	public async Task PagedTotal_InsideATransaction_ComesInOneBatchWithTheRows()
	{
		await using DataConnectionScope scope = new(database.DataSource, SqlDialect.PostgreSql);
		await using DataRepository<LeaseItem> repository = CreateRepository(scope);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();
		await repository.InsertAsync(new LeaseItem { Name = "in-transaction", Quantity = 9 });
		_interceptor.Commands.Clear();

		IAsyncPagedEnumerable<string> paged = repository.QueryPagedAsync(
			DataQuery.For<LeaseItem>().Where(i => i.Quantity >= 0).OrderBy(i => i.Id).Take(2).Select(i => i.Name));

		List<string> names = [];
		await foreach (string name in paged)
		{
			names.Add(name);
			Assert.Equal(6, (await paged.GetPaginationAsync()).TotalCount);
		}

		Assert.Equal(["item-0", "item-1"], names);
		string batch = Assert.Single(_interceptor.Commands);
		Assert.Contains("COUNT", batch, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("LIMIT", batch, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task ACompiledQuery_TakesASetOfAnySizeAsOneArray()
	{
		CompiledDataQuery<LeaseItem, int[], LeaseItem> byIds = DataQuery.Compile<LeaseItem, int[], LeaseItem>(args =>
			DataQuery.For<LeaseItem>().Where(i => args.Value.Contains(i.Id)).OrderBy(i => i.Id).Select(i => i));

		await using DataConnectionScope scope = new(database.DataSource, SqlDialect.PostgreSql);
		await using DataRepository<LeaseItem> repository = CreateRepository(scope);

		List<string> two = [];
		await foreach (LeaseItem item in repository.QueryAsync(byIds.Bind([2, 4])))
		{
			two.Add(item.Name);
		}

		List<string> none = [];
		await foreach (LeaseItem item in repository.QueryAsync(byIds.Bind([])))
		{
			none.Add(item.Name);
		}

		Assert.Equal(["item-1", "item-3"], two);
		Assert.Empty(none);
	}

	private sealed class RecordingInterceptor : DataCommandInterceptor
	{
		public ConcurrentQueue<string> Commands { get; } = new();

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Commands.Enqueue(context.CommandText);
			return ValueTask.CompletedTask;
		}
	}
}
