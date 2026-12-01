using System.Data.IntegrationTests.Support;
using System.Globalization;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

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

		(List<int> ids, int pages, List<int?> totals) = await ReadAllAsync(cursor);

		Assert.Equal(Enumerable.Range(1, RowCount).OrderByDescending(id => id % 17).ThenByDescending(id => id), ids);
		Assert.Equal(RowCount / PageSize, pages);
		Assert.All(totals, total => Assert.Equal(RowCount, total));
	}

	private async Task<(List<int> Ids, int Pages, List<int?> Totals)> ReadAllAsync(CursorOptions<KeysetRow> cursor)
	{
		List<int> ids = [];
		List<int?> totals = [];
		int pages = 0;
		string? token = null;
		do
		{
			List<string> commands = [];
			await using KeysetContext context = CreateContext(commands);
			IAsyncPagedEnumerable<KeysetRow> page = context.Rows.Take(PageSize)
				.ToAsyncPagedEnumerable(cursor.WithAppliedToken(cursor.ParseToken(token)));
			int rows = 0;
			await foreach (KeysetRow row in page)
			{
				ids.Add(row.Id);
				rows++;
			}

			Assert.Equal(PageSize, rows);

			Pagination pagination = await page.GetPaginationAsync();
			AssertRunsOnServer(commands, firstPage: token is null);
			totals.Add(pagination.TotalCount);
			token = pagination.ContinuationToken;
			pages++;
			Assert.True(pages <= (RowCount / PageSize) + 1, "the pages never end");
		}
		while (token is not null);

		return (ids, pages, totals);
	}

	// One command reads the page and its total (EF Core inlines the count): it carries the provider's row limit, the count,
	// and after the first page the keyset WHERE.
	private static void AssertRunsOnServer(List<string> commands, bool firstPage)
	{
		string page = Assert.Single(commands);
		Assert.Matches(@"TOP\(|FETCH NEXT|LIMIT", page);
		Assert.Contains("COUNT", page, StringComparison.OrdinalIgnoreCase);
		if (!firstPage)
		{
			Assert.Contains("WHERE", page, StringComparison.Ordinal);
		}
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

	private KeysetContext CreateContext(List<string> commands)
	{
		DbContextOptionsBuilder<KeysetContext> options = new();
		options.LogTo(commands.Add, [RelationalEventId.CommandExecuted], LogLevel.Information);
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

// The PostgreSQL variant (PostgreSqlKeysetPagingTests, options.UseNpgsql) is out until Npgsql.EntityFrameworkCore.PostgreSQL
// ships 11.0.0: its release candidate pins Microsoft.EntityFrameworkCore to 11.0.0-rc.3 exactly, which NuGet cannot
// reconcile with EF Core 11.0.0 (NU1107). See docs/superpowers/pending-adjustments.md.
