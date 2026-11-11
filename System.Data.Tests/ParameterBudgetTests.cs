using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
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
		Assert.Contains("32766", Assert.Throws<InvalidOperationException>(() => new LiteDataSqlBuilder().BuildSelect(Having(Ids(33000)))).Message, StringComparison.Ordinal);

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

	private static string JsonOf(IDataQuery<BudgetRow, int> query, out string sql)
	{
		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(query);
		sql = result.Sql;
		return (string)Assert.Single(result.Parameters).Value!;
	}

	private static IDataQuery<BudgetRow, int> Rows(System.Linq.Expressions.Expression<Func<BudgetRow, bool>> where) =>
		DataQuery.For<BudgetRow>().Where(where).Select(row => row.Id);

	[Fact]
	public void SqlServer_ExactlyAtTheLimit_IsJson_OneBelowIsNot()
	{
		Assert.Contains("OPENJSON", new MsDataSqlBuilder().BuildSelect(Having(Ids(2100))).Sql, StringComparison.Ordinal);
		Assert.Equal(2099, new MsDataSqlBuilder().BuildSelect(Having(Ids(2099))).Parameters.Count);
	}

	[Fact]
	public void SqlServer_JsonText_OfGuidDateOnlyTimeOnlyDecimal()
	{
		Guid guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
		Guid[] guids = [.. Enumerable.Repeat(guid, 2200)];
		DateOnly[] days = [.. Enumerable.Repeat(new DateOnly(2026, 3, 4), 2200)];
		TimeOnly[] times = [.. Enumerable.Repeat(new TimeOnly(5, 6, 7), 2200)];
		decimal[] amounts = [.. Enumerable.Repeat(12.5m, 2200)];

		string byGuid = JsonOf(Rows(r => guids.Contains(r.Token)), out string guidSql);
		string byDay = JsonOf(Rows(r => days.Contains(r.Day)), out string daySql);
		string byTime = JsonOf(Rows(r => times.Contains(r.At)), out string timeSql);
		string byAmount = JsonOf(Rows(r => amounts.Contains(r.Amount)), out string amountSql);

		Assert.StartsWith("[\"0f8fad5b-d9cb-469f-a165-70867728950e\",", byGuid, StringComparison.Ordinal);
		Assert.Contains("value uniqueidentifier", guidSql, StringComparison.Ordinal);
		Assert.StartsWith("[\"2026-03-04\",", byDay, StringComparison.Ordinal);
		Assert.Contains("value date", daySql, StringComparison.Ordinal);
		Assert.StartsWith("[\"05:06:07.0000000\",", byTime, StringComparison.Ordinal);
		Assert.Contains("value time", timeSql, StringComparison.Ordinal);
		Assert.StartsWith("[12.5,", byAmount, StringComparison.Ordinal);
		Assert.Contains("value decimal(38, 10)", amountSql, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_EnumStoredAsText_IsAStringList_AnsiColumn_IsVarchar()
	{
		GoldenStatus[] stages = [.. Enumerable.Repeat(GoldenStatus.Active, 2200)];
		GoldenStatus[] states = [.. Enumerable.Repeat(GoldenStatus.Active, 2200)];

		SqlQueryResult text = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().Where(order => stages.Contains(order.Stage)).Select(order => order.Id));
		SqlQueryResult number = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().Where(order => states.Contains(order.Status)).Select(order => order.Id));

		Assert.Contains("WITH (value varchar(max) '$')", text.Sql, StringComparison.Ordinal);
		Assert.StartsWith("[\"Active\",", (string)Assert.Single(text.Parameters).Value!, StringComparison.Ordinal);
		Assert.Contains("WITH (value int '$')", number.Sql, StringComparison.Ordinal);
		Assert.StartsWith("[1,", (string)Assert.Single(number.Parameters).Value!, StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_DecimalBeyondTenDecimals_IsRefused()
	{
		decimal[] amounts = [.. Enumerable.Repeat(0.12345678901m, 2200)];

		_ = Assert.Throws<NotSupportedException>(() => JsonOf(Rows(r => amounts.Contains(r.Amount)), out _));
	}

	[Fact] // trailing zeros past the tenth decimal change nothing a decimal(38, 10) column holds
	public void SqlServer_DecimalExactAtTenDecimals_Passes()
	{
		decimal[] amounts = [.. Enumerable.Repeat(1.00000000000m, 2200)];

		Assert.StartsWith("[1.00000000000,", JsonOf(Rows(r => amounts.Contains(r.Amount)), out _), StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_TimeSpanOutsideADay_IsRefused()
	{
		TimeSpan[] spans = [.. Enumerable.Repeat(TimeSpan.FromHours(25), 2200)];
		TimeSpan[] negative = [.. Enumerable.Repeat(TimeSpan.FromHours(-1), 2200)];
		TimeSpan[] fine = [.. Enumerable.Repeat(TimeSpan.FromHours(23), 2200)];

		_ = Assert.Throws<NotSupportedException>(() => JsonOf(Rows(r => spans.Contains(r.Span)), out _));
		_ = Assert.Throws<NotSupportedException>(() => JsonOf(Rows(r => negative.Contains(r.Span)), out _));
		Assert.StartsWith("[\"23:00:00.0000000\",", JsonOf(Rows(r => fine.Contains(r.Span)), out _), StringComparison.Ordinal);
	}

	[Fact]
	public void SqlServer_NonFiniteDouble_IsRefused()
	{
		double[] ratios = [.. Enumerable.Repeat(double.NaN, 2200)];

		_ = Assert.Throws<NotSupportedException>(() => JsonOf(Rows(r => ratios.Contains(r.Ratio)), out _));
	}
}

[Table("BudgetRows")]
[DataRecord]
public sealed class BudgetRow
{
	[Key]
	public int Id { get; set; }

	public Guid Token { get; set; }

	public DateOnly Day { get; set; }

	public TimeOnly At { get; set; }

	public decimal Amount { get; set; }

	public TimeSpan Span { get; set; }

	public double Ratio { get; set; }
}
