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
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>G6: every consumer the receiver runs goes through the inbox, so a redelivery runs only those that did not complete.</summary>
public sealed class IntegrationConsumerInboxTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Redelivery_RunsOnlyTheConsumerThatFailed()
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services => services
			.AddSingleton(runs)
			.AddLogging()
			.AddXEventPublisher()
			.AddXIntegrationEventConsumer<SqliteShipped, NamedShippedConsumer>()
			.AddXIntegrationEventConsumer<SqliteShipped, FlakyShippedConsumer>());
		IIntegrationEventReceiver receiver = provider.GetRequiredService<IIntegrationEventReceiver>();
		IntegrationEventEnvelope envelope = TestEnvelopes.Serialized(new SqliteShipped { Reference = "redelivered" });

		await Assert.ThrowsAsync<InvalidOperationException>(() => receiver.ReceiveAsync(envelope));
		await _database.ShiftInboxAsync(TimeSpan.FromHours(1));   // the failed receipt's retry is due (on either clock: G.7b moves the inbox to the database's)
		await receiver.ReceiveAsync(envelope);

		Assert.Equal(1, runs.Of("named"));
		Assert.Equal(2, runs.Of("flaky"));
	}

	[Fact]
	public void AConsumerWithoutIInboxConsumer_IsWrappedInTheInbox()
	{
		var services = new ServiceCollection();
		services.AddXIntegrationEventConsumer<SqliteShipped, FlakyShippedConsumer>();

		ServiceDescriptor consumer = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumer<SqliteShipped>));
		Assert.Equal(typeof(InboxEventConsumerBehavior<SqliteShipped, FlakyShippedConsumer>), consumer.ImplementationType);
		Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IIntegrationEventReceiver));
	}
}

public sealed class ConsumerRuns
{
	private readonly ConcurrentDictionary<string, int> _runs = new(StringComparer.Ordinal);

	public int Add(string consumer) => _runs.AddOrUpdate(consumer, 1, static (_, count) => count + 1);

	public int Of(string consumer) => _runs.GetValueOrDefault(consumer);
}

public sealed class NamedShippedConsumer(ConsumerRuns runs) : IEventConsumer<SqliteShipped>, IInboxConsumer
{
	public string Consumer => "named";

	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		runs.Add("named");
		return Task.CompletedTask;
	}
}

public sealed class FlakyShippedConsumer(ConsumerRuns runs) : IEventConsumer<SqliteShipped>
{
	// Fails its first run only.
	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default) =>
		runs.Add("flaky") == 1 ? throw new InvalidOperationException("flaky failed") : Task.CompletedTask;
}
