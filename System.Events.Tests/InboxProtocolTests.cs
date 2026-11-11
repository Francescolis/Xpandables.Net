using System.Data;
using System.Events.Data;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>The inbox never acknowledges an event it did not process: leases expire, retries are claimed once, poison
/// events are suspended, and the consumer behavior throws for an event it must not process now.</summary>
public sealed class InboxProtocolTests : IDisposable
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
	private readonly SqliteEventsDatabase _database = new();
	private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero));
	private readonly CommandHook _hook = new();
	private readonly ListLogger<InboxStore<DataEventInbox>> _logger = new();
	private readonly ServiceProvider _provider;

	public InboxProtocolTests() => _provider = _database.CreateProvider(
		configure: services => services
			.AddSingleton<TimeProvider>(_clock)
			.AddSingleton(_hook)
			.AddSingleton<ILogger<InboxStore<DataEventInbox>>>(_logger)
			.Configure<InboxOptions>(options => { options.MaxAttempts = 3; options.Lease = TimeSpan.FromMinutes(2); }),
		configureData: data => data.AddInterceptor<HookInterceptor>());

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact]
	public async Task Receive_ExpiredProcessingLease_IsReclaimed()
	{
		SqliteShipped shipped = New();
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
		await _database.ShiftInboxAsync(Lease + TimeSpan.FromSeconds(1));

		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
	}

	[Fact]
	public async Task Receive_LiveProcessingLease_ReportsProcessingWithItsExpiry()
	{
		SqliteShipped shipped = New();
		DateTime before = _database.DatabaseNow();
		await ReceiveAsync(shipped);
		DateTime after = _database.DatabaseNow();

		InboxReceiveResult second = await ReceiveAsync(shipped);

		Assert.Equal(EventStatus.PROCESSING, second.Status);
		Assert.InRange(second.RetryAfter!.Value, before.Add(Lease), after.Add(Lease).AddMilliseconds(1));
	}

	[Fact]
	public async Task Receive_WithoutAVisibilityTimeout_UsesTheConfiguredLease()
	{
		SqliteShipped shipped = New();
		DateTime before = _database.DatabaseNow();
		await using (AsyncServiceScope scope = _provider.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(shipped, "billing");
		}

		DateTime after = _database.DatabaseNow();

		Assert.InRange((await ReceiveAsync(shipped)).RetryAfter!.Value, before.AddMinutes(2), after.AddMinutes(2).AddMilliseconds(1));
	}

	[Fact]
	public async Task CompleteOrFail_WithAStaleClaimId_DoesNotTouchTheNewOwnersRow()
	{
		SqliteShipped shipped = New();
		InboxReceiveResult stale = await ReceiveAsync(shipped);
		await _database.ShiftInboxAsync(Lease + TimeSpan.FromSeconds(1));
		DateTime before = _database.DatabaseNow();
		InboxReceiveResult owner = await ReceiveAsync(shipped);
		DateTime after = _database.DatabaseNow();

		await using (AsyncServiceScope scope = _provider.CreateAsyncScope())
		{
			IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
			await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing") { ClaimId = stale.ClaimId });
			await inbox.FailAsync(CancellationToken.None, new FailedInboxEvent(shipped.EventId, "billing", "late") { ClaimId = stale.ClaimId });
		}

		Assert.Equal(EventStatus.ACCEPTED, owner.Status);
		Assert.NotEqual(stale.ClaimId, owner.ClaimId);
		InboxReceiveResult now = await ReceiveAsync(shipped);
		Assert.Equal(EventStatus.PROCESSING, now.Status);
		Assert.InRange(now.RetryAfter!.Value, before.Add(Lease), after.Add(Lease).AddMilliseconds(1));
	}

	[Fact]
	public async Task Behavior_CompletesUnderItsClaim()
	{
		var inbox = new RecordingInbox();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>(
			new CountingConsumer(), inbox, NullLogger<InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>>.Instance);

		await behavior.ConsumeAsync(New());

		Assert.Equal(RecordingInbox.Claim, Assert.Single(inbox.Completed).ClaimId);
	}

	[Fact]
	public async Task Behavior_CancelledAfterTheConsumerRan_CompletesAndRecordsNoFailure()
	{
		var inbox = new RecordingInbox();
		using var cancellation = new CancellationTokenSource();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CancellingConsumer>(
			new CancellingConsumer(cancellation), inbox, NullLogger<InboxEventConsumerBehavior<SqliteShipped, CancellingConsumer>>.Instance);

		await behavior.ConsumeAsync(New(), cancellation.Token);

		Assert.Single(inbox.Completed);
		Assert.Empty(inbox.Failed);
	}

	[Fact]
	public async Task Behavior_CompletionFails_LogsItAndRecordsNoFailure()
	{
		var inbox = new RecordingInbox { CompletionFailure = new InvalidOperationException("complete failed") };
		var logger = new ListLogger<InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>>();
		var consumer = new CountingConsumer();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>(consumer, inbox, logger);

		await behavior.ConsumeAsync(New());

		Assert.Equal(1, consumer.Calls);
		Assert.Empty(inbox.Failed);
		Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
	}

	[Fact]
	public async Task Receive_FailedRowBackingOff_ReportsOnErrorWithTheRetryTime()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped);
		DateTime before = _database.DatabaseNow();
		await FailAsync(shipped);
		DateTime after = _database.DatabaseNow();

		InboxReceiveResult result = await ReceiveAsync(shipped);

		Assert.Equal(EventStatus.ONERROR, result.Status);
		Assert.InRange(result.RetryAfter!.Value, before.AddSeconds(16), after.AddSeconds(24).AddMilliseconds(1));
	}

	[Fact] // G7: the inbox's retry times are spread over ±20 %, so events that failed together are not retried together
	public async Task Fail_SpreadsTheRetryTimes()
	{
		var offsets = new List<TimeSpan>();
		for (int i = 0; i < 20; i++)
		{
			SqliteShipped shipped = New();
			await ReceiveAsync(shipped);
			DateTime before = _database.DatabaseNow();
			await FailAsync(shipped);
			DateTime after = _database.DatabaseNow();
			DateTime retry = (await ReceiveAsync(shipped)).RetryAfter!.Value;
			Assert.InRange(retry, before.AddSeconds(16), after.AddSeconds(24).AddMilliseconds(1));
			offsets.Add(retry - before);
		}

		Assert.True(offsets.Max() - offsets.Min() > TimeSpan.FromSeconds(2));
	}

	[Theory] // G2: a lease (false) or a retry time (true) is compared on the database's clock: an instance ahead does not take the row early
	[InlineData(false)]
	[InlineData(true)]
	public async Task Receive_ARowNotYetDue_IsNotTaken_ByAnInstanceAhead(bool failed)
	{
		SqliteShipped shipped = New();
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);   // leased for a minute
		if (failed)
		{
			await FailAsync(shipped);   // retried in 16 to 24 s
		}

		await using ServiceProvider ahead = Instance(TimeSpan.FromDays(1));

		Assert.Equal(failed ? EventStatus.ONERROR : EventStatus.PROCESSING, (await ReceiveAsync(shipped, ahead)).Status);
	}

	[Theory] // G2: a row due on the database's clock is taken by an instance whose clock is behind (_clock is weeks behind)
	[InlineData(false)]
	[InlineData(true)]
	public async Task Receive_ARowDueOnTheDatabasesClock_IsTaken_ByAnInstanceBehind(bool failed)
	{
		SqliteShipped shipped = New();
		await using ServiceProvider ahead = Instance(TimeSpan.FromDays(1));
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped, ahead)).Status);
		if (failed)
		{
			await FailAsync(shipped, ahead);
		}

		await _database.ShiftInboxAsync(TimeSpan.FromHours(1));   // the lease (or the retry time) ran out an hour ago

		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
	}

	[Fact] // owner decision 2026-11-11: a release under the row's claim takes the attempt back and the event is due at once
	public async Task Release_UnderItsClaim_TakesBackTheAttempt_AndTheEventIsDueAtOnce()
	{
		SqliteShipped shipped = New();
		InboxReceiveResult first = await ReceiveAsync(shipped);

		await ReleaseAsync(shipped, Guid.Empty);   // no claim: nothing is released
		Assert.Equal(EventStatus.PROCESSING, (await ReceiveAsync(shipped)).Status);

		await ReleaseAsync(shipped, first.ClaimId!.Value);
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
		Assert.Equal(1, await AttemptCountAsync());   // the redelivery is the first counted attempt
	}

	[Fact] // owner decision 2026-11-11: a consumer cancelled by its caller releases its receipt; no failure is recorded
	public async Task Behavior_ConsumerCancelled_ReleasesItsReceipt_AndRecordsNoFailure()
	{
		var inbox = new RecordingInbox();
		using var cancellation = new CancellationTokenSource();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CancelledConsumer>(
			new CancelledConsumer(cancellation), inbox, NullLogger<InboxEventConsumerBehavior<SqliteShipped, CancelledConsumer>>.Instance);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => behavior.ConsumeAsync(New(), cancellation.Token));

		Assert.Equal(RecordingInbox.Claim, Assert.Single(inbox.Released).ClaimId);
		Assert.Empty(inbox.Failed);
	}

	[Fact] // the rule's boundary: an OperationCanceledException of the consumer's own (its caller's token is live) is a failure
	public async Task Behavior_ConsumerCancelledByItself_RecordsAFailure()
	{
		var inbox = new RecordingInbox();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CancelledConsumer>(
			new CancelledConsumer(cancellation: null), inbox, NullLogger<InboxEventConsumerBehavior<SqliteShipped, CancelledConsumer>>.Instance);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => behavior.ConsumeAsync(New()));

		Assert.Single(inbox.Failed);
		Assert.Empty(inbox.Released);
	}

	[Fact] // owner decision 2026-11-11: on the events unit of work, the consumer's writes are undone and its receipt released
	public async Task Behavior_OnTheEventsUnitOfWork_ConsumerCancelled_ItsWritesAreUndone_TheReceiptIsReleased()
	{
		SqliteShipped shipped = New();
		using var cancellation = new CancellationTokenSource();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ConsumeInTransactionAsync(shipped, fail: false, cancel: cancellation));

		Assert.Equal(0, await CountOutboxAsync());
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);   // due at once: no retry delay
		Assert.Equal(1, await AttemptCountAsync());
	}

	[Fact]
	public async Task Receive_TwoRetriesOfAFailedRow_OnlyOneRuns()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped);
		await FailAsync(shipped);
		await _database.ShiftInboxAsync(TimeSpan.FromMinutes(1));
		InboxReceiveResult competitor = default;
		_hook.Once(context => CommandHook.IsUpdateOf(context, "EventInbox"),
			async () => competitor = await ReceiveAsync(shipped));

		InboxReceiveResult mine = await ReceiveAsync(shipped);

		Assert.Equal(EventStatus.ACCEPTED, competitor.Status);
		Assert.Equal(EventStatus.PROCESSING, mine.Status);
	}

	[Fact]
	public async Task Receive_FailedRowWithoutNextAttempt_IsClaimed()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped);
		await FailAsync(shipped);
		await using (SqliteConnection connection = _database.OpenEventDatabase())
		await using (SqliteCommand legacy = connection.CreateCommand())
		{
			legacy.CommandText = "UPDATE \"EventInbox\" SET \"NextAttemptOn\" = NULL, \"AttemptCount\" = 0";
			await legacy.ExecuteNonQueryAsync();
		}

		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
	}

	[Fact]
	public async Task Receive_AfterMaxAttempts_IsSuspended()
	{
		SqliteShipped shipped = New();
		for (int attempt = 0; attempt < 3; attempt++)
		{
			Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
			await FailAsync(shipped);
			await _database.ShiftInboxAsync(TimeSpan.FromHours(1));
		}

		Assert.Equal(EventStatus.SUSPENDED, (await ReceiveAsync(shipped)).Status);
		Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning);
	}

	[Fact]
	public async Task Suspension_ThatMatchedNoRow_ReportsTheRowAsItIs_AndLogsNothing()
	{
		SqliteShipped shipped = New();
		InboxReceiveResult last = default;
		for (int attempt = 0; attempt < 3; attempt++)
		{
			last = await ReceiveAsync(shipped);   // the third receive holds attempt 3 (= MaxAttempts)
			if (attempt < 2)
			{
				await FailAsync(shipped);
				await _database.ShiftInboxAsync(TimeSpan.FromHours(1));
			}
		}

		await _database.ShiftInboxAsync(Lease + TimeSpan.FromSeconds(1));   // its lease expires: the next receive would suspend it...
		_hook.Once(context => CommandHook.IsUpdateOf(context, "EventInbox"), async () =>
		{
			await using AsyncServiceScope late = _provider.CreateAsyncScope();   // ...but the holder completes first
			await late.ServiceProvider.GetRequiredService<IInboxStore>()
				.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(shipped.EventId, "billing") { ClaimId = last.ClaimId });
		});
		int warnings = _logger.Entries.Count(entry => entry.Level == LogLevel.Warning);

		Assert.Equal(EventStatus.DUPLICATE, (await ReceiveAsync(shipped)).Status);   // the holder processed it (preflight P2)
		Assert.Equal(warnings, _logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
	}

	[Theory]
	[InlineData(EventStatus.PROCESSING)]
	[InlineData(EventStatus.ONERROR)]
	[InlineData(EventStatus.SUSPENDED)]
	public async Task Behavior_DeferredStatus_ThrowsWithoutRunningTheConsumer(EventStatus status)
	{
		var consumer = new CountingConsumer();
		var retryAfter = new DateTime(2026, 9, 30, 12, 1, 0, DateTimeKind.Utc);
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>(
			consumer,
			new FixedInbox(status, retryAfter),
			NullLogger<InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>>.Instance);
		SqliteShipped shipped = New();

		InboxEventDeferredException deferred = await Assert.ThrowsAsync<InboxEventDeferredException>(() => behavior.ConsumeAsync(shipped));

		Assert.Equal((shipped.EventId, "counting", status), (deferred.EventId, deferred.Consumer, deferred.Status));
		Assert.Equal(retryAfter, deferred.RetryAfter);
		Assert.Equal(0, consumer.Calls);
	}

	[Fact]
	public async Task Behavior_Duplicate_ReturnsWithoutRunningTheConsumer()
	{
		var consumer = new CountingConsumer();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>(
			consumer,
			new FixedInbox(EventStatus.DUPLICATE, retryAfter: null),
			NullLogger<InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>>.Instance);

		await behavior.ConsumeAsync(New());

		Assert.Equal(0, consumer.Calls);
	}

	[Fact]
	public async Task Behavior_OnTheEventsUnitOfWork_CommitsTheConsumersWritesWithTheCompletion()
	{
		SqliteShipped shipped = New();

		await ConsumeInTransactionAsync(shipped, fail: false);

		Assert.Equal(1, await CountOutboxAsync());
		Assert.Equal(EventStatus.DUPLICATE, (await ReceiveAsync(shipped)).Status);
	}

	[Fact]
	public async Task Behavior_OnTheEventsUnitOfWork_ConsumerFails_ItsWritesAreUndone_TheFailureIsRecorded()
	{
		SqliteShipped shipped = New();

		await Assert.ThrowsAsync<InvalidOperationException>(() => ConsumeInTransactionAsync(shipped, fail: true));

		Assert.Equal(0, await CountOutboxAsync());
		Assert.Equal(EventStatus.ONERROR, (await ReceiveAsync(shipped)).Status);
	}

	[Fact]
	public async Task Behavior_OnTheEventsUnitOfWork_ConsumerJoinsTheTransactionAndFails_TheFailureIsStillRecorded()
	{
		SqliteShipped shipped = New();

		await Assert.ThrowsAsync<InvalidOperationException>(() => ConsumeInTransactionAsync(shipped, fail: true, join: true));

		Assert.Equal(0, await CountOutboxAsync());
		Assert.Equal(EventStatus.ONERROR, (await ReceiveAsync(shipped)).Status);
	}

	[Fact]
	public async Task Behavior_OnTheEventsUnitOfWork_CompletionFails_NothingIsKept()
	{
		SqliteShipped shipped = New();

		await Assert.ThrowsAsync<InvalidOperationException>(() => ConsumeInTransactionAsync(shipped, fail: false, failCompletion: true));

		Assert.Equal(0, await CountOutboxAsync());
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped)).Status);
	}

	private async Task ConsumeInTransactionAsync(
		SqliteShipped shipped, bool fail, bool failCompletion = false, bool join = false, CancellationTokenSource? cancel = null)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork);
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, EnqueuingConsumer>(
			new EnqueuingConsumer(scope.ServiceProvider.GetRequiredService<IOutboxStore>(), fail, join ? unitOfWork : null, cancel),
			failCompletion ? new FailingCompletionInbox(inbox) : inbox,
			NullLogger<InboxEventConsumerBehavior<SqliteShipped, EnqueuingConsumer>>.Instance,
			unitOfWork);
		await behavior.ConsumeAsync(shipped, cancel?.Token ?? default);
	}

	// The attempts of the test's one inbox row (each test has a database of its own).
	private async Task<int> AttemptCountAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		DataEventInbox? row = await scope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.GetRepository<DataEventInbox>()
			.QueryFirstOrDefaultAsync(DataQuery.For<DataEventInbox>().Build());
		return row!.AttemptCount;
	}

	// Another instance over the same database, whose clock is `skew` ahead of this machine's.
	private ServiceProvider Instance(TimeSpan skew) => _database.CreateProvider(configure: services => services
		.AddSingleton<TimeProvider>(new FakeTimeProvider(DateTimeOffset.UtcNow.Add(skew))));

	private async Task<int> CountOutboxAsync()
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		int count = 0;
		await foreach (DataEventOutbox _ in scope.ServiceProvider
			.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork)
			.GetRepository<DataEventOutbox>()
			.QueryAsync(DataQuery.For<DataEventOutbox>().Build()))
		{
			count++;
		}

		return count;
	}

	// The store, except that the completion fails.
	private sealed class FailingCompletionInbox(IInboxStore inner) : IInboxStore
	{
		public Task<InboxReceiveResult> ReceiveAsync(IIntegrationEvent @event, string consumer, TimeSpan? visibilityTimeout = default, CancellationToken cancellationToken = default) =>
			inner.ReceiveAsync(@event, consumer, visibilityTimeout, cancellationToken);

		public Task CompleteAsync(CancellationToken cancellationToken, params CompletedInboxEvent[] events) =>
			throw new InvalidOperationException("complete failed");

		public Task FailAsync(CancellationToken cancellationToken, params FailedInboxEvent[] failures) =>
			inner.FailAsync(cancellationToken, failures);

		public Task ReleaseAsync(CancellationToken cancellationToken, params ReleasedInboxEvent[] events) =>
			inner.ReleaseAsync(cancellationToken, events);
	}

	// Writes through the events unit of work (an outbox row), in a transaction of its own that joins the caller's when
	// given one (as an aggregate store's append does), then fails when asked to.
	internal sealed class EnqueuingConsumer(IOutboxStore outbox, bool fail, IDataUnitOfWork? join = null, CancellationTokenSource? cancel = null)
		: IEventConsumer<SqliteShipped>, IInboxConsumer
	{
		public string Consumer => "billing";

		public async Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
		{
			IDataTransaction? transaction = join is null ? null : await join.BeginTransactionAsync(cancellationToken: cancellationToken);
			await using (transaction)
			{
				await outbox.EnqueueAsync([new SqliteShipped { Reference = "follow-up" }], cancellationToken);
				if (cancel is not null)
				{
					await cancel.CancelAsync();   // the caller stops after the consumer wrote
					cancellationToken.ThrowIfCancellationRequested();
				}

				if (fail)
				{
					throw new InvalidOperationException("consumer failed");
				}

				if (transaction is not null)
				{
					await transaction.CommitAsync(cancellationToken);
				}
			}
		}
	}

	private static SqliteShipped New() => new() { Reference = "I-1" };

	private async Task<InboxReceiveResult> ReceiveAsync(SqliteShipped shipped, ServiceProvider? provider = null)
	{
		await using AsyncServiceScope scope = (provider ?? _provider).CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(shipped, "billing", Lease);
	}

	private async Task FailAsync(SqliteShipped shipped, ServiceProvider? provider = null)
	{
		await using AsyncServiceScope scope = (provider ?? _provider).CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IInboxStore>()
			.FailAsync(CancellationToken.None, new FailedInboxEvent(shipped.EventId, "billing", "x"));
	}

	private async Task ReleaseAsync(SqliteShipped shipped, Guid claimId)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IInboxStore>()
			.ReleaseAsync(CancellationToken.None, new ReleasedInboxEvent(shipped.EventId, "billing", claimId));
	}

	// Throws OperationCanceledException: after cancelling its caller's token when given one, else on its own.
	internal sealed class CancelledConsumer(CancellationTokenSource? cancellation) : IEventConsumer<SqliteShipped>, IInboxConsumer
	{
		public string Consumer => "cancelled";

		public async Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
		{
			if (cancellation is null)
			{
				throw new OperationCanceledException("the consumer's own timeout");
			}

			await cancellation.CancelAsync();
			cancellationToken.ThrowIfCancellationRequested();
		}
	}

	internal sealed class CountingConsumer : IEventConsumer<SqliteShipped>, IInboxConsumer
	{
		public int Calls { get; private set; }

		public string Consumer => "counting";

		public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
		{
			Calls++;
			return Task.CompletedTask;
		}
	}

	// The consumer's side effects are done when the caller cancels.
	internal sealed class CancellingConsumer(CancellationTokenSource cancellation) : IEventConsumer<SqliteShipped>, IInboxConsumer
	{
		public string Consumer => "cancelling";

		public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default) => cancellation.CancelAsync();
	}

	// Like the stores: a cancelled token fails the call.
	private sealed class RecordingInbox : IInboxStore
	{
		public static readonly Guid Claim = Guid.NewGuid();

		public Exception? CompletionFailure { get; init; }

		public List<CompletedInboxEvent> Completed { get; } = [];

		public List<FailedInboxEvent> Failed { get; } = [];

		public Task<InboxReceiveResult> ReceiveAsync(IIntegrationEvent @event, string consumer, TimeSpan? visibilityTimeout = default, CancellationToken cancellationToken = default) =>
			Task.FromResult(new InboxReceiveResult(@event.EventId, EventStatus.ACCEPTED) { ClaimId = Claim });

		public Task CompleteAsync(CancellationToken cancellationToken, params CompletedInboxEvent[] events)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (CompletionFailure is not null)
			{
				throw CompletionFailure;
			}

			Completed.AddRange(events);
			return Task.CompletedTask;
		}

		public Task FailAsync(CancellationToken cancellationToken, params FailedInboxEvent[] failures)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Failed.AddRange(failures);
			return Task.CompletedTask;
		}

		public List<ReleasedInboxEvent> Released { get; } = [];

		public Task ReleaseAsync(CancellationToken cancellationToken, params ReleasedInboxEvent[] events)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Released.AddRange(events);
			return Task.CompletedTask;
		}
	}

	private sealed class FixedInbox(EventStatus status, DateTime? retryAfter) : IInboxStore
	{
		public Task<InboxReceiveResult> ReceiveAsync(IIntegrationEvent @event, string consumer, TimeSpan? visibilityTimeout = default, CancellationToken cancellationToken = default) =>
			Task.FromResult(new InboxReceiveResult(@event.EventId, status) { RetryAfter = retryAfter });

		public Task CompleteAsync(CancellationToken cancellationToken, params CompletedInboxEvent[] events) => Task.CompletedTask;

		public Task FailAsync(CancellationToken cancellationToken, params FailedInboxEvent[] failures) => Task.CompletedTask;

		public Task ReleaseAsync(CancellationToken cancellationToken, params ReleasedInboxEvent[] events) => Task.CompletedTask;
	}
}
