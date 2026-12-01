using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace System.EntityFramework.Tests;

/// <summary>The Entity Framework overload with <see cref="PaginationOptions"/> (spec D4): counted with LongCountAsync, or not at all.</summary>
public sealed class AsyncPagedOptionsTests
{
	[Fact]
	public async Task WithOptions_CountsWithLongCountAsync_OrSkipsTheTotal()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" }, new Order { KeyId = 3, Name = "c" });
		using ShopContext context = Shop.Create(connection);

		Pagination counted = await context.Orders.OrderBy(o => o.KeyId).Take(2)
			.ToAsyncPagedEnumerable(null, new PaginationOptions())
			.GetPaginationAsync();
		Pagination skipped = await context.Orders.OrderBy(o => o.KeyId).Take(2)
			.ToAsyncPagedEnumerable(null, new PaginationOptions { SkipTotal = true })
			.GetPaginationAsync();

		Assert.Equal(3, counted.TotalCount);
		Assert.Null(skipped.TotalCount);
		Assert.Equal(ContinuationToken.ForOffset(2).Format(), skipped.ContinuationToken);
	}

	[Fact] // EF Core's own operators keep the rows: the page is seen through them, above it and between its Skip and Take
	public async Task EntityFrameworkOperators_AroundThePage_KeepThePage()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" }, new Order { KeyId = 3, Name = "c" });
		using ShopContext context = Shop.Create(connection);

		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId)
			.Skip(1).AsNoTracking().IgnoreQueryFilters().Take(1).TagWith("page")
			.ToAsyncPagedEnumerable(null, new PaginationOptions());
		Pagination pagination = await page.GetPaginationAsync();

		Assert.Equal(["b"], (await page.ToListAsync()).Select(o => o.Name));
		Assert.Equal((1, 2, (int?)3), (pagination.PageSize, pagination.CurrentPage, pagination.TotalCount));
		Assert.Equal(ContinuationToken.ForOffset(2).Format(), pagination.ContinuationToken);
	}

	[Fact]
	public async Task WithOptions_SignsTheTokenWithTheProtector()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" }, new Order { KeyId = 3, Name = "c" });
		using ShopContext context = Shop.Create(connection);
		var protector = new HmacCursorTokenProtector(new byte[32]);

		Pagination pagination = await context.Orders.OrderBy(o => o.KeyId).Take(2)
			.ToAsyncPagedEnumerable(null, new PaginationOptions { Protector = protector })
			.GetPaginationAsync();

		Assert.Equal(2, ContinuationToken.Parse(pagination.ContinuationToken!, protector).Offset);
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(pagination.ContinuationToken!));
	}

	[Fact]
	public async Task WithOptions_PagesAKeysetQuery_CountedAsynchronously_WithASignedToken()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var counts = new EntityPagingTests.CountRecorder();
		using ShopContext context = EntityPagingTests.Seeded(connection, counts);
		var protector = new HmacCursorTokenProtector(new byte[32]);
		var options = new PaginationOptions { Protector = protector };
		CursorOptions<Order> cursor = CursorOptions.Create<Order, int>(order => order.KeyId, order => order.KeyId);

		IAsyncPagedEnumerable<Order> first = context.Orders.Take(2)
			.ToAsyncPagedEnumerable(cursor.WithAppliedToken(null), options);
		Pagination firstPagination = await first.GetPaginationAsync();
		List<Order> firstRows = await first.ToListAsync();
		ContinuationToken? token = cursor.ParseToken(firstPagination.ContinuationToken, protector);
		List<Order> secondRows = await context.Orders.Take(2)
			.ToAsyncPagedEnumerable(cursor.WithAppliedToken(token), options)
			.ToListAsync();

		Assert.Equal(3, firstPagination.TotalCount);
		Assert.Equal(["a", "b"], firstRows.Select(order => order.Name));
		Assert.Equal(["c"], secondRows.Select(order => order.Name));
		Assert.NotNull(token);
		Assert.Throws<CursorTokenException>(() => cursor.ParseToken(firstPagination.ContinuationToken));
		Assert.True(counts.Async >= 1);
		Assert.Equal(0, counts.Sync);
	}

	[Fact]
	public void WithOptions_RejectsNullOptions() =>
		Assert.Throws<ArgumentNullException>(() => Enumerable.Empty<Order>().AsQueryable().ToAsyncPagedEnumerable(null, null!));
}
