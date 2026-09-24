using System.Data;
using System.Events.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.States;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.SnapshotTestModel;

namespace System.Events.Tests;

/// <summary>
/// Snapshots against a real table.
/// <list type="bullet">
/// <item>The memento, declared as the empty <see cref="IMemento"/> interface, was serialized as <c>{}</c> and
/// could not be read back: no snapshot could ever be restored.</item>
/// <item>The snapshot did not record the version it was taken at; restoring relied on the originator to set
/// the aggregate's identity and version.</item>
/// <item>A snapshot was only taken when the version landed exactly on a multiple of the frequency, so an append
/// of several events stepping over it took none; a frequency of zero divided by zero.</item>
/// <item>Every load looked a snapshot up, even for aggregates that cannot restore one.</item>
/// </list>
/// </summary>
public abstract class SnapshotTests<TDatabase>(TDatabase database) : IAsyncLifetime
	where TDatabase : EventStoreDatabase
{
	private ServiceProvider _services = null!;

	public Task InitializeAsync()
	{
		_services = Build(frequency: 3);
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() => await _services.DisposeAsync();

	[Fact]
	public async Task A_Snapshot_Should_Round_Trip_And_Be_Used_On_Load()
	{
		Guid id = Guid.CreateVersion7();
		await CreateAsync(id);
		for (int i = 0; i < 4; i++)
		{
			await DepositAsync(id, 10);
		}

		Assert.Equal("Snapshot.Tests.Account.v1", await database.ScalarAsync<string>(
			$"""SELECT "EventName" FROM {database.Table("EventSnapshot")} WHERE {database.KeyEquals("OwnerId", id)}"""));

		// The events the snapshot covers are gone: only the snapshot can bring their state back.
		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IEventStore>()
				.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 3 });
		}

		Account account = await ReadAsync(id);

		Assert.True(account.RestoredFromSnapshot);
		Assert.Equal(40, account.Balance);
		Assert.Equal(4, account.Deposits);
		Assert.Equal(4, account.StreamVersion);
		Assert.Equal(id, account.StreamId);
	}

	[Fact]
	public async Task An_Append_Stepping_Over_The_Frequency_Should_Take_A_Snapshot()
	{
		Guid id = Guid.CreateVersion7();
		await CreateAsync(id, deposits: 1);

		// From two events to five: the third is crossed without being landed on.
		await DepositAsync(id, 5, times: 3);

		Assert.Equal(4L, await database.ScalarAsync<long>(
			$"""SELECT "StreamVersion" FROM {database.Table("EventSnapshot")} WHERE {database.KeyEquals("OwnerId", id)}"""));
	}

	[Fact]
	public async Task A_Snapshot_Written_Before_10_1_Should_Be_Ignored()
	{
		Guid id = Guid.CreateVersion7();
		await CreateAsync(id, deposits: 1);

		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().GetRepository<DataEventSnapshot>().InsertAsync(
				new DataEventSnapshot { KeyId = Guid.CreateVersion7(), OwnerId = id, EventName = "SnapshotEvent", EventData = """{"Memento":{}}""" });
		}

		Account account = await ReadAsync(id);

		Assert.False(account.RestoredFromSnapshot);
		Assert.Equal(10, account.Balance);
	}

	[Fact]
	public async Task An_Aggregate_That_Cannot_Restore_A_Memento_Should_Not_Look_Snapshots_Up()
	{
		var lookups = new LookupCounter();
		await using ServiceProvider services = Build(frequency: 3, configure: collection =>
		{
			collection.AddSingleton(lookups);
			collection.AddScoped<IEventStore>(provider => new CountingEventStore(
				ActivatorUtilities.CreateInstance<EventStore<DataEventDomain, DataEventSnapshot>>(provider), lookups));
		});

		Guid id = Guid.CreateVersion7();
		await using (AsyncServiceScope scope = services.CreateAsyncScope())
		{
			Ledger ledger = Ledger.Open(id);
			await scope.ServiceProvider.GetRequiredService<IAggregateStore<Ledger>>().AppendAsync(ledger);
		}

		await using (AsyncServiceScope scope = services.CreateAsyncScope())
		{
			_ = await scope.ServiceProvider.GetRequiredService<IAggregateStore<Ledger>>().ReadAsync(id);
		}

		Assert.Equal(0, lookups.Count);
	}

	[Fact]
	public async Task A_Frequency_Of_Zero_Should_Take_No_Snapshot_Instead_Of_Failing()
	{
		await using ServiceProvider services = Build(frequency: 0);
		Guid id = Guid.CreateVersion7();

		await using AsyncServiceScope scope = services.CreateAsyncScope();
		Account account = Account.Open(id);
		account.Deposit(1);
		await scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>().AppendAsync(account);

		Assert.Equal(0L, await database.ScalarAsync<long>(
			$"""SELECT count(*) FROM {database.Table("EventSnapshot")} WHERE {database.KeyEquals("OwnerId", id)}"""));
	}

	[Fact]
	public async Task Schema_Script_Should_Add_The_Version_To_A_10_0_Snapshot_Table_And_Stay_Idempotent()
	{
		switch (database.Dialect)
		{
			case SqlDialect.PostgreSql:
				await database.ExecuteAsync("""
					DROP SCHEMA IF EXISTS "legacy_snapshot" CASCADE;
					CREATE SCHEMA "legacy_snapshot";
					CREATE TABLE "legacy_snapshot"."EventSnapshot" ("KeyId" UUID NOT NULL PRIMARY KEY, "OwnerId" UUID NOT NULL,
					    "Status" VARCHAR(255) NOT NULL, "CausationId" VARCHAR(64) NULL, "CorrelationId" VARCHAR(64) NULL,
					    "CreatedOn" TIMESTAMP NOT NULL, "UpdatedOn" TIMESTAMP NULL, "DeletedOn" TIMESTAMP NULL,
					    "EventName" VARCHAR(255) NOT NULL, "EventData" TEXT NOT NULL, "Sequence" BIGSERIAL NOT NULL);
					""");
				await RunScriptTwiceAsync("legacy_snapshot");
				Assert.Equal(1L, await database.ScalarAsync<long>(
					"SELECT count(*) FROM information_schema.columns WHERE table_schema = 'legacy_snapshot' AND table_name = 'EventSnapshot' AND column_name = 'StreamVersion'"));
				break;

			case SqlDialect.SqlServer:
				await database.ExecuteAsync("""
					IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = 'legacy_snapshot') EXEC('CREATE SCHEMA [legacy_snapshot]');
					IF OBJECT_ID('[legacy_snapshot].[EventSnapshot]', 'U') IS NOT NULL DROP TABLE [legacy_snapshot].[EventSnapshot];
					CREATE TABLE [legacy_snapshot].[EventSnapshot] ([KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, [OwnerId] UNIQUEIDENTIFIER NOT NULL,
					    [Status] NVARCHAR(255) NOT NULL, [CausationId] NVARCHAR(64) NULL, [CorrelationId] NVARCHAR(64) NULL,
					    [CreatedOn] DATETIME2 NOT NULL, [UpdatedOn] DATETIME2 NULL, [DeletedOn] DATETIME2 NULL,
					    [EventName] NVARCHAR(255) NOT NULL, [EventData] NVARCHAR(MAX) NOT NULL, [Sequence] BIGINT IDENTITY(1,1) NOT NULL);
					""");
				await RunScriptTwiceAsync("legacy_snapshot");
				Assert.NotNull(await database.ScalarAsync<int?>("SELECT COL_LENGTH('[legacy_snapshot].[EventSnapshot]', 'StreamVersion')"));
				break;

			default:
				// SQLite had no working event schema before 10.1: the column is part of the table itself.
				await RunScriptTwiceAsync("Event");
				break;
		}
	}

	private ServiceProvider Build(long frequency, Action<IServiceCollection>? configure = null) =>
		database.CreateServices(typeof(SnapshotTestModel), services =>
		{
			services.Configure<SnapshotOptions>(options => options.SnapshotFrequency = frequency);
			configure?.Invoke(services);
		});

	private async Task RunScriptTwiceAsync(string schema)
	{
		string script = database.Scripts.GetCreateAllTablesScript(schema);
		await database.ExecuteAsync(script);
		await database.ExecuteAsync(script);
	}

	private async Task CreateAsync(Guid id, int deposits = 0)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		Account account = Account.Open(id);
		for (int i = 0; i < deposits; i++)
		{
			account.Deposit(10);
		}

		await scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>().AppendAsync(account);
	}

	private async Task DepositAsync(Guid id, int amount, int times = 1)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IAggregateStore<Account> store = scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>();
		Account account = await store.ReadAsync(id);
		for (int i = 0; i < times; i++)
		{
			account.Deposit(amount);
		}

		await store.AppendAsync(account);
	}

	private async Task<Account> ReadAsync(Guid id)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IAggregateStore<Account>>().ReadAsync(id);
	}

	private sealed class CountingEventStore(IEventStore inner, LookupCounter lookups) : IEventStore
	{
		public Task<EnvelopeResult?> GetLatestSnapshotAsync(Guid ownerId, CancellationToken cancellationToken = default)
		{
			lookups.Increment();
			return inner.GetLatestSnapshotAsync(ownerId, cancellationToken);
		}

		public Task<AppendResult> AppendToStreamAsync(AppendRequest request, CancellationToken cancellationToken = default) => inner.AppendToStreamAsync(request, cancellationToken);
		public IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(ReadStreamRequest request, CancellationToken cancellationToken = default) => inner.ReadStreamAsync(request, cancellationToken);
		public IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(ReadAllStreamsRequest request, CancellationToken cancellationToken = default) => inner.ReadAllStreamsAsync(request, cancellationToken);
		public Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default) => inner.GetStreamVersionAsync(streamId, cancellationToken);
		public Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default) => inner.StreamExistsAsync(streamId, cancellationToken);
		public Task DeleteStreamAsync(DeleteStreamRequest request, CancellationToken cancellationToken = default) => inner.DeleteStreamAsync(request, cancellationToken);
		public Task TruncateStreamAsync(TruncateStreamRequest request, CancellationToken cancellationToken = default) => inner.TruncateStreamAsync(request, cancellationToken);
		public IAsyncDisposable SubscribeToStream(SubscribeToStreamRequest request, CancellationToken cancellationToken = default) => inner.SubscribeToStream(request, cancellationToken);
		public IAsyncDisposable SubscribeToAllStreams(SubscribeToAllStreamsRequest request, CancellationToken cancellationToken = default) => inner.SubscribeToAllStreams(request, cancellationToken);
		public Task AppendSnapshotAsync(ISnapshotEvent @event, CancellationToken cancellationToken = default) => inner.AppendSnapshotAsync(@event, cancellationToken);
	}
}

/// <summary>The event types, mementos and aggregates used by <see cref="SnapshotTests{TDatabase}"/>.</summary>
public static class SnapshotTestModel
{
	public sealed record AccountOpened : DomainEvent;

	public sealed record Deposited : DomainEvent
	{
		public int Amount { get; init; }
	}

	[MementoName("Snapshot.Tests.Account.v1")]
	public sealed record AccountMemento(int Balance, int Deposits) : IMemento;

	public sealed class LookupCounter
	{
		private int _count;

		public int Count => Volatile.Read(ref _count);

		public void Increment() => Interlocked.Increment(ref _count);
	}

	public sealed class Account : Aggregate, IAggregateFactory<Account>, IOriginator<AccountMemento>
	{
		public Account()
		{
			On<AccountOpened>(_ => { });
			On<Deposited>(@event =>
			{
				Balance += @event.Amount;
				Deposits++;
			});
		}

		public int Balance { get; private set; }

		public int Deposits { get; private set; }

		public bool RestoredFromSnapshot { get; private set; }

		public static Account Create(CreateArgs args) => new();

		public static Account Open(Guid id)
		{
			var account = new Account();
			account.AppendEvent(new AccountOpened { EventId = Guid.CreateVersion7(), StreamId = id });
			return account;
		}

		public void Deposit(int amount) =>
			AppendEvent(new Deposited { EventId = Guid.CreateVersion7(), StreamId = StreamId, Amount = amount });

		public AccountMemento Save() => new(Balance, Deposits);

		public void Restore(AccountMemento memento)
		{
			Balance = memento.Balance;
			Deposits = memento.Deposits;
			RestoredFromSnapshot = true;
		}
	}

	public sealed class Ledger : Aggregate, IAggregateFactory<Ledger>
	{
		public Ledger() => On<AccountOpened>(_ => { });

		public static Ledger Create(CreateArgs args) => new();

		public static Ledger Open(Guid id)
		{
			var ledger = new Ledger();
			ledger.AppendEvent(new AccountOpened { EventId = Guid.CreateVersion7(), StreamId = id });
			return ledger;
		}
	}
}

[Collection(PostgreSqlCollection.Name)]
public sealed class PostgreSqlSnapshotTests(PostgreSqlEventStoreFixture database) : SnapshotTests<PostgreSqlEventStoreFixture>(database);

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerSnapshotTests(SqlServerEventStoreFixture database) : SnapshotTests<SqlServerEventStoreFixture>(database);

[Collection(SqliteCollection.Name)]
public sealed class SqliteSnapshotTests(SqliteEventStoreFixture database) : SnapshotTests<SqliteEventStoreFixture>(database);
