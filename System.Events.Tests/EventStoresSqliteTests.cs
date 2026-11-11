using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The event, outbox and inbox stores over SQLite with the built-in [DataRecord] entities.</summary>
public sealed class EventStoresSqliteTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	private ServiceProvider CreateProvider() => _database.CreateProvider();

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
		IReadOnlyList<IntegrationEventEnvelope> dequeued = (await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events;
		await outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId)]);
		IReadOnlyList<IntegrationEventEnvelope> empty = (await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events;

		Assert.Equal("A-1", JsonSerializer.Deserialize(Assert.Single(dequeued).Payload.Span, SqliteEventsJsonContext.Default.SqliteShipped)!.Reference);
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
}

public sealed record SqliteDeposited : DomainEvent
{
	public required decimal Amount { get; init; }
}

public sealed record SqliteShipped : IntegrationEvent
{
	public required string Reference { get; init; }
}

/// <summary>An abstract integration contract: its consumers receive every derived event.</summary>
public abstract record SqliteParcelEvent : IntegrationEvent
{
	public required string Reference { get; init; }
}

public sealed record SqliteParcelLost : SqliteParcelEvent;

[JsonSerializable(typeof(SqliteDeposited))]
[JsonSerializable(typeof(SqliteShipped))]
[JsonSerializable(typeof(SqliteParcelLost))]
internal sealed partial class SqliteEventsJsonContext : JsonSerializerContext;
