using System.Collections.Concurrent;
using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>The data registrations: lifetimes that hold, keyed services on their database, the last explicit call wins.</summary>
public sealed class DataRegistrationTests
{
	private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

	[Fact]
	public async Task ScopedInterceptor_RegisteredDirectly_IsOnePerScope()
	{
		using var database = new SharedSqliteDatabase();
		var seen = new ConcurrentBag<Guid>();
		var services = new ServiceCollection();
		services.AddSingleton(seen);
		services.AddScoped<IDataCommandInterceptor, ScopedInterceptor>();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		await InsertInAScopeAsync(provider, 1);
		await InsertInAScopeAsync(provider, 2);

		Assert.Equal(2, seen.Distinct().Count());
	}

	[Fact]
	public async Task ScopedInterceptor_ThroughTheApi_IsOnePerScope()
	{
		using var database = new SharedSqliteDatabase();
		var seen = new ConcurrentBag<Guid>();
		var services = new ServiceCollection();
		services.AddSingleton(seen);
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>().AddInterceptor<ScopedInterceptor>(ServiceLifetime.Scoped));
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		await InsertInAScopeAsync(provider, 1);
		await InsertInAScopeAsync(provider, 2);

		Assert.Equal(2, seen.Distinct().Count());
	}

	[Fact]
	public async Task DirectInterceptors_AllJoinTheChain()
	{
		using var database = new SharedSqliteDatabase();
		var seen = new ConcurrentBag<string>();
		var services = new ServiceCollection();
		services.AddSingleton(seen);
		services.AddSingleton<IDataCommandInterceptor>(new NamedInterceptor("a", seen));
		services.AddSingleton<IDataCommandInterceptor>(new NamedInterceptor("b", seen));
		services.AddXDataCommandInterceptor<NamedInterceptorC>();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		await InsertInAScopeAsync(provider, 1);

		Assert.Equal(["a", "b", "c"], seen.Distinct().Order());
	}

	[Fact]
	public async Task KeyedRepositoryImplementation_WorksOnItsDatabase()
	{
		using var main = new SharedSqliteDatabase();
		using var reporting = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(main.ConnectionString));
		services.AddXData("reporting", data => data.UseSqlite(reporting.ConnectionString));
		services.AddXDataRepositoryKeyed<DataScopeEdgeCaseTests.INoteRepository, DataScopeEdgeCaseTests.NoteRepository>("reporting");
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredKeyedService<DataScopeEdgeCaseTests.INoteRepository>("reporting").InsertAsync(new Note { Id = 1, Text = "r" });

		Assert.Equal(0, main.Count());
		Assert.Equal(1, reporting.Count());
	}

	[Fact]
	public async Task KeyedUnitOfWorkImplementation_WorksOnItsDatabase()
	{
		using var main = new SharedSqliteDatabase();
		using var reporting = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(main.ConnectionString));
		services.AddXData("reporting", data => data.UseSqlite(reporting.ConnectionString));
		services.AddXDataUnitOfWorkKeyed<ReportingUnitOfWork>("reporting");
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>("reporting");

		Assert.Same(scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("reporting"), unitOfWork.ConnectionScope);
	}

	[Fact]
	public void SqlServiceAccessor_KeepsAMapperRegisteredBefore()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlMapper<ForwardingMapper>();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SQLite);

		Assert.Equal(typeof(ForwardingMapper), Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IDataSqlMapper)).ImplementationType);
	}

	[Fact]
	public void SingletonRepositories_AreRefused()
	{
		var services = new ServiceCollection();

		Assert.Throws<ArgumentOutOfRangeException>(() => services.AddXDataRepository<Note>(ServiceLifetime.Singleton));
		Assert.Throws<ArgumentOutOfRangeException>(() =>
			services.AddXDataRepository<DataScopeEdgeCaseTests.INoteRepository, DataScopeEdgeCaseTests.NoteRepository>(ServiceLifetime.Singleton));
	}

	[Fact]
	public void Repositories_AreScopedByDefault_AndTheLastExplicitCallWins()
	{
		var services = new ServiceCollection();
		services.AddXDataRepository<Note>();
		services.AddXDataRepository<DataScopeEdgeCaseTests.INoteRepository, DataScopeEdgeCaseTests.NoteRepository>();
		services.AddXDataRepository<DataScopeEdgeCaseTests.INoteRepository, OtherNoteRepository>();

		Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IDataRepository<Note>)).Lifetime);
		Assert.Equal(typeof(OtherNoteRepository), Assert.Single(services, descriptor => descriptor.ServiceType == typeof(DataScopeEdgeCaseTests.INoteRepository)).ImplementationType);
	}

	[Fact]
	public void ExplicitConnection_TheLastCallWins()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionSQLite("Data Source=first");
		services.AddXDataConnectionSQLite("Data Source=second");
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IDataConnectionFactory));
		Assert.Contains("second", provider.GetRequiredService<IDataConnectionFactory>().ConnectionString, StringComparison.Ordinal);
	}

	[Fact]
	public async Task TypedUnitOfWork_RegistersWhatItNeeds()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXDataConnectionSQLite(database.ConnectionString);
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SQLite);
		services.AddXDataUnitOfWork<IDataUnitOfWork, DataUnitOfWork>();
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>());
	}

	[Fact]
	public void Repositories_InOneCall_AreTyped()
	{
		var services = new ServiceCollection();
		services.AddXDataRepositories(ServiceLifetime.Scoped, DataRepositoryRegistration.For<DataScopeEdgeCaseTests.INoteRepository, OtherNoteRepository>());

		Assert.Equal(typeof(OtherNoteRepository), Assert.Single(services, descriptor => descriptor.ServiceType == typeof(DataScopeEdgeCaseTests.INoteRepository)).ImplementationType);
		Assert.Throws<ArgumentNullException>(() => services.AddXDataRepositories(ServiceLifetime.Scoped, [null!]));
	}

	[Fact]
	public void AddXData_TwiceForADatabase_Throws()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite("Data Source=a"));
		services.AddXData("k", data => data.UseSqlite("Data Source=b"));

		Assert.Throws<InvalidOperationException>(() => services.AddXData(data => data.UseSqlite("Data Source=c")));
		Assert.Throws<InvalidOperationException>(() => services.AddXData("k", data => data.UseSqlite("Data Source=d")));
	}

	private static async Task InsertInAScopeAsync(ServiceProvider provider, int id)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = id, Text = "x" });
	}

	public sealed class ScopedInterceptor(ConcurrentBag<Guid> seen) : IDataCommandInterceptor
	{
		private readonly Guid _id = Guid.NewGuid();

		public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			seen.Add(_id);
			return default;
		}

		public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

		public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
	}

	public class NamedInterceptor(string name, ConcurrentBag<string> seen) : IDataCommandInterceptor
	{
		public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			seen.Add(name);
			return default;
		}

		public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

		public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
	}

	public sealed class NamedInterceptorC(ConcurrentBag<string> seen) : NamedInterceptor("c", seen);

	// Private: the repository generator of this test assembly does not register it.
	private sealed class OtherNoteRepository(IDataConnectionScope connectionScope, IDataSqlServiceAccessor sqlServiceAccessor)
		: DataRepository<Note>(connectionScope, sqlServiceAccessor), DataScopeEdgeCaseTests.INoteRepository;

	public sealed class ReportingUnitOfWork(IDataConnectionScope connectionScope, IDataSqlServiceAccessor sqlServiceAccessor)
		: DataUnitOfWork(connectionScope, sqlServiceAccessor);

	public sealed class ForwardingMapper : IDataSqlMapper
	{
		private readonly DataSqlMapper _inner = new();

		public TResult MapToResult<TResult>(DbDataReader reader) => _inner.MapToResult<TResult>(reader);

		public TResult MapToScalar<TResult>(DbDataReader reader) => _inner.MapToScalar<TResult>(reader);

		public TResult MapToResult<TData, TResult>(IDataQuery<TData, TResult> query, DbDataReader reader)
			where TData : class => _inner.MapToResult(query, reader);
	}
}
