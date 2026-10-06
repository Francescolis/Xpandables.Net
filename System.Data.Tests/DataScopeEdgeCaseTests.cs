using System.Transactions;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Ambient transactions, savepoints after the outer commit, keyed repositories, factory disposal and directly registered interceptors.</summary>
public sealed class DataScopeEdgeCaseTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

	[Fact]
	public async Task AmbientParticipant_DisposedUncommitted_AbortsTheAmbientTransaction()
	{
		await using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite);
		using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
		Transaction current = Transaction.Current!;

		await using (await scope.BeginTransactionAsync())
		{
		}

		Assert.Equal(TransactionStatus.Aborted, current.TransactionInformation.Status);
	}

	[Fact]
	public async Task AmbientTransaction_OnAnAlreadyOpenConnection_EnlistsIt()
	{
		var connection = new EnlistmentTrackingConnection("Data Source=:memory:");
		await using var scope = new DataConnectionScope(connection, SqlDialect.SQLite);
		await scope.EnsureOpenAsync();

		using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		Assert.Same(Transaction.Current, connection.Enlisted);
	}

	[Fact]
	public async Task UnreleasedSavepoint_DisposedAfterTheOuterCommit_DoesNotThrow()
	{
		await using SqliteDb db = await CreateAsync();

		await using (IDataTransaction outer = await db.Scope.BeginTransactionAsync())
		{
			IDataTransaction savepoint = await db.Scope.BeginSavepointAsync();
			await db.Repository<Note>().InsertAsync(new Note { Id = 1, Text = "a" });
			await outer.CommitAsync();
			await savepoint.DisposeAsync();
		}

		Assert.Equal(1L, await db.ScalarAsync("SELECT COUNT(*) FROM Notes"));
	}

	[Theory]
	[InlineData("keyed")]
	[InlineData("typed")]
	[InlineData("typed-keyed")]
	public async Task UnitOfWorkGenericRegistrations_Resolve(string form)
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddSingleton<IDataConnectionFactory>(new DataConnectionFactory("Microsoft.Data.Sqlite", database.ConnectionString));
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		services.AddXDataConnectionScopeFactory();
		services.AddXDataConnectionScope();
		_ = form switch
		{
			"keyed" => services.AddXDataUnitOfWorkKeyed<DataUnitOfWork>("k"),
			"typed" => services.AddXDataUnitOfWork<IDataUnitOfWork, DataUnitOfWork>(),
			_ => services.AddXDataUnitOfWorkKeyed<IDataUnitOfWork, DataUnitOfWork>("k"),
		};
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataUnitOfWork unitOfWork = form == "typed"
			? scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>()
			: scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>("k");

		Assert.Same(scope.ServiceProvider.GetRequiredService<IDataConnectionScope>(), unitOfWork.ConnectionScope);
	}

	public interface INoteRepository : IDataRepository<Note>;

	public sealed class NoteRepository(IDataConnectionScope connectionScope, IDataSqlServiceAccessor sqlServiceAccessor)
		: DataRepository<Note>(connectionScope, sqlServiceAccessor), INoteRepository
	{
		public IDataConnectionScope Scope => ConnectionScope;
	}

	[Theory]
	[InlineData(null)]
	[InlineData("k")]
	public async Task BuilderCustomRepository_WithoutAnInterceptorParameter_Resolves(string? key)
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		Action<DataBuilder> configure = data => data.UseSqlite(database.ConnectionString).AddRepository<INoteRepository, NoteRepository>();
		_ = key is null ? services.AddXData(configure) : services.AddXData(key, configure);
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		var repository = (NoteRepository)(key is null
			? scope.ServiceProvider.GetRequiredService<INoteRepository>()
			: scope.ServiceProvider.GetRequiredKeyedService<INoteRepository>(key));

		Assert.Same(
			key is null ? scope.ServiceProvider.GetRequiredService<IDataConnectionScope>() : scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>(key),
			repository.Scope);
	}

	[Fact]
	public async Task FlatKeyedRepository_TargetsTheKeyedDatabase()
	{
		using var main = new SharedSqliteDatabase();
		using var reporting = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(main.ConnectionString));
		services.AddXData("reporting", data => data.UseSqlite(reporting.ConnectionString));
		services.AddXDataRepositoryKeyed<Note>("reporting");
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<Note>>("reporting").InsertAsync(new Note { Id = 1, Text = "r" });

		Assert.Equal((0L, 1L), (main.Count(), reporting.Count()));
	}

	[Fact]
	public void FactoryProvider_DisposesTheFactoriesItBuilt()
	{
		DbProviders.RegisterIfNotExists("Review.Tracking.Sqlite", TrackingFactory.Instance);
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = "Data Source=:memory:;Provider=Review.Tracking.Sqlite" })
			.Build();
		var provider = new DataConnectionFactoryProvider(configuration);
		_ = provider.GetFactory("Db", "Review.Tracking.Sqlite");
		TrackingDataSource built = TrackingFactory.Instance.Last!;

		provider.Dispose();

		Assert.True(built.IsDisposed);
	}

	public sealed class DirectInterceptor(DataCommandInterceptorChainTests.CallLog log) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			log.Calls.Add("direct");
			return ValueTask.CompletedTask;
		}
	}

	[Fact]
	public async Task AddXData_KeepsADirectlyRegisteredInterceptor()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddSingleton<DataCommandInterceptorChainTests.CallLog>();
		services.AddSingleton<IDataCommandInterceptor, DirectInterceptor>();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(["direct"], provider.GetRequiredService<DataCommandInterceptorChainTests.CallLog>().Calls);
	}

	private sealed class EnlistmentTrackingConnection(string connectionString) : SqliteConnection(connectionString)
	{
		public Transaction? Enlisted { get; private set; }

		public override void EnlistTransaction(Transaction? transaction) => Enlisted = transaction;
	}

	private sealed class TrackingDataSource(string connectionString) : System.Data.Common.DbDataSource
	{
		public bool IsDisposed { get; private set; }

		public override string ConnectionString => connectionString;

		protected override System.Data.Common.DbConnection CreateDbConnection() => new SqliteConnection(connectionString);

		protected override void Dispose(bool disposing)
		{
			IsDisposed = true;
			base.Dispose(disposing);
		}
	}

	private sealed class TrackingFactory : System.Data.Common.DbProviderFactory
	{
		public static readonly TrackingFactory Instance = new();

		public TrackingDataSource? Last { get; private set; }

		public override System.Data.Common.DbConnection CreateConnection() => new SqliteConnection();

		public override System.Data.Common.DbDataSource CreateDataSource(string connectionString) => Last = new TrackingDataSource(connectionString);
	}
}
