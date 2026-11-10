namespace System.Data.Tests;

/// <summary>E7: pages over an unordered query would overlap and skip rows.</summary>
public sealed class UnorderedPagingTests
{
	[Theory]
	[InlineData("Ms")]
	[InlineData("Postgre")]
	[InlineData("My")]
	[InlineData("Oracle")]
	[InlineData("Lite")]
	public void SkipOrTake_WithoutOrderBy_Throws(string dialect)
	{
		IDataSqlBuilder builder = SqlGoldenTests.Create(dialect, null);

		InvalidOperationException skip = Assert.Throws<InvalidOperationException>(() => builder.BuildSelect(DataQuery.For<GoldenOrder>().Skip(20).Build()));
		Assert.Throws<InvalidOperationException>(() => builder.BuildSelect(DataQuery.For<GoldenOrder>().Take(5).Build()));
		Assert.Contains("OrderBy", skip.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void TopLimitsCountsAndOrderedPages_AreAccepted()
	{
		var builder = new MsDataSqlBuilder();

		_ = builder.BuildSelect(DataQuery.For<GoldenOrder>().Top(5).Build());
		_ = builder.BuildSelect(DataQuery.For<GoldenOrder>().Build(), limit: 2);
		_ = builder.BuildCount(DataQuery.For<GoldenOrder>().Take(5).Build());
		_ = builder.BuildExists(DataQuery.For<GoldenOrder>().Take(1).Build());
		_ = builder.BuildSelect(DataQuery.For<GoldenOrder>().OrderBy(order => order.Id).Skip(20).Take(10).Build());
	}

	[Fact]
	public void AllowUnorderedPaging_RestoresIt() =>
		Assert.Contains("OFFSET", new MsDataSqlBuilder(new DataSqlBuilderOptions { AllowUnorderedPaging = true })
			.BuildSelect(DataQuery.For<GoldenOrder>().Skip(20).Build()).Sql, StringComparison.Ordinal);

	[Fact]
	public void UnorderedTakeInsideSubquerySource_Throws()
	{
		IDataQuery<GoldenOrder, GoldenOrder> inner = DataQuery.For<GoldenOrder>().Take(5).Build();
		IDataQuery<GoldenOrder, GoldenOrder> outer = DataQuery.For<GoldenOrder>(DataQuerySource.Subquery(inner)).Build();

		Assert.Throws<InvalidOperationException>(() => new MsDataSqlBuilder().BuildSelect(outer));
	}
}
