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
/// Guards the scheduler's connection-safety contract: while a batch is being published, the batch's
/// DI scope must be the ambient <see cref="RequestScopeAccessor"/> provider, so consumers — and any
/// per-resolution repositories they depend on — resolve from that scope and are disposed when it
/// ends, instead of leaking from the root provider.
/// </summary>
public sealed class SchedulerAmbientScopeTests
{
	[Fact]
	public async Task ScheduleAsync_Publishes_With_Batch_Scope_As_Ambient_Provider()
	{
		var tracker = new DisposalTracker();
		var receiver = new AmbientCapturingReceiver();

		using Scheduler scheduler = CreateScheduler(tracker, receiver, eventCount: 1);

		await scheduler.ScheduleAsync();

		// The receiver observes the batch scope as its ambient provider, so consumers do not resolve from the root.
		Assert.True(receiver.AmbientProviderWasPresent);
	}

	[Fact]
	public async Task ScheduleAsync_Disposes_Consumer_Scoped_Services_After_Each_Batch()
	{
		var tracker = new DisposalTracker();
		var receiver = new AmbientCapturingReceiver();

		using Scheduler scheduler = CreateScheduler(tracker, receiver, eventCount: 3);

		await scheduler.ScheduleAsync();

		// Each published event resolved a scoped service from the ambient (batch) scope; every one of
		// them must have been disposed once the batch scope ended. A leak would leave these alive.
		Assert.True(tracker.Created > 0, "Expected the receiver to resolve at least one scoped service.");
		Assert.Equal(tracker.Created, tracker.Disposed);
	}

	private static Scheduler CreateScheduler(DisposalTracker tracker, AmbientCapturingReceiver receiver, int eventCount)
	{
		ServiceCollection services = new();
		services.AddSingleton(tracker);
		services.AddScoped<ScopedTrackedService>();
		services.AddSingleton<IIntegrationEventReceiver>(receiver);
		services.AddSingleton<IOutboxStore>(new SeededOutboxStore(eventCount));

		// ValidateScopes makes resolving a scoped service from the root provider throw. This is what
		// turns "the ambient scope was not set" into a hard failure rather than a silent leak, so the
		// test genuinely pins the fix.
		ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
		{
			ValidateScopes = true
		});

		return new Scheduler(
			provider.GetRequiredService<IServiceScopeFactory>(),
			new StaticOptionsMonitor(new SchedulerOptions { BatchSize = 16, MaxConcurrentProcessors = 1 }),
			NullLogger<Scheduler>.Instance);
	}

	private sealed class StaticOptionsMonitor(SchedulerOptions value) : IOptionsMonitor<SchedulerOptions>
	{
		public SchedulerOptions CurrentValue => value;
		public SchedulerOptions Get(string? name) => value;
		public IDisposable? OnChange(Action<SchedulerOptions, string?> listener) => null;
	}

	/// <summary>
	/// Stands in for a user event consumer: on receive it resolves a scoped service from the ambient
	/// provider, exactly as <c>EventConsumerWrapper</c> resolves consumers.
	/// </summary>
	private sealed class AmbientCapturingReceiver : IIntegrationEventReceiver
	{
		private int _ambientPresent;

		public bool AmbientProviderWasPresent => Volatile.Read(ref _ambientPresent) == 1;

		public Task ReceiveAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			IServiceProvider? ambient = RequestScopeAccessor.Current;
			if (ambient is not null)
			{
				Volatile.Write(ref _ambientPresent, 1);

				// Resolve a scoped service from the ambient scope. Under ValidateScopes this throws if
				// the ambient provider is the root — proving the scheduler bound the batch scope.
				_ = ambient.GetRequiredService<ScopedTrackedService>();
			}

			return Task.CompletedTask;
		}
	}

	private sealed class ScopedTrackedService : IDisposable
	{
		private readonly DisposalTracker _tracker;

		public ScopedTrackedService(DisposalTracker tracker)
		{
			_tracker = tracker;
			tracker.OnCreated();
		}

		public void Dispose() => _tracker.OnDisposed();
	}

	private sealed class DisposalTracker
	{
		private int _created;
		private int _disposed;

		public int Created => Volatile.Read(ref _created);
		public int Disposed => Volatile.Read(ref _disposed);

		public void OnCreated() => Interlocked.Increment(ref _created);
		public void OnDisposed() => Interlocked.Increment(ref _disposed);
	}

	private sealed class SeededOutboxStore(int eventCount) : IOutboxStore
	{
		private readonly List<IntegrationEventEnvelope> _pending =
			[.. Enumerable.Range(0, eventCount).Select(_ => TestEnvelopes.Of(new SchedulerTestEvent()))];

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
