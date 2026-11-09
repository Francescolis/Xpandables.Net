using System.Events.Data;
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>
/// An integration event with a <see cref="IIntegrationEvent.NotBefore"/> waits in the outbox and is published once that
/// time is reached: the store does not claim it before, the scheduler never publishes it before, and the host runs at that
/// time rather than at its next tick.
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
			.AddSingleton<TimeProvider>(_clock)
			.Configure<SchedulerOptions>(options => options.EventRetryBaseDelay = TimeSpan.FromSeconds(20)));

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact]
	public async Task Future_IsNotClaimedBeforeItsTime_ThenIsClaimedWithItsNotBefore()
	{
		DateTimeOffset notBefore = Start.AddMinutes(10);
		SqliteShipped shipped = await EnqueueAsync(notBefore);

		OutboxClaim early = await ClaimAsync();
		_clock.Advance(TimeSpan.FromMinutes(10));
		OutboxClaim due = await ClaimAsync();

		Assert.Empty(early.Events);
		Assert.Equal(notBefore, early.NextDueOn);
		IIntegrationEvent claimed = Assert.Single(due.Events);
		Assert.Equal(shipped.EventId, claimed.EventId);
		Assert.Equal(notBefore, claimed.NotBefore);
		Assert.Equal(1, due.AttemptCounts[shipped.EventId]);
	}

	[Fact]
	public async Task PastDefaultOrMinValue_IsClaimedAtOnce()
	{
		await EnqueueAsync(Start.AddMinutes(-1));
		await EnqueueAsync(default(DateTimeOffset));
		await EnqueueAsync(DateTimeOffset.MinValue);
		await EnqueueAsync(Start);

		OutboxClaim claim = await ClaimAsync();

		Assert.Equal(4, claim.Events.Count);
		Assert.Null(claim.NextDueOn);
	}

	[Fact]
	public async Task AnOffset_IsComparedInUtc()
	{
		await EnqueueAsync(new DateTimeOffset(2026, 9, 30, 14, 30, 0, TimeSpan.FromHours(2)));   // 12:30 UTC

		_clock.Advance(TimeSpan.FromMinutes(29));
		Assert.Empty((await ClaimAsync()).Events);
		_clock.Advance(TimeSpan.FromMinutes(1));
		Assert.Single((await ClaimAsync()).Events);
	}

	[Fact]
	public async Task WaitingEvents_DoNotTakeTheBatch()
	{
		await EnqueueAsync(Start.AddMinutes(5));
		await EnqueueAsync(Start.AddMinutes(5));
		SqliteShipped now = await EnqueueAsync(null);

		OutboxClaim claim = await ClaimAsync(maxEvents: 1);

		Assert.Equal(now.EventId, Assert.Single(claim.Events).EventId);
		Assert.Null(claim.NextDueOn);   // a full batch runs again at once
	}

	[Fact]
	public async Task NextDueOn_IsTheEarliestWaitingEvent()
	{
		await EnqueueAsync(Start.AddMinutes(20));
		await EnqueueAsync(Start.AddMinutes(5));

		Assert.Equal(Start.AddMinutes(5), (await ClaimAsync()).NextDueOn);
	}

	[Fact]
	public async Task Fail_AfterAScheduledClaim_FollowsTheRetryDelay()
	{
		SqliteShipped shipped = await EnqueueAsync(Start.AddMinutes(1));
		_clock.Advance(TimeSpan.FromMinutes(1));
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = claim.ClaimId }]));

		_clock.Advance(TimeSpan.FromSeconds(19));
		Assert.Empty((await ClaimAsync()).Events);
		_clock.Advance(TimeSpan.FromSeconds(2));
		Assert.Single((await ClaimAsync()).Events);
	}

	[Fact]
	public void WithCausationAndCorrelation_KeepTheNotBefore()
	{
		var shipped = new SqliteShipped { Reference = "R", NotBefore = Start.AddDays(1) };

		Assert.Equal(Start.AddDays(1), shipped.WithCausation("c").WithCorrelation("k").NotBefore);
	}

	[Fact]
	public async Task Scheduler_NeverPublishesBeforeTheNotBefore_WhateverTheStore()
	{
		var store = new IgnoringStore(new SchedulerEvent { NotBefore = Start.AddMinutes(3) }, new SchedulerEvent());
		var publisher = new RecordingPublisher();
		using Scheduler scheduler = CreateScheduler(store, publisher);

		await scheduler.ScheduleAsync();

		Assert.Equal([store.Events[1].EventId], publisher.Published);
		Assert.Equal([store.Events[0].EventId], store.Released);
		Assert.Equal(Start.AddMinutes(3), scheduler.NextDueOn);
	}

	[Fact]
	public async Task Scheduler_ADisabledRun_ForgetsTheLastNextDueOn()
	{
		var store = new IgnoringStore(new SchedulerEvent { NotBefore = Start.AddMinutes(3) });
		var options = new SchedulerOptions { BatchSize = 16, MaxConcurrentProcessors = 1 };
		using Scheduler scheduler = CreateScheduler(store, new RecordingPublisher(), options);
		await scheduler.ScheduleAsync();
		Assert.NotNull(scheduler.NextDueOn);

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

	private Scheduler CreateScheduler(IOutboxStore store, IEventPublisher publisher, SchedulerOptions? options = null)
	{
		ServiceCollection services = new();
		services.AddSingleton(publisher);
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

	// A store of your own that claims every event, NotBefore or not.
	private sealed class IgnoringStore(params IIntegrationEvent[] events) : IOutboxStore
	{
		public IIntegrationEvent[] Events { get; } = events;
		public List<Guid> Released { get; } = [];

		public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default) => Task.CompletedTask;

		public Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default) =>
			Task.FromResult(new OutboxClaim(Guid.NewGuid(), Events));

		public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default)
		{
			Released.AddRange(eventIds);
			return Task.CompletedTask;
		}

		public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default) => Task.CompletedTask;

		public Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default) =>
			Task.FromResult<IReadOnlyCollection<Guid>>([.. failures.Select(static failure => failure.EventId)]);

		public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);
	}

	private sealed class RecordingPublisher : IEventPublisher
	{
		private readonly List<Guid> _published = [];

		public IReadOnlyList<Guid> Published
		{
			get
			{
				lock (_published)
				{
					return [.. _published];
				}
			}
		}

		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent
		{
			lock (_published)
			{
				_published.Add(@event.EventId);
			}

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

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default)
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
