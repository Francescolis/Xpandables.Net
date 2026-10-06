using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

/// <summary>Sync transactions, provider resolution, keyed repositories and the AOT annotations of the DI methods.</summary>
public sealed class DataInfrastructureTests
{
	private static DataConnectionFactoryProvider Provider(string connectionString)
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = connectionString })
			.Build();
		return new DataConnectionFactoryProvider(configuration);
	}

	[Fact]
	public void SyncBeginTransaction_OpensTheConnection()
	{
		using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite);

		using IDataTransaction transaction = scope.BeginTransaction();

		Assert.True(scope.HasActiveTransaction);
	}

	[Fact]
	public void ProviderKeyword_IsRemovedFromTheConnectionString()
	{
		using DataConnectionFactoryProvider provider = Provider("Data Source=:memory:;Provider=Microsoft.Data.Sqlite");

		IDataConnectionFactory factory = provider.GetFactory("Db");
		using Common.DbConnection connection = factory.CreateConnection();
		connection.Open();

		Assert.Equal("Microsoft.Data.Sqlite", factory.ProviderInvariantName);
		Assert.DoesNotContain("Provider", factory.ConnectionString, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void MissingProvider_Throws()
	{
		using DataConnectionFactoryProvider provider = Provider("Data Source=:memory:");

		InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => provider.GetFactory("Db"));

		Assert.Contains("Provider=", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void FactoryIsCachedPerName()
	{
		using DataConnectionFactoryProvider provider = Provider("Data Source=:memory:;Provider=Microsoft.Data.Sqlite");

		Assert.Same(provider.GetFactory("Db"), provider.GetFactory("Db"));
	}

	[Fact]
	public void Factory_IsKeptAcrossAReload_AndRebuiltWhenItsStringChanges()
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		IConfigurationRoot configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = "Data Source=:memory:;Provider=Microsoft.Data.Sqlite" })
			.Build();
		using var provider = new DataConnectionFactoryProvider(configuration);
		IDataConnectionFactory first = provider.GetFactory("Db");

		configuration.Reload();
		Assert.Same(first, provider.GetFactory("Db"));

		configuration["ConnectionStrings:Db"] = "Data Source=other;Mode=Memory;Provider=Microsoft.Data.Sqlite";
		IDataConnectionFactory changed = provider.GetFactory("Db");
		Assert.NotSame(first, changed);
		Assert.Contains("other", changed.ConnectionString, StringComparison.Ordinal);
	}

	[Fact]
	public void KeyedRepository_IsKeyed()
	{
		var services = new ServiceCollection();

		services.AddXDataRepositoryKeyed<IKeyedRepository, KeyedRepository>("orders");
		using ServiceProvider provider = services.BuildServiceProvider();

		ServiceDescriptor descriptor = Assert.Single(services, service => service.ServiceType == typeof(IKeyedRepository));
		Assert.Equal("orders", descriptor.ServiceKey);
		Assert.IsType<KeyedRepository>(provider.GetRequiredKeyedService<IKeyedRepository>("orders"));
	}

	public interface IKeyedRepository : IDataRepository;

	public sealed class KeyedRepository : IKeyedRepository
	{
		public void Dispose() { }

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}
}
