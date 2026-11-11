using System.Data;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Events.Domain;
using System.Events.IntegrationEvents;
using System.Text.Json;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Events.Benchmarks;

/// <summary>
/// An in-memory SQLite database holding the event tables, kept alive by one open connection, with pooled connections:
/// a statement costs a few microseconds, so the library's own work stays visible.
/// </summary>
internal sealed class BenchDatabase : IDisposable
{
	private readonly string _source = $"Data Source=events-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
	private readonly SqliteConnection _keepAlive;

	public BenchDatabase()
	{
		_keepAlive = new SqliteConnection(_source);
		_keepAlive.Open();
		using SqliteCommand create = _keepAlive.CreateCommand();
		create.CommandText = new SqliteEventTableScripts().GetCreateAllTablesScript();
		create.ExecuteNonQuery();
	}

	/// <summary>Counts the commands the library sends (savepoints excepted: they do not go through interceptors).</summary>
	public CommandCounter Commands { get; } = new();

	public SqliteConnection Open()
	{
		var connection = new SqliteConnection(_source);
		connection.Open();
		return connection;
	}

	public ServiceProvider CreateProvider(Action<IServiceCollection>? configure = null)
	{
		var services = new ServiceCollection();
		services.AddOptions();
		services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
		services.AddSingleton(Commands);
		services.AddXData(data =>
		{
			_ = data.UseDataSource(SqliteFactory.Instance.CreateDataSource(_source), SqlDialect.SQLite);
			_ = data.AddInterceptor<CountingInterceptor>();
		});
		services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type>
		{
			[nameof(Deposited)] = typeof(Deposited),
			[nameof(OrderShipped)] = typeof(OrderShipped),
		}));
		services.AddXCacheTypesGenerated();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = BenchEventsJsonContext.Default }));
		services.AddXEventContextAccessor();
		services.AddXIntegrationEventEnricher();
		services.AddXDomainEventEnricher();
		services.AddXEventConverterProvider();
		services.AddXEventConverters();
		services.AddXEventStore();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		services.AddXPendingIntegrationEvents();
		services.AddXEventPublisher();
		services.AddXAggregateStore<Account>();
		configure?.Invoke(services);
		return services.BuildServiceProvider();
	}

	public void Dispose() => _keepAlive.Dispose();
}

internal sealed class CommandCounter
{
	private int _count;

	public int Count => Volatile.Read(ref _count);

	/// <summary>The last command sent, with its parameters.</summary>
	public DataCommandContext Last { get; set; }

	public void Add() => Interlocked.Increment(ref _count);

	/// <summary>Runs <paramref name="operation"/> and returns how many commands it sent.</summary>
	public async Task<int> CountAsync(Func<Task> operation)
	{
		int before = Count;
		await operation().ConfigureAwait(false);
		return Count - before;
	}
}

internal sealed class CountingInterceptor(CommandCounter counter) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
	{
		counter.Add();
		counter.Last = context;
		return default;
	}

	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}
