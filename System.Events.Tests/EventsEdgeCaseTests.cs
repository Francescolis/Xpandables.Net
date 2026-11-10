using System.Data;
using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

public sealed class EventsEdgeCaseTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public void SetStatus_Deleted_StampsTheGivenTime()
	{
		var row = new DataEventOutbox { KeyId = Guid.NewGuid(), EventName = "E", EventData = "{}" };
		var now = new DateTime(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);

		row.SetStatus(nameof(EventStatus.DELETED), now);

		Assert.Equal(now, row.DeletedOn);
		row.SetStatus(nameof(EventStatus.PENDING), now);
		Assert.Null(row.DeletedOn);
	}

	[Fact] // a cancelled batch publish is a cancellation, not a failure
	public async Task PublishMany_Cancelled_ThrowsTheCancellation()
	{
		var publisher = new ThrowingPublisher(new OperationCanceledException());

		await Assert.ThrowsAsync<OperationCanceledException>(() => publisher.PublishAsync([Deposit(Guid.NewGuid())]));
	}

	[Fact] // a cancelled token stops the batch even when the consumers ignore it
	public async Task PublishMany_CancelledToken_StopsBeforeTheNextEvent()
	{
		var publisher = new CountingPublisher();
		using var cancelled = new CancellationTokenSource();
		await cancelled.CancelAsync();

		await Assert.ThrowsAsync<OperationCanceledException>(
			() => publisher.PublishAsync([Deposit(Guid.NewGuid()), Deposit(Guid.NewGuid())], cancelled.Token));
		Assert.Equal(0, publisher.Count);
	}

	[Fact] // the rows are stamped by the injected clock, the one the all-streams commit lag compares with
	public async Task EventStore_StampsCreatedOnAndDeletedOnFromItsClock()
	{
		await using ServiceProvider provider = Provider(new FakeTimeProvider(Now));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();

		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });
		DataEventDomain appended = await SingleAsync<DataEventDomain>(scope, e => e.StreamId == id);
		await events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });
		DataEventDomain deleted = await SingleAsync<DataEventDomain>(scope, e => e.StreamId == id);

		Assert.Equal(Now.UtcDateTime, appended.CreatedOn);
		Assert.Equal(Now.UtcDateTime, deleted.DeletedOn);
	}

	[Fact] // a stored time is UTC: OccurredOn is the stored instant whatever the host's time zone
	public async Task EventStore_OccurredOn_IsTheStoredUtcInstant()
	{
		await using ServiceProvider provider = Provider(new FakeTimeProvider(Now));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		List<EnvelopeResult> read = [];
		await foreach (EnvelopeResult envelope in events.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = 0, MaxCount = 10 }))
		{
			read.Add(envelope);
		}

		EnvelopeResult single = Assert.Single(read);
		Assert.Equal(TimeSpan.Zero, single.OccurredOn.Offset);
		Assert.Equal(Now, single.OccurredOn);
	}

	[Fact] // the commit lag is measured with the clock that stamped the rows
	public async Task SubscribeToAllStreams_DeliversAfterTheCommitLagOfTheInjectedClock()
	{
		var clock = new FakeTimeProvider(Now);
		await using ServiceProvider provider = Provider(clock);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });

		var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		await using IAsyncDisposable subscription = events.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			FromPosition = 0,
			PollingInterval = TimeSpan.FromMilliseconds(20),
			CommitLag = TimeSpan.FromHours(1),
			OnEvent = _ => { delivered.TrySetResult(); return ValueTask.CompletedTask; }
		});

		await Task.Delay(300);
		Assert.False(delivered.Task.IsCompleted);

		clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
		await delivered.Task.WaitAsync(TimeSpan.FromSeconds(10));
	}

	[Fact] // the outbox and the inbox stamp CreatedOn with the injected clock too
	public async Task OutboxAndInbox_StampCreatedOnFromTheirClock()
	{
		await using ServiceProvider provider = Provider(new FakeTimeProvider(Now));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		var shipped = new SqliteShipped { Reference = "clock" };

		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([shipped]);
		await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(shipped, "billing");

		Assert.Equal(Now.UtcDateTime, (await SingleAsync<DataEventOutbox>(scope, e => e.KeyId == shipped.EventId)).CreatedOn);
		Assert.Equal(Now.UtcDateTime, (await SingleAsync<DataEventInbox>(scope, e => e.KeyId == shipped.EventId)).CreatedOn);
	}

	[Fact] // a retry time read back from the database is UTC
	public async Task InboxReceive_RetryAfter_IsUtc()
	{
		await using ServiceProvider provider = Provider(new FakeTimeProvider(Now));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		var shipped = new SqliteShipped { Reference = "retry" };

		Assert.Equal(EventStatus.ACCEPTED, (await inbox.ReceiveAsync(shipped, "billing")).Status);
		InboxReceiveResult second = await inbox.ReceiveAsync(shipped, "billing");

		Assert.Equal(EventStatus.PROCESSING, second.Status);
		Assert.Equal(DateTimeKind.Utc, second.RetryAfter!.Value.Kind);
	}

	private ServiceProvider Provider(TimeProvider clock) =>
		_database.CreateProvider(configure: services => services.AddSingleton(clock));

	private static async Task<TEntity> SingleAsync<TEntity>(AsyncServiceScope scope, Linq.Expressions.Expression<Func<TEntity, bool>> where)
		where TEntity : class
	{
		IDataRepository<TEntity> repository = scope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.GetRepository<TEntity>();
		List<TEntity> rows = [];
		await foreach (TEntity row in repository.QueryAsync(DataQuery.For<TEntity>().Where(where).Build()))
		{
			rows.Add(row);
		}

		return Assert.Single(rows);
	}

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	private sealed class ThrowingPublisher(Exception failure) : IEventPublisher
	{
		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent => Task.FromException(failure);
	}

	// Ignores the token, as a consumer that never checks it.
	private sealed class CountingPublisher : IEventPublisher
	{
		public int Count { get; private set; }

		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent
		{
			Count++;
			return Task.CompletedTask;
		}
	}
}
