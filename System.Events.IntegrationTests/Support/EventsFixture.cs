using System.Data;
using System.Data.Common;
using System.Diagnostics;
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

	/// <summary>Runs <paramref name="sql"/> on a connection of the container's database.</summary>
	public async Task ExecuteAsync(string sql)
	{
		await using DbDataSource dataSource = OpenDataSource();
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		await using DbCommand command = connection.CreateCommand();
		command.CommandText = sql;
		await command.ExecuteNonQueryAsync();
	}

	protected abstract SqlDialect Dialect { get; }

	protected abstract IEventTableScriptProvider Scripts { get; }

	protected abstract IContainer CreateContainer();

	protected abstract string GetConnectionString(IContainer container);

	protected abstract DbDataSource CreateDataSource(string connectionString);

	/// <summary>Lets a fixture move to a database of its own; returns the connection string the tables are created in.</summary>
	protected virtual Task<string> PrepareDatabaseAsync(string connectionString) => Task.FromResult(connectionString);

	public async Task InitializeAsync()
	{
		_container = CreateContainer();
		await _container.StartAsync();
		ConnectionString = await PrepareDatabaseAsync(GetConnectionString(_container));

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
		// The events and the memento of this assembly, by the generated registrations.
		services.AddXSystemEventsIntegrationTestsCacheTypes();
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

	/// <summary>Appends <paramref name="count"/> <see cref="IntegrationDeposited"/> of 1 to <paramref name="id"/> at
	/// <paramref name="expectedVersion"/>, in a scope of its own.</summary>
	public static async Task AppendAsync(ServiceProvider provider, Guid id, long expectedVersion, int count = 1)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [.. Enumerable.Range(0, count).Select(_ => new IntegrationDeposited { StreamId = id, Amount = 1m })],
			ExpectedVersion = expectedVersion,
		});
	}

	/// <summary>Reads every stream after <paramref name="after"/> (at most <paramref name="maxCount"/>, 0 for all), in a scope
	/// of its own.</summary>
	public static async Task<List<EnvelopeResult>> ReadAllAsync(ServiceProvider provider, EventPosition after, int maxCount)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in scope.ServiceProvider.GetRequiredService<IEventStore>()
			.ReadAllStreamsAsync(new ReadAllStreamsRequest { After = after, MaxCount = maxCount }))
		{
			read.Add(envelope);
		}

		return read;
	}

	/// <summary>The position of the last committed event (the tests of a class share the database).</summary>
	public static async Task<EventPosition> EndAsync(ServiceProvider provider)
	{
		List<EnvelopeResult> all = await ReadAllAsync(provider, EventPosition.Start, maxCount: 0);
		return all.Count == 0 ? EventPosition.Start : all[^1].Position!.Value;
	}

	/// <summary>Polls <paramref name="condition"/> every 50 ms; fails the test after <paramref name="seconds"/>.</summary>
	public static async Task WaitUntilAsync(Func<Task<bool>> condition, int seconds = 15)
	{
		var elapsed = Stopwatch.StartNew();
		while (!await condition())
		{
			Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(seconds), $"The condition was not met within {seconds} seconds.");
			await Task.Delay(50);
		}
	}

	/// <inheritdoc cref="WaitUntilAsync(Func{Task{bool}}, int)"/>
	public static Task WaitUntilAsync(Func<bool> condition, int seconds = 15) =>
		WaitUntilAsync(() => Task.FromResult(condition()), seconds);
}

public class SqlServerEventsFixture : EventsFixture
{
	protected override SqlDialect Dialect => SqlDialect.SqlServer;

	protected override IEventTableScriptProvider Scripts { get; } = new SqlServerEventTableScripts();

	protected override IContainer CreateContainer() => new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

	protected override string GetConnectionString(IContainer container) => ((MsSqlContainer)container).GetConnectionString();

	protected override DbDataSource CreateDataSource(string connectionString) => SqlClientFactory.Instance.CreateDataSource(connectionString);
}

public sealed class PostgreSqlEventsFixture : EventsFixture
{
	protected override SqlDialect Dialect => SqlDialect.PostgreSql;

	protected override IEventTableScriptProvider Scripts { get; } = new PostgreSqlEventTableScripts();

	protected override IContainer CreateContainer() => new PostgreSqlBuilder("postgres:16-alpine").Build();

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

/// <summary>A memento the database refuses (a CHECK constraint on its name), to fail a snapshot insert in the database.</summary>
[CacheType("IntegrationTests.PoisonMemento")]
public sealed record PoisonMemento : IMemento;

/// <summary>An aggregate whose snapshots the database refuses.</summary>
public sealed class PoisonedAccount : Domain.Aggregate, Domain.IAggregateFactory<PoisonedAccount>, IOriginator
{
	public PoisonedAccount() => On<IntegrationDeposited>(_ => { });

	public static PoisonedAccount Create(Domain.CreateArgs args) => new();

	public void Deposit(Guid id) => AppendEvent(new IntegrationDeposited { StreamId = id, Amount = 1m });

	public IMemento Save() => new PoisonMemento();

	public void Restore(IMemento memento)
	{
	}
}

/// <summary>An aggregate counting its deposits, snapshotted as a <see cref="CountMemento"/>.</summary>
public sealed class CountedAccount : Domain.Aggregate, Domain.IAggregateFactory<CountedAccount>, IOriginator
{
	public CountedAccount() => On<IntegrationDeposited>(_ => Count++);

	public int Count { get; private set; }

	public static CountedAccount Create(Domain.CreateArgs args) => new();

	public void Deposit(Guid id) => AppendEvent(new IntegrationDeposited { StreamId = id, Amount = 1m });

	public IMemento Save() => new CountMemento(Count);

	public void Restore(IMemento memento) => Count = ((CountMemento)memento).Count;
}

[JsonSerializable(typeof(IntegrationDeposited))]
[JsonSerializable(typeof(IntegrationShipped))]
[JsonSerializable(typeof(CountMemento))]
[JsonSerializable(typeof(PoisonMemento))]
internal sealed partial class IntegrationJsonContext : JsonSerializerContext;

/// <summary>SQL Server with <c>READ_COMMITTED_SNAPSHOT</c> and <c>ALLOW_SNAPSHOT_ISOLATION</c> on, in a database of its own:
/// a read does not wait for uncommitted rows, so only the low-water mark keeps a global read from skipping them.</summary>
public sealed class SqlServerSnapshotEventsFixture : SqlServerEventsFixture
{
	protected override async Task<string> PrepareDatabaseAsync(string connectionString)
	{
		await using (var connection = new SqlConnection(connectionString))
		{
			await connection.OpenAsync();
			await using SqlCommand create = connection.CreateCommand();
			create.CommandText = "CREATE DATABASE [GlobalReads]; ALTER DATABASE [GlobalReads] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE; ALTER DATABASE [GlobalReads] SET ALLOW_SNAPSHOT_ISOLATION ON;";
			await create.ExecuteNonQueryAsync();
		}

		return new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "GlobalReads" }.ConnectionString;
	}
}
