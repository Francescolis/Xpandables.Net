using System.Collections.Concurrent;
using System.Events.DomainEvents;
using System.Events.Integration;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace System.Events.Tests;

/// <summary>
/// The scheduler's handling of its claim.
/// <list type="bullet">
/// <item>A deferred delivery — a consumer's inbox reporting the event in progress elsewhere — was
/// recorded as a failure: it spent an attempt and weighed on the circuit breaker.</item>
/// <item>Stopping the host failed every event of the run, so a few restarts exhausted their retries.</item>
/// <item>Raising <c>MaxConcurrentProcessors</c> at run time threw, and lowering it while busy never took
/// effect.</item>
/// <item>The claim was split by position, so two events of the same aggregate ran concurrently, in
/// either order.</item>
/// <item>Events were still started when the lease was about to expire, racing the worker that would
/// take them over.</item>
/// </list>
/// </summary>
public sealed class SchedulerClaimTests
{
	private static readonly Guid ClaimId = Guid.NewGuid();

	[Fact]
	public async Task A_Deferred_Event_Should_Be_Released_Without_Counting_As_A_Failure()
	{
		var outbox = new RecordingOutbox([new TestEvent()]);
		var publisher = new DelegatePublisher((_, _) => throw new EventDeferredException(Guid.NewGuid(), "billing"));

		using Scheduler scheduler = CreateScheduler(publisher, outbox, o => o.DeferredRetryDelayMs = 7000);
		await scheduler.ScheduleAsync();

		ReleasedOutboxEvent released = Assert.Single(outbox.Released);
		Assert.Equal(TimeSpan.FromSeconds(7), released.Delay);
		Assert.Equal(ClaimId, released.ClaimId);
		Assert.Empty(outbox.Failed);
		Assert.Empty(outbox.Completed);
		Assert.Equal(0, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task Stopping_Should_Release_The_Events_Instead_Of_Failing_Them()
	{
		TestEvent[] events = [new(), new(), new()];
		var outbox = new RecordingOutbox(events);
		using var stopping = new CancellationTokenSource();
		var publisher = new DelegatePublisher(async (_, token) =>
		{
			await stopping.CancelAsync();
			await Task.Delay(Timeout.Infinite, token);
		});

		using Scheduler scheduler = CreateScheduler(publisher, outbox, o => o.MaxConcurrentProcessors = 1);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.ScheduleAsync(stopping.Token));

		Assert.Empty(outbox.Failed);
		Assert.Equal(events.Select(e => e.EventId).Order(), outbox.Released.Select(r => r.EventId).Order());
		Assert.All(outbox.Released, r => Assert.Equal(TimeSpan.Zero, r.Delay));
		Assert.All(outbox.Released, r => Assert.Equal(ClaimId, r.ClaimId));
	}

	[Fact]
	public async Task Completion_And_Failure_Should_Carry_The_Claim()
	{
		TestEvent ok = new();
		TestEvent broken = new();
		var outbox = new RecordingOutbox([ok, broken]);
		var publisher = new DelegatePublisher((e, _) =>
			e.EventId == broken.EventId ? throw new InvalidOperationException("boom") : Task.CompletedTask);

		using Scheduler scheduler = CreateScheduler(publisher, outbox);
		await scheduler.ScheduleAsync();

		Assert.Equal(ClaimId, Assert.Single(outbox.Completed).ClaimId);
		Assert.Equal(ClaimId, Assert.Single(outbox.Failed).ClaimId);
	}

	[Fact]
	public async Task Raising_The_Concurrency_At_Run_Time_Should_Take_Effect()
	{
		var monitor = new TriggerableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 1, BatchSize = 64 });
		var publisher = new ConcurrencyTrackingPublisher();
		var outbox = new RecordingOutbox([.. Enumerable.Range(0, 64).Select(_ => new TestEvent())]);

		using Scheduler scheduler = CreateScheduler(publisher, outbox, monitor);
		monitor.Change(monitor.CurrentValue with { MaxConcurrentProcessors = 4 });
		await scheduler.ScheduleAsync();

		Assert.InRange(publisher.PeakConcurrency, 2, 4);
	}

	[Fact]
	public async Task Lowering_The_Concurrency_While_Busy_Should_Take_Effect_Once_Permits_Return()
	{
		var monitor = new TriggerableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 4, BatchSize = 64 });
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int started = 0;
		var blocking = new DelegatePublisher(async (_, _) =>
		{
			Interlocked.Increment(ref started);
			await gate.Task;
		});

		var outbox = new RecordingOutbox([.. Enumerable.Range(0, 4).Select(_ => new TestEvent())]);
		var switchable = new SwitchablePublisher(blocking);

		using Scheduler scheduler = CreateScheduler(switchable, outbox, monitor);
		Task busy = scheduler.ScheduleAsync();
		while (Volatile.Read(ref started) < 4)
		{
			await Task.Delay(10);
		}

		// All four permits are in use: none can be reclaimed now.
		monitor.Change(monitor.CurrentValue with { MaxConcurrentProcessors = 1, BatchSize = 4 });
		gate.SetResult();
		await busy;

		// Three runs at once, one batch each: only the limiter keeps them from overlapping.
		var tracking = new ConcurrencyTrackingPublisher();
		switchable.Inner = tracking;
		outbox.Refill([.. Enumerable.Range(0, 12).Select(_ => new TestEvent())]);
		await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => scheduler.ScheduleAsync())));

		Assert.Equal(1, tracking.PeakConcurrency);
	}

	[Fact]
	public async Task Events_Sharing_An_Ordering_Key_Should_Run_One_At_A_Time_In_Outbox_Order()
	{
		// Four aggregates, interleaved as their events would be in the outbox.
		TestEvent[] events = [.. Enumerable.Range(0, 32).Select(i => new TestEvent { Key = $"stream-{i % 4}", Position = i })];
		var outbox = new RecordingOutbox(events);
		var publisher = new OrderTrackingPublisher();

		using Scheduler scheduler = CreateScheduler(publisher, outbox, o =>
		{
			o.MaxConcurrentProcessors = 8;
			o.BatchSize = 32;
		});
		await scheduler.ScheduleAsync();

		Assert.Equal(1, publisher.PeakConcurrencyPerKey);
		foreach (IGrouping<string, int> key in publisher.Delivered.GroupBy(d => d.Key, d => d.Position))
		{
			Assert.Equal(key.Order(), key);
		}

		Assert.Equal(32, publisher.Delivered.Count);
	}

	[Fact]
	public async Task Events_Should_Not_Be_Started_When_The_Claim_Is_About_To_Expire()
	{
		TestEvent[] events = [new(), new(), new(), new(), new()];
		var outbox = new RecordingOutbox(events);
		var publisher = new DelegatePublisher((_, token) => Task.Delay(300, token));

		// One event may take a second, and the claim lasts 1.2 s: after the first event (300 ms) a second
		// one could outlive the claim.
		using Scheduler scheduler = CreateScheduler(publisher, outbox, o =>
		{
			o.MaxConcurrentProcessors = 1;
			o.EventProcessingTimeout = 1000;
			o.ClaimTimeoutMs = 1200;
		});
		await scheduler.ScheduleAsync();

		Assert.Equal(events[0].EventId, Assert.Single(outbox.Completed).EventId);
		Assert.Equal(events.Skip(1).Select(e => e.EventId), outbox.Released.Select(r => r.EventId));
		Assert.All(outbox.Released, r => Assert.Equal(TimeSpan.Zero, r.Delay));
		Assert.Equal(TimeSpan.FromMilliseconds(1200), outbox.LastVisibilityTimeout);
	}

	[Fact]
	public async Task A_Failed_Event_Should_Hold_Back_The_Later_Events_Of_Its_Key_In_The_Batch()
	{
		TestEvent first = new() { Key = "order-1", Position = 0 };
		TestEvent second = new() { Key = "order-1", Position = 1 };
		TestEvent unrelated = new() { Position = 2 };
		var outbox = new RecordingOutbox([first, second, unrelated]);
		var published = new ConcurrentQueue<Guid>();
		var publisher = new DelegatePublisher((e, _) =>
		{
			published.Enqueue(e.EventId);
			return e.EventId == first.EventId ? throw new InvalidOperationException("boom") : Task.CompletedTask;
		});

		using Scheduler scheduler = CreateScheduler(publisher, outbox, o => o.MaxConcurrentProcessors = 1);
		await scheduler.ScheduleAsync();

		Assert.DoesNotContain(second.EventId, published);
		Assert.Contains(unrelated.EventId, published);
		Assert.Equal(first.EventId, Assert.Single(outbox.Failed).EventId);
		ReleasedOutboxEvent released = Assert.Single(outbox.Released);
		Assert.Equal(second.EventId, released.EventId);
		Assert.Equal(TimeSpan.Zero, released.Delay);
	}

	[Fact]
	public async Task A_Failure_Raised_While_Stopping_Should_Release_The_Events_Instead_Of_Failing_Them()
	{
		TestEvent[] events = [new(), new()];
		var outbox = new RecordingOutbox(events);
		using var stopping = new CancellationTokenSource();
		var publisher = new DelegatePublisher(async (_, _) =>
		{
			await stopping.CancelAsync();
			throw new ObjectDisposedException("connection", "The host disposed the connection while stopping.");
		});

		using Scheduler scheduler = CreateScheduler(publisher, outbox, o => o.MaxConcurrentProcessors = 1);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.ScheduleAsync(stopping.Token));

		Assert.Empty(outbox.Failed);
		Assert.Equal(events.Select(e => e.EventId).Order(), outbox.Released.Select(r => r.EventId).Order());
	}

	[Fact]
	public async Task A_Deferral_Reported_With_A_Genuine_Failure_Should_Count_As_A_Failure()
	{
		var outbox = new RecordingOutbox([new TestEvent()]);
		var publisher = new DelegatePublisher((e, _) => throw new AggregateException(
			new EventDeferredException(e.EventId, "billing"),
			new InvalidOperationException("boom")));

		using Scheduler scheduler = CreateScheduler(publisher, outbox);
		await scheduler.ScheduleAsync();

		Assert.Single(outbox.Failed);
		Assert.Empty(outbox.Released);
	}

	[Fact]
	public void The_Claim_Must_Outlast_The_Processing_Of_One_Event()
	{
		var options = new SchedulerOptions { EventProcessingTimeout = 60000, ClaimTimeoutMs = 30000 };

		var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
		bool valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
			options, new(options), results, validateAllProperties: true);

		Assert.False(valid);
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(SchedulerOptions.ClaimTimeoutMs)));
	}

	[Fact]
	public void An_Integration_Event_Should_Be_Ordered_By_The_Stream_Of_Its_Domain_Event()
	{
		var streamId = Guid.NewGuid();
		IIntegrationEvent @event = new ParcelMoved(new ParcelLocated { StreamId = streamId });

		Assert.Equal(streamId.ToString("N"), @event.OrderingKey);
		Assert.Null(((IIntegrationEvent)new TestEvent()).OrderingKey);
		Assert.Equal("custom", ((IIntegrationEvent)new TestEvent { Key = "custom" }).OrderingKey);
	}

	private static Scheduler CreateScheduler(IEventPublisher publisher, IOutboxStore outbox, Action<SchedulerOptions>? configure = null)
	{
		var options = new SchedulerOptions();
		configure?.Invoke(options);
		return CreateScheduler(publisher, outbox, new TriggerableOptionsMonitor(options));
	}

	private static Scheduler CreateScheduler(IEventPublisher publisher, IOutboxStore outbox, TriggerableOptionsMonitor monitor)
	{
		ServiceCollection services = new();
		services.AddSingleton(publisher);
		services.AddSingleton(outbox);

		return new Scheduler(
			services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
			monitor,
			NullLogger<Scheduler>.Instance);
	}

	private sealed record TestEvent : IntegrationEvent
	{
		public string? Key { get; init; }

		public int Position { get; init; }

		public override string? OrderingKey => Key;
	}

	private sealed record ParcelLocated : DomainEvent;

	private sealed record ParcelMoved : IntegrationEvent<ParcelLocated>
	{
		public ParcelMoved(ParcelLocated domainEvent) : base(domainEvent)
		{
		}
	}

	private sealed class TriggerableOptionsMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
	{
		private readonly List<Action<SchedulerOptions, string?>> _listeners = [];

		public SchedulerOptions CurrentValue { get; private set; } = value;

		public SchedulerOptions Get(string? name) => CurrentValue;

		public IDisposable? OnChange(Action<SchedulerOptions, string?> listener)
		{
			_listeners.Add(listener);
			return null;
		}

		public void Change(SchedulerOptions options)
		{
			CurrentValue = options;
			foreach (Action<SchedulerOptions, string?> listener in _listeners)
			{
				listener(options, null);
			}
		}
	}

	private sealed class RecordingOutbox(IEnumerable<IIntegrationEvent> events) : IOutboxStore
	{
		private readonly List<IIntegrationEvent> _pending = [.. events];

		public ConcurrentQueue<CompletedOutboxEvent> Completed { get; } = new();
		public ConcurrentQueue<FailedOutboxEvent> Failed { get; } = new();
		public ConcurrentQueue<ReleasedOutboxEvent> Released { get; } = new();
		public TimeSpan? LastVisibilityTimeout { get; private set; }

		public void Refill(IEnumerable<IIntegrationEvent> events)
		{
			lock (_pending)
			{
				_pending.Clear();
				_pending.AddRange(events);
			}
		}

		public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default) =>
			Task.CompletedTask;

		public async Task<IReadOnlyList<IIntegrationEvent>> DequeueAsync(
			int maxEvents = 10, TimeSpan? visibilityTimeout = default, int? maxAttempts = null, CancellationToken cancellationToken = default) =>
			(await ClaimAsync(maxEvents, visibilityTimeout, maxAttempts, cancellationToken)).Events;

		public Task<OutboxClaim> ClaimAsync(
			int maxEvents = 10, TimeSpan? visibilityTimeout = default, int? maxAttempts = null, CancellationToken cancellationToken = default)
		{
			lock (_pending)
			{
				LastVisibilityTimeout = visibilityTimeout;
				IReadOnlyList<IIntegrationEvent> claimed = [.. _pending.Take(maxEvents)];
				_pending.RemoveRange(0, claimed.Count);
				return Task.FromResult(new OutboxClaim(ClaimId, claimed));
			}
		}

		public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default)
		{
			foreach (CompletedOutboxEvent success in successes)
			{
				Completed.Enqueue(success);
			}

			return Task.CompletedTask;
		}

		public Task FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default)
		{
			foreach (FailedOutboxEvent failure in failures)
			{
				Failed.Enqueue(failure);
			}

			return Task.CompletedTask;
		}

		public Task ReleaseAsync(IEnumerable<ReleasedOutboxEvent> events, CancellationToken cancellationToken = default)
		{
			foreach (ReleasedOutboxEvent released in events)
			{
				Released.Enqueue(released);
			}

			return Task.CompletedTask;
		}
	}

	private sealed class DelegatePublisher(Func<IEvent, CancellationToken, Task> publish) : IEventPublisher
	{
		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent => publish(@event, cancellationToken);
	}

	private sealed class SwitchablePublisher(IEventPublisher inner) : IEventPublisher
	{
		public IEventPublisher Inner { get; set; } = inner;

		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent => Inner.PublishAsync(@event, cancellationToken);
	}

	private sealed class ConcurrencyTrackingPublisher : IEventPublisher
	{
		private int _current;
		private int _peak;

		public int PeakConcurrency => Volatile.Read(ref _peak);

		public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent
		{
			int now = Interlocked.Increment(ref _current);
			int observed;
			while (now > (observed = Volatile.Read(ref _peak)))
			{
				_ = Interlocked.CompareExchange(ref _peak, now, observed);
			}

			try
			{
				await Task.Delay(20, cancellationToken);
			}
			finally
			{
				_ = Interlocked.Decrement(ref _current);
			}
		}
	}

	private sealed class OrderTrackingPublisher : IEventPublisher
	{
		private readonly ConcurrentDictionary<string, int> _running = new();
		private int _peakPerKey;

		public ConcurrentQueue<(string Key, int Position)> Delivered { get; } = new();

		public int PeakConcurrencyPerKey => Volatile.Read(ref _peakPerKey);

		public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent
		{
			var test = (TestEvent)(object)@event;
			string key = test.Key!;
			int running = _running.AddOrUpdate(key, 1, (_, count) => count + 1);
			int observed;
			while (running > (observed = Volatile.Read(ref _peakPerKey)))
			{
				_ = Interlocked.CompareExchange(ref _peakPerKey, running, observed);
			}

			try
			{
				Delivered.Enqueue((key, test.Position));
				await Task.Delay(5, cancellationToken);
			}
			finally
			{
				_running.AddOrUpdate(key, 0, (_, count) => count - 1);
			}
		}
	}
}
