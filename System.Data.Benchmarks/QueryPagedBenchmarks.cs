using System.ComponentModel.DataAnnotations.Schema;

using BenchmarkDotNet.Attributes;

using Microsoft.Data.Sqlite;

namespace System.Data.Benchmarks;

/// <summary>
/// One page of an ADO.NET query with its total (<c>QueryPagedAsync</c>, SQLite in memory, 10,000 rows): the pagination asked
/// before the enumeration (as the HTTP result asks it), after it, or during it. SQLite in memory measures the work per page,
/// not the network: on a remote database each command saved is also a round trip saved.
/// </summary>
[MemoryDiagnoser]
public class QueryPagedBenchmarks
{
	private SqliteConnection _connection = null!;
	private DataConnectionScope _scope = null!;
	private DataRepository<PagedItem> _items = null!;

	[Params(20, 200)]
	public int PageSize { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		_connection = new SqliteConnection("Data Source=:memory:");
		_connection.Open();
		using (SqliteCommand create = _connection.CreateCommand())
		{
			create.CommandText = "CREATE TABLE PagedItems (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Status TEXT NOT NULL); CREATE INDEX IX_Status ON PagedItems (Status);";
			_ = create.ExecuteNonQuery();
		}

		using (SqliteTransaction transaction = _connection.BeginTransaction())
		using (SqliteCommand insert = _connection.CreateCommand())
		{
			insert.Transaction = transaction;
			insert.CommandText = "INSERT INTO PagedItems (Id, Name, Status) VALUES ($id, $name, $status)";
			SqliteParameter id = insert.Parameters.Add("$id", SqliteType.Integer);
			SqliteParameter name = insert.Parameters.Add("$name", SqliteType.Text);
			SqliteParameter status = insert.Parameters.Add("$status", SqliteType.Text);
			for (int i = 1; i <= 10_000; i++)
			{
				id.Value = i;
				name.Value = $"item-{i}";
				status.Value = i % 3 == 0 ? "closed" : "open";
				_ = insert.ExecuteNonQuery();
			}

			transaction.Commit();
		}

		_scope = new DataConnectionScope(_connection, SqlDialect.SQLite);
		_items = new DataRepository<PagedItem>(_scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_scope.Dispose();
		_connection.Dispose();
	}

	private IDataQuery<PagedItem, PagedItem> Page() =>
		DataQuery.For<PagedItem>().Where(i => i.Status == "open").OrderBy(i => i.Id).Skip(PageSize * 3).Take(PageSize).Build();

	[Benchmark(Baseline = true)]
	public async Task<int> PaginationFirst()
	{
		await using IAsyncPagedEnumerable<PagedItem> page = _items.QueryPagedAsync(Page());
		Pagination pagination = await page.GetPaginationAsync().ConfigureAwait(false);
		int count = 0;
		await foreach (PagedItem _ in page.ConfigureAwait(false))
		{
			count++;
		}

		return pagination.TotalCount.GetValueOrDefault() + count;
	}

	[Benchmark]
	public async Task<int> PaginationAfterTheEnumeration()
	{
		await using IAsyncPagedEnumerable<PagedItem> page = _items.QueryPagedAsync(Page());
		int count = 0;
		await foreach (PagedItem _ in page.ConfigureAwait(false))
		{
			count++;
		}

		return (await page.GetPaginationAsync().ConfigureAwait(false)).TotalCount.GetValueOrDefault() + count;
	}

	[Benchmark]
	public async Task<int> PaginationDuringTheEnumeration()
	{
		await using IAsyncPagedEnumerable<PagedItem> page = _items.QueryPagedAsync(Page());
		int? total = null;
		int count = 0;
		await foreach (PagedItem _ in page.ConfigureAwait(false))
		{
			total ??= (await page.GetPaginationAsync().ConfigureAwait(false)).TotalCount;
			count++;
		}

		return total.GetValueOrDefault() + count;
	}
}

[Table("PagedItems")]
[DataRecord]
public sealed class PagedItem
{
	public int Id { get; set; }

	public string Name { get; set; } = string.Empty;

	public string Status { get; set; } = string.Empty;
}
