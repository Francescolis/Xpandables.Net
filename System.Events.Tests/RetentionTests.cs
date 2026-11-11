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
using System.Data;
using System.Events.Data;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>G4: the retention purge deletes settled rows by batches, on one instance at a time.</summary>
public sealed class RetentionTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Purge_DeletesTheDeliveredEventsOlderThanTheRetention()
	{
		var clock = new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(-10));
		await using ServiceProvider provider = Provider(clock);
		await DeliverAsync(provider);              // delivered ten days ago
		clock.Advance(TimeSpan.FromDays(10));
		Guid recent = await DeliverAsync(provider);
		Guid pending = await EnqueueAsync(provider);

		Assert.True(await provider.GetRequiredService<EventRetentionService>().PurgeOnceAsync());

		Assert.Equal([recent, pending], await OutboxIdsAsync(provider));
	}

	[Fact]
	public async Task Purge_ANullRetention_KeepsTheRows()
	{
		var clock = new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(-10));
		await using ServiceProvider provider = Provider(clock, options => options.OutboxProcessed = null);
		Guid old = await DeliverAsync(provider);

		Assert.True(await provider.GetRequiredService<EventRetentionService>().PurgeOnceAsync());

		Assert.Equal([old], await OutboxIdsAsync(provider));
	}

	[Fact]
	public async Task Purge_DeletesByBatches_UntilNoneIsDue()
	{
		var clock = new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(-10));
		await using ServiceProvider provider = Provider(clock, options => options.BatchSize = 2);
		for (int i = 0; i < 5; i++)
		{
			await DeliverAsync(provider);
		}

		Assert.True(await provider.GetRequiredService<EventRetentionService>().PurgeOnceAsync());

		Assert.Empty(await OutboxIdsAsync(provider));
	}

	[Fact] // one instance at a time: the lease row of the subscriptions table, named after the outbox it purges
	public async Task Purge_TheLeaseHeldByAnotherInstance_DeletesNothing()
	{
		await using ServiceProvider provider = Provider(TimeProvider.System);
		EventRetentionService other = OtherInstance(provider);

		Assert.True(await provider.GetRequiredService<EventRetentionService>().PurgeOnceAsync());
		Assert.False(await other.PurgeOnceAsync());
		Assert.True(await provider.GetRequiredService<EventRetentionService>().PurgeOnceAsync());   // the holder renews it

		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand lease = connection.CreateCommand();
		lease.CommandText = """SELECT "Owner" FROM "EventSubscriptions" WHERE "Name" = '$retention:Event.EventOutbox'""";
		Assert.IsType<string>(lease.ExecuteScalar());   // held, under the name of the outbox it purges
	}

	[Fact] // a stopped instance lets another take over at once, not when its lease expires
	public async Task Stop_ReleasesTheLease()
	{
		await using ServiceProvider provider = Provider(TimeProvider.System);
		EventRetentionService service = provider.GetRequiredService<EventRetentionService>();
		EventRetentionService other = OtherInstance(provider);
		Assert.True(await service.PurgeOnceAsync());

		await service.StartAsync(CancellationToken.None);
		await service.StopAsync(CancellationToken.None);

		Assert.True(await other.PurgeOnceAsync());
	}

	[Fact] // dead letters older than SubscriptionDeadLetters go, whichever subscription skipped them (composite key)
	public async Task Purge_DeletesTheOldDeadLetters()
	{
		await using ServiceProvider provider = Provider(TimeProvider.System);
		Guid old = Guid.NewGuid();
		InsertDeadLetter("orders", old, DateTime.UtcNow.AddDays(-40));
		InsertDeadLetter("billing", old, DateTime.UtcNow.AddDays(-40));
		InsertDeadLetter("orders", Guid.NewGuid(), DateTime.UtcNow.AddDays(-1));

		Assert.True(await provider.GetRequiredService<EventRetentionService>().PurgeOnceAsync());

		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand count = connection.CreateCommand();
		count.CommandText = """SELECT COUNT(*) FROM "EventSubscriptionDeadLetters" """;
		Assert.Equal(1L, (long)count.ExecuteScalar()!);
	}

	// A dead letter as F's subscriptions write it (the record is internal to Xpandables.Events).
	private void InsertDeadLetter(string subscription, Guid eventId, DateTime createdOn)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand insert = connection.CreateCommand();
		insert.CommandText = """INSERT INTO "EventSubscriptionDeadLetters" ("SubscriptionName", "EventId", "Position", "Error", "CreatedOn") VALUES ($name, $id, '0', 'x', $created)""";
		insert.Parameters.AddWithValue("$name", subscription);
		insert.Parameters.AddWithValue("$id", eventId);
		insert.Parameters.AddWithValue("$created", createdOn);
		insert.ExecuteNonQuery();
	}

	private static EventRetentionService OtherInstance(ServiceProvider provider) => new(
		provider.GetRequiredService<IServiceScopeFactory>(),
		provider.GetRequiredService<IOptionsMonitor<EventRetentionOptions>>(),
		NullLogger<EventRetentionService>.Instance);

	private ServiceProvider Provider(TimeProvider clock, Action<EventRetentionOptions>? configure = null) =>
		_database.CreateProvider(configure: services =>
		{
			services.AddSingleton(clock);
			services.AddLogging();
			services.AddXEventRetention(options =>
			{
				options.Pause = TimeSpan.Zero;
				configure?.Invoke(options);
			});
		});

	private static async Task<Guid> EnqueueAsync(ServiceProvider provider)
	{
		var shipped = new SqliteShipped { Reference = Guid.NewGuid().ToString("N") };
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([shipped]);
		return shipped.EventId;
	}

	// Enqueued, claimed and completed: PROCESSED, stamped with the clock's time.
	private static async Task<Guid> DeliverAsync(ServiceProvider provider)
	{
		Guid id = await EnqueueAsync(provider);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
		OutboxClaim claim = await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5));
		await outbox.CompleteAsync([new CompletedOutboxEvent(id) { ClaimId = claim.ClaimId }]);
		return id;
	}

	private static async Task<List<Guid>> OutboxIdsAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		var ids = new List<Guid>();
		await foreach (Guid id in scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().GetRepository<DataEventOutbox>()
			.QueryAsync(DataQuery.For<DataEventOutbox>().OrderBy(e => e.Sequence).Select(e => e.KeyId)))
		{
			ids.Add(id);
		}

		return ids;
	}
}
