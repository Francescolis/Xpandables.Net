using System.Events.IntegrationEvents;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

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

	private sealed class BacklogScheduler(int fullBatches) : IScheduler
	{
		private int _calls;

		public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public int ConsecutiveFailures => 0;

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default)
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

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default)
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

		public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default)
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
