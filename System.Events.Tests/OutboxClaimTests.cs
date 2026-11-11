using System.Data;
using System.Events.Data;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

public sealed class OutboxClaimTests : IDisposable
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
	private readonly SqliteEventsDatabase _database = new();
	private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero));
	private readonly CommandHook _hook = new();
	private readonly CommandCounter _counter = new();
	private readonly ServiceProvider _provider;

	public OutboxClaimTests() => _provider = _database.CreateProvider(
		configure: services => services
			.AddSingleton<TimeProvider>(_clock)
			.AddSingleton(_hook)
			.AddSingleton(_counter)
			.Configure<SchedulerOptions>(options => options.EventRetryBaseDelay = TimeSpan.FromSeconds(20)),
		configureData: data => data.AddInterceptor<HookInterceptor>().AddInterceptor<CountingInterceptor>());

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact] // G1: the key is stored in a 100-character column
	public async Task Enqueue_APartitionKeyOver100Characters_Throws() =>
		await Assert.ThrowsAsync<ArgumentException>(() => WithOutboxAsync(outbox =>
			outbox.EnqueueAsync([new SqliteShipped { Reference = "long", PartitionKey = new string('k', 101) }])));

	[Fact] // G1: the outbox stores the event's key
	public async Task Enqueue_StoresThePartitionKey()
	{
		var shipped = new SqliteShipped { Reference = "keyed", PartitionKey = "order-1" };
		await WithOutboxAsync(outbox => outbox.EnqueueAsync([shipped]));

		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		DataEventOutbox row = await scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().GetRepository<DataEventOutbox>()
			.QueryFirstAsync(DataQuery.For<DataEventOutbox>().Where(e => e.KeyId == shipped.EventId).Build());
		Assert.Equal("order-1", row.PartitionKey);
	}

	[Fact]
	public async Task Claim_RowCompletedBetweenReadAndClaim_IsNotClaimed()
	{
		SqliteShipped shipped = await EnqueueAsync();
		_hook.Once(context => CommandHook.IsUpdateOf(context, "EventOutbox"),
			() => WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId)])));

		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));

		Assert.Empty(claim.Events);
	}

	[Fact]
	public async Task Claim_RowFailedBetweenReadAndClaim_WaitsForItsRetry()
	{
		SqliteShipped shipped = await EnqueueAsync();
		_hook.Once(context => CommandHook.IsUpdateOf(context, "EventOutbox"),
			() => WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "broker down")])));

		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));

		Assert.Empty(claim.Events);
	}

	[Fact]
	public async Task Claim_ExpiredLease_IsReclaimedWithAnAttemptCounted()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		_clock.Advance(Lease + TimeSpan.FromSeconds(1));

		OutboxClaim second = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));

		Assert.Equal(1, first.AttemptCounts[shipped.EventId]);
		Assert.Equal(shipped.EventId, Assert.Single(second.Events).EventId);
		Assert.Equal(2, second.AttemptCounts[shipped.EventId]);
		Assert.NotEqual(first.ClaimId, second.ClaimId);
	}

	[Fact]
	public async Task Claim_LiveLease_IsNotReclaimed()
	{
		await EnqueueAsync();
		await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		_clock.Advance(Lease - TimeSpan.FromSeconds(1));

		Assert.Empty((await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease))).Events);
	}

	[Fact]
	public async Task Claim_AtTheAttemptLimit_IsNotClaimed()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = first.ClaimId }]));
		_clock.Advance(TimeSpan.FromHours(1));

		Assert.Empty((await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1))).Events);
	}

	[Fact]
	public async Task Claim_MoreThanTheCap_ClaimsAThousand()
	{
		await WithOutboxAsync(outbox => outbox.EnqueueAsync(
			[.. Enumerable.Range(0, 1001).Select(i => (IIntegrationEvent)new SqliteShipped { Reference = $"R-{i}" })]));

		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(5000, Lease));

		Assert.Equal(OutboxStore<DataEventOutbox>.MaxClaimBatch, claim.Events.Count);
	}

	[Fact]
	public async Task Complete_WithAStaleClaimId_DoesNotTouchTheNewOwnersRow()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim stale = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		_clock.Advance(Lease + TimeSpan.FromSeconds(1));
		OutboxClaim owner = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));

		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId) { ClaimId = stale.ClaimId }]));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "late") { ClaimId = stale.ClaimId }]));
		_clock.Advance(Lease + TimeSpan.FromSeconds(1));

		// Still the owner's PROCESSING row: its lease expired, so it is reclaimed (a completed or failed row would not be).
		OutboxClaim next = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		Assert.Equal(shipped.EventId, Assert.Single(next.Events).EventId);
		Assert.Equal(3, next.AttemptCounts[shipped.EventId]);
		Assert.NotEqual(owner.ClaimId, next.ClaimId);
	}

	[Fact]
	public async Task Complete_WithAnEmptyClaimId_IsNotFenced()
	{
		// A decorator implementing only the 10.0 members gets the default ClaimAsync, whose claim id is Guid.Empty.
		SqliteShipped shipped = await EnqueueAsync();
		await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));

		await WithOutboxAsync(outbox => outbox.CompleteAsync([new CompletedOutboxEvent(shipped.EventId) { ClaimId = Guid.Empty }]));
		_clock.Advance(Lease + TimeSpan.FromSeconds(1));

		Assert.Empty((await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease))).Events);
	}

	[Fact]
	public async Task Fail_SchedulesTheRetryAfterTheBaseDelay()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = claim.ClaimId }]));

		_clock.Advance(TimeSpan.FromSeconds(19));
		Assert.Empty((await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease))).Events);
		_clock.Advance(TimeSpan.FromSeconds(2));
		Assert.Single((await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease))).Events);
	}

	[Fact]
	public async Task Release_ReturnsTheRowWithoutAnAttempt()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));

		await WithOutboxAsync(outbox => outbox.ReleaseAsync(claim.ClaimId, [shipped.EventId]));

		OutboxClaim again = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		Assert.Equal(1, again.AttemptCounts[shipped.EventId]);
	}

	[Fact]
	public async Task CountParked_CountsFailedRowsAtOrPastTheLimit()
	{
		SqliteShipped parked = await EnqueueAsync();
		await EnqueueAsync();
		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(parked.EventId, "x") { ClaimId = claim.ClaimId }]));

		Assert.Equal(1, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 1)));
		Assert.Equal(0, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 2)));
	}

	[Fact]
	public async Task CountParked_IncludesPendingRowsOverTheLimit()
	{
		SqliteShipped shipped = await EnqueueAsync();
		OutboxClaim first = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		await WithOutboxAsync(outbox => outbox.FailAsync([new FailedOutboxEvent(shipped.EventId, "x") { ClaimId = first.ClaimId }]));
		_clock.Advance(TimeSpan.FromHours(1));
		OutboxClaim second = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		await WithOutboxAsync(outbox => outbox.ReleaseAsync(second.ClaimId, [shipped.EventId]));   // PENDING with 1 attempt

		Assert.Equal(1, await WithOutboxAsync(outbox => outbox.CountParkedAsync(maxAttempts: 1)));
	}

	[Fact]
	public async Task Fail_ReadsTheAttemptsOfAllFailuresInOneQuery()
	{
		SqliteShipped[] events = [await EnqueueAsync(), await EnqueueAsync(), await EnqueueAsync()];
		OutboxClaim claim = await WithOutboxAsync(outbox => outbox.ClaimAsync(10, Lease));
		_counter.Reset();

		await WithOutboxAsync(outbox => outbox.FailAsync([.. events.Select(e => new FailedOutboxEvent(e.EventId, "x") { ClaimId = claim.ClaimId })]));

		Assert.Equal(1, _counter.Count(context => context.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)));
	}

	private async Task<SqliteShipped> EnqueueAsync()
	{
		var shipped = new SqliteShipped { Reference = Guid.NewGuid().ToString("N") };
		await WithOutboxAsync(outbox => outbox.EnqueueAsync([shipped]));
		return shipped;
	}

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
}
