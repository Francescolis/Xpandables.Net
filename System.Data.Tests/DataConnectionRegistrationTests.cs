using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using static System.Data.Tests.DataConnectionLeaseTests;

namespace System.Data.Tests;

/// <summary>
/// One connection scope per database per container scope: the unit of work and the injected repositories share
/// it, and so share its transaction.
/// </summary>
public sealed class DataConnectionRegistrationTests : IAsyncLifetime
{
	private readonly string _path = Path.Combine(Path.GetTempPath(), $"xp-registration-{Guid.NewGuid():N}.db");
	private readonly string _auditPath = Path.Combine(Path.GetTempPath(), $"xp-registration-audit-{Guid.NewGuid():N}.db");
	private CountingDataSource _main = null!;
	private CountingDataSource _audit = null!;

	private string ConnectionString => $"Data Source={_path};Pooling=False;Default Timeout=30";

	public async Task InitializeAsync()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		_main = new CountingDataSource(ConnectionString);
		_audit = new CountingDataSource($"Data Source={_auditPath};Pooling=False;Default Timeout=30");
		await CreateTableAsync(_main);
		await CreateTableAsync(_audit);
	}

	public async Task DisposeAsync()
	{
		await _main.DisposeAsync();
		await _audit.DisposeAsync();
		SqliteConnection.ClearAllPools();
		foreach (string path in new[] { _path, _auditPath })
		{
			foreach (string file in new[] { path, path + "-wal", path + "-shm" })
			{
				try { File.Delete(file); } catch (IOException) { }
			}
		}
	}

	// ---------------------------------------------------------------- default database

	[Fact]
	public async Task TheUnitOfWork_AndInjectedRepositories_ShareTheContainersScope()
	{
		await using ServiceProvider provider = DefaultDatabase().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
			IDataRepository<LeaseItem> injected = scope.ServiceProvider.GetRequiredService<IDataRepository<LeaseItem>>();

			Assert.Same(scope.ServiceProvider.GetRequiredService<IDataConnectionScope>(), unitOfWork.ConnectionScope);
			Assert.Same(injected, scope.ServiceProvider.GetRequiredService<IDataRepository<LeaseItem>>());

			await using (IDataTransaction transaction = await unitOfWork.BeginTransactionAsync())
			{
				await injected.InsertAsync(new LeaseItem { Name = "injected", Quantity = 1 });
				await unitOfWork.GetRepository<LeaseItem>().InsertAsync(new LeaseItem { Name = "unit of work", Quantity = 1 });
				Assert.Equal(2, await injected.CountAsync(AllItems()));

				await transaction.RollbackAsync();
			}

			Assert.Equal(0, await injected.CountAsync(AllItems()));
		}
	}

	[Fact]
	public async Task DisposingTheUnitOfWork_LeavesTheScopeToTheContainer()
	{
		await using ServiceProvider provider = DefaultDatabase().BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		IDataConnectionScope connectionScope = unitOfWork.ConnectionScope;
		await unitOfWork.DisposeAsync();

		await using DataConnectionLease lease = await connectionScope.LeaseAsync();
		Assert.Equal(ConnectionState.Open, lease.Connection.State);
	}

	[Fact]
	public async Task AUnitOfWorkFromTheFactory_OwnsItsScope()
	{
		ServiceCollection services = DefaultDatabase();
		await using ServiceProvider provider = services.BuildServiceProvider();

		DataUnitOfWorkFactory factory = new(
			provider.GetRequiredService<IDataConnectionScopeFactory>(),
			provider.GetRequiredService<IDataSqlServiceAccessorFactory>(),
			DbProviders.SQLite.InvariantName);

		IDataUnitOfWork unitOfWork = factory.Create();
		IDataConnectionScope connectionScope = unitOfWork.ConnectionScope;
		await unitOfWork.DisposeAsync();

		await Assert.ThrowsAsync<ObjectDisposedException>(async () => await connectionScope.LeaseAsync());
	}

	[Fact]
	public async Task EachContainerScope_GetsItsOwnConnectionScope()
	{
		await using ServiceProvider provider = DefaultDatabase().BuildServiceProvider();

		IDataConnectionScope first;
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			first = scope.ServiceProvider.GetRequiredService<IDataConnectionScope>();
			Assert.Same(first, scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().ConnectionScope);
		}

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			Assert.NotSame(first, scope.ServiceProvider.GetRequiredService<IDataConnectionScope>());
		}

		await Assert.ThrowsAsync<ObjectDisposedException>(async () => await first.LeaseAsync());
	}

	// ---------------------------------------------------------------- named databases

	[Fact]
	public async Task ANamedDatabase_HasOneScopePerContainerScope_SharedByItsUnitOfWorkAndRepositories()
	{
		await using ServiceProvider provider = NamedDatabases().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

		IDataConnectionScope first;
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IServiceProvider services = scope.ServiceProvider;
			first = services.GetRequiredKeyedService<IDataConnectionScope>("main");
			IDataUnitOfWork unitOfWork = services.GetRequiredKeyedService<IDataUnitOfWork>("main");
			IDataRepository<LeaseItem> injected = services.GetRequiredKeyedService<IDataRepository<LeaseItem>>("main");

			Assert.Same(first, services.GetRequiredKeyedService<IDataConnectionScope>("main"));
			Assert.Same(first, unitOfWork.ConnectionScope);
			Assert.Equal(SqlDialect.SQLite, first.Dialect);

			await using (IDataTransaction transaction = await unitOfWork.BeginTransactionAsync())
			{
				await injected.InsertAsync(new LeaseItem { Name = "injected", Quantity = 1 });
				Assert.Equal(1, await unitOfWork.GetRepository<LeaseItem>().CountAsync(AllItems()));
				Assert.Equal(1, _main.Opened);
				await transaction.CommitAsync();
			}

			Assert.Equal(1, await injected.CountAsync(AllItems()));
		}

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			Assert.NotSame(first, scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("main"));
		}

		Assert.Equal(0, _main.OpenNow);
	}

	[Fact]
	public async Task NamedDatabases_AreKeptApart()
	{
		await using ServiceProvider provider = NamedDatabases().BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IServiceProvider services = scope.ServiceProvider;

		IDataRepository<LeaseItem> main = services.GetRequiredKeyedService<IDataRepository<LeaseItem>>("main");
		IDataRepository<LeaseItem> audit = services.GetRequiredKeyedService<IDataRepository<LeaseItem>>("audit");
		Assert.NotSame(
			services.GetRequiredKeyedService<IDataConnectionScope>("main"),
			services.GetRequiredKeyedService<IDataConnectionScope>("audit"));

		await using (IDataTransaction transaction = await services.GetRequiredKeyedService<IDataUnitOfWork>("main").BeginTransactionAsync())
		{
			await main.InsertAsync(new LeaseItem { Name = "main", Quantity = 1 });
			await audit.InsertAsync(new LeaseItem { Name = "audit", Quantity = 1 });

			// The audit database is not in main's transaction: its insert leased a connection and is already there.
			Assert.Equal(0, _audit.OpenNow);
			Assert.Equal(1, _main.OpenNow);
			await transaction.RollbackAsync();
		}

		Assert.Equal(0, await main.CountAsync(AllItems()));
		Assert.Equal(1, await audit.CountAsync(AllItems()));
	}

	[Fact]
	public void AddXDataSource_ValidatesItsArguments()
	{
		ServiceCollection services = new();

		Assert.Throws<ArgumentNullException>(() => IDataExtensions.AddXDataSource(null!, "main", SqlDialect.SQLite));
		Assert.ThrowsAny<ArgumentException>(() => services.AddXDataSource(null!, SqlDialect.SQLite));
		Assert.ThrowsAny<ArgumentException>(() => services.AddXDataSource(" ", SqlDialect.SQLite));
		Assert.ThrowsAny<ArgumentException>(() => services.AddXDataRepository<LeaseItem>(" "));
	}

	[Fact]
	public async Task ANamedDatabase_WithoutItsDataSource_FailsAtResolution()
	{
		ServiceCollection services = new();
		services.AddXDataSource("missing", SqlDialect.SQLite);
		services.AddXDataRepository<LeaseItem>("missing");
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		Assert.Throws<InvalidOperationException>(
			() => scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<LeaseItem>>("missing"));
	}

	// ---------------------------------------------------------------- lifetimes

	private static readonly string[] Registrations =
	[
		"AddXDataRepository<TData>",
		"AddXDataRepository<TData>(factory)",
		"AddXDataRepositoryKeyed<TData>",
		"AddXDataRepositoryKeyed<TData>(factory)",
		"AddXDataRepository<TRepository, TImplementation>",
		"AddXDataRepository<TRepository, TImplementation>(factory)",
		"AddXDataRepositoryKeyed<TRepository, TImplementation>",
		"AddXDataRepositoryKeyed<TRepository, TImplementation>(factory)",
		"AddXDataRepositories(types)",
		"AddXDataRepositories(assemblies)",
	];

	public static TheoryData<string> RepositoryRegistrations() => [.. Registrations];

	[Theory]
	[MemberData(nameof(RepositoryRegistrations))]
	public void ASingletonRepository_IsRejected(string registration)
	{
		ServiceCollection services = new();

		ArgumentException exception = Assert.ThrowsAny<ArgumentException>(
			() => Register(services, registration, ServiceLifetime.Singleton));

		Assert.Contains("singleton", exception.Message, StringComparison.OrdinalIgnoreCase);
		Assert.Empty(services);
	}

	// The two AddXDataRepositories overloads take the lifetime first and have no default.
	public static TheoryData<string> RepositoryRegistrationsWithADefault() =>
		[.. Registrations.Where(name => !name.StartsWith("AddXDataRepositories", StringComparison.Ordinal))];

	[Theory]
	[MemberData(nameof(RepositoryRegistrationsWithADefault))]
	public void Repositories_AreScopedByDefault(string registration)
	{
		ServiceCollection services = new();

		Register(services, registration, lifetime: null);

		ServiceDescriptor descriptor = Assert.Single(services, d => typeof(IDataRepository).IsAssignableFrom(d.ServiceType));
		Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
	}

	[Theory]
	[MemberData(nameof(RepositoryRegistrations))]
	public void TransientRepositories_AreStillAllowed(string registration)
	{
		ServiceCollection services = new();

		Register(services, registration, ServiceLifetime.Transient);

		ServiceDescriptor[] repositories = [.. services.Where(d => typeof(IDataRepository).IsAssignableFrom(d.ServiceType))];
		Assert.Contains(repositories, d => d.ServiceType == typeof(ILeaseItemRepository) || d.ServiceType == typeof(IDataRepository<LeaseItem>));
		Assert.All(repositories, d => Assert.Equal(ServiceLifetime.Transient, d.Lifetime));
	}

	// ---------------------------------------------------------------- helpers

	private ServiceCollection DefaultDatabase()
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddXDataConnectionSQLite(ConnectionString);
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SQLite);
		services.AddXDataSqlServiceAccessorFactory();
		services.AddXDataSqlBuilderOptions();
		services.AddXDataUnitOfWork();
		services.AddXDataRepository<LeaseItem>();
		return services;
	}

	private ServiceCollection NamedDatabases()
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddKeyedSingleton<DbDataSource>("main", _main);
		services.AddKeyedSingleton<DbDataSource>("audit", _audit);
		services.AddXDataSource("main", SqlDialect.SQLite);
		services.AddXDataSource("audit", SqlDialect.SQLite);
		services.AddXDataRepository<LeaseItem>("main");
		services.AddXDataRepository<LeaseItem>("audit");
		return services;
	}

	private static void Register(ServiceCollection services, string registration, ServiceLifetime? lifetime)
	{
		static IDataConnectionScope Factory(IServiceProvider _) => throw new NotSupportedException();

		ServiceLifetime value = lifetime ?? default;
		switch (registration, lifetime.HasValue)
		{
			case ("AddXDataRepository<TData>", true): services.AddXDataRepository<LeaseItem>(value); break;
			case ("AddXDataRepository<TData>", false): services.AddXDataRepository<LeaseItem>(); break;
			case ("AddXDataRepository<TData>(factory)", true): services.AddXDataRepository<LeaseItem>(Factory, value); break;
			case ("AddXDataRepository<TData>(factory)", false): services.AddXDataRepository<LeaseItem>(Factory); break;
			case ("AddXDataRepositoryKeyed<TData>", true): services.AddXDataRepositoryKeyed<LeaseItem>("key", value); break;
			case ("AddXDataRepositoryKeyed<TData>", false): services.AddXDataRepositoryKeyed<LeaseItem>("key"); break;
			case ("AddXDataRepositoryKeyed<TData>(factory)", true): services.AddXDataRepositoryKeyed<LeaseItem>("key", Factory, value); break;
			case ("AddXDataRepositoryKeyed<TData>(factory)", false): services.AddXDataRepositoryKeyed<LeaseItem>("key", Factory); break;
			case ("AddXDataRepository<TRepository, TImplementation>", true): services.AddXDataRepository<ILeaseItemRepository, LeaseItemRepository>(value); break;
			case ("AddXDataRepository<TRepository, TImplementation>", false): services.AddXDataRepository<ILeaseItemRepository, LeaseItemRepository>(); break;
			case ("AddXDataRepository<TRepository, TImplementation>(factory)", true): services.AddXDataRepository<ILeaseItemRepository, LeaseItemRepository>(Factory, value); break;
			case ("AddXDataRepository<TRepository, TImplementation>(factory)", false): services.AddXDataRepository<ILeaseItemRepository, LeaseItemRepository>(Factory); break;
			case ("AddXDataRepositoryKeyed<TRepository, TImplementation>", true): services.AddXDataRepositoryKeyed<ILeaseItemRepository, LeaseItemRepository>("key", value); break;
			case ("AddXDataRepositoryKeyed<TRepository, TImplementation>", false): services.AddXDataRepositoryKeyed<ILeaseItemRepository, LeaseItemRepository>("key"); break;
			case ("AddXDataRepositoryKeyed<TRepository, TImplementation>(factory)", true): services.AddXDataRepositoryKeyed<ILeaseItemRepository, LeaseItemRepository>("key", Factory, value); break;
			case ("AddXDataRepositoryKeyed<TRepository, TImplementation>(factory)", false): services.AddXDataRepositoryKeyed<ILeaseItemRepository, LeaseItemRepository>("key", Factory); break;
			case ("AddXDataRepositories(types)", true): services.AddXDataRepositories(value, (typeof(ILeaseItemRepository), typeof(LeaseItemRepository))); break;
			case ("AddXDataRepositories(assemblies)", true): services.AddXDataRepositories(value, [typeof(LeaseItemRepository).Assembly]); break;
			default: throw new ArgumentOutOfRangeException(nameof(registration), registration, null);
		}
	}

	public interface ILeaseItemRepository : IDataRepository<LeaseItem>;

	public sealed class LeaseItemRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
		: DataRepository<LeaseItem>(scope, accessor), ILeaseItemRepository;
}
