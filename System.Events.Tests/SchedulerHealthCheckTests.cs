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
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>
/// Covers the health check backing <see cref="SchedulerOptions.EnableHealthChecks"/>.
/// </summary>
/// <remarks>
/// A scheduler that has stopped delivering integration events is invisible from outside the process — it stays up and keeps serving requests — so this is the signal
/// that surfaces it.
/// </remarks>
public sealed class SchedulerHealthCheckTests
{
    private static async Task<HealthCheckResult> CheckAsync(int failures, Action<SchedulerOptions>? configure = null)
    {
        var options = new SchedulerOptions();
        configure?.Invoke(options);

        var check = new SchedulerHealthCheck(new StubScheduler(failures), new StaticMonitor(options));

        return await check.CheckHealthAsync(new HealthCheckContext());
    }

    [Fact]
    public async Task NoFailures_IsHealthy()
    {
        HealthCheckResult result = await CheckAsync(0);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task SomeFailures_IsDegraded()
    {
        HealthCheckResult result = await CheckAsync(1, o => o.UnhealthyAfterConsecutiveFailures = 3);

        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    [Fact]
    public async Task FailuresPastTheThreshold_IsUnhealthy()
    {
        HealthCheckResult result = await CheckAsync(5, o => o.UnhealthyAfterConsecutiveFailures = 3);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public async Task ThresholdIsConfigurable()
    {
        HealthCheckResult lenient = await CheckAsync(5, o => o.UnhealthyAfterConsecutiveFailures = 10);

        Assert.Equal(HealthStatus.Degraded, lenient.Status);
    }

    [Fact]
    public async Task Disabled_AlwaysReportsHealthy()
    {
        // Registered but switched off through configuration: scheduler state must not affect readiness.
        HealthCheckResult result = await CheckAsync(100, o => o.EnableHealthChecks = false);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task DisabledScheduler_IsHealthy()
    {
        HealthCheckResult result = await CheckAsync(100, o => o.IsEventSchedulerEnabled = false);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task Result_CarriesTheFailureCount()
    {
        HealthCheckResult result = await CheckAsync(4, o => o.UnhealthyAfterConsecutiveFailures = 3);

        Assert.Equal(4, Assert.Contains("consecutiveFailures", result.Data));
    }

    [Fact]
    public async Task ParkedEvents_ReportDegraded_WhenRunsAreHealthy()
    {
        await using ServiceProvider provider = new ServiceCollection().AddScoped<IOutboxStore>(_ => new ParkedOutbox(2)).BuildServiceProvider();
        var check = new SchedulerHealthCheck(new StubScheduler(0), new StaticMonitor(new SchedulerOptions()), provider.GetRequiredService<IServiceScopeFactory>());

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal(2L, result.Data["parkedEvents"]);
    }

    [Fact]
    public async Task NoParkedEvent_StaysHealthy()
    {
        await using ServiceProvider provider = new ServiceCollection().AddScoped<IOutboxStore>(_ => new ParkedOutbox(0)).BuildServiceProvider();
        var check = new SchedulerHealthCheck(new StubScheduler(0), new StaticMonitor(new SchedulerOptions()), provider.GetRequiredService<IServiceScopeFactory>());

        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
    }

    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact] // G8: an event pending longer than MaxPendingAge degrades the health
    public async Task OldPendingEvent_ReportsDegraded()
    {
        HealthCheckResult result = await CheckOutboxAsync(new ParkedOutbox(0) { OldestPendingDueOn = Now.AddMinutes(-10) });

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal(600d, result.Data["oldestPendingAgeSeconds"]);
    }

    [Fact]
    public async Task RecentPendingEvent_StaysHealthy()
    {
        HealthCheckResult result = await CheckOutboxAsync(new ParkedOutbox(0) { OldestPendingDueOn = Now.AddMinutes(-1) });

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact] // G8: a faulted all-streams subscription degrades the health
    public async Task FaultedSubscription_ReportsDegraded()
    {
        HealthCheckResult result = await CheckOutboxAsync(new ParkedOutbox(0), new FaultedSubscriptions("orders-projection"));

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal("orders-projection", result.Data["faultedSubscriptions"]);
    }

    [Fact] // a subscription store that cannot be read is reported as such, not as the outbox
    public async Task UnreadableSubscriptions_ReportDegraded_NamingTheSubscriptions()
    {
        HealthCheckResult result = await CheckOutboxAsync(new ParkedOutbox(0), new FaultedSubscriptions(name: null));

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal("The event subscriptions could not be read.", result.Description);
    }

    private static async Task<HealthCheckResult> CheckOutboxAsync(ParkedOutbox outbox, IEventSubscriptionStore? subscriptions = null)
    {
        ServiceCollection services = new();
        services.AddScoped<IOutboxStore>(_ => outbox);
        if (subscriptions is not null)
        {
            services.AddScoped(_ => subscriptions);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        var check = new SchedulerHealthCheck(new StubScheduler(0), new StaticMonitor(new SchedulerOptions()),
            provider.GetRequiredService<IServiceScopeFactory>(), timeProvider: new FakeTimeProvider(Now));
        return await check.CheckHealthAsync(new HealthCheckContext());
    }

    // Lists a healthy and a faulted subscription; without a name, it cannot read its rows.
    private sealed class FaultedSubscriptions(string? name) : IEventSubscriptionStore
    {
        public Task<IReadOnlyList<EventSubscriptionInfo>> ListAsync(CancellationToken cancellationToken = default) =>
            name is null
                ? throw new InvalidOperationException("unreadable row")
                : Task.FromResult<IReadOnlyList<EventSubscriptionInfo>>(
                [
                    new EventSubscriptionInfo("healthy-projection", EventPosition.Start, EventSubscriptionStatus.Active, null, null, 0, null, Now.UtcDateTime),
                    new EventSubscriptionInfo(name, EventPosition.Start, EventSubscriptionStatus.Faulted, null, null, 10, "boom", Now.UtcDateTime),
                ]);

        public Task<bool> ResetPositionAsync(string name, EventPosition position, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> ResumeAsync(string name, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ParkedOutbox(long parked) : IOutboxStore
    {
        public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(parked);
        public Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public DateTimeOffset? OldestPendingDueOn { get; init; }
        public Task<DateTimeOffset?> GetOldestPendingDueOnAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(OldestPendingDueOn);
        public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubScheduler(int failures) : IScheduler
    {
        public int ConsecutiveFailures => failures;
        public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default) => Task.FromResult(false);
        public void Dispose() { }
    }

    private sealed class StaticMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
    {
        public SchedulerOptions CurrentValue => value;
        public SchedulerOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SchedulerOptions, string?> listener) => null;
    }
}
