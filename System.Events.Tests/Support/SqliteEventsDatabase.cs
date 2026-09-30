using System.Data;
using System.Data.Common;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests.Support;

/// <summary>A SQLite database holding the event tables, and the stores registered over it.</summary>
/// <remarks>The built-in entities declare the schema <c>Event</c>, which Xpandables.Data puts in front of the table name;
/// SQLite reads <c>"Event"."EventDomain"</c> as a table of an attached database named <c>Event</c>, so every connection
/// attaches one.</remarks>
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

	/// <summary>The file of the database attached as <c>Event</c>.</summary>
	public string EventDatabase { get; } = Path.Combine(Path.GetTempPath(), $"events-{Guid.NewGuid():N}-event.db");

	/// <summary>Opens a connection to the database attached as <c>Event</c> (its tables are in its <c>main</c> schema).</summary>
	public SqliteConnection OpenEventDatabase()
	{
		var connection = new SqliteConnection($"Data Source={EventDatabase};Pooling=False");
		connection.Open();
		return connection;
	}

	/// <summary>
	/// Registers Xpandables.Data over this database, the event stores and converters, a type resolver for
	/// <paramref name="types"/> (plus the SQLite test events) and a JSON context over <paramref name="json"/> (the SQLite
	/// test events' context when null); <paramref name="configure"/> adds or overrides registrations and
	/// <paramref name="configureData"/> configures the database (interceptors).
	/// </summary>
	public ServiceProvider CreateProvider(
		IReadOnlyDictionary<string, Type>? types = null,
		IJsonTypeInfoResolver? json = null,
		Action<IServiceCollection>? configure = null,
		Action<DataBuilder>? configureData = null)
	{
		var resolved = new Dictionary<string, Type>
		{
			[nameof(SqliteDeposited)] = typeof(SqliteDeposited),
			[nameof(SqliteShipped)] = typeof(SqliteShipped),
		};
		foreach (KeyValuePair<string, Type> type in types ?? new Dictionary<string, Type>())
		{
			resolved[type.Key] = type.Value;
		}

		var services = new ServiceCollection();
		services.AddXData(data =>
		{
			_ = data.UseDataSource(new AttachingDataSource($"Data Source={_main};Pooling=False", EventDatabase), SqlDialect.SQLite);
			configureData?.Invoke(data);
		});
		services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(resolved));
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = json ?? SqliteEventsJsonContext.Default }));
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

	public void Dispose()
	{
		SqliteConnection.ClearAllPools();
		File.Delete(_main);
		File.Delete(EventDatabase);
	}

	private sealed class AttachingDataSource(string connectionString, string eventDatabase) : DbDataSource
	{
		public override string ConnectionString => connectionString;

		protected override DbConnection CreateDbConnection() => new AttachingConnection(connectionString, eventDatabase);
	}

	private sealed class AttachingConnection(string connectionString, string eventDatabase) : SqliteConnection(connectionString)
	{
		public override void Open()
		{
			base.Open();
			using SqliteCommand attach = CreateCommand();
			attach.CommandText = $"ATTACH DATABASE '{eventDatabase}' AS \"Event\"";
			attach.ExecuteNonQuery();
		}
	}
}
