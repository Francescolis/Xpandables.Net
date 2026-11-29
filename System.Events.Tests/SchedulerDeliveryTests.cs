using System.Collections.Concurrent;
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

public sealed class SchedulerDeliveryTests
{
	[Fact]
	public async Task ClaimLease_IsDerivedFromTheBatchWhenNotSet()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		using Scheduler scheduler = Create(new Receiver(), outbox, o => { o.BatchSize = 100; o.MaxConcurrentProcessors = 2; o.EventProcessingTimeout = 30_000; });

		await scheduler.ScheduleAsync();

		// 50 rounds of 30 s to publish, and one more for the completion that ends the run.
		Assert.Equal(TimeSpan.FromSeconds(51 * 30), outbox.LastLease);
	}

	[Fact]
	public async Task FullBatch_ReportsMoreWaiting_ThePartialBatchDoesNot()
	{
		using Scheduler scheduler = Create(new Receiver(), new FakeOutbox(eventCount: 3), o => o.BatchSize = 2);

		Assert.True(await scheduler.ScheduleAsync());
		Assert.False(await scheduler.ScheduleAsync());
	}

	[Fact]
	public async Task ClaimLease_IsAtLeastFiveMinutes_AndAnExplicitValueWins()
	{
		var derived = new FakeOutbox(eventCount: 1);
		using (Scheduler scheduler = Create(new Receiver(), derived, o => { o.BatchSize = 10; o.MaxConcurrentProcessors = 10; }))
		{
			await scheduler.ScheduleAsync();
		}

		var explicitLease = new FakeOutbox(eventCount: 1);
		using (Scheduler scheduler = Create(new Receiver(), explicitLease, o => o.ClaimLease = TimeSpan.FromMinutes(2)))
		{
			await scheduler.ScheduleAsync();
		}

		Assert.Equal(TimeSpan.FromMinutes(5), derived.LastLease);
		Assert.Equal(TimeSpan.FromMinutes(2), explicitLease.LastLease);
	}

	[Fact]
	public void RaisingMaxConcurrentProcessors_AtRuntime_DoesNotThrow_AndLaterListenersRun()
	{
		var monitor = new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 2 });
		using Scheduler scheduler = Create(new Receiver(), new FakeOutbox(0), monitor);
		SchedulerOptions? seen = null;
		using IDisposable? listener = monitor.OnChange((options, _) => seen = options);

		monitor.Set(new SchedulerOptions { MaxConcurrentProcessors = 8 });

		Assert.Equal(8, seen?.MaxConcurrentProcessors);
	}

	[Fact]
	public async Task RunWhereEveryEventFailed_CountsForHealthAndOpensTheBreaker()
	{
		var outbox = new FakeOutbox(eventCount: 4);
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox, o => { o.BatchSize = 2; o.CircuitBreakerFailureThreshold = 1; });

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();

		Assert.Equal(1, scheduler.ConsecutiveFailures);
		Assert.Equal(1, outbox.ClaimCallCount);
	}

	[Fact]
	public async Task RunWhereMostClaimedEventsFailed_CountsEvenWhenTheBatchIsLarge()
	{
		var outbox = new FakeOutbox(eventCount: 10);
		int published = 0;
		using Scheduler scheduler = Create(new Receiver(fail: _ => Interlocked.Increment(ref published) > 4), outbox, o => o.BatchSize = 100);

		await scheduler.ScheduleAsync();

		Assert.Equal(1, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task EmptyPoll_WhileRetriesArePending_KeepsTheFailureCount()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox, o => o.BatchSize = 100);

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();

		Assert.Equal(1, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task EmptyPoll_AfterTheRetriesWereDue_ResetsTheFailureCount()
	{
		var clock = new FakeTimeProvider();
		var outbox = new FakeOutbox(eventCount: 2);
		using Scheduler scheduler = Create(
			new Receiver(fail: _ => true), outbox, new ChangeableOptionsMonitor(new SchedulerOptions { BatchSize = 100 }), clock: clock);

		await scheduler.ScheduleAsync();
		clock.Advance(TimeSpan.FromMinutes(5));   // the retries were due long ago: another instance delivered them
		await scheduler.ScheduleAsync();

		Assert.Equal(0, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task RunThatPublished_ResetsTheFailureCount()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		bool failing = true;
		using Scheduler scheduler = Create(new Receiver(fail: _ => failing), outbox, o => o.BatchSize = 1);

		await scheduler.ScheduleAsync();
		failing = false;
		await scheduler.ScheduleAsync();

		Assert.Equal(0, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task ConsumerIgnoringItsToken_TimesOut_AndTheEventFails()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		using Scheduler scheduler = Create(new Receiver(ignoreTokenFor: TimeSpan.FromSeconds(10)), outbox, o => o.EventProcessingTimeout = 100);

		Task run = scheduler.ScheduleAsync();

		Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5))));
		await run;
		Assert.Contains("timeout", Assert.Single(outbox.Failures).Error, StringComparison.OrdinalIgnoreCase);
	}

	[Fact] // G3: the stored error is the exception's type and message, then its details
	public async Task FailedEvent_StoresTheExceptionTypeAndMessage_ThenItsDetails()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox, o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		string error = Assert.Single(outbox.Failures).Error;
		Assert.StartsWith("System.InvalidOperationException: publish failed", error, StringComparison.Ordinal);
		Assert.Contains(" at ", error, StringComparison.Ordinal);
	}

	[Fact] // G3: the details are cut at 4 000 characters
	public async Task FailedEvent_ALongFailure_IsCutAfterItsMessage()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		string message = new('x', 10_000);
		using Scheduler scheduler = Create(new Receiver(onReceiveAsync: _ => throw new InvalidOperationException(message)), outbox, o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		string error = Assert.Single(outbox.Failures).Error;
		string head = $"System.InvalidOperationException: {message}{Environment.NewLine}";
		Assert.StartsWith(head, error, StringComparison.Ordinal);
		Assert.Equal(head.Length + 4_000, error.Length);
	}

	[Fact]
	public async Task FailedEvent_CarriesTheClaimId_AndCompletionToo()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		int calls = 0;
		using Scheduler scheduler = Create(new Receiver(fail: _ => Interlocked.Increment(ref calls) == 1), outbox, o => o.MaxConcurrentProcessors = 1);

		await scheduler.ScheduleAsync();

		Assert.Equal(outbox.LastClaimId, Assert.Single(outbox.Failures).ClaimId);
		Assert.Equal(outbox.LastClaimId, Assert.Single(outbox.Completions).ClaimId);
	}

	[Fact]
	public async Task EventAtTheRetryLimit_IsParked_WithAWarning()
	{
		var outbox = new FakeOutbox(eventCount: 1, attempts: 3);
		var logger = new ListLogger<Scheduler>();
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox, o => o.MaxSchedulerRetries = 3, logger);

		await scheduler.ScheduleAsync();

		Assert.Equal(1, scheduler.ParkedEvents);
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("parked", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task Shutdown_ReleasesTheEventsNotDelivered_WithoutCountingAnAttempt()
	{
		using var database = new SqliteEventsDatabase();
		using var shutdown = new CancellationTokenSource();
		var receiver = new Receiver(onReceive: _ => shutdown.Cancel());
		await using ServiceProvider provider = database.CreateProvider(configure: services => services.AddSingleton<IIntegrationEventReceiver>(receiver));
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(
				[.. Enumerable.Range(0, 3).Select(i => (IIntegrationEvent)new SqliteShipped { Reference = $"S-{i}" })]);
		}

		using var scheduler = new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 1 }),
			new ListLogger<Scheduler>());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.ScheduleAsync(shutdown.Token));

		await using AsyncServiceScope check = provider.CreateAsyncScope();
		OutboxClaim again = await check.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(1));
		Assert.Equal(3, again.Events.Count);
		Assert.All(again.Events, @event => Assert.Equal(1, again.AttemptCounts[@event.EventId]));
	}

	[Fact]
	public async Task PoisonEventRetries_DoNotFailTheRun_NorOpenTheBreaker()
	{
		var outbox = new FakeOutbox(eventCount: 2, attempts: 2);
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox, o => { o.BatchSize = 1; o.CircuitBreakerFailureThreshold = 1; });

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();

		Assert.Equal(0, scheduler.ConsecutiveFailures);
		Assert.Equal(2, outbox.ClaimCallCount);
	}

	[Fact]
	public async Task MixedRun_FirstAttemptsDecide_AndParkedCountsOnce()
	{
		// Two first attempts (one fails) and a retry at the limit that fails: not a failed run, one parked event.
		var outbox = new FakeOutbox([1, 1, 3]);
		int calls = 0;
		using Scheduler scheduler = Create(new Receiver(fail: _ => Interlocked.Increment(ref calls) != 2), outbox,
			o => { o.MaxSchedulerRetries = 3; o.MaxConcurrentProcessors = 1; });

		await scheduler.ScheduleAsync();

		Assert.Equal(0, scheduler.ConsecutiveFailures);
		Assert.Equal(1, scheduler.ParkedEvents);
	}

	[Fact]
	public async Task RunPublications_AreCompletedInOneCall()
	{
		var outbox = new FakeOutbox(eventCount: 3);
		using Scheduler scheduler = Create(new Receiver(), outbox, o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		Assert.Equal(1, outbox.CompleteCallCount);
		Assert.Equal(3, outbox.Completions.Count);
		Assert.All(outbox.Completions, completion => Assert.Equal(outbox.LastClaimId, completion.ClaimId));
	}

	[Fact]
	public async Task FailedEvent_IsRecorded_AndNotCompleted()
	{
		var outbox = new FakeOutbox(eventCount: 3);
		int calls = 0;
		using Scheduler scheduler = Create(new Receiver(fail: _ => Interlocked.Increment(ref calls) == 2), outbox, o => o.MaxConcurrentProcessors = 1);

		await scheduler.ScheduleAsync();

		FailedOutboxEvent failed = Assert.Single(outbox.Failures);
		Assert.Equal(2, outbox.Completions.Count);
		Assert.DoesNotContain(outbox.Completions, completion => completion.EventId == failed.EventId);
		Assert.Equal(1, outbox.CompleteCallCount);
	}

	[Fact]
	public async Task CancelledRun_CompletesWhatItPublished()
	{
		var outbox = new FakeOutbox(eventCount: 3);
		using var shutdown = new CancellationTokenSource();
		using Scheduler scheduler = Create(new CancellingOnSecond(shutdown), outbox, o => o.MaxConcurrentProcessors = 1);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.ScheduleAsync(shutdown.Token));

		CompletedOutboxEvent completed = Assert.Single(outbox.Completions);
		Assert.Equal(outbox.Claimed[0].EventId, completed.EventId);
		Assert.Empty(outbox.Failures);
		Assert.Equal([outbox.Claimed[1].EventId, outbox.Claimed[2].EventId], outbox.Released);
	}

	[Fact] // G7: a deferral is recorded as one, not as a failure, and does not count for health
	public async Task DeferredEvent_IsDeferred_NotFailed()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		DateTime retryAfter = new(2026, 11, 10, 13, 0, 0, DateTimeKind.Utc);
		using Scheduler scheduler = Create(
			new Receiver(onReceiveAsync: envelope => throw new InboxEventDeferredException(envelope.EventId, "billing", EventStatus.PROCESSING, retryAfter)),
			outbox,
			o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		DeferredOutboxEvent deferred = Assert.Single(outbox.Deferrals);
		Assert.Equal(retryAfter, deferred.RetryAfter);
		Assert.Equal(outbox.LastClaimId, deferred.ClaimId);
		Assert.Empty(outbox.Failures);
		Assert.Equal(0, scheduler.ConsecutiveFailures);
	}

	[Fact] // G7: a half-open probe whose events were all deferred settles nothing: the next run probes again
	public async Task HalfOpenProbe_OfDeferralsOnly_LeavesTheBreakerHalfOpen()
	{
		var clock = new FakeTimeProvider();
		var outbox = new FakeOutbox(eventCount: 3);
		int calls = 0;
		using Scheduler scheduler = Create(
			new Receiver(onReceiveAsync: envelope =>
			{
				if (Interlocked.Increment(ref calls) == 1)
				{
					throw new InvalidOperationException("publish failed");
				}

				throw new InboxEventDeferredException(envelope.EventId, "billing", EventStatus.PROCESSING, null);
			}),
			outbox,
			new ChangeableOptionsMonitor(new SchedulerOptions { BatchSize = 1, CircuitBreakerFailureThreshold = 1, CircuitBreakerTimeoutMs = 5000 }),
			clock: clock);

		await scheduler.ScheduleAsync();   // a first attempt fails: the breaker opens
		clock.Advance(TimeSpan.FromSeconds(6));
		await scheduler.ScheduleAsync();   // half-open probe: its event is deferred
		await scheduler.ScheduleAsync();   // still half-open: it claims

		Assert.Equal(3, outbox.ClaimCallCount);
	}

	[Fact] // G7: with jitter a retry is due up to 20 % later: an empty poll before then is no recovery
	public async Task EmptyPoll_WithinTheJitteredRetryDelay_KeepsTheFailureCount()
	{
		var clock = new FakeTimeProvider();
		var outbox = new FakeOutbox(eventCount: 2);
		using Scheduler scheduler = Create(
			new Receiver(fail: _ => true),
			outbox,
			new ChangeableOptionsMonitor(new SchedulerOptions { BatchSize = 100, SchedulerFrequency = 1000, EventRetryBaseDelay = TimeSpan.FromMinutes(10) }),
			clock: clock);

		await scheduler.ScheduleAsync();
		clock.Advance(TimeSpan.FromMinutes(11));   // past the 10-minute delay and a tick, within its +20 %
		await scheduler.ScheduleAsync();

		Assert.Equal(1, scheduler.ConsecutiveFailures);
	}

	[Fact] // G7: once stopping begins, a key's next event does not start: it is released, the one in flight completed
	public async Task Stopping_WhileAKeysEventRuns_StartsNotItsNext_AndReleasesIt()
	{
		IntegrationEventEnvelope a1 = TestEnvelopes.Of(new SchedulerTestEvent(), "A");
		IntegrationEventEnvelope a2 = TestEnvelopes.Of(new SchedulerTestEvent(), "A");
		var outbox = new FakeOutbox([a1, a2]);
		using var stopping = new CancellationTokenSource();
		var receiver = new Receiver(onReceiveAsync: async _ => { await stopping.CancelAsync(); await Task.Delay(50); });
		using Scheduler scheduler = Create(receiver, outbox, o => o.MaxConcurrentProcessors = 2);

		await scheduler.ScheduleAsync(CancellationToken.None, stopping.Token);   // a drained run ends normally

		Assert.Equal(1, receiver.Received);
		Assert.Equal(a1.EventId, Assert.Single(outbox.Completions).EventId);
		Assert.Equal([a2.EventId], outbox.Released);
		Assert.Empty(outbox.Failures);
	}

	[Fact] // G7: once stopping begins, no new unit starts: the events not started are released, the one in flight completed
	public async Task Stopping_StartsNoNewEvent_AndReleasesTheEventsNotStarted()
	{
		var outbox = new FakeOutbox(eventCount: 3);
		using var stopping = new CancellationTokenSource();
		var receiver = new Receiver(onReceiveAsync: async _ => { await stopping.CancelAsync(); await Task.Delay(50); });
		using Scheduler scheduler = Create(receiver, outbox, o => o.MaxConcurrentProcessors = 1);

		await scheduler.ScheduleAsync(CancellationToken.None, stopping.Token);

		Assert.Equal(1, receiver.Received);
		Assert.Equal(outbox.Claimed[0].EventId, Assert.Single(outbox.Completions).EventId);
		Assert.Equal([outbox.Claimed[1].EventId, outbox.Claimed[2].EventId], outbox.Released);
		Assert.Empty(outbox.Failures);
	}

	[Fact] // G7: stopping the host lets the event in flight end within the drain timeout: completed, the rest released
	public async Task HostStop_TheEventInFlight_EndsAndIsCompleted()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var receiver = new Receiver(onReceiveAsync: async _ => { inFlight.TrySetResult(); await Task.Delay(300); });
		var monitor = new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 1, SchedulerFrequency = 300_000 });
		using Scheduler scheduler = Create(receiver, outbox, monitor);
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, monitor, NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await inFlight.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(1, receiver.Received);
		Assert.Equal(outbox.Claimed[0].EventId, Assert.Single(outbox.Completions).EventId);
		Assert.Equal([outbox.Claimed[1].EventId], outbox.Released);
		Assert.Empty(outbox.Failures);
	}

	[Fact]
	public async Task FailedCompletion_IsLogged_AndTheRunStands()
	{
		var outbox = new FakeOutbox(eventCount: 2) { FailCompletion = true };
		var logger = new ListLogger<Scheduler>();
		using Scheduler scheduler = Create(new Receiver(), outbox, o => o.BatchSize = 10, logger);

		await scheduler.ScheduleAsync();

		Assert.Empty(outbox.Failures);
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("complete", StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>Delivers the first event, then cancels the run while delivering the second.</summary>
	[Fact] // a shutdown between a key's events releases the key's next event: no attempt counted, delivered by the next run
	public async Task Shutdown_BetweenAKeysEvents_ReleasesItsNextEvent()
	{
		using var database = new SqliteEventsDatabase();
		using var shutdown = new CancellationTokenSource();
		var receiver = new CancellingOnFirst(shutdown);
		await using ServiceProvider provider = database.CreateProvider(configure: services => services.AddSingleton<IIntegrationEventReceiver>(receiver));
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(
				[new SqliteShipped { Reference = "A-1", PartitionKey = "A" }, new SqliteShipped { Reference = "A-2", PartitionKey = "A" }]);
		}

		using var scheduler = new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 2 }),
			new ListLogger<Scheduler>());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.ScheduleAsync(shutdown.Token));

		// A-2 is pending again with its attempt not counted (this claim's is its first)...
		await using (AsyncServiceScope check = provider.CreateAsyncScope())
		{
			IOutboxStore store = check.ServiceProvider.GetRequiredService<IOutboxStore>();
			OutboxClaim again = await store.ClaimAsync(10, TimeSpan.FromMinutes(1));
			IntegrationEventEnvelope released = Assert.Single(again.Events);
			Assert.Equal(1, again.AttemptCounts[released.EventId]);
			await store.ReleaseAsync(again.ClaimId, [released.EventId]);
		}

		// ...and the next run delivers it.
		await scheduler.ScheduleAsync();

		Assert.Equal(2, receiver.Calls);   // A-1 in the first run, A-2 in the second
		await using AsyncServiceScope final = provider.CreateAsyncScope();
		Assert.Empty((await final.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(1))).Events);
	}

	// Cancels the run as its first event is delivered; a later event honours the (cancelled) token.
	private sealed class CancellingOnFirst(CancellationTokenSource shutdown) : IIntegrationEventReceiver
	{
		private int _calls;

		public int Calls => Volatile.Read(ref _calls);

		public Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			if (Interlocked.Increment(ref _calls) == 1)
			{
				shutdown.Cancel();
				return Task.CompletedTask;
			}

			return Task.Delay(cancellationToken.IsCancellationRequested ? Timeout.Infinite : 0, cancellationToken);
		}
	}

	private sealed class CancellingOnSecond(CancellationTokenSource shutdown) : IIntegrationEventReceiver
	{
		private int _calls;

		public async Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			if (Interlocked.Increment(ref _calls) == 2)
			{
				await shutdown.CancelAsync();
				await Task.Delay(Timeout.Infinite, cancellationToken);
			}
		}
	}

	[Fact]
	public async Task RunFailures_AreRecordedInOneCall()
	{
		var outbox = new FakeOutbox(eventCount: 3);
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox, o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		Assert.Equal(1, outbox.FailCallCount);
		Assert.Equal(3, outbox.Failures.Count);
	}

	[Fact] // G.4 m2: an event no type is registered under fails at the real receiver, and at the retry limit is parked
	public async Task UnreadableEvent_ThroughTheRealReceiver_IsParkedNamingIt_AndNeverProcessed()
	{
		using var database = new SqliteEventsDatabase();
		// The store reads the parking limit from the container, the scheduler from its monitor: the same 1 on both sides.
		await using ServiceProvider provider = database.CreateProvider(configure: services => services
			.AddXIntegrationEventReceiver()
			.Configure<SchedulerOptions>(options => options.MaxSchedulerRetries = 1));
		var shipped = new SqliteShipped { Reference = "unreadable" };
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([shipped]);
		}

		await using (Microsoft.Data.Sqlite.SqliteConnection connection = database.OpenEventDatabase())
		await using (Microsoft.Data.Sqlite.SqliteCommand rename = connection.CreateCommand())
		{
			rename.CommandText = """UPDATE "EventOutbox" SET "EventName" = 'NoSuchEvent'""";
			Assert.Equal(1, await rename.ExecuteNonQueryAsync());
		}

		using var scheduler = new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxSchedulerRetries = 1 }),
			new ListLogger<Scheduler>());
		await scheduler.ScheduleAsync();

		await using AsyncServiceScope check = provider.CreateAsyncScope();
		ParkedOutboxEvent parked = Assert.Single(await check.ServiceProvider.GetRequiredService<IOutboxStore>().ListParkedAsync(0, 10));
		Assert.Equal(shipped.EventId, parked.EventId);
		Assert.Contains("NoSuchEvent", parked.ErrorMessage, StringComparison.Ordinal);
		Assert.Equal(1, scheduler.ParkedEvents);
		await using Microsoft.Data.Sqlite.SqliteConnection read = database.OpenEventDatabase();
		await using Microsoft.Data.Sqlite.SqliteCommand status = read.CreateCommand();
		status.CommandText = """SELECT "Status" FROM "EventOutbox" """;
		Assert.NotEqual(nameof(EventStatus.PROCESSED), (string?)await status.ExecuteScalarAsync());
	}

	[Fact]
	public async Task LostLease_IsNotCountedAsParked()
	{
		var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero));
		using var database = new SqliteEventsDatabase();
		var logger = new ListLogger<Scheduler>();
		ServiceProvider? provider = null;
		var receiver = new Receiver(onReceiveAsync: async _ =>
		{
			await database.ShiftOutboxAsync(TimeSpan.FromMinutes(10));   // this worker's lease expires...
			await using AsyncServiceScope rival = provider!.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(5));   // ...and another worker takes the event
			throw new InvalidOperationException("broker down");
		});
		provider = database.CreateProvider(configure: services => services.AddSingleton<TimeProvider>(clock).AddSingleton<IIntegrationEventReceiver>(receiver));
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([new SqliteShipped { Reference = "lost" }]);
		}

		using var scheduler = new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			// The lease is set: by default it grows as MaxConcurrentProcessors (the processor count) shrinks, and past the
			// ten minutes the receiver shifts on a machine with few processors, so the lease would not have expired.
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxSchedulerRetries = 1, ClaimLease = TimeSpan.FromMinutes(5) }),
			logger,
			clock);
		await scheduler.ScheduleAsync();
		await provider.DisposeAsync();

		Assert.Equal(0, scheduler.ParkedEvents);
		Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("parked", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task FailedFirstAttempt_WithRetriesPublished_DoesNotCountForTheBreaker()
	{
		// One new event fails while two retries publish: the broker is up.
		var outbox = new FakeOutbox([1, 2, 2]);
		int calls = 0;
		using Scheduler scheduler = Create(new Receiver(fail: _ => Interlocked.Increment(ref calls) == 1), outbox,
			o => { o.MaxConcurrentProcessors = 1; o.CircuitBreakerFailureThreshold = 1; o.BatchSize = 3; });

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();   // the breaker stayed closed: claims again

		Assert.Equal(2, outbox.ClaimCallCount);
	}

	[Fact]
	public async Task ExceptionOutsideAnEvent_StillRecordsItsFailures_AndReleasesTheRest()
	{
		// No IIntegrationEventReceiver registered: resolving it throws before the event's own try.
		var outbox = new FakeOutbox(eventCount: 2);
		ServiceCollection services = new();
		services.AddSingleton<IOutboxStore>(outbox);
		ServiceProvider provider = services.BuildServiceProvider();
		using var scheduler = new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 1 }),
			NullLogger<Scheduler>.Instance);

		await Assert.ThrowsAnyAsync<InvalidOperationException>(() => scheduler.ScheduleAsync());

		Assert.Single(outbox.Failures);
		Assert.Single(outbox.Released);

		// The failed event waits for its retry: the next, empty, poll is no recovery.
		await scheduler.ScheduleAsync();
		Assert.Equal(1, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task HalfOpenProbe_ThatPublished_ClosesTheBreaker_EvenIfItsFirstAttemptsFailed()
	{
		var clock = new FakeTimeProvider();
		var logger = new ListLogger<Scheduler>();
		var outbox = new FakeOutbox([1, 1, 2]);
		int calls = 0;
		var monitor = new ChangeableOptionsMonitor(new SchedulerOptions
		{
			BatchSize = 1,
			MaxConcurrentProcessors = 1,
			CircuitBreakerFailureThreshold = 1,
			CircuitBreakerTimeoutMs = 5000,
		});
		using Scheduler scheduler = Create(new Receiver(fail: _ => Interlocked.Increment(ref calls) <= 2), outbox, monitor, logger, clock);

		await scheduler.ScheduleAsync();   // the first attempt fails: the breaker opens
		monitor.Set(new SchedulerOptions { BatchSize = 2, MaxConcurrentProcessors = 1, CircuitBreakerFailureThreshold = 1, CircuitBreakerTimeoutMs = 5000 });
		clock.Advance(TimeSpan.FromSeconds(6));
		await scheduler.ScheduleAsync();   // probe: a new event fails, a retry publishes

		Assert.Contains(logger.Entries, entry => entry.Message.Contains("Circuit breaker closed", StringComparison.Ordinal));
	}

	[Fact]
	public async Task HalfOpenProbe_OfRetriesThatAllFail_ReopensTheBreaker()
	{
		var clock = new FakeTimeProvider();
		var outbox = new FakeOutbox([1, 2, 2]);
		using Scheduler scheduler = Create(new Receiver(fail: _ => true), outbox,
			new ChangeableOptionsMonitor(new SchedulerOptions { BatchSize = 1, CircuitBreakerFailureThreshold = 1, CircuitBreakerTimeoutMs = 5000 }),
			clock: clock);

		await scheduler.ScheduleAsync();   // first attempt fails: the breaker opens
		clock.Advance(TimeSpan.FromSeconds(6));
		await scheduler.ScheduleAsync();   // half-open probe: a retry that fails
		await scheduler.ScheduleAsync();   // reopened: returns before claiming

		Assert.Equal(2, outbox.ClaimCallCount);
	}

	[Fact] // G5: with a bus registered, the relay publishes to the bus and to nothing else
	public async Task Delivery_GoesToTheBus_WhenOneIsRegistered()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		var bus = new RecordingBus();
		var receiver = new Receiver();
		ServiceCollection services = new();
		services.AddSingleton<IOutboxStore>(outbox);
		services.AddSingleton<IEventBus>(bus);
		services.AddSingleton<IIntegrationEventReceiver>(receiver);
		using var scheduler = new Scheduler(
			services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions()),
			NullLogger<Scheduler>.Instance);

		await scheduler.ScheduleAsync();

		Assert.Equal(outbox.Claimed.Select(e => e.EventId).Order(), bus.Published.Select(e => e.EventId).Order());
		Assert.Equal(0, receiver.Received);
		Assert.Equal(2, outbox.Completions.Count);
	}

	[Fact] // G5: without a bus, the in-process receiver gets every event
	public async Task Delivery_GoesToTheReceiver_WithoutABus()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		var receiver = new Receiver();
		using Scheduler scheduler = Create(receiver, outbox, o => o.BatchSize = 10);

		await scheduler.ScheduleAsync();

		Assert.Equal(2, receiver.Received);
		Assert.Equal(2, outbox.Completions.Count);
	}

	[Fact] // G1: a key's events run one after another in claim order; other keys run beside them
	public async Task KeyedEvents_RunOneAfterAnother_InClaimOrder()
	{
		IntegrationEventEnvelope[] a = [.. Enumerable.Range(0, 4).Select(_ => TestEnvelopes.Of(new SchedulerTestEvent(), "A"))];
		IntegrationEventEnvelope b = TestEnvelopes.Of(new SchedulerTestEvent(), "B");
		var outbox = new FakeOutbox([a[0], b, a[1], a[2], a[3]]);
		var order = new ConcurrentQueue<Guid>();
		int inFlight = 0;
		int overlaps = 0;
		var receiver = new Receiver(onReceiveAsync: async envelope =>
		{
			if (envelope.PartitionKey != "A")
			{
				return;
			}

			if (Interlocked.Increment(ref inFlight) > 1)
			{
				Interlocked.Increment(ref overlaps);
			}

			await Task.Delay(20);
			order.Enqueue(envelope.EventId);
			Interlocked.Decrement(ref inFlight);
		});
		using Scheduler scheduler = Create(receiver, outbox, o => { o.MaxConcurrentProcessors = 4; o.BatchSize = 10; });

		await scheduler.ScheduleAsync();

		Assert.Equal(0, overlaps);
		Assert.Equal(a.Select(e => e.EventId), order);
		Assert.Equal(5, outbox.Completions.Count);
	}

	[Fact] // G1: a failure holds back its key only: the key's later events are released, the other keys delivered
	public async Task AFailedEvent_HoldsItsKeyBack_OnlyItsKey()
	{
		IntegrationEventEnvelope a1 = TestEnvelopes.Of(new SchedulerTestEvent(), "A");
		IntegrationEventEnvelope a2 = TestEnvelopes.Of(new SchedulerTestEvent(), "A");
		IntegrationEventEnvelope b1 = TestEnvelopes.Of(new SchedulerTestEvent(), "B");
		var outbox = new FakeOutbox([a1, a2, b1]);
		using Scheduler scheduler = Create(new Receiver(fail: envelope => envelope.EventId == a1.EventId), outbox, o => o.MaxConcurrentProcessors = 2);

		await scheduler.ScheduleAsync();

		Assert.Equal(a1.EventId, Assert.Single(outbox.Failures).EventId);
		Assert.Equal([a2.EventId], outbox.Released);
		Assert.Equal(b1.EventId, Assert.Single(outbox.Completions).EventId);
	}

	[Fact] // review minor: keys equal on SQL Server's default collation are one key here too (case, trailing spaces)
	public async Task KeysDifferingOnlyInCaseOrTrailingSpaces_AreOneKey()
	{
		IntegrationEventEnvelope first = TestEnvelopes.Of(new SchedulerTestEvent(), "Order-1");
		IntegrationEventEnvelope second = TestEnvelopes.Of(new SchedulerTestEvent(), "order-1 ");
		var outbox = new FakeOutbox([first, second]);
		using Scheduler scheduler = Create(new Receiver(fail: envelope => envelope.EventId == first.EventId), outbox, o => o.MaxConcurrentProcessors = 2);

		await scheduler.ScheduleAsync();

		Assert.Equal(first.EventId, Assert.Single(outbox.Failures).EventId);
		Assert.Equal([second.EventId], outbox.Released);   // held back behind the failed event of its key
	}

	[Fact] // review minor: a bus that throws fails the event; the receiver is never used in its place
	public async Task ABusThatThrows_FailsTheEvent_WithoutFallingBackToTheReceiver()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		var receiver = new Receiver();
		ServiceCollection services = new();
		services.AddSingleton<IOutboxStore>(outbox);
		services.AddSingleton<IEventBus>(new ThrowingBus());
		services.AddSingleton<IIntegrationEventReceiver>(receiver);
		using var scheduler = new Scheduler(
			services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions()),
			NullLogger<Scheduler>.Instance);

		await scheduler.ScheduleAsync();

		Assert.StartsWith("System.InvalidOperationException: broker down", Assert.Single(outbox.Failures).Error, StringComparison.Ordinal);
		Assert.Equal(0, receiver.Received);
	}

	[Fact] // review minor: a run whose stop already began claims nothing
	public async Task ARunStartedWhileStopping_ClaimsNothing()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		var receiver = new Receiver();
		using Scheduler scheduler = Create(receiver, outbox, o => o.BatchSize = 10);
		using var stopping = new CancellationTokenSource();
		await stopping.CancelAsync();

		Assert.False(await scheduler.ScheduleAsync(CancellationToken.None, stopping.Token));

		Assert.Empty(outbox.Claimed);
		Assert.Equal(0, receiver.Received);
	}

	private sealed class ThrowingBus : IEventBus
	{
		public Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default) =>
			throw new InvalidOperationException("broker down");
	}

	[Fact] // G2: a claim cut short by another worker's claim runs again at once
	public async Task ContendedClaim_RunsAgainAtOnce()
	{
		var outbox = new FakeOutbox(eventCount: 1) { Contended = true };
		using Scheduler scheduler = Create(new Receiver(), outbox, o => o.BatchSize = 10);

		Assert.True(await scheduler.ScheduleAsync());
		Assert.True(await scheduler.ScheduleAsync());   // nothing left to claim, still contended
	}

	[Fact] // G2: an empty claim that stays contended runs again three times at most, then waits for the next tick
	public async Task ContendedEmptyClaims_RunAgainThreeTimes_ThenWaitForTheTick()
	{
		var outbox = new FakeOutbox(eventCount: 0) { Contended = true };
		using Scheduler scheduler = Create(new Receiver(), outbox, o => o.BatchSize = 10);

		Assert.True(await scheduler.ScheduleAsync());
		Assert.True(await scheduler.ScheduleAsync());
		Assert.True(await scheduler.ScheduleAsync());
		Assert.False(await scheduler.ScheduleAsync());   // the claim holding the rows is not spun on
		Assert.True(await scheduler.ScheduleAsync());    // the next tick claims again at once
		Assert.Equal(5, outbox.ClaimCallCount);
	}

	[Fact] // a key's later events do not start once they could outlast the claim's lease: they are released
	public async Task KeyedEvents_PastTheLeaseMargin_AreReleased()
	{
		var clock = new FakeTimeProvider();
		IntegrationEventEnvelope a1 = TestEnvelopes.Of(new SchedulerTestEvent(), "A");
		IntegrationEventEnvelope a2 = TestEnvelopes.Of(new SchedulerTestEvent(), "A");
		var outbox = new FakeOutbox([a1, a2]);
		var receiver = new Receiver(onReceiveAsync: _ =>
		{
			clock.Advance(TimeSpan.FromSeconds(2));
			return Task.CompletedTask;
		});
		using Scheduler scheduler = Create(receiver, outbox,
			new ChangeableOptionsMonitor(new SchedulerOptions { ClaimLease = TimeSpan.FromSeconds(3), EventProcessingTimeout = 1000 }),
			clock: clock);

		await scheduler.ScheduleAsync();

		Assert.Equal(a1.EventId, Assert.Single(outbox.Completions).EventId);
		Assert.Equal([a2.EventId], outbox.Released);
	}

	[Fact] // the start margin is a span: the longest lease does not overflow it
	public async Task KeyedEvents_UnderTheLongestLease_AreAllDelivered()
	{
		var outbox = new FakeOutbox([TestEnvelopes.Of(new SchedulerTestEvent(), "A"), TestEnvelopes.Of(new SchedulerTestEvent(), "A")]);
		using Scheduler scheduler = Create(new Receiver(), outbox, o => o.ClaimLease = TimeSpan.MaxValue);

		await scheduler.ScheduleAsync();

		Assert.Equal(2, outbox.Completions.Count);
		Assert.Empty(outbox.Released);
	}

	[Fact]
	public void ClaimLease_MustBePositive() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new SchedulerOptions { ClaimLease = TimeSpan.Zero });

	private static Scheduler Create(IIntegrationEventReceiver receiver, IOutboxStore outbox, Action<SchedulerOptions> configure, ILogger<Scheduler>? logger = null)
	{
		var options = new SchedulerOptions();
		configure(options);
		return Create(receiver, outbox, new ChangeableOptionsMonitor(options), logger);
	}

	private static Scheduler Create(IIntegrationEventReceiver receiver, IOutboxStore outbox, IOptionsMonitor<SchedulerOptions> monitor, ILogger<Scheduler>? logger = null, TimeProvider? clock = null)
	{
		ServiceCollection services = new();
		services.AddSingleton(receiver);
		services.AddSingleton(outbox);
		ServiceProvider provider = services.BuildServiceProvider();

		return new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			monitor,
			logger ?? NullLogger<Scheduler>.Instance,
			clock);
	}

	/// <summary>Invokes its listeners in registration order; an exception stops the rest, like <c>OptionsMonitor</c>.</summary>
	private sealed class ChangeableOptionsMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
	{
		private readonly List<Action<SchedulerOptions, string?>> _listeners = [];

		public SchedulerOptions CurrentValue { get; private set; } = value;

		public SchedulerOptions Get(string? name) => CurrentValue;

		public IDisposable? OnChange(Action<SchedulerOptions, string?> listener)
		{
			_listeners.Add(listener);
			return new Registration(() => _listeners.Remove(listener));
		}

		public void Set(SchedulerOptions options)
		{
			CurrentValue = options;
			foreach (Action<SchedulerOptions, string?> listener in _listeners.ToArray())
			{
				listener(options, null);
			}
		}

		private sealed class Registration(Action dispose) : IDisposable
		{
			public void Dispose() => dispose();
		}
	}

	private sealed class Receiver(
		Func<IntegrationEventEnvelope, bool>? fail = null,
		TimeSpan? ignoreTokenFor = null,
		Action<IntegrationEventEnvelope>? onReceive = null,
		Func<IntegrationEventEnvelope, Task>? onReceiveAsync = null) : IIntegrationEventReceiver
	{
		private int _received;

		public int Received => Volatile.Read(ref _received);

		public async Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _received);

			if (onReceiveAsync is not null)
			{
				await onReceiveAsync(envelope);
			}

			if (onReceive is not null)
			{
				onReceive(envelope);
				await Task.Delay(Timeout.Infinite, cancellationToken);
			}

			if (ignoreTokenFor is { } delay)
			{
				await Task.Delay(delay, CancellationToken.None);
			}

			if (fail?.Invoke(envelope) == true)
			{
				throw new InvalidOperationException("publish failed");
			}
		}
	}

	private sealed class RecordingBus : IEventBus
	{
		private readonly ConcurrentQueue<IntegrationEventEnvelope> _published = new();

		public IReadOnlyCollection<IntegrationEventEnvelope> Published => _published;

		public Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			_published.Enqueue(envelope);
			return Task.CompletedTask;
		}
	}

	private sealed class FakeOutbox : IOutboxStore
	{
		private readonly List<IntegrationEventEnvelope> _pending;
		private readonly Dictionary<Guid, int> _attempts = [];

		public FakeOutbox(int eventCount, int attempts = 1)
			: this([.. Enumerable.Repeat(attempts, eventCount)])
		{
		}

		public FakeOutbox(int[] attemptsPerEvent)
		{
			_pending = [.. attemptsPerEvent.Select(_ => TestEnvelopes.Of(new SchedulerTestEvent()))];
			for (int index = 0; index < attemptsPerEvent.Length; index++)
			{
				_attempts[_pending[index].EventId] = attemptsPerEvent[index];
			}
		}

		public FakeOutbox(IEnumerable<IntegrationEventEnvelope> envelopes)
		{
			_pending = [.. envelopes];
			foreach (IntegrationEventEnvelope envelope in _pending)
			{
				_attempts[envelope.EventId] = 1;
			}
		}

		public bool Contended { get; init; }

		public int FailCallCount { get; private set; }

		public int CompleteCallCount { get; private set; }

		public bool FailCompletion { get; init; }

		/// <summary>The events of the last claim, in order.</summary>
		public IReadOnlyList<IntegrationEventEnvelope> Claimed { get; private set; } = [];
		private readonly List<CompletedOutboxEvent> _completions = [];
		private readonly List<FailedOutboxEvent> _failures = [];

		public TimeSpan LastLease { get; private set; }
		public Guid LastClaimId { get; private set; }
		public int ClaimCallCount { get; private set; }

		public IReadOnlyList<CompletedOutboxEvent> Completions { get { lock (_completions) { return [.. _completions]; } } }
		public IReadOnlyList<FailedOutboxEvent> Failures { get { lock (_failures) { return [.. _failures]; } } }

		public Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default)
		{
			ClaimCallCount++;
			LastLease = lease;
			LastClaimId = Guid.NewGuid();
			IntegrationEventEnvelope[] claimed = [.. _pending.Take(maxEvents)];
			_pending.RemoveRange(0, claimed.Length);
			Claimed = claimed;
			return Task.FromResult(new OutboxClaim(LastClaimId, claimed)
			{
				AttemptCounts = claimed.ToDictionary(@event => @event.EventId, @event => _attempts[@event.EventId]),
				Contended = Contended,
			});
		}

		public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default) =>
			Task.CompletedTask;

		public List<Guid> Released { get; } = [];

		public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default)
		{
			lock (Released)
			{
				Released.AddRange(eventIds);
			}

			return Task.CompletedTask;
		}

		public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
			Task.FromResult(0L);
		public Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);

		public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default)
		{
			if (FailCompletion)
			{
				throw new InvalidOperationException("The outbox is unavailable.");
			}

			lock (_completions)
			{
				CompleteCallCount++;
				_completions.AddRange(successes);
			}

			return Task.CompletedTask;
		}

		public Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default)
		{
			List<FailedOutboxEvent> recorded = [.. failures];
			lock (_failures)
			{
				FailCallCount++;
				_failures.AddRange(recorded);
			}

			return Task.FromResult<IReadOnlyCollection<Guid>>([.. recorded.Select(static failure => failure.EventId)]);
		}

		private readonly List<DeferredOutboxEvent> _deferrals = [];

		public IReadOnlyList<DeferredOutboxEvent> Deferrals { get { lock (_deferrals) { return [.. _deferrals]; } } }

		public Task<IReadOnlyCollection<Guid>> DeferAsync(IEnumerable<DeferredOutboxEvent> deferrals, CancellationToken cancellationToken = default)
		{
			lock (_deferrals)
			{
				_deferrals.AddRange(deferrals);
			}

			return Task.FromResult<IReadOnlyCollection<Guid>>([]);
		}
	}

	private sealed record SchedulerTestEvent : IntegrationEvent;
}
