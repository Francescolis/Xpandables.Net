using System.Data.Common;

using Microsoft.Data.Sqlite;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Translation edge cases: self joins, Oracle placeholders and batches, rounding, distinct counts, concatenation and paging markers.</summary>
public sealed class SqlTranslationEdgeCaseTests
{
	private sealed class OracleLikeCommand : SqliteCommand
	{
		public bool BindByName { get; set; }
	}

	[Fact]
	public void JoinAfterSelfJoin_BindsItsLeftSideToTheRoot()
	{
		string sql = new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Category>()
			.InnerJoin<Category>((child, parent) => child.ParentId == parent.Id, "par")
			.InnerJoin<Person>((child, owner) => child.Id == owner.Id, "own")
			.Build()).Sql;

		Assert.Contains("(t0.\"Id\" = own.\"Id\")", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("par.\"Id\" = own.\"Id\"", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void OracleCommands_NeedNoBindByName_EachPlaceholderIsWrittenOnce()
	{
		// ODP.NET binds by position unless BindByName is set: the Oracle SQL never repeats a placeholder, so positional
		// binding is right and nothing is set on the command (System.Data D4, no reflection).
		SqlQueryResult query = new OracleDataSqlBuilder().BuildSelect(DataQuery.For<Measure>().Where(m => m.Name.Trim('x', 'y') == "a").Build());
		using var oracle = new OracleLikeCommand();

		query.ApplyParameters(oracle, SqlDialect.Oracle);

		string[] placeholders = [.. System.Text.RegularExpressions.Regex.Matches(query.Sql, @":p\d+\b").Select(match => match.Value)];
		Assert.Equal(placeholders.Length, placeholders.Distinct().Count());
		Assert.Equal(placeholders.Length, oracle.Parameters.Count);
		Assert.False(oracle.BindByName);
	}

	[Fact]
	public void RoundOfAFloatingValue_Throws()
	{
		var builder = new MsDataSqlBuilder();

		Assert.Throws<NotSupportedException>(() =>
			builder.BuildSelect(DataQuery.For<Measure>().Where(m => Math.Round(m.Value, MidpointRounding.AwayFromZero) > 1).Build()));
		Assert.Contains("ROUND(", builder.BuildSelect(DataQuery.For<Guest2>().Where(g => Math.Round(g.Amount, 1, MidpointRounding.AwayFromZero) > 1).Build()).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void DistinctCount_NamesItsColumns_AndAliasesWithoutAs()
	{
		string sql = new MsDataSqlBuilder().BuildCount(DataQuery.For<Measure>().Distinct().Select(m => m.Id + 1)).Sql;

		Assert.Contains(" AS c0", sql, StringComparison.Ordinal);
		Assert.Contains(") CountQuery", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("AS CountQuery", sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task DistinctCount_OfAnExpression_Executes()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Measures (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Nick TEXT NULL, Value REAL NOT NULL, Created TEXT NOT NULL)",
			"INSERT INTO Measures (Id, Name, Nick, Value, Created) VALUES (1, 'a', NULL, 1, '2024-01-01'), (2, 'b', NULL, 1, '2024-01-01'), (3, 'c', NULL, 2, '2024-01-01')");

		long count = await db.Repository<Measure>().CountAsync(DataQuery.For<Measure>().Distinct().Select(m => m.Value * 2));

		Assert.Equal(2, count);
	}

	[Fact]
	public void OracleBatches_StayWithinTheMultitableInsertLimit() =>
		Assert.Equal(1000, new OracleDataSqlBuilder().MaxParametersPerCommand);

	[Fact]
	public void EnumToString_OverANumericColumn_OutsideAComparison_Throws() =>
		Assert.Throws<NotSupportedException>(() =>
			new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Label>().Where(l => l.Status.ToString().StartsWith("Act")).Build()));

	[Fact]
	public void ConcatenationOfAFloatingValue_Throws() =>
		Assert.Throws<NotSupportedException>(() =>
			new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Measure>().Where(m => m.Name + m.Value == "a1").Build()));

	[Fact]
	public void StringConcat_UsesTheDialectConcatenation() =>
		Assert.Contains("CONCAT_WS", new MyDataSqlBuilder().BuildSelect(DataQuery.For<Measure>().Where(m => string.Concat(m.Name, m.Nick) == "abc").Build()).Sql, StringComparison.Ordinal);

	[Fact]
	public void ArithmeticBelowTheFirstPagingMarker_Throws() =>
		Assert.Throws<InvalidOperationException>(() =>
			DataQuery.Compile<Label, int, Label>(args => DataQuery.For<Label>().OrderBy(l => l.Id).Take(args.Value - 1).Build()));
}

[System.ComponentModel.DataAnnotations.Schema.Table("Guests2")]
[DataRecord]
public sealed class Guest2
{
	public int Id { get; set; }

	public decimal Amount { get; set; }
}
