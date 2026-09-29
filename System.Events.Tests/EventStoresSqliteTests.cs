using System.Data;
using System.Data.Common;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The event, outbox and inbox stores over SQLite with the built-in [DataRecord] entities.</summary>
/// <remarks>The built-in entities declare the schema <c>Event</c>, which Xpandables.Data puts in front of the table name;
/// SQLite reads <c>"Event"."EventDomain"</c> as a table of an attached database named <c>Event</c>, so every connection
/// attaches one.</remarks>
public sealed class EventStoresSqliteTests : IDisposable
{
	private readonly string _main = Path.Combine(Path.GetTempPath(), $"events-{Guid.NewGuid():N}.db");
	private readonly string _event = Path.Combine(Path.GetTempPath(), $"events-{Guid.NewGuid():N}-event.db");

	public EventStoresSqliteTests()
	{
		using var connection = new SqliteConnection($"Data Source={_event};Pooling=False");
		connection.Open();
		using SqliteCommand create = connection.CreateCommand();
		create.CommandText = new SqliteEventTableScripts().GetCreateAllTablesScript();
		create.ExecuteNonQuery();
	}

	public void Dispose()
	{
		SqliteConnection.ClearAllPools();
		File.Delete(_main);
		File.Delete(_event);
	}

	private ServiceProvider CreateProvider()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseDataSource(new AttachingDataSource($"Data Source={_main};Pooling=False", _event), SqlDialect.SQLite));
		services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type>
		{
			[nameof(SqliteDeposited)] = typeof(SqliteDeposited),
			[nameof(SqliteShipped)] = typeof(SqliteShipped),
		}));
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = SqliteEventsJsonContext.Default }));
		services.AddXEventContextAccessor();
		services.AddXIntegrationEventEnricher();
		services.AddXEventConverterProvider();
		services.AddXEventConverter<DataEventDomain, IDomainEvent, EventConverterDomain>();
		services.AddXEventConverter<DataEventSnapshot, ISnapshotEvent, EventConverterSnapshot>();
		services.AddXEventConverter<DataEventOutbox, IIntegrationEvent, EventConverterOutbox>();
		services.AddXEventConverter<DataEventInbox, IIntegrationEvent, EventConverterInbox>();
		services.AddXEventStore();
		services.AddXOutboxStore();
		services.AddXInboxStore();
		return services.BuildServiceProvider();
	}

	[Fact]
	public async Task EventStore_AppendsAndReadsAStream()
	{
		await using ServiceProvider provider = CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid streamId = Guid.CreateVersion7();

		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events = [new SqliteDeposited { StreamId = streamId, StreamVersion = 0, Amount = 10m }, new SqliteDeposited { StreamId = streamId, StreamVersion = 1, Amount = 5m }],
			ExpectedVersion = -1,
		});

		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = streamId, FromVersion = -1, MaxCount = 10 }))
		{
			read.Add(envelope);
		}

		Assert.Equal(2, read.Count);
		Assert.Equal(15m, read.Sum(envelope => ((SqliteDeposited)envelope.Event).Amount));
		Assert.Equal(1, await store.GetStreamVersionAsync(streamId));
	}

	[Fact]
	public async Task OutboxStore_EnqueuesDequeuesAndCompletes()
	{
		await using ServiceProvider provider = CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
		var shipped = new SqliteShipped { Reference = "A-1" };

		await outbox.EnqueueAsync([shipped]);
		IReadOnlyList<IIntegrationEvent> dequeued = await outbox.DequeueAsync(maxEvents: 10);
		await outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId)]);
		IReadOnlyList<IIntegrationEvent> empty = await outbox.DequeueAsync(maxEvents: 10);

		Assert.Equal("A-1", Assert.IsType<SqliteShipped>(Assert.Single(dequeued)).Reference);
		Assert.Empty(empty);
	}

	[Fact]
	public async Task InboxStore_ReceivesCompletesAndDetectsTheDuplicate()
	{
		await using ServiceProvider provider = CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		var shipped = new SqliteShipped { Reference = "B-2" };

		InboxReceiveResult first = await inbox.ReceiveAsync(shipped, "billing");
		await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing"));
		InboxReceiveResult second = await inbox.ReceiveAsync(shipped, "billing");

		Assert.NotEqual(EventStatus.DUPLICATE, first.Status);
		Assert.Equal(EventStatus.DUPLICATE, second.Status);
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

public sealed record SqliteDeposited : DomainEvent
{
	public required decimal Amount { get; init; }
}

public sealed record SqliteShipped : IntegrationEvent
{
	public required string Reference { get; init; }
}

[JsonSerializable(typeof(SqliteDeposited))]
[JsonSerializable(typeof(SqliteShipped))]
internal sealed partial class SqliteEventsJsonContext : JsonSerializerContext;
