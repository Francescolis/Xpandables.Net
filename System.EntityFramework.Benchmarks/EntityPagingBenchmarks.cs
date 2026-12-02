using BenchmarkDotNet.Attributes;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace System.EntityFramework.Benchmarks;

/// <summary>
/// One page of an EF Core query with its total: the count then the page, as paging libraries do (X.PagedList, Gridify),
/// against <c>ToAsyncPagedEnumerable()</c> with the pagination asked first (as the HTTP result asks it) or during the
/// enumeration. SQLite in memory measures the work per page, not the network: on a remote database each command saved is
/// also a round trip saved.
/// </summary>
[MemoryDiagnoser]
public class EntityPagingBenchmarks
{
	private SqliteConnection _connection = null!;
	private Shop _shop = null!;

	[Params(20, 200)]
	public int PageSize { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		_connection = new SqliteConnection("DataSource=:memory:");
		_connection.Open();
		_shop = new Shop(new DbContextOptionsBuilder<Shop>().UseSqlite(_connection).Options);
		_shop.Database.EnsureCreated();
		for (int i = 1; i <= 10_000; i++)
		{
			_shop.Orders.Add(new Order { Id = i, Customer = $"customer-{i % 100}", Amount = i * 1.25m, Status = i % 3 == 0 ? "closed" : "open" });
		}

		_shop.SaveChanges();
		_shop.ChangeTracker.Clear();
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_shop.Dispose();
		_connection.Dispose();
	}

	private IQueryable<Order> Open() => _shop.Orders.AsNoTracking().Where(o => o.Status == "open").OrderBy(o => o.Id);

	[Benchmark(Baseline = true)]
	public async Task<int> CountThenPage()
	{
		IQueryable<Order> query = Open();
		int total = await query.CountAsync().ConfigureAwait(false);
		List<Order> page = await query.Skip(PageSize * 3).Take(PageSize).ToListAsync().ConfigureAwait(false);
		return total + page.Count;
	}

	[Benchmark]
	public async Task<int> PaginationFirst()
	{
		await using IAsyncPagedEnumerable<Order> page = Open().Skip(PageSize * 3).Take(PageSize).ToAsyncPagedEnumerable();
		Pagination pagination = await page.GetPaginationAsync().ConfigureAwait(false);
		int count = 0;
		await foreach (Order _ in page.ConfigureAwait(false))
		{
			count++;
		}

		return pagination.TotalCount.GetValueOrDefault() + count;
	}

	[Benchmark]
	public async Task<int> PaginationDuringTheEnumeration()
	{
		await using IAsyncPagedEnumerable<Order> page = Open().Skip(PageSize * 3).Take(PageSize).ToAsyncPagedEnumerable();
		int? total = null;
		int count = 0;
		await foreach (Order _ in page.ConfigureAwait(false))
		{
			total ??= (await page.GetPaginationAsync().ConfigureAwait(false)).TotalCount;
			count++;
		}

		return total.GetValueOrDefault() + count;
	}
}

public sealed class Order
{
	public int Id { get; set; }

	public required string Customer { get; set; }

	public decimal Amount { get; set; }

	public required string Status { get; set; }
}

internal sealed class Shop(DbContextOptions<Shop> options) : DbContext(options)
{
	public DbSet<Order> Orders => Set<Order>();

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		modelBuilder.Entity<Order>().Property(o => o.Id).ValueGeneratedNever();
		modelBuilder.Entity<Order>().HasIndex(o => o.Status);
	}
}
