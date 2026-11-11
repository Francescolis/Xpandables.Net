using System.Data.IntegrationTests.Support;
using System.Globalization;

using Microsoft.EntityFrameworkCore;

namespace System.Data.IntegrationTests;

/// <summary>
/// Keyset paging through Entity Framework Core on a real server: 10 000 rows whose sort key repeats (17 values),
/// read page after page, forward and backward: every row once, in key order, the total on every page, and no empty page
/// after the last full one.
/// </summary>
public abstract class KeysetPagingTests<TFixture>(TFixture db) : IClassFixture<TFixture>
	where TFixture : DatabaseFixture
{
	private const int RowCount = 10_000;
	private const int PageSize = 250;

	protected TFixture Db { get; } = db;

	protected abstract void UseProvider(DbContextOptionsBuilder<KeysetContext> options, string connectionString);

	[Fact]
	public async Task Forward_ReadsEveryRowOnce_InKeyOrder()
	{
		await SeedAsync();
		CursorOptions<KeysetRow> cursor = CursorOptions.For<KeysetRow>().WithKey(r => r.Group, r => r.Group).ThenBy(r => r.Id, r => r.Id).Build();

		(List<int> ids, int pages, List<int?> totals) = await ReadAllAsync(cursor);

		Assert.Equal(Enumerable.Range(1, RowCount).OrderBy(id => id % 17).ThenBy(id => id), ids);
		Assert.Equal(RowCount / PageSize, pages);
		Assert.All(totals, total => Assert.Equal(RowCount, total));
	}

	[Fact]
	public async Task Backward_ReadsEveryRowOnce_InReverseKeyOrder()
	{
		await SeedAsync();
		CursorOptions<KeysetRow> cursor = CursorOptions.For<KeysetRow>().WithKey(r => r.Group, r => r.Group).ThenBy(r => r.Id, r => r.Id).Backward().Build();

		(List<int> ids, int pages, _) = await ReadAllAsync(cursor);

		Assert.Equal(Enumerable.Range(1, RowCount).OrderByDescending(id => id % 17).ThenByDescending(id => id), ids);
		Assert.Equal(RowCount / PageSize, pages);
	}

	private async Task<(List<int> Ids, int Pages, List<int?> Totals)> ReadAllAsync(CursorOptions<KeysetRow> cursor)
	{
		List<int> ids = [];
		List<int?> totals = [];
		int pages = 0;
		string? token = null;
		do
		{
			await using KeysetContext context = CreateContext();
			IAsyncPagedEnumerable<KeysetRow> page = context.Rows.Take(PageSize)
				.ToAsyncPagedEnumerable(cursor.WithAppliedToken(cursor.ParseToken(token)));
			await foreach (KeysetRow row in page)
			{
				ids.Add(row.Id);
			}

			Pagination pagination = await page.GetPaginationAsync();
			totals.Add(pagination.TotalCount);
			token = pagination.ContinuationToken;
			pages++;
			Assert.True(pages <= (RowCount / PageSize) + 1, "the pages never end");
		}
		while (token is not null);

		return (ids, pages, totals);
	}

	private async Task SeedAsync()
	{
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("KeysetRows", $"CREATE TABLE {q("KeysetRows")} ({q("Id")} {Db.Ddl.Int} NOT NULL PRIMARY KEY, {q("Group")} {Db.Ddl.Int} NOT NULL)");
		for (int start = 1; start <= RowCount; start += 1000)
		{
			string values = string.Join(", ", Enumerable.Range(start, 1000).Select(id => string.Create(CultureInfo.InvariantCulture, $"({id}, {id % 17})")));
			await Db.ExecuteAsync($"INSERT INTO {q("KeysetRows")} ({q("Id")}, {q("Group")}) VALUES {values}");
		}
	}

	private KeysetContext CreateContext()
	{
		DbContextOptionsBuilder<KeysetContext> options = new();
		UseProvider(options, Db.FullConnectionString);
		return new KeysetContext(options.Options);
	}
}

public sealed class KeysetRow
{
	public int Id { get; set; }

	public int Group { get; set; }
}

public sealed class KeysetContext(DbContextOptions<KeysetContext> options) : DbContext(options)
{
	public DbSet<KeysetRow> Rows => Set<KeysetRow>();

	protected override void OnModelCreating(ModelBuilder modelBuilder) =>
		modelBuilder.Entity<KeysetRow>(row =>
		{
			row.ToTable("KeysetRows");
			row.HasKey(r => r.Id);
			row.Property(r => r.Id).ValueGeneratedNever();
		});
}

public sealed class SqlServerKeysetPagingTests(SqlServerFixture db) : KeysetPagingTests<SqlServerFixture>(db)
{
	protected override void UseProvider(DbContextOptionsBuilder<KeysetContext> options, string connectionString) =>
		options.UseSqlServer(connectionString);
}

public sealed class PostgreSqlKeysetPagingTests(PostgreSqlFixture db) : KeysetPagingTests<PostgreSqlFixture>(db)
{
	protected override void UseProvider(DbContextOptionsBuilder<KeysetContext> options, string connectionString) =>
		options.UseNpgsql(connectionString);
}
