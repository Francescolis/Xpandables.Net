using System.ComponentModel.DataAnnotations.Schema;

namespace System.Data.Tests;

[DataValue]
public readonly record struct Grade(int Value)
{
	public static bool operator <(int left, Grade right) => left < right.Value;

	public static bool operator >(int left, Grade right) => left > right.Value;
}

[DataValue]
public readonly record struct GradeNote(string Value);

[DataRecord]
[Table("Graded")]
public sealed class Graded
{
	public int Id { get; set; }

	public Grade Grade { get; set; }

	public GradeNote Note { get; set; }
}

/// <summary>Value objects in SQL: ordering operators, sets holding an empty string on Oracle, table types of sets.</summary>
public sealed class DataValueTranslationTests
{
	[Fact]
	public void OrderingOperator_WithTheValueOnTheRight_IsRejected()
	{
		NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
			new MsDataSqlBuilder().BuildSelect(DataQuery.For<Graded>().Where(g => 3 < g.Grade).Select(g => g.Id)));

		Assert.Contains("data value 'Grade'", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Oracle_SetOfDataValues_HoldingAnEmptyString_TestsIsNull()
	{
		GradeNote[] notes = [new(""), new("x")];

		string sql = new OracleDataSqlBuilder().BuildSelect(DataQuery.For<Graded>().Where(g => notes.Contains(g.Note)).Select(g => g.Id)).Sql;

		Assert.Contains("IS NULL", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SetOfDataValues_ResolvesTheTableTypeByItsPrimitive()
	{
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 1, ConfigureTableValuedParameter = static (_, _) => { } };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		OrderKey[] keys = [new(1), new(2)];

		SqlQueryResult result = new MsDataSqlBuilder(options).BuildSelect(DataQuery.For<ValueOrder>().Where(o => keys.Contains(o.Id)).Select(o => o.Name));

		Assert.Contains("SELECT * FROM @p0", result.Sql, StringComparison.Ordinal);
		Assert.Equal(typeof(int), Assert.Single(result.Parameters).ElementType);
	}
}
