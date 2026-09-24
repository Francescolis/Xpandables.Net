using System.Collections.Concurrent;
using System.Data;
using System.Events.DomainEvents;
using System.States;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.StreamTestModel;

namespace System.Events.Tests;

/// <summary>
/// Deletion, reads and subscriptions of the event store against a real table.
/// <list type="bullet">
/// <item>A soft-deleted stream changed status only: every read, the existence check, the subscriptions and
/// the snapshot lookup still returned it.</item>
/// <item>Deleting a stream left its snapshots behind, and the aggregate was restored from them.</item>
/// <item>Reading the whole log with <c>MaxCount = 0</c>, documented as "no limit", read nothing.</item>
/// <item>A subscription polled through the connection of the request that created it, from a background
/// task, and stopped silently once that request's scope was gone.</item>
/// <item>The all-streams subscription followed positions blindly: an event whose transaction committed after
/// a later position had been read was skipped for good.</item>
/// <item>A failing subscription ended silently, and disposing one twice threw.</item>
/// </list>
/// </summary>
public abstract class EventStoreStreamTests<TDatabase>(TDatabase database) : IAsyncLifetime
	where TDatabase : EventStoreDatabase
{
	private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

	private ServiceProvider _services = null!;

	public Task InitializeAsync()
	{
		_services = database.CreateServices(typeof(StreamTestModel));
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() => await _services.DisposeAsync();

	[Fact]
	public async Task A_Soft_Deleted_Stream_Should_Be_Hidden_From_Every_Read()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, 2);
		await AppendSnapshotAsync(streamId);

		await DeleteAsync(streamId, hard: false);

		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Assert.Empty(await ReadStreamAsync(store, streamId));
		Assert.False(await store.StreamExistsAsync(streamId));
		Assert.Null(await store.GetLatestSnapshotAsync(streamId));
		Assert.DoesNotContain(await ReadAllAsync(store), e => e.StreamId == streamId);
		Assert.Equal(2L, await database.ScalarAsync<long>(
			$"""SELECT count(*) FROM {database.Table("EventDomain")} WHERE {database.KeyEquals("StreamId", streamId)} AND "DeletedOn" IS NOT NULL"""));
	}

	[Fact]
	public async Task A_Hard_Deleted_Stream_Should_Take_Its_Snapshots_With_It()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, 1);
		await AppendSnapshotAsync(streamId);

		await DeleteAsync(streamId, hard: true);

		Assert.Equal(0L, await database.ScalarAsync<long>(
			$"""SELECT count(*) FROM {database.Table("EventSnapshot")} WHERE {database.KeyEquals("OwnerId", streamId)}"""));
	}

	[Fact]
	public async Task Appending_To_A_Soft_Deleted_Stream_Should_Continue_After_The_Hidden_Events()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, 2);
		await DeleteAsync(streamId, hard: false);

		AppendResult result = await AppendAsync(streamId, 1);

		Assert.Equal(2, result.FirstAssignedStreamVersion);
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		Assert.Equal([2L], (await ReadStreamAsync(scope.ServiceProvider.GetRequiredService<IEventStore>(), streamId)).Select(e => e.StreamVersion ?? -1));
	}

	[Fact]
	public async Task Reading_The_Log_Without_A_Limit_Should_Read_It()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, 2);

		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		Assert.Equal(2, (await ReadAllAsync(store)).Count(e => e.StreamId == streamId));
	}

	[Fact]
	public async Task A_Subscription_Should_Outlive_The_Scope_That_Created_It()
	{
		Guid streamId = Guid.CreateVersion7();
		var received = new ConcurrentQueue<IDomainEvent>();
		IAsyncDisposable subscription;

		await using (AsyncServiceScope creator = _services.CreateAsyncScope())
		{
			subscription = creator.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToStream(new SubscribeToStreamRequest
			{
				StreamId = streamId,
				FromVersion = 0,
				PollingInterval = Poll,
				OnEvent = @event => { received.Enqueue(@event); return ValueTask.CompletedTask; }
			});
		}

		await AppendAsync(streamId, 3);
		await WaitUntilAsync(() => received.Count == 3);

		await subscription.DisposeAsync();
		await subscription.DisposeAsync();

		Assert.Equal(3, received.Count);
	}

	[Fact]
	public async Task A_Failing_Subscription_Should_Report_Its_Failure()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, 1);
		var failure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);

		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		IAsyncDisposable reported = store.SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = streamId,
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = _ => throw new InvalidOperationException("projection failed"),
			OnError = exception => { failure.TrySetResult(exception); return ValueTask.CompletedTask; }
		});

		Assert.IsType<InvalidOperationException>(await failure.Task.WaitAsync(TimeSpan.FromSeconds(10)));
		await reported.DisposeAsync();

		IAsyncDisposable unreported = store.SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = streamId,
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = _ => throw new InvalidOperationException("projection failed")
		});

		await Task.Delay(500);
		await Assert.ThrowsAsync<InvalidOperationException>(() => unreported.DisposeAsync().AsTask());
	}

	[Fact]
	public async Task The_All_Streams_Subscription_Should_Wait_For_A_Transaction_Committed_Late()
	{
		if (database.Dialect == SqlDialect.SQLite)
		{
			// A SQLite write transaction locks the database: no later event can be written before it commits.
			return;
		}

		long start = await LastPositionAsync();
		Guid slow = Guid.CreateVersion7();
		Guid fast = Guid.CreateVersion7();
		var received = new ConcurrentQueue<Guid>();

		await using AsyncServiceScope subscriber = _services.CreateAsyncScope();
		await using IAsyncDisposable subscription = subscriber.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			FromPosition = start + 1,
			PollingInterval = Poll,
			GapTimeout = TimeSpan.FromSeconds(30),
			OnEvent = @event => { received.Enqueue(@event.StreamId); return ValueTask.CompletedTask; }
		});

		// The slow transaction takes the lower position and commits after the fast one.
		await using AsyncServiceScope slowScope = _services.CreateAsyncScope();
		IDataTransaction transaction = await slowScope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().BeginTransactionAsync();
		await AppendAsync(slowScope.ServiceProvider.GetRequiredService<IEventStore>(), slow, 1);

		Task fastAppend = AppendAsync(fast, 1);
		await Task.Delay(700);

		await transaction.CommitAsync();
		await transaction.DisposeAsync();
		await fastAppend;

		await WaitUntilAsync(() => received.Contains(fast));

		Assert.Equal([slow, fast], received.Where(id => id == slow || id == fast));
	}

	[Fact]
	public async Task The_All_Streams_Subscription_Should_Move_Past_A_Rolled_Back_Position()
	{
		if (database.Dialect == SqlDialect.SQLite)
		{
			return;
		}

		long start = await LastPositionAsync();
		Guid rolledBack = Guid.CreateVersion7();
		Guid kept = Guid.CreateVersion7();
		var received = new ConcurrentQueue<Guid>();

		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			IDataTransaction transaction = await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().BeginTransactionAsync();
			await AppendAsync(scope.ServiceProvider.GetRequiredService<IEventStore>(), rolledBack, 1);
			await transaction.RollbackAsync();
			await transaction.DisposeAsync();
		}

		await AppendAsync(kept, 1);

		await using AsyncServiceScope subscriber = _services.CreateAsyncScope();
		await using IAsyncDisposable subscription = subscriber.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			FromPosition = start + 1,
			PollingInterval = Poll,
			GapTimeout = TimeSpan.FromSeconds(1),
			OnEvent = @event => { received.Enqueue(@event.StreamId); return ValueTask.CompletedTask; }
		});

		await WaitUntilAsync(() => received.Contains(kept));
		Assert.DoesNotContain(rolledBack, received);
	}

	/// <summary>
	/// Appends a marker event and returns its position. The highest position in the table is not enough: a
	/// test that hard-deletes the last events leaves positions behind it that will never be filled.
	/// </summary>
	private async Task<long> LastPositionAsync()
	{
		Guid marker = Guid.CreateVersion7();
		await AppendAsync(marker, 1);
		return await database.ScalarAsync<long>(
			$"""SELECT max("Sequence") FROM {database.Table("EventDomain")} WHERE {database.KeyEquals("StreamId", marker)}""");
	}

	private async Task<AppendResult> AppendAsync(Guid streamId, int count)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		return await AppendAsync(scope.ServiceProvider.GetRequiredService<IEventStore>(), streamId, count);
	}

	private static Task<AppendResult> AppendAsync(IEventStore store, Guid streamId, int count) =>
		store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events = [.. Enumerable.Range(0, count).Select(_ => new Moved { EventId = Guid.CreateVersion7(), StreamId = streamId })]
		});

	private async Task AppendSnapshotAsync(Guid streamId)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendSnapshotAsync(
			new SnapshotEvent { EventId = Guid.CreateVersion7(), OwnerId = streamId, Memento = new Position(1), StreamVersion = 0 });
	}

	private async Task DeleteAsync(Guid streamId, bool hard)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().DeleteStreamAsync(new DeleteStreamRequest { StreamId = streamId, HardDelete = hard });
	}

	private static async Task<List<EnvelopeResult>> ReadStreamAsync(IEventStore store, Guid streamId)
	{
		var events = new List<EnvelopeResult>();
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = streamId, FromVersion = -1, MaxCount = int.MaxValue }))
		{
			events.Add(envelope);
		}

		return events;
	}

	private static async Task<List<EnvelopeResult>> ReadAllAsync(IEventStore store)
	{
		var events = new List<EnvelopeResult>();
		await foreach (EnvelopeResult envelope in store.ReadAllStreamsAsync(new ReadAllStreamsRequest { FromPosition = 0, MaxCount = 0 }))
		{
			events.Add(envelope);
		}

		return events;
	}

	private static async Task WaitUntilAsync(Func<bool> condition)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(20);
		while (!condition())
		{
			Assert.True(DateTime.UtcNow < deadline, "The condition was not met in time.");
			await Task.Delay(25);
		}
	}
}

/// <summary>The event types used by <see cref="EventStoreStreamTests{TDatabase}"/>.</summary>
public static class StreamTestModel
{
	public sealed record Moved : DomainEvent;

	public sealed record Position(int Value) : IMemento;
}

[Collection(PostgreSqlCollection.Name)]
public sealed class PostgreSqlEventStoreStreamTests(PostgreSqlEventStoreFixture database) : EventStoreStreamTests<PostgreSqlEventStoreFixture>(database);

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerEventStoreStreamTests(SqlServerEventStoreFixture database) : EventStoreStreamTests<SqlServerEventStoreFixture>(database);

[Collection(SqliteCollection.Name)]
public sealed class SqliteEventStoreStreamTests(SqliteEventStoreFixture database) : EventStoreStreamTests<SqliteEventStoreFixture>(database);
