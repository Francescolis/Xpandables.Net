using System.Collections;
using System.Data;
using System.Data.Common;
using System.Events.Data.Scripts;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace System.Events.Tests;

/// <summary>
/// A real database with the event tables. The ADO.NET stores are only meaningful against one: their
/// correctness rests on SQL — unique keys, conditional updates, affected-row counts — that an in-memory
/// double cannot reproduce. Each dialect the library ships scripts for runs the same tests.
/// </summary>
public abstract class EventStoreDatabase : IAsyncLifetime
{
	/// <summary>Gets the SQL dialect of the database.</summary>
	public abstract SqlDialect Dialect { get; }

	/// <summary>Gets the connection string of the test database.</summary>
	public abstract string ConnectionString { get; }

	/// <summary>Gets the script provider for the dialect.</summary>
	public abstract IEventTableScriptProvider Scripts { get; }

	/// <summary>Returns the quoted, qualified name of an event table in the default schema.</summary>
	public abstract string Table(string name);

	/// <summary>Returns a SQL predicate matching a key column against <paramref name="id"/>.</summary>
	public virtual string KeyEquals(string column, Guid id) => $"\"{column}\" = '{id}'";

	/// <summary>Returns a SQL expression for "one minute ago", comparable with stored timestamps.</summary>
	public abstract string OneMinuteAgo { get; }

	/// <inheritdoc />
	public async Task InitializeAsync()
	{
		await StartAsync().ConfigureAwait(false);
		await ExecuteAsync(Scripts.GetCreateAllTablesScript()).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public abstract Task DisposeAsync();

	/// <summary>Starts the database and registers its provider.</summary>
	protected abstract Task StartAsync();

	/// <summary>Creates a connection to the test database.</summary>
	protected abstract DbConnection CreateConnection();

	/// <summary>Registers the connection factory of the dialect.</summary>
	protected abstract void AddConnection(IServiceCollection services);

	/// <summary>Runs raw SQL against the test database.</summary>
	public async Task ExecuteAsync(string sql)
	{
		await using DbConnection connection = CreateConnection();
		await connection.OpenAsync().ConfigureAwait(false);
		await using DbCommand command = connection.CreateCommand();
		command.CommandText = sql;
		_ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
	}

	/// <summary>Runs a scalar query against the test database.</summary>
	public async Task<T?> ScalarAsync<T>(string sql)
	{
		await using DbConnection connection = CreateConnection();
		await connection.OpenAsync().ConfigureAwait(false);
		await using DbCommand command = connection.CreateCommand();
		command.CommandText = sql;
		object? value = await command.ExecuteScalarAsync().ConfigureAwait(false);
		return value is null or DBNull
			? default
			: (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), Globalization.CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// Builds a service provider wired like an application using the ADO.NET event stores on this
	/// database. Event types are registered from the types nested in <paramref name="eventTypesOwner"/>.
	/// </summary>
	public ServiceProvider CreateServices(Type eventTypesOwner, Action<IServiceCollection>? configure = null)
	{
		ArgumentNullException.ThrowIfNull(eventTypesOwner);

		CacheTypeResolver.RegisterAssemblies(
			type => type.DeclaringType == eventTypesOwner
				&& (typeof(IEvent).IsAssignableFrom(type) || typeof(System.States.IMemento).IsAssignableFrom(type))
				&& !type.IsAbstract,
			EventNameResolver.GetName,
			eventTypesOwner.Assembly);

		var services = new ServiceCollection();
		services.AddLogging();
		services.AddSingleton(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
		services.AddXJsonSerializerContext();
		services.AddXCacheTypeResolver();
		AddConnection(services);
		services.AddXDataConnectionScopeFactory();
		services.AddXDataSqlServiceAccessorFor(Dialect);
		services.AddXDataUnitOfWork();
		services.AddXEventConverters();
		services.AddXEventConverterProvider();
		services.AddXAllEventStores();
		services.AddXEventContextAccessor();
		services.AddXDomainEventEnricher();
		services.AddXIntegrationEventEnricher();
		services.AddXPendingIntegrationEvents();
		services.AddXEventPublisher();
		services.AddXAggregateStore();
		configure?.Invoke(services);

		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}
}

/// <summary>A disposable PostgreSQL server.</summary>
public sealed class PostgreSqlEventStoreFixture : EventStoreDatabase
{
	private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

	public override SqlDialect Dialect => SqlDialect.PostgreSql;
	public override string ConnectionString => _container.GetConnectionString();
	public override IEventTableScriptProvider Scripts => EventTableScriptProviders.PostgreSql;
	public override string OneMinuteAgo => "now() - interval '1 minute'";
	public override string Table(string name) => $"\"Event\".\"{name}\"";

	protected override async Task StartAsync()
	{
		await _container.StartAsync().ConfigureAwait(false);
		DbProviderFactories.RegisterFactory(DbProviders.PostgreSql.InvariantName, NpgsqlFactory.Instance);
	}

	public override Task DisposeAsync() => _container.DisposeAsync().AsTask();
	protected override DbConnection CreateConnection() => new NpgsqlConnection(ConnectionString);
	protected override void AddConnection(IServiceCollection services) => services.AddXDataConnectionPostgreSql(ConnectionString);
}

/// <summary>A disposable SQL Server.</summary>
public sealed class SqlServerEventStoreFixture : EventStoreDatabase
{
	private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04").Build();

	public override SqlDialect Dialect => SqlDialect.SqlServer;
	public override string ConnectionString => _container.GetConnectionString();
	public override IEventTableScriptProvider Scripts => EventTableScriptProviders.SqlServer;
	public override string OneMinuteAgo => "DATEADD(minute, -1, SYSUTCDATETIME())";
	public override string Table(string name) => $"[Event].[{name}]";
	public override string KeyEquals(string column, Guid id) => $"[{column}] = '{id}'";

	protected override async Task StartAsync()
	{
		await _container.StartAsync().ConfigureAwait(false);
		DbProviderFactories.RegisterFactory(DbProviders.MsSqlServer.InvariantName, SqlClientFactory.Instance);
	}

	public override Task DisposeAsync() => _container.DisposeAsync().AsTask();
	protected override DbConnection CreateConnection() => new SqlConnection(ConnectionString);
	protected override void AddConnection(IServiceCollection services) => services.AddXDataConnectionMsSqlServer(ConnectionString);
}

/// <summary>A SQLite database file, in write-ahead-log mode so that concurrent readers do not block.</summary>
public sealed class SqliteEventStoreFixture : EventStoreDatabase
{
	private readonly string _path = Path.Combine(Path.GetTempPath(), $"xp-events-{Guid.NewGuid():N}.db");

	public override SqlDialect Dialect => SqlDialect.SQLite;
	public override string ConnectionString => $"Data Source={_path};Default Timeout=60;Pooling=False";
	public override IEventTableScriptProvider Scripts => EventTableScriptProviders.Sqlite;
	public override string OneMinuteAgo => "strftime('%Y-%m-%d %H:%M:%f', 'now', '-1 minute')";
	public override string Table(string name) => $"\"{name}\"";
	public override string KeyEquals(string column, Guid id) => $"\"{column}\" = '{id}' COLLATE NOCASE";

	protected override async Task StartAsync()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		await ExecuteAsync("PRAGMA journal_mode = WAL;").ConfigureAwait(false);
	}

	public override Task DisposeAsync()
	{
		SqliteConnection.ClearAllPools();
		foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
		{
			try { File.Delete(file); } catch (IOException) { }
		}

		return Task.CompletedTask;
	}

	protected override DbConnection CreateConnection() => new SqliteConnection(ConnectionString);
	protected override void AddConnection(IServiceCollection services) => services.AddXDataConnectionSQLite(ConnectionString);
}

[CollectionDefinition(Name)]
public sealed class PostgreSqlCollection : ICollectionFixture<PostgreSqlEventStoreFixture>
{
	public const string Name = "PostgreSQL event stores";
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerEventStoreFixture>
{
	public const string Name = "SQL Server event stores";
}

[CollectionDefinition(Name)]
public sealed class SqliteCollection : ICollectionFixture<SqliteEventStoreFixture>
{
	public const string Name = "SQLite event stores";
}
