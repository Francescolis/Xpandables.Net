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
using System.Data;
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
		IDataTransaction transaction = await slowScope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.BeginTransactionAsync();
		await slowScope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
			new AppendRequest { StreamId = slow, Events = [Deposit(slow)], ExpectedVersion = -1 });
		await EventsFixture.AppendAsync(provider, fast, expectedVersion: -1);

		// PostgreSQL returns at once, without the fast row; SQL Server's locking read may wait for the commit.
		Task<List<EnvelopeResult>> early = EventsFixture.ReadAllAsync(provider, start, maxCount: 0);
		await Task.WhenAny(early, Task.Delay(500));
		await transaction.CommitAsync();
		await transaction.DisposeAsync();
		List<EnvelopeResult> first = await early;
		List<EnvelopeResult> rest = await EventsFixture.ReadAllAsync(provider, first.Count == 0 ? start : first[^1].Position!.Value, maxCount: 0);

		Guid[] seen = [.. first.Concat(rest).Select(envelope => envelope.StreamId!.Value).Where(id => id == slow || id == fast)];
		Assert.Equal([slow, fast], seen);
	}

	[Fact]
	public async Task ConcurrentAppenders_AreReadWithoutAGap()
	{
		const int Streams = 8;
		const int PerStream = 25;
		await using ServiceProvider provider = Fixture.CreateProvider();
		EventPosition position = await EventsFixture.EndAsync(provider);
		Guid[] ids = [.. Enumerable.Range(0, Streams).Select(_ => Guid.CreateVersion7())];

		// Each append commits after a random delay: commits happen in another order than the inserts.
		Task writers = Task.WhenAll(ids.Select(id => Task.Run(async () =>
		{
			for (int version = 0; version < PerStream; version++)
			{
				await using AsyncServiceScope scope = provider.CreateAsyncScope();
				IDataTransaction transaction = await scope.ServiceProvider
					.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
					.BeginTransactionAsync();
				await using (transaction)
				{
					await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
						new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = version - 1 });
					await Task.Delay(Random.Shared.Next(0, 15));
					await transaction.CommitAsync();
				}
			}
		})));

		var seen = new List<EnvelopeResult>();
		var elapsed = Stopwatch.StartNew();
		while (seen.Count(envelope => ids.Contains(envelope.StreamId!.Value)) < Streams * PerStream)
		{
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
		foreach (Guid id in ids)
		{
			Assert.Equal(
				Enumerable.Range(0, PerStream).Select(version => (long?)version),
				seen.Where(envelope => envelope.StreamId == id).Select(envelope => envelope.StreamVersion));
		}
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

		await using ServiceProvider provider = Fixture.CreateProvider();
		_ = await EventsFixture.ReadAllAsync(provider, EventPosition.Start, maxCount: 1);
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
