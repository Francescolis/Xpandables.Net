using System.Linq.Expressions;

namespace System.Data.Tests;

/// <summary>Oracle reads the empty string as NULL: comparisons and string tests with <c>""</c> follow C# (System.Data review D3b).</summary>
public sealed class OracleEmptyStringTests
{
	private const string N = "t0.\"Name\"";
	private const string T = "t0.\"Note\"";

	private static SqlQueryResult Oracle(Expression<Func<GoldenOrder, bool>> predicate) =>
		new OracleDataSqlBuilder().BuildSelect(DataQuery.For<GoldenOrder>().Where(predicate).Select(o => o.Id));

	private static void AssertWhere(string expected, int parameters, SqlQueryResult result)
	{
		Assert.EndsWith($"\nWHERE {expected}", result.Sql, StringComparison.Ordinal);
		Assert.Equal(parameters, result.Parameters.Count);
	}

	[Fact]
	public void OracleEmptyString_Equal() => AssertWhere($"({N} IS NULL)", 0, Oracle(o => o.Name == ""));

	[Fact]
	public void OracleEmptyString_NotEqual() => AssertWhere($"({T} IS NOT NULL)", 0, Oracle(o => o.Note != ""));

	[Fact]
	public void OracleEmptyString_Captured()
	{
		string empty = "";

		AssertWhere($"({N} IS NULL)", 0, Oracle(o => o.Name == empty));
	}

	[Fact]
	public void OracleEmptyString_ConstantOnTheLeft() => AssertWhere($"({N} IS NULL)", 0, Oracle(o => "" == o.Name));

	[Fact]
	public void OracleEmptyString_Equals()
	{
		AssertWhere($"({N} IS NULL)", 0, Oracle(o => string.Equals(o.Name, "")));
		AssertWhere($"({N} IS NULL)", 0, Oracle(o => o.Name.Equals("")));
	}

	public static TheoryData<string> Matches => ["Contains", "StartsWith", "EndsWith", "ContainsIgnoreCase"];

	[Theory]
	[MemberData(nameof(Matches))]
	public void OracleEmptyString_Match(string method)
	{
		Expression<Func<GoldenOrder, bool>> predicate = method switch
		{
			"Contains" => o => o.Name.Contains(""),
			"StartsWith" => o => o.Name.StartsWith(""),
			"EndsWith" => o => o.Name.EndsWith(""),
			_ => o => o.Name.Contains("", StringComparison.OrdinalIgnoreCase),
		};

		AssertWhere($"({N} IS NOT NULL)", 0, Oracle(predicate));
	}

	[Fact]
	public void OracleEmptyString_IsNullOrEmpty() => AssertWhere($"({T} IS NULL)", 0, Oracle(o => string.IsNullOrEmpty(o.Note)));

	[Fact]
	public void OracleEmptyString_IsNullOrWhiteSpace() =>
		AssertWhere($"({T} IS NULL OR TRIM({T}) IS NULL)", 0, Oracle(o => string.IsNullOrWhiteSpace(o.Note)));

	[Fact]
	public void OracleEmptyString_NonEmptyUnchanged() => AssertWhere($"({N} = :p0)", 1, Oracle(o => o.Name == "a"));

	public static TheoryData<string> OtherDialects => ["Ms", "Postgre", "My", "Lite"];

	[Theory]
	[MemberData(nameof(OtherDialects))]
	public void OtherDialects_KeepTheEmptyStringParameter(string dialect)
	{
		SqlQueryResult result = SqlGoldenTests.Create(dialect, null)
			.BuildSelect(DataQuery.For<GoldenOrder>().Where(o => o.Name == "").Select(o => o.Id));

		Assert.Contains("= @p0)", result.Sql, StringComparison.Ordinal);
		Assert.Equal("", Assert.Single(result.Parameters).Value);
	}
}
