using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Concatenation, math and case handling, executed on SQLite and checked as text for Oracle.</summary>
public sealed class SqlBuilderDialectExpressionTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Measures (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Nick TEXT NULL, Value REAL NOT NULL, Created TEXT NOT NULL)",
		"INSERT INTO Measures (Id, Name, Nick, Value, Created) VALUES (1, 'abc', NULL, 100, '2024-01-01 10:30:00'), (2, 'ABC', 'x', 1000, '2024-02-01 00:00:00')");

	private static Task<List<Measure>> QueryAsync(SqliteDb db, IDataQuery<Measure, Measure> query) =>
		db.Repository<Measure>().QueryAsync(query).ToListAsync().AsTask();

	[Fact]
	public async Task StringConcat_ComparesTheConcatenation()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Name + "!" == "abc!").Build());

		Assert.Equal([1], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task StringConcat_WithNull_TreatsNullAsEmpty()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Name + m.Nick == "abc").Build());

		Assert.Equal([1], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task MathLog_IsNatural()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => Math.Log(m.Value) > 4.6 && Math.Log(m.Value) < 4.7).Build());

		Assert.Equal([1], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task MathLog10_IsDecimal()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => Math.Log10(m.Value) == 3).Build());

		Assert.Equal([2], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task DateProperty_ComparesDates()
	{
		await using SqliteDb db = await CreateAsync();
		var day = new DateTime(2024, 1, 1);

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Created.Date == day).Build());

		Assert.Equal([1], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task DefaultContains_IsCaseSensitive()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Name.Contains("ab")).Build());

		Assert.Equal([1], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task OrdinalStartsAndEndsWith_AreCaseSensitive()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> starts = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Name.StartsWith("AB", StringComparison.Ordinal)).Build());
		List<Measure> ends = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Name.EndsWith("bc", StringComparison.Ordinal)).Build());

		Assert.Equal([2], starts.Select(r => r.Id));
		Assert.Equal([1], ends.Select(r => r.Id));
	}

	[Fact]
	public async Task IgnoreCaseContains_MatchesAnyCase()
	{
		await using SqliteDb db = await CreateAsync();

		List<Measure> rows = await QueryAsync(db, DataQuery.For<Measure>().Where(m => m.Name.Contains("Bc", StringComparison.OrdinalIgnoreCase)).Build());

		Assert.Equal([1, 2], rows.Select(r => r.Id).Order());
	}

	[Fact]
	public void Oracle_UsesItsFunctionsAndOperators()
	{
		var oracle = new OracleDataSqlBuilder();

		string math = oracle.BuildSelect(DataQuery.For<Measure>()
			.Where(m => Math.Ceiling(m.Value) > 1 && Math.Log(m.Value) > 1 && Math.Log10(m.Value) > 1 && m.Id % 2 == 1 && (m.Id & 1) == 1 && (m.Id | 2) == 3)
			.Build()).Sql;
		string text = oracle.BuildSelect(DataQuery.For<Measure>()
			.Where(m => m.Name + "-" + m.Name == "a-a" && m.Name.Contains("b", StringComparison.OrdinalIgnoreCase))
			.Build()).Sql;

		Assert.Contains("CEIL(", math, StringComparison.Ordinal);
		Assert.DoesNotContain("CEILING(", math, StringComparison.Ordinal);
		Assert.Contains("LN(", math, StringComparison.Ordinal);
		Assert.Contains("LOG(10, ", math, StringComparison.Ordinal);
		Assert.Contains("MOD(", math, StringComparison.Ordinal);
		Assert.Contains("BITAND(", math, StringComparison.Ordinal);
		Assert.DoesNotContain(" % ", math, StringComparison.Ordinal);
		Assert.Contains(" || ", text, StringComparison.Ordinal);
		Assert.Contains("UPPER(", text, StringComparison.Ordinal);
	}
}

[Table("Measures")]
[DataRecord]
public sealed class Measure
{
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public string? Nick { get; set; }

	public double Value { get; set; }

	public DateTime Created { get; set; }
}
