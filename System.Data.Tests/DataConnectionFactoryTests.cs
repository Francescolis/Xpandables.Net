using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace System.Data.Tests;

public sealed class DataConnectionFactoryTests
{
	[Fact]
	public void Constructor_Should_Throw_For_Invalid_Provider()
	{
		Assert.Throws<ArgumentNullException>(() => new DataConnectionFactory(null!, "connStr"));
		Assert.Throws<ArgumentException>(() => new DataConnectionFactory("", "connStr"));
		Assert.Throws<ArgumentException>(() => new DataConnectionFactory("   ", "connStr"));
	}

	[Fact]
	public void Constructor_Should_Throw_For_Invalid_ConnectionString()
	{
		string provider = "Xpandables.TestFactoryProvider_ConnStr";
		DbProviderFactories.RegisterFactory(provider, new FakeDbProviderFactoryForFactory());

		// The explicit-dialect overload is used so this exercises connection-string validation rather
		// than dialect inference, which would reject this synthetic provider name first.
		Assert.Throws<ArgumentException>(() => new DataConnectionFactory(provider, null!, SqlDialect.SqlServer));
		Assert.Throws<ArgumentException>(() => new DataConnectionFactory(provider, "", SqlDialect.SqlServer));
		Assert.Throws<ArgumentException>(() => new DataConnectionFactory(provider, "   ", SqlDialect.SqlServer));
	}

	[Fact]
	public void Constructor_Should_Throw_For_Unregistered_Provider()
	{
		ArgumentException ex = Assert.Throws<ArgumentException>(() => new DataConnectionFactory("Unregistered.Provider", "connStr"));
		Assert.Contains("not registered", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Constructor_Should_Set_Properties()
	{
		string provider = "Xpandables.TestFactoryProvider";
		string connStr = "Server=test;Database=test;";
		DbProviderFactories.RegisterFactory(provider, new FakeDbProviderFactoryForFactory());

		var factory = new DataConnectionFactory(provider, connStr, SqlDialect.SqlServer);

		Assert.Equal(provider, factory.ProviderInvariantName);
		Assert.Equal(connStr, factory.ConnectionString);
	}

	[Fact]
	public void CreateConnection_Should_Return_Connection_With_ConnectionString()
	{
		string provider = "Xpandables.TestFactoryProvider2";
		string connStr = "Host=localhost;";
		DbProviderFactories.RegisterFactory(provider, new FakeDbProviderFactoryForFactory());

		var factory = new DataConnectionFactory(provider, connStr, SqlDialect.SqlServer);
		using DbConnection connection = factory.CreateConnection();

		Assert.NotNull(connection);
		Assert.Equal(connStr, connection.ConnectionString);
	}

	[Fact]
	public void CreateOpenConnection_Should_Return_Open_Connection()
	{
		string provider = "Xpandables.TestFactoryProvider3";
		string connStr = "Database=test;";
		DbProviderFactories.RegisterFactory(provider, new FakeDbProviderFactoryForFactory());

		var factory = new DataConnectionFactory(provider, connStr, SqlDialect.SqlServer);
		using DbConnection connection = factory.CreateOpenConnection();

		Assert.Equal(ConnectionState.Open, connection.State);
	}

	[Fact]
	public async Task CreateOpenConnectionAsync_Should_Return_Open_Connection()
	{
		string provider = "Xpandables.TestFactoryProvider4";
		string connStr = "Database=test;";
		DbProviderFactories.RegisterFactory(provider, new FakeDbProviderFactoryForFactory());

		var factory = new DataConnectionFactory(provider, connStr, SqlDialect.SqlServer);
		await using DbConnection connection = await factory.CreateOpenConnectionAsync();

		Assert.Equal(ConnectionState.Open, connection.State);
	}

	[Fact]
	public void ProviderInvariantName_Should_Be_Correct()
	{
		string provider = "Xpandables.TestFactoryProvider5";
		DbProviderFactories.RegisterFactory(provider, new FakeDbProviderFactoryForFactory());

		var factory = new DataConnectionFactory(provider, "conn", SqlDialect.SqlServer);
		Assert.Equal(provider, factory.ProviderInvariantName);
	}
}

internal sealed class FakeDbProviderFactoryForFactory : DbProviderFactory
{
	public override DbConnection CreateConnection() => new FakeConnectionForFactory();
}

internal sealed class FakeConnectionForFactory : DbConnection
{
	[AllowNull]
	public override string ConnectionString { get; set; } = string.Empty;
	public override string Database => "test";
	public override string DataSource => ":memory:";
	public override string ServerVersion => "1.0";
	private ConnectionState _state;
	public override ConnectionState State => _state;

	public override void Open() => _state = ConnectionState.Open;
	public override void Close() => _state = ConnectionState.Closed;
	public override void ChangeDatabase(string databaseName) { }
	protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction();
	protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
}
