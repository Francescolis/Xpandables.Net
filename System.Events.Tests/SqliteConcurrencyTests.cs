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
using System.Data.Common;
using System.Runtime.CompilerServices;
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
		await using IDataTransaction transaction = await holder.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.BeginTransactionAsync();
		await holder.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
			new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(
			() => SqliteEventsDatabase.AppendAsync(waiting, id, expectedVersion: -1));

		Assert.Null(conflict.ActualVersion);
		Assert.IsType<SqliteException>(conflict.InnerException);
		await transaction.CommitAsync();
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

	[Fact]
	public async Task ConcurrentAppends_OnTwoConnections_NumberEveryRowOnce()
	{
		await using ServiceProvider first = _database.CreateProvider();
		await using ServiceProvider second = _database.CreateProvider();
		Guid[] ids = [.. Enumerable.Range(0, 8).Select(_ => Guid.CreateVersion7())];

		await Task.WhenAll(ids.Select((id, index) =>
			Task.Run(() => SqliteEventsDatabase.AppendAsync(index % 2 == 0 ? first : second, id, count: 3))));

		long[] positions = [.. (await Task.WhenAll(ids.Select(id => SqliteEventsDatabase.ReadStreamAsync(first, id))))
			.SelectMany(read => read).Select(envelope => envelope.GlobalPosition)];
		Assert.Equal(ids.Length * 3, positions.Length);
		Assert.Equal(positions.Length, positions.Distinct().Count());
	}

	[Fact]
	public void IsDuplicateKey_IsTrueOnlyForASqliteUniqueViolation()
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		Exception? unique = Record.Exception(() => Execute(connection, "CREATE TABLE t (a INTEGER UNIQUE); INSERT INTO t VALUES (1); INSERT INTO t VALUES (1)"));
		Exception? notNull = Record.Exception(() => Execute(connection, "CREATE TABLE u (a INTEGER NOT NULL); INSERT INTO u VALUES (NULL)"));

		Assert.True(IsDuplicateKey(null, (DbException)unique!, "2601"));
		Assert.True(IsReportedBy(null, (DbException)unique!, "2601"));
		Assert.False(IsDuplicateKey(null, (DbException)notNull!, "2601"));
		Assert.False(IsReportedBy(null, (DbException)notNull!, "2601"));
	}

	// LostRace is internal: the test assembly reaches it without InternalsVisibleTo.
	[UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "IsDuplicateKey")]
	private static extern bool IsDuplicateKey([UnsafeAccessorType("System.Events.Data.LostRace, Xpandables.Events")] object? target, DbException failure, string sqlServerUniqueError);

	[UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "IsReportedBy")]
	private static extern bool IsReportedBy([UnsafeAccessorType("System.Events.Data.LostRace, Xpandables.Events")] object? target, DbException failure, string sqlServerUniqueError);

	private static void Execute(SqliteConnection connection, string sql)
	{
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		command.ExecuteNonQuery();
	}

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	private static async Task<long[]> VersionsAsync(ServiceProvider provider, Guid id) =>
		[.. (await SqliteEventsDatabase.ReadStreamAsync(provider, id)).Select(envelope => envelope.StreamVersion ?? -2)];
}
