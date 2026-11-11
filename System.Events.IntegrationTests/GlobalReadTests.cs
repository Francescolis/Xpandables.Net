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
using System.Data.Common;
using System.Diagnostics;
using System.Events.DomainEvents;
using System.Events.IntegrationTests.Support;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>
/// A global read never moves past a row that commits later: a reader sees either nothing or the late row then the early
/// one, never the early one alone (which would skip the late row for good).
/// </summary>
public abstract class GlobalReadTests(EventsFixture fixture)
{
	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task ARowCommittedLate_IsNotSkipped()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		EventPosition start = await EventsFixture.EndAsync(provider);
		Guid slow = Guid.CreateVersion7();
		Guid fast = Guid.CreateVersion7();

		// The slow stream's row is inserted first, and committed last.
		await using AsyncServiceScope slowScope = provider.CreateAsyncScope();
		await using IDataTransaction transaction = await slowScope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.BeginTransactionAsync();
		await slowScope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
			new AppendRequest { StreamId = slow, Events = [Deposit(slow)], ExpectedVersion = -1 });
		await EventsFixture.AppendAsync(provider, fast, expectedVersion: -1);

		// Neither database blocks this read (PostgreSQL, and SQL Server under READ_COMMITTED_SNAPSHOT): it completes while
		// the slow row is still uncommitted, and the low-water mark holds the fast row back.
		Task<List<EnvelopeResult>> early = EventsFixture.ReadAllAsync(provider, start, maxCount: 0);
		List<EnvelopeResult> first;
		try
		{
			first = await early.WaitAsync(TimeSpan.FromSeconds(30));
		}
		catch
		{
			// The rollback releases a read that waits on the slow row, so that it ends before the provider.
			await transaction.DisposeAsync();
			await Task.WhenAny(early);
			throw;
		}

		Assert.DoesNotContain(first, envelope => envelope.StreamId == slow || envelope.StreamId == fast);
		await transaction.CommitAsync();
		List<EnvelopeResult> rest = await EventsFixture.ReadAllAsync(provider, first.Count == 0 ? start : first[^1].Position!.Value, maxCount: 0);

		Guid[] seen = [.. rest.Select(envelope => envelope.StreamId!.Value).Where(id => id == slow || id == fast)];
		Assert.Equal([slow, fast], seen);
	}

	// A stress complement to ARowCommittedLate: random delays commit the appends out of insert order, so a skip shows up
	// often, but not on every run.
	[Fact]
	public async Task ConcurrentAppenders_AreReadWithoutAGap()
	{
		const int Streams = 8;
		const int PerStream = 25;
		await using ServiceProvider provider = Fixture.CreateProvider();
		EventPosition position = await EventsFixture.EndAsync(provider);
		Guid[] ids = [.. Enumerable.Range(0, Streams).Select(_ => Guid.CreateVersion7())];
		using var stop = new CancellationTokenSource();

		// Each append commits after a random delay: commits happen in another order than the inserts.
		Task writers = Task.WhenAll(ids.Select(id => Task.Run(async () =>
		{
			for (int version = 0; version < PerStream; version++)
			{
				stop.Token.ThrowIfCancellationRequested();
				await using AsyncServiceScope scope = provider.CreateAsyncScope();
				await using IDataTransaction transaction = await scope.ServiceProvider
					.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
					.BeginTransactionAsync();
				await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
					new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = version - 1 });
				await Task.Delay(Random.Shared.Next(0, 15));
				await transaction.CommitAsync();
			}
		})));

		var seen = new List<EnvelopeResult>();
		try
		{
			var elapsed = Stopwatch.StartNew();
			while (seen.Count(envelope => ids.Contains(envelope.StreamId!.Value)) < Streams * PerStream)
			{
				// A writer's own failure (a deadlock, a concurrency exception) is the cause: report it, not a skip.
				if (writers.IsFaulted)
				{
					await writers;
				}

				Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(90), "The reader did not see every appended event: a row was skipped.");
				List<EnvelopeResult> page = await EventsFixture.ReadAllAsync(provider, position, maxCount: 50);
				if (page.Count == 0)
				{
					await Task.Delay(10);
					continue;
				}

				seen.AddRange(page);
				position = page[^1].Position!.Value;
			}

			await writers;
		}
		finally
		{
			// On a failure, the writers stop before the provider is disposed.
			await stop.CancelAsync();
			await Task.WhenAny(writers);
		}

		foreach (Guid id in ids)
		{
			Assert.Equal(
				Enumerable.Range(0, PerStream).Select(version => (long?)version),
				seen.Where(envelope => envelope.StreamId == id).Select(envelope => envelope.StreamVersion));
		}
	}

	[Fact]
	public async Task ANamedSubscription_DeadLettersAPoisonEvent_SavesItsCheckpoint_AndHandsOverItsLease()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		string name = $"it-{Guid.CreateVersion7():N}";
		Guid poison = Guid.CreateVersion7();
		var first = new ConcurrentQueue<EventEnvelope>();
		var second = new ConcurrentQueue<EventEnvelope>();
		// Disposed below to hand over; the declaration still disposes it when an assertion fails first.
		await using IAsyncDisposable holder = Subscribe(provider, name, poison, first);

		// The row is created unowned, then leased: the waiter starts once the holder owns it.
		await EventsFixture.WaitUntilAsync(async () => (await InfoAsync(provider, name))?.Owner is not null);
		await using IAsyncDisposable waiter = Subscribe(provider, name, poison, second);

		// The poison event is dead-lettered at its first failure; the next one is delivered and checkpointed.
		await EventsFixture.AppendAsync(provider, poison, expectedVersion: -1);
		Guid healthy = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(provider, healthy, expectedVersion: -1);
		await EventsFixture.WaitUntilAsync(() => first.Count == 1);
		EventPosition last = first.Last().Position;
		await EventsFixture.WaitUntilAsync(async () => (await InfoAsync(provider, name))?.Position == last);
		Assert.Equal(healthy, first.Single().Event.StreamId);
		Assert.Empty(second);
		Assert.Equal(1L, await DeadLettersAsync(name));

		// Disposal releases the lease: the waiting instance takes over after the checkpoint.
		await holder.DisposeAsync();
		Guid later = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(provider, later, expectedVersion: -1);
		await EventsFixture.WaitUntilAsync(() => second.Count == 1);
		Assert.Equal(later, second.Single().Event.StreamId);
		EventSubscriptionInfo info = (await InfoAsync(provider, name))!;
		Assert.Equal(EventSubscriptionStatus.Active, info.Status);
		Assert.NotNull(info.Owner);
		Assert.NotNull(info.LeaseUntil);
	}

	// Starts at the end of the store, dead-letters the events of `poison` at their first failure, and collects the rest.
	private static IAsyncDisposable Subscribe(ServiceProvider provider, string name, Guid poison, ConcurrentQueue<EventEnvelope> received)
	{
		using AsyncServiceScope scope = provider.CreateAsyncScope();
		return scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = name,
			StartFrom = SubscriptionStartFrom.End,
			PollingInterval = TimeSpan.FromMilliseconds(20),
			Options = new SubscriptionOptions { OnError = SubscriptionErrorPolicy.SkipToDeadLetter(1) },
			OnEvent = (envelope, _) =>
			{
				if (envelope.Event.StreamId == poison)
				{
					throw new InvalidOperationException("poison");
				}

				received.Enqueue(envelope);
				return ValueTask.CompletedTask;
			},
		});
	}

	private static async Task<EventSubscriptionInfo?> InfoAsync(ServiceProvider provider, string name)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return (await scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>().ListAsync()).SingleOrDefault(info => info.Name == name);
	}

	private async Task<long> DeadLettersAsync(string name)
	{
		string table = Fixture.DatabaseDialect == SqlDialect.SqlServer
			? "[Event].[EventSubscriptionDeadLetters]"
			: "\"Event\".\"EventSubscriptionDeadLetters\"";
		string column = Fixture.DatabaseDialect == SqlDialect.SqlServer ? "[SubscriptionName]" : "\"SubscriptionName\"";
		await using DbDataSource dataSource = Fixture.OpenDataSource();
		await using DbCommand count = dataSource.CreateCommand($"SELECT COUNT(*) FROM {table} WHERE {column} = @name");
		DbParameter parameter = count.CreateParameter();
		parameter.ParameterName = "name";
		parameter.Value = name;
		count.Parameters.Add(parameter);
		return Convert.ToInt64(await count.ExecuteScalarAsync(), Globalization.CultureInfo.InvariantCulture);
	}

	private static IntegrationDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };
}

public sealed class SqlServerGlobalReadTests(SqlServerSnapshotEventsFixture fixture) : GlobalReadTests(fixture), IClassFixture<SqlServerSnapshotEventsFixture>
{
	[Fact]
	public async Task AGlobalRead_AfterACommittedSnapshotTransaction_OnAPooledConnection_Succeeds()
	{
		// A pooled connection keeps the SNAPSHOT level of its last transaction: an ordinary read on it must not be refused.
		await using (ServiceProvider snapshot = Fixture.CreateProvider())
		await using (AsyncServiceScope scope = snapshot.CreateAsyncScope())
		{
			await using IDataTransaction transaction = await scope.ServiceProvider
				.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
				.BeginTransactionAsync(IsolationLevel.Snapshot);
			_ = await scope.ServiceProvider.GetRequiredService<IEventStore>().StreamExistsAsync(Guid.CreateVersion7());
			await transaction.CommitAsync();
		}

		// The read runs on the pooled connection that kept SNAPSHOT: without it the test would prove nothing.
		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope reader = provider.CreateAsyncScope();
		IDataConnectionScope connection = reader.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.ConnectionScope;
		await connection.EnsureOpenAsync();
		await using (DbCommand level = connection.CreateCommand())
		{
			level.CommandText = "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID";
			Assert.Equal(5, Convert.ToInt32(await level.ExecuteScalarAsync(), Globalization.CultureInfo.InvariantCulture));
		}

		await foreach (EnvelopeResult _ in reader.ServiceProvider.GetRequiredService<IEventStore>()
			.ReadAllStreamsAsync(new ReadAllStreamsRequest { After = EventPosition.Start, MaxCount = 1 }))
		{
		}
	}

	[Fact]
	public async Task AGlobalRead_InASnapshotTransaction_IsRefused()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await using IDataTransaction transaction = await scope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.BeginTransactionAsync(IsolationLevel.Snapshot);

		Exception thrown = await Record.ExceptionAsync(async () =>
		{
			await foreach (EnvelopeResult _ in scope.ServiceProvider.GetRequiredService<IEventStore>()
				.ReadAllStreamsAsync(new ReadAllStreamsRequest { After = EventPosition.Start, MaxCount = 1 }))
			{
			}
		});

		SqlException refused = Assert.IsType<SqlException>(thrown is SqlException ? thrown : thrown?.InnerException);
		Assert.Equal(50000, refused.Number);
	}
}

public sealed class PostgreSqlGlobalReadTests(PostgreSqlEventsFixture fixture) : GlobalReadTests(fixture), IClassFixture<PostgreSqlEventsFixture>;
