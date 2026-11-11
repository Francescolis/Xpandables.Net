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
using System.Collections.Concurrent;
using System.Data;
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.IntegrationTests.Support;
using System.Globalization;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace System.Events.IntegrationTests;

/// <summary>G1, G2 on real databases: two relays deliver each partition key in order and every event once, and a claim in
/// progress makes another claim take other rows instead of waiting.</summary>
public abstract class RelayTests(EventsFixture fixture)
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task TwoRelays_DeliverEachKeyInOrder_AndEveryEventOnce()
	{
		const int Keys = 4;
		const int PerKey = 15;
		const int Unkeyed = 10;
		const int Total = (Keys * PerKey) + Unkeyed;
		string batch = Guid.NewGuid().ToString("N");
		var receiver = new OrderingReceiver(batch);
		await using ServiceProvider provider = Fixture.CreateProvider(configure: services => services.AddSingleton<IIntegrationEventReceiver>(receiver));

		var events = new List<IIntegrationEvent>();
		for (int index = 0; index < PerKey; index++)
		{
			for (int key = 0; key < Keys; key++)
			{
				events.Add(new IntegrationShipped { Reference = $"{batch}|k{key}|{index}", PartitionKey = $"{batch}-k{key}" });
			}
		}

		for (int index = 0; index < Unkeyed; index++)
		{
			events.Add(new IntegrationShipped { Reference = $"{batch}|u|{index}" });
		}

		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(events);
		}

		using Scheduler first = NewRelay(provider);
		using Scheduler second = NewRelay(provider);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));

		async Task RunAsync(Scheduler relay)
		{
			while (receiver.Delivered < Total)
			{
				if (!await relay.ScheduleAsync(timeout.Token))
				{
					await Task.Delay(20, timeout.Token);
				}
			}
		}

		await Task.WhenAll(Task.Run(() => RunAsync(first)), Task.Run(() => RunAsync(second)));

		Assert.Empty(receiver.Violations);
		Assert.Equal(Total, receiver.Delivered);
	}

	[Fact]
	public async Task AClaimInProgress_LetsAnotherClaimTakeOtherRows_WithoutWaiting()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await DrainAsync(provider);
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(
				[.. Enumerable.Range(0, 30).Select(index => (IIntegrationEvent)new IntegrationShipped { Reference = $"skip-{index}" })]);
		}

		await using AsyncServiceScope holder = provider.CreateAsyncScope();
		await using IDataTransaction transaction = await holder.ServiceProvider.GetRequiredService<IDataUnitOfWork>().BeginTransactionAsync();
		OutboxClaim held = await holder.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, Lease);

		OutboxClaim other;
		await using (AsyncServiceScope rival = provider.CreateAsyncScope())
		{
			other = await rival.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, Lease).WaitAsync(TimeSpan.FromSeconds(10));
		}

		await transaction.CommitAsync();
		Assert.Equal(10, held.Events.Count);
		Assert.Equal(10, other.Events.Count);
		Assert.Empty(held.Events.Select(e => e.EventId).Intersect(other.Events.Select(e => e.EventId)));
	}

	[Fact] // G7 on the servers: a deferral takes its attempt back and the event waits for its retry time
	public async Task Defer_TakesBackTheAttempt_AndTheEventWaitsForItsRetryTime()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await DrainAsync(provider);
		var deferred = new IntegrationShipped { Reference = "deferred" };
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([deferred]);
		}

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
			OutboxClaim claim = await outbox.ClaimAsync(10, Lease);
			Assert.Equal(1, claim.AttemptCounts[deferred.EventId]);
			await outbox.DeferAsync([new DeferredOutboxEvent(deferred.EventId, DateTime.UtcNow.AddHours(1), "not yet") { ClaimId = claim.ClaimId }]);
			Assert.Empty((await outbox.ClaimAsync(10, Lease)).Events);   // waits for its retry time
		}

		string table = Fixture.DatabaseDialect == SqlDialect.SqlServer ? "[Event].[EventOutbox]" : "\"Event\".\"EventOutbox\"";
		string column = Fixture.DatabaseDialect == SqlDialect.SqlServer ? "[NextAttemptOn]" : "\"NextAttemptOn\"";
		string key = Fixture.DatabaseDialect == SqlDialect.SqlServer ? "[KeyId]" : "\"KeyId\"";
		await Fixture.ExecuteAsync($"UPDATE {table} SET {column} = NULL WHERE {key} = '{deferred.EventId}'");

		await using AsyncServiceScope again = provider.CreateAsyncScope();
		OutboxClaim retried = await again.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, Lease);
		Assert.Equal(1, retried.AttemptCounts[deferred.EventId]);   // the deferral did not count
	}

	// Delivers what is claimable now: the next test starts from an outbox whose only claimable events are its own.
	protected static async Task DrainAsync(ServiceProvider provider)
	{
		while (true)
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
			OutboxClaim claim = await outbox.ClaimAsync(1000, Lease);
			if (claim.Events.Count == 0)
			{
				return;
			}

			await outbox.CompleteAsync([.. claim.Events.Select(e => new CompletedOutboxEvent(e.EventId) { ClaimId = claim.ClaimId })]);
		}
	}

	private static Scheduler NewRelay(ServiceProvider provider) => new(
		provider.GetRequiredService<IServiceScopeFactory>(),
		new StaticMonitor(new SchedulerOptions { BatchSize = 8, MaxConcurrentProcessors = 4 }),
		NullLogger<Scheduler>.Instance);

	private sealed class StaticMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
	{
		public SchedulerOptions CurrentValue => value;

		public SchedulerOptions Get(string? name) => value;

		public IDisposable? OnChange(Action<SchedulerOptions, string?> listener) => null;
	}

	// Records what the relays deliver: a key's events must arrive one at a time, in their order, each event once.
	private sealed class OrderingReceiver(string batch) : IIntegrationEventReceiver
	{
		private readonly ConcurrentDictionary<string, int> _next = new(StringComparer.Ordinal);
		private readonly ConcurrentDictionary<string, int> _inFlight = new(StringComparer.Ordinal);
		private readonly ConcurrentDictionary<Guid, bool> _seen = new();
		private readonly ConcurrentQueue<string> _violations = new();
		private int _delivered;

		public int Delivered => Volatile.Read(ref _delivered);

		public IReadOnlyCollection<string> Violations => _violations;

		public async Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			string reference;
			using (JsonDocument document = JsonDocument.Parse(envelope.Payload))
			{
				reference = document.RootElement.GetProperty("Reference").GetString()!;
			}

			if (!reference.StartsWith(batch, StringComparison.Ordinal))
			{
				return;   // another test's event
			}

			if (!_seen.TryAdd(envelope.EventId, true))
			{
				_violations.Enqueue($"{reference} delivered twice");
			}

			string[] parts = reference.Split('|');
			if (parts[1] != "u")
			{
				string key = parts[1];
				if (_inFlight.AddOrUpdate(key, 1, static (_, count) => count + 1) > 1)
				{
					_violations.Enqueue($"{reference}: two events of {key} at once");
				}

				int expected = _next.GetOrAdd(key, 0);
				if (int.Parse(parts[2], CultureInfo.InvariantCulture) != expected)
				{
					_violations.Enqueue($"{reference}: expected index {expected}");
				}

				_next[key] = expected + 1;
				await Task.Delay(TimeSpan.FromMilliseconds(2), cancellationToken);
				_ = _inFlight.AddOrUpdate(key, 0, static (_, count) => count - 1);
			}

			Interlocked.Increment(ref _delivered);
		}
	}
}

public sealed class SqlServerRelayTests(SqlServerEventsFixture fixture) : RelayTests(fixture), IClassFixture<SqlServerEventsFixture>;

// The claim under READ_COMMITTED_SNAPSHOT (the Azure SQL default), where reads take no locks.
public sealed class SqlServerSnapshotRelayTests(SqlServerSnapshotEventsFixture fixture) : RelayTests(fixture), IClassFixture<SqlServerSnapshotEventsFixture>;

public sealed class PostgreSqlRelayTests(PostgreSqlEventsFixture fixture) : RelayTests(fixture), IClassFixture<PostgreSqlEventsFixture>
{
	// PostgreSQL reads the head's committed version without waiting; SQL Server waits for the head's claim to commit, so
	// this state is not observable there.
	[Fact]
	public async Task AKeysNextEvent_WaitsWhileItsHeadIsBeingClaimed_AndTheClaimIsContended()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await DrainAsync(provider);
		string key = Guid.NewGuid().ToString("N");
		var head = new IntegrationShipped { Reference = "head", PartitionKey = key };
		var next = new IntegrationShipped { Reference = "next", PartitionKey = key };
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([head, next]);
		}

		await using AsyncServiceScope holder = provider.CreateAsyncScope();
		await using IDataTransaction transaction = await holder.ServiceProvider.GetRequiredService<IDataUnitOfWork>().BeginTransactionAsync();
		OutboxClaim held = await holder.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(1, TimeSpan.FromMinutes(5));
		Assert.Equal(head.EventId, Assert.Single(held.Events).EventId);

		OutboxClaim other;
		await using (AsyncServiceScope rival = provider.CreateAsyncScope())
		{
			other = await rival.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(5)).WaitAsync(TimeSpan.FromSeconds(10));
		}

		Assert.Empty(other.Events);
		Assert.True(other.Contended);

		await transaction.CommitAsync();
		await using AsyncServiceScope after = provider.CreateAsyncScope();
		OutboxClaim later = await after.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(5));
		Assert.Empty(later.Events);   // the head is being delivered: its key waits
		Assert.False(later.Contended);
	}
}
