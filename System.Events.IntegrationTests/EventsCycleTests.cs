using System.Data;
using System.Data.Common;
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

	[Fact]
	public async Task ReadFromLatestSnapshot_SendsTheSnapshotAndTheTail_InOneBatch()
	{
		var order = new CommandOrder();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(order),
			configureData: data => data.AddInterceptor<CommandOrderInterceptor>());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id, 1m), Deposit(id, 2m), Deposit(id, 3m)], ExpectedVersion = -1 });
		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 1, BusinessVersion = 2, Memento = new CountMemento(2) });
		order.Clear();

		StreamFromSnapshot read = await store.ReadFromLatestSnapshotAsync(id);

		Assert.Equal(new CountMemento(2), ((ISnapshotEvent)read.Snapshot!.Value.Event).Memento);
		Assert.Equal(new long?[] { 2 }, read.Events.Select(envelope => envelope.StreamVersion));
		Assert.Equal(["start", "start", "end", "end"], order.Entries);
	}

	[Fact] // clamped to the snapshot, the head kept, and the stream read back from the snapshot and the events after it
	public async Task Truncate_KeepsWhatTheSnapshotDoesNotCover_AndTheStreamReadsBack()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [Deposit(id, 1m), Deposit(id, 2m), Deposit(id, 3m), Deposit(id, 4m), Deposit(id, 5m)],
			ExpectedVersion = -1,
		});
		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 2, BusinessVersion = 3, Memento = new CountMemento(3) });

		await store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 10 });

		Assert.Equal(new long?[] { 3, 4 }, (await ReadAsync(store, id)).Select(envelope => envelope.StreamVersion));
		StreamFromSnapshot read = await store.ReadFromLatestSnapshotAsync(id);
		Assert.Equal(new CountMemento(3), ((ISnapshotEvent)read.Snapshot!.Value.Event).Memento);
		Assert.Equal(new long?[] { 3, 4 }, read.Events.Select(envelope => envelope.StreamVersion));
		await store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id, 6m)], ExpectedVersion = 4 });
		Assert.Equal(5, await store.GetStreamVersionAsync(id));
	}

	[Fact] // PostgreSQL aborts the transaction on the failed insert: only the savepoint's rollback lets the append commit
	public async Task SnapshotRefusedByTheDatabase_IsUndoneAlone_AndTheAppendCommits()
	{
		await Fixture.ExecuteAsync(Fixture.DatabaseDialect == SqlDialect.SqlServer
			? """
			  IF OBJECT_ID('[Event].[CK_EventSnapshot_NoPoison]', 'C') IS NULL
			      ALTER TABLE [Event].[EventSnapshot] ADD CONSTRAINT [CK_EventSnapshot_NoPoison] CHECK ([EventName] <> N'IntegrationTests.PoisonMemento');
			  """
			: """
			  ALTER TABLE "Event"."EventSnapshot" DROP CONSTRAINT IF EXISTS "CK_EventSnapshot_NoPoison";
			  ALTER TABLE "Event"."EventSnapshot" ADD CONSTRAINT "CK_EventSnapshot_NoPoison" CHECK ("EventName" <> 'IntegrationTests.PoisonMemento');
			  """);
		await using ServiceProvider provider = Fixture.CreateProvider(configure: services =>
		{
			services.Configure<Domain.SnapshotOptions>(options => options.SnapshotFrequency = 1);
			services.AddXDomainEventEnricher();
			services.AddXPendingIntegrationEvents();
			services.AddXEventPublisher();
			services.AddXAggregateStore<PoisonedAccount>();
		});
		Guid id = Guid.CreateVersion7();
		var account = new PoisonedAccount();
		account.Deposit(id);
		account.Deposit(id);

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<Domain.IAggregateStore<PoisonedAccount>>().AppendAsync(account);
		}

		await using AsyncServiceScope reader = provider.CreateAsyncScope();
		IEventStore store = reader.ServiceProvider.GetRequiredService<IEventStore>();
		Assert.Equal(1, await store.GetStreamVersionAsync(id));
		Assert.Null(await store.GetLatestSnapshotAsync(id));
	}

	[Fact] // the cut-off is OFFSET/FETCH or LIMIT/OFFSET, the prune a DELETE with a compound predicate
	public async Task PruneSnapshots_KeepsTheNewestByStreamVersion()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		Guid other = Guid.CreateVersion7();
		foreach (long version in new[] { 1L, 3L, 0L, 2L })
		{
			await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = version, BusinessVersion = 1, Memento = new CountMemento((int)version) });
		}

		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = other, StreamVersion = 0, BusinessVersion = 1, Memento = new CountMemento(0) });

		await store.PruneSnapshotsAsync(id, keep: 2);

		Assert.Equal(new long[] { 2, 3 }, await SnapshotVersionsAsync(id));
		Assert.Equal(new long[] { 0 }, await SnapshotVersionsAsync(other));
		Assert.Equal(3L, (await store.GetLatestSnapshotAsync(id))!.Value.StreamVersion);
	}

	[Fact] // the snapshot, then the prune under a savepoint of its own, in the append's transaction
	public async Task SnapshottingAppend_PrunesToKeep_AndCommits()
	{
		await using ServiceProvider provider = Fixture.CreateProvider(configure: services =>
		{
			services.Configure<Domain.SnapshotOptions>(options =>
			{
				options.SnapshotFrequency = 1;
				options.Keep = 1;
			});
			services.AddXDomainEventEnricher();
			services.AddXPendingIntegrationEvents();
			services.AddXEventPublisher();
			services.AddXAggregateStore<CountedAccount>();
		});
		Guid id = Guid.CreateVersion7();
		var account = new CountedAccount();
		account.Deposit(id);
		account.Deposit(id);
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<Domain.IAggregateStore<CountedAccount>>().AppendAsync(account);
		}

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			Domain.IAggregateStore<CountedAccount> aggregates = scope.ServiceProvider.GetRequiredService<Domain.IAggregateStore<CountedAccount>>();
			CountedAccount read = await aggregates.ReadAsync(id);
			read.Deposit(id);
			await aggregates.AppendAsync(read);
		}

		Assert.Equal(new long[] { 2 }, await SnapshotVersionsAsync(id));
		await using AsyncServiceScope reader = provider.CreateAsyncScope();
		Assert.Equal(2, await reader.ServiceProvider.GetRequiredService<IEventStore>().GetStreamVersionAsync(id));
		Assert.Equal(3, (await reader.ServiceProvider.GetRequiredService<Domain.IAggregateStore<CountedAccount>>().ReadAsync(id)).Count);
	}

	// The stream versions of the owner's snapshot rows, read directly.
	private async Task<long[]> SnapshotVersionsAsync(Guid ownerId)
	{
		await using DbDataSource source = Fixture.OpenDataSource();
		await using DbCommand command = source.CreateCommand(Fixture.DatabaseDialect == SqlDialect.SqlServer
			? "SELECT [StreamVersion] FROM [Event].[EventSnapshot] WHERE [OwnerId] = @owner ORDER BY [StreamVersion]"
			: """SELECT "StreamVersion" FROM "Event"."EventSnapshot" WHERE "OwnerId" = @owner ORDER BY "StreamVersion" """);
		DbParameter owner = command.CreateParameter();
		owner.ParameterName = "@owner";
		owner.Value = ownerId;
		command.Parameters.Add(owner);
		List<long> versions = [];
		await using DbDataReader reader = await command.ExecuteReaderAsync();
		while (await reader.ReadAsync())
		{
			versions.Add(reader.GetInt64(0));
		}

		return [.. versions];
	}

	protected static IntegrationDeposited Deposit(Guid id, decimal amount) => new() { StreamId = id, Amount = amount };

	// When each command starts and ends: a batch starts every command before the first ends.
	internal sealed class CommandOrder
	{
		private readonly List<string> _entries = [];

		public IReadOnlyList<string> Entries
		{
			get { lock (_entries) { return [.. _entries]; } }
		}

		public void Add(string entry)
		{
			lock (_entries) { _entries.Add(entry); }
		}

		public void Clear()
		{
			lock (_entries) { _entries.Clear(); }
		}
	}

	internal sealed class CommandOrderInterceptor(CommandOrder order) : IDataCommandInterceptor
	{
		public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			order.Add("start");
			return default;
		}

		public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			order.Add("end");
			return default;
		}

		public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
	}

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
