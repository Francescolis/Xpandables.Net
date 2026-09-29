using System.Linq.Expressions;

namespace System.Data.Tests;

/// <summary>
/// The translator's remaining wrong-result shapes are either written with the C# meaning or rejected (System.Data review D3c).
/// </summary>
public sealed class TranslatorExactnessTests
{
	private static readonly string[] EmptyAndX = ["", "x"];

	private sealed class Holder
	{
		public Inner? Inner { get; init; }
	}

	private sealed class Inner
	{
		public string Text { get; init; } = "";
	}

	private static SqlQueryResult Where(string dialect, Expression<Func<GoldenOrder, bool>> predicate) =>
		SqlGoldenTests.Create(dialect, null).BuildSelect(DataQuery.For<GoldenOrder>().Where(predicate).Select(o => o.Id));

	public static TheoryData<string, string> ReversedTests => new()
	{
		{ "Ms", "Contains" }, { "Postgre", "StartsWith" }, { "My", "EndsWith" }, { "Oracle", "Contains" }, { "Lite", "EndsWith" },
	};

	[Theory]
	[MemberData(nameof(ReversedTests))]
	public void ReversedStringTest_Throws(string dialect, string method)
	{
		Expression<Func<GoldenOrder, bool>> predicate = method switch
		{
			"Contains" => o => "abc".Contains(o.Name),
			"StartsWith" => o => "abc".StartsWith(o.Name),
			_ => o => "abc".EndsWith(o.Name),
		};

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => Where(dialect, predicate));

		Assert.Contains("searched text", exception.Message, StringComparison.Ordinal);
	}

	[Theory]
	[MemberData(nameof(SqlGoldenTests.Dialects), MemberType = typeof(SqlGoldenTests))]
	public void IndexOfEmpty_IsZero(string dialect)
	{
		string sql = Where(dialect, o => o.Name.IndexOf("") == 0).Sql;

		Assert.Contains("(0 = ", sql, StringComparison.Ordinal);
		foreach (string function in (string[])["CHARINDEX", "STRPOS", "LOCATE", "INSTR"])
		{
			Assert.DoesNotContain(function, sql, StringComparison.Ordinal);
		}
	}

	[Fact]
	public void OracleLength_CoalescesNull() =>
		Assert.Contains("(COALESCE(LENGTH(t0.\"Name\"), 0) = :p0)", Where("Oracle", o => o.Name.Length == 0).Sql, StringComparison.Ordinal);

	[Fact]
	public void OracleEmptyStringInSet_IsNull()
	{
		SqlQueryResult oracle = Where("Oracle", o => EmptyAndX.Contains(o.Name));
		SqlQueryResult ms = Where("Ms", o => EmptyAndX.Contains(o.Name));

		Assert.EndsWith("((t0.\"Name\" IN (:p0)) OR t0.\"Name\" IS NULL)", oracle.Sql, StringComparison.Ordinal);
		Assert.Equal("x", Assert.Single(oracle.Parameters).Value);
		Assert.Contains("IN (@p0, @p1)", ms.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void NullCapturedMember_ThrowsInvalidOperation()
	{
		Holder h = new() { Inner = null };

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => Where("Ms", o => o.Name == h.Inner!.Text));

		Assert.IsType<NullReferenceException>(exception.InnerException);
		Assert.Contains("h.Inner.Text", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void PageOverflow_Literal_Throws()
	{
		ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() => DataQuery.For<GoldenOrder>().Page(int.MaxValue, 2));

		Assert.Equal("pageIndex", exception.ParamName);
	}

	[Fact]
	public void PageOverflow_Slot_ThrowsAtBind()
	{
		CompiledDataQuery<GoldenOrder, int, int, GoldenOrder> compiled =
			DataQuery.Compile<GoldenOrder, int, int, GoldenOrder>(args =>
				DataQuery.For<GoldenOrder>().Page(args.Value1, args.Value2).Build());

		Assert.Throws<OverflowException>(() => new MsDataSqlBuilder().BuildSelect(compiled.Bind(int.MaxValue, 2)));
	}
}
