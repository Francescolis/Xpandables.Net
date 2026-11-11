using System.Data;
using System.Events.Data;
using System.Events.Data.Scripts;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Text.Json;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>The outbox claim on SQLite: one statement on the database's clock, in sequence order, a key's events behind its unfinished ones.</summary>
public sealed class OutboxClaimTests : IDisposable
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
	private readonly SqliteEventsDatabase _database = new();
	private readonly CommandCounter _counter = new();
	private readonly ServiceProvider _provider;

	public OutboxClaimTests() => _provider = _database.CreateProvider(
		configure: services => services
			.AddSingleton(_counter)
			.Configure<SchedulerOptions>(options => options.EventRetryBaseDelay = TimeSpan.FromSeconds(20)),
		configureData: data => data.AddInterceptor<CountingInterceptor>());

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact] // G8: the due time of the oldest pending event, for the health check
	public async Task OldestPendingDueOn_IsTheFirstDueEventsTime()
	{
		Assert.Null(await WithOutboxAsync(outbox => outbox.GetOldestPendingDueOnAsync(maxAttempts: 5)));
		DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);
		await EnqueueAsync();

		DateTimeOffset? dueOn = await WithOutboxAsync(outbox => outbox.GetOldestPendingDueOnAsync(maxAttempts: 5));

		Assert.NotNull(dueOn);
		Assert.InRange(dueOn.Value, before, DateTimeOffset.UtcNow.AddSeconds(1));
	}

	[Fact] // G2: the claim reads and marks its rows in one statement
	public async Task Claim_IsOneStatement()
	{
		await EnqueueAsync();
		_counter.Reset();

		OutboxClaim claim = await ClaimAsync(maxEvents: 1);

		Assert.Single(claim.Events);
		Assert.Equal(1, _counter.Count(_ => true));
	}

	[Fact] // G1: the key is compared column to column, never with a string parameter (an NVARCHAR one would miss the VARCHAR index)
	public async Task Claim_BindsNoStringParameter()
	{
		await EnqueueAsync("order-1");
		_counter.Reset();

		Assert.Single((await ClaimAsync()).Events);

		Assert.NotEqual(0, _counter.Count(context => context.CommandText.Contains("p.\"PartitionKey\" = o.\"PartitionKey\"", StringComparison.Ordinal)));
		Assert.Equal(0, _counter.Count(context => context.Parameters.Any(parameter => parameter.Value is string)));
	}

	[Fact]
	public async Task Claim_ReturnsTheEnvelopesInSequenceOrder_WithTheirPayload()
	{
		SqliteShipped first = await EnqueueAsync();
		SqliteShipped second = await EnqueueAsync();

		OutboxClaim claim = await ClaimAsync();

		Assert.Equal([first.EventId, second.EventId], claim.Events.Select(e => e.EventId));
		Assert.Equal(nameof(SqliteShipped), claim.Events[0].EventName);
		Assert.Equal(first.Reference, Read(claim.Events[0]).Reference);
		Assert.Equal(1, claim.AttemptCounts[first.EventId]);
		Assert.False(claim.Contended);
	}

	[Fact] // the envelope is the stored row: a version-2 row reaches the receiver as version 2
	public async Task Claim_TheEnvelope_CarriesTheRowsVersionKeyAndTrace()
	{
		var shipped = new SqliteShipped { Reference = "R-v2", PartitionKey = "order-7", CausationId = "cause-1", CorrelationId = "corr-1" };
		await WithOutboxAsync(outbox => outbox.EnqueueAsync([shipped]));
		using (SqliteConnection connection = _database.OpenEventDatabase())
		using (SqliteCommand bump = connection.CreateCommand())
		{
			bump.CommandText = "UPDATE \"EventOutbox\" SET \"EventVersion\" = 2";
			Assert.Equal(1, bump.ExecuteNonQuery());
		}

		IntegrationEventEnvelope envelope = Assert.Single((await ClaimAsync()).Events);

		Assert.Equal(shipped.EventId, envelope.EventId);
		Assert.Equal(nameof(SqliteShipped), envelope.EventName);
		Assert.Equal(2, envelope.EventVersion);
		Assert.Equal("order-7", envelope.PartitionKey);
		Assert.Equal("cause-1", envelope.CausationId);
		Assert.Equal("corr-1", envelope.CorrelationId);
		Assert.Equal("R-v2", Read(envelope).Reference);
		Assert.Equal(shipped.EventId, Read(envelope).EventId);
	}

	[Fact] // G2: a lease is compared with the database's clock
	public async Task Claim_ALeaseExpires_OnTheDatabaseClock()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await ClaimAsync();

		await _database.ShiftOutboxAsync(Lease - TimeSpan.FromSeconds(30));
		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(60));
		OutboxClaim second = await ClaimAsync();

		Assert.Equal(shipped.EventId, Assert.Single(second.Events).EventId);
		Assert.Equal(2, second.AttemptCounts[shipped.EventId]);
		Assert.NotEqual(first.ClaimId, second.ClaimId);
	}

	[Fact]
	public async Task Claim_AtTheAttemptLimit_IsNotClaimed()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await ClaimAsync(maxAttempts: 1);
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = first.ClaimId }]));
		await _database.ShiftOutboxAsync(TimeSpan.FromHours(1));

		Assert.Empty((await ClaimAsync(maxAttempts: 1)).Events);
	}

	[Fact]
	public async Task Claim_MoreThanTheCap_ClaimsAThousand()
	{
		await WithOutboxAsync(outbox => outbox.EnqueueAsync(
			[.. Enumerable.Range(0, 1001).Select(i => (IIntegrationEvent)new SqliteShipped { Reference = $"R-{i}" })]));

		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(5000, Lease));

		Assert.Equal(OutboxStore<DataEventOutbox>.MaxClaimBatch, claim.Events.Count);
	}

	[Fact] // G1: a key's events are claimed in order; a failed one holds back its key, not the others
	public async Task Claim_KeyedEvents_InOrder_AndAFailedEventHoldsItsKeyBack()
	{
		SqliteShipped a1 = await EnqueueAsync("A");
		SqliteShipped a2 = await EnqueueAsync("A");
		SqliteShipped b1 = await EnqueueAsync("B");
		OutboxClaim claim = await ClaimAsync();
		Assert.Equal([a1.EventId, a2.EventId, b1.EventId], claim.Events.Select(e => e.EventId));

		// A1 fails (its retry waits), A2 was not attempted (released), B1 is delivered; B2 arrives.
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(a1.EventId, "x") { ClaimId = claim.ClaimId }]));
		await WithOutboxAsync(outbox => outbox.ReleaseAsync(claim.ClaimId, [a2.EventId]));
		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(b1.EventId) { ClaimId = claim.ClaimId }]));
		SqliteShipped b2 = await EnqueueAsync("B");

		OutboxClaim onlyB = await ClaimAsync();
		Assert.Equal([b2.EventId], onlyB.Events.Select(e => e.EventId));
		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(b2.EventId) { ClaimId = onlyB.ClaimId }]));

		await _database.ShiftOutboxAsync(TimeSpan.FromHours(1));   // A1's retry is due
		Assert.Equal([a1.EventId, a2.EventId], (await ClaimAsync()).Events.Select(e => e.EventId));
	}

	[Fact] // G1: a parked event holds its key back, unless SkipParkedInOrdering
	public async Task Claim_AParkedEvent_HoldsItsKeyBack_UnlessSkipParkedInOrdering()
	{
		SqliteShipped a1 = await EnqueueAsync("A");
		SqliteShipped a2 = await EnqueueAsync("A");
		OutboxClaim claim = await ClaimAsync(maxAttempts: 1);
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(a1.EventId, "poison") { ClaimId = claim.ClaimId }]));
		await WithOutboxAsync(outbox => outbox.ReleaseAsync(claim.ClaimId, [a2.EventId]));
		await _database.ShiftOutboxAsync(TimeSpan.FromHours(1));

		Assert.Empty((await ClaimAsync(maxAttempts: 1)).Events);

		await using ServiceProvider skipping = _database.CreateProvider(configure: services =>
			services.Configure<SchedulerOptions>(options => options.SkipParkedInOrdering = true));
		await using AsyncServiceScope scope = skipping.CreateAsyncScope();
		OutboxClaim passed = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, Lease, maxAttempts: 1);
		Assert.Equal([a2.EventId], passed.Events.Select(e => e.EventId));
	}

	[Fact] // G1: with SkipParkedInOrdering, an event on its last attempt under a live lease still holds its key back
	public async Task Claim_SkipParkedInOrdering_AnEventOnItsLastAttempt_HoldsItsKeyWhileLeased()
	{
		await using ServiceProvider skipping = _database.CreateProvider(configure: services => services
			.Configure<SchedulerOptions>(options => options.SkipParkedInOrdering = true));
		SqliteShipped a1 = await EnqueueAsync("A");
		SqliteShipped a2 = await EnqueueAsync("A");
		OutboxClaim last = await WithOutboxAsync(skipping, outbox => outbox.ClaimAsync(1, Lease, maxAttempts: 1));
		Assert.Equal([a1.EventId], last.Events.Select(e => e.EventId));

		Assert.Empty((await WithOutboxAsync(skipping, outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1))).Events);

		await WithOutboxAsync(skipping, outbox => outbox.FailAsync([new FailedOutboxEvent(a1.EventId, "poison") { ClaimId = last.ClaimId }]));
		OutboxClaim passed = await WithOutboxAsync(skipping, outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1));
		Assert.Equal([a2.EventId], passed.Events.Select(e => e.EventId));
	}

	[Fact] // G2: the lease is written on the database's clock: an instance whose clock is behind does not write it expired
	public async Task Claim_TheLease_IsOnTheDatabaseClock_NotTheInstances()
	{
		await using ServiceProvider behind = SkewedProvider(TimeSpan.FromHours(-1));
		SqliteShipped shipped = await EnqueueAsync();
		Assert.Single((await WithOutboxAsync(behind, outbox => outbox.ClaimAsync(10, Lease))).Events);

		Assert.Empty((await ClaimAsync()).Events);
		Assert.Equal(1, (await RowAsync(shipped.EventId)).AttemptCount);
	}

	[Fact] // G2: the retry time is written on the database's clock: an instance whose clock is ahead does not push it back
	public async Task Fail_TheRetryTime_IsOnTheDatabaseClock_NotTheInstances()
	{
		await using ServiceProvider ahead = SkewedProvider(TimeSpan.FromHours(1));
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(ahead, outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = claim.ClaimId }]));

		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(30));

		Assert.Equal(shipped.EventId, Assert.Single((await ClaimAsync()).Events).EventId);
	}

	[Fact] // G2: the next due time is read on the database's clock
	public async Task NextDueOn_IsOnTheDatabaseClock_NotTheInstances()
	{
		await using ServiceProvider behind = SkewedProvider(TimeSpan.FromHours(-1));
		await using ServiceProvider ahead = SkewedProvider(TimeSpan.FromHours(1));
		DateTimeOffset notBefore = new(DateTimeOffset.UtcNow.UtcTicks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);
		notBefore = notBefore.AddMinutes(10);
		await WithOutboxAsync(behind, async outbox => { await outbox.EnqueueAsync([new SqliteShipped { Reference = "due", NotBefore = notBefore }]); return 0; });

		Assert.Equal(notBefore, await WithOutboxAsync(ahead, outbox => outbox.GetNextDueOnAsync()));
	}

	[Fact] // G2: a live lease is read on the database's clock: an instance whose clock is ahead does not count it parked
	public async Task CountParked_ALiveLease_IsOnTheDatabaseClock_NotTheInstances()
	{
		await using ServiceProvider ahead = SkewedProvider(TimeSpan.FromHours(1));
		await EnqueueAsync();
		await ClaimAsync(maxAttempts: 1);

		Assert.Equal(0, await WithOutboxAsync(ahead, outbox => outbox.CountParkedAsync(maxAttempts: 1)));
	}

	[Fact]
	public async Task Complete_WithAStaleClaimId_DoesNotTouchTheNewOwnersRow()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim stale = await ClaimAsync();
		await _database.ShiftOutboxAsync(Lease + TimeSpan.FromSeconds(1));
		OutboxClaim owner = await ClaimAsync();

		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId) { ClaimId = stale.ClaimId }]));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "late") { ClaimId = stale.ClaimId }]));
		await _database.ShiftOutboxAsync(Lease + TimeSpan.FromSeconds(1));

		// Still the owner's PROCESSING row: its lease expired, so it is reclaimed (a completed or failed row would not be).
		OutboxClaim next = await ClaimAsync();
		Assert.Equal(shipped.EventId, Assert.Single(next.Events).EventId);
		Assert.Equal(3, next.AttemptCounts[shipped.EventId]);
		Assert.NotEqual(owner.ClaimId, next.ClaimId);
	}

	[Fact]
	public async Task Complete_WithAnEmptyClaimId_IsNotFenced()
	{
		SqliteShipped shipped = await EnqueueAsync();
		await ClaimAsync();

		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId) { ClaimId = Guid.Empty }]));
		await _database.ShiftOutboxAsync(Lease + TimeSpan.FromSeconds(1));

		Assert.Empty((await ClaimAsync()).Events);
	}

	[Fact] // G2: the retry is due on the database's clock
	public async Task Fail_SchedulesTheRetryAfterTheBaseDelay()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = claim.ClaimId }]));

		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(10));
		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(20));
		Assert.Single((await ClaimAsync()).Events);
	}

	[Fact] // G7: a deferral reschedules the event at its RetryAfter without counting an attempt
	public async Task Defer_ReschedulesAtTheRetryTime_WithoutAnAttempt()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		// Whole seconds, as NextDueOn_IsOnTheDatabaseClock_NotTheInstances does: the stored text round-trips exactly.
		DateTime retryAfter = new DateTime(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc).AddMinutes(10);

		await WithOutboxAsync(outbox => outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, retryAfter, "busy") { ClaimId = claim.ClaimId }]));

		DataEventOutbox row = await RowAsync(shipped.EventId);
		Assert.Equal(0, row.AttemptCount);
		Assert.Equal(1, row.DeferralCount);
		Assert.Equal(retryAfter, DateTime.SpecifyKind(row.NextAttemptOn!.Value, DateTimeKind.Utc));
		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromMinutes(11));
		Assert.Equal(1, (await ClaimAsync()).AttemptCounts[shipped.EventId]);
	}

	[Fact] // G7: past MaxDeferrals a deferral counts as an attempt
	public async Task Defer_PastMaxDeferrals_CountsTheAttempt()
	{
		await using ServiceProvider bounded = _database.CreateProvider(configure: services =>
			services.Configure<SchedulerOptions>(options => options.MaxDeferrals = 1));
		SqliteShipped shipped = await EnqueueAsync();

		async Task ClaimAndDeferAsync()
		{
			await using AsyncServiceScope scope = bounded.CreateAsyncScope();
			IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
			OutboxClaim claim = await outbox.ClaimAsync(10, Lease);
			await outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, null, "busy") { ClaimId = claim.ClaimId }]);
			await _database.ShiftOutboxAsync(TimeSpan.FromHours(1));
		}

		await ClaimAndDeferAsync();   // under the bound: the attempt is taken back
		await ClaimAndDeferAsync();   // at the bound: it counts

		DataEventOutbox row = await RowAsync(shipped.EventId);
		Assert.Equal(1, row.AttemptCount);
		Assert.Equal(2, row.DeferralCount);
	}

	[Fact] // G7: without a RetryAfter, the deferral waits the base delay on the database's clock
	public async Task Defer_WithoutARetryTime_WaitsTheBaseDelay()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, null, "busy") { ClaimId = claim.ClaimId }]));

		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(15));
		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(10));
		Assert.Single((await ClaimAsync()).Events);
	}

	[Fact] // G7: the deferral's due time is written on the database's clock: an instance whose clock is ahead does not push it back
	public async Task Defer_WithoutARetryTime_IsOnTheDatabaseClock_NotTheInstances()
	{
		await using ServiceProvider ahead = SkewedProvider(TimeSpan.FromHours(1));
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(ahead, async outbox =>
		{
			await outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, null, "busy") { ClaimId = claim.ClaimId }]);
			return 0;
		});

		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(25));

		Assert.Equal(shipped.EventId, Assert.Single((await ClaimAsync()).Events).EventId);
	}

	[Fact] // G7: only a row being processed is deferred: a delivered one keeps its status and its attempt
	public async Task Defer_ADeliveredEvent_IsNotTouched()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId) { ClaimId = claim.ClaimId }]));

		await WithOutboxAsync(outbox => outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, null, "busy")]));

		DataEventOutbox row = await RowAsync(shipped.EventId);
		Assert.Equal(nameof(EventStatus.PROCESSED), row.Status);
		Assert.Equal(1, row.AttemptCount);
		Assert.Equal(0, row.DeferralCount);
	}

	[Fact] // G7: the retry times are spread over ±20 %, so events that failed together are not retried together
	public async Task Fail_SpreadsTheRetryTimes()
	{
		for (int i = 0; i < 20; i++)
		{
			await EnqueueAsync();
		}

		OutboxClaim claim = await ClaimAsync(maxEvents: 20);
		await WithOutboxAsync(outbox => outbox.FailAsync([.. claim.Events.Select(e => new FailedOutboxEvent(e.EventId, "x") { ClaimId = claim.ClaimId })]));

		var retries = new List<DateTime>();
		foreach (IntegrationEventEnvelope @event in claim.Events)
		{
			retries.Add((await RowAsync(@event.EventId)).NextAttemptOn!.Value);
		}

		// Without jitter the 20 retry times differ only by the time the 20 updates took (milliseconds).
		Assert.True(retries.Max() - retries.Min() > TimeSpan.FromSeconds(2));
	}

	[Fact]
	public async Task Release_ReturnsTheRowWithoutAnAttempt()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();

		await WithOutboxAsync(outbox => outbox.ReleaseAsync(claim.ClaimId, [shipped.EventId]));

		OutboxClaim again = await ClaimAsync();
		Assert.Equal(1, again.AttemptCounts[shipped.EventId]);
	}

	[Fact]
	public async Task CountParked_CountsFailedRowsAtOrPastTheLimit()
	{
		SqliteShipped parked = await EnqueueAsync();
		await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(parked.EventId, "x") { ClaimId = claim.ClaimId }]));

		Assert.Equal(1, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 1)));
		Assert.Equal(0, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 2)));
	}

	[Fact]
	public async Task CountParked_IncludesPendingRowsOverTheLimit()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = first.ClaimId }]));
		await _database.ShiftOutboxAsync(TimeSpan.FromHours(1));
		OutboxClaim second = await ClaimAsync();
		await WithOutboxAsync(outbox => outbox.ReleaseAsync(second.ClaimId, [shipped.EventId]));   // PENDING with 1 attempt

		Assert.Equal(1, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 1)));
	}

	[Fact]
	public async Task Fail_ReadsTheAttemptsOfAllFailuresInOneQuery()
	{
		SqliteShipped[] events = [await EnqueueAsync(), await EnqueueAsync(), await EnqueueAsync()];
		OutboxClaim claim = await ClaimAsync();
		_counter.Reset();

		await WithOutboxAsync(outbox => outbox.FailAsync([.. events.Select(e => new FailedOutboxEvent(e.EventId, "x") { ClaimId = claim.ClaimId })]));

		Assert.Equal(1, _counter.Count(context => context.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)));
	}

	[Fact] // hand-written SQL follows the database's own definition: here the schema as an attached SQLite database
	public async Task Claim_UsesTheDatabasesOwnDefinition_ForAnAttachedSchema()
	{
		string attached = Path.Combine(Path.GetTempPath(), $"outbox-attached-{Guid.NewGuid():N}.db");
		string main;
		using (SqliteConnection connection = _database.OpenEventDatabase())
		{
			main = connection.ConnectionString;
		}

		try
		{
			_ = await SqliteEventsDatabase.ExecuteAsync($"Data Source={attached};Pooling=False", new SqliteEventTableScripts().GetCreateAllTablesScript());
			await using var source = new AttachingDataSource(main, attached);
			await using ServiceProvider provider = _database.CreateProvider(
				configureData: data => data.UseSqlDialect(new SqliteDialect { SchemaAsAttachedDatabase = true }),
				dataSource: source);
			var shipped = new SqliteShipped { Reference = "attached" };
			await using (AsyncServiceScope seed = provider.CreateAsyncScope())
			{
				await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([shipped]);
			}

			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			OutboxClaim claim = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, Lease);

			Assert.Equal(shipped.EventId, Assert.Single(claim.Events).EventId);   // a built-in definition reads the main database's empty outbox
		}
		finally
		{
			SqliteConnection.ClearAllPools();
			File.Delete(attached);
		}
	}

	[Fact] // G1: the key is stored in a 100-character column
	public async Task Enqueue_APartitionKeyOver100Characters_Throws() =>
		await Assert.ThrowsAsync<ArgumentException>(() => WithOutboxAsync(outbox =>
			outbox.EnqueueAsync([new SqliteShipped { Reference = "long", PartitionKey = new string('k', 101) }])));

	[Fact] // review minor: a RetryAfter later than EventRetryMaxDelay (10 min) waits that delay, so it neither hides the event nor holds its key back
	public async Task Defer_AFarRetryTime_IsBoundedByTheLongestRetryDelay()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();

		await WithOutboxAsync(outbox => outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, DateTime.UtcNow.AddDays(2), "busy") { ClaimId = claim.ClaimId }]));

		DateTime due = DateTime.SpecifyKind((await RowAsync(shipped.EventId)).NextAttemptOn!.Value, DateTimeKind.Utc);
		Assert.InRange(due, DateTime.UtcNow.AddMinutes(9), DateTime.UtcNow.AddMinutes(11));
	}

	[Fact] // review minor: a RetryAfter already past waits the retry delay, rather than redelivering at every tick
	public async Task Defer_ARetryTimeAlreadyPast_WaitsTheRetryDelay()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();

		await WithOutboxAsync(outbox => outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, DateTime.UtcNow.AddHours(-1), "busy") { ClaimId = claim.ClaimId }]));

		Assert.Empty((await ClaimAsync()).Events);
		await _database.ShiftOutboxAsync(TimeSpan.FromSeconds(25));
		Assert.Equal(shipped.EventId, Assert.Single((await ClaimAsync()).Events).EventId);
	}

	[Fact] // review minor: DeferAsync returns the deferrals that counted as an attempt (past MaxDeferrals), for the parked count
	public async Task Defer_ReturnsTheDeferralsThatCounted()
	{
		await using ServiceProvider bounded = _database.CreateProvider(configure: services =>
			services.Configure<SchedulerOptions>(options => options.MaxDeferrals = 1));
		SqliteShipped shipped = await EnqueueAsync();
		var counted = new List<IReadOnlyCollection<Guid>>();
		for (int i = 0; i < 2; i++)
		{
			await using AsyncServiceScope scope = bounded.CreateAsyncScope();
			IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
			OutboxClaim claim = await outbox.ClaimAsync(10, Lease);
			counted.Add(await outbox.DeferAsync([new DeferredOutboxEvent(shipped.EventId, null, "busy") { ClaimId = claim.ClaimId }]));
			await _database.ShiftOutboxAsync(TimeSpan.FromHours(1));
		}

		Assert.Empty(counted[0]);
		Assert.Equal(shipped.EventId, Assert.Single(counted[1]));
	}

	[Fact] // review minor: every NotBefore is stored and compared on the database's clock; one already past is no wait
	public async Task Enqueue_ANotBeforeAlreadyPast_IsStored_AndTheEventIsClaimable()
	{
		DateTimeOffset notBefore = new(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);
		notBefore = notBefore.AddHours(-1);
		var shipped = new SqliteShipped { Reference = "past", NotBefore = notBefore };
		await WithOutboxAsync(outbox => outbox.EnqueueAsync([shipped]));

		Assert.Equal(notBefore.UtcDateTime, DateTime.SpecifyKind((await RowAsync(shipped.EventId)).NextAttemptOn!.Value, DateTimeKind.Utc));
		Assert.Equal(shipped.EventId, Assert.Single((await ClaimAsync()).Events).EventId);
	}

	[Fact] // G1: the outbox stores the event's key
	public async Task Enqueue_StoresThePartitionKey()
	{
		SqliteShipped shipped = await EnqueueAsync("order-1");

		Assert.Equal("order-1", (await RowAsync(shipped.EventId)).PartitionKey);
	}

	private async Task<SqliteShipped> EnqueueAsync(string? partitionKey = null)
	{
		var shipped = new SqliteShipped { Reference = Guid.NewGuid().ToString("N"), PartitionKey = partitionKey };
		await WithOutboxAsync(outbox => outbox.EnqueueAsync([shipped]));
		return shipped;
	}

	private Task<OutboxClaim> ClaimAsync(int maxEvents = 10, int? maxAttempts = null) =>
		WithOutboxAsync(outbox => outbox.ClaimAsync(maxEvents, Lease, maxAttempts));

	private async Task<DataEventOutbox> RowAsync(Guid eventId)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().GetRepository<DataEventOutbox>()
			.QueryFirstAsync(DataQuery.For<DataEventOutbox>().Where(e => e.KeyId == eventId).Build());
	}

	private static SqliteShipped Read(IntegrationEventEnvelope envelope) =>
		JsonSerializer.Deserialize(envelope.Payload.Span, SqliteEventsJsonContext.Default.SqliteShipped)!;

	private async Task<T> WithOutboxAsync<T>(Func<IOutboxStore, Task<T>> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await action(scope.ServiceProvider.GetRequiredService<IOutboxStore>());
	}

	private async Task WithOutboxAsync(Func<IOutboxStore, Task> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		await action(scope.ServiceProvider.GetRequiredService<IOutboxStore>());
	}

	// An instance whose clock is off the database's by skew.
	private ServiceProvider SkewedProvider(TimeSpan skew) => _database.CreateProvider(configure: services => services
		.AddSingleton<TimeProvider>(new FakeTimeProvider(DateTimeOffset.UtcNow + skew))
		.Configure<SchedulerOptions>(options => options.EventRetryBaseDelay = TimeSpan.FromSeconds(20)));

	private static async Task<T> WithOutboxAsync<T>(ServiceProvider provider, Func<IOutboxStore, Task<T>> action)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return await action(scope.ServiceProvider.GetRequiredService<IOutboxStore>());
	}
}
