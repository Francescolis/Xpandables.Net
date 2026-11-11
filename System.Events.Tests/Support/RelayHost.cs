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
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests.Support;

/// <summary>The relay over a SQLite events database: the scheduler, the receiver and one inbox consumer of
/// <see cref="SqliteShipped"/> (<see cref="ShippedProbe"/>).</summary>
internal static class RelayHost
{
	public static ServiceProvider CreateProvider(SqliteEventsDatabase database, Action<IServiceCollection>? configure = null) =>
		database.CreateProvider(configure: services =>
		{
			services.AddLogging();
			services.AddSingleton<ShippedProbe.Seen>();
			services.AddXScheduler();
			services.AddXIntegrationEventReceiver();
			services.AddXIntegrationEventConsumer<SqliteShipped, ShippedProbe>();
			configure?.Invoke(services);
		});

	public static async Task EnqueueAsync(ServiceProvider provider, params IIntegrationEvent[] events)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(events);
	}

	public static Task<bool> RunAsync(ServiceProvider provider) =>
		provider.GetRequiredService<IScheduler>().ScheduleAsync();
}

/// <summary>Records each call with the activity and the correlation it ran under; fails, or enqueues a follow-up event,
/// when <see cref="Seen"/> says so.</summary>
internal sealed class ShippedProbe(ShippedProbe.Seen seen, ICorrelationContextAccessor accessor, IOutboxStore outbox)
	: IEventConsumer<SqliteShipped>, IInboxConsumer
{
	public string Consumer => "shipped-probe";

	public async Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		seen.Calls.Enqueue((@event.EventId, Activity.Current, accessor.Current));
		if (seen.Fail)
		{
			throw new InvalidOperationException("probe failure");
		}

		if (seen.FollowUp && !@event.Reference.StartsWith("follow-up", StringComparison.Ordinal))
		{
			await outbox.EnqueueAsync([new SqliteShipped { Reference = "follow-up" }], cancellationToken).ConfigureAwait(false);
		}
	}

	internal sealed class Seen
	{
		public bool Fail { get; set; }

		public bool FollowUp { get; set; }

		public ConcurrentQueue<(Guid EventId, Activity? Activity, CorrelationContext Context)> Calls { get; } = new();
	}
}
