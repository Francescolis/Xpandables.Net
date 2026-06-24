using System.ComponentModel.DataAnnotations.Schema;
using System.Linq.Expressions;

namespace System.Data.Tests;

public sealed class SqlBuilderDialectTests
{
    [Fact]
    public void MsSqlBuilder_QuoteIdentifier_Should_Use_Brackets()
    {
        var builder = new MsDataSqlBuilder();
        Assert.Equal("[Test]", builder.QuoteIdentifier("Test"));
        Assert.Equal("[Test]", builder.QuoteIdentifier("[Test]"));
    }

    [Fact]
    public void MsSqlBuilder_ParameterPrefix_Should_Be_At()
    {
        var builder = new MsDataSqlBuilder();
        Assert.Equal("@", builder.ParameterPrefix);
    }

    [Fact]
    public void MsSqlBuilder_Dialect_Should_Be_SqlServer()
    {
        var builder = new MsDataSqlBuilder();
        Assert.Equal(SqlDialect.SqlServer, builder.Dialect);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_Should_Generate_Select_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id > 0)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.StartsWith("SELECT ", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FROM", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgreSqlBuilder_QuoteIdentifier_Should_Use_DoubleQuotes()
    {
        var builder = new PostgreDataSqlBuilder();
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("Test"));
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("\"Test\""));
    }

    [Fact]
    public void PostgreSqlBuilder_Dialect_Should_Be_PostgreSql()
    {
        var builder = new PostgreDataSqlBuilder();
        Assert.Equal(SqlDialect.PostgreSql, builder.Dialect);
    }

    [Fact]
    public void MySqlBuilder_QuoteIdentifier_Should_Use_Backticks()
    {
        var builder = new MyDataSqlBuilder();
        Assert.Equal("`Test`", builder.QuoteIdentifier("Test"));
        Assert.Equal("`Test`", builder.QuoteIdentifier("`Test`"));
    }

    [Fact]
    public void MySqlBuilder_Dialect_Should_Be_MySql()
    {
        var builder = new MyDataSqlBuilder();
        Assert.Equal(SqlDialect.MySql, builder.Dialect);
    }

    [Fact]
    public void OracleBuilder_QuoteIdentifier_Should_Use_DoubleQuotes()
    {
        var builder = new OracleDataSqlBuilder();
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("Test"));
    }

    [Fact]
    public void OracleBuilder_ParameterPrefix_Should_Be_Colon()
    {
        var builder = new OracleDataSqlBuilder();
        Assert.Equal(":", builder.ParameterPrefix);
    }

    [Fact]
    public void OracleBuilder_Dialect_Should_Be_Oracle()
    {
        var builder = new OracleDataSqlBuilder();
        Assert.Equal(SqlDialect.Oracle, builder.Dialect);
    }

    [Fact]
    public void LiteSqlBuilder_QuoteIdentifier_Should_Use_DoubleQuotes()
    {
        var builder = new LiteDataSqlBuilder();
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("Test"));
    }

    [Fact]
    public void LiteSqlBuilder_Dialect_Should_Be_SQLite()
    {
        var builder = new LiteDataSqlBuilder();
        Assert.Equal(SqlDialect.SQLite, builder.Dialect);
    }

    [Fact]
    public void MsSqlBuilder_BuildInsert_Should_Generate_Insert_SQL()
    {
        var builder = new MsDataSqlBuilder();
        var entity = new DialectTestEntity { Id = 0, Name = "Test" };

		SqlQueryResult result = builder.BuildInsert(entity);

        Assert.StartsWith("INSERT INTO", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("VALUES", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildDelete_Should_Generate_Delete_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id == 5)
            .Build();

		SqlQueryResult result = builder.BuildDelete(spec);

        Assert.StartsWith("DELETE FROM", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildUpdate_Should_Generate_Update_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataUpdater<DialectTestEntity> updater = DataUpdater.For<DialectTestEntity>()
            .SetProperty(e => e.Name, "Updated");
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id == 1)
            .Build();

		SqlQueryResult result = builder.BuildUpdate(spec, updater);

        Assert.StartsWith("UPDATE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SET", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildCount_Should_Generate_Count_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>().Build();

		SqlQueryResult result = builder.BuildCount<DialectTestEntity, DialectTestEntity>(spec);

        Assert.Contains("COUNT(*)", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_AppendPaging_With_Skip_And_Take()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .OrderBy(e => e.Id)
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FETCH NEXT", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_AppendPaging_With_Take_Only()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("TOP", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgreSqlBuilder_BuildInsert_Should_Generate_Insert_SQL()
    {
        var builder = new PostgreDataSqlBuilder();
        var entity = new DialectTestEntity { Id = 0, Name = "Test" };

		SqlQueryResult result = builder.BuildInsert(entity);

        Assert.StartsWith("INSERT INTO", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MySqlBuilder_BuildSelect_Should_Generate_Select_SQL()
    {
        var builder = new MyDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>().Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.StartsWith("SELECT ", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OracleBuilder_AppendPaging_Should_Use_OFFSET_FETCH()
    {
        var builder = new OracleDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .OrderBy(e => e.Id)
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FETCH NEXT", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LiteSqlBuilder_AppendPaging_Should_Use_LIMIT_OFFSET()
    {
        var builder = new LiteDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("LIMIT", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgreSqlBuilder_AppendPaging_Should_Use_LIMIT_OFFSET()
    {
        var builder = new PostgreDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("LIMIT", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MySqlBuilder_AppendPaging_Should_Use_LIMIT_OFFSET()
    {
        var builder = new MyDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("LIMIT", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildSelect_With_Distinct_Should_Include_DISTINCT()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Distinct()
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("DISTINCT", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildDelete_Without_Predicate_Should_Have_No_Where()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>().Build();

		SqlQueryResult result = builder.BuildDelete(spec);

        Assert.DoesNotContain("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetTableName_Should_Return_TableAttribute_If_Present()
    {
        var builder = new MsDataSqlBuilder();
        string tableName = builder.GetTableName<TableAttributedEntity>();

        Assert.Equal("[MyTable]", tableName);
    }

    [Fact]
    public void GetTableName_Should_Return_Type_Name_If_No_Attribute()
    {
        var builder = new MsDataSqlBuilder();
        string tableName = builder.GetTableName<DialectTestEntity>();

        Assert.Equal("[DialectTestEntity]", tableName);
    }
}

public sealed class DialectTestEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

[Table("MyTable")]
public sealed class TableAttributedEntity
{
    public int Id { get; set; }
}
