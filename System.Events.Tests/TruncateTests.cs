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

namespace System.Events.Tests;

/// <summary>A truncation never removes events no snapshot covers.</summary>
public sealed class TruncateTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Truncate_WithoutASnapshot_Throws_AndKeepsTheEvents()
	{
		await using ServiceProvider provider = Open();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 4, expectedVersion: -1);

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			UseAsync(provider, store => store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 2 })));

		Assert.Equal(new long[] { 0, 1, 2, 3 }, await VersionsAsync(provider, id));
	}

	[Fact] // the aggregate store replays a snapshot without a business version in full: it covers nothing
	public async Task Truncate_WithASnapshotWithoutABusinessVersion_Throws_AndKeepsTheEvents()
	{
		await using ServiceProvider provider = Open();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 4, expectedVersion: -1);
		await UseAsync(provider, store => store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 2, Memento = new StoreMemento(3) }));

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			UseAsync(provider, store => store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 10 })));

		Assert.Equal(new long[] { 0, 1, 2, 3 }, await VersionsAsync(provider, id));
	}

	[Fact]
	public async Task Truncate_PastTheSnapshot_IsClampedToTheSnapshot()
	{
		await using ServiceProvider provider = Open();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 5, expectedVersion: -1);
		await UseAsync(provider, store => store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 1, BusinessVersion = 2, Memento = new StoreMemento(2) }));

		await UseAsync(provider, store => store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 10 }));

		Assert.Equal(new long[] { 2, 3, 4 }, await VersionsAsync(provider, id));
	}

	[Fact]
	public async Task Truncate_BeforeTheSnapshot_RemovesWhatWasAsked()
	{
		await using ServiceProvider provider = Open();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 5, expectedVersion: -1);
		await UseAsync(provider, store => store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 3, BusinessVersion = 4, Memento = new StoreMemento(4) }));

		await UseAsync(provider, store => store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 2 }));

		Assert.Equal(new long[] { 2, 3, 4 }, await VersionsAsync(provider, id));
	}

	[Fact] // the head row is the stream's version: without it the next append at that version would be refused
	public async Task Truncate_WithASnapshotAtTheHead_KeepsTheHead_AndTheStreamTakesTheNextAppend()
	{
		await using ServiceProvider provider = Open();
		Guid id = await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 3, expectedVersion: -1);
		await UseAsync(provider, store => store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 2, BusinessVersion = 3, Memento = new StoreMemento(3) }));

		await UseAsync(provider, store => store.TruncateStreamAsync(new TruncateStreamRequest { StreamId = id, TruncateBeforeVersion = 10 }));
		await SqliteEventsDatabase.AppendAsync(provider, id, 1, expectedVersion: 2);

		Assert.Equal(new long[] { 2, 3 }, await VersionsAsync(provider, id));
	}

	private ServiceProvider Open() => _database.CreateProvider(
		types: new Dictionary<string, Type> { ["Tests.StoreMemento"] = typeof(StoreMemento) },
		json: StoreJsonContext.Default);

	private static async Task UseAsync(ServiceProvider provider, Func<IEventStore, Task> use)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await use(scope.ServiceProvider.GetRequiredService<IEventStore>());
	}

	private static async Task<long[]> VersionsAsync(ServiceProvider provider, Guid id) =>
		[.. (await SqliteEventsDatabase.ReadStreamAsync(provider, id)).Select(envelope => envelope.StreamVersion ?? -2)];
}
