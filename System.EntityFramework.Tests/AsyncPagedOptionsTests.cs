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
	public void WithOptions_RejectsNullOptions() =>
		Assert.Throws<ArgumentNullException>(() => Enumerable.Empty<Order>().AsQueryable().ToAsyncPagedEnumerable(null, null!));
}
