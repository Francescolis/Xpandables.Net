using System.Data;
using System.Data.Common;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.States;
using System.Text.Json;
using System.Text.Json.Serialization;

using DotNet.Testcontainers.Containers;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace System.Events.IntegrationTests.Support;

/// <summary>A database server in a container, with the event tables created from the provider's script defaults.</summary>
public abstract class EventsFixture : IAsyncLifetime
{
	private IContainer? _container;

	/// <summary>The connection string of the started database.</summary>
	public string ConnectionString { get; private set; } = "";

	/// <summary>The dialect of the database.</summary>
	public SqlDialect DatabaseDialect => Dialect;

	/// <summary>A data source over the container's database.</summary>
	public DbDataSource OpenDataSource() => CreateDataSource(ConnectionString);

	protected abstract SqlDialect Dialect { get; }

	protected abstract IEventTableScriptProvider Scripts { get; }

	protected abstract IContainer CreateContainer();

	protected abstract string GetConnectionString(IContainer container);

	protected abstract DbDataSource CreateDataSource(string connectionString);

	public async Task InitializeAsync()
	{
		_container = CreateContainer();
		await _container.StartAsync();
		ConnectionString = GetConnectionString(_container);

		await using DbDataSource dataSource = CreateDataSource(ConnectionString);
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand create = connection.CreateCommand();
		create.CommandText = Scripts.GetCreateAllTablesScript();
		await create.ExecuteNonQueryAsync();
	}

	public async Task DisposeAsync()
	{
		if (_container is not null)
		{
			await _container.DisposeAsync();
		}
	}

	/// <summary>The stores and converters over this database; <paramref name="connectionString"/> overrides the default.</summary>
	public ServiceProvider CreateProvider(
		string? connectionString = null,
		Action<IServiceCollection>? configure = null,
		Action<DataBuilder>? configureData = null)
	{
		var services = new ServiceCollection();
		services.AddXData(data =>
		{
			_ = data.UseDataSource(CreateDataSource(connectionString ?? ConnectionString), Dialect);
			configureData?.Invoke(data);
		});
		services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type>
		{
			[nameof(IntegrationDeposited)] = typeof(IntegrationDeposited),
			[nameof(IntegrationShipped)] = typeof(IntegrationShipped),
			["IntegrationTests.CountMemento"] = typeof(CountMemento),
		}));
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = IntegrationJsonContext.Default }));
		services.AddXEventContextAccessor();
		services.AddXIntegrationEventEnricher();
		services.AddXEventConverterProvider();
		services.AddXEventConverters();
		services.AddXEventStore();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		configure?.Invoke(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}
}

public sealed class SqlServerEventsFixture : EventsFixture
{
	protected override SqlDialect Dialect => SqlDialect.SqlServer;

	protected override IEventTableScriptProvider Scripts { get; } = new SqlServerEventTableScripts();

	protected override IContainer CreateContainer() => new MsSqlBuilder().WithImage("mcr.microsoft.com/mssql/server:2022-latest").Build();

	protected override string GetConnectionString(IContainer container) => ((MsSqlContainer)container).GetConnectionString();

	protected override DbDataSource CreateDataSource(string connectionString) => SqlClientFactory.Instance.CreateDataSource(connectionString);
}

public sealed class PostgreSqlEventsFixture : EventsFixture
{
	protected override SqlDialect Dialect => SqlDialect.PostgreSql;

	protected override IEventTableScriptProvider Scripts { get; } = new PostgreSqlEventTableScripts();

	protected override IContainer CreateContainer() => new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();

	protected override string GetConnectionString(IContainer container) => ((PostgreSqlContainer)container).GetConnectionString();

	protected override DbDataSource CreateDataSource(string connectionString) => NpgsqlDataSource.Create(connectionString);
}

public sealed record IntegrationDeposited : DomainEvent
{
	public required decimal Amount { get; init; }
}

public sealed record IntegrationShipped : IntegrationEvent
{
	public required string Reference { get; init; }
}

[CacheType("IntegrationTests.CountMemento")]
public sealed record CountMemento(int Count) : IMemento;

[JsonSerializable(typeof(IntegrationDeposited))]
[JsonSerializable(typeof(IntegrationShipped))]
[JsonSerializable(typeof(CountMemento))]
internal sealed partial class IntegrationJsonContext : JsonSerializerContext;
