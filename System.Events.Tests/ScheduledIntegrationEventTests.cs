using System.Events.Data;
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>
/// An integration event with a <see cref="IIntegrationEvent.NotBefore"/> waits in the outbox and is published once that
/// time is reached: the store does not claim it before, the scheduler reads the next due time once its consumers ran, and
/// the host runs at that time rather than at its next tick.
/// </summary>
public sealed class ScheduledIntegrationEventTests : IDisposable
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
	private static readonly DateTimeOffset Start = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
	private readonly SqliteEventsDatabase _database = new();
	private readonly FakeTimeProvider _clock = new(Start);
	private readonly ServiceProvider _provider;

	public ScheduledIntegrationEventTests() => _provider = _database.CreateProvider(
		configure: services => services
			.Configure<SchedulerOptions>(options => options.EventRetryBaseDelay = TimeSpan.FromSeconds(20)));

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	// Now, to the second: the store compares the due times with the database's clock.
	private static DateTimeOffset Now() => new(DateTimeOffset.UtcNow.UtcTicks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);

	[Fact]
	public async Task Future_IsNotClaimedBeforeItsTime_ThenIsClaimedWithItsNotBefore()
	{
		DateTimeOffset notBefore = Now().AddMinutes(10);
		SqliteShipped shipped = await EnqueueAsync(notBefore);

		OutboxClaim early = await ClaimAsync();
		DateTimeOffset? nextDueOn = await NextDueOnAsync();
		await _database.ShiftOutboxAsync(TimeSpan.FromMinutes(10));
		OutboxClaim due = await ClaimAsync();

		Assert.Empty(early.Events);
		Assert.Equal(notBefore, nextDueOn);
		Assert.Null(await NextDueOnAsync());
		IntegrationEventEnvelope claimed = Assert.Single(due.Events);
		Assert.Equal(shipped.EventId, claimed.EventId);
		Assert.Equal(notBefore, JsonSerializer.Deserialize(claimed.Payload.Span, SqliteEventsJsonContext.Default.SqliteShipped)!.NotBefore);
		Assert.Equal(1, due.AttemptCounts[shipped.EventId]);
	}

	[Fact]
	public async Task PastDefaultOrMinValue_IsClaimedAtOnce()
	{
		await EnqueueAsync(Now().AddMinutes(-1));
		await EnqueueAsync(default(DateTimeOffset));
		await EnqueueAsync(DateTimeOffset.MinValue);
		await EnqueueAsync(Now());

		OutboxClaim claim = await ClaimAsync();

		Assert.Equal(4, claim.Events.Count);
		Assert.Null(await NextDueOnAsync());
	}

	[Fact]
	public async Task AnOffset_IsComparedInUtc()
	{
		await EnqueueAsync(Now().AddMinutes(30).ToOffset(TimeSpan.FromHours(2)));

		await _database.ShiftOutboxAsync(TimeSpan.FromMinutes(29));
		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromMinutes(2));
		Assert.Single((await ClaimAsync()).Events);
	}

	[Fact]
	public async Task WaitingEvents_DoNotTakeTheBatch()
	{
		await EnqueueAsync(Now().AddMinutes(5));
		await EnqueueAsync(Now().AddMinutes(5));
		SqliteShipped now = await EnqueueAsync(null);

		OutboxClaim claim = await ClaimAsync(maxEvents: 1);

		Assert.Equal(now.EventId, Assert.Single(claim.Events).EventId);
	}

	[Fact]
	public async Task NextDueOn_IsTheEarliestWaitingEvent_UnderTheAttemptLimit()
	{
		DateTimeOffset soon = Now().AddMinutes(5);
		await EnqueueAsync(Now().AddMinutes(20));
		await EnqueueAsync(soon);

		Assert.Equal(soon, await NextDueOnAsync());
		Assert.Null(await WithOutboxAsync(outbox => outbox.GetNextDueOnAsync(maxAttempts: 0)));
	}

	[Fact]
	public async Task Fail_AfterAScheduledClaim_FollowsTheRetryDelay()
	{
		SqliteShipped shipped = await EnqueueAsync(Now().AddMinutes(1));
		await _database.ShiftOutboxAsync(TimeSpan.FromMinutes(1));
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = claim.ClaimId }]));

		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(10));
		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(20));
		Assert.Single((await ClaimAsync()).Events);
	}

	[Fact]
	public void WithCausationAndCorrelation_KeepTheNotBefore()
	{
		var shipped = new SqliteShipped { Reference = "R", NotBefore = Start.AddDays(1) };

		Assert.Equal(Start.AddDays(1), shipped.WithCausation("c").WithCorrelation("k").NotBefore);
	}

	[Fact] // a consumer of the run writes the next occurrence: the next due time read after the run sees it
	public async Task Scheduler_ReadsTheNextDueOn_AfterItsConsumersRan()
	{
		var store = new FakeStore(new SchedulerEvent());
		var receiver = new RecordingReceiver(onReceive: () => store.NextDue = Start.AddSeconds(5));
		using Scheduler scheduler = CreateScheduler(store, receiver);

		bool fullBatch = await scheduler.ScheduleAsync();

		Assert.False(fullBatch);
		Assert.Single(receiver.Published);
		Assert.Equal(Start.AddSeconds(5), scheduler.NextDueOn);
	}

	[Fact] // a full batch runs again at once: no read
	public async Task Scheduler_AFullBatch_DoesNotReadTheNextDueOn()
	{
		var store = new FakeStore(new SchedulerEvent()) { NextDue = Start.AddSeconds(5) };
		using Scheduler scheduler = CreateScheduler(store, new RecordingReceiver(), new SchedulerOptions { BatchSize = 1, MaxConcurrentProcessors = 1 });

		Assert.True(await scheduler.ScheduleAsync());
		Assert.Null(scheduler.NextDueOn);
		Assert.Equal(0, store.NextDueReads);
	}

	[Fact] // the run succeeded: a failing read only leaves the scheduled events to the next tick
	public async Task Scheduler_AFailingRead_DoesNotFailTheRun()
	{
		var store = new FakeStore() { NextDue = Start.AddSeconds(5), FailNextDue = true };
		using Scheduler scheduler = CreateScheduler(store, new RecordingReceiver());

		Assert.False(await scheduler.ScheduleAsync());
		Assert.Null(scheduler.NextDueOn);
		Assert.Equal(0, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task Scheduler_ADisabledRun_ForgetsTheLastNextDueOn()
	{
		var store = new FakeStore() { NextDue = Start.AddMinutes(3) };
		var options = new SchedulerOptions { BatchSize = 16, MaxConcurrentProcessors = 1 };
		using Scheduler scheduler = CreateScheduler(store, new RecordingReceiver(), options);
		await scheduler.ScheduleAsync();
		Assert.Equal(Start.AddMinutes(3), scheduler.NextDueOn);

		options.IsEventSchedulerEnabled = false;
		await scheduler.ScheduleAsync();

		Assert.Null(scheduler.NextDueOn);
	}

	[Fact]
	public async Task Host_RunsWhenTheNextEventIsDue_NotAtItsNextTick()
	{
		var scheduler = new DueSoonScheduler(TimeSpan.FromMilliseconds(300));
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(
			scheduler,
			trigger,
			new StaticOptionsMonitor(new SchedulerOptions { SchedulerFrequency = 300_000 }),
			NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();

		// The tick is five minutes away: only the due time brings the second run.
		await scheduler.SecondRun.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);
	}

	private Scheduler CreateScheduler(IOutboxStore store, IIntegrationEventReceiver receiver, SchedulerOptions? options = null)
	{
		ServiceCollection services = new();
		services.AddSingleton(receiver);
		services.AddSingleton(store);
		ServiceProvider provider = services.BuildServiceProvider();

		return new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			new StaticOptionsMonitor(options ?? new SchedulerOptions { BatchSize = 16, MaxConcurrentProcessors = 1 }),
			NullLogger<Scheduler>.Instance,
			_clock);
	}

	private async Task<SqliteShipped> EnqueueAsync(DateTimeOffset? notBefore)
	{
		var shipped = new SqliteShipped { Reference = Guid.NewGuid().ToString("N"), NotBefore = notBefore };
		await WithOutboxAsync(outbox => outbox.EnqueueAsync([shipped]));
		return shipped;
	}

	private async Task WithOutboxAsync(Func<IOutboxStore, Task> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await action(scope.ServiceProvider.GetRequiredService<IOutboxStore>());
	}

	private Task<OutboxClaim> ClaimAsync(int maxEvents = 10) => WithOutboxAsync(outbox => outbox.ClaimAsync(maxEvents, Lease));

	private Task<DateTimeOffset?> NextDueOnAsync() => WithOutboxAsync(outbox => outbox.GetNextDueOnAsync());

	private async Task<T> WithOutboxAsync<T>(Func<IOutboxStore, Task<T>> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await action(scope.ServiceProvider.GetRequiredService<IOutboxStore>());
	}

	private sealed class StaticOptionsMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
	{
		public SchedulerOptions CurrentValue => value;
		public SchedulerOptions Get(string? name) => value;
		public IDisposable? OnChange(Action<SchedulerOptions, string?> listener) => null;
	}

	private sealed record SchedulerEvent : IntegrationEvent;

	// Claims its events once; tells the next due time it is given, or fails to.
	private sealed class FakeStore(params IIntegrationEvent[] events) : IOutboxStore
	{
		private IIntegrationEvent[] _events = events;
		private int _nextDueReads;

		public DateTimeOffset? NextDue { get; set; }
		public bool FailNextDue { get; init; }
		public int NextDueReads => Volatile.Read(ref _nextDueReads);

		public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default) => Task.CompletedTask;

		public Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default)
		{
			IIntegrationEvent[] claimed = _events;
			_events = [];
			return Task.FromResult(new OutboxClaim(Guid.NewGuid(), [.. claimed.Select(@event => TestEnvelopes.Of(@event))]));
		}

		public Task<DateTimeOffset?> GetNextDueOnAsync(int? maxAttempts = null, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _nextDueReads);
			return FailNextDue ? throw new InvalidOperationException("database down") : Task.FromResult(NextDue);
		}

		public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) => Task.CompletedTask;

		public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default) => Task.CompletedTask;

		public Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default) =>
			Task.FromResult<IReadOnlyCollection<Guid>>([.. failures.Select(static failure => failure.EventId)]);

		public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);
		public Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);
	}

	private sealed class RecordingReceiver(Action? onReceive = null) : IIntegrationEventReceiver
	{
		private readonly List<Guid> _received = [];

		public IReadOnlyList<Guid> Published
		{
			get
			{
				lock (_received)
				{
					return [.. _received];
				}
			}
		}

		public Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			lock (_received)
			{
				_received.Add(envelope.EventId);
			}

			onReceive?.Invoke();
			return Task.CompletedTask;
		}
	}

	// Its first run finds an event due shortly; its second run is that one.
	private sealed class DueSoonScheduler(TimeSpan dueIn) : IScheduler
	{
		private DateTimeOffset? _nextDueOn;
		private int _calls;

		public TaskCompletionSource SecondRun { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public int ConsecutiveFailures => 0;

		public DateTimeOffset? NextDueOn => _nextDueOn;

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
		{
			int call = Interlocked.Increment(ref _calls);
			_nextDueOn = call == 1 ? TimeProvider.System.GetUtcNow() + dueIn : null;
			if (call == 2)
			{
				SecondRun.TrySetResult();
			}

			return Task.FromResult(false);
		}

		public void Dispose() { }
	}
}
