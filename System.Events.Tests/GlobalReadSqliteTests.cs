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

/// <summary>The global read on SQLite: commit order, exclusive positions, limits, deleted streams.</summary>
public sealed class GlobalReadSqliteTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task ReadAll_FromTheStart_ReturnsEveryStreamInOrder_WithIncreasingPositions()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid a = Guid.CreateVersion7();
		Guid b = Guid.CreateVersion7();
		await SqliteEventsDatabase.AppendAsync(provider, a, 2);
		await SqliteEventsDatabase.AppendAsync(provider, b, 1);

		List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

		Assert.Equal([a, a, b], all.Select(envelope => envelope.StreamId!.Value));
		EventPosition[] positions = [.. all.Select(envelope => envelope.Position!.Value)];
		Assert.True(EventPosition.Start < positions[0]);
		Assert.True(positions[0] < positions[1] && positions[1] < positions[2]);
	}

	[Fact]
	public async Task ReadAll_AfterAPosition_IsExclusive()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 3);
		List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

		List<EnvelopeResult> rest = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest { After = all[0].Position!.Value });

		Assert.Equal(all.Skip(1).Select(envelope => envelope.EventId), rest.Select(envelope => envelope.EventId));
	}

	[Fact]
	public async Task ReadAll_MaxCount_Limits_AndZeroReadsEverything()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 3);

		Assert.Equal(2, (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest { MaxCount = 2 })).Count);
		Assert.Equal(3, (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest { MaxCount = 0 })).Count);
	}

	[Fact]
	public async Task ReadAll_ReadsPastAPageOfAThousandRows()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid id = Guid.CreateVersion7();
		for (int batch = 0; batch < 11; batch++)
		{
			await SqliteEventsDatabase.AppendAsync(provider, id, 100);
		}

		List<EnvelopeResult> all = await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest());

		Assert.Equal(Enumerable.Range(0, 1100).Select(version => (long?)version), all.Select(envelope => envelope.StreamVersion));
	}

	[Fact]
	public async Task ReadAll_SkipsSoftDeletedStreams()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		Guid deleted = Guid.CreateVersion7();
		Guid kept = Guid.CreateVersion7();
		await SqliteEventsDatabase.AppendAsync(provider, deleted, 1);
		await SqliteEventsDatabase.AppendAsync(provider, kept, 1);
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IEventStore>()
				.DeleteStreamAsync(new DeleteStreamRequest { StreamId = deleted, HardDelete = false });
		}

		Assert.Equal([kept], (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest())).Select(envelope => envelope.StreamId!.Value));
	}

	[Fact]
	public async Task Position_RoundTripsThroughItsString()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await SqliteEventsDatabase.AppendAsync(provider, Guid.CreateVersion7(), 1);
		EventPosition position = (await SqliteEventsDatabase.ReadAllAsync(provider, new ReadAllStreamsRequest())).Single().Position!.Value;

		Assert.Equal(position, EventPosition.Parse(position.ToString()));
		Assert.Equal(EventPosition.Start, EventPosition.Parse(EventPosition.Start.ToString()));
		Assert.False(EventPosition.TryParse("not a position", out _));
		Assert.Throws<FormatException>(() => EventPosition.Parse("1:x"));
	}
}
