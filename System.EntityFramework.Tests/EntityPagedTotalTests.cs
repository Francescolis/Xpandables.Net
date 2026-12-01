using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace System.EntityFramework.Tests;

/// <summary>
/// An EF Core page carries its total in each row (a scalar subquery EF Core inlines): the page and its total come in one
/// command whenever the pagination is asked, and a pagination asked during the enumeration never sends a second command
/// while the page's reader holds the connection.
/// </summary>
public sealed class EntityPagedTotalTests
{
	/// <summary>Records the commands EF Core sends and the readers it closes.</summary>
	private sealed class Recorder : DbCommandInterceptor
	{
		public List<string> Commands { get; } = [];

		public int ReadersClosed { get; private set; }

		public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
			DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
		{
			Commands.Add(command.CommandText);
			return ValueTask.FromResult(result);
		}

		public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
			DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
		{
			Commands.Add(command.CommandText);
			return ValueTask.FromResult(result);
		}

		public override InterceptionResult DataReaderClosing(DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
		{
			ReadersClosed++;
			return result;
		}

		public override ValueTask<InterceptionResult> DataReaderClosingAsync(DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
		{
			ReadersClosed++;
			return ValueTask.FromResult(result);
		}
	}

	private static ShopContext Seeded(SqliteConnection connection, Recorder recorder)
	{
		Order first = new() { KeyId = 1, Name = "a" };
		first.Notes.Add(new Note { Text = "first" });
		first.Notes.Add(new Note { Text = "second" });
		Shop.Seed(connection, first, new Order { KeyId = 2, Name = "b" }, new Order { KeyId = 3, Name = "c" });
		return new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).AddInterceptors(recorder).Options);
	}

	[Fact] // the pagination asked first (the HTTP result asks it) sent a COUNT, then the page: now the page carries its total
	public async Task PaginationAskedFirst_ReadsThePageAndItsTotalInOneCommand()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(2).ToAsyncPagedEnumerable();

		Pagination pagination = await page.GetPaginationAsync();
		List<Order> rows = await page.ToListAsync();

		Assert.Equal((3, 2, 1), (pagination.TotalCount, pagination.PageSize, pagination.CurrentPage));
		Assert.Equal(ContinuationToken.ForOffset(2).Format(), pagination.ContinuationToken);
		Assert.Equal(["a", "b"], rows.Select(o => o.Name));
		Assert.Contains("COUNT(*)", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Fact] // asked during the enumeration, the pagination waits for the first row instead of counting while the reader is open
	public async Task PaginationAskedDuringTheEnumeration_ComesFromTheFirstRow_InOneCommand()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(1).Take(1).ToAsyncPagedEnumerable();

		int? total = null;
		List<string> names = [];
		await foreach (Order order in page)
		{
			total ??= (await page.GetPaginationAsync()).TotalCount;
			names.Add(order.Name);
		}

		Assert.Equal(3, total);
		Assert.Equal(["b"], names);
		Assert.Single(recorder.Commands);
	}

	[Fact] // the related rows are loaded with the page and its total
	public async Task Include_LoadsTheRelatedRows_WithThePageAndItsTotal()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.Include(o => o.Notes).OrderBy(o => o.KeyId).Skip(0).Take(2)
			.ToAsyncPagedEnumerable();

		Pagination pagination = await page.GetPaginationAsync();
		List<Order> rows = await page.ToListAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([2, 0], rows.Select(o => o.Notes.Count));
		Assert.Single(recorder.Commands);
	}

	[Fact] // a projection above the page: the rows projected carry the total of the query without its page
	public async Task ProjectionAboveThePage_CarriesTheTotal()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<string> page = context.Orders.Where(o => o.KeyId > 1).OrderBy(o => o.KeyId).Skip(1).Take(5)
			.Select(o => o.Name).ToAsyncPagedEnumerable();

		Pagination pagination = await page.GetPaginationAsync();

		Assert.Equal(["c"], await page.ToListAsync());
		Assert.Equal((2, 1), (pagination.TotalCount, pagination.CurrentPage));
		Assert.Single(recorder.Commands);
	}

	[Theory] // an empty first page has a total of 0 without a count; an empty page beyond the first is counted
	[InlineData(0, 0, 1)]
	[InlineData(10, 3, 2)]
	public async Task EmptyPage(int skip, int total, int commands)
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		IQueryable<Order> orders = skip == 0 ? context.Orders.Where(o => o.KeyId > 10) : context.Orders;
		await using IAsyncPagedEnumerable<Order> page = orders.OrderBy(o => o.KeyId).Skip(skip).Take(2).ToAsyncPagedEnumerable();

		Pagination pagination = await page.GetPaginationAsync();

		Assert.Empty(await page.ToListAsync());
		Assert.Equal(total, pagination.TotalCount);
		Assert.Equal(commands, recorder.Commands.Count);
	}

	[Fact] // the reader the pagination opened is closed with the sequence when no enumeration takes it
	public async Task PaginationAskedFirst_DisposedUnread_ClosesTheReader()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(2).ToAsyncPagedEnumerable();

		Assert.Equal(3, (await page.GetPaginationAsync()).TotalCount);
		Assert.Equal(0, recorder.ReadersClosed);
		await page.DisposeAsync();

		Assert.Equal(1, recorder.ReadersClosed);
	}

	[Fact] // once the total is known, the page is read again without the total column
	public async Task SecondEnumeration_ReadsThePageWithoutTheTotal()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(2).ToAsyncPagedEnumerable();

		_ = await page.GetPaginationAsync();
		Assert.Equal(2, (await page.ToListAsync()).Count);
		Assert.Equal(2, (await page.ToListAsync()).Count);

		Assert.Equal(2, recorder.Commands.Count);
		Assert.DoesNotContain("COUNT", recorder.Commands[1], StringComparison.Ordinal);
	}

	[Fact] // a keyset page is read with its total: one command
	public async Task KeysetPage_IsReadWithItsTotal_InOneCommand()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		CursorOptions<Order> cursor = CursorOptions.Create<Order, int>(o => o.KeyId, o => o.KeyId);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Take(2).ToAsyncPagedEnumerable(cursor);

		Pagination pagination = await page.GetPaginationAsync();

		Assert.Equal(["a", "b"], (await page.ToListAsync()).Select(o => o.Name));
		Assert.Equal(3, pagination.TotalCount);
		Assert.NotNull(pagination.ContinuationToken);
		Assert.Single(recorder.Commands);
	}

	private sealed class Offset
	{
		public int Value { get; init; }
	}

	[Fact] // a page whose offset is not a constant is counted apart, before its reader opens: never during the enumeration
	public async Task PageWithAComputedOffset_IsCountedBeforeItIsRead()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);

		// Queryable.Skip always writes a constant: an offset read from a member (which EF Core parameterizes) is built by hand.
		IQueryable<Order> ordered = context.Orders.OrderBy(o => o.KeyId);
		MethodInfo skip = typeof(Queryable).GetMethods().Single(m => m.Name == nameof(Queryable.Skip) && m.GetParameters()[1].ParameterType == typeof(int))
			.MakeGenericMethod(typeof(Order));
		IQueryable<Order> skipped = ordered.Provider.CreateQuery<Order>(Expression.Call(
			skip,
			ordered.Expression,
			Expression.Property(Expression.Constant(new Offset { Value = 1 }), nameof(Offset.Value))));
		await using IAsyncPagedEnumerable<Order> page = skipped.Take(1).ToAsyncPagedEnumerable();

		int? total = null;
		await foreach (Order _ in page)
		{
			total ??= (await page.GetPaginationAsync()).TotalCount;
		}

		Assert.Equal(3, total);
		Assert.Equal(2, recorder.Commands.Count);
		Assert.Contains("COUNT", recorder.Commands[0], StringComparison.Ordinal);
	}

	[Fact] // the generic factory with a caller's count: counted before the page's reader opens, never during the enumeration
	public async Task CallersCount_IsCountedBeforeThePageIsRead()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new Recorder();
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = AsyncPagedEnumerable.Create(
			context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(2),
			static (query, cancellationToken) => new ValueTask<long>(query.LongCountAsync(cancellationToken)));

		int? total = null;
		await foreach (Order _ in page)
		{
			total ??= (await page.GetPaginationAsync()).TotalCount;
		}

		Assert.Equal(3, total);
		Assert.Equal(2, recorder.Commands.Count);
		Assert.Contains("COUNT", recorder.Commands[0], StringComparison.Ordinal);
		Assert.DoesNotContain("COUNT", recorder.Commands[1], StringComparison.Ordinal);
	}
}
