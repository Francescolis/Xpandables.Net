using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

/// <summary>SQLite has no schemas: a table's schema is dropped unless the dialect is told it names an attached database.</summary>
public sealed class SqliteSchemaTests
{
	[Fact]
	public void Sqlite_WritesTheBareTable()
	{
		string sql = new LiteDataSqlBuilder().BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id)).Sql;

		Assert.Contains("FROM \"Customers\"", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("\"sales\"", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SchemaAsAttachedDatabase_KeepsTheSchema()
	{
		string sql = new DataSqlBuilder(new SqliteDialect { SchemaAsAttachedDatabase = true })
			.BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id)).Sql;

		Assert.Contains("FROM \"sales\".\"Customers\"", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void OtherDialects_KeepTheSchema()
	{
		string sql = new MsDataSqlBuilder().BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id)).Sql;

		Assert.Contains("FROM [sales].[Customers]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SchemaAsAttachedDatabase_ReachesTheBuilder_ThroughDataBuilder()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseDataSource(SqliteFactory.Instance.CreateDataSource("Data Source=:memory:"), SqlDialect.SQLite)
			.UseSqlDialect(new SqliteDialect { SchemaAsAttachedDatabase = true }));
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		string sql = scope.ServiceProvider.GetRequiredService<IDataSqlServiceAccessor>().DataSqlBuilder
			.BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id)).Sql;

		Assert.Contains("\"sales\".\"Customers\"", sql, StringComparison.Ordinal);
	}
}
