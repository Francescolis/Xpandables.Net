using System.Text.RegularExpressions;

namespace System.Data.Tests;

/// <summary>E1: no statement past the dialect's parameter limit; SQL Server sends a large list as one JSON array.</summary>
public sealed class ParameterBudgetTests
{
	private static int[] Ids(int count) => [.. Enumerable.Range(1, count)];

	private static IDataQuery<GoldenOrder, int> Having(int[] ids) =>
		DataQuery.For<GoldenOrder>().Where(order => ids.Contains(order.Id)).Select(order => order.Id);

	[Fact]
	public void SqlServer_ListBelowTheBudget_StaysAnInList()
	{
		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(Having(Ids(2099)));

		Assert.DoesNotContain("OPENJSON", result.Sql, StringComparison.Ordinal);
		Assert.Equal(2099, result.Parameters.Count);
	}

	[Fact]
	public void SqlServer_ListAtTheBudget_IsOneJsonParameter()
	{
		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(Having(Ids(3000)));

		Assert.Contains("IN (SELECT value FROM OPENJSON(@p0) WITH (value int '$'))", result.Sql, StringComparison.Ordinal);
		SqlParameter json = Assert.Single(result.Parameters);
		Assert.StartsWith("[1,2,3,", Assert.IsType<string>(json.Value), StringComparison.Ordinal);
		Assert.EndsWith(",3000]", (string)json.Value!, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_SecondList_GoesToJson()
	{
		int[] first = Ids(1500);
		int[] second = Ids(1500);

		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().Where(order => first.Contains(order.Id) && second.Contains(order.Quantity)).Select(order => order.Id));

		Assert.Equal(1501, result.Parameters.Count);
		Assert.Single(Regex.Matches(result.Sql, "OPENJSON"));
	}

	[Fact]
	public void SqlServer_StringList_IsReadAsNvarchar_AndDatesAsDatetime2()
	{
		string[] names = [.. Ids(2200).Select(id => $"n\"{id}")];
		DateTime[] dates = [.. Ids(2200).Select(id => new DateTime(2026, 1, 1).AddMinutes(id))];

		SqlQueryResult byName = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().Where(order => names.Contains(order.Name)).Select(order => order.Id));
		SqlQueryResult byDate = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().Where(order => dates.Contains(order.Created)).Select(order => order.Id));

		Assert.Contains("WITH (value nvarchar(max) '$')", byName.Sql, StringComparison.Ordinal);
		Assert.StartsWith("[\"n\\u0022", (string)Assert.Single(byName.Parameters).Value!, StringComparison.Ordinal);
		Assert.Contains("WITH (value datetime2 '$')", byDate.Sql, StringComparison.Ordinal);
		Assert.StartsWith("[\"2026-01-01T00:01:00.0000000\"", (string)Assert.Single(byDate.Parameters).Value!, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_ListWhoseFirstValueIsNull_IsStillTypedFromTheColumn()
	{
		DateTime?[] dates = [null, .. Ids(2200).Select(id => (DateTime?)new DateTime(2026, 1, 1).AddMinutes(id))];

		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().Where(order => dates.Contains(order.Shipped)).Select(order => order.Id));

		Assert.Contains("WITH (value datetime2 '$')", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_ParametersWrittenAfterAList_CannotCrossTheLimit()
	{
		int[] ids = Ids(2000);
		var query = DataQuery.For<GoldenOrder>().Where(order => ids.Contains(order.Id));
		for (int n = 0; n < 150; n++)
		{
			int quantity = n;
			query = query.Where(order => order.Quantity != quantity);
		}

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
			() => new MsDataSqlBuilder().BuildSelect(query.Select(order => order.Id)));

		Assert.Contains("SqlServer", exception.Message, StringComparison.Ordinal);
		Assert.Contains("2100", exception.Message, StringComparison.Ordinal);
		Assert.Contains("2150", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void PostgreSql_OverTheLimit_Throws_NamingDialectLimitAndCount()
	{
		var builder = new PostgreDataSqlBuilder(new DataSqlBuilderOptions { UseCollectionParameters = false });

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => builder.BuildSelect(Having(Ids(70000))));

		Assert.Contains("PostgreSql", exception.Message, StringComparison.Ordinal);
		Assert.Contains("65535", exception.Message, StringComparison.Ordinal);
		Assert.Contains("70000", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Sqlite_OverTheLimit_Throws() =>
		Assert.Contains("999", Assert.Throws<InvalidOperationException>(() => new LiteDataSqlBuilder().BuildSelect(Having(Ids(1000)))).Message, StringComparison.Ordinal);

	[Fact]
	public void Oracle_LimitsAreOneThousandRowsAndTheCommandCeiling() =>
		Assert.Equal((65535, 1000), (new OracleDataSqlBuilder().MaxParametersPerCommand, new OracleDataSqlBuilder().MaxRowsPerInsert));

	[Fact]
	public void Oracle_SplitsAListOfThousands_WithoutReachingItsLimit()
	{
		SqlQueryResult result = new OracleDataSqlBuilder().BuildSelect(Having(Ids(2500)));

		Assert.Equal(2500, result.Parameters.Count);
		Assert.Equal(3, Regex.Matches(result.Sql, @"IN \(").Count);
	}
}
