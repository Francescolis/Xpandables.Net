using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

public sealed class ServiceCollectionExtensionsTests
{
	[Fact]
	public void AddXDataConnectionFactoryProviders_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionFactoryProviders());
	}

	[Fact]
	public void AddXDataConnectionFactoryProviders_Should_Register_Services()
	{
		var services = new ServiceCollection();

		IServiceCollection result = services.AddXDataConnectionFactoryProviders();

		Assert.Same(services, result);
		Assert.Contains(services, s => s.ServiceType == typeof(IDataConnectionFactoryProvider));
		Assert.Contains(services, s => s.ServiceType == typeof(IDataConnectionScopeFactoryProvider));
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactoryProvider));
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionScopeFactoryProvider));
	}

	[Fact]
	public void AddXDataConnectionFactoryProvider_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionFactoryProvider());
	}

	[Fact]
	public void AddXDataConnectionFactoryProvider_Should_Register_Default()
	{
		var services = new ServiceCollection();

		services.AddXDataConnectionFactoryProvider();

		ServiceDescriptor descriptor = Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactoryProvider));
		Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
		Assert.Equal(typeof(DataConnectionFactoryProvider), descriptor.ImplementationType);
	}

	[Fact]
	public void AddXDataConnectionScopeFactoryProvider_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionScopeFactoryProvider());
	}

	[Fact]
	public void AddXDataConnectionScopeFactoryProvider_Should_Register_Default()
	{
		var services = new ServiceCollection();

		services.AddXDataConnectionScopeFactoryProvider();

		ServiceDescriptor descriptor = Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionScopeFactoryProvider));
		Assert.Equal(typeof(DataConnectionScopeFactoryProvider), descriptor.ImplementationType);
	}

	[Fact]
	public void AddXDataConnectionMsSqlServer_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionMsSqlServer("conn"));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataConnectionMsSqlServer(null!));
	}

	[Fact]
	public void AddXDataConnectionMsSqlServer_Should_Register_Factory()
	{
		var services = new ServiceCollection();

		services.AddXDataConnectionMsSqlServer("Server=localhost;");

		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}

	[Fact]
	public void AddXDataConnectionPostgreSql_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionPostgreSql("conn"));
	}

	[Fact]
	public void AddXDataConnectionPostgreSql_Should_Register_Factory()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionPostgreSql("Host=localhost;");
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}

	[Fact]
	public void AddXDataConnectionMySql_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionMySql("conn"));
	}

	[Fact]
	public void AddXDataConnectionMySql_Should_Register_Factory()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionMySql("Server=localhost;");
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}

	[Fact]
	public void AddXDataConnectionOracle_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionOracle("conn"));
	}

	[Fact]
	public void AddXDataConnectionOracle_Should_Register_Factory()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionOracle("Data Source=oracle;");
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}

	[Fact]
	public void AddXDataConnectionSQLite_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionSQLite("conn"));
	}

	[Fact]
	public void AddXDataConnectionSQLite_Should_Register_Factory()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionSQLite("Data Source=test.db;");
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}

	[Fact]
	public void AddXDataConnectionFactory_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionFactory("prov", "conn"));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataConnectionFactory(null!, "conn"));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataConnectionFactory("prov", null!));
	}

	[Fact]
	public void AddXDataConnectionFactory_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionFactory("Test.Provider", "conn");
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}

	[Fact]
	public void AddXDataUnitOfWork_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataUnitOfWork());
	}

	[Fact]
	public void AddXDataUnitOfWork_Should_Register_Services()
	{
		var services = new ServiceCollection();

		services.AddXDataUnitOfWork();

		Assert.Contains(services, s => s.ServiceType == typeof(IDataUnitOfWork));
		Assert.Contains(services, s => s.ServiceType == typeof(IDataConnectionScope) && s.Lifetime == ServiceLifetime.Scoped);
		Assert.DoesNotContain(services, s => s.ServiceType == typeof(IDataCommandInterceptor));
	}

	[Fact]
	public void AddXDataSqlMapper_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataSqlMapper());
	}

	[Fact]
	public void AddXDataSqlMapper_Should_Register_Default()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlMapper();
		ServiceDescriptor descriptor = Assert.Single(services, s => s.ServiceType == typeof(IDataSqlMapper));
		Assert.Equal(typeof(DataSqlMapper), descriptor.ImplementationType);
	}

	[Fact]
	public void AddXDataMsSqlBuilder_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataMsSqlBuilder());
	}

	[Fact]
	public void AddXDataMsSqlBuilder_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataMsSqlBuilder();
		Assert.Single(services, s => s.ServiceType == typeof(IDataSqlBuilder));
	}

	[Fact]
	public void AddXDataPostgreSqlBuilder_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataPostgreSqlBuilder());
	}

	[Fact]
	public void AddXDataMySqlBuilder_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataMySqlBuilder());
	}

	[Fact]
	public void AddXDataCommandInterceptor_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataCommandInterceptor());
	}

	[Fact]
	public void AddXDataCommandInterceptor_Should_Register_Default()
	{
		var services = new ServiceCollection();
		services.AddXDataCommandInterceptor();
		Assert.Single(services, s => s.ServiceType == typeof(IDataCommandInterceptor) && !s.IsKeyedService);
		Assert.Single(services, s => s.ServiceType == typeof(IDataCommandInterceptor) && s.IsKeyedService);
	}

	[Fact]
	public void AddXDataCommandInterceptor_With_Configure_Should_Work()
	{
		var services = new ServiceCollection();
		services.AddXDataCommandInterceptor(options =>
		{
			options.EnableSensitiveDataLogging = true;
			options.SlowCommandThreshold = TimeSpan.FromSeconds(1);
		});
		Assert.Single(services, s => s.ServiceType == typeof(IDataCommandInterceptor) && !s.IsKeyedService);
		Assert.Single(services, s => s.ServiceType == typeof(IDataCommandInterceptor) && s.IsKeyedService);
	}

	[Fact]
	public void AddXDataCommandInterceptor_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataCommandInterceptor<DataCommandInterceptor>());
	}

	[Fact]
	public void AddXDataCommandInterceptor_Generic_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataCommandInterceptor<DataCommandInterceptor>();
		Assert.Single(services, s => s.ServiceType == typeof(IDataCommandInterceptor) && !s.IsKeyedService);
		Assert.Single(services, s => s.ServiceType == typeof(IDataCommandInterceptor) && s.IsKeyedService);
	}

	[Fact]
	public void AddXDataRepository_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataRepository<DiEntity>());
	}

	[Fact]
	public void AddXDataRepository_Should_Register_Scoped()
	{
		var services = new ServiceCollection();

		services.AddXDataRepository<DiEntity>();

		ServiceDescriptor descriptor = Assert.Single(services, s => s.ServiceType == typeof(IDataRepository<DiEntity>));
		Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
	}

	[Fact]
	public void AddXDataRepositoryKeyed_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataRepositoryKeyed<DiEntity>("key"));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataRepositoryKeyed<DiEntity>(null!));
	}

	[Fact]
	public void AddXDataRepositoryKeyed_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataRepositoryKeyed<DiEntity>("mykey");
		Assert.Single(services, s => s.ServiceType == typeof(IDataRepository<DiEntity>));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFactory_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataSqlServiceAccessorFactory());
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFactory_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessorFactory();
		Assert.Single(services, s => s.ServiceType == typeof(IDataSqlServiceAccessorFactory));
	}

	[Fact]
	public void AddXDataSqlServiceAccessor_With_Two_Type_Params_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataSqlServiceAccessor<MsDataSqlBuilder, DataSqlMapper>());
	}

	[Fact]
	public void AddXDataSqlServiceAccessor_With_Two_Type_Params_Should_Register()
	{
		var services = new ServiceCollection();

		services.AddXDataSqlServiceAccessor<MsDataSqlBuilder, DataSqlMapper>();

		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlBuilder));
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlMapper));
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataSqlServiceAccessorFor(SqlDialect.SqlServer));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_Should_Throw_For_Unknown_Dialect()
	{
		var services = new ServiceCollection();
		Assert.Throws<ArgumentException>(() => services.AddXDataSqlServiceAccessorFor((SqlDialect)999));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_SqlServer_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SqlServer);
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_PostgreSql_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.PostgreSql);
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_MySql_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.MySql);
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_Oracle_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.Oracle);
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFor_SQLite_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SQLite);
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void AddXDataConnectionScopeFactory_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionScopeFactory());
	}

	[Fact]
	public void AddXDataConnectionScopeFactory_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionScopeFactory();
		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionScopeFactory));
	}

	[Fact]
	public void AddXDataConnectionScope_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataConnectionScope());
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataConnectionScope(null!));
	}

	[Fact]
	public void AddXDataConnectionScope_Should_Register_Scoped()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionScope();
		Assert.Contains(services, s => s.ServiceType == typeof(IDataConnectionScope));
	}

	[Fact]
	public void AddXDataConnectionScope_With_Factory_Should_Register_Scoped()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionScope(_ => new DataConnectionScope(new DiFakeConnection(), SqlDialect.SqlServer));
		ServiceDescriptor descriptor = Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionScope));
		Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
	}

	[Fact]
	public void AddXDataUnitOfWork_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataUnitOfWork<DataUnitOfWork>());
	}

	[Fact]
	public void AddXDataUnitOfWork_Generic_Should_Register_Scoped()
	{
		var services = new ServiceCollection();
		services.AddXDataUnitOfWork<DataUnitOfWork>();
		ServiceDescriptor descriptor = Assert.Single(services, s => s.ServiceType == typeof(IDataUnitOfWork));
		Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
	}

	[Fact]
	public void AddXDataUnitOfWorkKeyed_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataUnitOfWorkKeyed<DataUnitOfWork>("key"));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataUnitOfWorkKeyed<DataUnitOfWork>(null!));
	}

	[Fact]
	public void AddXDataUnitOfWorkKeyed_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataUnitOfWorkKeyed<DataUnitOfWork>("my-uow");
		Assert.Contains(services, s => s.ServiceType == typeof(IDataUnitOfWork));
	}

	[Fact]
	public void AddXDataRepository_With_Factory_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataRepository<DiEntity>(_ => null!));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataRepository<DiEntity>((Func<IServiceProvider, IDataConnectionScope>)null!));
	}

	[Fact]
	public void AddXDataRepository_With_Factory_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

		services.AddXDataRepository<DiEntity>(sp =>
		{
			var conn = new DiFakeConnection();
			conn.Open();
			return new DataConnectionScope(conn, SqlDialect.SqlServer);
		});

		Assert.Contains(services, s => s.ServiceType == typeof(IDataRepository<DiEntity>));
	}

	[Fact]
	public void AddXDataRepositoryKeyed_With_Factory_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXDataRepositoryKeyed<DiEntity>("k", _ => null!));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataRepositoryKeyed<DiEntity>(null!, _ => null!));
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXDataRepositoryKeyed<DiEntity>("k", null!));
	}

	[Fact]
	public void AddXDataRepository_Interface_Implementation_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataRepository<IDataRepository<DiEntity>, DataRepository<DiEntity>>());
	}

	[Fact]
	public void AddXDataRepository_Interface_Implementation_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataRepository<IDataRepository<DiEntity>, DataRepository<DiEntity>>();
		Assert.Single(services, s => s.ServiceType == typeof(IDataRepository<DiEntity>));
	}

	[Fact]
	public void AddXDataRepository_Keyed_Interface_Implementation_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataRepositoryKeyed<IDataRepository<DiEntity>, DataRepository<DiEntity>>("k"));
		Assert.Throws<ArgumentNullException>(() =>
			new ServiceCollection().AddXDataRepositoryKeyed<IDataRepository<DiEntity>, DataRepository<DiEntity>>(null!));
	}

	[Fact]
	public void AddXDataRepositoryKeyed_Interface_Implementation_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataRepositoryKeyed<IDataRepository<DiEntity>, DataRepository<DiEntity>>("myrepo");
		Assert.Single(services, s => s.ServiceType == typeof(IDataRepository<DiEntity>));
	}

	[Fact]
	public void AddXDataRepositoryKeyed_With_Factory_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataRepositoryKeyed<DiEntity>("key", _ =>
		{
			var conn = new DiFakeConnection();
			return new DataConnectionScope(conn, SqlDialect.SqlServer);
		});
		Assert.Contains(services, s => s.ServiceType == typeof(IDataRepository<DiEntity>));
	}

	[Fact]
	public void AddXDataRepository_With_Factory_Should_Dispose_Connection_When_Scope_Ends()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

		var connection = new TrackingDiConnection();
		services.AddXDataRepository<DiEntity>(_ => new DataConnectionScope(connection, SqlDialect.SqlServer));

		using ServiceProvider provider = services.BuildServiceProvider();

		// The repository owns its dedicated connection scope (Func-based constructor): ending the request scope disposes
		// the connection.
		using (IServiceScope scope = provider.CreateScope())
		{
			var repository = scope.ServiceProvider.GetRequiredService<IDataRepository<DiEntity>>();
			Assert.NotNull(repository);
			Assert.Equal(0, connection.DisposeCount);
		}

		Assert.Equal(1, connection.DisposeCount);
	}

	[Fact]
	public void AddXDataRepository_With_Factory_Should_Dispose_Every_Resolution()
	{
		var services = new ServiceCollection();
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

		var connections = new List<TrackingDiConnection>();
		services.AddXDataRepository<DiEntity>(_ =>
		{
			var conn = new TrackingDiConnection();
			connections.Add(conn);
			return new DataConnectionScope(conn, SqlDialect.SqlServer);
		}, ServiceLifetime.Transient);

		using ServiceProvider provider = services.BuildServiceProvider();

		// Transient repository: several resolutions in one scope each get their own connection, all released when the
		// scope ends.
		using (IServiceScope scope = provider.CreateScope())
		{
			for (int i = 0; i < 5; i++)
			{
				_ = scope.ServiceProvider.GetRequiredService<IDataRepository<DiEntity>>();
			}
		}

		Assert.Equal(5, connections.Count);
		Assert.All(connections, c => Assert.Equal(1, c.DisposeCount));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AddXDataRepository_Implementation_With_Factory_OwnsTheScope(bool keyed)
	{
		var services = new ServiceCollection();
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

		var connection = new TrackingDiConnection();
		Func<IServiceProvider, IDataConnectionScope> factory = _ => new DataConnectionScope(connection, SqlDialect.SqlServer);
		_ = keyed
			? services.AddXDataRepositoryKeyed<IDataRepository<DiEntity>, DataRepository<DiEntity>>("k", factory)
			: services.AddXDataRepository<IDataRepository<DiEntity>, DataRepository<DiEntity>>(factory);

		using ServiceProvider provider = services.BuildServiceProvider();
		using (IServiceScope scope = provider.CreateScope())
		{
			_ = keyed
				? scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<DiEntity>>("k")
				: scope.ServiceProvider.GetRequiredService<IDataRepository<DiEntity>>();
		}

		Assert.Equal(1, connection.DisposeCount);
	}

	[Fact]
	public void AddXDataSqlBuilder_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataSqlBuilder<MsDataSqlBuilder>());
	}

	[Fact]
	public void AddXDataSqlBuilder_Generic_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlBuilder<MsDataSqlBuilder>();
		Assert.Single(services, s => s.ServiceType == typeof(IDataSqlBuilder));
	}

	[Fact]
	public void AddXDataSqlMapper_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataSqlMapper<DataSqlMapper>());
	}

	[Fact]
	public void AddXDataConnectionFactoryProvider_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataConnectionFactoryProvider<DataConnectionFactoryProvider>());
	}

	[Fact]
	public void AddXDataConnectionScopeFactoryProvider_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataConnectionScopeFactoryProvider<DataConnectionScopeFactoryProvider>());
	}

	[Fact]
	public void AddXDataConnectionFactory_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataConnectionFactory<DataConnectionFactory>());
	}

	[Fact]
	public void AddXDataSqlServiceAccessorFactory_Generic_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataSqlServiceAccessorFactory<DataSqlServiceAccessorFactory>());
	}

	[Fact]
	public void AddXDataUnitOfWork_TInterface_TImplementation_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataUnitOfWork<IDataUnitOfWork, DataUnitOfWork>());
	}

	[Fact]
	public void AddXDataUnitOfWorkKeyed_TInterface_TImplementation_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataUnitOfWorkKeyed<IDataUnitOfWork, DataUnitOfWork>("k"));
	}

	[Fact]
	public void AddXDataSqlServiceAccessor_One_TypeParam_Should_Throw_For_Null()
	{
		Assert.Throws<ArgumentNullException>(() =>
			((IServiceCollection)null!).AddXDataSqlServiceAccessor<MsDataSqlBuilder>());
	}

	[Fact]
	public void AddXDataSqlServiceAccessor_One_TypeParam_Should_Register()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlServiceAccessor<MsDataSqlBuilder>();
		Assert.Contains(services, s => s.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void TryAdd_Prevents_Double_Registration_For_ConnectionFactory()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionMsSqlServer("Server=localhost;");
		services.AddXDataConnectionMsSqlServer("Server=other;");

		Assert.Single(services, s => s.ServiceType == typeof(IDataConnectionFactory));
	}
}

public sealed class DiEntity
{
	public int Id { get; set; }
}

public sealed class DiFakeConnection : DbConnection
{
	[AllowNull]
	public override string ConnectionString { get; set; } = "DataSource=:memory:";
	public override string Database => "test";
	public override string DataSource => ":memory:";
	public override string ServerVersion => "1.0";
	public override ConnectionState State { get; }

	public override void Open() { }
	public override void Close() { }
	public override void ChangeDatabase(string databaseName) { }
	protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction();
	protected override DbCommand CreateDbCommand() => new FakeDiCommand();
	protected override void Dispose(bool disposing) { base.Dispose(disposing); }
}

/// <summary>
/// A <see cref="DbConnection"/> that counts how many times it is disposed, used to prove the
/// factory-based repository registrations release their connection instead of leaking it.
/// </summary>
public sealed class TrackingDiConnection : DbConnection
{
	private ConnectionState _state;

	public int DisposeCount { get; private set; }

	[AllowNull]
	public override string ConnectionString { get; set; } = "DataSource=:memory:";
	public override string Database => "test";
	public override string DataSource => ":memory:";
	public override string ServerVersion => "1.0";
	public override ConnectionState State => _state;

	public override void Open() => _state = ConnectionState.Open;
	public override void Close() => _state = ConnectionState.Closed;
	public override void ChangeDatabase(string databaseName) { }
	protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction();
	protected override DbCommand CreateDbCommand() => new FakeDiCommand();

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			DisposeCount++;
			_state = ConnectionState.Closed;
		}

		base.Dispose(disposing);
	}
}

public sealed class FakeDiCommand : DbCommand
{
	[AllowNull]
	public override string CommandText { get; set; } = string.Empty;
	public override int CommandTimeout { get; set; }
	public override CommandType CommandType { get; set; }
	public override UpdateRowSource UpdatedRowSource { get; set; }
	public override bool DesignTimeVisible { get; set; }
	protected override DbConnection? DbConnection { get; set; }
	protected override DbTransaction? DbTransaction { get; set; }
	protected override DbParameterCollection DbParameterCollection => new FakeDbParameterCollection([]);
	public override void Cancel() { }
	public override int ExecuteNonQuery() => 0;
	public override object? ExecuteScalar() => 0;
	public override void Prepare() { }
	protected override DbParameter CreateDbParameter() => new FakeDbParameter();
	protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => new System.Data.DataTable().CreateDataReader();
}
