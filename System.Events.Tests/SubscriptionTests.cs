using System.Collections.Concurrent;
using System.Data;
using System.Events.Data;
using System.Events.DomainEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Events.Tests;

/// <summary>Polling subscriptions outlive the scope that created them, survive failures and honour the commit lag.</summary>
public sealed class SubscriptionTests : IDisposable
{
	private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);
	private readonly SqliteEventsDatabase _database = new();
	private readonly ListLogger<EventStore<DataEventDomain, DataEventSnapshot>> _logger = new();
	private readonly ServiceProvider _provider;

	public SubscriptionTests() => _provider = _database.CreateProvider(
		configure: services => services.AddSingleton<ILogger<EventStore<DataEventDomain, DataEventSnapshot>>>(_logger));

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact]
	public async Task Subscription_KeepsDeliveringAfterTheCreatingScopeIsDisposed()
	{
		Guid id = Guid.CreateVersion7();
		var received = new ConcurrentQueue<IDomainEvent>();
		IAsyncDisposable subscription;
		await using (AsyncServiceScope creator = _provider.CreateAsyncScope())
		{
			subscription = creator.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToStream(new SubscribeToStreamRequest
			{
				StreamId = id,
				FromVersion = 0,
				PollingInterval = Poll,
				OnEvent = @event => { received.Enqueue(@event); return ValueTask.CompletedTask; },
			});
		}

		await AppendAsync(id, 1m);
		await AppendAsync(id, 2m);

		await WaitUntilAsync(() => received.Count == 2);
		await subscription.DisposeAsync();
	}

	[Fact]
	public async Task Subscription_UsesTheUnitOfWorkTheStoreWasRegisteredWith()
	{
		// The store's unit of work comes from AddXEventStore(factory): there is no default IDataUnitOfWork to fall back on.
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
		{
			ServiceDescriptor unitOfWork = services.Last(d => d.ServiceType == typeof(IDataUnitOfWork) && !d.IsKeyedService);
			services.Remove(unitOfWork);
			services.AddKeyedScoped<IDataUnitOfWork>("events", (sp, _) => (IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp));
			services.AddXEventUnitOfWork(sp => sp.GetRequiredKeyedService<IDataUnitOfWork>("events"));
		});
		Guid id = Guid.CreateVersion7();
		var received = new ConcurrentQueue<IDomainEvent>();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		await using IAsyncDisposable subscription = store.SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = id,
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = @event => { received.Enqueue(@event); return ValueTask.CompletedTask; },
		});

		await store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [new SqliteDeposited { StreamId = id, Amount = 1m }] });

		await WaitUntilAsync(() => received.Count == 1);
	}

	[Fact]
	public async Task DecoratedStore_SubscriptionPollsThroughTheEventsUnitOfWork()
	{
		// A decorated IEventStore and no default IDataUnitOfWork: the poll must use the events unit of work.
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
		{
			ServiceDescriptor unitOfWork = services.Last(d => d.ServiceType == typeof(IDataUnitOfWork) && !d.IsKeyedService);
			services.Remove(unitOfWork);
			services.AddKeyedScoped<IDataUnitOfWork>("events", (sp, _) => (IDataUnitOfWork)unitOfWork.ImplementationFactory!(sp));
			services.AddXEventUnitOfWork(sp => sp.GetRequiredKeyedService<IDataUnitOfWork>("events"));
			services.AddScoped<IEventStore>(sp =>
			{
				var inner = new EventStore<DataEventDomain, DataEventSnapshot>(
					sp.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork),
					sp.GetRequiredService<IEventConverterProvider>(),
					sp.GetRequiredService<IServiceScopeFactory>());
				return Stub.Of<IEventStore>((method, arguments) => method.Invoke(inner, arguments));
			});
		});
		Guid id = Guid.CreateVersion7();
		var received = new ConcurrentQueue<IDomainEvent>();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		await using IAsyncDisposable subscription = store.SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = id,
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = @event => { received.Enqueue(@event); return ValueTask.CompletedTask; },
		});

		await store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [new SqliteDeposited { StreamId = id, Amount = 1m }] });

		await WaitUntilAsync(() => received.Count == 1);
	}

	[Fact]
	public async Task Subscription_OnEventThrows_IsLoggedAndRetried()
	{
		Guid id = Guid.CreateVersion7();
		await AppendAsync(id, 1m);
		await AppendAsync(id, 2m);
		var seen = new ConcurrentQueue<long>();
		int calls = 0;
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IAsyncDisposable subscription = scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = id,
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = @event =>
			{
				if (Interlocked.Increment(ref calls) == 1)
				{
					throw new InvalidOperationException("transient");
				}

				seen.Enqueue(@event.StreamVersion);
				return ValueTask.CompletedTask;
			},
		});

		await WaitUntilAsync(() => seen.Count == 2);
		await subscription.DisposeAsync();

		Assert.Equal([0L, 1L], seen);
		Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning);
	}

	[Fact]
	public async Task Subscription_Dispose_ReturnsWhileBackingOff()
	{
		Guid id = Guid.CreateVersion7();
		await AppendAsync(id, 1m);
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IAsyncDisposable subscription = scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = id,
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = _ => throw new InvalidOperationException("poison"),
		});
		await WaitUntilAsync(() => _logger.Entries.Count >= 2);

		Task dispose = subscription.DisposeAsync().AsTask();

		Assert.Same(dispose, await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(2))));
		await dispose;
	}

	[Fact]
	public async Task Subscription_DisposedTwice_DoesNotThrow()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IAsyncDisposable subscription = scope.ServiceProvider.GetRequiredService<IEventStore>().SubscribeToStream(new SubscribeToStreamRequest
		{
			StreamId = Guid.CreateVersion7(),
			FromVersion = 0,
			PollingInterval = Poll,
			OnEvent = _ => ValueTask.CompletedTask,
		});

		await subscription.DisposeAsync();
		await subscription.DisposeAsync();
	}

	[Fact]
	public async Task AllStreams_CommitLag_HidesAYoungerRow()
	{
		Guid id = Guid.CreateVersion7();
		await AppendAsync(id, 1m);
		var lagged = new ConcurrentQueue<IDomainEvent>();
		var unlagged = new ConcurrentQueue<IDomainEvent>();
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		await using IAsyncDisposable hidden = store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			FromPosition = 0,
			PollingInterval = Poll,
			CommitLag = TimeSpan.FromHours(1),
			OnEvent = @event => { lagged.Enqueue(@event); return ValueTask.CompletedTask; },
		});
		await using IAsyncDisposable visible = store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			FromPosition = 0,
			PollingInterval = Poll,
			CommitLag = TimeSpan.Zero,
			OnEvent = @event => { unlagged.Enqueue(@event); return ValueTask.CompletedTask; },
		});

		await WaitUntilAsync(() => !unlagged.IsEmpty);
		await Task.Delay(200);

		Assert.Empty(lagged);
	}

	private async Task AppendAsync(Guid id, decimal amount)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [new SqliteDeposited { StreamId = id, Amount = amount }],
			ExpectedVersion = null,
		});
	}

	private static async Task WaitUntilAsync(Func<bool> condition)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(5);
		while (!condition())
		{
			Assert.True(DateTime.UtcNow < deadline, "The condition was not met within 5 seconds.");
			await Task.Delay(20);
		}
	}
}
