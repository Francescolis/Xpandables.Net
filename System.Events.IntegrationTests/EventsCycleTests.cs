using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.IntegrationTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>The stores over tables created from each provider's script: the scripts match the entities.</summary>
public abstract class EventsCycleTests(EventsFixture fixture)
{
	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task Script_CreatesTheTablesTheStoresUse()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		Guid id = Guid.CreateVersion7();

		await store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id, 10m), Deposit(id, 5m)], ExpectedVersion = -1 });
		List<EnvelopeResult> read = await ReadAsync(store, id);
		Assert.Equal(new long?[] { 0, 1 }, read.Select(envelope => envelope.StreamVersion));
		Assert.Equal(15m, read.Sum(envelope => ((IntegrationDeposited)envelope.Event).Amount));

		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 1, BusinessVersion = 4, Memento = new CountMemento(2) });
		ISnapshotEvent snapshot = (ISnapshotEvent)(await store.GetLatestSnapshotAsync(id))!.Value.Event;
		Assert.Equal(new CountMemento(2), snapshot.Memento);
		Assert.Equal(1, snapshot.StreamVersion);
		Assert.Equal(4, snapshot.BusinessVersion);

		var shipped = new IntegrationShipped { Reference = "Z-9" };
		await outbox.EnqueueAsync([shipped]);
		Assert.Contains(((await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events), @event => @event.EventId == shipped.EventId);
		await outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId)]);

		Assert.NotEqual(EventStatus.DUPLICATE, (await inbox.ReceiveAsync(shipped, "billing")).Status);
		Assert.NotEqual(EventStatus.DUPLICATE, (await inbox.ReceiveAsync(shipped, "shipping")).Status);

		await store.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });
		Assert.False(await store.StreamExistsAsync(id));
		await store.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = true });
		Assert.Null(await store.GetLatestSnapshotAsync(id));
	}

	[Fact]
	public async Task CorrelationIdOfOneHundredCharacters_IsStored()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		string correlation = new('c', 100);

		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [Deposit(id, 1m) with { CorrelationId = correlation }],
			ExpectedVersion = -1,
		});

		Assert.Equal(correlation, (await ReadAsync(store, id)).Single().CorrelationId);
	}

	protected static IntegrationDeposited Deposit(Guid id, decimal amount) => new() { StreamId = id, Amount = amount };

	protected static async Task<List<EnvelopeResult>> ReadAsync(IEventStore store, Guid id)
	{
		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = 0, MaxCount = 100 }))
		{
			read.Add(envelope);
		}

		return read;
	}
}

public sealed class SqlServerEventsCycleTests(SqlServerEventsFixture fixture) : EventsCycleTests(fixture), IClassFixture<SqlServerEventsFixture>;

public sealed class PostgreSqlEventsCycleTests(PostgreSqlEventsFixture fixture) : EventsCycleTests(fixture), IClassFixture<PostgreSqlEventsFixture>
{
	[Fact]
	public async Task UtcTimestamps_RoundTripAsUtc_InANonUtcSession()
	{
		await using ServiceProvider provider = Fixture.CreateProvider(Fixture.ConnectionString + ";Timezone=Europe/Paris");
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		DateTimeOffset before = DateTimeOffset.UtcNow;

		await store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id, 1m)], ExpectedVersion = -1 });
		DateTimeOffset occurred = (await ReadAsync(store, id)).Single().OccurredOn;

		Assert.InRange(occurred, before.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
	}
}
