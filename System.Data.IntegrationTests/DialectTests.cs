using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;
using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>Tests that run unchanged on every containerized dialect.</summary>
public abstract class DialectTests<TFixture>(TFixture db) : IClassFixture<TFixture>
	where TFixture : DatabaseFixture
{
	protected TFixture Db { get; } = db;

	[Fact]
	public async Task GeneratedColumns_InsertUpdateUpdate()
	{
		Func<string, string> q = Db.Q;
		(string upper, string stamp) = Db.Dialect switch
		{
			SqlDialect.SqlServer => ($"AS UPPER({q("Name")}) PERSISTED", "rowversion"),
			SqlDialect.MySql => ($"varchar(200) GENERATED ALWAYS AS (upper({q("Name")})) STORED", "varbinary(8) NULL"),
			SqlDialect.Oracle => ($"VARCHAR2(200) GENERATED ALWAYS AS (UPPER({q("Name")})) VIRTUAL", "RAW(8) NULL"),
			_ => ($"text GENERATED ALWAYS AS (upper({q("Name")})) STORED", "bytea NULL"),
		};
		await Db.RecreateAsync("Generated", $"CREATE TABLE {q("Generated")} ({q("Id")} {Db.Ddl.Identity}, {q("Name")} {Db.Ddl.Text} NOT NULL, {q("Upper")} {upper}, {q("Stamp")} {stamp}, {q("Version")} {Db.Ddl.Int} NOT NULL)");
		DataRepository<GeneratedRow> rows = Db.Repository<GeneratedRow>();

		var row = new GeneratedRow { Name = "a" };
		await rows.InsertAsync(row);
		Assert.True(row.Id > 0);
		Assert.Equal("A", row.Upper);
		Assert.Equal(Db.Dialect == SqlDialect.SqlServer, row.Stamp is not null);
		GeneratedRow stale = await rows.QuerySingleAsync(DataQuery.For<GeneratedRow>().Where(r => r.Id == row.Id).Build());

		row.Name = "b";
		await rows.UpdateAsync(row);
		Assert.Equal("B", row.Upper);
		byte[]? before = row.Stamp;
		row.Name = "c";
		await rows.UpdateAsync(row);
		Assert.Equal("C", row.Upper);
		Assert.Equal(2, row.Version);
		if (Db.Dialect == SqlDialect.SqlServer)
		{
			Assert.NotEqual(before, row.Stamp);
		}

		stale.Name = "x";
		await Assert.ThrowsAsync<DBConcurrencyException>(() => rows.UpdateAsync(stale));
		Assert.Equal("A", stale.Upper);
	}

	[Fact]
	public async Task QueryAsync_SeveralQueries_ReadsEachOne_InATransaction()
	{
		DataRepository<Measure> measures = await MeasuresAsync();
		IDataQuery<Measure, int> ids = DataQuery.For<Measure>().OrderBy(m => m.Id).Select(m => m.Id);
		IDataQuery<Measure, Measure> second = DataQuery.For<Measure>().Where(m => m.Id == 2).Build();

		DataResults results;
		await using (IDataTransaction transaction = await Db.Scope.BeginTransactionAsync())
		{
			results = await measures.QueryAsync(CancellationToken.None, ids, second);
			await transaction.CommitAsync();
		}

		Assert.Equal([1, 2], results.Of(ids));
		Assert.Equal("ABC", Assert.Single(results.Of(second)).Name);
	}

	[Fact]
	public async Task Scalar_Subquery_InAPredicate()
	{
		DataRepository<Measure> measures = await MeasuresAsync();
		IDataQuery<Measure, int> lowest = DataQuery.For<Measure>().Where(m => m.Value < 500m).Select(m => SqlFunctions.Max(m.Id));
		IDataQuery<Measure, int> none = DataQuery.For<Measure>().Where(m => m.Value > 5000m).Select(m => SqlFunctions.Max(m.Id));

		Assert.Equal(new[] { 2 }, await IdsAsync(measures, m => m.Id > SqlFunctions.Scalar(lowest, 0)));
		Assert.Equal(new[] { 1, 2 }, await IdsAsync(measures, m => m.Id > SqlFunctions.Scalar(none, 0)));
	}

	[Fact]
	public async Task IndexOfEmpty_IsZero() =>
		Assert.Equal(new[] { 1, 2 }, await IdsAsync(await MeasuresAsync(), m => m.Name.IndexOf("") == 0));

	[Fact]
	public async Task ValueObjectKey_RoundTrip()
	{
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Accounts", $"CREATE TABLE {q("Accounts")} ({q("Id")} {Db.Ddl.Int} PRIMARY KEY, {q("Name")} {Db.Ddl.Text} NOT NULL, {q("Parent")} {Db.Ddl.Int} NULL)");
		DataRepository<KeyedAccount> accounts = Db.Repository<KeyedAccount>();
		AccountKey first = new(1);
		AccountKey second = new(2);
		AccountKey[] both = [first, second];

		await accounts.InsertAsync(new KeyedAccount { Id = first, Name = "a" });
		await accounts.InsertAsync(new KeyedAccount { Id = second, Name = "b", Parent = first });

		KeyedAccount child = await accounts.QuerySingleAsync(DataQuery.For<KeyedAccount>().Where(a => a.Id == second).Build());
		Assert.Equal(first, child.Parent);
		Assert.Equal(2L, await accounts.CountAsync(DataQuery.For<KeyedAccount>().Where(a => both.Contains(a.Id)).Build()));

		child.Name = "c";
		child.Parent = null;
		await accounts.UpdateAsync(child);

		KeyedAccount read = await accounts.QuerySingleAsync(DataQuery.For<KeyedAccount>().Where(a => a.Id.Value == 2).Build());
		Assert.Equal("c", read.Name);
		Assert.Null(read.Parent);
	}

	[Fact]
	public async Task RoundTrip_Works()
	{
		DialectDdl t = Db.Ddl;
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Samples", $"CREATE TABLE {q("Samples")} ({q("Id")} {t.Int} PRIMARY KEY, {q("Name")} {t.Text} NOT NULL, {q("Price")} {t.Decimal} NOT NULL, {q("Created")} {t.DateTime} NOT NULL, {q("Token")} {t.Guid} NOT NULL, {q("Active")} {t.Bool} NOT NULL, {q("Parent")} {t.Int} NULL)");
		DataRepository<Sample> samples = Db.Repository<Sample>();
		var sample = new Sample
		{
			Id = 1,
			Name = "bolt",
			Price = 12.5m,
			Created = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc),
			Token = Guid.Parse("8c4d7f6e-1f2a-4b3c-9d8e-7f6a5b4c3d2e"),
			Active = true,
			Parent = null,
		};

		await samples.InsertAsync(sample);
		List<Sample> rows = await samples.QueryAsync(DataQuery.For<Sample>().Where(s => s.Id == 1).Build()).ToListAsync();

		Sample row = Assert.Single(rows);
		Assert.Equal(sample.Name, row.Name);
		Assert.Equal(sample.Price, row.Price);
		Assert.Equal(sample.Created, row.Created);
		Assert.Equal(sample.Token, row.Token);
		Assert.True(row.Active);
		Assert.Null(row.Parent);
	}

	[Fact]
	public async Task RoundTrip_OtherScalars_Works()
	{
		Func<string, string> q = Db.Q;
		(string big, string ratio, string small) = Db.Dialect switch
		{
			SqlDialect.SqlServer => ("bigint", "float", "smallint"),
			SqlDialect.PostgreSql => ("bigint", "double precision", "smallint"),
			SqlDialect.MySql => ("bigint", "double", "smallint"),
			// ODP.NET reads NUMBER(10..18) as a long and NUMBER(1..4) as a short.
			_ => ("NUMBER(18)", "BINARY_DOUBLE", "NUMBER(4)"),
		};
		await Db.RecreateAsync("Scalars", $"CREATE TABLE {q("Scalars")} ({q("Id")} {Db.Ddl.Int} PRIMARY KEY, {q("Big")} {big} NOT NULL, {q("Ratio")} {ratio} NOT NULL, {q("Small")} {small} NOT NULL, {q("BigOrNull")} {big} NULL, {q("RatioOrNull")} {ratio} NULL, {q("SmallOrNull")} {small} NULL)");
		DataRepository<Scalars> scalars = Db.Repository<Scalars>();
		await scalars.InsertAsync(new Scalars { Id = 1, Big = 9_000_000_000L, Ratio = 0.25, Small = 12, BigOrNull = -5L, RatioOrNull = null, SmallOrNull = 7 });

		Scalars row = Assert.Single(await scalars.QueryAsync(DataQuery.For<Scalars>().Where(s => s.Id == 1).Build()).ToListAsync());
		Assert.Equal(9_000_000_000L, row.Big);
		Assert.Equal(0.25, row.Ratio);
		Assert.Equal((short)12, row.Small);
		Assert.Equal(-5L, row.BigOrNull);
		Assert.Null(row.RatioOrNull);
		Assert.Equal((short)7, row.SmallOrNull);
	}

	private async Task<DataRepository<Measure>> MeasuresAsync()
	{
		DialectDdl t = Db.Ddl;
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Measures", $"CREATE TABLE {q("Measures")} ({q("Id")} {t.Int} PRIMARY KEY, {q("Name")} {t.Text} NOT NULL, {q("Nick")} {t.Text} NULL, {q("Value")} {t.Decimal} NOT NULL, {q("Created")} {t.DateTime} NOT NULL)");
		DataRepository<Measure> measures = Db.Repository<Measure>();
		await measures.InsertAsync(new Measure { Id = 1, Name = "abc", Nick = null, Value = 100m, Created = new DateTime(2024, 1, 1, 10, 30, 12, 745) });
		await measures.InsertAsync(new Measure { Id = 2, Name = "ABC", Nick = "x", Value = 1000m, Created = new DateTime(2024, 2, 1, 0, 0, 5, 345) });
		return measures;
	}

	private static async Task<int[]> IdsAsync(DataRepository<Measure> measures, System.Linq.Expressions.Expression<Func<Measure, bool>> predicate) =>
		[.. (await measures.QueryAsync(DataQuery.For<Measure>().Where(predicate).Build()).ToListAsync()).Select(m => m.Id).Order()];

	[Fact]
	public async Task Version_UpdateAndStaleUpdate()
	{
		DialectDdl t = Db.Ddl;
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Versioned", $"CREATE TABLE {q("Versioned")} ({q("Id")} {t.Int} PRIMARY KEY, {q("Name")} {t.Text} NOT NULL, {q("Version")} {t.Int} NOT NULL)");
		DataRepository<Versioned> versioned = Db.Repository<Versioned>();
		await versioned.InsertAsync(new Versioned { Id = 1, Name = "a" });
		IDataQuery<Versioned, Versioned> byId = DataQuery.For<Versioned>().Where(v => v.Id == 1).Build();
		Versioned mine = await versioned.QuerySingleAsync(byId);
		Versioned theirs = await versioned.QuerySingleAsync(byId);

		theirs.Name = "b";
		await versioned.UpdateAsync(theirs);
		mine.Name = "c";
		await Assert.ThrowsAsync<DBConcurrencyException>(() => versioned.UpdateAsync(mine));
		await Assert.ThrowsAsync<DBConcurrencyException>(() => versioned.DeleteAsync(mine));

		Versioned stored = await versioned.QuerySingleAsync(byId);
		Assert.Equal(("b", 1), (stored.Name, stored.Version));
		await versioned.DeleteAsync(theirs);
		Assert.Empty(await versioned.QueryAsync(byId).ToListAsync());
	}

	[Fact]
	public async Task StringConcat_ComparesTheConcatenation() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => m.Name + "!" == "abc!" && m.Name + m.Nick == "abc"));

	[Fact]
	public async Task Concat_ThreeParts() =>
		Assert.Equal(new[] { 2 }, await IdsAsync(await MeasuresAsync(), m => m.Name + "-" + m.Nick == "ABC-x"));

	[Fact]
	public async Task MathLog_IsNatural_AndLog10_IsDecimal() =>
		Assert.Equal(new[] { 2 }, await IdsAsync(await MeasuresAsync(), m => Math.Log((double)m.Value) > 6.9 && Math.Log10((double)m.Value) > 2.99));

	[Fact]
	public async Task Millisecond_IsTheMillisecondPart() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => m.Created.Millisecond == 745));

	[Fact]
	public async Task Second_IsTruncated() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => m.Created.Second == 12));

	[Fact]
	public async Task Modulo_AndBitwiseAnd() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => m.Id % 2 == 1 && (m.Id & 1) == 1));

	[Fact]
	public async Task OrdinalContains_IsCaseSensitive() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => m.Name.Contains("ab", StringComparison.Ordinal)));

	[Fact]
	public async Task TrimCharacter_RemovesTheCharacter() =>
		// Oracle stores '' as NULL (owner ruling, D3b): row 1's null Nick trims to NULL, which is ''.
		Assert.Equal(Db.Dialect == SqlDialect.Oracle ? new[] { 1, 2 } : new[] { 2 }, await IdsAsync(await MeasuresAsync(), m => m.Nick!.Trim('x') == "" && m.Nick.TrimStart('x') == "" && m.Nick.TrimEnd('x') == ""));

	[Fact]
	public async Task RoundAwayFromZero_RoundsTheMidpointUp() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => Math.Round(m.Value / 8, 0, MidpointRounding.AwayFromZero) == 13));

	private async Task<DataRepository<Entry>> EntriesAsync()
	{
		DialectDdl t = Db.Ddl;
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Entries", $"CREATE TABLE {q("Entries")} ({q("Id")} {t.Identity}, {q("Name")} {t.Text} NOT NULL, {q("Qty")} {t.Int} NOT NULL, {q("Note")} {t.Text} NULL)");
		return Db.Repository<Entry>();
	}

	[Fact]
	public async Task InsertWithIdentity_ReturnsTheId()
	{
		DataRepository<Entry> entries = await EntriesAsync();

		long first = await entries.InsertAsync<long>(new Entry { Name = "a", Qty = 1 });
		int second = await entries.InsertAsync<int>(new Entry { Name = "b", Qty = 2 });

		Assert.Equal(first + 1, second);
	}

	[Fact]
	public async Task BatchInsert_OverTheParameterLimit()
	{
		DataRepository<Entry> entries = await EntriesAsync();

		// 3000 rows of three inserted columns: 9000 parameters, over SQL Server's 2100.
		int inserted = await entries.InsertAsync(Enumerable.Range(0, 3000).Select(i => new Entry { Name = $"e{i}", Qty = i, Note = "n" }));

		Assert.Equal(3000, inserted);
		Assert.Equal(3000, await entries.CountAsync(DataQuery.For<Entry>().Build()));
	}

	[Fact] // E2
	public async Task DateOnly_TimeOnly_RoundTrip_AndFilter()
	{
		Func<string, string> q = Db.Q;
		(string date, string time) = Db.Dialect switch
		{
			SqlDialect.SqlServer => ("date", "time(7)"),
			SqlDialect.PostgreSql => ("date", "time"),
			SqlDialect.MySql => ("date", "time(6)"),
			_ => ("DATE", "INTERVAL DAY(0) TO SECOND(7)"),
		};
		await Db.RecreateAsync("Slots", $"CREATE TABLE {q("Slots")} ({q("Id")} {Db.Ddl.Int} PRIMARY KEY, {q("Day")} {date} NOT NULL, {q("At")} {time} NOT NULL, {q("Until")} {date} NULL)");
		DataRepository<Slot> slots = Db.Repository<Slot>();
		var day = new DateOnly(2026, 11, 10);
		var at = new TimeOnly(13, 45, 30, 125);
		await slots.InsertAsync(new Slot { Id = 1, Day = day, At = at });
		await slots.InsertAsync(new Slot { Id = 2, Day = day.AddDays(1), At = at.AddHours(1), Until = day });

		Slot read = await slots.QuerySingleAsync(DataQuery.For<Slot>().Where(slot => slot.Day == day && slot.At == at).Build());

		Assert.Equal((1, day, at, (DateOnly?)null), (read.Id, read.Day, read.At, read.Until));
		Assert.Equal(2, (await slots.QuerySingleAsync(DataQuery.For<Slot>().Where(slot => slot.Until == day).Build())).Id);
		Assert.Equal(1L, await slots.CountAsync(DataQuery.For<Slot>().Where(slot => slot.At < at.AddMinutes(1)).Build()));
	}

	[Fact] // E1: past SQL Server's 2 100 parameters (OPENJSON there, OR-ed lists on Oracle, an array on PostgreSQL)
	public async Task LargeContainsList_IsAnswered()
	{
		DataRepository<Entry> entries = await EntriesAsync();
		await entries.InsertAsync(Enumerable.Range(0, 3000).Select(i => new Entry { Name = $"e{i}", Qty = i }));
		int[] ids = [.. Enumerable.Range(1, 2500)];
		string[] names = [.. Enumerable.Range(0, 2200).Select(i => $"e{i}")];

		Assert.Equal(2500, await entries.CountAsync(DataQuery.For<Entry>().Where(entry => ids.Contains(entry.Id)).Build()));
		Assert.Equal(2200, await entries.CountAsync(DataQuery.For<Entry>().Where(entry => names.Contains(entry.Name)).Build()));
	}

	private async Task<DbConnection> OpenAsync()
	{
		DbConnection connection = Db.ProviderFactory.CreateConnection()!;
		connection.ConnectionString = Db.FullConnectionString;
		await connection.OpenAsync();
		return connection;
	}

	private static async Task RunAsync(DbConnection connection, DbTransaction? transaction, string sql)
	{
		await using DbCommand command = connection.CreateCommand();
		command.Transaction = transaction;
		command.CommandText = sql;
		_ = await command.ExecuteNonQueryAsync();
	}

	private async Task<DataRepository<Counter>> CountersAsync()
	{
		Func<string, string> q = Db.Q;
		// PostgreSQL: DataFunctions.UtcNow() is statement_timestamp(), a timestamptz; the columns compared with it are timestamptz.
		string stamp = Db.Dialect == SqlDialect.PostgreSql ? "timestamptz" : Db.Ddl.DateTime;
		await Db.RecreateAsync("Counters", $"CREATE TABLE {q("Counters")} ({q("Id")} {Db.Ddl.Int} PRIMARY KEY, {q("V")} {Db.Ddl.Int} NOT NULL, {q("Stamp")} {stamp} NULL)");
		foreach (int id in new[] { 1, 2, 3 })
		{
			await Db.ExecuteAsync($"INSERT INTO {q("Counters")} ({q("Id")}, {q("V")}) VALUES ({id}, 0)");
		}

		return Db.Repository<Counter>();
	}

	[Fact] // E3: a deadlock victim on SQL Server is transient
	public async Task Deadlock_IsTransient()
	{
		if (Db.Dialect != SqlDialect.SqlServer)
		{
			return;
		}

		_ = await CountersAsync();
		await using DbConnection first = await OpenAsync();
		await using DbConnection second = await OpenAsync();
		await using DbTransaction a = await first.BeginTransactionAsync();
		await using DbTransaction b = await second.BeginTransactionAsync();
		await RunAsync(first, a, "UPDATE [Counters] SET [V] = 1 WHERE [Id] = 1");
		await RunAsync(second, b, "UPDATE [Counters] SET [V] = 1 WHERE [Id] = 2");

		// Each waits for the row the other holds: SQL Server picks a victim (within its 5-second deadlock check).
		Task crossA = RunAsync(first, a, "UPDATE [Counters] SET [V] = 2 WHERE [Id] = 2");
		Task crossB = RunAsync(second, b, "UPDATE [Counters] SET [V] = 2 WHERE [Id] = 1");
		DbException victim = await Assert.ThrowsAnyAsync<DbException>(() => Task.WhenAll(crossA, crossB));

		Assert.Equal("1205", SqlDialectDefinition.SqlServer.GetErrorCode(victim));
		Assert.True(SqlDialectDefinition.SqlServer.IsTransient(victim));
		Assert.True(SqlDialectDefinition.SqlServer.IsTransientWithoutEffect(victim));
	}

	[Fact] // E4: with MultipleActiveResultSets=True a nested read on one scope runs
	public async Task NestedRead_WithMultipleActiveResultSets_Runs()
	{
		if (Db.Dialect != SqlDialect.SqlServer)
		{
			return;
		}

		_ = await CountersAsync();
		DbConnection connection = Db.ProviderFactory.CreateConnection()!;
		connection.ConnectionString = Db.FullConnectionString + ";MultipleActiveResultSets=True";
		await using var scope = new DataConnectionScope(connection, Db.Dialect);
		using var counters = new DataRepository<Counter>(scope, new DataSqlServiceAccessor(Db.Builder, Db.Mapper));

		await using IAsyncEnumerator<Counter> outer = counters.QueryAsync(DataQuery.For<Counter>().OrderBy(counter => counter.Id).Build()).GetAsyncEnumerator();
		Assert.True(await outer.MoveNextAsync());

		Assert.Equal(3L, await counters.CountAsync(DataQuery.For<Counter>().Build()));
	}

	[Fact] // E3: a serialization failure on PostgreSQL is transient, and ExecuteInTransactionAsync runs the work again
	public async Task SerializationFailure_IsRetried_ByExecuteInTransaction()
	{
		if (Db.Dialect != SqlDialect.PostgreSql)
		{
			return;
		}

		_ = await CountersAsync();
		await using var scope = new DataConnectionScope(await OpenAsync(), Db.Dialect);
		IDataUnitOfWork unitOfWork = new DataUnitOfWork(scope, new DataSqlServiceAccessor(Db.Builder, Db.Mapper));
		int attempts = 0;

		int updated = await unitOfWork.ExecuteInTransactionAsync<IDataUnitOfWork, int>(unitOfWork, async (work, token) =>
		{
			attempts++;
			IDataRepository<Counter> counters = work.GetRepository<Counter>();
			_ = await counters.QuerySingleAsync(DataQuery.For<Counter>().Where(counter => counter.Id == 1).Build(), token);
			if (attempts == 1)
			{
				// Another session changes the row this snapshot has read: the update below cannot be serialized (40001).
				await using DbConnection other = await OpenAsync();
				await RunAsync(other, null, "UPDATE \"Counters\" SET \"V\" = \"V\" + 10 WHERE \"Id\" = 1");
			}

			return await counters.UpdateAsync(
				DataQuery.For<Counter>().Where(counter => counter.Id == 1).Build(),
				DataUpdater.For<Counter>().SetProperty(counter => counter.V, counter => counter.V + 1),
				token);
		}, IsolationLevel.Serializable);

		Assert.Equal((2, 1), (attempts, updated));
		Assert.Equal(11, (await Db.Repository<Counter>().QuerySingleAsync(DataQuery.For<Counter>().Where(counter => counter.Id == 1).Build())).V);
	}

	[Fact] // E9
	public async Task ForUpdateSkipLocked_SkipsTheRowsAnotherTransactionLocked()
	{
		_ = await CountersAsync();
		var accessor = new DataSqlServiceAccessor(Db.Builder, Db.Mapper);
		await using var firstScope = new DataConnectionScope(await OpenAsync(), Db.Dialect);
		await using var secondScope = new DataConnectionScope(await OpenAsync(), Db.Dialect);
		using var first = new DataRepository<Counter>(firstScope, accessor);
		using var second = new DataRepository<Counter>(secondScope, accessor);

		await using IDataTransaction a = await firstScope.BeginTransactionAsync();
		Assert.Single(await first.QueryAsync(DataQuery.For<Counter>().Where(counter => counter.Id == 1).ForUpdateSkipLocked().Build()).ToListAsync());

		await using IDataTransaction b = await secondScope.BeginTransactionAsync();
		List<Counter> free = await second.QueryAsync(DataQuery.For<Counter>().Where(counter => counter.V >= 0).ForUpdateSkipLocked().Build()).ToListAsync();

		Assert.Equal([2, 3], free.Select(counter => counter.Id).Order());
		await b.CommitAsync();
		await a.CommitAsync();
	}

	[Fact] // E9
	public async Task DatabaseClock_InPredicates_AndUpdates()
	{
		DataRepository<Counter> counters = await CountersAsync();
		DateTime before = DateTime.UtcNow.AddMinutes(-5);

		int stamped = await counters.UpdateAsync(
			DataQuery.For<Counter>().Where(counter => counter.Id == 1).Build(),
			DataUpdater.For<Counter>().SetProperty(counter => counter.Stamp, counter => DataFunctions.UtcNow()));
		Counter read = await counters.QuerySingleAsync(
			DataQuery.For<Counter>().Where(counter => counter.Stamp != null && counter.Stamp <= DataFunctions.UtcNow()).Build());

		Assert.Equal((1, 1), (stamped, read.Id));
		Assert.InRange(read.Stamp!.Value, before, DateTime.UtcNow.AddMinutes(5));
	}

	[Fact] // E8
	public async Task Upsert_InsertsThenUpdates()
	{
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("StockRows", $"CREATE TABLE {q("StockRows")} ({q("Sku")} {Db.Ddl.Text} PRIMARY KEY, {q("Qty")} {Db.Ddl.Int} NOT NULL, {q("Version")} {Db.Ddl.Int} NOT NULL)");
		DataRepository<StockRow> stock = Db.Repository<StockRow>();

		// MySQL reports an updated row as two affected rows.
		int updatedRow = Db.Dialect == SqlDialect.MySql ? 2 : 1;
		Assert.Equal(1, await stock.UpsertAsync(new StockRow { Sku = "a", Qty = 1 }));
		Assert.Equal(updatedRow, await stock.UpsertAsync(new StockRow { Sku = "a", Qty = 5 }));
		Assert.Equal(updatedRow + 2, await stock.UpsertAsync([new StockRow { Sku = "a", Qty = 6 }, new StockRow { Sku = "b", Qty = 2 }, new StockRow { Sku = "c", Qty = 3 }]));

		List<StockRow> rows = await stock.QueryAsync(DataQuery.For<StockRow>().OrderBy(row => row.Sku).Build()).ToListAsync();
		Assert.Equal([("a", 6, 2), ("b", 2, 0), ("c", 3, 0)], rows.Select(row => (row.Sku, row.Qty, row.Version)));
	}

	[Fact] // E8: a unique column as the conflict key, an identity key, a null value typed by its column
	public async Task Upsert_OnAUniqueColumn_WithANullValue()
	{
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("TagRows", $"CREATE TABLE {q("TagRows")} ({q("Id")} {Db.Ddl.Identity}, {q("Code")} {Db.Ddl.Text} NOT NULL UNIQUE, {q("Label")} {Db.Ddl.Text} NULL, {q("Token")} {Db.Ddl.Guid} NULL)");
		DataRepository<TagRow> tags = Db.Repository<TagRow>();

		await tags.UpsertAsync(new TagRow { Code = "x", Label = "first", Token = null }, row => row.Code);
		await tags.UpsertAsync(new TagRow { Code = "x", Label = "second", Token = Guid.CreateVersion7() }, row => row.Code);

		TagRow read = Assert.Single(await tags.QueryAsync(DataQuery.For<TagRow>().Build()).ToListAsync());
		Assert.Equal("second", read.Label);
		Assert.NotNull(read.Token);
	}

	// SQL Server: MERGE … WITH (HOLDLOCK) from VALUES; Oracle: MERGE from SELECT … FROM DUAL UNION ALL (ORA-01790 when the
	// rows' types differ); PostgreSQL: ON CONFLICT on a unique column that is not the key; MySQL: AS new_row.
	private async Task<DataRepository<MergeRow>> MergesAsync(IDataCommandInterceptor? interceptor = null)
	{
		Func<string, string> q = Db.Q;
		(string ansi, string stamp) = Db.Dialect switch
		{
			SqlDialect.SqlServer => ("varchar(20)", "datetime2"),
			SqlDialect.PostgreSql => ("text", "timestamp"),
			SqlDialect.MySql => ("varchar(20)", "datetime(6)"),
			_ => ("VARCHAR2(20)", "TIMESTAMP"),
		};
		await Db.RecreateAsync("Merges", $"CREATE TABLE {q("Merges")} ({q("Id")} {Db.Ddl.Int} PRIMARY KEY, {q("Ref")} {ansi} NOT NULL UNIQUE, {q("Token")} {Db.Ddl.Guid} NULL, {q("Code")} {ansi} NULL, {q("State")} {ansi} NULL, {q("Level")} {Db.Ddl.Int} NULL, {q("At")} {stamp} NULL, {q("Qty")} {Db.Ddl.Int} NOT NULL)");
		return Db.Repository<MergeRow>(interceptor);
	}

	[Fact] // E8: one source of several rows, nulls in the first, an update and inserts, on a unique column that is not the key
	public async Task Upsert_SeveralRows_WithNulls_OnAUniqueColumn()
	{
		DataRepository<MergeRow> merges = await MergesAsync();
		Guid token = Guid.CreateVersion7();
		var at = new DateTime(2026, 11, 10, 8, 30, 15);
		Assert.Equal(1, await merges.UpsertAsync(new MergeRow { Id = 1, Ref = "a", Token = Guid.CreateVersion7(), Code = "c1", State = ReviewState.Active, Level = ReviewState.Active, At = at, Qty = 1 }, row => row.Ref));

		// Row 1 updates the seeded row with nulls, row 2 inserts values, row 3 inserts nulls.
		int affected = await merges.UpsertAsync(
			[
				new MergeRow { Id = 10, Ref = "a", Qty = 2 },
				new MergeRow { Id = 2, Ref = "b", Token = token, Code = "c2", State = ReviewState.Closed, Level = ReviewState.Closed, At = at, Qty = 3 },
				new MergeRow { Id = 3, Ref = "c", Qty = 4 },
			],
			row => row.Ref);

		// MySQL reports an updated row as two affected rows.
		Assert.Equal(Db.Dialect == SqlDialect.MySql ? 4 : 3, affected);

		// A source where every row is null in a column.
		Assert.Equal(2, await merges.UpsertAsync([new MergeRow { Id = 4, Ref = "d", Qty = 5 }, new MergeRow { Id = 5, Ref = "e", Qty = 6 }], row => row.Ref));

		List<MergeRow> rows = await merges.QueryAsync(DataQuery.For<MergeRow>().OrderBy(row => row.Id).Build()).ToListAsync();
		Assert.Equal(
			[
				(1, "a", (Guid?)null, (string?)null, (ReviewState?)null, (ReviewState?)null, (DateTime?)null, 2),
				(2, "b", token, "c2", ReviewState.Closed, ReviewState.Closed, at, 3),
				(3, "c", null, null, null, null, null, 4),
				(4, "d", null, null, null, null, null, 5),
				(5, "e", null, null, null, null, null, 6),
			],
			rows.Select(row => (row.Id, row.Ref, row.Token, row.Code, row.State, row.Level, row.At, row.Qty)));

		// The enum stored as text holds its name.
		Func<string, string> q = Db.Q;
		await using DbCommand raw = Db.Connection.CreateCommand();
		raw.CommandText = $"SELECT {q("State")} FROM {q("Merges")} WHERE {q("Id")} = 2";
		Assert.Equal("Closed", await raw.ExecuteScalarAsync());
	}

	// E8: more rows than one statement holds (SQL Server: 262 rows of 8 parameters, Oracle: 1 000 rows a MERGE; PostgreSQL
	// and MySQL run one statement): every statement runs, in one transaction.
	[Fact]
	public async Task Upsert_PastOneStatement_RunsEveryStatement()
	{
		var commands = new UpsertCounter();
		DataRepository<MergeRow> merges = await MergesAsync(commands);
		Assert.Equal(1, await merges.UpsertAsync(new MergeRow { Id = 0, Ref = "r0", Qty = -1 }));
		commands.Count = 0;

		int affected = await merges.UpsertAsync(Enumerable.Range(0, 1500).Select(i => new MergeRow { Id = i, Ref = $"r{i}", Code = i % 2 == 0 ? null : "odd", Qty = i }));

		int statements = Db.Dialect switch
		{
			SqlDialect.SqlServer => 6,
			SqlDialect.Oracle => 2,
			_ => 1,
		};
		Assert.Equal(statements, commands.Count);
		Assert.Equal(Db.Dialect == SqlDialect.MySql ? 1501 : 1500, affected);
		Assert.Equal(1500L, await merges.CountAsync(DataQuery.For<MergeRow>().Build()));
		Assert.Equal(749L, await merges.CountAsync(DataQuery.For<MergeRow>().Where(row => row.Code == null && row.Qty > 0).Build()));
		if (statements == 1)
		{
			return;
		}

		// The last statement fails (its last row repeats the unique Ref of row 0 under a new Id): the earlier ones roll back.
		commands.Count = 0;
		await Assert.ThrowsAnyAsync<DbException>(() => merges.UpsertAsync(
			Enumerable.Range(1500, 1500).Select(i => new MergeRow { Id = i, Ref = i == 2999 ? "r0" : $"r{i}", Qty = i })));
		Assert.Equal(statements, commands.Count);
		Assert.Equal(1500L, await merges.CountAsync(DataQuery.For<MergeRow>().Build()));
	}

	[Fact] // E8: a record of keys only - DO NOTHING on PostgreSQL, k = k on MySQL, a MERGE without WHEN MATCHED elsewhere
	public async Task Upsert_KeyOnly_InsertsTheMissingKeys()
	{
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("KeyRows", $"CREATE TABLE {q("KeyRows")} ({q("Code")} {Db.Ddl.Text} PRIMARY KEY)");
		DataRepository<KeyRow> keys = Db.Repository<KeyRow>();

		Assert.Equal(1, await keys.UpsertAsync(new KeyRow { Code = "a" }));

		// MySqlConnector counts found rows (CLIENT_FOUND_ROWS): the row k = k leaves unchanged counts once.
		Assert.Equal(Db.Dialect == SqlDialect.MySql ? 2 : 1, await keys.UpsertAsync([new KeyRow { Code = "a" }, new KeyRow { Code = "b" }]));

		List<KeyRow> rows = await keys.QueryAsync(DataQuery.For<KeyRow>().OrderBy(row => row.Code).Build()).ToListAsync();
		Assert.Equal(["a", "b"], rows.Select(row => row.Code));
	}

	[Fact]
	public async Task StringConcat_TreatsNullAsEmpty() =>
		Assert.Equal(new[] { 1 }, await IdsAsync(await MeasuresAsync(), m => string.Concat(m.Name, m.Nick) == "abc"));

	[Fact]
	public async Task TableValuedParameter_ThroughTheBinder()
	{
		if (Db.Dialect != SqlDialect.SqlServer)
		{
			return;
		}

		_ = await MeasuresAsync();
		await Db.ExecuteAsync("IF TYPE_ID('dbo.D4IntList') IS NULL CREATE TYPE dbo.D4IntList AS TABLE (Value int NOT NULL)");
		var options = new DataSqlBuilderOptions
		{
			CollectionParameterThreshold = 2,
			ConfigureTableValuedParameter = static (parameter, typeName) =>
			{
				var sql = (Microsoft.Data.SqlClient.SqlParameter)parameter;
				sql.TypeName = typeName;
				sql.SqlDbType = SqlDbType.Structured;
			},
		};
		options.TableTypeNames[typeof(int)] = "dbo.D4IntList";
		int[] ids = [1, 2, 3];

		long count = await Db.Repository<Measure>(options).CountAsync(DataQuery.For<Measure>().Where(m => ids.Contains(m.Id)).Build());

		Assert.Equal(2, count);
	}

	[Fact] // D4 coverage
	public async Task PagedTotal_FromTheFirstRow()
	{
		DataRepository<Measure> measures = await MeasuresAsync();
		IAsyncPagedEnumerable<Measure> page = measures.QueryPagedAsync(DataQuery.For<Measure>().OrderBy(m => m.Id).Skip(0).Take(1).Build());

		List<Measure> rows = await page.ToListAsync();

		Assert.Equal(1, Assert.Single(rows).Id);
		Assert.Equal(2, (await page.GetPaginationAsync()).TotalCount);
	}

	[Fact] // the pagination asked first reads the page's first row, total included, and keeps its reader for the enumeration
	public async Task PagedTotal_AskedFirst_TheEnumerationGoesOnFromTheFirstRow()
	{
		DataRepository<Measure> measures = await MeasuresAsync();
		IDataQuery<Measure, Measure> first = DataQuery.For<Measure>().OrderBy(m => m.Id).Skip(0).Take(1).Build();

		await using (IAsyncPagedEnumerable<Measure> page = measures.QueryPagedAsync(first))
		{
			Assert.Equal(2, (await page.GetPaginationAsync()).TotalCount);
			Assert.Equal(1, Assert.Single(await page.ToListAsync()).Id);
		}

		// Disposed unread, the sequence closes the reader its pagination opened: the scope runs the next command.
		await using (IAsyncPagedEnumerable<Measure> unread = measures.QueryPagedAsync(first))
		{
			Assert.Equal(2, (await unread.GetPaginationAsync()).TotalCount);
		}

		Assert.Equal(2, await measures.CountAsync(DataQuery.For<Measure>().Build()));
	}

	[Fact] // D4 coverage
	public async Task Exists_AndSelfJoin()
	{
		DataRepository<Measure> measures = await MeasuresAsync();

		Assert.True(await measures.ExistsAsync(DataQuery.For<Measure>().Where(m => m.Name == "abc").Build()));
		Assert.False(await measures.ExistsAsync(DataQuery.For<Measure>().Where(m => m.Name == "none").Build()));
		List<int> joined = await measures.QueryAsync(DataQuery.For<Measure>()
			.InnerJoin<Measure>((m, other) => m.Id == other.Id, "other")
			.Where<Measure>((m, other) => other.Value > 100m)
			.Select(m => m.Id)).ToListAsync();
		Assert.Equal([2], joined);
	}

	[Fact] // D4 coverage
	public async Task CompiledNullSlot_MatchesNull()
	{
		DataRepository<Measure> measures = await MeasuresAsync();
		CompiledDataQuery<Measure, string?, Measure> byNick = DataQuery.Compile<Measure, string?, Measure>(args =>
			DataQuery.For<Measure>().Where(m => m.Nick == args.Value).Build());

		Assert.Equal([1], (await measures.QueryAsync(byNick.Bind(null)).ToListAsync()).Select(m => m.Id));
		Assert.Equal([2], (await measures.QueryAsync(byNick.Bind("x")).ToListAsync()).Select(m => m.Id));
	}

	[Fact]
	public async Task DistinctCount_OfAnExpression_AndPagedTotal()
	{
		DataRepository<Measure> measures = await MeasuresAsync();

		long distinct = await measures.CountAsync(DataQuery.For<Measure>().Distinct().Select(m => m.Id % 1));
		IAsyncPagedEnumerable<int> page = measures.QueryPagedAsync(DataQuery.For<Measure>().Distinct().Select(m => m.Id % 1));
		List<int> rows = await page.ToListAsync();

		Assert.Equal(1, distinct);
		Assert.Equal(rows.Count, (await page.GetPaginationAsync()).TotalCount);
	}

	[Fact]
	public async Task JoinedTransaction_InnerRollback_NothingPersisted()
	{
		DataRepository<Entry> entries = await EntriesAsync();

		await using (IDataTransaction outer = await Db.Scope.BeginTransactionAsync())
		{
			await entries.InsertAsync(new Entry { Name = "a", Qty = 1 });
			await using (IDataTransaction inner = await Db.Scope.BeginTransactionAsync())
			{
				await inner.RollbackAsync();
			}

			await Assert.ThrowsAsync<InvalidOperationException>(() => outer.CommitAsync());
		}

		Assert.Equal(0, await entries.CountAsync(DataQuery.For<Entry>().Build()));
	}

	[Fact]
	public async Task Savepoint_PartialRollback()
	{
		DataRepository<Entry> entries = await EntriesAsync();

		await using (IDataTransaction outer = await Db.Scope.BeginTransactionAsync())
		{
			await entries.InsertAsync(new Entry { Name = "kept", Qty = 1 });
			await using (IDataTransaction savepoint = await Db.Scope.BeginSavepointAsync())
			{
				await entries.InsertAsync(new Entry { Name = "undone", Qty = 2 });
				await savepoint.RollbackAsync();
			}

			await outer.CommitAsync();
		}

		Entry kept = Assert.Single(await entries.QueryAsync(DataQuery.For<Entry>().Build()).ToListAsync());
		Assert.Equal("kept", kept.Name);
	}

	[Fact]
	public async Task Builder_OnEachDialect_RoundTrips()
	{
		DataRepository<Entry> entries = await EntriesAsync();
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseDataSource(Db.ProviderFactory.CreateDataSource(Db.FullConnectionString), Db.Dialect)
			.AddRepository<Entry>());
		await using ServiceProvider provider = services.BuildServiceProvider();

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
			await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync();
			await scope.ServiceProvider.GetRequiredService<IDataRepository<Entry>>().InsertAsync(new Entry { Name = "built", Qty = 1 });
			await transaction.CommitAsync();
		}

		Assert.Equal("built", Assert.Single(await entries.QueryAsync(DataQuery.For<Entry>().Build()).ToListAsync()).Name);
	}

	[Fact]
	public async Task IgnoreCaseContains_MatchesAnyCase() =>
		Assert.Equal(new[] { 1, 2 }, await IdsAsync(await MeasuresAsync(), m => m.Name.Contains("Bc", StringComparison.OrdinalIgnoreCase)));

	[Theory]
	[InlineData("== \"\"", new[] { 3 })]
	[InlineData("!= \"\"", new[] { 1, 2 })]
	[InlineData("== \"Active\"", new[] { 1 })]
	[InlineData("!= \"Active\"", new[] { 2, 3 })]
	public async Task NullableEnumName_CSharpSemantics(string name, int[] expected)
	{
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Reviews", $"CREATE TABLE {q("Reviews")} ({q("Id")} {Db.Ddl.Int} PRIMARY KEY, {q("Review")} {Db.Ddl.Int} NULL)");
		await Db.ExecuteAsync($"INSERT INTO {q("Reviews")} ({q("Id")}, {q("Review")}) VALUES (1, 1)");
		await Db.ExecuteAsync($"INSERT INTO {q("Reviews")} ({q("Id")}, {q("Review")}) VALUES (2, 2)");
		await Db.ExecuteAsync($"INSERT INTO {q("Reviews")} ({q("Id")}, {q("Review")}) VALUES (3, NULL)");
		DataRepository<Reviewed> reviews = Db.Repository<Reviewed>(new DataSqlBuilderOptions { NullSemantics = NullSemantics.CSharp });
		System.Linq.Expressions.Expression<Func<Reviewed, bool>> predicate = name switch
		{
			"== \"\"" => r => r.Review.ToString() == "",
			"!= \"\"" => r => r.Review.ToString() != "",
			"== \"Active\"" => r => r.Review.ToString() == "Active",
			_ => r => r.Review.ToString() != "Active",
		};

		List<Reviewed> rows = await reviews.QueryAsync(DataQuery.For<Reviewed>().Where(predicate).Build()).ToListAsync();

		Assert.Equal(expected, rows.Select(r => r.Id).Order());
	}
}

[DataRecord]
[Table("Generated")]
public sealed class GeneratedRow
{
	[System.ComponentModel.DataAnnotations.Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
	public string? Upper { get; set; }

	[System.ComponentModel.DataAnnotations.Timestamp]
	public byte[]? Stamp { get; set; }

	[System.ComponentModel.DataAnnotations.ConcurrencyCheck]
	public int Version { get; set; }
}

[DataValue]
public readonly record struct AccountKey(int Value);

[DataRecord]
[Table("Accounts")]
public sealed class KeyedAccount
{
	[System.ComponentModel.DataAnnotations.Key]
	public AccountKey Id { get; set; }

	public string Name { get; set; } = "";

	public AccountKey? Parent { get; set; }
}

public enum ReviewState { Draft = 0, Active = 1, Closed = 2 }

[DataRecord]
[Table("Reviews")]
public sealed class Reviewed
{
	public int Id { get; set; }

	public ReviewState? Review { get; set; }
}

public sealed class PostgreSqlTests(PostgreSqlFixture db) : DialectTests<PostgreSqlFixture>(db);

public sealed class MySqlTests(MySqlFixture db) : DialectTests<MySqlFixture>(db);

public sealed class OracleTests(OracleFixture db) : DialectTests<OracleFixture>(db);

public sealed class SqlServerTests(SqlServerFixture db) : DialectTests<SqlServerFixture>(db);

[DataRecord]
[Table("Versioned")]
public sealed class Versioned
{
	[System.ComponentModel.DataAnnotations.Key]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	[System.ComponentModel.DataAnnotations.ConcurrencyCheck]
	public int Version { get; set; }
}

[Table("Samples")]
[DataRecord]
public sealed class Sample
{
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public decimal Price { get; set; }

	public DateTime Created { get; set; }

	public Guid Token { get; set; }

	public bool Active { get; set; }

	public int? Parent { get; set; }
}

[Table("Scalars")]
[DataRecord]
public sealed class Scalars
{
	public int Id { get; set; }

	public long Big { get; set; }

	public double Ratio { get; set; }

	public short Small { get; set; }

	public long? BigOrNull { get; set; }

	public double? RatioOrNull { get; set; }

	public short? SmallOrNull { get; set; }
}

[Table("Measures")]
[DataRecord]
public sealed class Measure
{
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public string? Nick { get; set; }

	public decimal Value { get; set; }

	public DateTime Created { get; set; }
}

[Table("Entries")]
[DataRecord]
public sealed class Entry
{
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public int Qty { get; set; }

	public string? Note { get; set; }
}

[Table("Slots")]
[DataRecord]
public sealed class Slot
{
	public int Id { get; set; }

	public DateOnly Day { get; set; }

	public TimeOnly At { get; set; }

	public DateOnly? Until { get; set; }
}

[Table("Counters")]
[DataRecord]
public sealed class Counter
{
	[System.ComponentModel.DataAnnotations.Key]
	public int Id { get; set; }

	public int V { get; set; }

	public DateTime? Stamp { get; set; }
}

[Table("StockRows")]
[DataRecord]
public sealed class StockRow
{
	[System.ComponentModel.DataAnnotations.Key]
	public string Sku { get; set; } = "";

	public int Qty { get; set; }

	[System.ComponentModel.DataAnnotations.ConcurrencyCheck]
	public int Version { get; set; }
}

[Table("TagRows")]
[DataRecord]
public sealed class TagRow
{
	[System.ComponentModel.DataAnnotations.Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Code { get; set; } = "";

	public string? Label { get; set; }

	public Guid? Token { get; set; }
}

/// <summary>A single-byte text, an enum stored by name and one stored by number, a Guid and a timestamp, all nullable.</summary>
[Table("Merges")]
[DataRecord]
public sealed class MergeRow
{
	[System.ComponentModel.DataAnnotations.Key]
	public int Id { get; set; }

	[Column(TypeName = "varchar(20)")]
	public string Ref { get; set; } = "";

	public Guid? Token { get; set; }

	[Column(TypeName = "varchar(20)")]
	public string? Code { get; set; }

	[Column(TypeName = "varchar(20)")]
	public ReviewState? State { get; set; }

	public ReviewState? Level { get; set; }

	public DateTime? At { get; set; }

	public int Qty { get; set; }
}

[Table("KeyRows")]
[DataRecord]
public sealed class KeyRow
{
	[System.ComponentModel.DataAnnotations.Key]
	public string Code { get; set; } = "";
}

/// <summary>Counts the upsert statements a repository runs.</summary>
internal sealed class UpsertCounter : DataCommandInterceptor
{
	public int Count { get; set; }

	public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
	{
		if (context.CommandText.StartsWith("MERGE", StringComparison.Ordinal) || context.CommandText.StartsWith("INSERT", StringComparison.Ordinal))
		{
			Count++;
		}

		return ValueTask.CompletedTask;
	}
}
