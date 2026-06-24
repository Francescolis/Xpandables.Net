using System.Data.Common;

namespace System.Data.Tests;

public sealed class DbProvidersTests
{
    [Fact]
    public void MsSqlServer_InvariantName_Should_Be_Correct()
    {
        Assert.Equal("Microsoft.Data.SqlClient", DbProviders.MsSqlServer.InvariantName);
    }

    [Fact]
    public void MsSqlServer_DisplayName_Should_Be_Correct()
    {
        Assert.Equal("Microsoft SQL Server", DbProviders.MsSqlServer.DisplayName);
    }

    [Fact]
    public void PostgreSql_InvariantName_Should_Be_Correct()
    {
        Assert.Equal("Npgsql", DbProviders.PostgreSql.InvariantName);
    }

    [Fact]
    public void PostgreSql_DisplayName_Should_Be_Correct()
    {
        Assert.Equal("PostgreSQL", DbProviders.PostgreSql.DisplayName);
    }

    [Fact]
    public void MySql_InvariantName_Should_Be_Correct()
    {
        Assert.Equal("MySqlConnector", DbProviders.MySql.InvariantName);
    }

    [Fact]
    public void MySql_DisplayName_Should_Be_Correct()
    {
        Assert.Equal("MySQL", DbProviders.MySql.DisplayName);
    }

    [Fact]
    public void Oracle_InvariantName_Should_Be_Correct()
    {
        Assert.Equal("Oracle.ManagedDataAccess.Client", DbProviders.Oracle.InvariantName);
    }

    [Fact]
    public void Oracle_DisplayName_Should_Be_Correct()
    {
        Assert.Equal("Oracle Database", DbProviders.Oracle.DisplayName);
    }

    [Fact]
    public void SQLite_InvariantName_Should_Be_Correct()
    {
        Assert.Equal("Microsoft.Data.Sqlite", DbProviders.SQLite.InvariantName);
    }

    [Fact]
    public void SQLite_DisplayName_Should_Be_Correct()
    {
        Assert.Equal("SQLite", DbProviders.SQLite.DisplayName);
    }

    [Fact]
    public void GetFactory_Should_Throw_For_Unregistered_Provider()
    {
        var ex = Assert.Throws<ArgumentException>(() => DbProviders.GetFactory("Unregistered.Provider"));
        Assert.Contains("not registered", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetFactory_Should_Throw_For_Null_Or_Whitespace()
    {
        Assert.Throws<ArgumentNullException>(() => DbProviders.GetFactory(null!));
        Assert.Throws<ArgumentException>(() => DbProviders.GetFactory(""));
        Assert.Throws<ArgumentException>(() => DbProviders.GetFactory("   "));
    }

    [Fact]
    public void TryGetFactory_Should_Return_False_For_Null_Or_Whitespace()
    {
        Assert.False(DbProviders.TryGetFactory(null!, out _));
        Assert.False(DbProviders.TryGetFactory("", out _));
        Assert.False(DbProviders.TryGetFactory("   ", out _));
    }

    [Fact]
    public void TryGetFactory_Should_Return_False_For_Unregistered()
    {
        Assert.False(DbProviders.TryGetFactory("Nonexistent", out var factory));
        Assert.Null(factory);
    }

    [Fact]
    public void IsRegistered_Should_Return_False_For_Null_Or_Whitespace()
    {
        Assert.False(DbProviders.IsRegistered(null!));
        Assert.False(DbProviders.IsRegistered(""));
        Assert.False(DbProviders.IsRegistered("   "));
    }

    [Fact]
    public void IsRegistered_Should_Return_False_For_Unregistered()
    {
        Assert.False(DbProviders.IsRegistered("Fake.Provider"));
    }

    [Fact]
    public void RegisterIfNotExists_Should_Throw_For_Invalid_Args()
    {
        Assert.Throws<ArgumentNullException>(() => DbProviders.RegisterIfNotExists(null!, new FakeDbProviderFactory()));
        Assert.Throws<ArgumentException>(() => DbProviders.RegisterIfNotExists("", new FakeDbProviderFactory()));
        Assert.Throws<ArgumentNullException>(() => DbProviders.RegisterIfNotExists("Test", null!));
    }

    [Fact]
    public void RegisterIfNotExists_Should_Register_And_Return_True()
    {
        const string testProvider = "Xpandables.TestProvider";
        var factory = new FakeDbProviderFactory();

        bool result = DbProviders.RegisterIfNotExists(testProvider, factory);

        Assert.True(result);
        Assert.True(DbProviders.IsRegistered(testProvider));
    }

    [Fact]
    public void RegisterIfNotExists_Should_Return_False_If_Already_Registered()
    {
        const string testProvider = "Xpandables.TestProvider2";
        var factory = new FakeDbProviderFactory();

        DbProviders.RegisterIfNotExists(testProvider, factory);
        bool result = DbProviders.RegisterIfNotExists(testProvider, factory);

        Assert.False(result);
    }
}

internal sealed class FakeDbProviderFactory : DbProviderFactory
{
    public override DbConnection CreateConnection() => new FakeDbConnection();
}

internal sealed class FakeDbConnection : DbConnection
{
    public override string ConnectionString { get; set; } = string.Empty;
    public override string Database => "Test";
    public override string DataSource => ":memory:";
    public override string ServerVersion => string.Empty;
    public override ConnectionState State => ConnectionState.Closed;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
    protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    public override void ChangeDatabase(string databaseName) { }
    public override void Close() { }
    public override void Open() { }
}
