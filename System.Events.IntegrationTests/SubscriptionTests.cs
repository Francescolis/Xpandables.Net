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
using System.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationTests.Support;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.IntegrationTests.Support.EventsFixture;

namespace System.Events.IntegrationTests;

/// <summary>Two instances of one named subscription, each with its own service provider (its own connections): one
/// delivers, the other takes over from the checkpoint; a lease left by a crashed instance expires on database time.</summary>
public abstract class SubscriptionTests(EventsFixture fixture)
{
	private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task TwoInstances_OneDelivers_TheOtherTakesOverFromTheCheckpoint()
	{
		string name = $"orders-{Guid.CreateVersion7():N}";
		await using ServiceProvider one = Fixture.CreateProvider();
		await using ServiceProvider two = Fixture.CreateProvider();
		var first = new ConcurrentQueue<EventEnvelope>();
		var second = new ConcurrentQueue<EventEnvelope>();
		Guid stream = Guid.CreateVersion7();

		await using IAsyncDisposable holder = Subscribe(one, name, first);
		await WaitUntilAsync(async () => (await InfoAsync(one, name))?.Owner is not null);
		await AppendAsync(one, stream, expectedVersion: -1, count: 2);
		await WaitUntilAsync(() => Ours(first, stream) == 2);

		await using IAsyncDisposable waiter = Subscribe(two, name, second);
		await AppendAsync(one, stream, expectedVersion: 1, count: 2);
		await WaitUntilAsync(() => Ours(first, stream) == 4);
		await Task.Delay(500);
		Assert.Equal(0, Ours(second, stream));
		EventPosition last = first.Last().Position;
		await WaitUntilAsync(async () => (await InfoAsync(one, name))?.Position == last);
		await holder.DisposeAsync();

		// A sentinel appended last arrives after any re-delivery (commit order): once it is there, nothing else is coming.
		await AppendAsync(one, stream, expectedVersion: 3, count: 2);
		Guid sentinel = Guid.CreateVersion7();
		await AppendAsync(one, sentinel, expectedVersion: -1);
		await WaitUntilAsync(() => Ours(second, sentinel) == 1);
		Assert.Equal(
			[4L, 5L],
			second.Where(envelope => envelope.Event.StreamId == stream).Select(envelope => envelope.Event.StreamVersion));
	}

	[Fact]
	public async Task Lease_LeftByACrashedInstance_ExpiresOnDatabaseTime()
	{
		string name = $"ghost-{Guid.CreateVersion7():N}";

		// The store's clock runs an hour behind: a lease compared with it would never expire within the test.
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton<TimeProvider>(new ShiftedClock(TimeSpan.FromHours(-1))));
		EventPosition end = await EndAsync(provider);
		await Fixture.ExecuteAsync(GhostLease(Fixture.DatabaseDialect, name, end, seconds: 5));
		var received = new ConcurrentQueue<EventEnvelope>();
		Guid stream = Guid.CreateVersion7();

		await using IAsyncDisposable subscription = Subscribe(provider, name, received);
		await AppendAsync(provider, stream, expectedVersion: -1);
		await Task.Delay(1500);
		Assert.Equal(0, Ours(received, stream));

		await WaitUntilAsync(() => Ours(received, stream) == 1, seconds: 20);
		Assert.NotEqual("ghost", (await InfoAsync(provider, name))!.Owner);
	}

	private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
	}

	private static IAsyncDisposable Subscribe(ServiceProvider provider, string name, ConcurrentQueue<EventEnvelope> received)
	{
		using AsyncServiceScope scope = provider.CreateAsyncScope();
		return scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = name,
			StartFrom = SubscriptionStartFrom.End,
			PollingInterval = Poll,
			Options = new SubscriptionOptions { LeaseDuration = TimeSpan.FromSeconds(5) },
			OnEvent = (envelope, _) => { received.Enqueue(envelope); return ValueTask.CompletedTask; },
		});
	}

	private static int Ours(ConcurrentQueue<EventEnvelope> received, Guid stream) =>
		received.Count(envelope => envelope.Event.StreamId == stream);

	private static async Task<EventSubscriptionInfo?> InfoAsync(ServiceProvider provider, string name)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return (await scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>().ListAsync())
			.SingleOrDefault(info => info.Name == name);
	}

	// A row as a crashed instance leaves it: owned, its lease running until database now + the given seconds.
	private static string GhostLease(SqlDialect dialect, string name, EventPosition position, int seconds) => dialect == SqlDialect.SqlServer
		? $"""
		  INSERT INTO [Event].[EventSubscriptions] ([Name], [Position], [Owner], [LeaseUntil], [Status], [Failures], [UpdatedOn])
		  VALUES ('{name}', '{position}', 'ghost', DATEADD(second, {seconds}, SYSUTCDATETIME()), 'ACTIVE', 0, SYSUTCDATETIME());
		  """
		: $"""
		  INSERT INTO "Event"."EventSubscriptions" ("Name", "Position", "Owner", "LeaseUntil", "Status", "Failures", "UpdatedOn")
		  VALUES ('{name}', '{position}', 'ghost', now() + interval '{seconds} seconds', 'ACTIVE', 0, now());
		  """;
}

public sealed class SqlServerSubscriptionTests(SqlServerEventsFixture fixture) : SubscriptionTests(fixture), IClassFixture<SqlServerEventsFixture>;

public sealed class PostgreSqlSubscriptionTests(PostgreSqlEventsFixture fixture) : SubscriptionTests(fixture), IClassFixture<PostgreSqlEventsFixture>;
