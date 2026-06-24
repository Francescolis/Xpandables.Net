namespace System.Data.Tests;

public sealed class DataSqlBuilderFactoryTests
{
    private readonly DataSqlBuilderFactory _factory = new();

    [Fact]
    public void Create_With_SqlServer_Dialect_Should_Return_MsDataSqlBuilder()
    {
		IDataSqlBuilder builder = _factory.Create(SqlDialect.SqlServer);
        Assert.IsType<MsDataSqlBuilder>(builder);
        Assert.Equal(SqlDialect.SqlServer, builder.Dialect);
    }

    [Fact]
    public void Create_With_PostgreSql_Dialect_Should_Return_PostgreDataSqlBuilder()
    {
		IDataSqlBuilder builder = _factory.Create(SqlDialect.PostgreSql);
        Assert.IsType<PostgreDataSqlBuilder>(builder);
        Assert.Equal(SqlDialect.PostgreSql, builder.Dialect);
    }

    [Fact]
    public void Create_With_MySql_Dialect_Should_Return_MyDataSqlBuilder()
    {
		IDataSqlBuilder builder = _factory.Create(SqlDialect.MySql);
        Assert.IsType<MyDataSqlBuilder>(builder);
        Assert.Equal(SqlDialect.MySql, builder.Dialect);
    }

    [Fact]
    public void Create_With_Oracle_Dialect_Should_Return_OracleDataSqlBuilder()
    {
		IDataSqlBuilder builder = _factory.Create(SqlDialect.Oracle);
        Assert.IsType<OracleDataSqlBuilder>(builder);
        Assert.Equal(SqlDialect.Oracle, builder.Dialect);
    }

    [Fact]
    public void Create_With_SQLite_Dialect_Should_Return_LiteDataSqlBuilder()
    {
		IDataSqlBuilder builder = _factory.Create(SqlDialect.SQLite);
        Assert.IsType<LiteDataSqlBuilder>(builder);
        Assert.Equal(SqlDialect.SQLite, builder.Dialect);
    }

    [Fact]
    public void Create_With_Unknown_Dialect_Should_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _factory.Create((SqlDialect)999));
    }

    [Fact]
    public void Create_With_Null_Provider_Should_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => _factory.Create(null!));
        Assert.Throws<ArgumentException>(() => _factory.Create(""));
    }

    [Fact]
    public void Create_With_Known_Provider_Should_Return_Builder()
    {
		IDataSqlBuilder builder = _factory.Create(DbProviders.MsSqlServer.InvariantName);
        Assert.NotNull(builder);
        Assert.IsType<MsDataSqlBuilder>(builder);
    }

    [Fact]
    public void Create_With_Unknown_Provider_Should_Throw()
    {
		ArgumentException ex = Assert.Throws<ArgumentException>(() => _factory.Create("Unknown.Provider"));
        Assert.Contains("Unknown database provider", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Create_With_Npgsql_Provider_Should_Return_PostgreSql()
    {
		IDataSqlBuilder builder = _factory.Create(DbProviders.PostgreSql.InvariantName);
        Assert.Equal(SqlDialect.PostgreSql, builder.Dialect);
    }

    [Fact]
    public void GetDialectFromProvider_With_Null_Should_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => DataSqlBuilderFactory.GetDialectFromProvider(null!));
        Assert.Throws<ArgumentException>(() => DataSqlBuilderFactory.GetDialectFromProvider(""));
    }

    [Fact]
    public void GetDialectFromProvider_With_Unknown_Should_Throw()
    {
        Assert.Throws<ArgumentException>(() => DataSqlBuilderFactory.GetDialectFromProvider("Some.Unknown"));
    }

    [Fact]
    public void Create_Should_Be_Reusable()
    {
		IDataSqlBuilder builder1 = _factory.Create(SqlDialect.SqlServer);
		IDataSqlBuilder builder2 = _factory.Create(SqlDialect.SqlServer);
        Assert.Same(builder1, builder2);
    }
}
