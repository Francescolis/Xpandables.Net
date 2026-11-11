using System.Data;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.IntegrationTests.Support;
using System.Text;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>Delivery under concurrency against real databases: disjoint outbox claims, and races inside a transaction.</summary>
public abstract class DeliveryTests(EventsFixture fixture)
{
	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task TwoWorkers_ClaimDisjointEvents_EachDeliveredOnce()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		string batch = Guid.NewGuid().ToString("N");
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(
				[.. Enumerable.Range(0, 200).Select(i => (IIntegrationEvent)new IntegrationShipped { Reference = $"{batch}-{i}" })]);
		}

		async Task<List<Guid>> WorkAsync()
		{
			var delivered = new List<Guid>();
			while (true)
			{
				await using AsyncServiceScope scope = provider.CreateAsyncScope();
				IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
				OutboxClaim claim = await outbox.ClaimAsync(7, TimeSpan.FromMinutes(5));
				if (claim.Events.Count == 0)
				{
					return delivered;
				}

				delivered.AddRange(claim.Events
					.Where(@event => Encoding.UTF8.GetString(@event.Payload.Span).Contains(batch, StringComparison.Ordinal))
					.Select(@event => @event.EventId));
				await outbox.CompleteAsync([.. claim.Events.Select(@event => new CompletedOutboxEvent(@event.EventId) { ClaimId = claim.ClaimId })]);
			}
		}

		List<Guid>[] workers = await Task.WhenAll(Task.Run(WorkAsync), Task.Run(WorkAsync));

		Assert.Empty(workers[0].Intersect(workers[1]));
		Assert.Equal(200, workers[0].Count + workers[1].Count);
	}

	[Fact] // G1: a key's events come in order, as stored; the claim binds no string (an NVARCHAR one misses the VARCHAR key's index)
	public async Task Claim_AKeysEvents_InOrder_AsStored_AndBindsNoString()
	{
		var recorder = new CommandRecorder();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(recorder),
			configureData: data => data.AddInterceptor<RecordingInterceptor>());
		string key = $"key-{Guid.NewGuid():N}";
		IntegrationShipped[] events =
		[
			.. Enumerable.Range(0, 3).Select(i => new IntegrationShipped
			{
				Reference = $"{key}-{i}",
				PartitionKey = key,
				CausationId = "cause",
				CorrelationId = "correlation",
			}),
		];
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(events);
		}

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
		OutboxClaim claim = await outbox.ClaimAsync(1000, TimeSpan.FromMinutes(5));
		IntegrationEventEnvelope[] claimed = [.. claim.Events.Where(@event => @event.PartitionKey == key)];

		Assert.Equal(events.Select(@event => @event.EventId), claimed.Select(@event => @event.EventId));
		Assert.All(claimed, @event => Assert.Equal(("cause", "correlation", 1), (@event.CausationId, @event.CorrelationId, @event.EventVersion)));

		// The first stays claimed: the key's next events wait behind it.
		await outbox.ReleaseAsync(claim.ClaimId, [events[1].EventId, events[2].EventId]);
		Assert.DoesNotContain((await outbox.ClaimAsync(1000, TimeSpan.FromMinutes(5))).Events, @event => @event.PartitionKey == key);

		List<DataCommandContext> claims = recorder.Where(context => context.CommandText.Contains("'PROCESSING'", StringComparison.Ordinal));
		Assert.NotEmpty(claims);
		Assert.All(claims.SelectMany(context => context.Parameters), parameter => Assert.IsNotType<string>(parameter.Value));
	}

	[Fact] // System.Data D4 final review C1: an ambient transaction is active, but it takes no savepoint
	public async Task Append_InsideATransactionScope_Commits()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();

		using (var ambient = new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled))
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [Deposit(id, 1m)], ExpectedVersion = -1 });
			ambient.Complete();
		}

		await using AsyncServiceScope reader = provider.CreateAsyncScope();
		Assert.True(await reader.ServiceProvider.GetRequiredService<IEventStore>().StreamExistsAsync(id));
	}

	[Fact]
	public async Task ConcurrentAppenders_OneWins_OneGetsTheConcurrencyException()
	{
		await using ServiceProvider provider = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();

		async Task<Exception?> AppendAsync()
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			try
			{
				await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
					new AppendRequest { StreamId = id, Events = [Deposit(id, 1m)], ExpectedVersion = -1 });
				return null;
			}
			catch (InvalidOperationException exception)
			{
				return exception;
			}
		}

		Exception?[] outcomes = await Task.WhenAll(Task.Run(AppendAsync), Task.Run(AppendAsync));

		Assert.Single(outcomes, outcome => outcome is null);
		Assert.IsType<EventStreamConcurrencyException>(Assert.Single(outcomes, outcome => outcome is not null));
	}

	[Fact]
	public async Task InboxInsertRace_InsideAnOuterTransaction_ReportsProcessing_AndTheTransactionCommits()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		var received = new IntegrationShipped { Reference = "race" };
		var outgoing = new IntegrationShipped { Reference = "after-inbox-race" };
		hook.Once(context => CommandHook.IsInsertInto(context, "EventInbox"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");
		});

		InboxReceiveResult result;
		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
			await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync();
			result = await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([outgoing]);
			await transaction.CommitAsync();
		}

		Assert.Equal(EventStatus.PROCESSING, result.Status);
		Assert.True(await IsQueuedAsync(provider, outgoing.EventId));
	}

	[Fact]
	public async Task LostRace_InsideATransaction_LeavesTheTransactionUsable()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		Guid id = Guid.CreateVersion7();
		var outgoing = new IntegrationShipped { Reference = "after-lost-race" };
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [Deposit(id, 1m)], ExpectedVersion = -1 });
		});

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
			await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync();
			EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
				scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
					new AppendRequest { StreamId = id, Events = [Deposit(id, 2m)], ExpectedVersion = -1 }));
			Assert.Equal((-1L, (long?)0L), (conflict.ExpectedVersion, conflict.ActualVersion));
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([outgoing]);
			await transaction.CommitAsync();
		}

		Assert.True(await IsQueuedAsync(provider, outgoing.EventId));
	}

	// Leaves the event claimed (5-minute lease): no other test of the class waits for it.
	private static async Task<bool> IsQueuedAsync(ServiceProvider provider, Guid eventId)
	{
		await using AsyncServiceScope check = provider.CreateAsyncScope();
		OutboxClaim claim = await check.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(1000, TimeSpan.FromMinutes(5));
		return claim.Events.Any(@event => @event.EventId == eventId);
	}

	private static IntegrationDeposited Deposit(Guid id, decimal amount) => new() { StreamId = id, Amount = amount };
}

public sealed class SqlServerDeliveryTests(SqlServerEventsFixture fixture) : DeliveryTests(fixture), IClassFixture<SqlServerEventsFixture>
{
	// The fixture's database is master, where snapshot isolation is always allowed.
	[Fact] // deferred minor E2b-4: under SNAPSHOT the re-read sees the snapshot; the server's error says the version moved
	public async Task LostRace_UnderSnapshot_ThrowsTheConcurrencyException()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		Guid id = Guid.CreateVersion7();
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 1m }], ExpectedVersion = -1 });
		});

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.Snapshot);

		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 2m }], ExpectedVersion = -1 }));

		Assert.Null(conflict.ActualVersion);
		await DisposeQuietlyAsync(transaction);
	}

	[Fact] // final review M3: the inbox's winner is hidden by the snapshot too
	public async Task InboxInsertRace_UnderSnapshot_ReportsProcessing()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		var received = new IntegrationShipped { Reference = "snapshot-race" };
		hook.Once(context => CommandHook.IsInsertInto(context, "EventInbox"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");
		});

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.Snapshot);

		InboxReceiveResult result = await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");

		Assert.Equal(EventStatus.PROCESSING, result.Status);
		await DisposeQuietlyAsync(transaction);
	}

	// SQL Server may already have rolled the transaction back with the conflict.
	private static async Task DisposeQuietlyAsync(IDataTransaction transaction)
	{
		try
		{
			await transaction.DisposeAsync();
		}
		catch (InvalidOperationException)
		{
		}
	}
}

public sealed class PostgreSqlDeliveryTests(PostgreSqlEventsFixture fixture) : DeliveryTests(fixture), IClassFixture<PostgreSqlEventsFixture>
{
	[Fact]
	public async Task LostRace_UnderRepeatableRead_ThrowsTheConcurrencyException()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		Guid id = Guid.CreateVersion7();
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 1m }], ExpectedVersion = -1 });
		});

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.RepeatableRead);

		// Our re-read sees the transaction's snapshot (no change): the 23505 itself says the version moved.
		await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(
				new AppendRequest { StreamId = id, Events = [new IntegrationDeposited { StreamId = id, Amount = 2m }], ExpectedVersion = -1 }));
	}

	[Fact] // final review M3: the inbox's winner is hidden by REPEATABLE READ too
	public async Task InboxInsertRace_UnderRepeatableRead_ReportsProcessing()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		var received = new IntegrationShipped { Reference = "repeatable-read-race" };
		hook.Once(context => CommandHook.IsInsertInto(context, "EventInbox"), async () =>
		{
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");
		});

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(IsolationLevel.RepeatableRead);

		InboxReceiveResult result = await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");

		Assert.Equal(EventStatus.PROCESSING, result.Status);
	}

	// An ambient transaction takes no savepoint, and PostgreSQL ends it at the unique violation: the lost receipt is
	// PROCESSING without a retry time, not the error of a re-read in the aborted transaction.
	[Fact]
	public async Task InboxInsertRace_InsideATransactionScope_ReportsProcessing()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		var received = new IntegrationShipped { Reference = "ambient-race" };
		hook.Once(context => CommandHook.IsInsertInto(context, "EventInbox"), async () =>
		{
			using var suppressed = new System.Transactions.TransactionScope(
				System.Transactions.TransactionScopeOption.Suppress, System.Transactions.TransactionScopeAsyncFlowOption.Enabled);
			await using AsyncServiceScope rival = provider.CreateAsyncScope();
			await rival.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");
		});

		InboxReceiveResult result;
		using (new System.Transactions.TransactionScope(
			System.Transactions.TransactionScopeOption.Required,
			new System.Transactions.TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted },
			System.Transactions.TransactionScopeAsyncFlowOption.Enabled))
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			result = await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(received, "billing");
		}

		Assert.Equal((EventStatus.PROCESSING, (DateTime?)null), (result.Status, result.RetryAfter));
	}
}
