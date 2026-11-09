using System.ComponentModel.DataAnnotations.Schema;

namespace System.Data.Tests;

/// <summary>
/// Covers the FROM sources: a table is quoted by the dialect, raw SQL is kept as written with its
/// values parameterised, a subquery is parenthesised, and a nested query shares the parameter list.
/// </summary>
public sealed class DataQuerySourceTests
{
	public static TheoryData<SqlDialect, string> QuotedTables =>
		new()
		{
			{ SqlDialect.SqlServer, "FROM [reporting].[vw_ActiveProducts] t0" },
			{ SqlDialect.PostgreSql, "FROM \"reporting\".\"vw_ActiveProducts\" t0" },
			{ SqlDialect.MySql, "FROM `reporting`.`vw_ActiveProducts` t0" },
			{ SqlDialect.Oracle, "FROM \"reporting\".\"vw_ActiveProducts\" t0" },
			{ SqlDialect.SQLite, "FROM \"vw_ActiveProducts\" t0" }
		};

	[Theory]
	[MemberData(nameof(QuotedTables))]
	public void Table_Should_Be_Quoted_By_The_Dialect(SqlDialect dialect, string expectedFrom)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataQuery<SourceProduct, SourceProduct> query = DataQuery
			.For<SourceProduct>(DataQuerySource.Table("vw_ActiveProducts", schema: "reporting"))
			.Build();

		SqlQueryResult result = builder.BuildSelect(query);

		Assert.Contains(expectedFrom, result.Sql, StringComparison.Ordinal);
		Assert.Empty(result.Parameters);
	}

	[Fact]
	public void Table_Without_Schema_Should_Quote_Only_The_Name()
	{
		var builder = new MsDataSqlBuilder();

		SqlQueryResult result = builder.BuildSelect(DataQuery.For<SourceProduct>(DataQuerySource.Table("Order")).Build());

		Assert.Contains("FROM [Order] t0", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Table_Name_Containing_A_Closing_Bracket_Should_Be_Escaped()
	{
		var builder = new MsDataSqlBuilder();

		Assert.Equal("[a]]b]", builder.QuoteIdentifier("a]b"));
		Assert.Equal("\"a\"\"b\"", new PostgreDataSqlBuilder().QuoteIdentifier("a\"b"));
		Assert.Equal("`a``b`", new MyDataSqlBuilder().QuoteIdentifier("a`b"));
	}

	[Fact]
	public void Raw_Should_Keep_The_Text_And_Parameterise_The_Values()
	{
		var builder = new MsDataSqlBuilder();
		int customerId = 42;
		DateTime since = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
		DataQuery<SourceProduct, SourceProduct> query = DataQuery
			.For<SourceProduct>(DataQuerySource.Raw($"dbo.GetOrders({customerId}, {since})"))
			.Where(p => p.IsActive)
			.Build();

		SqlQueryResult result = builder.BuildSelect(query);

		Assert.Contains("FROM dbo.GetOrders(@p0, @p1) t0", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("[dbo.GetOrders", result.Sql, StringComparison.Ordinal);
		Assert.Equal([42, since], result.Parameters.Select(p => p.Value).ToArray());
		Assert.Equal(["p0", "p1"], result.Parameters.Select(p => p.Name).ToArray());
	}

	[Fact]
	public void Raw_Without_Values_Should_Be_Inserted_As_Written()
	{
		var builder = new MsDataSqlBuilder();

		SqlQueryResult result = builder.BuildSelect(
			DataQuery.For<SourceProduct>(DataQuerySource.Raw($"[dbo].[Products] WITH (NOLOCK)")).Build());

		Assert.Contains("FROM [dbo].[Products] WITH (NOLOCK) t0", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Raw_Should_Not_Wrap_A_View_Whose_Name_Contains_Select()
	{
		var builder = new MsDataSqlBuilder();

		SqlQueryResult result = builder.BuildSelect(
			DataQuery.For<SourceProduct>(DataQuerySource.Table("SelectedItems")).Build());

		Assert.Contains("FROM [SelectedItems] t0", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Subquery_Text_Should_Be_Parenthesised_With_Its_Values_Parameterised()
	{
		var builder = new MsDataSqlBuilder();
		string region = "EU";
		DataQuery<SourceProduct, SourceProduct> query = DataQuery
			.For<SourceProduct>(DataQuerySource.Subquery($"SELECT * FROM Products WHERE Region = {region}"))
			.Where(p => p.Price > 10m)
			.Build();

		SqlQueryResult result = builder.BuildSelect(query);

		Assert.Contains("FROM (SELECT * FROM Products WHERE Region = @p0) t0", result.Sql, StringComparison.Ordinal);
		Assert.Equal(["EU", 10m], result.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Subquery_From_A_Query_Should_Be_Translated_With_Shared_Parameters()
	{
		var builder = new MsDataSqlBuilder();
		DataQuery<SourceProduct, SourceProduct> inner = DataQuery.For<SourceProduct>()
			.Where(p => p.IsActive && p.CategoryId == 7)
			.Build();
		DataQuery<SourceProduct, string> outer = DataQuery
			.For<SourceProduct>(DataQuerySource.Subquery(inner))
			.Where(p => p.Price > 10m)
			.OrderBy(p => p.Name)
			.Select(p => p.Name);

		SqlQueryResult result = builder.BuildSelect(outer);

		Assert.Contains("FROM (SELECT ", result.Sql, StringComparison.Ordinal);
		Assert.Contains("FROM [Products] t0", result.Sql, StringComparison.Ordinal);
		Assert.Matches(@"\) t0\s+WHERE", result.Sql);
		Assert.Equal(["p0", "p1"], result.Parameters.Select(p => p.Name).ToArray());
		Assert.Equal([7, 10m], result.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Subquery_From_A_Compiled_Query_Should_Bind_Inner_Slots()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<SourceProduct, int, decimal, string> compiled =
			DataQuery.Compile<SourceProduct, int, decimal, string>(args =>
				DataQuery
					.For<SourceProduct>(DataQuerySource.Subquery(
						DataQuery.For<SourceProduct>().Where(p => p.CategoryId == args.Value1).Build()))
					.Where(p => p.Price > args.Value2)
					.Select(p => p.Name));

		SqlQueryResult bound = compiled.Bind(3, 9.5m).BuildSelect(builder);

		Assert.All(bound.Parameters, p => Assert.False(p.IsArgument));
		Assert.Equal([3, 9.5m], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Raw_With_A_Compiled_Query_Slot_Should_Throw()
	{
		var builder = new MsDataSqlBuilder();
		// XDQ005 reports this at build time; the test checks the run-time guard behind it.
#pragma warning disable XDQ005
		CompiledDataQuery<SourceProduct, int, SourceProduct> compiled =
			DataQuery.Compile<SourceProduct, int, SourceProduct>(args =>
				DataQuery.For<SourceProduct>(DataQuerySource.Raw($"dbo.GetOrders({args.Value})")).Build());
#pragma warning restore XDQ005

		Assert.Throws<NotSupportedException>(() => compiled.Prepare(builder));
	}

	[Fact]
	public void Count_Should_Use_The_Source_Too()
	{
		var builder = new MsDataSqlBuilder();
		int customerId = 5;

		SqlQueryResult result = builder.BuildCount(
			DataQuery.For<SourceProduct>(DataQuerySource.Raw($"dbo.GetOrders({customerId})")).Build());

		Assert.Contains("FROM dbo.GetOrders(@p0) t0", result.Sql, StringComparison.Ordinal);
		Assert.Equal(5, Assert.Single(result.Parameters).Value);
	}

	[Fact]
	public void Update_And_Delete_Should_Reject_A_Source()
	{
		var builder = new MsDataSqlBuilder();
		DataQuery<SourceProduct, SourceProduct> query = DataQuery
			.For<SourceProduct>(DataQuerySource.Table("vw_ActiveProducts"))
			.Where(p => p.Id == 1)
			.Build();

		Assert.Throws<InvalidOperationException>(() => builder.BuildDelete(query));
		Assert.Throws<InvalidOperationException>(() =>
			builder.BuildUpdate(query, DataUpdater.For<SourceProduct>().SetProperty(p => p.IsActive, false)));
	}

	[Fact]
	public void Factories_Should_Validate_Their_Input()
	{
		Assert.Throws<ArgumentException>(() => DataQuerySource.Table(" "));
		Assert.Throws<ArgumentException>(() => DataQuerySource.Table("t", schema: " "));
		Assert.Throws<ArgumentNullException>(() => DataQuerySource.Raw(null!));
		Assert.Throws<ArgumentException>(() => DataQuerySource.Raw($" "));
		Assert.Throws<ArgumentNullException>(() => DataQuerySource.Subquery<SourceProduct, SourceProduct>(null!));
	}
}

[Table("Products")]
[DataRecord]
public sealed class SourceProduct
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public decimal Price { get; set; }
	public bool IsActive { get; set; }
	public int CategoryId { get; set; }
}
