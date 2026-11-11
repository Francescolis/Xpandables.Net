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
using System.Events.DomainEvents;
using System.Events.IntegrationTests.Support;
using System.Transactions;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>A delete at an expected version and an append race for the stream's next version: the unique index lets one
/// of them win, and a lost delete deletes nothing.</summary>
public abstract class DeleteTests(EventsFixture fixture)
{
	protected EventsFixture Fixture { get; } = fixture;

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Delete_RacedByAnAppend_ThrowsAndDeletesNothing(bool hardDelete)
	{
		var hook = new CommandHook();
		await using ServiceProvider deleting = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider appending = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(appending, id, expectedVersion: -1, count: 2);

		// Just before the delete's first write (the claim of version 2), another connection appends version 2.
		hook.Once(
			context => CommandHook.IsInsertInto(context, "EventDomain") || IsDeleteFrom(context, "EventDomain"),
			() => EventsFixture.AppendAsync(appending, id, expectedVersion: 1, count: 1));

		await using (AsyncServiceScope scope = deleting.CreateAsyncScope())
		{
			EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
				scope.ServiceProvider.GetRequiredService<IEventStore>()
					.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = hardDelete, ExpectedVersion = 1 }));
			Assert.Equal(2L, conflict.ActualVersion);
		}

		// Nothing was deleted, and the delete left no tombstone: the three events read back.
		await using AsyncServiceScope reader = appending.CreateAsyncScope();
		IEventStore store = reader.ServiceProvider.GetRequiredService<IEventStore>();
		Assert.True(await store.StreamExistsAsync(id));
		Assert.Equal(2, await store.GetStreamVersionAsync(id));
		Assert.Equal(new long[] { 0, 1, 2 }, await VersionsAsync(store, id));
	}

	[Fact] // two soft deletes without an expected version: the stream ends deleted either way, so the loser does nothing
	public async Task SoftDelete_RacedByAnotherSoftDelete_DoesNothing()
	{
		var hook = new CommandHook();
		await using ServiceProvider deleting = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider other = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(other, id, expectedVersion: -1, count: 2);

		// Just before the delete's tombstone, another connection soft-deletes the stream.
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), () => DeleteAsync(other, id, hardDelete: false, expectedVersion: null));

		await DeleteAsync(deleting, id, hardDelete: false, expectedVersion: null);

		await using AsyncServiceScope reader = other.CreateAsyncScope();
		IEventStore store = reader.ServiceProvider.GetRequiredService<IEventStore>();
		Assert.False(await store.StreamExistsAsync(id));
		Assert.Equal(-1, await store.GetStreamVersionAsync(id));
	}

	[Fact] // a soft-deleted stream reports -1, the version a retry would be checked against
	public async Task HardDelete_LosingToASoftDelete_ReportsVersionMinusOne()
	{
		var hook = new CommandHook();
		await using ServiceProvider deleting = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider other = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(other, id, expectedVersion: -1, count: 2);

		// Just before the hard delete's claim of version 2, another connection soft-deletes the stream (its tombstone at 2).
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), () => DeleteAsync(other, id, hardDelete: false, expectedVersion: null));

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			DeleteAsync(deleting, id, hardDelete: true, expectedVersion: 1));

		Assert.Equal((1L, (long?)-1L), (conflict.ExpectedVersion, conflict.ActualVersion));
	}

	[Fact] // the head row the claim copies went away (a hard delete): the request's expected version is reported
	public async Task HardDelete_AtMinusOne_WhoseHeadVanishes_ReportsTheExpectedVersion()
	{
		var hook = new CommandHook();
		await using ServiceProvider deleting = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider other = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(other, id, expectedVersion: -1, count: 2);
		await DeleteAsync(other, id, hardDelete: false, expectedVersion: null);

		// Just before the claim (it copies the tombstone at 2), another connection purges the stream.
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), () => DeleteAsync(other, id, hardDelete: true, expectedVersion: null));

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			DeleteAsync(deleting, id, hardDelete: true, expectedVersion: -1));

		Assert.Equal(-1L, conflict.ExpectedVersion);
	}

	// An ambient transaction takes no savepoint, and PostgreSQL ends it at the unique violation: the lost race is still
	// the concurrency exception, not the error of a re-read in an aborted transaction.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LostRace_InsideATransactionScope_ThrowsTheConcurrencyException(bool delete)
	{
		var hook = new CommandHook();
		await using ServiceProvider racing = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider other = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(other, id, expectedVersion: -1, count: 2);

		// Just before the write of version 2, another connection, outside the ambient transaction, appends it.
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), async () =>
		{
			using var suppressed = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
			await EventsFixture.AppendAsync(other, id, expectedVersion: 1, count: 1);
		});

		// READ COMMITTED: under the default SERIALIZABLE, the head read would block the other connection's append.
		using (new TransactionScope(
			TransactionScopeOption.Required,
			new TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted },
			TransactionScopeAsyncFlowOption.Enabled))
		{
			EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() => delete
				? DeleteAsync(racing, id, hardDelete: false, expectedVersion: 1)
				: EventsFixture.AppendAsync(racing, id, expectedVersion: 1));
			Assert.Equal(1L, conflict.ExpectedVersion);
		}

		await using AsyncServiceScope reader = other.CreateAsyncScope();
		Assert.Equal(2, await reader.ServiceProvider.GetRequiredService<IEventStore>().GetStreamVersionAsync(id));
	}

	protected static async Task DeleteAsync(ServiceProvider provider, Guid id, bool hardDelete, long? expectedVersion)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>()
			.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = hardDelete, ExpectedVersion = expectedVersion });
	}

	protected static async Task<long[]> VersionsAsync(IEventStore store, Guid id)
	{
		List<long> versions = [];
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = 0, MaxCount = 0 }))
		{
			versions.Add(envelope.StreamVersion!.Value);
		}

		return [.. versions];
	}

	private static bool IsDeleteFrom(DataCommandContext context, string table) =>
		context.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
		&& context.CommandText.Contains(table, StringComparison.Ordinal);
}

public sealed class SqlServerDeleteTests(SqlServerEventsFixture fixture) : DeleteTests(fixture), IClassFixture<SqlServerEventsFixture>;

public sealed class PostgreSqlDeleteTests(PostgreSqlEventsFixture fixture) : DeleteTests(fixture), IClassFixture<PostgreSqlEventsFixture>
{
	// PostgreSQL only: a delete does not wait on rows another transaction inserted and has not committed, so the hard
	// delete below passes the soft delete's tombstone (SQL Server would block on it).
	[Fact]
	public async Task SoftDelete_WhoseEventsAHardDeleteRemoved_ThrowsAndLeavesNoTombstone()
	{
		var hook = new CommandHook();
		await using ServiceProvider deleting = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider other = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(other, id, expectedVersion: -1, count: 2);

		// After the tombstone, just before the events are marked deleted, another connection purges the stream.
		hook.Once(context => CommandHook.IsUpdateOf(context, "EventDomain"), () => DeleteAsync(other, id, hardDelete: true, expectedVersion: null));

		await Assert.ThrowsAsync<EventStreamConcurrencyException>(() => DeleteAsync(deleting, id, hardDelete: false, expectedVersion: null));

		// The purge freed the id: no lone tombstone holds it.
		await EventsFixture.AppendAsync(other, id, expectedVersion: -1);
		await using AsyncServiceScope reader = other.CreateAsyncScope();
		Assert.Equal(0, await reader.ServiceProvider.GetRequiredService<IEventStore>().GetStreamVersionAsync(id));
	}
}
