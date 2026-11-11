using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Raw selectors, identity inserts, generated columns, row limits and chunked batch inserts.</summary>
public sealed class DataRepositoryWriteTests
{
	private const string GuestsDdl = "CREATE TABLE Guests (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL UNIQUE, Seats INTEGER NOT NULL, Version BLOB NULL, Label TEXT GENERATED ALWAYS AS (Name || '!') VIRTUAL)";

	private sealed class Recorder : DataCommandInterceptor
	{
		public List<string> Commands { get; } = [];

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Commands.Add(context.CommandText);
			return ValueTask.CompletedTask;
		}
	}

	private static async Task<SqliteDb> CreateAsync(params string[] rows) =>
		await SqliteDb.CreateAsync([GuestsDdl, .. rows]);

	private static async Task<long> CountAsync(SqliteDb db) => (long)(await db.ScalarAsync("SELECT COUNT(*) FROM Guests"))!;

	[Fact]
	public async Task QueryRawWithSelector_AppliesItClientSide()
	{
		await using SqliteDb db = await CreateAsync("INSERT INTO Guests (Name, Seats) VALUES ('ann', 2)");

		GView view = Assert.Single(await db.Repository<Guest>()
			.QueryRawAsync("SELECT Id, Name, Seats FROM Guests", g => new GView(g.Name.ToUpper(), g.Id)).ToListAsync());

		Assert.Equal(new GView("ANN", 1), view);
	}

	[Fact]
	public async Task InsertWithIdentity_ConvertsToTheRequestedType()
	{
		await using SqliteDb db = await CreateAsync("INSERT INTO Guests (Name, Seats) VALUES ('first', 1)");

		int id = await db.Repository<Guest>().InsertAsync<int>(new Guest { Name = "second", Seats = 2 });

		Assert.Equal(2, id);
	}

	[Fact]
	public async Task InsertSkipsComputedAndTimestampColumns()
	{
		await using SqliteDb db = await CreateAsync();
		var recorder = new Recorder();

		var guest = new Guest { Name = "ann", Seats = 2, Version = [1], Label = "x" };
		_ = await db.Repository<Guest>(recorder).InsertAsync(guest);

		// The generated columns are not written: they are read back.
		string insert = Assert.Single(recorder.Commands);
		string written = insert[..insert.IndexOf(" RETURNING ", StringComparison.Ordinal)];
		Assert.DoesNotContain("Version", written, StringComparison.Ordinal);
		Assert.DoesNotContain("Label", written, StringComparison.Ordinal);
		Assert.Equal("ann!", await db.ScalarAsync("SELECT Label FROM Guests"));
		Assert.Equal("ann!", guest.Label);
		Assert.Null(guest.Version);
	}

	[Fact]
	public async Task QueryFirst_RequestsOneRow()
	{
		await using SqliteDb db = await CreateAsync("INSERT INTO Guests (Name, Seats) VALUES ('a', 1), ('b', 2)");
		var recorder = new Recorder();

		Guest first = await db.Repository<Guest>(recorder).QueryFirstAsync(DataQuery.For<Guest>().OrderBy(g => g.Id).Build());

		Assert.Equal("a", first.Name);
		Assert.Contains("LIMIT 1", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Fact]
	public async Task QuerySingle_RequestsTwoRows()
	{
		await using SqliteDb db = await CreateAsync("INSERT INTO Guests (Name, Seats) VALUES ('a', 1), ('b', 2)");
		var recorder = new Recorder();

		await Assert.ThrowsAsync<InvalidOperationException>(() => db.Repository<Guest>(recorder).QuerySingleAsync(DataQuery.For<Guest>().Build()));

		Assert.Contains("LIMIT 2", Assert.Single(recorder.Commands), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Exists_UsesExists()
	{
		await using SqliteDb db = await CreateAsync("INSERT INTO Guests (Name, Seats) VALUES ('a', 1)");
		var recorder = new Recorder();
		DataRepository<Guest> guests = db.Repository<Guest>(recorder);

		Assert.True(await guests.ExistsAsync(DataQuery.For<Guest>().Where(g => g.Seats == 1).Build()));
		Assert.False(await guests.ExistsAsync(DataQuery.For<Guest>().Where(g => g.Seats == 9).Build()));

		Assert.All(recorder.Commands, sql => Assert.Contains("EXISTS", sql, StringComparison.Ordinal));
		Assert.All(recorder.Commands, sql => Assert.DoesNotContain("COUNT", sql, StringComparison.Ordinal));
	}

	[Fact]
	public async Task BatchInsert_OverTheParameterLimit_Succeeds()
	{
		await using SqliteDb db = await CreateAsync();

		// Two inserted columns per row: 40000 parameters, over SQLite's 32766.
		int inserted = await db.Repository<Guest>().InsertAsync(Guests(20000));

		Assert.Equal(20000, inserted);
		Assert.Equal(20000, await CountAsync(db));
	}

	[Fact]
	public async Task BatchInsert_FailingChunk_RollsEverythingBack()
	{
		await using SqliteDb db = await CreateAsync();
		var rows = Guests(20000).ToList();
		rows[^1] = new Guest { Name = rows[0].Name, Seats = 1 };

		await Assert.ThrowsAnyAsync<DbException>(() => db.Repository<Guest>().InsertAsync(rows));

		Assert.Equal(0, await CountAsync(db));
		Assert.False(db.Scope.HasActiveTransaction);
	}

	[Fact]
	public async Task BatchInsert_InAmbientTransaction_Participates()
	{
		await using SqliteDb db = await CreateAsync();

		await using (IDataTransaction transaction = await db.Scope.BeginTransactionAsync())
		{
			Assert.Equal(20000, await db.Repository<Guest>().InsertAsync(Guests(20000)));
			Assert.True(db.Scope.HasActiveTransaction);
			await transaction.RollbackAsync();
		}

		Assert.Equal(0, await CountAsync(db));
	}

	[Fact]
	public async Task BatchInsert_EnumeratesOnce()
	{
		await using SqliteDb db = await CreateAsync();
		int enumerations = 0;

		IEnumerable<Guest> Source()
		{
			enumerations++;
			foreach (Guest guest in Guests(3))
			{
				yield return guest;
			}
		}

		Assert.Equal(3, await db.Repository<Guest>().InsertAsync(Source()));
		Assert.Equal(1, enumerations);
	}

	[Fact]
	public void Oracle_IdentityIsAnOutputParameter_AndBatchUsesInsertSelect()
	{
		var oracle = new OracleDataSqlBuilder();

		SqlQueryResult identity = oracle.BuildInsertWithIdentity<Guest, long>(new Guest { Name = "a", Seats = 1 });
		SqlQueryResult batch = oracle.BuildInsertBatch(Guests(2));

		Assert.Equal(
			[typeof(int), typeof(byte[]), typeof(string)],
			identity.Parameters.Where(parameter => parameter.Direction == ParameterDirection.Output).Select(parameter => parameter.Type));
		Assert.StartsWith("INSERT INTO", batch.Sql, StringComparison.Ordinal);
		Assert.Contains(" FROM DUAL UNION ALL SELECT ", batch.Sql, StringComparison.Ordinal);   // INSERT ALL gives every row one identity value
		Assert.EndsWith(" FROM DUAL", batch.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void BuilderLimits_PerDialect()
	{
		Assert.Equal((2100, 1000), (new MsDataSqlBuilder().MaxParametersPerCommand, new MsDataSqlBuilder().MaxRowsPerInsert));
		Assert.Equal(65535, new PostgreDataSqlBuilder().MaxParametersPerCommand);
		Assert.Equal(65535, new MyDataSqlBuilder().MaxParametersPerCommand);
		Assert.Equal(32766, new LiteDataSqlBuilder().MaxParametersPerCommand);
		Assert.Equal(65535, new OracleDataSqlBuilder().MaxParametersPerCommand);
		Assert.Equal(int.MaxValue, new PostgreDataSqlBuilder().MaxRowsPerInsert);
	}

	[Fact]
	public void MySql_IdentityUsesLastInsertId() =>
		Assert.EndsWith(
			"; SELECT `Id`, `Version`, `Label` FROM `Guests` WHERE `Id` = LAST_INSERT_ID()",
			new MyDataSqlBuilder().BuildInsertWithIdentity<Guest, long>(new Guest { Name = "a", Seats = 1 }).Sql,
			StringComparison.Ordinal);

	private static IEnumerable<Guest> Guests(int count) =>
		Enumerable.Range(0, count).Select(i => new Guest { Name = $"guest-{i}", Seats = i % 7 });
}

[Table("Guests")]
[DataRecord]
public sealed class Guest
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public int Seats { get; set; }

	[Timestamp]
	public byte[]? Version { get; set; }

	[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
	public string? Label { get; set; }
}

public sealed record GView(string Name, int Id);
