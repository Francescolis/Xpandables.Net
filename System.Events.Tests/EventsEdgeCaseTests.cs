using System.Data;
using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

public sealed class EventsEdgeCaseTests : IDisposable
{
	private static readonly DateTimeOffset Now = new(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact] // a cancelled batch publish is a cancellation, not a failure
	public async Task PublishMany_Cancelled_ThrowsTheCancellation()
	{
		var publisher = new ThrowingPublisher(new OperationCanceledException());

		await Assert.ThrowsAsync<OperationCanceledException>(() => publisher.PublishAsync([Deposit(Guid.NewGuid())]));
	}

	[Fact] // a handler's failure propagates as it is, as for one event
	public async Task PublishMany_HandlerFailure_IsNotWrapped()
	{
		var failure = new FormatException("bad");
		var publisher = new ThrowingPublisher(failure);

		Assert.Same(failure, await Assert.ThrowsAsync<FormatException>(() => publisher.PublishAsync([Deposit(Guid.NewGuid())])));
	}

	[Fact] // the rows are stamped by the injected clock, the one the all-streams commit lag compares with
	public async Task EventStore_StampsCreatedOnAndDeletedOnFromItsClock()
	{
		await using ServiceProvider provider = _database.CreateProvider(
			configure: services => services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now)));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();

		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)], ExpectedVersion = -1 });
		DataEventDomain appended = await SingleAsync(scope, id);
		await events.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false });
		DataEventDomain deleted = await SingleAsync(scope, id);

		Assert.Equal(Now.UtcDateTime, appended.CreatedOn);
		Assert.Equal(Now.UtcDateTime, deleted.DeletedOn);
	}

	private static async Task<DataEventDomain> SingleAsync(AsyncServiceScope scope, Guid id)
	{
		IDataRepository<DataEventDomain> repository = scope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.GetRepository<DataEventDomain>();
		List<DataEventDomain> rows = [];
		await foreach (DataEventDomain row in repository.QueryAsync(DataQuery.For<DataEventDomain>().Where(e => e.StreamId == id).Build()))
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
}
