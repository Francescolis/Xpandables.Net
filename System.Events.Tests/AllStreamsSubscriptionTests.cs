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
using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

using static System.Events.Tests.Support.SqliteEventsDatabase;

namespace System.Events.Tests;

/// <summary>Named all-streams subscriptions: checkpoint, restart, start position, lease, poison policy.</summary>
public sealed class AllStreamsSubscriptionTests : IDisposable
{
	private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);
	private readonly SqliteEventsDatabase _database = new();
	private readonly ServiceProvider _provider;

	public AllStreamsSubscriptionTests() => _provider = _database.CreateProvider();

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact]
	public async Task Delivers_EveryEventInOrder_WithItsPosition_AndSavesTheCheckpoint()
	{
		Guid a = await AppendAsync(Guid.CreateVersion7(), 1m, 2m);
		Guid b = await AppendAsync(Guid.CreateVersion7(), 3m);
		var received = new ConcurrentQueue<EventEnvelope>();

		await using (Subscribe("orders", received.Enqueue))
		{
			await WaitUntilAsync(() => received.Count == 3);
			EventPosition last = received.Last().Position;
			await WaitUntilAsync(async () => (await InfoAsync("orders"))?.Position == last);
		}

		Assert.Equal([a, a, b], received.Select(envelope => envelope.Event.StreamId));
		EventPosition[] positions = [.. received.Select(envelope => envelope.Position)];
		Assert.True(positions[0] < positions[1] && positions[1] < positions[2]);
	}

	[Fact]
	public async Task Restart_ResumesAfterTheCheckpoint()
	{
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m);
		var first = new ConcurrentQueue<EventEnvelope>();
		await using (Subscribe("projection", first.Enqueue))
		{
			await WaitUntilAsync(() => first.Count == 2);
			EventPosition last = first.Last().Position;
			await WaitUntilAsync(async () => (await InfoAsync("projection"))?.Position == last);
		}

		Guid later = await AppendAsync(Guid.CreateVersion7(), 3m);
		var second = new ConcurrentQueue<EventEnvelope>();
		await using (Subscribe("projection", second.Enqueue))
		{
			await WaitUntilAsync(() => second.Count == 1);
			await Task.Delay(200);
		}

		Assert.Equal([later], second.Select(envelope => envelope.Event.StreamId));
	}

	[Fact]
	public async Task StartFromEnd_SkipsTheStoredEvents()
	{
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m);
		var received = new ConcurrentQueue<EventEnvelope>();
		await using IAsyncDisposable subscription = Subscribe("live", received.Enqueue, startFrom: SubscriptionStartFrom.End);
		await WaitUntilAsync(async () => await InfoAsync("live") is not null);

		Guid later = await AppendAsync(Guid.CreateVersion7(), 3m);

		await WaitUntilAsync(() => received.Count == 1);
		await Task.Delay(200);
		Assert.Equal([later], received.Select(envelope => envelope.Event.StreamId));
	}

	[Fact]
	public async Task SecondInstance_WaitsForTheLease_ThenResumesFromTheCheckpoint()
	{
		var first = new ConcurrentQueue<EventEnvelope>();
		var second = new ConcurrentQueue<EventEnvelope>();
		// Disposed below to hand over; the declaration still disposes it when an assertion fails first.
		await using IAsyncDisposable holder = Subscribe("shared", first.Enqueue);
		await AppendAsync(Guid.CreateVersion7(), 1m);
		await WaitUntilAsync(() => first.Count == 1);
		await using IAsyncDisposable waiter = Subscribe("shared", second.Enqueue);

		await AppendAsync(Guid.CreateVersion7(), 2m);
		await WaitUntilAsync(() => first.Count == 2);
		await Task.Delay(200);
		Assert.Empty(second);
		EventPosition last = first.Last().Position;
		await WaitUntilAsync(async () => (await InfoAsync("shared"))?.Position == last);
		await holder.DisposeAsync();

		Guid later = await AppendAsync(Guid.CreateVersion7(), 3m);
		await WaitUntilAsync(() => second.Count == 1);
		Assert.Equal([later], second.Select(envelope => envelope.Event.StreamId));
	}

	[Fact]
	public async Task PoisonEvent_UnderRetry_FaultsTheSubscription_UntilResumed()
	{
		await AppendAsync(Guid.CreateVersion7(), 13m);
		await AppendAsync(Guid.CreateVersion7(), 1m);
		int attempts = 0;
		bool poisoned = true;
		var received = new ConcurrentQueue<EventEnvelope>();
		await using IAsyncDisposable subscription = Subscribe("billing", envelope =>
		{
			if (Volatile.Read(ref poisoned) && ((SqliteDeposited)envelope.Event).Amount == 13m)
			{
				Interlocked.Increment(ref attempts);
				throw new InvalidOperationException("poison");
			}

			received.Enqueue(envelope);
		}, onError: SubscriptionErrorPolicy.Retry(3));

		await WaitUntilAsync(async () => (await InfoAsync("billing"))?.Status == EventSubscriptionStatus.Faulted);
		EventSubscriptionInfo faulted = (await InfoAsync("billing"))!;
		Assert.Equal(3, faulted.Failures);
		Assert.Contains("poison", faulted.LastError, StringComparison.Ordinal);
		await Task.Delay(200);
		Assert.Equal(3, Volatile.Read(ref attempts));
		Assert.Empty(received);

		Volatile.Write(ref poisoned, false);
		await using (AsyncServiceScope scope = _provider.CreateAsyncScope())
		{
			Assert.True(await scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>().ResumeAsync("billing"));
		}

		await WaitUntilAsync(() => received.Count == 2);
	}

	[Fact]
	public async Task PoisonEvent_UnderSkipToDeadLetter_IsDeadLetteredAndTheRestDelivered()
	{
		await AppendAsync(Guid.CreateVersion7(), 13m);
		Guid healthy = await AppendAsync(Guid.CreateVersion7(), 1m);
		var received = new ConcurrentQueue<EventEnvelope>();
		await using IAsyncDisposable subscription = Subscribe("audit", envelope =>
		{
			if (((SqliteDeposited)envelope.Event).Amount == 13m)
			{
				throw new InvalidOperationException("poison");
			}

			received.Enqueue(envelope);
		}, onError: SubscriptionErrorPolicy.SkipToDeadLetter(2));

		await WaitUntilAsync(() => received.Count == 1);

		Assert.Equal([healthy], received.Select(envelope => envelope.Event.StreamId));
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand count = connection.CreateCommand();
		count.CommandText = "SELECT COUNT(*) FROM \"EventSubscriptionDeadLetters\" WHERE \"SubscriptionName\" = 'audit'";
		Assert.Equal(1L, (long)count.ExecuteScalar()!);
		Assert.Equal(EventSubscriptionStatus.Active, (await InfoAsync("audit"))!.Status);
	}

	[Theory]
	[InlineData("$retention")]
	[InlineData(" ")]
	public void InvalidName_IsRefused(string name)
	{
		using AsyncServiceScope scope = _provider.CreateAsyncScope();
		Assert.Throws<ArgumentException>(() => scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(
			new SubscribeToAllStreamsRequest { Name = name, OnEvent = (_, _) => ValueTask.CompletedTask }));
	}

	[Fact]
	public async Task LongBatch_RenewsTheLeaseWithTheCheckpoint_BeforeTheBatchEnds()
	{
		var clock = new FakeTimeProvider();
		await using ServiceProvider clocked = _database.CreateProvider(configure: services => services.AddSingleton<TimeProvider>(clock));
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var received = new ConcurrentQueue<EventEnvelope>();
		await using IAsyncDisposable subscription = Subscribe(clocked, "long", async (envelope, token) =>
		{
			received.Enqueue(envelope);
			if (received.Count == 1)
			{
				// Past half of the 10-second lease: the lease is renewed, with the checkpoint, before the next event.
				clock.Advance(TimeSpan.FromSeconds(6));
				return;
			}

			await release.Task.WaitAsync(token);
		});

		await WaitUntilAsync(() => received.Count == 2);

		// The second event is still being delivered: only the renewal inside the batch saved the first one.
		Assert.Equal(received.First().Position, (await InfoAsync("long"))!.Position);
		release.SetResult();
		EventPosition last = received.Last().Position;
		await WaitUntilAsync(async () => (await InfoAsync("long"))?.Position == last);
	}

	[Fact]
	public async Task LostLease_StopsTheBatch()
	{
		var clock = new FakeTimeProvider();
		await using ServiceProvider clocked = _database.CreateProvider(configure: services => services.AddSingleton<TimeProvider>(clock));
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m);
		var received = new ConcurrentQueue<EventEnvelope>();
		await using IAsyncDisposable subscription = Subscribe(clocked, "taken", (envelope, _) =>
		{
			received.Enqueue(envelope);
			if (received.Count == 1)
			{
				// Another instance takes the lease while the first event is delivered, past half of the lease.
				TakeLease("taken", "other");
				clock.Advance(TimeSpan.FromSeconds(6));
			}

			return ValueTask.CompletedTask;
		});

		await WaitUntilAsync(() => received.Count == 1);
		await Task.Delay(300);

		Assert.Single(received);
		Assert.Equal("other", (await InfoAsync("taken"))!.Owner);
	}

	[Fact]
	public async Task Lease_RunsAtLeastLeaseDuration_FromTheDatabaseTimeItWasTaken()
	{
		// A first subscription warms the path, so that the lease below is taken right after `before`.
		await using (Subscribe(_provider, "warm", (_, _) => ValueTask.CompletedTask))
		{
			await WaitUntilAsync(async () => (await InfoAsync("warm"))?.LeaseUntil is not null);
		}

		DateTime before = DatabaseNow();
		await using IAsyncDisposable subscription = Subscribe(_provider, "leased", (_, _) => ValueTask.CompletedTask, TimeSpan.FromHours(1));
		await WaitUntilAsync(async () => (await InfoAsync("leased"))?.LeaseUntil is not null);

		// Taken once (the next poll is an hour away), to the millisecond: a lease cut to the whole second would end before
		// the database time it was taken + 10 s. Stored as Microsoft.Data.Sqlite writes a DateTime: no trailing fractional
		// zeros.
		DateTime leaseUntil = (await InfoAsync("leased"))!.LeaseUntil!.Value;
		Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}(\.\d{0,2}[1-9])?$", StoredLeaseUntil("leased"));
		Assert.True(leaseUntil >= before.AddSeconds(10), $"The lease runs until {leaseUntil:O}, before {before.AddSeconds(10):O}.");
	}

	[Fact] // a fault whose save misses the row (the checkpoint was moved meanwhile) leaves it active: no fault is logged
	public async Task Fault_ThatMissesTheRow_IsLoggedAsALostLease()
	{
		var logger = new ListLogger<EventStore<DataEventDomain, DataEventSnapshot>>();
		await using ServiceProvider logged = Logged(logger);
		await AppendAsync(Guid.CreateVersion7(), 1m);
		await using IAsyncDisposable subscription = Subscribe(logged, "moved", async (envelope, _) =>
		{
			// An administrator moves the checkpoint while the event fails.
			await ResetAsync("moved", envelope.Position);
			throw new InvalidOperationException("poison");
		}, onError: SubscriptionErrorPolicy.Retry(1));

		await WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message.Contains("lost its lease", StringComparison.Ordinal)));

		Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("is faulted", StringComparison.Ordinal));
		Assert.Equal(EventSubscriptionStatus.Active, (await InfoAsync("moved"))!.Status);
	}

	[Fact]
	public async Task LostLease_AtTheEndOfABatch_IsLogged()
	{
		var logger = new ListLogger<EventStore<DataEventDomain, DataEventSnapshot>>();
		await using ServiceProvider logged = Logged(logger);
		await AppendAsync(Guid.CreateVersion7(), 1m);
		await using IAsyncDisposable subscription = Subscribe(logged, "handed", (_, _) =>
		{
			TakeLease("handed", "other");
			return ValueTask.CompletedTask;
		});

		await WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message.Contains("lost its lease", StringComparison.Ordinal)));
	}

	[Fact] // Task.Delay takes at most about 49.7 days; DATEADD takes an int of seconds
	public void PollingInterval_OrLeaseDuration_BeyondItsBound_IsRefused()
	{
		using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		Assert.Throws<ArgumentOutOfRangeException>(() => store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = "slow",
			PollingInterval = TimeSpan.FromDays(50),
			OnEvent = (_, _) => ValueTask.CompletedTask,
		}));
		Assert.Throws<ArgumentOutOfRangeException>(() => store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = "long",
			Options = new SubscriptionOptions { LeaseDuration = TimeSpan.FromSeconds(int.MaxValue + 1d) },
			OnEvent = (_, _) => ValueTask.CompletedTask,
		}));
	}

	[Fact]
	public async Task Dispose_FromTheCallback_Returns_AndReleasesTheLease()
	{
		await AppendAsync(Guid.CreateVersion7(), 1m);
		var subscribed = new TaskCompletionSource<IAsyncDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
		var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		IAsyncDisposable subscription = Subscribe(_provider, "self", async (_, _) =>
		{
			await (await subscribed.Task).DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
			disposed.TrySetResult();
		});
		subscribed.SetResult(subscription);

		await disposed.Task.WaitAsync(TimeSpan.FromSeconds(10));
		await WaitUntilAsync(async () => (await InfoAsync("self"))?.Owner is null);
		await subscription.DisposeAsync();
	}

	[Fact] // the callback ignores its token: the batch stops after it, unsaved, and the next holder delivers it again
	public async Task Dispose_FromTheCallback_OnTheFirstEventOfABatch_DeliversNoFurtherEvent()
	{
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m, 3m, 4m, 5m);
		var subscribed = new TaskCompletionSource<IAsyncDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
		var received = new ConcurrentQueue<EventEnvelope>();
		IAsyncDisposable subscription = Subscribe(_provider, "stopped", async (envelope, _) =>
		{
			received.Enqueue(envelope);
			await (await subscribed.Task).DisposeAsync();
		});
		subscribed.SetResult(subscription);

		await WaitUntilAsync(async () => !received.IsEmpty && await InfoAsync("stopped") is { Owner: null });
		await Task.Delay(200);
		await subscription.DisposeAsync();

		Assert.Single(received);
		var again = new ConcurrentQueue<EventEnvelope>();
		await using (Subscribe(_provider, "stopped", (envelope, _) => { again.Enqueue(envelope); return ValueTask.CompletedTask; }))
		{
			await WaitUntilAsync(() => again.Count == 5);
		}

		Assert.Equal(received.Single().Position, again.First().Position);
	}

	[Fact] // the callback ignores its token: disposal waits for it, not for the rest of the batch
	public async Task Dispose_DuringABatch_ReturnsAfterTheCurrentDelivery()
	{
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m, 3m, 4m, 5m);
		var delivering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var received = new ConcurrentQueue<EventEnvelope>();
		IAsyncDisposable subscription = Subscribe(_provider, "outside", async (envelope, _) =>
		{
			received.Enqueue(envelope);
			delivering.TrySetResult();
			await release.Task;
		});

		await delivering.Task.WaitAsync(TimeSpan.FromSeconds(10));
		Task disposing = subscription.DisposeAsync().AsTask();
		await Task.Delay(100);
		Assert.False(disposing.IsCompleted);
		release.SetResult();
		await disposing.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Single(received);
		Assert.Null((await InfoAsync("outside"))!.Owner);
	}

	[Fact]
	public async Task EndedByItsToken_ReleasesTheLease()
	{
		using var end = new CancellationTokenSource();
		await using IAsyncDisposable subscription = Subscribe(_provider, "ended", (_, _) => ValueTask.CompletedTask, cancellationToken: end.Token);
		await WaitUntilAsync(async () => (await InfoAsync("ended"))?.Owner is not null);

		await end.CancelAsync();

		await WaitUntilAsync(async () => (await InfoAsync("ended"))?.Owner is null);
	}

	// The batch started at the very position of the reset: comparing the checkpoint alone would let it save past it.
	[Fact]
	public async Task ResetToTheCheckpointABatchStartedFrom_ReplaysTheBatch()
	{
		await AppendAsync(Guid.CreateVersion7(), 1m, 2m);
		var received = new ConcurrentQueue<EventEnvelope>();
		int reset = 0;
		await using IAsyncDisposable subscription = Subscribe(_provider, "replay", async (envelope, _) =>
		{
			received.Enqueue(envelope);
			if (Interlocked.Exchange(ref reset, 1) == 0)
			{
				await ResetAsync("replay", EventPosition.Start);
			}
		});

		await WaitUntilAsync(() => received.Count == 4);

		EventPosition[] positions = [.. received.Select(envelope => envelope.Position)];
		Assert.Equal(positions[..2], positions[2..]);
	}

	private ServiceProvider Logged(ListLogger<EventStore<DataEventDomain, DataEventSnapshot>> logger) =>
		_database.CreateProvider(configure: services => services.AddSingleton<ILogger<EventStore<DataEventDomain, DataEventSnapshot>>>(logger));

	private async Task ResetAsync(string name, EventPosition position)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		Assert.True(await scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>().ResetPositionAsync(name, position));
	}

	// The lease end as SQLite stores it.
	private string StoredLeaseUntil(string name)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand read = connection.CreateCommand();
		read.CommandText = "SELECT \"LeaseUntil\" FROM \"EventSubscriptions\" WHERE \"Name\" = $name";
		read.Parameters.AddWithValue("$name", name);
		return (string)read.ExecuteScalar()!;
	}

	// SQLite's clock, as DataFunctions.UtcNow() reads it.
	private DateTime DatabaseNow()
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand now = connection.CreateCommand();
		now.CommandText = "SELECT strftime('%Y-%m-%d %H:%M:%f', 'now')";
		return DateTime.SpecifyKind(
			DateTime.ParseExact((string)now.ExecuteScalar()!, "yyyy-MM-dd HH:mm:ss.fff", Globalization.CultureInfo.InvariantCulture),
			DateTimeKind.Utc);
	}

	// A subscription of `provider` with a 10-second lease, delivering through `onEvent`.
	private static IAsyncDisposable Subscribe(
		ServiceProvider provider,
		string name,
		Func<EventEnvelope, CancellationToken, ValueTask> onEvent,
		TimeSpan? pollingInterval = null,
		SubscriptionErrorPolicy? onError = null,
		CancellationToken cancellationToken = default)
	{
		using AsyncServiceScope scope = provider.CreateAsyncScope();
		return scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = name,
			PollingInterval = pollingInterval ?? Poll,
			Options = new SubscriptionOptions { LeaseDuration = TimeSpan.FromSeconds(10), OnError = onError ?? SubscriptionErrorPolicy.Retry(10) },
			OnEvent = onEvent,
		}, cancellationToken);
	}

	private IAsyncDisposable Subscribe(
		string name,
		Action<EventEnvelope> onEvent,
		SubscriptionStartFrom startFrom = SubscriptionStartFrom.Beginning,
		SubscriptionErrorPolicy? onError = null)
	{
		// The creating scope ends at once: the subscription polls in scopes of its own.
		using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = name,
			StartFrom = startFrom,
			PollingInterval = Poll,
			Options = new SubscriptionOptions { OnError = onError ?? SubscriptionErrorPolicy.Retry(10) },
			OnEvent = (envelope, _) => { onEvent(envelope); return ValueTask.CompletedTask; },
		});
	}

	private async Task<Guid> AppendAsync(Guid id, params decimal[] amounts)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [.. amounts.Select(amount => new SqliteDeposited { StreamId = id, Amount = amount })],
		});
		return id;
	}

	private async Task<EventSubscriptionInfo?> InfoAsync(string name)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return (await scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>().ListAsync()).SingleOrDefault(info => info.Name == name);
	}

	// What a second instance leaves: the row owned by another instance, its lease running for long.
	private void TakeLease(string name, string owner)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand update = connection.CreateCommand();
		update.CommandText = "UPDATE \"EventSubscriptions\" SET \"Owner\" = $owner, \"LeaseUntil\" = '9999-12-31 00:00:00' WHERE \"Name\" = $name";
		update.Parameters.AddWithValue("$owner", owner);
		update.Parameters.AddWithValue("$name", name);
		update.ExecuteNonQuery();
	}
}
