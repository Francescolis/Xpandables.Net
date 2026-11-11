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
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace System.Events.Tests;

/// <summary>
/// Covers the scheduler settings that were declared but never took effect.
/// </summary>
/// <remarks>
/// <c>MaxConcurrentProcessors</c> sized a semaphore that was created, resized on options change and
/// disposed — but never waited on — so batches fanned out without any bound and the setting read as a
/// safety limit that did not exist. <c>MaxSchedulerRetries</c> was read by nothing at all, leaving a
/// permanently failing event to be re-selected forever.
/// </remarks>
public sealed class SchedulerConcurrencyTests
{
    [Fact]
    public async Task MaxConcurrentProcessors_BoundsTheFanOut()
    {
        var receiver = new ConcurrencyTrackingReceiver();
        var outbox = new SeededOutboxStore(eventCount: 64);

        using Scheduler scheduler = CreateScheduler(
            receiver,
            outbox,
            options =>
            {
                options.MaxConcurrentProcessors = 2;
                options.BatchSize = 64;
            });

        await scheduler.ScheduleAsync();

        Assert.True(
            receiver.PeakConcurrency <= 2,
            $"Peak concurrency was {receiver.PeakConcurrency}, expected at most 2.");
    }

    [Fact]
    public async Task MaxConcurrentProcessors_HigherLimitAllowsMoreParallelism()
    {
        var receiver = new ConcurrencyTrackingReceiver();
        var outbox = new SeededOutboxStore(eventCount: 64);

        using Scheduler scheduler = CreateScheduler(
            receiver,
            outbox,
            options =>
            {
                options.MaxConcurrentProcessors = 8;
                options.BatchSize = 64;
            });

        await scheduler.ScheduleAsync();

        // Pins that the limiter bounds rather than serialises: a limit of 8 must not behave like 1.
        Assert.True(
            receiver.PeakConcurrency > 1,
            $"Peak concurrency was {receiver.PeakConcurrency}, expected more than 1.");
    }

    [Fact]
    public async Task MaxSchedulerRetries_IsPassedToTheOutbox()
    {
        var receiver = new ConcurrencyTrackingReceiver();
        var outbox = new SeededOutboxStore(eventCount: 1);

        using Scheduler scheduler = CreateScheduler(
            receiver,
            outbox,
            options => options.MaxSchedulerRetries = 7);

        await scheduler.ScheduleAsync();

        // Nothing read this setting, so an event that kept failing was retried without limit.
        Assert.Equal(7, outbox.LastMaxAttempts);
    }

    [Fact]
    public async Task DisabledScheduler_DoesNotDequeue()
    {
        var receiver = new ConcurrencyTrackingReceiver();
        var outbox = new SeededOutboxStore(eventCount: 4);

        using Scheduler scheduler = CreateScheduler(
            receiver,
            outbox,
            options => options.IsEventSchedulerEnabled = false);

        await scheduler.ScheduleAsync();

        Assert.Equal(0, outbox.DequeueCallCount);
    }

    private static Scheduler CreateScheduler(
        IIntegrationEventReceiver receiver,
        IOutboxStore outbox,
        Action<SchedulerOptions> configure)
    {
        ServiceCollection services = new();
        services.AddSingleton(receiver);
        services.AddSingleton(outbox);

        ServiceProvider provider = services.BuildServiceProvider();

        var options = new SchedulerOptions();
        configure(options);

        return new Scheduler(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StaticOptionsMonitor(options),
            NullLogger<Scheduler>.Instance);
    }

    private sealed class StaticOptionsMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
    {
        public SchedulerOptions CurrentValue => value;
        public SchedulerOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SchedulerOptions, string?> listener) => null;
    }

    private sealed class ConcurrencyTrackingReceiver : IIntegrationEventReceiver
    {
        private int _current;
        private int _peak;

        public int PeakConcurrency => Volatile.Read(ref _peak);

        public async Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
        {
            int now = Interlocked.Increment(ref _current);

            int observed;
            while (now > (observed = Volatile.Read(ref _peak)))
            {
                _ = Interlocked.CompareExchange(ref _peak, now, observed);
            }

            try
            {
                // Long enough that unbounded fan-out would overlap visibly.
                await Task.Delay(25, cancellationToken);
            }
            finally
            {
                _ = Interlocked.Decrement(ref _current);
            }
        }
    }

    private sealed class SeededOutboxStore(int eventCount) : IOutboxStore
    {
        private readonly List<IntegrationEventEnvelope> _pending =
            [.. Enumerable.Range(0, eventCount).Select(_ => TestEnvelopes.Of(new SchedulerTestEvent()))];

        public int DequeueCallCount { get; private set; }
        public int? LastMaxAttempts { get; private set; }

        public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
        public Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);

        public Task<OutboxClaim> ClaimAsync(
            int maxEvents,
            TimeSpan lease,
            int? maxAttempts = null,
            CancellationToken cancellationToken = default)
        {
            DequeueCallCount++;
            LastMaxAttempts = maxAttempts;

            IntegrationEventEnvelope[] claimed = [.. _pending.Take(maxEvents)];
            _pending.RemoveRange(0, claimed.Length);

            return Task.FromResult(new OutboxClaim(Guid.NewGuid(), claimed));
        }

        public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<Guid>>([.. failures.Select(static failure => failure.EventId)]);
    }

    private sealed record SchedulerTestEvent : IntegrationEvent;
}
