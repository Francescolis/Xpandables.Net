using System.Collections.Generic;
using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace System.EntityFramework.Tests;

/// <summary>Paging an EF Core query counts its rows with the provider, asynchronously and cancellably.</summary>
public sealed class EntityPagingTests
{
	internal static ShopContext Seeded(SqliteConnection connection, CountRecorder counts)
	{
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" }, new Order { KeyId = 3, Name = "c" });
		return new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).AddInterceptors(counts).Options);
	}

	[Fact]
	public async Task ToAsyncPagedEnumerable_CountsWithTheProvider_Asynchronously()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var counts = new CountRecorder();
		using ShopContext context = Seeded(connection, counts);

		IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(order => order.KeyId).Skip(1).Take(1).ToAsyncPagedEnumerable();
		Pagination pagination = await page.GetPaginationAsync();
		List<Order> rows = await page.ToListAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal(["b"], rows.Select(order => order.Name));
		Assert.True(counts.Async >= 1);
		Assert.Equal(0, counts.Sync);
	}

	[Fact]
	public async Task ToAsyncPagedEnumerable_WithAStrategy_CountsAsynchronously()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var counts = new CountRecorder();
		using ShopContext context = Seeded(connection, counts);

		Pagination pagination = await context.Orders.OrderBy(order => order.KeyId).Take(2)
			.ToAsyncPagedEnumerable(PaginationStrategy.Manual).GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.True(counts.Async >= 1);
		Assert.Equal(0, counts.Sync);
	}

	[Fact]
	public async Task ToAsyncPagedEnumerable_WithCursorOptions_CountsAsynchronously()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var counts = new CountRecorder();
		using ShopContext context = Seeded(connection, counts);
		CursorOptions<Order> cursor = CursorOptions.Create<Order, int>(order => order.KeyId, order => order.KeyId);

		Pagination byCursor = await context.Orders.OrderBy(order => order.KeyId).Take(2)
			.ToAsyncPagedEnumerable(cursor).GetPaginationAsync();
		Pagination byNamedCursor = await context.Orders.OrderBy(order => order.KeyId).Take(2)
			.ToAsyncPagedEnumerable(cursorOptions: cursor).GetPaginationAsync();
		Pagination byCursorAndStrategy = await context.Orders.OrderBy(order => order.KeyId).Take(2)
			.ToAsyncPagedEnumerable(cursor, PaginationStrategy.Manual).GetPaginationAsync();
		Pagination byNamedCursorAndStrategy = await context.Orders.OrderBy(order => order.KeyId).Take(2)
			.ToAsyncPagedEnumerable(cursorOptions: cursor, PaginationStrategy.Manual).GetPaginationAsync();
#if false // CS0121: both arguments named also match (strategy = Manual, cursorOptions = null) of System.Collections.Generic
		_ = context.Orders.Take(2).ToAsyncPagedEnumerable(cursorOptions: cursor, strategy: PaginationStrategy.Manual);
#endif

		Assert.Equal(
			(3, 3, 3, 3),
			(byCursor.TotalCount, byNamedCursor.TotalCount, byCursorAndStrategy.TotalCount, byNamedCursorAndStrategy.TotalCount));
		Assert.True(counts.Async >= 4);
		Assert.Equal(0, counts.Sync);
	}

	[Fact]
	public async Task ToAsyncPagedEnumerable_OnABareDbSet_CountsAsynchronously()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var counts = new CountRecorder();
		using ShopContext context = Seeded(connection, counts);

		Pagination pagination = await context.Orders.ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.True(counts.Async >= 1);
		Assert.Equal(0, counts.Sync);
	}

	[Fact] // a null cursor with a strategy is named: a bare null is ambiguous with (paginationFactory, strategy)
	public async Task ToAsyncPagedEnumerable_WithANamedNullCursorAndAStrategy_CountsAsynchronously()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var counts = new CountRecorder();
		using ShopContext context = Seeded(connection, counts);

		Pagination pagination = await context.Orders.Take(2)
			.ToAsyncPagedEnumerable(cursorOptions: null, PaginationStrategy.Manual).GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.True(counts.Async >= 1);
		Assert.Equal(0, counts.Sync);
	}

	[Fact]
	public async Task ToAsyncPagedEnumerable_OverAnInMemoryQuery_Counts()
	{
		IQueryable<Order> orders = new[] { new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" } }.AsQueryable();

		Pagination pagination = await orders.ToAsyncPagedEnumerable().GetPaginationAsync();

		Assert.Equal(2, pagination.TotalCount);
	}

	[Fact]
	public async Task ToAsyncPagedEnumerable_TheCountObservesCancellation()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ShopContext context = Seeded(connection, new CountRecorder());
		using var cancelled = new CancellationTokenSource();
		await cancelled.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			context.Orders.OrderBy(order => order.KeyId).ToAsyncPagedEnumerable().GetPaginationAsync(cancelled.Token));
	}

	[Fact]
	public void ToAsyncPagedEnumerable_NullSource_ThrowsEagerly()
	{
		IQueryable<Order> source = null!;
		CursorOptions<Order> cursor = CursorOptions.Create<Order, int>(order => order.KeyId, order => order.KeyId);

		Assert.Throws<ArgumentNullException>(() => source.ToAsyncPagedEnumerable());
		Assert.Throws<ArgumentNullException>(() => source.ToAsyncPagedEnumerable(PaginationStrategy.Manual));
		Assert.Throws<ArgumentNullException>(() => source.ToAsyncPagedEnumerable(cursor));
		Assert.Throws<ArgumentNullException>(() => source.ToAsyncPagedEnumerable(cursor, PaginationStrategy.Manual));
	}

	/// <summary>Counts the COUNT commands EF Core runs synchronously and asynchronously.</summary>
	internal sealed class CountRecorder : DbCommandInterceptor
	{
		public int Sync { get; private set; }

		public int Async { get; private set; }

		public override InterceptionResult<DbDataReader> ReaderExecuting(
			DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
		{
			if (IsCount(command))
			{
				Sync++;
			}

			return result;
		}

		public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
			DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
		{
			if (IsCount(command))
			{
				Async++;
			}

			return ValueTask.FromResult(result);
		}

		public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
		{
			if (IsCount(command))
			{
				Sync++;
			}

			return result;
		}

		public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
			DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
		{
			if (IsCount(command))
			{
				Async++;
			}

			return ValueTask.FromResult(result);
		}

		private static bool IsCount(DbCommand command) => command.CommandText.Contains("COUNT(", StringComparison.OrdinalIgnoreCase);
	}
}
