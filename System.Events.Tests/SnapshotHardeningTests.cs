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
using System.Events.Data;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.Tests.Support;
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
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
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
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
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

	private ServiceProvider Build(bool withMemento, IJsonTypeInfoResolver json, long frequency, Action<IServiceCollection>? extra = null)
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

		return _database.CreateProvider(types: types, json: json, configure: services =>
		{
			services.Configure<SnapshotOptions>(options => options.SnapshotFrequency = frequency);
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

// The events only: writing a memento with it fails.
[JsonSerializable(typeof(CounterIncremented))]
[JsonSerializable(typeof(InboxProbeEvent))]
internal sealed partial class NoMementoJsonContext : JsonSerializerContext;
