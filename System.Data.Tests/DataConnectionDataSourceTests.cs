using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace System.Data.Tests;

/// <summary>S3: connection factories are backed by a <see cref="DbDataSource"/>.</summary>
public sealed class DataConnectionDataSourceTests
{
	private const string Memory = "Data Source=:memory:";

	private sealed class TrackingDataSource(string connectionString) : DbDataSource
	{
		public bool IsDisposed { get; private set; }

		public override string ConnectionString => connectionString;

		protected override DbConnection CreateDbConnection() => new SqliteConnection(connectionString);

		protected override void Dispose(bool disposing)
		{
			IsDisposed = true;
			base.Dispose(disposing);
		}
	}

	private sealed class TrackingFactory : DbProviderFactory
	{
		public static readonly TrackingFactory Instance = new();

		public TrackingDataSource? Last { get; private set; }

		public override DbConnection CreateConnection() => new SqliteConnection();

		public override DbDataSource CreateDataSource(string connectionString) => Last = new TrackingDataSource(connectionString);
	}

	[Fact]
	public void DataSourceFactory_CreatesConnectionsFromTheDataSource()
	{
		using DbDataSource dataSource = SqliteFactory.Instance.CreateDataSource(Memory);
		using var factory = new DataConnectionFactory(dataSource, SqlDialect.SQLite);

		using DbConnection connection = factory.CreateConnection();
		using DbConnection open = factory.CreateOpenConnection();

		Assert.Equal(dataSource.ConnectionString, connection.ConnectionString);
		Assert.Equal(ConnectionState.Open, open.State);
		Assert.Same(dataSource, factory.DataSource);
		Assert.Equal(DbProviders.SQLite.InvariantName, factory.ProviderInvariantName);
	}

	[Fact]
	public void DataSourceFactory_DoesNotDisposeABorrowedDataSource()
	{
		using var dataSource = new TrackingDataSource(Memory);
		var factory = new DataConnectionFactory(dataSource, SqlDialect.SQLite);

		factory.Dispose();

		Assert.False(dataSource.IsDisposed);
	}

	[Fact]
	public void ConnectionStringFactory_OwnsItsDataSource()
	{
		DbProviders.RegisterIfNotExists("Tracking.Sqlite", TrackingFactory.Instance);
		var factory = new DataConnectionFactory("Tracking.Sqlite", Memory, SqlDialect.SQLite);
		TrackingDataSource created = TrackingFactory.Instance.Last!;

		Assert.Same(created, factory.DataSource);
		Assert.Equal(Memory, factory.ConnectionString);
		factory.Dispose();
		Assert.True(created.IsDisposed);
	}

	[Fact]
	public void FactoryProvider_UsesTheDataSourcePath()
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = "Data Source=:memory:;Provider=Microsoft.Data.Sqlite" })
			.Build();
		using var provider = new DataConnectionFactoryProvider(configuration);

		var factory = Assert.IsType<DataConnectionFactory>(provider.GetFactory("Db"));

		Assert.DoesNotContain("Provider", factory.DataSource.ConnectionString, StringComparison.OrdinalIgnoreCase);
	}
}
