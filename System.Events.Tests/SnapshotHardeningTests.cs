/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Events.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.Tests.Support;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Events.Tests;

/// <summary>A snapshot that cannot be read or written never blocks the aggregate; old snapshots are pruned.</summary>
public sealed class SnapshotHardeningTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task UnreadableSnapshot_IsLogged_AndTheAggregateReplayedInFull()
	{
		Guid id = Guid.CreateVersion7();
		await using (ServiceProvider writer = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 2))
		{
			await AppendAsync(writer, id, increments: 3);
		}

		Assert.Equal(1L, Count("EventSnapshot"));

		// An application that no longer knows the memento's name.
		var logger = new ListLogger<EventStore<DataEventDomain, DataEventSnapshot>>();
		await using ServiceProvider reader = Build(withMemento: false, json: AggregateStoreJsonContext.Default, frequency: 2,
			extra: services => services.AddSingleton<ILogger<EventStore<DataEventDomain, DataEventSnapshot>>>(logger));
		await using AsyncServiceScope scope = reader.CreateAsyncScope();

		SnapshotCounter read = await scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().ReadAsync(id);

		Assert.Equal((3, 0, 2L), (read.Count, read.Restores, read.StreamVersion));
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning
			&& entry.Message.Contains("cannot be read; the stream is replayed in full", StringComparison.Ordinal));
	}

	[Fact]
	public async Task FailingSnapshot_IsLogged_AndTheAppendStored()
	{
		var logger = new ListLogger<AggregateStore<SnapshotCounter>>();
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: NoMementoJsonContext.Default, frequency: 1,
			extra: services => services.AddSingleton<ILogger<AggregateStore<SnapshotCounter>>>(logger));

		await AppendAsync(provider, id, increments: 2);

		Assert.Equal(0L, Count("EventSnapshot"));
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning
			&& entry.Message.Contains("failed; the append goes on without it", StringComparison.Ordinal));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Assert.Equal(2, (await scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().ReadAsync(id)).Count);
	}

	[Fact]
	public async Task Snapshots_ArePrunedToTheTwoNewest()
	{
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1);

		var counter = new SnapshotCounter();
		for (int append = 0; append < 4; append++)
		{
			counter.Increment(id);
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().AppendAsync(counter);
		}

		Assert.Equal([2L, 3L], SnapshotVersions());
	}

	[Fact] // review F.12 M1: a truncated stream is read back only through its snapshot
	public async Task UnreadableSnapshot_OfATruncatedStream_ThrowsSayingSo()
	{
		Guid id = Guid.CreateVersion7();
		await using (ServiceProvider writer = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 2))
		{
			await AppendAsync(writer, id, increments: 3);
			await using AsyncServiceScope scope = writer.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<IEventStore>()
				.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 10 });
		}

		await using ServiceProvider reader = Build(withMemento: false, json: AggregateStoreJsonContext.Default, frequency: 2);
		await using AsyncServiceScope readerScope = reader.CreateAsyncScope();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			readerScope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().ReadAsync(id));
		Assert.Contains("truncated before version 2", exception.Message, StringComparison.Ordinal);
		Assert.NotNull(exception.InnerException);
	}

	[Fact] // by stream version, not insertion order; another owner's snapshots stay
	public async Task Prune_KeepsTheNewestByStreamVersion()
	{
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		foreach (long version in new[] { 1L, 3L, 0L, 2L })
		{
			await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = version, BusinessVersion = 1, Memento = new CounterMemento(1) });
		}

		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = Guid.CreateVersion7(), StreamVersion = 0, BusinessVersion = 1, Memento = new CounterMemento(1) });

		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.PruneSnapshotsAsync(id, 0));
		await store.PruneSnapshotsAsync(id, 2);

		Assert.Equal([0L, 2L, 3L], SnapshotVersions());
	}

	[Fact] // the snapshot reads and truncation restore, not the last one inserted
	public async Task LatestSnapshot_IsTheNewestByStreamVersion()
	{
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 5, BusinessVersion = 1, Memento = new CounterMemento(5) });
		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 2, BusinessVersion = 1, Memento = new CounterMemento(2) });

		EnvelopeResult latest = Assert.NotNull(await store.GetLatestSnapshotAsync(id));
		Assert.Equal(5L, latest.StreamVersion);
	}

	[Fact] // the prune runs under a savepoint of its own: its failure keeps the snapshot it follows
	public async Task FailingPrune_IsLogged_AndKeepsTheSnapshot()
	{
		Execute("""CREATE TRIGGER "NoPrune" BEFORE DELETE ON "EventSnapshot" BEGIN SELECT RAISE(ABORT, 'no prune'); END;""");
		var logger = new ListLogger<AggregateStore<SnapshotCounter>>();
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1, keep: 1,
			extra: services => services.AddSingleton<ILogger<AggregateStore<SnapshotCounter>>>(logger));

		var counter = new SnapshotCounter();
		for (int append = 0; append < 2; append++)
		{
			counter.Increment(id);
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().AppendAsync(counter);
		}

		Assert.Equal([0L, 1L], SnapshotVersions());
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("Pruning", StringComparison.Ordinal));
	}

	[Fact] // review F.12 M4: restored from its snapshot, the tail replayed after it, and the next append taken
	public async Task TruncatedAggregate_IsRestoredFromItsSnapshot_AndTakesTheNextAppend()
	{
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 3);

		// Versions 0 to 2, and a snapshot at 2; the truncation keeps the head (2).
		await AppendAsync(provider, id, increments: 3);
		await UseStoreAsync(provider, store => store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 10 }));

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IAggregateStore<SnapshotCounter> aggregates = scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>();
			SnapshotCounter read = await aggregates.ReadAsync(id);
			Assert.Equal((3, 1, 2L), (read.Count, read.Restores, read.StreamVersion));
			read.Increment(id);
			await aggregates.AppendAsync(read);
		}

		await using AsyncServiceScope reader = provider.CreateAsyncScope();
		SnapshotCounter again = await reader.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().ReadAsync(id);
		Assert.Equal((4, 1, 3L), (again.Count, again.Restores, again.StreamVersion));
		Assert.Equal([2L], SnapshotVersions());
	}

	[Fact] // the tail query reads the latest snapshot's version again: a snapshot committed in between must not open a gap
	public async Task SnapshotCommittedBetweenTheTwoReads_LeavesNoGap()
	{
		var hook = new CommandHook();
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider writer = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1000);
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1000,
			extra: services => services.AddSingleton(hook), data: data => data.AddInterceptor<HookInterceptor>());
		await AppendAsync(writer, id, increments: 5);
		await UseStoreAsync(writer, store => store.AppendSnapshotAsync(
			new SnapshotEvent { OwnerId = id, StreamVersion = 1, BusinessVersion = 2, Memento = new CounterMemento(2) }));

		// Just before the tail query (it reads both tables), another writer stores a newer snapshot.
		hook.Once(
			context => context.CommandText.Contains("EventDomain", StringComparison.Ordinal)
				&& context.CommandText.Contains("EventSnapshot", StringComparison.Ordinal),
			() => UseStoreAsync(writer, store => store.AppendSnapshotAsync(
				new SnapshotEvent { OwnerId = id, StreamVersion = 3, BusinessVersion = 4, Memento = new CounterMemento(4) })));

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		StreamFromSnapshot read = await scope.ServiceProvider.GetRequiredService<IEventStore>().ReadFromLatestSnapshotAsync(id);

		Assert.Equal(1L, ((ISnapshotEvent)read.Snapshot!.Value.Event).StreamVersion);
		Assert.Equal(new long?[] { 2, 3, 4 }, read.Events.Select(envelope => envelope.StreamVersion));
	}

	[Fact] // a snapshot type without a StreamVersion column: its latest snapshot, then the whole stream
	public async Task UnversionedSnapshotType_ReadsTheLatestSnapshot_AndTheWholeStream()
	{
		Execute("""
			CREATE TABLE "UnversionedSnapshot" (
			    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
			    "KeyId" TEXT NOT NULL UNIQUE,
			    "OwnerId" TEXT NOT NULL,
			    "BusinessVersion" INTEGER NOT NULL DEFAULT 0,
			    "Status" TEXT NOT NULL,
			    "CausationId" TEXT NULL,
			    "CorrelationId" TEXT NULL,
			    "CreatedOn" TEXT NOT NULL,
			    "UpdatedOn" TEXT NULL,
			    "DeletedOn" TEXT NULL,
			    "EventName" TEXT NOT NULL,
			    "EventVersion" INTEGER NOT NULL DEFAULT 1,
			    "EventData" TEXT NOT NULL
			);
			""");
		Guid id = Guid.CreateVersion7();
		await using ServiceProvider provider = Build(withMemento: true, json: AggregateStoreJsonContext.Default, frequency: 1000, extra: services =>
		{
			services.AddXEventConverter<UnversionedSnapshot, ISnapshotEvent, UnversionedSnapshotConverter>();
			services.AddScoped<IEventStore, EventStore<DataEventDomain, UnversionedSnapshot>>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [new CounterIncremented { StreamId = id }, new CounterIncremented { StreamId = id }, new CounterIncremented { StreamId = id }],
			ExpectedVersion = -1,
		});
		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, BusinessVersion = 1, Memento = new CounterMemento(1) });
		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, BusinessVersion = 3, Memento = new CounterMemento(3) });

		StreamFromSnapshot read = await store.ReadFromLatestSnapshotAsync(id);

		Assert.Equal(new CounterMemento(3), ((ISnapshotEvent)read.Snapshot!.Value.Event).Memento);
		Assert.Equal(new long?[] { 0, 1, 2 }, read.Events.Select(envelope => envelope.StreamVersion));
	}

	private static async Task UseStoreAsync(ServiceProvider provider, Func<IEventStore, Task> use)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await use(scope.ServiceProvider.GetRequiredService<IEventStore>());
	}

	private void Execute(string sql)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		command.ExecuteNonQuery();
	}

	private ServiceProvider Build(
		bool withMemento,
		IJsonTypeInfoResolver json,
		long frequency,
		Action<IServiceCollection>? extra = null,
		int keep = 2,
		Action<DataBuilder>? data = null)
	{
		var types = new Dictionary<string, Type>
		{
			[nameof(CounterIncremented)] = typeof(CounterIncremented),
			[nameof(InboxProbeEvent)] = typeof(InboxProbeEvent),
		};
		if (withMemento)
		{
			types["Tests.CounterMemento"] = typeof(CounterMemento);
		}

		return _database.CreateProvider(types: types, json: json, configureData: data, configure: services =>
		{
			services.Configure<SnapshotOptions>(options =>
			{
				options.SnapshotFrequency = frequency;
				options.Keep = keep;
			});
			services.AddXDomainEventEnricher();
			services.AddXPendingIntegrationEvents();
			services.AddXEventPublisher();
			services.AddXAggregateStore<SnapshotCounter>();
			extra?.Invoke(services);
		});
	}

	private static async Task AppendAsync(ServiceProvider provider, Guid id, int increments)
	{
		var counter = new SnapshotCounter();
		for (int increment = 0; increment < increments; increment++)
		{
			counter.Increment(id);
		}

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IAggregateStore<SnapshotCounter>>().AppendAsync(counter);
	}

	private List<long> SnapshotVersions()
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand select = connection.CreateCommand();
		select.CommandText = "SELECT \"StreamVersion\" FROM \"EventSnapshot\" ORDER BY \"StreamVersion\"";
		using SqliteDataReader rows = select.ExecuteReader();
		var versions = new List<long>();
		while (rows.Read())
		{
			versions.Add(rows.GetInt64(0));
		}

		return versions;
	}

	private long Count(string table)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand count = connection.CreateCommand();
		count.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
		return (long)count.ExecuteScalar()!;
	}
}

/// <summary>A snapshot row without a StreamVersion column.</summary>
[DataRecord]
[Table("UnversionedSnapshot")]
public sealed class UnversionedSnapshot : DataEvent, IDataEventSnapshot
{
	[Column("OwnerId")]
	public required Guid OwnerId { get; init; }

	[Column("BusinessVersion")]
	public int BusinessVersion { get; init; }

	[Column("EventData")]
	public required string EventData { get; init; }
}

public sealed class UnversionedSnapshotConverter : IEventConverter<UnversionedSnapshot, ISnapshotEvent>
{
	public UnversionedSnapshot ConvertEventToData(ISnapshotEvent @event) => new()
	{
		KeyId = @event.EventId,
		OwnerId = @event.OwnerId,
		BusinessVersion = @event.BusinessVersion,
		EventName = "Tests.CounterMemento",
		EventData = JsonSerializer.Serialize((CounterMemento)@event.Memento, AggregateStoreJsonContext.Default.CounterMemento),
	};

	public ISnapshotEvent ConvertDataToEvent(UnversionedSnapshot @event) => new SnapshotEvent
	{
		EventId = @event.KeyId,
		OwnerId = @event.OwnerId,
		BusinessVersion = @event.BusinessVersion,
		Memento = JsonSerializer.Deserialize(@event.EventData, AggregateStoreJsonContext.Default.CounterMemento)!,
	};
}

// The events only: writing a memento with it fails.
[JsonSerializable(typeof(CounterIncremented))]
[JsonSerializable(typeof(InboxProbeEvent))]
internal sealed partial class NoMementoJsonContext : JsonSerializerContext;
