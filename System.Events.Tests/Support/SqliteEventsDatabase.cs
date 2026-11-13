using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests.Support;

/// <summary>A SQLite database holding the event tables, and the stores registered over it.</summary>
/// <remarks>The built-in entities declare the schema <c>Event</c>; the SQLite dialect writes bare table names (SQLite has
/// no schemas), so the tables live in the main database.</remarks>
internal sealed class SqliteEventsDatabase : IDisposable
{
	private readonly string _main = Path.Combine(Path.GetTempPath(), $"events-{Guid.NewGuid():N}.db");

	public SqliteEventsDatabase()
	{
		using SqliteConnection connection = OpenEventDatabase();
		using SqliteCommand create = connection.CreateCommand();
		create.CommandText = new SqliteEventTableScripts().GetCreateAllTablesScript();
		create.ExecuteNonQuery();
	}

	/// <summary>Opens a connection to the database holding the event tables.</summary>
	public SqliteConnection OpenEventDatabase()
	{
		var connection = new SqliteConnection($"Data Source={_main};Pooling=False");
		connection.Open();
		return connection;
	}

	/// <summary>
	/// Registers Xpandables.Data over this database, the event stores and converters, a memento resolver for
	/// <paramref name="types"/> (the generated one when null), the generated event registry and a JSON context over
	/// <paramref name="json"/> (the SQLite test events' context when null); <paramref name="configure"/> adds or overrides
	/// registrations and <paramref name="configureData"/> configures the database (interceptors);
	/// <paramref name="connectionStringSuffix"/> is appended to the connection string, e.g. <c>;Default Timeout=1</c>;
	/// <paramref name="dataSource"/>, when given, replaces the data source over this database.
	/// </summary>
	public ServiceProvider CreateProvider(
		IReadOnlyDictionary<string, Type>? types = null,
		IJsonTypeInfoResolver? json = null,
		Action<IServiceCollection>? configure = null,
		Action<DataBuilder>? configureData = null,
		string? connectionStringSuffix = null,
		DbDataSource? dataSource = null)
	{
		var services = new ServiceCollection();
		services.AddXData(data =>
		{
			_ = data.UseDataSource(
				dataSource ?? SqliteFactory.Instance.CreateDataSource($"Data Source={_main};Pooling=False{connectionStringSuffix}"),
				SqlDialect.SQLite);
			configureData?.Invoke(data);
		});
		if (types is not null)
		{
			services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(types));
		}

		// The test assembly's events, by the generated registry (a memento resolver above is kept: TryAdd).
		services.AddXSystemEventsTestsCacheTypes();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = json ?? SqliteEventsJsonContext.Default }));
		services.AddXEventContextAccessor();
		services.AddXIntegrationEventEnricher();
		services.AddXEventConverterProvider();
		services.AddXEventConverters();
		services.AddXEventStore();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		services.AddLogging();   // the inbox behavior every consumer of an integration event runs through logs
		configure?.Invoke(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	/// <summary>
	/// Moves the inbox's due times (<c>NextAttemptOn</c>) back by <paramref name="by"/>: a lease expires or a retry falls
	/// due this way, whichever clock wrote them (the inbox compares them with the database's clock from G.7b on, which a
	/// test cannot advance).
	/// </summary>
	public Task ShiftInboxAsync(TimeSpan by) => ShiftAsync("EventInbox", by);

	/// <summary>
	/// Moves the outbox's due times (<c>NextAttemptOn</c>) back by <paramref name="by"/>: the claim compares them with the
	/// database's clock, which a test cannot advance, so a lease expires or a retry falls due this way.
	/// </summary>
	public Task ShiftOutboxAsync(TimeSpan by) => ShiftAsync("EventOutbox", by);

	/// <summary>SQLite's clock, as <c>DataFunctions.UtcNow()</c> reads it, to the millisecond (UTC).</summary>
	public DateTime DatabaseNow()
	{
		using SqliteConnection connection = OpenEventDatabase();
		using SqliteCommand now = connection.CreateCommand();
		now.CommandText = "SELECT strftime('%Y-%m-%d %H:%M:%f', 'now')";
		return DateTime.SpecifyKind(
			DateTime.ParseExact((string)now.ExecuteScalar()!, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
			DateTimeKind.Utc);
	}

	// Rewrites the due times in the text Microsoft.Data.Sqlite writes for a DateTime (milliseconds, no trailing fractional
	// zeros), the text DataFunctions.UtcNow() and its date arithmetic produce on SQLite, so they still compare as dates.
	private async Task ShiftAsync(string table, TimeSpan by)
	{
		await using SqliteConnection connection = OpenEventDatabase();
		await using SqliteCommand shift = connection.CreateCommand();
		shift.CommandText = $"""UPDATE "{table}" SET "NextAttemptOn" = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', "NextAttemptOn", @by), '0'), '.') WHERE "NextAttemptOn" IS NOT NULL""";
		shift.Parameters.AddWithValue("@by", $"-{by.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds");
		await shift.ExecuteNonQueryAsync();
	}

	/// <summary>Appends <paramref name="count"/> <see cref="SqliteDeposited"/> of 1 to <paramref name="id"/>, in a scope of
	/// its own; returns the id.</summary>
	public static async Task<Guid> AppendAsync(ServiceProvider provider, Guid id, int count = 1, long? expectedVersion = null)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [.. Enumerable.Range(0, count).Select(_ => new SqliteDeposited { StreamId = id, Amount = 1m })],
			ExpectedVersion = expectedVersion,
		});
		return id;
	}

	/// <summary>Reads the whole of stream <paramref name="id"/>, in a scope of its own.</summary>
	public static async Task<List<EnvelopeResult>> ReadStreamAsync(ServiceProvider provider, Guid id)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in scope.ServiceProvider.GetRequiredService<IEventStore>()
			.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = 0, MaxCount = 0 }))
		{
			read.Add(envelope);
		}

		return read;
	}

	/// <summary>Reads every stream with <paramref name="request"/>, in a scope of its own.</summary>
	public static async Task<List<EnvelopeResult>> ReadAllAsync(ServiceProvider provider, ReadAllStreamsRequest request)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in scope.ServiceProvider.GetRequiredService<IEventStore>().ReadAllStreamsAsync(request))
		{
			read.Add(envelope);
		}

		return read;
	}

	/// <summary>Polls <paramref name="condition"/> every 20 ms; fails the test after <paramref name="seconds"/>.</summary>
	public static async Task WaitUntilAsync(Func<Task<bool>> condition, int seconds = 10)
	{
		var elapsed = Stopwatch.StartNew();
		while (!await condition())
		{
			Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(seconds), $"The condition was not met within {seconds} seconds.");
			await Task.Delay(20);
		}
	}

	/// <inheritdoc cref="WaitUntilAsync(Func{Task{bool}}, int)"/>
	public static Task WaitUntilAsync(Func<bool> condition, int seconds = 10) =>
		WaitUntilAsync(() => Task.FromResult(condition()), seconds);

	/// <summary>Runs <paramref name="sql"/> on <paramref name="connectionString"/> and returns its scalar.</summary>
	public static async Task<object?> ExecuteAsync(string connectionString, string sql)
	{
		await using var connection = new SqliteConnection(connectionString);
		await connection.OpenAsync();
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		return await command.ExecuteScalarAsync();
	}

	public void Dispose()
	{
		SqliteConnection.ClearAllPools();
		File.Delete(_main);
	}
}

/// <summary>Connections to <paramref name="connectionString"/> with the database file <paramref name="attached"/>
/// attached as <c>Event</c> on every open.</summary>
internal sealed class AttachingDataSource(string connectionString, string attached) : DbDataSource
{
	public override string ConnectionString => connectionString;

	protected override DbConnection CreateDbConnection()
	{
		var connection = new SqliteConnection(connectionString);
		connection.StateChange += (_, change) =>
		{
			if (change.CurrentState is ConnectionState.Open)
			{
				using SqliteCommand attach = connection.CreateCommand();
				attach.CommandText = "ATTACH DATABASE $file AS \"Event\"";
				_ = attach.Parameters.AddWithValue("$file", attached);
				_ = attach.ExecuteNonQuery();
			}
		};
		return connection;
	}
}
