using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace System.EntityFramework.Tests;

/// <summary>
/// The total of an EF Core page is counted as before (the count, then the page; or the page alone), and a pagination asked
/// during the enumeration never counts while the page's reader holds the connection: the rest of the page is read into
/// memory and the reader closed first. Npgsql and SQL Server without MARS refuse a second command on a connection whose
/// reader is open; <see cref="OneCommandAtATime"/> refuses it the same way on SQLite.
/// </summary>
public sealed class EntityPagedTotalTests
{
	/// <summary>Records the commands EF Core sends; refuses one while a reader is open, as Npgsql does.</summary>
	private sealed class OneCommandAtATime(bool refuse) : DbCommandInterceptor
	{
		private int _openReaders;

		public List<string> Commands { get; } = [];

		private void Executing(DbCommand command)
		{
			if (refuse && _openReaders > 0)
			{
				throw new InvalidOperationException("A command is already in progress (one command at a time).");
			}

			Commands.Add(command.CommandText);
		}

		public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
			DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
		{
			Executing(command);
			return ValueTask.FromResult(result);
		}

		public override ValueTask<DbDataReader> ReaderExecutedAsync(
			DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
		{
			_openReaders++;
			return ValueTask.FromResult(result);
		}

		public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
			DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
		{
			Executing(command);
			return ValueTask.FromResult(result);
		}

		public override ValueTask<InterceptionResult> DataReaderClosingAsync(DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
		{
			_openReaders--;
			return ValueTask.FromResult(result);
		}

		public override InterceptionResult DataReaderClosing(DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
		{
			_openReaders--;
			return result;
		}
	}

	private static ShopContext Seeded(SqliteConnection connection, OneCommandAtATime recorder)
	{
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" }, new Order { KeyId = 3, Name = "c" }, new Order { KeyId = 4, Name = "d" });
		return new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).AddInterceptors(recorder).Options);
	}

	[Fact] // the HTTP result's order, as before: the count, then the page
	public async Task PaginationFirst_CountsThenReadsThePage()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new OneCommandAtATime(refuse: true);
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(1).Take(2).ToAsyncPagedEnumerable();

		Pagination pagination = await page.GetPaginationAsync();
		List<Order> rows = await page.ToListAsync();

		Assert.Equal((4, 2, 1), (pagination.TotalCount, pagination.PageSize, pagination.CurrentPage));
		Assert.Equal(["b", "c"], rows.Select(o => o.Name));
		Assert.Equal(2, recorder.Commands.Count);
		Assert.Contains("COUNT", recorder.Commands[0], StringComparison.Ordinal);
		Assert.DoesNotContain("COUNT", recorder.Commands[1], StringComparison.Ordinal);
	}

	[Fact] // an enumeration without a pagination reads the page alone, as before: no count
	public async Task EnumerationAlone_ReadsThePageWithoutACount()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new OneCommandAtATime(refuse: true);
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(2).ToAsyncPagedEnumerable();

		Assert.Equal(["a", "b"], (await page.ToListAsync()).Select(o => o.Name));
		Assert.DoesNotContain("COUNT", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Theory] // the count of a pagination asked inside the loop ran while the page's reader was open: Npgsql and SQL Server
	// without MARS refused it. The rest of the page is read and the reader closed first; the enumeration goes on in order.
	[InlineData(true)]
	[InlineData(false)]
	public async Task PaginationDuringTheEnumeration_CountsOnceThePageIsRead(bool refuse)
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new OneCommandAtATime(refuse);
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(3).ToAsyncPagedEnumerable();

		int? total = null;
		List<string> names = [];
		await foreach (Order order in page)
		{
			total ??= (await page.GetPaginationAsync()).TotalCount;
			names.Add(order.Name);
		}

		Assert.Equal(4, total);
		Assert.Equal(["a", "b", "c"], names);
		Assert.Equal(2, recorder.Commands.Count);
		Assert.Contains("COUNT", recorder.Commands[1], StringComparison.Ordinal);
	}

	[Fact] // without a Take the rest's size is unknown: the buffer grows past its first size, the enumeration ends in order
	public async Task PaginationDuringTheEnumeration_WithoutTake_ReadsTheWholeRest()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, [.. Enumerable.Range(1, 40).Select(i => new Order { KeyId = i, Name = $"o{i:D2}" })]);
		var recorder = new OneCommandAtATime(refuse: true);
		using ShopContext context = new(new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).AddInterceptors(recorder).Options);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(1).ToAsyncPagedEnumerable();

		int? total = null;
		List<int> keys = [];
		await foreach (Order order in page)
		{
			total ??= (await page.GetPaginationAsync()).TotalCount;
			keys.Add(order.KeyId);
		}

		Assert.Equal(40, total);
		Assert.Equal(Enumerable.Range(2, 39), keys);
		Assert.Equal(2, recorder.Commands.Count);
	}

	[Fact] // asked at each row up to the last: the count runs once, the enumeration ends as it would
	public async Task PaginationAtEachRow_CountsOnce()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new OneCommandAtATime(refuse: true);
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(o => o.KeyId).Skip(2).Take(5).ToAsyncPagedEnumerable();

		List<string> names = [];
		int? total = null;
		await foreach (Order order in page)
		{
			names.Add(order.Name);
			total = (await page.GetPaginationAsync()).TotalCount;
		}

		Assert.Equal(["c", "d"], names);
		Assert.Equal(4, total);
		Assert.Equal(2, recorder.Commands.Count);
	}

	[Fact] // the generic factory with a caller's count on an asynchronous provider: the same, the reader closed first
	public async Task CallersCount_DuringTheEnumeration_CountsOnceThePageIsRead()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		var recorder = new OneCommandAtATime(refuse: true);
		using ShopContext context = Seeded(connection, recorder);
		await using IAsyncPagedEnumerable<Order> page = AsyncPagedEnumerable.Create(
			context.Orders.OrderBy(o => o.KeyId).Skip(0).Take(2),
			static (query, cancellationToken) => new ValueTask<long>(query.LongCountAsync(cancellationToken)));

		int? total = null;
		List<string> names = [];
		await foreach (Order order in page)
		{
			total ??= (await page.GetPaginationAsync()).TotalCount;
			names.Add(order.Name);
		}

		Assert.Equal(4, total);
		Assert.Equal(["a", "b"], names);
	}
}
