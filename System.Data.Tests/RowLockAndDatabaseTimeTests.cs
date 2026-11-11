using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Tests.Support;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>E9: a row-locking read skipping locked rows, and the database's clock in predicates and updates.</summary>
public sealed class RowLockAndDatabaseTimeTests
{
	private static IDataQuery<LockedLease, LockedLease> Claimable() =>
		DataQuery.For<LockedLease>()
			.Where(lease => lease.Until < DataFunctions.UtcNow())
			.OrderBy(lease => lease.Id)
			.Take(10)
			.ForUpdateSkipLocked()
			.Build();

	[Fact]
	public void SqlServer_LocksAfterTheTable_AndReadsItsClock()
	{
		string sql = SqlGoldenTests.Create("Ms", null).BuildSelect(Claimable()).Sql;

		Assert.Matches(@"FROM \[LockedLeases\] \w+ WITH \(UPDLOCK, READPAST, ROWLOCK\)", sql);
		Assert.Contains("SYSUTCDATETIME()", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("FOR UPDATE", sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("Postgre", "statement_timestamp()", "LIMIT")]
	[InlineData("My", "UTC_TIMESTAMP(6)", "LIMIT")]
	[InlineData("Oracle", "SYS_EXTRACT_UTC(SYSTIMESTAMP)", "FETCH NEXT")]
	public void ForUpdateDialects_LockAtTheEnd_AfterThePaging(string dialect, string clock, string paging)
	{
		string sql = SqlGoldenTests.Create(dialect, null).BuildSelect(Claimable()).Sql;

		Assert.EndsWith("\nFOR UPDATE SKIP LOCKED", sql, StringComparison.Ordinal);
		Assert.True(sql.IndexOf(paging, StringComparison.Ordinal) < sql.IndexOf("FOR UPDATE", StringComparison.Ordinal), sql);
		Assert.Contains(clock, sql, StringComparison.Ordinal);
		Assert.DoesNotContain("TIME ZONE", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Sqlite_WritesNoLock()
	{
		string sql = SqlGoldenTests.Create("Lite", null).BuildSelect(Claimable()).Sql;

		Assert.DoesNotContain("FOR UPDATE", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("WITH (", sql, StringComparison.Ordinal);
		Assert.Contains("rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void CountAndExists_CarryNoLock()
	{
		IDataSqlBuilder builder = SqlGoldenTests.Create("Postgre", null);
		IDataQuery<LockedLease, LockedLease> query = DataQuery.For<LockedLease>().Where(lease => lease.Id > 0).ForUpdateSkipLocked().Build();

		Assert.DoesNotContain("FOR UPDATE", builder.BuildCount(query).Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("FOR UPDATE", builder.BuildExists(query).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ForUpdateSkipLocked_OutsideATransaction_Throws()
	{
		await using SqliteDb db = await LeasesAsync();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await db.Repository<LockedLease>().QueryAsync(Claimable()).ToListAsync());

		Assert.Contains("transaction", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ForUpdateSkipLocked_PagedOrBatched_OutsideATransaction_Throws()
	{
		await using SqliteDb db = await LeasesAsync();
		DataRepository<LockedLease> leases = db.Repository<LockedLease>();

		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await leases.QueryPagedAsync(Claimable()).ToListAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await leases.QueryAsync(CancellationToken.None, Claimable(), Claimable()));
	}

	[Theory]
	[InlineData("Ms")]
	[InlineData("Postgre")]
	[InlineData("My")]
	[InlineData("Oracle")]
	[InlineData("Lite")]
	public void LockingQuery_AsASubquery_IsRefused(string dialect)
	{
		IDataQuery<LockedLease, LockedLease> outer = DataQuery.For<LockedLease>(DataQuerySource.Subquery(Claimable())).Build();

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => SqlGoldenTests.Create(dialect, null).BuildSelect(outer));

		Assert.Contains("lock the outer query", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_LockingQuery_OverACustomSource_IsRefused()
	{
		IDataQuery<LockedLease, LockedLease> query = DataQuery
			.For<LockedLease>(DataQuerySource.Subquery($"SELECT * FROM LockedLeases"))
			.ForUpdateSkipLocked()
			.Build();

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => SqlGoldenTests.Create("Ms", null).BuildSelect(query));

		Assert.Contains("source or subquery", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void CustomDialect_NeedingATable_RefusesALockOverASource()
	{
		IDataQuery<LockedLease, LockedLease> query = DataQuery
			.For<LockedLease>(DataQuerySource.Subquery($"SELECT * FROM LockedLeases"))
			.ForUpdateSkipLocked()
			.Build();

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => new DataSqlBuilder(new TableLockDialect()).BuildSelect(query));

		Assert.StartsWith("ForUpdateSkipLocked on SQLite hints a table", exception.Message, StringComparison.Ordinal);
	}

	[Fact] // The first command inside a TransactionScope opens the connection, which enlists then: the lock is held.
	public async Task ForUpdateSkipLocked_InsideAnAmbientTransaction_PassesTheGuard()
	{
		using var database = new SharedSqliteDatabase();
		await using var scope = new DataConnectionScope(new SqliteConnection(database.ConnectionString), SqlDialect.SQLite);
		using var leases = new DataRepository<LockedLease>(scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		using var ambient = new Transactions.TransactionScope(Transactions.TransactionScopeAsyncFlowOption.Enabled);

		// Whatever SQLite answers inside a TransactionScope, the guard does not refuse the query.
		Exception? failure = await Record.ExceptionAsync(async () => await leases.QueryAsync(Claimable()).ToListAsync());

		Assert.False(failure is InvalidOperationException { Message: { } message } && message.StartsWith("ForUpdateSkipLocked", StringComparison.Ordinal), failure?.ToString());
	}

	private sealed class TableLockDialect : SqliteDialect
	{
		public override bool RowLockNeedsTable => true;
	}

	[Fact]
	public async Task Predicate_OnTheDatabaseClock_SelectsThePastRows_InsideATransaction()
	{
		await using SqliteDb db = await LeasesAsync();
		DataRepository<LockedLease> leases = db.Repository<LockedLease>();
		await leases.InsertAsync(new LockedLease { Id = 1, Until = DateTime.UtcNow.AddHours(-1) });
		await leases.InsertAsync(new LockedLease { Id = 2, Until = DateTime.UtcNow.AddHours(1) });

		List<LockedLease> claimed;
		await using (IDataTransaction transaction = await db.Scope.BeginTransactionAsync())
		{
			claimed = await leases.QueryAsync(Claimable()).ToListAsync();
			await transaction.CommitAsync();
		}

		Assert.Equal([1], claimed.Select(lease => lease.Id));
	}

	[Fact]
	public async Task SetProperty_ToTheDatabaseClock_WritesIt()
	{
		await using SqliteDb db = await LeasesAsync();
		DataRepository<LockedLease> leases = db.Repository<LockedLease>();
		await leases.InsertAsync(new LockedLease { Id = 1, Until = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
		DateTime before = DateTime.UtcNow;

		int updated = await leases.UpdateAsync(
			DataQuery.For<LockedLease>().Where(lease => lease.Id == 1).Build(),
			DataUpdater.For<LockedLease>().SetProperty(lease => lease.Until, lease => DataFunctions.UtcNow().AddMinutes(5)));

		Assert.Equal(1, updated);
		LockedLease read = await leases.QuerySingleAsync(DataQuery.For<LockedLease>().Where(lease => lease.Id == 1).Build());
		Assert.InRange(read.Until, before.AddMinutes(4), before.AddMinutes(6));
	}

	[Fact] // SQLite's datetime() would drop the fraction: a lease would end up to a second early.
	public async Task Sqlite_DateAdd_KeepsTheMilliseconds()
	{
		await using SqliteDb db = await LeasesAsync();
		DataRepository<LockedLease> leases = db.Repository<LockedLease>();
		var start = new DateTime(2000, 1, 1, 0, 0, 0, 500, DateTimeKind.Utc);
		await leases.InsertAsync(new LockedLease { Id = 1, Until = start });
		await leases.InsertAsync(new LockedLease { Id = 2, Until = start });

		await leases.UpdateAsync(
			DataQuery.For<LockedLease>().Where(lease => lease.Id == 1).Build(),
			DataUpdater.For<LockedLease>().SetProperty(lease => lease.Until, lease => lease.Until.AddMilliseconds(250)));
		await leases.UpdateAsync(
			DataQuery.For<LockedLease>().Where(lease => lease.Id == 2).Build(),
			DataUpdater.For<LockedLease>().SetProperty(lease => lease.Until, lease => lease.Until.AddSeconds(1)));

		List<LockedLease> read = await leases.QueryAsync(DataQuery.For<LockedLease>().OrderBy(lease => lease.Id).Build()).ToListAsync();
		Assert.Equal([start.AddMilliseconds(250), start.AddSeconds(1)], read.Select(lease => lease.Until));
	}

	// Microsoft.Data.Sqlite binds a DateTime without trailing fractional zeros (00:00:00, 00:00:00.5, 00:00:00.12): a
	// computed date is the same text at the same instant, so it compares with the parameter both ways.
	[Theory]
	[InlineData(0)]
	[InlineData(500)]
	[InlineData(120)]
	[InlineData(123)]
	public async Task Sqlite_DateAdd_ComparesWithAParameter_AtTheExactInstant(int milliseconds)
	{
		await using SqliteDb db = await LeasesAsync();
		DataRepository<LockedLease> leases = db.Repository<LockedLease>();
		var start = new DateTime(2000, 1, 1, 0, 0, 0, milliseconds, DateTimeKind.Utc);
		await leases.InsertAsync(new LockedLease { Id = 1, Until = start });
		DateTime cutoff = start.AddDays(7);
		DateTime before = cutoff.AddMilliseconds(-1);
		DateTime after = cutoff.AddMilliseconds(1);

		Assert.Equal(1, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) == cutoff).Build()));
		Assert.Equal(1, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) >= cutoff).Build()));
		Assert.Equal(1, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) <= cutoff).Build()));
		Assert.Equal(0, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) > cutoff).Build()));
		Assert.Equal(0, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) < cutoff).Build()));
		Assert.Equal(1, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) > before).Build()));
		Assert.Equal(1, await leases.CountAsync(DataQuery.For<LockedLease>().Where(lease => lease.Until.AddDays(7) < after).Build()));
	}

	// SQLite writes a small REAL as exponent text (1.0e-05); its modifier parser reads it, so the date is kept (a parser
	// that refused it would give NULL).
	[Fact]
	public async Task Sqlite_DateAdd_OfAFractionBelowAMillisecond_KeepsTheDate()
	{
		await using SqliteDb db = await LeasesAsync();
		DataRepository<LockedLease> leases = db.Repository<LockedLease>();
		var start = new DateTime(2000, 1, 1, 0, 0, 0, 500, DateTimeKind.Utc);
		await leases.InsertAsync(new LockedLease { Id = 1, Until = start });
		await leases.InsertAsync(new LockedLease { Id = 2, Until = start });

		await leases.UpdateAsync(
			DataQuery.For<LockedLease>().Where(lease => lease.Id == 1).Build(),
			DataUpdater.For<LockedLease>().SetProperty(lease => lease.Until, lease => lease.Until.AddMilliseconds(0.01)));
		await leases.UpdateAsync(
			DataQuery.For<LockedLease>().Where(lease => lease.Id == 2).Build(),
			DataUpdater.For<LockedLease>().SetProperty(lease => lease.Until, lease => lease.Until.AddSeconds(0.00001)));

		List<LockedLease> read = await leases.QueryAsync(DataQuery.For<LockedLease>().OrderBy(lease => lease.Id).Build()).ToListAsync();
		Assert.Equal([start, start], read.Select(lease => lease.Until));
	}

	[Fact]
	public void UtcNow_CalledDirectly_Throws() => Assert.Throws<InvalidOperationException>(() => DataFunctions.UtcNow());

	private static Task<SqliteDb> LeasesAsync() =>
		SqliteDb.CreateAsync("CREATE TABLE LockedLeases (Id INTEGER PRIMARY KEY, Until TEXT NOT NULL)");
}

[Table("LockedLeases")]
[DataRecord]
public sealed class LockedLease
{
	[Key]
	public int Id { get; set; }

	public DateTime Until { get; set; }
}
