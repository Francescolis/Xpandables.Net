using System.Events.IntegrationEvents;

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
