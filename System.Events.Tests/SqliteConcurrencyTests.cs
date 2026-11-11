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
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>Two writers on two SQLite connections: the loser of a race on a stream's version gets the concurrency
/// exception, and a sequence is never given twice.</summary>
public sealed class SqliteConcurrencyTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();
	private readonly CommandHook _hook = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Append_RacedByASecondConnection_ThrowsTheConcurrencyException()
	{
		await using ServiceProvider hooked = _database.CreateProvider(
			configure: services => services.AddSingleton(_hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider other = _database.CreateProvider();
		Guid id = Guid.CreateVersion7();

		// Just before the hooked writer inserts version 0, the other connection appends version 0 and commits.
		_hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"),
			() => SqliteEventsDatabase.AppendAsync(other, id, expectedVersion: -1));

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(
			() => SqliteEventsDatabase.AppendAsync(hooked, id, expectedVersion: -1));

		Assert.Equal((id, -1L, (long?)0L), (conflict.StreamId, conflict.ExpectedVersion, conflict.ActualVersion));
		Assert.Equal(new long[] { 0L }, await VersionsAsync(other, id));
	}

	[Fact]
	public async Task Append_WhileAnotherConnectionHoldsTheWriteLock_ThrowsTheConcurrencyException()
	{
		// A one-second busy timeout, and no automatic retry of the busy insert (E3 retries SQLITE_BUSY outside a
		// transaction): the waiting writer gives up after one wait.
		await using ServiceProvider waiting = _database.CreateProvider(
			configureData: data => data.ConfigureRetry(retry => retry.Enabled = false),
			connectionStringSuffix: ";Default Timeout=1");
		await using ServiceProvider holding = _database.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await using AsyncServiceScope holder = holding.CreateAsyncScope();
		IDataTransaction transaction = await holder.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.BeginTransactionAsync();
		await holder.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
			new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(
			() => SqliteEventsDatabase.AppendAsync(waiting, id, expectedVersion: -1));

		Assert.Null(conflict.ActualVersion);
		Assert.IsType<SqliteException>(conflict.InnerException);
		await transaction.CommitAsync();
		await transaction.DisposeAsync();
		Assert.Equal(new long[] { 0L }, await VersionsAsync(holding, id));
	}

	[Fact]
	public async Task Sequence_IsNeverReused_AfterTheLastRowsAreDeleted()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid first = Guid.CreateVersion7();
		Guid last = Guid.CreateVersion7();
		await SqliteEventsDatabase.AppendAsync(provider, first);
		await SqliteEventsDatabase.AppendAsync(provider, last);
		long removed = (await SqliteEventsDatabase.ReadStreamAsync(provider, last)).Single().GlobalPosition;
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IEventStore>()
				.DeleteStreamAsync(new DeleteStreamRequest { StreamId = last, HardDelete = true });
		}

		Guid next = Guid.CreateVersion7();
		await SqliteEventsDatabase.AppendAsync(provider, next);

		Assert.True((await SqliteEventsDatabase.ReadStreamAsync(provider, next)).Single().GlobalPosition > removed);
	}

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	private static async Task<long[]> VersionsAsync(ServiceProvider provider, Guid id) =>
		[.. (await SqliteEventsDatabase.ReadStreamAsync(provider, id)).Select(envelope => envelope.StreamVersion ?? -2)];
}
