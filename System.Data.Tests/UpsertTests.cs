using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq.Expressions;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E8: insert or update by key, per dialect.</summary>
public sealed class UpsertTests
{
	private static StockItem Item(string sku, int qty) => new() { Sku = sku, Qty = qty };

	[Fact]
	public void SqlServer_WritesAMergeWithHoldlock()
	{
		SqlQueryResult result = SqlGoldenTests.Create("Ms", null).BuildUpsert([Item("a", 1), Item("b", 2)]);

		Assert.Equal(
			"MERGE INTO [StockItems] WITH (HOLDLOCK) AS target USING (VALUES (@p0, @p1, @p2), (@p3, @p4, @p5)) AS source ([Sku], [Qty], [Version])" +
			" ON (target.[Sku] = source.[Sku]) WHEN MATCHED THEN UPDATE SET target.[Qty] = source.[Qty], target.[Version] = target.[Version] + 1" +
			" WHEN NOT MATCHED THEN INSERT ([Sku], [Qty], [Version]) VALUES (source.[Sku], source.[Qty], source.[Version]);",
			result.Sql);
		Assert.Equal(6, result.Parameters.Count);
	}

	[Fact]
	public void PostgreSql_WritesOnConflictDoUpdate() =>
		Assert.Equal(
			"INSERT INTO \"StockItems\" AS t0 (\"Sku\", \"Qty\", \"Version\") VALUES (@p0, @p1, @p2)" +
			" ON CONFLICT (\"Sku\") DO UPDATE SET \"Qty\" = EXCLUDED.\"Qty\", \"Version\" = t0.\"Version\" + 1",
			SqlGoldenTests.Create("Postgre", null).BuildUpsert([Item("a", 1)]).Sql);

	[Fact]
	public void Sqlite_WritesOnConflictDoUpdate() =>
		Assert.Equal(
			"INSERT INTO \"StockItems\" (\"Sku\", \"Qty\", \"Version\") VALUES (@p0, @p1, @p2)" +
			" ON CONFLICT (\"Sku\") DO UPDATE SET \"Qty\" = EXCLUDED.\"Qty\", \"Version\" = \"Version\" + 1",
			SqlGoldenTests.Create("Lite", null).BuildUpsert([Item("a", 1)]).Sql);

	[Fact]
	public void MySql_WritesOnDuplicateKeyUpdate() =>
		Assert.Equal(
			"INSERT INTO `StockItems` (`Sku`, `Qty`, `Version`) VALUES (@p0, @p1, @p2)" +
			" AS new_row ON DUPLICATE KEY UPDATE `Qty` = new_row.`Qty`, `Version` = `StockItems`.`Version` + 1",
			SqlGoldenTests.Create("My", null).BuildUpsert([Item("a", 1)]).Sql);

	[Fact]
	public void Oracle_MergesFromDual() =>
		Assert.Equal(
			"MERGE INTO \"StockItems\" target USING (SELECT :p0 \"Sku\", :p1 \"Qty\", :p2 \"Version\" FROM DUAL UNION ALL SELECT :p3, :p4, :p5 FROM DUAL) source" +
			" ON (target.\"Sku\" = source.\"Sku\") WHEN MATCHED THEN UPDATE SET target.\"Qty\" = source.\"Qty\", target.\"Version\" = target.\"Version\" + 1" +
			" WHEN NOT MATCHED THEN INSERT (\"Sku\", \"Qty\", \"Version\") VALUES (source.\"Sku\", source.\"Qty\", source.\"Version\")",
			SqlGoldenTests.Create("Oracle", null).BuildUpsert([Item("a", 1), Item("b", 2)]).Sql);

	[Fact]
	public void SqlServer_NullValue_IsATypedParameter()
	{
		SqlQueryResult result = SqlGoldenTests.Create("Ms", null).BuildUpsert([new TaggedItem { Code = "a", Tag = null }], (Expression<Func<TaggedItem, object?>>)(item => item.Code));

		Assert.DoesNotContain("NULL", result.Sql, StringComparison.Ordinal);
		SqlParameter[] nulls = [.. result.Parameters.Where(parameter => parameter.Value is null)];
		Assert.Equal(2, nulls.Length);
		Assert.All(nulls, parameter => Assert.NotNull(parameter.Type));
		Assert.Contains(nulls, parameter => (Nullable.GetUnderlyingType(parameter.Type!) ?? parameter.Type) == typeof(Guid));
	}

	[Fact]
	public async Task Upsert_InsertsThenUpdates_AndIncrementsTheVersion()
	{
		await using SqliteDb db = await StockAsync();
		DataRepository<StockItem> stock = db.Repository<StockItem>();

		Assert.Equal(1, await stock.UpsertAsync(Item("a", 1)));
		Assert.Equal(1, await stock.UpsertAsync(Item("a", 5)));

		StockItem read = await stock.QuerySingleAsync(DataQuery.For<StockItem>().Where(item => item.Sku == "a").Build());
		Assert.Equal((5, 1), (read.Qty, read.Version));
	}

	[Fact]
	public async Task Upsert_Batch_MixesInsertsAndUpdates()
	{
		await using SqliteDb db = await StockAsync();
		DataRepository<StockItem> stock = db.Repository<StockItem>();
		await stock.UpsertAsync(Item("a", 1));

		Assert.Equal(3, await stock.UpsertAsync([Item("a", 2), Item("b", 3), Item("c", 4)]));

		Assert.Equal([("a", 2), ("b", 3), ("c", 4)],
			(await stock.QueryAsync(DataQuery.For<StockItem>().OrderBy(item => item.Sku).Build()).ToListAsync()).Select(item => (item.Sku, item.Qty)));
	}

	[Fact]
	public async Task ConflictKey_OnAUniqueColumn_UpdatesTheRowWithThatValue()
	{
		await using SqliteDb db = await TagsAsync();
		DataRepository<TaggedItem> tags = db.Repository<TaggedItem>();

		await tags.UpsertAsync(new TaggedItem { Code = "x", Label = "first" }, item => item.Code);
		await tags.UpsertAsync(new TaggedItem { Code = "x", Label = "second" }, item => item.Code);

		TaggedItem read = Assert.Single(await tags.QueryAsync(DataQuery.For<TaggedItem>().Build()).ToListAsync());
		Assert.Equal("second", read.Label);
	}

	[Fact]
	public async Task ConflictKey_GeneratedOrNotAMember_IsRefused()
	{
		await using SqliteDb db = await TagsAsync();
		DataRepository<TaggedItem> tags = db.Repository<TaggedItem>();

		await Assert.ThrowsAsync<InvalidOperationException>(() => tags.UpsertAsync(new TaggedItem { Code = "x" }));
		await Assert.ThrowsAsync<NotSupportedException>(() => tags.UpsertAsync(new TaggedItem { Code = "x" }, item => item.Code.ToUpperInvariant()));
	}

	[Fact]
	public void NullEnumAsText_AndNullAnsiString_AreTypedByTheirColumns()
	{
		SqlQueryResult result = SqlGoldenTests.Create("Ms", null).BuildUpsert([new TypedNullItem { Code = "a" }]);

		Assert.Equal(typeof(string), result.Parameters[1].Type);
		Assert.Null(result.Parameters[1].DbType);
		Assert.Equal(DbType.AnsiString, result.Parameters[2].DbType);
	}

	public static TheoryData<string, string> KeyOnlySql => new()
	{
		{ "Ms", "MERGE INTO [KeyOnlyItems] WITH (HOLDLOCK) AS target USING (VALUES (@p0)) AS source ([Code]) ON (target.[Code] = source.[Code]) WHEN NOT MATCHED THEN INSERT ([Code]) VALUES (source.[Code]);" },
		{ "Oracle", "MERGE INTO \"KeyOnlyItems\" target USING (SELECT :p0 \"Code\" FROM DUAL) source ON (target.\"Code\" = source.\"Code\") WHEN NOT MATCHED THEN INSERT (\"Code\") VALUES (source.\"Code\")" },
		{ "Postgre", "INSERT INTO \"KeyOnlyItems\" AS t0 (\"Code\") VALUES (@p0) ON CONFLICT (\"Code\") DO NOTHING" },
		{ "Lite", "INSERT INTO \"KeyOnlyItems\" (\"Code\") VALUES (@p0) ON CONFLICT (\"Code\") DO NOTHING" },
		{ "My", "INSERT INTO `KeyOnlyItems` (`Code`) VALUES (@p0) AS new_row ON DUPLICATE KEY UPDATE `Code` = `KeyOnlyItems`.`Code`" },
	};

	[Theory]
	[MemberData(nameof(KeyOnlySql))]
	public void KeyOnlyRecord_HasNothingToUpdate(string dialect, string sql) =>
		Assert.Equal(sql, SqlGoldenTests.Create(dialect, null).BuildUpsert([new KeyOnlyItem { Code = "a" }]).Sql);

	public static TheoryData<string, string> CompositeKeySql => new()
	{
		{ "Ms", "MERGE INTO [ScopedItems] WITH (HOLDLOCK) AS target USING (VALUES (@p0, @p1, @p2)) AS source ([Tenant], [Code], [Label])" +
			" ON (target.[Tenant] = source.[Tenant] AND target.[Code] = source.[Code]) WHEN MATCHED THEN UPDATE SET target.[Label] = source.[Label]" +
			" WHEN NOT MATCHED THEN INSERT ([Tenant], [Code], [Label]) VALUES (source.[Tenant], source.[Code], source.[Label]);" },
		{ "Postgre", "INSERT INTO \"ScopedItems\" AS t0 (\"Tenant\", \"Code\", \"Label\") VALUES (@p0, @p1, @p2)" +
			" ON CONFLICT (\"Tenant\", \"Code\") DO UPDATE SET \"Label\" = EXCLUDED.\"Label\"" },
	};

	[Theory]
	[MemberData(nameof(CompositeKeySql))]
	public void CompositeConflictKey_MatchesOnEveryColumn(string dialect, string sql) =>
		Assert.Equal(sql, SqlGoldenTests.Create(dialect, null).BuildUpsert(
			[new ScopedItem { Tenant = 1, Code = "a", Label = "x" }],
			(Expression<Func<ScopedItem, object?>>)(item => new { item.Tenant, item.Code })).Sql);

	[Fact]
	public async Task Upsert_PastTheLimits_RunsSeveralStatementsAsOneWrite()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(TinyBuilder(), StockTable);
		var upserts = new UpsertCounter();
		DataRepository<StockItem> stock = db.Repository<StockItem>(upserts);
		await stock.UpsertAsync(Item("k0", 1));
		upserts.Count = 0;

		// Two rows per statement: five rows are three statements, in a transaction the call owns.
		Assert.Equal(5, await stock.UpsertAsync([.. Enumerable.Range(0, 5).Select(i => Item($"k{i}", 7))]));

		Assert.Equal(3, upserts.Count);
		Assert.Equal(5, await stock.CountAsync(DataQuery.For<StockItem>().Build()));
		Assert.Equal(5, await stock.CountAsync(DataQuery.For<StockItem>().Where(item => item.Qty == 7).Build()));
		Assert.Equal(1, (await stock.QuerySingleAsync(DataQuery.For<StockItem>().Where(item => item.Sku == "k0").Build())).Version);
		Assert.False(db.Scope.HasActiveTransaction);
	}

	[Fact]
	public async Task Upsert_FailingLastStatement_RollsEverythingBack()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			TinyBuilder(),
			"CREATE TABLE StockItems (Sku TEXT PRIMARY KEY, Qty INTEGER NOT NULL CHECK (Qty >= 0), Version INTEGER NOT NULL)");
		DataRepository<StockItem> stock = db.Repository<StockItem>();
		StockItem[] rows = [.. Enumerable.Range(0, 5).Select(i => Item($"k{i}", 1))];
		rows[^1].Qty = -1;   // the fifth row is the third statement

		await Assert.ThrowsAnyAsync<Common.DbException>(() => stock.UpsertAsync(rows));

		Assert.Equal(0, await stock.CountAsync(DataQuery.For<StockItem>().Build()));
		Assert.False(db.Scope.HasActiveTransaction);
	}

	[Fact] // A commit with an unknown outcome is not rolled back: no rollback is attempted, so none fails and is traced.
	public async Task Batches_WhoseCommitOutcomeIsUnknown_AreNotRolledBack()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			TinyBuilder(),
			"PRAGMA foreign_keys = ON",
			"CREATE TABLE Owners (Id INTEGER PRIMARY KEY)",
			"CREATE TABLE StockItems (Sku TEXT PRIMARY KEY, Qty INTEGER NOT NULL REFERENCES Owners (Id) DEFERRABLE INITIALLY DEFERRED, Version INTEGER NOT NULL)");
		var listener = new RollbackTraceListener();
		Diagnostics.Trace.Listeners.Add(listener);
		try
		{
			// Three rows are two statements; the deferred foreign key fails the commit.
			_ = await Assert.ThrowsAsync<DataCommitOutcomeUnknownException>(() =>
				db.Repository<StockItem>().InsertAsync([Item("a", 1), Item("b", 1), Item("c", 1)]));
		}
		finally
		{
			Diagnostics.Trace.Listeners.Remove(listener);
		}

		Assert.Equal(0, listener.Count);
	}

	private sealed class RollbackTraceListener : Diagnostics.TraceListener
	{
		private int _count;

		public int Count => Volatile.Read(ref _count);

		public override void Write(string? message) => Capture(message);

		public override void WriteLine(string? message) => Capture(message);

		private void Capture(string? message)
		{
			if (message?.Contains("Rolling back the write into 'StockItem", StringComparison.Ordinal) == true)
			{
				_ = Interlocked.Increment(ref _count);
			}
		}
	}

	private const string StockTable = "CREATE TABLE StockItems (Sku TEXT PRIMARY KEY, Qty INTEGER NOT NULL, Version INTEGER NOT NULL)";

	private static DataSqlBuilder TinyBuilder() => new(new TinySqliteDialect());

	/// <summary>SQLite with tiny limits: two three-column rows per statement.</summary>
	private sealed class TinySqliteDialect : SqliteDialect
	{
		public override int MaxParametersPerCommand => 7;

		public override int MaxRowsPerInsert => 2;
	}

	private sealed class UpsertCounter : DataCommandInterceptor
	{
		public int Count { get; set; }

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			if (context.CommandText.Contains("ON CONFLICT", StringComparison.Ordinal))
			{
				Count++;
			}

			return ValueTask.CompletedTask;
		}
	}

	private static Task<SqliteDb> StockAsync() => SqliteDb.CreateAsync(StockTable);

	private static Task<SqliteDb> TagsAsync() =>
		SqliteDb.CreateAsync("CREATE TABLE TaggedItems (Id INTEGER PRIMARY KEY AUTOINCREMENT, Code TEXT NOT NULL UNIQUE, Label TEXT NULL, Tag TEXT NULL)");
}

[Table("StockItems")]
[DataRecord]
public sealed class StockItem
{
	[Key]
	public string Sku { get; set; } = "";

	public int Qty { get; set; }

	[ConcurrencyCheck]
	public int Version { get; set; }
}

[Table("TaggedItems")]
[DataRecord]
public sealed class TaggedItem
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Code { get; set; } = "";

	public string? Label { get; set; }

	public Guid? Tag { get; set; }
}

public enum UpsertShade
{
	Light,
	Dark,
}

[Table("TypedNullItems")]
[DataRecord]
public sealed class TypedNullItem
{
	[Key]
	public string Code { get; set; } = "";

	[Column(TypeName = "nvarchar(20)")]
	public UpsertShade? Shade { get; set; }

	[Column(TypeName = "varchar(50)")]
	public string? Note { get; set; }
}

[Table("KeyOnlyItems")]
[DataRecord]
public sealed class KeyOnlyItem
{
	[Key]
	public string Code { get; set; } = "";
}

[Table("ScopedItems")]
[DataRecord]
public sealed class ScopedItem
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public int Tenant { get; set; }

	public string Code { get; set; } = "";

	public string? Label { get; set; }
}
