using System.Collections.Concurrent;
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

public sealed class HostedSchedulerTests
{
	private static readonly SchedulerOptions LongBackoff = new()
	{
		SchedulerFrequency = 300_000,
		BackoffBaseDelayMs = 60_000,
		UseBackoffJitter = false,
	};

	[Fact]
	public async Task SignalDuringABackoff_WakesTheNextRun()
	{
		var scheduler = new FailingOnceScheduler();
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await scheduler.FirstRun.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(200);
		trigger.Signal();

		await scheduler.SecondRun.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task ThrowingRun_BacksOffOnTheSchedulersCount_AndASignalWakesIt()
	{
		var scheduler = new ThrowingScheduler(consecutiveFailures: 1);
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await scheduler.Ran.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(200);
		trigger.Signal();

		await scheduler.RanTwice.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task FullBatch_RunsAgainAtOnce_WithoutWaitingForTheTick()
	{
		var scheduler = new BacklogScheduler(fullBatches: 2);
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();

		await scheduler.Drained.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);
	}

	[Fact] // G7: stopping lets the run in flight finish, within the drain timeout
	public async Task Stop_LetsTheRunInFlightFinish_WithinTheDrainTimeout()
	{
		var scheduler = new SlowRunScheduler(TimeSpan.FromMilliseconds(300));
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff with { DrainTimeout = TimeSpan.FromSeconds(5) }), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await scheduler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);

		Assert.True(scheduler.Completed);
	}

	[Fact] // G7: the run in flight drains until the drain timeout, and only then is cancelled
	public async Task Stop_CancelsTheRunInFlight_OnlyAfterTheDrainTimeout()
	{
		var clock = new FakeTimeProvider();
		var scheduler = new SlowRunScheduler(Timeout.InfiniteTimeSpan);
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance, clock);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await scheduler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		Task stopping = hosted.StopAsync(CancellationToken.None);
		clock.Advance(TimeSpan.FromSeconds(19));
		await Task.Delay(200);
		Assert.False(stopping.IsCompleted);   // draining: the default 20 s have not passed
		Assert.False(scheduler.Cancelled);

		clock.Advance(TimeSpan.FromSeconds(1));
		await stopping.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.True(scheduler.Cancelled);
	}

	[Fact] // G7: the default drain leaves about 10 s under the 30 s host and Kubernetes kill
	public void DrainTimeout_DefaultsToTwentySeconds() =>
		Assert.Equal(TimeSpan.FromSeconds(20), new SchedulerOptions().DrainTimeout);

	[Fact] // G7: the host's shutdown timeout cancels the run before the drain timeout, and the end of the run is still awaited
	public async Task Stop_PastTheHostsTimeout_CancelsTheRun_AndAwaitsItsEnd()
	{
		var scheduler = new SlowRunScheduler(Timeout.InfiniteTimeSpan, cleanup: TimeSpan.FromMilliseconds(500));
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(
			scheduler, trigger, new Monitor(LongBackoff with { DrainTimeout = TimeSpan.FromMinutes(5) }), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await scheduler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		using var hostTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
		await hosted.StopAsync(hostTimeout.Token).WaitAsync(TimeSpan.FromSeconds(5));

		Assert.True(scheduler.Cancelled);
		Assert.True(scheduler.CleanedUp);   // the release of what it cancelled ran before the host went on to dispose the services
	}

	[Fact]
	public void DrainTimeout_MustBeZeroOrPositive() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new SchedulerOptions { DrainTimeout = TimeSpan.FromSeconds(-1) });

	[Theory] // G.7 m8: CancelAfter takes at most uint.MaxValue - 1 ms; -1 ms is Timeout.InfiniteTimeSpan, -2 ms is refused
	[InlineData(-2d)]
	[InlineData(4_294_967_295d)]
	public void DrainTimeout_OutOfRange_IsRefused(double milliseconds) =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new SchedulerOptions { DrainTimeout = TimeSpan.FromMilliseconds(milliseconds) });

	[Theory]
	[InlineData(-1d)]
	[InlineData(0d)]
	[InlineData(4_294_967_294d)]
	public void DrainTimeout_AtItsBounds_IsAccepted(double milliseconds) =>
		Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), new SchedulerOptions { DrainTimeout = TimeSpan.FromMilliseconds(milliseconds) }.DrainTimeout);

	[Fact] // G.7 m8: with no drain, stopping cancels the run at once; the event in flight is released, not failed
	public async Task Stop_WithoutDrain_CancelsTheRunAtOnce_AndReleasesTheEventInFlight()
	{
		using var database = new SqliteEventsDatabase();
		var receiving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		await using ServiceProvider provider = database.CreateProvider(configure: services => services
			.AddSingleton<IIntegrationEventReceiver>(new BlockingReceiver(receiving)));
		var shipped = new SqliteShipped { Reference = "in flight" };
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([shipped]);
		}

		var options = new Monitor(LongBackoff with { DrainTimeout = TimeSpan.Zero });
		using var scheduler = new Scheduler(provider.GetRequiredService<IServiceScopeFactory>(), options, NullLogger<Scheduler>.Instance);
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, options, NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await receiving.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));   // the default 20 s drain would not end here

		await using AsyncServiceScope check = provider.CreateAsyncScope();
		IOutboxStore outbox = check.ServiceProvider.GetRequiredService<IOutboxStore>();
		Assert.Empty(await outbox.ListParkedAsync(0, 10));
		OutboxClaim again = await outbox.ClaimAsync(10, TimeSpan.FromMinutes(1));
		Assert.Equal(shipped.EventId, Assert.Single(again.Events).EventId);   // claimable at once: a failure waits for its retry
		Assert.Equal(1, again.AttemptCounts[shipped.EventId]);   // no attempt counted
	}

	[Theory] // G.7 m2: started again after a stop, the loop runs with a live run token, whether the drain timeout passed or not
	[InlineData(true)]
	[InlineData(false)]
	public async Task Restart_AfterAStop_RunsWithALiveRunToken(bool drainTimeoutPassedBeforeTheRestart)
	{
		var clock = new FakeTimeProvider();
		var scheduler = new RecordingScheduler();
		using var trigger = new EventSchedulerTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance, clock);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		Assert.True(await scheduler.Ran.WaitAsync(TimeSpan.FromSeconds(5)));
		await hosted.StopAsync(CancellationToken.None);   // no run in flight: returns before the 20 s drain timeout

		if (drainTimeoutPassedBeforeTheRestart)
		{
			clock.Advance(TimeSpan.FromSeconds(20));
		}

		await hosted.StartAsync(CancellationToken.None);
		clock.Advance(TimeSpan.FromSeconds(20));   // the old token's cancellation, if it were kept, fires now
		trigger.Signal();
		Assert.True(await scheduler.Ran.WaitAsync(TimeSpan.FromSeconds(5)));
		await hosted.StopAsync(CancellationToken.None);

		Assert.Equal([false, false], scheduler.CancelledAtStart);
	}

	[Fact] // a trigger wait cancelled by the stop leaves the trigger after its token fires (SemaphoreSlim does so in a continuation)
	public async Task Stop_ReturnsAfterTheTriggerWaitEnded_SoTheNextSignalWakesTheRestartedLoop()
	{
		var scheduler = new RecordingScheduler();
		var trigger = new LateRemovalTrigger();
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		Assert.True(await scheduler.Ran.WaitAsync(TimeSpan.FromSeconds(5)));
		for (int i = 0; trigger.Waiters == 0 && i < 500; i++)
		{
			await Task.Delay(10);   // the loop waits on the trigger again
		}

		Assert.Equal(1, trigger.Waiters);
		await hosted.StopAsync(CancellationToken.None);

		Assert.Equal(0, trigger.Waiters);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		Assert.True(await scheduler.Ran.WaitAsync(TimeSpan.FromSeconds(5)));
		await hosted.StopAsync(CancellationToken.None);
	}

	[Fact] // a host stopped twice stops its hosted services after disposing them
	public async Task StopAfterDispose_OnlyAwaitsTheLoop_AndDisposingAgainDoesNothing()
	{
		var scheduler = new RecordingScheduler();
		using var trigger = new EventSchedulerTrigger();
		var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		Assert.True(await scheduler.Ran.WaitAsync(TimeSpan.FromSeconds(5)));
		await hosted.StopAsync(CancellationToken.None);
		hosted.Dispose();

		using var hostTimeout = new CancellationTokenSource();
		Task stopping = hosted.StopAsync(hostTimeout.Token);
		await hostTimeout.CancelAsync();   // the host's shutdown timeout, on a disposed scheduler
		await stopping.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
		hosted.Dispose();

		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => hosted.StartAsync(CancellationToken.None));
	}

	[Fact] // disposed without a stop: the run is cancelled, then the stop that follows awaits the loop
	public async Task DisposeWhileRunning_ThenStop_EndsTheLoop()
	{
		var scheduler = new RecordingScheduler();
		using var trigger = new EventSchedulerTrigger();
		var hosted = new HostedScheduler(scheduler, trigger, new Monitor(LongBackoff), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		Assert.True(await scheduler.Ran.WaitAsync(TimeSpan.FromSeconds(5)));
		hosted.Dispose();

		await hosted.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
		Assert.True(hosted.ExecuteTask?.IsCompleted);
	}

	// A trigger whose cancelled waits leave it 100 ms after their token fires; a signal goes to a queued wait first.
	private sealed class LateRemovalTrigger : IEventSchedulerTrigger
	{
		private readonly Lock _gate = new();
		private readonly List<TaskCompletionSource> _waiters = [];
		private bool _signaled;

		public int Waiters { get { lock (_gate) { return _waiters.Count; } } }

		public void Signal()
		{
			lock (_gate)
			{
				if (_waiters.Count > 0)
				{
					TaskCompletionSource first = _waiters[0];
					_waiters.RemoveAt(0);
					first.TrySetResult();
				}
				else
				{
					_signaled = true;
				}
			}
		}

		public Task WaitAsync(CancellationToken cancellationToken = default)
		{
			lock (_gate)
			{
				if (_signaled)
				{
					_signaled = false;
					return Task.CompletedTask;
				}

				var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
				_waiters.Add(waiter);
				cancellationToken.Register(() => _ = Task.Run(async () =>
				{
					await Task.Delay(100);
					lock (_gate)
					{
						if (_waiters.Remove(waiter))
						{
							waiter.TrySetCanceled(cancellationToken);
						}
					}
				}));
				return waiter.Task;
			}
		}
	}

	// Records, for each run, whether its run token was already cancelled.
	private sealed class RecordingScheduler : IScheduler
	{
		public SemaphoreSlim Ran { get; } = new(0);

		public ConcurrentQueue<bool> CancelledAtStart { get; } = new();

		public int ConsecutiveFailures => 0;

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
		{
			CancelledAtStart.Enqueue(cancellationToken.IsCancellationRequested);
			Ran.Release();
			return Task.FromResult(false);
		}

		public void Dispose() => Ran.Dispose();
	}

	// Delivers nothing: waits on its token, as an event in flight does.
	private sealed class BlockingReceiver(TaskCompletionSource receiving) : IIntegrationEventReceiver
	{
		public async Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			receiving.TrySetResult();
			await Task.Delay(Timeout.Infinite, cancellationToken);
		}
	}

	// Runs for duration, honouring its token; a cancelled run then takes cleanup to record what it cancelled, as the scheduler
	// releases its events with CancellationToken.None.
	private sealed class SlowRunScheduler(TimeSpan duration, TimeSpan cleanup = default) : IScheduler
	{
		public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public bool Completed { get; private set; }

		public bool Cancelled { get; private set; }

		public bool CleanedUp { get; private set; }

		public int ConsecutiveFailures => 0;

		// Honours the run's token only: it stands for an event in flight, which stopping lets end.
		public async Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
		{
			Started.TrySetResult();
			try
			{
				await Task.Delay(duration, cancellationToken);
				Completed = true;
			}
			catch (OperationCanceledException)
			{
				Cancelled = true;
				await Task.Delay(cleanup, CancellationToken.None);
				CleanedUp = true;
				throw;
			}

			return false;
		}

		public void Dispose() { }
	}

	private sealed class BacklogScheduler(int fullBatches) : IScheduler
	{
		private int _calls;

		public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public int ConsecutiveFailures => 0;

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
		{
			int call = Interlocked.Increment(ref _calls);
			if (call > fullBatches)
			{
				Drained.TrySetResult();
			}

			return Task.FromResult(call <= fullBatches);
		}

		public void Dispose() { }
	}

	private sealed class FailingOnceScheduler : IScheduler
	{
		private int _calls;

		public TaskCompletionSource FirstRun { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource SecondRun { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		// The first run fails without throwing (most of its events failed): the host backs off.
		public int ConsecutiveFailures => Volatile.Read(ref _calls) == 1 ? 1 : 0;

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
		{
			int call = Interlocked.Increment(ref _calls);
			(call == 1 ? FirstRun : SecondRun).TrySetResult();
			return Task.FromResult(false);
		}

		public void Dispose() { }
	}

	private sealed class ThrowingScheduler(int consecutiveFailures) : IScheduler
	{
		private int _calls;

		public TaskCompletionSource Ran { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource RanTwice { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public int ConsecutiveFailures => consecutiveFailures;

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default)
		{
			int call = Interlocked.Increment(ref _calls);
			(call == 1 ? Ran : RanTwice).TrySetResult();
			throw new InvalidOperationException("run failed");
		}

		public void Dispose() { }
	}

	private sealed class Monitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
	{
		public SchedulerOptions CurrentValue => value;
		public SchedulerOptions Get(string? name) => value;
		public IDisposable? OnChange(Action<SchedulerOptions, string?> listener) => null;
	}
}
