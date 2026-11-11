using System.Events.DomainEvents;
using System.Events.Tests.Support;
using System.States;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>EventStore versions, read bounds and deletes over SQLite.</summary>
public sealed class EventStoreBehaviorTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task NullExpectedVersion_OnANewStream_StartsAtZero()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();

		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)] });

		Assert.Equal(new long[] { 0L, 1L }, await store.VersionsAsync(id, fromVersion: 0));
		Assert.Equal(1, await store.Events.GetStreamVersionAsync(id));
	}

	[Fact]
	public async Task NullExpectedVersion_OnAnExistingStream_ContinuesFromTheCurrentVersion()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)] });

		Assert.Equal(new long[] { 0L, 1L, 2L }, await store.VersionsAsync(id, fromVersion: 0));
	}

	[Fact]
	public async Task AppendResult_ReportsFirstAndLastAssignedVersions()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();

		AppendResult result = await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		Assert.Equal(0, result.FirstAssignedStreamVersion);
		Assert.Equal(2, result.LastAssignedStreamVersion);
	}

	[Fact]
	public async Task ReadStream_FromVersion_IsInclusive()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		Assert.Equal(new long[] { 1L, 2L }, await store.VersionsAsync(id, fromVersion: 1));
	}

	[Fact]
	public async Task ReadAllStreams_FromPosition_IsInclusive_AndMaxCountZeroMeansNoLimit()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id), Deposit(id)], ExpectedVersion = -1 });
		long first = (await ReadStreamAsync(store.Events, id, 0))[0].GlobalPosition;

		List<EnvelopeResult> all = [];
		await foreach (EnvelopeResult envelope in store.Events.ReadAllStreamsAsync(new ReadAllStreamsRequest { FromPosition = first, MaxCount = 0 }))
		{
			all.Add(envelope);
		}

		Assert.Equal(3, all.Count);
	}

	[Fact]
	public async Task SoftDelete_HidesTheStream()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		await store.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });

		Assert.Empty(await store.VersionsAsync(id, fromVersion: 0));
		Assert.False(await store.Events.StreamExistsAsync(id));
		Assert.Equal(-1, await store.Events.GetStreamVersionAsync(id));
	}

	[Fact]
	public async Task SoftDeletedStream_RejectsAppends_AsANewStreamOrAContinuation()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });
		await store.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });

		// A soft delete keeps the id taken (a tombstone): a new aggregate with that id, or an append after the old events.
		EventStreamDeletedException asNew = await Assert.ThrowsAsync<EventStreamDeletedException>(() =>
			store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 }));
		await Assert.ThrowsAsync<EventStreamDeletedException>(() =>
			store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)] }));

		Assert.Equal(id, asNew.StreamId);
		Assert.Empty(await store.VersionsAsync(id, fromVersion: 0));
	}

	[Fact]
	public async Task HardDeletedStream_CanBeReused_FromVersionZero()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });
		await store.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = true });

		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		Assert.Equal(new long[] { 0L }, await store.VersionsAsync(id, fromVersion: 0));
	}

	[Fact]
	public async Task ReadFromLatestSnapshot_WithoutOne_ReadsTheWholeStream()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		StreamFromSnapshot read = await store.Events.ReadFromLatestSnapshotAsync(id);

		Assert.Null(read.Snapshot);
		Assert.Equal(new long?[] { 0, 1 }, read.Events.Select(envelope => envelope.StreamVersion));
	}

	[Fact]
	public async Task ReadFromLatestSnapshot_TheLatestSnapshot_AndTheEventsAfterIt()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id), Deposit(id), Deposit(id), Deposit(id)], ExpectedVersion = -1 });
		await store.Events.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 1, BusinessVersion = 2, Memento = new StoreMemento(2) });
		await store.Events.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 3, BusinessVersion = 4, Memento = new StoreMemento(4) });

		StreamFromSnapshot read = await store.Events.ReadFromLatestSnapshotAsync(id);

		Assert.Equal(new StoreMemento(4), ((ISnapshotEvent)read.Snapshot!.Value.Event).Memento);
		Assert.Equal(new long?[] { 4 }, read.Events.Select(envelope => envelope.StreamVersion));
	}

	[Fact]
	public async Task HardDelete_RemovesTheSnapshots()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });
		await store.Events.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, Memento = new StoreMemento(1) });

		await store.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = true });

		Assert.Null(await store.Events.GetLatestSnapshotAsync(id));
	}

	[Fact]
	public async Task Append_ANonDomainEvent_Throws()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();

		await Assert.ThrowsAsync<ArgumentException>(() =>
			store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), new SqliteShipped { Reference = "x" }] }));
	}

	[Fact]
	public async Task Append_WithAStaleExpectedVersion_ThrowsTheConcurrencyException()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = 0 }));

		Assert.Equal((id, 0L, (long?)1L), (conflict.StreamId, conflict.ExpectedVersion, conflict.ActualVersion));
		Assert.IsAssignableFrom<InvalidOperationException>(conflict);
	}

	[Fact]
	public async Task EmptyAppend_ToASoftDeletedStream_ThrowsTheDeletedException()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });
		await store.Events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });

		EventStreamDeletedException deleted = await Assert.ThrowsAsync<EventStreamDeletedException>(() =>
			store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [] }));

		Assert.Equal(id, deleted.StreamId);
	}

	[Fact]
	public async Task EmptyAppend_WithAStaleExpectedVersion_ThrowsTheConcurrencyException()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [], ExpectedVersion = 0 }));

		Assert.Equal((0L, (long?)1L), (conflict.ExpectedVersion, conflict.ActualVersion));
	}

	[Fact]
	public async Task EmptyAppend_AtTheCurrentVersion_AppendsNothing()
	{
		await using Store store = Open();
		Guid id = Guid.CreateVersion7();
		await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id)], ExpectedVersion = -1 });

		AppendResult result = await store.Events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [], ExpectedVersion = 1 });

		Assert.Equal((2L, 1L), (result.FirstAssignedStreamVersion, result.LastAssignedStreamVersion));
		Assert.Equal(new long[] { 0L, 1L }, await store.VersionsAsync(id, fromVersion: 0));
	}

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	private static async Task<List<EnvelopeResult>> ReadStreamAsync(IEventStore store, Guid id, long fromVersion)
	{
		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = fromVersion, MaxCount = 100 }))
		{
			read.Add(envelope);
		}

		return read;
	}

	private Store Open() => new(_database.CreateProvider(
		types: new Dictionary<string, Type> { ["Tests.StoreMemento"] = typeof(StoreMemento), [nameof(SnapshotEvent)] = typeof(SnapshotEvent) },
		json: StoreJsonContext.Default));

	private sealed class Store(ServiceProvider provider) : IAsyncDisposable
	{
		private readonly AsyncServiceScope _scope = provider.CreateAsyncScope();

		public IEventStore Events => _scope.ServiceProvider.GetRequiredService<IEventStore>();

		public async Task<long[]> VersionsAsync(Guid id, long fromVersion) =>
			[.. (await ReadStreamAsync(Events, id, fromVersion)).Select(envelope => envelope.StreamVersion ?? -2)];

		public async ValueTask DisposeAsync()
		{
			await _scope.DisposeAsync();
			await provider.DisposeAsync();
		}
	}
}

[CacheType("Tests.StoreMemento")]
public sealed record StoreMemento(int Count) : IMemento;

[JsonSerializable(typeof(SqliteDeposited))]
[JsonSerializable(typeof(SqliteShipped))]
[JsonSerializable(typeof(SnapshotEvent))]
[JsonSerializable(typeof(StoreMemento))]
internal sealed partial class StoreJsonContext : JsonSerializerContext;
