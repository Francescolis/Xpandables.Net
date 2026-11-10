using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>COUNT with DISTINCT, the ORDER BY flag of paging, row limits and EXISTS.</summary>
public sealed class SqlBuilderStatementShapeTests
{
	public static TheoryData<string> Dialects => ["Ms", "My", "Oracle", "Lite", "Postgre"];

	private static DataSqlBuilder Builder(string dialect) => dialect switch
	{
		"Ms" => new MsDataSqlBuilder(),
		"My" => new MyDataSqlBuilder(),
		"Oracle" => new OracleDataSqlBuilder(),
		"Lite" => new LiteDataSqlBuilder(),
		_ => new PostgreDataSqlBuilder(),
	};

	private static async Task<SqliteDb> TicketsAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Tickets (Id INTEGER PRIMARY KEY, Status INTEGER NOT NULL, ParentId INTEGER NULL)",
		"INSERT INTO Tickets (Id, Status, ParentId) VALUES (1, 0, NULL), (2, 1, 1), (3, 1, NULL), (4, 2, 2)");

	[Fact]
	public async Task DistinctCount_CountsDistinctRows()
	{
		await using SqliteDb db = await TicketsAsync();
		IDataQuery<Ticket, TicketStatus> statuses = DataQuery.For<Ticket>().Distinct().Select(t => t.Status);

		SqlQueryResult count = db.Builder.BuildCount(statuses);
		List<long> total = await db.QueryAsync(count, reader => reader.GetInt64(0));

		Assert.Equal([3L], total);
	}

	[Theory]
	[MemberData(nameof(Dialects))]
	public void DistinctCount_SelectsDistinctColumns(string dialect)
	{
		IDataQuery<Ticket, TicketStatus> statuses = DataQuery.For<Ticket>().Distinct().Select(t => t.Status);

		string sql = Builder(dialect).BuildCount(statuses).Sql;

		Assert.Contains("SELECT DISTINCT", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SubquerySourceWithOrderBy_OuterUnorderedPagingAllowed_SqlServer()
	{
		IDataQuery<Ticket, Ticket> inner = DataQuery.For<Ticket>().OrderBy(t => t.Id).Take(10).Build();
		IDataQuery<Ticket, Ticket> outer = DataQuery.For<Ticket>(DataQuerySource.Subquery(inner)).Skip(1).Take(2).Build();

		string sql = new MsDataSqlBuilder(new DataSqlBuilderOptions { AllowUnorderedPaging = true }).BuildSelect(outer).Sql;

		Assert.EndsWith("ORDER BY (SELECT NULL) OFFSET 1 ROWS FETCH NEXT 2 ROWS ONLY", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SubquerySourceWithOrderBy_OuterUnorderedPagingAllowed_Oracle()
	{
		IDataQuery<Ticket, Ticket> inner = DataQuery.For<Ticket>().OrderBy(t => t.Id).Take(10).Build();
		IDataQuery<Ticket, Ticket> outer = DataQuery.For<Ticket>(DataQuerySource.Subquery(inner)).Skip(1).Take(2).Build();

		string sql = new OracleDataSqlBuilder(new DataSqlBuilderOptions { AllowUnorderedPaging = true }).BuildSelect(outer).Sql;

		Assert.EndsWith(" t0 OFFSET 1 ROWS FETCH NEXT 2 ROWS ONLY", sql, StringComparison.Ordinal);
	}

	[Theory]
	[MemberData(nameof(Dialects))]
	public void Exists_UsesExistsNotCount(string dialect)
	{
		IDataQuery<Ticket, Ticket> query = DataQuery.For<Ticket>().Where(t => t.Status == TicketStatus.Active).OrderBy(t => t.Id).Build();

		string sql = Builder(dialect).BuildExists(query).Sql;

		Assert.StartsWith("SELECT CASE WHEN EXISTS (", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("COUNT", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("ORDER BY", sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Exists_ReturnsTrueAndFalse()
	{
		await using SqliteDb db = await TicketsAsync();

		List<long> found = await db.QueryAsync(
			db.Builder.BuildExists(DataQuery.For<Ticket>().Where(t => t.Status == TicketStatus.Active).Build()), r => r.GetInt64(0));
		List<long> missing = await db.QueryAsync(
			db.Builder.BuildExists(DataQuery.For<Ticket>().Where(t => t.Id > 100).Build()), r => r.GetInt64(0));

		Assert.Equal([1L], found);
		Assert.Equal([0L], missing);
	}

	[Theory]
	[InlineData("Ms", "TOP 2")]
	[InlineData("My", "LIMIT 2")]
	[InlineData("Oracle", "FETCH NEXT 2 ROWS ONLY")]
	[InlineData("Lite", "LIMIT 2")]
	[InlineData("Postgre", "LIMIT 2")]
	public void SelectWithLimit_EmitsDialectLimit(string dialect, string expected)
	{
		IDataQuery<Ticket, Ticket> query = DataQuery.For<Ticket>().OrderBy(t => t.Id).Build();

		string sql = Builder(dialect).BuildSelect(query, limit: 2).Sql;

		Assert.Contains(expected, sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SelectWithLimit_SmallerTakeWins()
	{
		IDataQuery<Ticket, Ticket> query = DataQuery.For<Ticket>().OrderBy(t => t.Id).Take(1).Build();

		string sql = new LiteDataSqlBuilder().BuildSelect(query, limit: 2).Sql;

		Assert.Contains("LIMIT 1", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("LIMIT 2", sql, StringComparison.Ordinal);
	}
}
