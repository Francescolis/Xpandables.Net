using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Every scalar maps, one column rule for builder and mapper, and a row that cannot be mapped fails loudly.</summary>
public sealed class DataSqlMapperRulesTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Items (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price REAL NOT NULL, BirthDate TEXT NOT NULL, Duration TEXT NOT NULL, Blob BLOB NOT NULL)",
		"INSERT INTO Items (Id, Name, Price, BirthDate, Duration, Blob) VALUES (1, 'bolt', 2.5, '2024-05-06', '01:02:03', x'0102')");

	private static async Task<List<TResult>> SelectAsync<TResult>(SqliteDb db, IDataQuery<Item, TResult> query) =>
		await db.Repository<Item>().QueryAsync(query).ToListAsync();

	private sealed record ItemLine(int Id, string Name);

	private static long RecordChecks =>
		(long)typeof(DataSqlMapper).GetProperty("RecordChecks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;

	[Fact]
	public void ServerProjection_ChecksTheRecordOncePerReader()
	{
		var table = new DataTable { Locale = Globalization.CultureInfo.InvariantCulture };
		table.Columns.Add("Id", typeof(int));
		table.Columns.Add("Name", typeof(string));
		table.Rows.Add(1, "a");
		table.Rows.Add(2, "b");
		table.Rows.Add(3, "c");
		using Common.DbDataReader reader = table.CreateDataReader();
		DataQuery<Item, ItemLine> query = DataQuery.For<Item>().Select(i => new ItemLine(i.Id, i.Name));
		Assert.Equal(SelectorEvaluation.Server, query.SelectorEvaluation);
		var mapper = new DataSqlMapper();
		long before = RecordChecks;

		var lines = new List<ItemLine>();
		while (reader.Read())
		{
			lines.Add(mapper.MapToResult(query, reader));
		}

		Assert.Equal([new ItemLine(1, "a"), new ItemLine(2, "b"), new ItemLine(3, "c")], lines);
		Assert.Equal(1, RecordChecks - before);
	}

	[Fact]
	public async Task DuplicateColumns_BindTheFirst()
	{
		await using SqliteDb db = await CreateAsync();

		Secretive row = Assert.Single(await db.Repository<Secretive>().QueryRawAsync<Secretive>("SELECT 1 AS Id, 2 AS Id").ToListAsync());

		Assert.Equal(1, row.Id);
	}

	[Fact]
	public async Task ScalarSelectors_ReturnValues()
	{
		await using SqliteDb db = await CreateAsync();

		Assert.Equal(new DateOnly(2024, 5, 6), Assert.Single(await SelectAsync(db, DataQuery.For<Item>().Select(i => i.BirthDate))));
		Assert.Equal(new TimeSpan(1, 2, 3), Assert.Single(await SelectAsync(db, DataQuery.For<Item>().Select(i => i.Duration))));
		Assert.Equal(new byte[] { 1, 2 }, Assert.Single(await SelectAsync(db, DataQuery.For<Item>().Select(i => i.Blob))));
		Assert.Equal(5.0, Assert.Single(await SelectAsync(db, DataQuery.For<Item>().Select(i => i.Price * 2))));
		Assert.Equal(1, Assert.Single(await SelectAsync(db, DataQuery.For<Item>().Select(i => SqlFunctions.Count()))));
		Assert.Equal("BOLT", Assert.Single(await SelectAsync(db, DataQuery.For<Item>().Select(i => i.Name.ToUpper()))));
	}

	[Fact]
	public async Task QueryRaw_ScalarTypes()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Item> items = db.Repository<Item>();

		Assert.Equal(new DateOnly(2024, 5, 6), Assert.Single(await items.QueryRawAsync<DateOnly>("SELECT BirthDate FROM Items").ToListAsync()));
		Assert.Equal(Int128.Parse("170141183460469231731687303715884105727", Globalization.CultureInfo.InvariantCulture),
			Assert.Single(await items.QueryRawAsync<Int128>("SELECT '170141183460469231731687303715884105727'").ToListAsync()));
	}

	[Fact]
	public async Task TypeBindingNoColumn_Throws()
	{
		await using SqliteDb db = await CreateAsync();

		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await db.Repository<Item>().QueryRawAsync<Unrelated>("SELECT 1 AS Unused").ToListAsync());
	}

	[Fact]
	public async Task ColumnAttribute_WinsOverPropertyName()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Clashes (Id INTEGER PRIMARY KEY, full_name TEXT NOT NULL, Name TEXT NOT NULL)",
			"INSERT INTO Clashes (Id, full_name, Name) VALUES (1, 'Ada Lovelace', 'AL')");

		Clash row = Assert.Single(await db.Repository<Clash>().QueryAsync(DataQuery.For<Clash>().Build()).ToListAsync());
		ClashRecord record = Assert.Single(await db.Repository<Clash>().QueryRawAsync<ClashRecord>("SELECT Id, full_name, Name FROM Clashes").ToListAsync());

		Assert.Equal(("Ada Lovelace", "AL"), (row.Name, row.Code));
		Assert.Equal(("Ada Lovelace", "AL"), (record.Name, record.Code));
	}

	[Fact]
	public async Task NotMapped_IsNeverBound()
	{
		await using SqliteDb db = await CreateAsync();

		Secretive row = Assert.Single(await db.Repository<Item>().QueryRawAsync<Secretive>("SELECT Id, Name FROM Items").ToListAsync());

		Assert.Equal((1, "hidden"), (row.Id, row.Name));
		Assert.DoesNotContain("Name", new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Secretive>().Build()).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task NullIntoNonNullableCtorParameter_ThrowsInvalidCast()
	{
		await using SqliteDb db = await CreateAsync();

		InvalidCastException error = await Assert.ThrowsAsync<InvalidCastException>(async () =>
			await db.Repository<Item>().QueryRawAsync<Counted>("SELECT 'x' AS Label, NULL AS total").ToListAsync());

		Assert.Contains("Total", error.Message, StringComparison.Ordinal);
		Assert.Contains("total", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Converter_EnumFromDecimalAndDouble()
	{
		Assert.Equal(DayOfWeek.Tuesday, Scalar<DayOfWeek>(2m));
		Assert.Equal(DayOfWeek.Friday, Scalar<DayOfWeek>(5d));
	}

	[Fact]
	public void Converter_DateTimeOffsetTextWithoutOffset_IsUtc() =>
		Assert.Equal(new DateTimeOffset(2024, 5, 6, 7, 8, 9, TimeSpan.Zero), Scalar<DateTimeOffset>("2024-05-06 07:08:09"));

	[Fact]
	public void Converter_DateOnlyFromDateTimeOffset() =>
		Assert.Equal(new DateOnly(2024, 5, 6), Scalar<DateOnly>(new DateTimeOffset(2024, 5, 6, 23, 0, 0, TimeSpan.FromHours(2))));

	public static TheoryData<Action> Failures => new()
	{
		() => Scalar<int>("not a number"),
		() => Scalar<int>("99999999999"),
		() => Scalar<DayOfWeek>("Bogus"),
		() => Scalar<Guid>("not a guid"),
		() => Scalar<DateOnly>("not a date"),
	};

	[Theory]
	[MemberData(nameof(Failures))]
	public void Converter_Failures_AreInvalidCast(Action convert) =>
		Assert.NotNull(Assert.Throws<InvalidCastException>(convert).InnerException);

	private static T Scalar<T>(object value)
	{
		using var table = new DataTable();
		table.Columns.Add("Value", value.GetType());
		table.Rows.Add(value);
		using DbDataReader reader = table.CreateDataReader();
		Assert.True(reader.Read());
		return new DataSqlMapper().MapToScalar<T>(reader);
	}
}

[Table("Items")]
[DataRecord]
public sealed class Item
{
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public double Price { get; set; }

	public DateOnly BirthDate { get; set; }

	public TimeSpan Duration { get; set; }

	public byte[] Blob { get; set; } = [];
}

public sealed class Unrelated
{
	public int Id { get; set; }
}

[Table("Clashes")]
[DataRecord]
public sealed class Clash
{
	public int Id { get; set; }

	[Column("full_name")]
	public string Name { get; set; } = "";

	[Column("Name")]
	public string Code { get; set; } = "";
}

[DataRecord]
public sealed record ClashRecord(
	int Id,
	[property: Column("full_name")] string Name,
	[property: Column("Name")] string Code);

[Table("Items")]
[DataRecord]
public sealed class Secretive
{
	public int Id { get; set; }

	[NotMapped]
	public string Name { get; set; } = "hidden";
}

[DataRecord]
public sealed record Counted(string Label, int Total);
