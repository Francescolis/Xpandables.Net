using System.Data;
using System.Events.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.States;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>The real AggregateStore over SQLite: appends that fail lose nothing, snapshots, integration events.</summary>
public sealed class AggregateStoreSqliteTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Append_FailsThenRetry_SavesTheEvents()
	{
		var failures = new FailureSwitch(1);
		await using ServiceProvider provider = Build(failures);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			await Assert.ThrowsAsync<InvalidOperationException>(() => session.Store.AppendAsync(counter));
			await session.Store.AppendAsync(counter);
		}

		await using Session reader = new(provider);
		SnapshotCounter read = await reader.Store.ReadAsync(id);
		Assert.Equal(2, read.Count);
		Assert.Equal(1, read.StreamVersion);
	}

	[Fact]
	public async Task Append_UnderAFactoryUnitOfWork_RollsBackTheEventsWithTheTransaction()
	{
		var failures = new FailureSwitch(1);
		await using ServiceProvider provider = Build(failures, extra: services =>
		{
			// A unit of work of its own (another connection), as a keyed database would give.
			ServiceDescriptor unitOfWork = services.Last(d => d.ServiceType == typeof(IDataUnitOfWork) && !d.IsKeyedService);
			services.AddXEventUnitOfWork(sp => (IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp));
		});
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			session.Pending.Add(new InboxProbeEvent());
			await Assert.ThrowsAsync<InvalidOperationException>(() => session.Store.AppendAsync(counter));
		}

		await using Session reader = new(provider);
		Assert.False(await reader.Events.StreamExistsAsync(id));
		Assert.Empty(await DequeueAsync(provider));
	}

	[Fact]
	public async Task SnapshotWithoutABusinessVersion_FallsBackToAFullReplay()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 100);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);
		counter.Increment(id);
		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(counter);

			// A snapshot written before the column existed: business version 0, unknown.
			await session.Events.AppendSnapshotAsync(new SnapshotEvent
			{
				OwnerId = id,
				StreamVersion = 1,
				BusinessVersion = 0,
				Memento = new CounterMemento(2),
			});
		}

		await using Session reader = new(provider);
		SnapshotCounter read = await reader.Store.ReadAsync(id);

		Assert.Equal(0, read.Restores);
		Assert.Equal(3, read.BusinessVersion);
	}

	[Fact]
	public async Task Append_TriggerThrowingAfterCommit_SucceedsAndLogsTheSignalFailure()
	{
		var logger = new ListLogger<AggregateStore<SnapshotCounter>>();
		await using ServiceProvider provider = Build(new FailureSwitch(0), extra: services =>
		{
			services.AddSingleton<IEventSchedulerTrigger, ThrowingTrigger>();
			services.AddSingleton<Microsoft.Extensions.Logging.ILogger<AggregateStore<SnapshotCounter>>>(logger);
		});
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			session.Pending.Add(new InboxProbeEvent());

			// The signal only wakes the scheduler early: its next poll delivers the event anyway.
			await session.Store.AppendAsync(counter);
			Assert.Contains(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);

			// The integration event was written with the append: it is not queued again for the next one.
			Assert.Empty(session.Pending.Snapshot());
		}

		// Committed: the events are no longer pending (a retry would append them twice) and are stored with their outbox row.
		Assert.Empty(counter.GetUncommittedEvents());
		await using Session reader = new(provider);
		Assert.True(await reader.Events.StreamExistsAsync(id));
		Assert.Single(await DequeueAsync(provider));
	}

	[Fact]
	public async Task Append_JoinedToAnOuterTransaction_SignalsAfterItCommits_NeverAfterARollback()
	{
		var trigger = new CountingTrigger();
		await using ServiceProvider provider = Build(new FailureSwitch(0), extra: services =>
			services.AddSingleton<IEventSchedulerTrigger>(trigger));

		foreach (bool commit in new[] { false, true })
		{
			var counter = new SnapshotCounter();
			counter.Increment(Guid.CreateVersion7());
			await using Session session = new(provider);
			await using IDataTransaction outer = await session.UnitOfWork.BeginTransactionAsync();

			session.Pending.Add(new InboxProbeEvent());
			await session.Store.AppendAsync(counter);                   // joins the outer transaction
			Assert.Equal(0, trigger.Signals);

			if (commit)
			{
				await outer.CommitAsync();
			}
			else
			{
				await outer.RollbackAsync();
			}
		}

		Assert.Equal(1, trigger.Signals);
	}

	private sealed class CountingTrigger : IEventSchedulerTrigger
	{
		private int _signals;

		public int Signals => Volatile.Read(ref _signals);

		public void Signal() => Interlocked.Increment(ref _signals);

		public Task WaitAsync(CancellationToken cancellationToken = default) => Task.Delay(Timeout.Infinite, cancellationToken);
	}

	private sealed class ThrowingTrigger : IEventSchedulerTrigger
	{
		public void Signal() => throw new InvalidOperationException("trigger failed");

		public Task WaitAsync(CancellationToken cancellationToken = default) => Task.Delay(Timeout.Infinite, cancellationToken);
	}

	[Fact]
	public async Task Append_PublisherThrows_RetrySavesEventsAndIntegrationEventsOnce()
	{
		var failures = new FailureSwitch(1);
		await using ServiceProvider provider = Build(failures);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			session.Pending.Add(new InboxProbeEvent());
			await Assert.ThrowsAsync<InvalidOperationException>(() => session.Store.AppendAsync(counter));
			await session.Store.AppendAsync(counter);
		}

		Assert.Single(await DequeueAsync(provider));
	}

	[Fact]
	public async Task Append_IntegrationEventsWithoutDomainEvents_AreEnqueued()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0));

		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(new SnapshotCounter(), [new InboxProbeEvent()]);
		}

		Assert.Single(await DequeueAsync(provider));
	}

	[Fact] // written with the aggregate's events, it waits in the outbox until its time
	public async Task Append_ScheduledIntegrationEvent_IsNotClaimedBeforeItsTime()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0));
		DateTimeOffset notBefore = new(DateTimeOffset.UtcNow.AddHours(1).UtcTicks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);

		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(new SnapshotCounter(), [new InboxProbeEvent { NotBefore = notBefore }]);
		}

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
		Assert.Empty((await outbox.ClaimAsync(100, TimeSpan.FromMinutes(5))).Events);
		Assert.Equal(notBefore, await outbox.GetNextDueOnAsync());
	}

	[Fact] // G1: without a key of their own, the aggregate's integration events are ordered by its stream
	public async Task Append_IntegrationEvents_TakeTheStreamIdAsPartitionKey_UnlessKeyedOrScheduled()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0));
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(counter,
			[
				new InboxProbeEvent(),
				new InboxProbeEvent { PartitionKey = "customer-7" },
				new InboxProbeEvent { NotBefore = DateTimeOffset.UtcNow.AddHours(1) },
			]);
		}

		Assert.Equal([id.ToString(), "customer-7", null], await PartitionKeysAsync(provider));
	}

	[Fact]
	public async Task Append_ConsumerAddsPendingIntegrationEvent_LandsInThisOutbox()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), addPendingFromConsumer: true);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(counter, [new InboxProbeEvent()]);
			Assert.Empty(session.Pending.Snapshot());
		}

		Assert.Equal(2, (await DequeueAsync(provider)).Count);
	}

	[Fact]
	public async Task Snapshot_TakenWhenTheAppendCrossesABoundary()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 3);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();

		await using Session session = new(provider);
		counter.Increment(id);
		counter.Increment(id);
		await session.Store.AppendAsync(counter);
		Assert.Null(await session.Events.GetLatestSnapshotAsync(id));

		// Two events then one: the third event crosses the frequency, though no batch ends on a round version.
		counter.Increment(id);
		await session.Store.AppendAsync(counter);
		EnvelopeResult? snapshot = await session.Events.GetLatestSnapshotAsync(id);
		Assert.NotNull(snapshot);
		Assert.Equal(2, snapshot.Value.StreamVersion);
	}

	[Fact]
	public async Task SnapshotFrequencyZero_DisablesSnapshots()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 0);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);
		counter.Increment(id);

		await using Session session = new(provider);
		await session.Store.AppendAsync(counter);

		Assert.Null(await session.Events.GetLatestSnapshotAsync(id));
		Assert.Equal(2, (await session.Store.ReadAsync(id)).Count);
	}

	[Fact]
	public async Task ReadAsync_ReadsTheStreamWithoutALimit()
	{
		var commands = new StoreStatementTests.Commands();
		await using ServiceProvider provider = Build(
			new FailureSwitch(0),
			snapshotFrequency: 0,
			extra: services => services.AddSingleton(commands),
			configureData: data => data.AddInterceptor<StoreStatementTests.Recording>());
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using Session session = new(provider);
		await session.Store.AppendAsync(counter);
		commands.Texts.Clear();
		_ = await session.Store.ReadAsync(id);

		string read = Assert.Single(commands.Texts);
		Assert.DoesNotContain("LIMIT", read, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ReadAsync_ReplaysAHundredEventsAsTheyAreRead()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 0);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		for (int i = 0; i < 100; i++)
		{
			counter.Increment(id);
		}

		await using Session session = new(provider);
		await session.Store.AppendAsync(counter);
		SnapshotCounter read = await session.Store.ReadAsync(id);

		Assert.Equal((100, 99L, 99L), (read.Count, read.StreamVersion, read.ExpectedStreamVersion));
		Assert.Empty(read.GetUncommittedEvents());
		await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => session.Store.ReadAsync(Guid.CreateVersion7()));
	}

	[Fact]
	public async Task ReadAsync_FromASnapshotThenItsTail()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 3);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();

		await using (Session session = new(provider))
		{
			counter.Increment(id);
			counter.Increment(id);
			counter.Increment(id);
			await session.Store.AppendAsync(counter);
			counter.Increment(id);
			await session.Store.AppendAsync(counter);
		}

		await using Session reader = new(provider);
		SnapshotCounter read = await reader.Store.ReadAsync(id);
		Assert.Equal(4, read.Count);
		Assert.Equal(3, read.StreamVersion);
		Assert.Equal(id, read.StreamId);
		Assert.Equal(1, read.Restores);

		// BusinessVersion (1 + one per significant event) is kept on append and restored from the snapshot.
		Assert.Equal(5, counter.BusinessVersion);
		Assert.Equal(5, read.BusinessVersion);
	}

	[Fact]
	public async Task Append_ConsumerAddedIntegrationEvent_IsWrittenOnceAfterARetry()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(1), addPendingFromConsumer: true, pendingBeforeThrowing: true);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			session.Pending.Add(new InboxProbeEvent());
			await Assert.ThrowsAsync<InvalidOperationException>(() => session.Store.AppendAsync(counter));
			await session.Store.AppendAsync(counter);
		}

		// The caller's event once, and the consumer's event once: the first attempt's copy was discarded.
		Assert.Equal(2, (await DequeueAsync(provider)).Count);
	}

	[Fact]
	public async Task SoftDeletedAggregate_IsNotRestoredFromItsSnapshot()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 1);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);
		counter.Increment(id);

		await using Session session = new(provider);
		await session.Store.AppendAsync(counter);
		await session.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });

		Assert.Null(await session.Events.GetLatestSnapshotAsync(id));
		await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => session.Store.ReadAsync(id));
	}

	[Fact]
	public async Task SnapshotWithoutAStreamVersion_FallsBackToAFullReplay()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), snapshotFrequency: 1000);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);
		counter.Increment(id);
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(counter);

			// As a converter written before the StreamVersion column would build it: the version is unknown.
			await session.Events.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, Memento = new CounterMemento(3) });
		}

		await using Session reader = new(provider);
		SnapshotCounter read = await reader.Store.ReadAsync(id);
		Assert.Equal(3, read.Count);
		Assert.Equal(2, read.StreamVersion);
	}

	[Fact]
	public async Task Append_WithoutAnAmbientScope_KeepsConsumerAddedIntegrationEvents()
	{
		await using ServiceProvider provider = Build(new FailureSwitch(0), addPendingFromConsumer: true);
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().AppendAsync(counter);
		}

		Assert.Single(await DequeueAsync(provider));
	}

	[Fact] // snapshots are stamped by the injected clock: CreatedOn when appended, DeletedOn when the stream is soft-deleted
	public async Task Snapshot_StampsFromTheInjectedClock()
	{
		var at = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
		await using ServiceProvider provider = Build(
			new FailureSwitch(0),
			snapshotFrequency: 1000,
			extra: services => services.AddSingleton<TimeProvider>(new FakeTimeProvider(at)));
		Guid id = Guid.CreateVersion7();
		var counter = new SnapshotCounter();
		counter.Increment(id);

		await using (Session session = new(provider))
		{
			await session.Store.AppendAsync(counter);
			await session.Events.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, Memento = new CounterMemento(1) });
			EnvelopeResult snapshot = (await session.Events.GetLatestSnapshotAsync(id))!.Value;
			Assert.Equal((TimeSpan.Zero, at), (snapshot.OccurredOn.Offset, snapshot.OccurredOn));
			Assert.Equal((at.UtcDateTime, DateTimeKind.Utc), (snapshot.Event.OccurredOn, snapshot.Event.OccurredOn.Kind));
			await session.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });
		}

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataRepository<DataEventSnapshot> snapshots = scope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.GetRepository<DataEventSnapshot>();
		List<DataEventSnapshot> rows = [];
		await foreach (DataEventSnapshot row in snapshots.QueryAsync(DataQuery.For<DataEventSnapshot>().Where(e => e.OwnerId == id).Build()))
		{
			rows.Add(row);
		}

		DataEventSnapshot stored = Assert.Single(rows);
		Assert.Equal((at.UtcDateTime, (DateTime?)at.UtcDateTime), (stored.CreatedOn, stored.DeletedOn));
	}

	private ServiceProvider Build(FailureSwitch failures, long snapshotFrequency = 50, bool addPendingFromConsumer = false, bool pendingBeforeThrowing = false, Action<IServiceCollection>? extra = null, Action<DataBuilder>? configureData = null) =>
		_database.CreateProvider(
			configureData: configureData,
			types: new Dictionary<string, Type> { ["Tests.CounterMemento"] = typeof(CounterMemento) },
			json: AggregateStoreJsonContext.Default,
			configure: services =>
			{
				services.AddSingleton(failures);
				services.Configure<SnapshotOptions>(options => options.SnapshotFrequency = snapshotFrequency);
				services.AddXDomainEventEnricher();
				services.AddXPendingIntegrationEvents();
				services.AddXEventPublisher();
				if (pendingBeforeThrowing)
				{
					services.AddXEventConsumer<CounterIncremented, PendingAddingConsumer>(factory: null);
				}

				services.AddXEventConsumer<CounterIncremented, ThrowingCounterConsumer>(factory: null);
				if (addPendingFromConsumer && !pendingBeforeThrowing)
				{
					services.AddXEventConsumer<CounterIncremented, PendingAddingConsumer>(factory: null);
				}

				services.AddXAggregateStore<SnapshotCounter>();
				extra?.Invoke(services);
			});

	private static async Task<List<string?>> PartitionKeysAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataRepository<DataEventOutbox> outbox = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().GetRepository<DataEventOutbox>();
		var keys = new List<string?>();
		await foreach (string? key in outbox.QueryAsync(DataQuery.For<DataEventOutbox>().OrderBy(e => e.Sequence).Select(e => e.PartitionKey)))
		{
			keys.Add(key);
		}

		return keys;
	}

	private static async Task<IReadOnlyList<IntegrationEventEnvelope>> DequeueAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return (await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(100, TimeSpan.FromMinutes(5))).Events;
	}

	/// <summary>A scope that is also the ambient request scope, as the mediator establishes it.</summary>
	private sealed class Session : IAsyncDisposable
	{
		private readonly AsyncServiceScope _scope;
		private readonly IDisposable _ambient;

		public Session(ServiceProvider provider)
		{
			_scope = provider.CreateAsyncScope();
			_ambient = RequestScopeAccessor.BeginScope(_scope.ServiceProvider);
		}

		public IAggregateStore<SnapshotCounter> Store => _scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>();

		public IEventStore Events => _scope.ServiceProvider.GetRequiredService<IEventStore>();

		public IPendingIntegrationEvents Pending => _scope.ServiceProvider.GetRequiredService<IPendingIntegrationEvents>();

		public IDataUnitOfWork UnitOfWork => _scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);

		public async ValueTask DisposeAsync()
		{
			_ambient.Dispose();
			await _scope.DisposeAsync();
		}
	}
}

/// <summary>Fails the first <c>n</c> consumptions.</summary>
public sealed class FailureSwitch(int failures)
{
	private int _remaining = failures;

	public bool ShouldFail() => Interlocked.Decrement(ref _remaining) >= 0;
}

public sealed class ThrowingCounterConsumer(FailureSwitch failures) : IEventConsumer<CounterIncremented>
{
	public Task ConsumeAsync(CounterIncremented @event, CancellationToken cancellationToken = default) =>
		failures.ShouldFail() ? throw new InvalidOperationException("The consumer failed.") : Task.CompletedTask;
}

public sealed class PendingAddingConsumer(IPendingIntegrationEvents pending) : IEventConsumer<CounterIncremented>
{
	public Task ConsumeAsync(CounterIncremented @event, CancellationToken cancellationToken = default)
	{
		pending.Add(new InboxProbeEvent());
		return Task.CompletedTask;
	}
}

public sealed record CounterIncremented : DomainEvent;

/// <summary>An aggregate whose memento carries only its count: identity and version come from the snapshot.</summary>
public sealed class SnapshotCounter : Aggregate, IAggregateFactory<SnapshotCounter>, IOriginator
{
	public SnapshotCounter() => On<CounterIncremented>(_ => Count++);

	public int Count { get; private set; }

	public int Restores { get; private set; }

	public static SnapshotCounter Create(CreateArgs args) => new();

	public void Increment(Guid id) => AppendEvent(new CounterIncremented { StreamId = id });

	public IMemento Save() => new CounterMemento(Count);

	// Every increment is a business change: BusinessVersion counts them.
	protected override bool IsSignificantBusinessEvent(IDomainEvent @event) => true;

	public void Restore(IMemento memento)
	{
		Count = ((CounterMemento)memento).Count;
		Restores++;
	}
}

[JsonSerializable(typeof(CounterIncremented))]
[JsonSerializable(typeof(InboxProbeEvent))]
[JsonSerializable(typeof(CounterMemento))]
[JsonSerializable(typeof(SqliteDeposited))]
[JsonSerializable(typeof(SqliteShipped))]
internal sealed partial class AggregateStoreJsonContext : JsonSerializerContext;
