using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>S1: one DI scope, one connection scope — shared by the unit of work and every repository.</summary>
public sealed class DataUnitOfWorkScopeTests
{
	private static ServiceProvider Services(SharedSqliteDatabase database)
	{
		var services = new ServiceCollection();
		services.AddSingleton<IDataConnectionFactory>(new DataConnectionFactory("Microsoft.Data.Sqlite", database.ConnectionString));
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		services.AddXDataUnitOfWork();
		services.AddXDataRepository<Note>();
		return services.BuildServiceProvider();
	}

	[Fact]
	public async Task MixedResolution_UsesOneConnection()
	{
		using var database = new SharedSqliteDatabase();
		await using ServiceProvider provider = Services(database);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		IDataRepository<Note> injected = scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>();
		IDataRepository<Note> fromUnitOfWork = unitOfWork.GetRepository<Note>();

		Assert.Same(scope.ServiceProvider.GetRequiredService<IDataConnectionScope>(), unitOfWork.ConnectionScope);
		await using (IDataTransaction transaction = await unitOfWork.BeginTransactionAsync())
		{
			await injected.InsertAsync(new Note { Id = 1, Text = "injected" });
			await fromUnitOfWork.InsertAsync(new Note { Id = 2, Text = "from the unit of work" });
			await transaction.RollbackAsync();
		}

		Assert.Equal(0, database.Count());
	}

	[Fact]
	public async Task UnitOfWorkDisposal_DoesNotDisposeTheContainerScope()
	{
		using var database = new SharedSqliteDatabase();
		await using ServiceProvider provider = Services(database);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataConnectionScope connectionScope = scope.ServiceProvider.GetRequiredService<IDataConnectionScope>();
		await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().DisposeAsync();

		await using IDataTransaction transaction = await connectionScope.BeginTransactionAsync();
		Assert.True(connectionScope.HasActiveTransaction);
	}

	[Fact]
	public async Task ScopeDisposal_RollsBackAnOpenTransaction()
	{
		using var database = new SharedSqliteDatabase();
		await using ServiceProvider provider = Services(database);

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
			_ = await unitOfWork.BeginTransactionAsync();
			await unitOfWork.GetRepository<Note>().InsertAsync(new Note { Id = 1, Text = "left open" });
		}

		Assert.Equal(0, database.Count());
	}

	[Fact]
	public async Task UnitOfWorkFactory_OwnsItsScope()
	{
		using var database = new SharedSqliteDatabase();
		var connections = new DataConnectionScopeFactory(new DataConnectionFactory("Microsoft.Data.Sqlite", database.ConnectionString));
		var accessors = new DataSqlServiceAccessorFactory(new DataSqlMapper(), new DataSqlBuilderFactory());
		var factory = new DataUnitOfWorkFactory(connections, accessors, "Microsoft.Data.Sqlite");

		IDataUnitOfWork unitOfWork = await factory.CreateAsync();
		DbConnection connection = unitOfWork.ConnectionScope.Connection;
		await unitOfWork.GetRepository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
		await unitOfWork.DisposeAsync();

		Assert.Equal(ConnectionState.Closed, connection.State);
		Assert.Equal(1, database.Count());
	}

	[Fact]
	public void AddXDataUnitOfWork_ResolvesAlone()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddSingleton<IDataConnectionFactory>(new DataConnectionFactory("Microsoft.Data.Sqlite", database.ConnectionString));
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		services.AddXDataUnitOfWork();
		using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
		using IServiceScope scope = provider.CreateScope();

		Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>());
	}

	[Fact]
	public async Task GetRepository_ReplacesADisposedRepository()
	{
		using var database = new SharedSqliteDatabase();
		await using ServiceProvider provider = Services(database);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();

		IDataRepository<Note> first = unitOfWork.GetRepository<Note>();
		first.Dispose();
		IDataRepository<Note> second = unitOfWork.GetRepository<Note>();

		Assert.NotSame(first, second);
		Assert.Same(second, unitOfWork.GetRepository<Note>());
	}
}
