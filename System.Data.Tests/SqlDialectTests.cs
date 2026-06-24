namespace System.Data.Tests;

public sealed class SqlDialectTests
{
    [Fact]
    public void SqlDialect_Should_Have_SqlServer_Value()
    {
        Assert.Equal(0, (int)SqlDialect.SqlServer);
    }

    [Fact]
    public void SqlDialect_Should_Have_PostgreSql_Value()
    {
        Assert.Equal(1, (int)SqlDialect.PostgreSql);
    }

    [Fact]
    public void SqlDialect_Should_Have_MySql_Value()
    {
        Assert.Equal(2, (int)SqlDialect.MySql);
    }

    [Fact]
    public void SqlDialect_Should_Have_Oracle_Value()
    {
        Assert.Equal(3, (int)SqlDialect.Oracle);
    }

    [Fact]
    public void SqlDialect_Should_Have_SQLite_Value()
    {
        Assert.Equal(4, (int)SqlDialect.SQLite);
    }

    [Fact]
    public void SqlDialect_Should_Contain_All_Expected_Values()
    {
		SqlDialect[] values = Enum.GetValues<SqlDialect>();
        Assert.Contains(SqlDialect.SqlServer, values);
        Assert.Contains(SqlDialect.PostgreSql, values);
        Assert.Contains(SqlDialect.MySql, values);
        Assert.Contains(SqlDialect.Oracle, values);
        Assert.Contains(SqlDialect.SQLite, values);
    }
}
