using System.Collections.Concurrent;
using System.Events.Domain;
using System.Events.DomainEvents;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.AppendTestModel;

namespace System.Events.Tests;

/// <summary>
/// Appends against a real PostgreSQL event table.
/// <list type="bullet">
/// <item>A null <c>ExpectedVersion</c> ("append after whatever is there") numbered the events from 0 and
/// collided with the existing events of any non-empty stream.</item>
/// <item>A conflict detected by the unique index surfaced as a raw provider exception, not the
/// documented concurrency error, so a caller mapping conflicts to 409 returned 500.</item>
/// <item>The version read selected every column of every event of the stream to read one number.</item>
/// </list>
/// </summary>
public abstract class EventStoreAppendTests<TDatabase>(TDatabase database) : IAsyncLifetime
	where TDatabase : EventStoreDatabase
{
	private ServiceProvider _services = null!;

	public Task InitializeAsync()
	{
		_services = database.CreateServices(typeof(AppendTestModel));
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() => await _services.DisposeAsync();

	[Fact]
	public async Task Append_Without_Expected_Version_Should_Continue_After_The_Current_Version()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, expectedVersion: -1, count: 2);

		AppendResult result = await AppendAsync(streamId, expectedVersion: null, count: 3);

		Assert.Equal(2, result.FirstAssignedStreamVersion);
		Assert.Equal(4, result.LastAssignedStreamVersion);
		long[] versions = await ReadVersionsAsync(streamId);
		Assert.Equal(new long[] { 0, 1, 2, 3, 4 }, versions);
	}

	[Fact]
	public async Task Stale_Expected_Version_Should_Throw_A_Typed_Concurrency_Error()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, expectedVersion: -1, count: 1);

		StreamConcurrencyException exception = await Assert.ThrowsAsync<StreamConcurrencyException>(
			() => AppendAsync(streamId, expectedVersion: -1, count: 1));

		Assert.Equal(streamId, exception.StreamId);
		Assert.Equal(-1, exception.ExpectedVersion);
		Assert.Equal(0, exception.ActualVersion);
	}

	[Fact]
	public async Task Expected_Version_Beyond_The_Stream_Should_Not_Leave_A_Gap()
	{
		Guid streamId = Guid.CreateVersion7();
		await AppendAsync(streamId, expectedVersion: -1, count: 1);

		await Assert.ThrowsAsync<StreamConcurrencyException>(() => AppendAsync(streamId, expectedVersion: 5, count: 1));

		Assert.Equal(new long[] { 0 }, await ReadVersionsAsync(streamId));
	}

	[Fact]
	public async Task Racing_Writers_Should_Produce_One_Success_And_Only_Concurrency_Errors()
	{
		Guid streamId = Guid.CreateVersion7();
		var unexpected = new ConcurrentQueue<Exception>();
		int successes = 0;
		int conflicts = 0;

		await Parallel.ForAsync(0, 16, async (_, _) =>
		{
			try
			{
				await AppendAsync(streamId, expectedVersion: -1, count: 2);
				Interlocked.Increment(ref successes);
			}
			catch (StreamConcurrencyException)
			{
				Interlocked.Increment(ref conflicts);
			}
			catch (Exception exception)
			{
				unexpected.Enqueue(exception);
			}
		});

		Assert.Empty(unexpected);
		Assert.Equal(1, successes);
		Assert.Equal(15, conflicts);
		Assert.Equal(new long[] { 0, 1 }, await ReadVersionsAsync(streamId));
	}

	[Fact]
	public async Task Racing_Aggregate_Appends_Should_Surface_Concurrency_Errors_Inside_Transactions()
	{
		Guid streamId = Guid.CreateVersion7();
		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			Tally tally = Tally.Open(streamId);
			await scope.ServiceProvider.GetRequiredService<IAggregateStore<Tally>>().AppendAsync(tally);
		}

		var unexpected = new ConcurrentQueue<Exception>();
		int successes = 0;

		await Parallel.ForAsync(0, 8, async (_, _) =>
		{
			await using AsyncServiceScope scope = _services.CreateAsyncScope();
			IAggregateStore<Tally> store = scope.ServiceProvider.GetRequiredService<IAggregateStore<Tally>>();
			try
			{
				Tally loaded = await store.ReadAsync(streamId);
				loaded.Add(1);
				await store.AppendAsync(loaded);
				Interlocked.Increment(ref successes);
			}
			catch (StreamConcurrencyException)
			{
			}
			catch (Exception exception)
			{
				unexpected.Enqueue(exception);
			}
		});

		Assert.Empty(unexpected);
		Assert.True(successes >= 1);

		await using AsyncServiceScope check = _services.CreateAsyncScope();
		Tally final = await check.ServiceProvider.GetRequiredService<IAggregateStore<Tally>>().ReadAsync(streamId);
		Assert.Equal(successes, final.Total);
	}

	private async Task<AppendResult> AppendAsync(Guid streamId, long? expectedVersion, int count)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		return await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			ExpectedVersion = expectedVersion,
			Events = [.. Enumerable.Range(0, count).Select(_ => new Added { EventId = Guid.CreateVersion7(), StreamId = streamId, Amount = 1 })]
		});
	}

	private async Task<long[]> ReadVersionsAsync(Guid streamId)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

		var versions = new List<long>();
		await foreach (EnvelopeResult envelope in store.ReadStreamAsync(new ReadStreamRequest { StreamId = streamId, FromVersion = -1, MaxCount = int.MaxValue }))
		{
			versions.Add(envelope.StreamVersion ?? -1);
		}

		return [.. versions];
	}
}

/// <summary>The event types and aggregate used by <see cref="EventStoreAppendTests{TDatabase}"/>.</summary>
public static class AppendTestModel
{
	public sealed record Opened : DomainEvent;

	public sealed record Added : DomainEvent
	{
		public int Amount { get; init; }
	}

	public sealed class Tally : Aggregate, IAggregateFactory<Tally>
	{
		public Tally()
		{
			On<Opened>(_ => { });
			On<Added>(@event => Total += @event.Amount);
		}

		public int Total { get; private set; }

		public static Tally Create(CreateArgs args) => new();

		public static Tally Open(Guid id)
		{
			var tally = new Tally();
			tally.AppendEvent(new Opened { EventId = Guid.CreateVersion7(), StreamId = id });
			return tally;
		}

		public void Add(int amount) => AppendEvent(new Added { EventId = Guid.CreateVersion7(), StreamId = StreamId, Amount = amount });
	}
}

[Collection(PostgreSqlCollection.Name)]
public sealed class PostgreSqlEventStoreAppendTests(PostgreSqlEventStoreFixture database) : EventStoreAppendTests<PostgreSqlEventStoreFixture>(database);

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerEventStoreAppendTests(SqlServerEventStoreFixture database) : EventStoreAppendTests<SqlServerEventStoreFixture>(database);

[Collection(SqliteCollection.Name)]
public sealed class SqliteEventStoreAppendTests(SqliteEventStoreFixture database) : EventStoreAppendTests<SqliteEventStoreFixture>(database);
