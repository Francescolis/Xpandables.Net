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
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Events.Tests;

/// <summary>H4: a per-event failure is logged in a scope carrying the event's correlation id, id and name.</summary>
public sealed class EventLogScopeTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();
	private readonly ScopeCapturingLoggerProvider _logs = new();

	public void Dispose() => _database.Dispose();

	private bool LoggedInScope(Guid eventId, string correlationId, string eventName) => _logs.Entries.Any(entry =>
		entry.Level >= LogLevel.Warning
		&& Equals(entry.Scope.GetValueOrDefault("CorrelationId"), correlationId)
		&& Equals(entry.Scope.GetValueOrDefault("EventId"), eventId)
		&& Equals(entry.Scope.GetValueOrDefault("EventName"), eventName));

	[Fact]
	public async Task Relay_ADeliveryFailure_IsLoggedInTheEventsScope()
	{
		await using ServiceProvider provider = RelayHost.CreateProvider(_database,
			services => services.AddLogging(logging => logging.AddProvider(_logs)));
		provider.GetRequiredService<ShippedProbe.Seen>().Fail = true;
		var shipped = new SqliteShipped { Reference = "L-1", CorrelationId = "corr-h4" };
		await RelayHost.EnqueueAsync(provider, shipped);

		await RelayHost.RunAsync(provider);

		Assert.True(LoggedInScope(shipped.EventId, "corr-h4", nameof(SqliteShipped)));
	}

	[Fact]
	public async Task Subscription_ACallbackFailure_IsLoggedInTheEventsScope()
	{
		await using ServiceProvider provider = _database.CreateProvider(
			configure: services => services.AddLogging(logging => logging.AddProvider(_logs)));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid streamId = Guid.CreateVersion7();
		var deposited = new SqliteDeposited { StreamId = streamId, Amount = 1m, CorrelationId = "corr-sub-h4" };
		await store.AppendToStreamAsync(new AppendRequest { StreamId = streamId, Events = [deposited], ExpectedVersion = -1 });

		await using (store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = $"failing-{streamId:N}",
			StartFrom = SubscriptionStartFrom.Beginning,
			PollingInterval = TimeSpan.FromMilliseconds(20),
			OnEvent = (envelope, _) => envelope.Event.EventId == deposited.EventId
				? throw new InvalidOperationException("callback failure")
				: ValueTask.CompletedTask,
		}))
		{
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			while (!LoggedInScope(deposited.EventId, "corr-sub-h4", nameof(SqliteDeposited)))
			{
				await Task.Delay(20, timeout.Token);
			}
		}
	}
}
