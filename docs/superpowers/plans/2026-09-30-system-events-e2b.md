# System.Events review E2b Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the delivery paths of Xpandables.Events reliable: the outbox scheduler claims, leases, retries and parks events without double deliveries or silent loss; the inbox never acknowledges an event it did not process; subscriptions survive their creator's scope and failures and do not skip events committed out of order; a lost version race surfaces as one catchable exception.

**Architecture:** `OutboxStore` gets one claim core (`ClaimAsync`) whose eligibility condition is written once and repeated in the claiming `UPDATE`, counts the attempt at claim time and fences `Complete`/`Fail`/`Release` by claim id. `Scheduler` claims in its own scope, then publishes with `Parallel.ForEachAsync`, one DI scope per event, a hard per-event timeout, parking and a health rule based on the claimed count. `InboxStore` claims retries with one conditional update, inserts under a savepoint inside a transaction, suspends after `MaxAttempts`; the consumer behavior throws `InboxEventDeferredException` instead of acknowledging. `EventStore` subscriptions become one polling loop that runs each poll in its own scope, survives errors and honours a commit lag; appends throw `EventStreamConcurrencyException`. `TimeProvider` drives every clock read.

**Tech Stack:** .NET 10, C# latest, Xpandables.Data 10.1.0 (DataQuery/DataUpdater, savepoints) over SQLite (Microsoft.Data.Sqlite 10.0.0) and, in integration tests, SQL Server 2022 and PostgreSQL 16 through Testcontainers 4.6.0; xUnit 2.9.3; Microsoft.Extensions.TimeProvider.Testing (test project only).

**Spec:** `docs/superpowers/specs/2026-09-30-system-events-e2b-design.md`

## Global Constraints

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Events — E2b`) and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Public members are not deleted for lack of in-repo usage; interface additions are default interface members so that custom implementations keep compiling.
- System.Events is `IsAotCompatible`; libraries build with 0 warnings.
- New constructor dependencies are optional parameters with a `null` default (`TimeProvider? timeProvider = null` → `TimeProvider.System`; options → defaults; logger → `NullLogger`), so DI, `ActivatorUtilities` factories and existing `new` calls keep working.
- Files keep UTF-8 BOM + CRLF: after a shell edit run `python $W/crlf.py <file>`; prefer the Write/Edit tools for C# (repo C# is tab-indented).
- Tests run in the `mcr.microsoft.com/dotnet/sdk:10.0` container (Smart App Control blocks local test DLLs); integration tests also mount the Docker socket.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; nothing is pushed.

`$W` is `.superpowers/sdd/2026-09-30-system-events-e2b`. The review findings the spec cites are in `.superpowers/e2-findings/*.md` (scheduler #1–#15, publish-consume #3/#11/#14, persistence #11/#12/#15, domain #12).

## Review Focus

1. A worker that loses its lease while its consumer is still running (slow broker): its late `CompleteAsync`/`FailAsync` must not touch the row now held by the new owner, and the event is not marked processed twice — pinned by `Complete_WithAStaleClaimId_DoesNotTouchTheNewOwnersRow` (Task 1).
2. `MaxSchedulerRetries` lowered at runtime below the attempt count of rows already in flight: those rows are neither claimed again nor lost — they count as parked and show in health — pinned by `CountParked_CountsFailedRowsAtOrPastTheLimit` (Task 1) with `maxAttempts` passed per call.
3. The inbox receive for an event whose row was written by the 10.0 library (`AttemptCount` 0, `ONERROR`, `NextAttemptOn` null): treated as due, claimed once, attempt counted — pinned by `Receive_FailedRowWithoutNextAttempt_IsClaimed` (Task 4).
4. A subscription whose `OnEvent` always throws for one event (poison): the loop keeps retrying with a capped backoff, logs each failure, and never advances past or silently drops it; disposing it returns promptly — pinned by `Subscription_OnEventThrows_IsLoggedAndRetried` and `Subscription_Dispose_ReturnsWhileBackingOff` (Task 5).
5. An append inside an outer PostgreSQL transaction that loses the version race: the outer transaction is still usable after the `EventStreamConcurrencyException` (savepoint rolled back, not the whole transaction) — pinned by `LostRace_InsideATransaction_LeavesTheTransactionUsable` (Task 7, both dialects).

---

### Task 0: Workspace and baseline

- [ ] **Step 1:** Create `$W` and copy `crlf.py`, `green.sh` and `integration.sh` from `.superpowers/sdd/2026-09-29-system-events-e2a/`, replacing `W=.superpowers/sdd/2026-09-29-system-events-e2a` with `W=.superpowers/sdd/2026-09-30-system-events-e2b` in both scripts.
- [ ] **Step 2:** Run `bash $W/green.sh > $W/baseline.log 2>&1; tail -6 $W/baseline.log`. Expected: `System.Generators: 0 Warning(s) 0 Error(s)`, `System.Events: 0 Warning(s) 0 Error(s)`, both test projects `Passed!`. Record the counts in the ledger.

---

### Task 1: Outbox claim, fencing, retry delay, release, parked count

**Files:**
- Modify: `System.Events/IntegrationEvents/IOutboxStore.cs`, `System.Events/Data/OutboxStore.cs`, `System.Events/IntegrationEvents/SchedulerOptions.cs`, `System.Events/IntegrationEvents/SchedulerBackoff.cs`, `System.Events.Tests/System.Events.Tests.csproj`, `System.Events.Tests/Support/SqliteEventsDatabase.cs`
- Create: `System.Events.Tests/Support/CommandHook.cs`, `System.Events.Tests/OutboxClaimTests.cs`

**Interfaces — Produces:**
- `public sealed record OutboxClaim(Guid ClaimId, IReadOnlyList<IIntegrationEvent> Events)` with `public IReadOnlyDictionary<Guid, int> AttemptCounts { get; init; }` (empty by default; the attempt count of each claimed event, this claim included).
- `IOutboxStore.ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default) → Task<OutboxClaim>` (DIM over `DequeueAsync`, `ClaimId = Guid.Empty`).
- `IOutboxStore.ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) → Task` (DIM: `Task.CompletedTask`).
- `IOutboxStore.CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) → Task<long?>` (DIM: `null`).
- `CompletedOutboxEvent.ClaimId` / `FailedOutboxEvent.ClaimId`: `public Guid? ClaimId { get; init; }`.
- `SchedulerOptions.ClaimLease` (`TimeSpan?`), `EventRetryBaseDelay` (`TimeSpan`, 20 s), `EventRetryMaxDelay` (`TimeSpan`, 10 min); `BatchSize` `[Range(1, 1000)]`.
- `SchedulerBackoff.GetRetryDelay(int attempt, TimeSpan baseDelay, TimeSpan maxDelay) → TimeSpan` (no jitter: `min(base × 2^(attempt−1), max)`, `TimeSpan.Zero` for `attempt <= 0`).
- `SchedulerOptions.MaxBatchSize` = 1000 (`public const int`); `OutboxStore<T>.MaxClaimBatch` = `SchedulerOptions.MaxBatchSize` (`public const int`).
- Test support: `CommandHook` (singleton) + `HookInterceptor`; `SqliteEventsDatabase.CreateProvider(..., Action<DataBuilder>? configureData = null)`.

- [ ] **Step 1: Test support.** Add `<PackageReference Include="Microsoft.Extensions.TimeProvider.Testing" Version="10.0.0" />` to the test csproj (if restore fails, take the newest 10.x the feed has and ledger it). Extend `SqliteEventsDatabase.CreateProvider` with a last parameter `Action<DataBuilder>? configureData = null`, invoked inside the `AddXData` lambda right after `UseDataSource(...)` (`DataBuilder` is the type of that lambda's parameter; add its `using`). Create `Support/CommandHook.cs`:

```csharp
using System.Data;

namespace System.Events.Tests.Support;

/// <summary>Runs an action once, just before the first command that matches, to interleave a competing writer.</summary>
internal sealed class CommandHook
{
	private Func<DataCommandContext, bool>? _match;
	private Func<Task>? _action;

	public void Once(Func<DataCommandContext, bool> match, Func<Task> action) => (_match, _action) = (match, action);

	public async ValueTask RunAsync(DataCommandContext context)
	{
		if (_match is { } match && match(context) && Interlocked.Exchange(ref _action, null) is { } action)
		{
			await action();
		}
	}

	public static bool IsUpdateOf(DataCommandContext context, string table) =>
		context.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
		&& context.CommandText.Contains(table, StringComparison.Ordinal);
}

internal sealed class HookInterceptor(CommandHook hook) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default) => hook.RunAsync(context);
	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;
	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}
```

- [ ] **Step 2: Failing tests** — `System.Events.Tests/OutboxClaimTests.cs`:

```csharp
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
	private readonly ServiceProvider _provider;

	public OutboxClaimTests() => _provider = _database.CreateProvider(
		configure: services => services
			.AddSingleton<TimeProvider>(_clock)
			.AddSingleton(_hook)
			.Configure<SchedulerOptions>(options => options.EventRetryBaseDelay = TimeSpan.FromSeconds(20)),
		configureData: data => data.AddInterceptor<HookInterceptor>());

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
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

		Assert.Equal(OutboxStore<Data.DataEventOutbox>.MaxClaimBatch, claim.Events.Count);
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
```

Also add to `SchedulerBackoffTests.cs`:

```csharp
	[Theory]
	[InlineData(0, 0)]
	[InlineData(1, 20)]
	[InlineData(2, 40)]
	[InlineData(6, 600)]   // 640 s capped at 10 min
	public void GetRetryDelay_DoublesFromTheBaseUpToTheCap(int attempt, int expectedSeconds) =>
		Assert.Equal(TimeSpan.FromSeconds(expectedSeconds),
			SchedulerBackoff.GetRetryDelay(attempt, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(10)));
```

- [ ] **Step 3: Run RED.** `bash $W/green.sh "FullyQualifiedName~OutboxClaimTests|FullyQualifiedName~SchedulerBackoffTests" > $W/t1-red.log 2>&1; tail -20 $W/t1-red.log`. Expected: compile errors in System.Events.Tests (`ClaimAsync`, `OutboxClaim`, `ClaimId`, `ReleaseAsync`, `CountParkedAsync`, `MaxClaimBatch`, `EventRetryBaseDelay`, `GetRetryDelay` do not exist).

- [ ] **Step 4: Interface and options.** In `IOutboxStore.cs`:

```csharp
/// <summary>Represents a failed outbox event.</summary>
public readonly record struct FailedOutboxEvent(Guid EventId, string Error)
{
	/// <summary>The claim the event was processed under; when set, only a row still holding that claim is updated.</summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>Represents a completed outbox event.</summary>
public readonly record struct CompletedOutboxEvent(Guid EventId)
{
	/// <summary>The claim the event was processed under; when set, only a row still holding that claim is updated.</summary>
	public Guid? ClaimId { get; init; }
}

/// <summary>A batch of outbox events claimed by one worker.</summary>
/// <param name="ClaimId">The claim id (<see cref="Guid.Empty"/> when the store does not fence by claim).</param>
/// <param name="Events">The claimed events, in enqueue order.</param>
public sealed record OutboxClaim(Guid ClaimId, IReadOnlyList<IIntegrationEvent> Events)
{
	/// <summary>The attempt count of each claimed event, this claim included (empty when the store does not report it).</summary>
	public IReadOnlyDictionary<Guid, int> AttemptCounts { get; init; } = new Dictionary<Guid, int>();
}
```

Keep the existing XML docs on the structs' positional members. Add to `IOutboxStore` (with XML docs saying what each default does):

```csharp
	Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default) =>
		ClaimByDequeueAsync(maxEvents, lease, maxAttempts, cancellationToken);

	Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

	Task<long?> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
		Task.FromResult<long?>(null);

	private async Task<OutboxClaim> ClaimByDequeueAsync(int maxEvents, TimeSpan lease, int? maxAttempts, CancellationToken cancellationToken) =>
		new(Guid.Empty, await DequeueAsync(maxEvents, lease, maxAttempts, cancellationToken).ConfigureAwait(false));
```

`ReleaseAsync` doc: "Returns claimed events that were never attempted: pending again, claim cleared, the claim's attempt taken back. The default does nothing: the rows are reclaimed when their lease expires." `CountParkedAsync` doc: "Counts the events that failed `maxAttempts` times and are no longer retried; `null` when the store cannot tell."

In `SchedulerOptions`: add `public const int MaxBatchSize = 1000;` (doc: "the most events one claim returns: one query parameter per claimed id"), change `BatchSize` to `[Range(1, MaxBatchSize)]` and document the cap; add

```csharp
	/// <summary>How long a claimed batch stays owned by this worker before another may reclaim it. When <see langword="null"/>,
	/// <c>max(5 min, ceil(BatchSize / MaxConcurrentProcessors) × EventProcessingTimeout)</c>.</summary>
	public TimeSpan? ClaimLease { get; set; }

	/// <summary>The delay before the first retry of a failed event; it doubles per attempt up to <see cref="EventRetryMaxDelay"/>.</summary>
	public TimeSpan EventRetryBaseDelay { get; set; } = TimeSpan.FromSeconds(20);

	/// <summary>The longest delay between two retries of a failed event.</summary>
	public TimeSpan EventRetryMaxDelay { get; set; } = TimeSpan.FromMinutes(10);
```

In `SchedulerBackoff` add

```csharp
	/// <summary>The delay before retrying an event after its <paramref name="attempt"/>-th attempt failed: <paramref name="baseDelay"/>
	/// doubled per attempt, capped at <paramref name="maxDelay"/>, without jitter.</summary>
	public static TimeSpan GetRetryDelay(int attempt, TimeSpan baseDelay, TimeSpan maxDelay)
	{
		if (attempt <= 0)
		{
			return TimeSpan.Zero;
		}

		double ms = baseDelay.TotalMilliseconds * Math.Pow(2, Math.Min(attempt - 1, 20));
		return TimeSpan.FromMilliseconds(Math.Min(ms, maxDelay.TotalMilliseconds));
	}
```

- [ ] **Step 5: OutboxStore.** Constructor gains optional parameters, fields `_clock` and `_options`:

```csharp
	public OutboxStore(
		IDataUnitOfWork unitOfWork,
		IEventConverterProvider converterFactory,
		IIntegrationEventEnricher eventEnricher,
		IOptionsMonitor<SchedulerOptions>? schedulerOptions = null,
		TimeProvider? timeProvider = null)
	// (the existing null checks and assignments stay)
		_options = schedulerOptions;
		_clock = timeProvider ?? TimeProvider.System;

	private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

	/// <summary>The most events one claim returns (one query parameter per claimed id).</summary>
	public const int MaxClaimBatch = SchedulerOptions.MaxBatchSize;
```

Eligibility, written once:

```csharp
	// Claimable: pending and unclaimed; failed and due; or claimed by a worker whose lease expired (it died or hung).
	private static Expression<Func<TDataEventOutbox, bool>> Claimable(DateTime now, int attemptCeiling) =>
		e => e.AttemptCount < attemptCeiling
			&& ((e.Status == nameof(EventStatus.PENDING) && e.ClaimId == null)
				|| (e.Status == nameof(EventStatus.ONERROR) && e.ClaimId == null && (e.NextAttemptOn == null || e.NextAttemptOn <= now))
				|| (e.Status == nameof(EventStatus.PROCESSING) && e.NextAttemptOn != null && e.NextAttemptOn <= now));
```

`ClaimAsync` (the core; `DequeueAsync` becomes `(await ClaimAsync(maxEvents, visibilityTimeout ?? TimeSpan.FromMinutes(5), maxAttempts, cancellationToken)).Events`):

```csharp
	public async Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEvents);
		DateTime now = UtcNow;
		var claimId = Guid.NewGuid();
		Expression<Func<TDataEventOutbox, bool>> claimable = Claimable(now, maxAttempts ?? int.MaxValue);

		DataQuery<TDataEventOutbox, Guid> candidatesQuery = DataQuery
			.For<TDataEventOutbox>()
			.Where(claimable)
			.OrderBy(e => e.Sequence)
			.Take(Math.Min(maxEvents, MaxClaimBatch))
			.Select(e => e.KeyId);
		var candidates = new List<Guid>();
		await foreach (Guid id in _outboxRepository.QueryAsync(candidatesQuery, cancellationToken).ConfigureAwait(false))
		{
			candidates.Add(id);
		}

		if (candidates.Count == 0)
		{
			return new OutboxClaim(claimId, []);
		}

		// The claim re-tests the eligibility: a row another worker completed, failed or claimed since the read above is
		// no longer claimable and stays with it. The attempt counts now, so an event that crashes or hangs its worker
		// still reaches the attempt limit.
		DataQuery<TDataEventOutbox, TDataEventOutbox> claimQuery = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => candidates.Contains(e.KeyId))
			.Where(claimable)
			.Build();
		DataUpdater<TDataEventOutbox> claim = DataUpdater
			.For<TDataEventOutbox>()
			.SetProperty(e => e.Status, nameof(EventStatus.PROCESSING))
			.SetProperty(e => e.ClaimId, claimId)
			.SetProperty(e => e.ErrorMessage, (string?)null)
			.SetProperty(e => e.NextAttemptOn, now.Add(lease))
			.SetProperty(e => e.AttemptCount, e => e.AttemptCount + 1)
			.SetProperty(e => e.UpdatedOn, now);
		if (await _outboxRepository.UpdateAsync(claimQuery, claim, cancellationToken).ConfigureAwait(false) == 0)
		{
			return new OutboxClaim(claimId, []);
		}

		DataQuery<TDataEventOutbox, TDataEventOutbox> claimed = DataQuery
			.For<TDataEventOutbox>()
			.Where(e => e.ClaimId == claimId)
			.OrderBy(e => e.Sequence)
			.Build();
		var list = new List<IIntegrationEvent>();
		var attempts = new Dictionary<Guid, int>();
		var conversionFailures = new List<FailedOutboxEvent>();
		await foreach (TDataEventOutbox entity in _outboxRepository.QueryAsync(claimed, cancellationToken).ConfigureAwait(false))
		{
			try
			{
				if (_converter.ConvertDataToEvent(entity) is IIntegrationEvent @event)
				{
					list.Add(@event);
					attempts[entity.KeyId] = entity.AttemptCount;
				}
			}
			catch (Exception exception) when (exception is InvalidOperationException or ValidationException)
			{
				conversionFailures.Add(new FailedOutboxEvent(entity.KeyId, exception.Message) { ClaimId = claimId });
			}
		}

		if (conversionFailures.Count > 0)
		{
			await FailAsync(conversionFailures, cancellationToken).ConfigureAwait(false);
		}

		return new OutboxClaim(claimId, list) { AttemptCounts = attempts };
	}
```

If `DataQueryBuilder` has no `Select` to a scalar after `Take` in that order, keep the old full-entity candidate query and project `KeyId` in the loop; ledger it. `SetProperty(e => e.AttemptCount, e => e.AttemptCount + 1)` uses the computed overload (`DataUpdater.cs:147`).

`CompleteAsync`: group the successes by `ClaimId`; per group one update with `Where(e => ids.Contains(e.KeyId))` plus, when the group's key is not null, `.Where(e => e.ClaimId == claim)`; `UpdatedOn = UtcNow`.

`FailAsync`: per failure, read the row's `AttemptCount` with the same fenced filter (`KeyId`, and `ClaimId == claim` when set) — no row → skip it; then update with the same filter: `Status = ONERROR`, `ErrorMessage`, `NextAttemptOn = now + SchedulerBackoff.GetRetryDelay(max(attempts, 1), options.EventRetryBaseDelay, options.EventRetryMaxDelay)` (`options = _options?.CurrentValue ?? new SchedulerOptions()`), `ClaimId = null`, `UpdatedOn`. `AttemptCount` is **not** changed here any more (counted at claim); the old ladder goes.

`ReleaseAsync(claimId, eventIds)`: return when `eventIds.Count == 0`; one update `Where(e => ids.Contains(e.KeyId) && e.ClaimId == claimId)`: `Status = PENDING`, `ClaimId = null`, `NextAttemptOn = null`, `AttemptCount = e.AttemptCount - 1`, `UpdatedOn`.

`CountParkedAsync(maxAttempts)`: `CountAsync` over `e.AttemptCount >= maxAttempts && (e.Status == ONERROR || (e.Status == PROCESSING && e.NextAttemptOn != null && e.NextAttemptOn <= now))`.

- [ ] **Step 6: Run GREEN.** Same command as Step 3 → Expected: `Passed!`, 0 failed. Then the whole suite: `bash $W/green.sh > $W/t1.log 2>&1; tail -6 $W/t1.log` → 0 warnings, all pass (the E2a SQLite outbox cycle test still passes: dequeue → complete without a claim id is unfenced).

- [ ] **Step 7: Commit.**

```bash
git add System.Events System.Events.Tests
git commit -m "Claim outbox events once, fence completion by claim (System.Events E2b)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: Scheduler — claim, parallel processing, timeout, parking, health rule, shutdown, clock

**Files:**
- Modify: `System.Events/IntegrationEvents/Scheduler.cs`, `System.Events/IntegrationEvents/Scheduler.Logging.cs`
- Create: `System.Events.Tests/SchedulerDeliveryTests.cs`, `System.Events.Tests/Support/ListLogger.cs`

**Interfaces — Consumes:** Task 1 (`ClaimAsync`, `OutboxClaim.AttemptCounts`, `ReleaseAsync`, `ClaimId` on Completed/Failed, `ClaimLease`, `MaxClaimBatch`).
**Produces:** `Scheduler(IServiceScopeFactory, IOptionsMonitor<SchedulerOptions>, ILogger<Scheduler>, TimeProvider? timeProvider = null)`; `public long ParkedEvents { get; }`; `internal static TimeSpan GetClaimLease(SchedulerOptions options)`; `ConsecutiveFailures` semantics below (consumed by Task 3).

- [ ] **Step 1: Test support** — `Support/ListLogger.cs`:

```csharp
using Microsoft.Extensions.Logging;

namespace System.Events.Tests.Support;

internal sealed class ListLogger<T> : ILogger<T>
{
	private readonly List<(LogLevel Level, string Message)> _entries = [];

	public IReadOnlyList<(LogLevel Level, string Message)> Entries { get { lock (_entries) { return [.. _entries]; } } }

	public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
	public bool IsEnabled(LogLevel logLevel) => true;
	public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
	{
		lock (_entries) { _entries.Add((logLevel, formatter(state, exception))); }
	}
}
```

- [ ] **Step 2: Failing tests** — `SchedulerDeliveryTests.cs`. It uses in-memory fakes (defined at the bottom of the file) and, for store semantics, `SqliteEventsDatabase`:

```csharp
using System.Events.Integration;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Events.Tests;

public sealed class SchedulerDeliveryTests
{
	[Fact]
	public async Task ClaimLease_IsDerivedFromTheBatchWhenNotSet()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		using Scheduler scheduler = Create(new Publisher(), outbox, o => { o.BatchSize = 100; o.MaxConcurrentProcessors = 2; o.EventProcessingTimeout = 30_000; });

		await scheduler.ScheduleAsync();

		Assert.Equal(TimeSpan.FromMinutes(25), outbox.LastLease);   // ceil(100 / 2) × 30 s
	}

	[Fact]
	public async Task ClaimLease_IsAtLeastFiveMinutes_AndAnExplicitValueWins()
	{
		var derived = new FakeOutbox(eventCount: 1);
		using (Scheduler scheduler = Create(new Publisher(), derived, o => { o.BatchSize = 10; o.MaxConcurrentProcessors = 10; }))
		{
			await scheduler.ScheduleAsync();
		}

		var explicitLease = new FakeOutbox(eventCount: 1);
		using (Scheduler scheduler = Create(new Publisher(), explicitLease, o => o.ClaimLease = TimeSpan.FromMinutes(2)))
		{
			await scheduler.ScheduleAsync();
		}

		Assert.Equal(TimeSpan.FromMinutes(5), derived.LastLease);
		Assert.Equal(TimeSpan.FromMinutes(2), explicitLease.LastLease);
	}

	[Fact]
	public void RaisingMaxConcurrentProcessors_AtRuntime_DoesNotThrow_AndLaterListenersRun()
	{
		var monitor = new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 2 });
		using Scheduler scheduler = Create(new Publisher(), new FakeOutbox(0), monitor);
		SchedulerOptions? seen = null;
		monitor.OnChange((options, _) => seen = options);

		monitor.Set(new SchedulerOptions { MaxConcurrentProcessors = 8 });

		Assert.Equal(8, seen?.MaxConcurrentProcessors);
	}

	[Fact]
	public async Task RunWhereEveryEventFailed_CountsForHealthAndOpensTheBreaker()
	{
		var outbox = new FakeOutbox(eventCount: 4);
		using Scheduler scheduler = Create(new Publisher(fail: _ => true), outbox, o => { o.BatchSize = 2; o.CircuitBreakerFailureThreshold = 1; });

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();   // breaker open: returns before claiming

		Assert.Equal(1, scheduler.ConsecutiveFailures);
		Assert.Equal(1, outbox.ClaimCallCount);
	}

	[Fact]
	public async Task RunWhereMostClaimedEventsFailed_CountsEvenWhenTheBatchIsLarge()
	{
		var outbox = new FakeOutbox(eventCount: 10);
		var published = 0;
		using Scheduler scheduler = Create(new Publisher(fail: _ => Interlocked.Increment(ref published) > 4), outbox, o => o.BatchSize = 100);

		await scheduler.ScheduleAsync();   // 6 of 10 claimed failed; BatchSize 100 must not hide it

		Assert.Equal(1, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task EmptyPoll_WhileRetriesArePending_KeepsTheFailureCount()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		using Scheduler scheduler = Create(new Publisher(fail: _ => true), outbox, o => o.BatchSize = 100);

		await scheduler.ScheduleAsync();
		await scheduler.ScheduleAsync();   // nothing due yet

		Assert.Equal(1, scheduler.ConsecutiveFailures);
	}

	[Fact] // guard: passes before and after the change
	public async Task RunThatPublished_ResetsTheFailureCount()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		bool failing = true;
		using Scheduler scheduler = Create(new Publisher(fail: _ => failing), outbox, o => o.BatchSize = 1);

		await scheduler.ScheduleAsync();
		failing = false;
		await scheduler.ScheduleAsync();

		Assert.Equal(0, scheduler.ConsecutiveFailures);
	}

	[Fact]
	public async Task ConsumerIgnoringItsToken_TimesOut_AndTheEventFails()
	{
		var outbox = new FakeOutbox(eventCount: 1);
		using Scheduler scheduler = Create(new Publisher(ignoreTokenFor: TimeSpan.FromSeconds(10)), outbox, o => o.EventProcessingTimeout = 100);

		Task run = scheduler.ScheduleAsync();

		Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5))));
		await run;
		Assert.Contains("timeout", Assert.Single(outbox.Failures).Error, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task FailedEvent_CarriesTheClaimId_AndCompletionToo()
	{
		var outbox = new FakeOutbox(eventCount: 2);
		int calls = 0;
		using Scheduler scheduler = Create(new Publisher(fail: _ => Interlocked.Increment(ref calls) == 1), outbox, o => o.MaxConcurrentProcessors = 1);

		await scheduler.ScheduleAsync();

		Assert.Equal(outbox.LastClaimId, Assert.Single(outbox.Failures).ClaimId);
		Assert.Equal(outbox.LastClaimId, Assert.Single(outbox.Completions).ClaimId);
	}

	[Fact]
	public async Task EventAtTheRetryLimit_IsParked_WithAWarning()
	{
		var outbox = new FakeOutbox(eventCount: 1, attempts: 3);
		var logger = new ListLogger<Scheduler>();
		using Scheduler scheduler = Create(new Publisher(fail: _ => true), outbox, o => o.MaxSchedulerRetries = 3, logger);

		await scheduler.ScheduleAsync();

		Assert.Equal(1, scheduler.ParkedEvents);
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("parked", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public async Task Shutdown_ReleasesTheEventsNotYetAttempted()
	{
		using var database = new SqliteEventsDatabase();
		using var shutdown = new CancellationTokenSource();
		var publisher = new Publisher(onPublish: _ => shutdown.Cancel(), ignoreTokenFor: null);
		await using ServiceProvider provider = database.CreateProvider(configure: services => services.AddSingleton<IEventPublisher>(publisher));
		await using (AsyncServiceScope seed = provider.CreateAsyncScope())
		{
			await seed.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync(
				[.. Enumerable.Range(0, 3).Select(i => (IIntegrationEvent)new SqliteShipped { Reference = $"S-{i}" })]);
		}

		using var scheduler = new Scheduler(provider.GetRequiredService<IServiceScopeFactory>(),
			new ChangeableOptionsMonitor(new SchedulerOptions { MaxConcurrentProcessors = 1 }), new ListLogger<Scheduler>());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.ScheduleAsync(shutdown.Token));

		await using AsyncServiceScope check = provider.CreateAsyncScope();
		OutboxClaim again = await check.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(10, TimeSpan.FromMinutes(1));
		Assert.Equal(2, again.Events.Count);                          // the attempted one waits for its retry
		Assert.All(again.Events, @event => Assert.Equal(1, again.AttemptCounts[@event.EventId]));
	}

	// helpers and fakes: see below
}
```

Write the helpers at the bottom of the class: `Create(IEventPublisher, IOutboxStore, Action<SchedulerOptions>, ILogger<Scheduler>? logger = null)` and `Create(IEventPublisher, IOutboxStore, IOptionsMonitor<SchedulerOptions>)` (a `ServiceCollection` with both singletons, as `SchedulerConcurrencyTests.CreateScheduler`, with `ListLogger` or `NullLogger`); `ChangeableOptionsMonitor` (keeps a `List<Action<SchedulerOptions, string?>>`; `OnChange` adds and returns a disposable that removes; `Set` replaces `CurrentValue` and invokes the listeners in registration order, letting an exception propagate and stop the rest — like `OptionsMonitor`); `Publisher(Func<IEvent, bool>? fail = null, TimeSpan? ignoreTokenFor = null, Action<IEvent>? onPublish = null)` (calls `onPublish`, then `await Task.Delay(ignoreTokenFor.Value)` without the token when set, else `await Task.Delay(Timeout.Infinite, token)` when `onPublish` is set and cancels, then throws `InvalidOperationException` when `fail(@event)`); `FakeOutbox(int eventCount, int attempts = 1)` implementing `ClaimAsync` (records `LastLease`, `LastClaimId`, `ClaimCallCount`; returns up to `maxEvents` pending `SchedulerTestEvent`s with `AttemptCounts` = `attempts` each), `DequeueAsync` throwing `NotSupportedException`, and recording `Completions`/`Failures` (lists of the structs, locked). `private sealed record SchedulerTestEvent : IntegrationEvent;`.

- [ ] **Step 3: Run RED.** `bash $W/green.sh "FullyQualifiedName~SchedulerDeliveryTests" > $W/t2-red.log 2>&1; tail -30 $W/t2-red.log`. Expected: compile error for `ParkedEvents` only; after stubbing it as `public long ParkedEvents => 0;` the run shows the behavioral failures (derived lease null → the fake records `TimeSpan.Zero`/5 min, `SemaphoreFullException`, failure counts 0, timeout test taking the full 10 s, no `ClaimId`, no warning, released events `ONERROR`). Ledger the actual list.

- [ ] **Step 4: Implement.** In `Scheduler`:
  - Remove `_concurrencyLimiter`, `CreateBatches`, `ProcessEventBatchAsync`, `AdjustConcurrencyLimiter`, `BatchResult`, `LogConcurrencyReduced` (and `LogProcessingBatches` if unused). `OnChange` only swaps `_options` and logs.
  - Add `private readonly TimeProvider _clock;` (`timeProvider ?? TimeProvider.System`), `private long _parkedEvents; public long ParkedEvents => Interlocked.Read(ref _parkedEvents);`, `private int _retriesPending;` (0/1).
  - `internal static TimeSpan GetClaimLease(SchedulerOptions o) => o.ClaimLease ?? TimeSpan.FromTicks(Math.Max(TimeSpan.FromMinutes(5).Ticks, (long)Math.Ceiling(Math.Min((int)o.BatchSize, SchedulerOptions.MaxBatchSize) / (double)Math.Max(1, o.MaxConcurrentProcessors)) * TimeSpan.FromMilliseconds(o.EventProcessingTimeout).Ticks));`
  - `ScheduleAsync`: after the breaker check, claim in its own scope, **disposed before processing**:

```csharp
			OutboxClaim claim;
			AsyncServiceScope claimScope = _serviceScopeFactory.CreateAsyncScope();
			await using (claimScope.ConfigureAwait(false))
			{
				claim = await claimScope.ServiceProvider.GetRequiredService<IOutboxStore>()
					.ClaimAsync(Math.Min((int)options.BatchSize, SchedulerOptions.MaxBatchSize), GetClaimLease(options),
						(int)options.MaxSchedulerRetries, cancellationToken)
					.ConfigureAwait(false);
			}

			if (claim.Events.Count == 0)
			{
				LogNoEventsToSchedule(_logger);
				// Failed events waiting for their retry are not a recovery: the count stays until a run publishes.
				if (Volatile.Read(ref _retriesPending) == 0)
				{
					ResetBackoffDelay();
					HandleCircuitBreakerSuccess();
				}
				return;
			}

			var outcomes = new Outcome[claim.Events.Count];   // enum Outcome { NotAttempted, Published, Failed, Parked }
			try
			{
				await Parallel.ForEachAsync(
					Enumerable.Range(0, claim.Events.Count),
					new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.MaxConcurrentProcessors), CancellationToken = cancellationToken },
					async (index, token) =>
					{
						// Marked before publishing: an event cancelled in flight has been attempted and is not released.
						outcomes[index] = Outcome.Failed;
						outcomes[index] = await ProcessEventAsync(claim, claim.Events[index], options, token).ConfigureAwait(false);
					})
					.ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				await ReleaseUnattemptedAsync(claim, outcomes).ConfigureAwait(false);
				throw;
			}

			RecordRun(claim.Events.Count, outcomes, options, stopwatch);
```

  - `ProcessEventAsync(OutboxClaim claim, IIntegrationEvent @event, SchedulerOptions options, CancellationToken cancellationToken)` → `Outcome`: one `AsyncServiceScope` per event and `RequestScopeAccessor.BeginScope(scope.ServiceProvider)`; resolve `IEventPublisher` and `IOutboxStore`; `TimeSpan timeout = TimeSpan.FromMilliseconds(options.EventProcessingTimeout)`; `using var timeoutSource = new CancellationTokenSource(timeout, _clock); using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);` then `await publisher.PublishAsync(@event, linked.Token).WaitAsync(timeout, _clock, cancellationToken)` and `await outbox.CompleteAsync([new CompletedOutboxEvent(@event.EventId) { ClaimId = claim.ClaimId }], CancellationToken.None)` → `Published`. Catch `OperationCanceledException when (cancellationToken.IsCancellationRequested)`: fail it ("Operation was cancelled during processing"), log `LogEventCancelled`, rethrow. Catch `TimeoutException` or other `OperationCanceledException`: error "Event processing timeout exceeded". Catch `Exception` (CA1031 pragma, as today): `exception.ToString()`, `LogEventProcessingFailed`. After a failure: `MarkEventAsErrorSafeAsync(outbox, @event, claim.ClaimId, error)` (passes `ClaimId` on the `FailedOutboxEvent`, `CancellationToken.None`); then if `claim.AttemptCounts.TryGetValue(@event.EventId, out int attempts) && attempts >= options.MaxSchedulerRetries` → `Interlocked.Increment(ref _parkedEvents)`, `LogEventParked(_logger, @event.EventId, @event.GetType().Name, attempts)` (Warning, message "Integration event {EventId} ({EventType}) is parked after {Attempts} failed attempts; it will not be retried"), return `Parked`; else `Failed`.
  - `ReleaseUnattemptedAsync`: ids of `NotAttempted` outcomes; when any, `ReleaseAsync(claim.ClaimId, ids, CancellationToken.None)` in a fresh scope, catching and logging (`LogOutboxUpdateFailed` with `Guid.Empty` or a new `LogReleaseFailed`).
  - `RecordRun(total, outcomes, …)`: `failed = count(Failed or Parked)`, `published = count(Published)`; `Volatile.Write(ref _retriesPending, outcomes.Any(Failed) ? 1 : 0)`; metrics as today; if `failed * 2 > total` → `Interlocked.Increment(ref _consecutiveFailures)`, and when `failed == total` → `RecordBreakerFailure(failed)`; log with errors; else → `ResetBackoffDelay(); HandleCircuitBreakerSuccess();` and log success (or with errors when `failed > 0`). Remove `HandlePartialFailure`.
  - Extract `RecordBreakerFailure(int failureCountHint)` from `HandleSchedulerException` (the breaker increment/open block, stamping `_clock.GetUtcNow().UtcTicks`); `ShouldAttemptCircuitBreakerReset` uses `_clock.GetUtcNow().UtcDateTime`.
  - Add the new `[LoggerMessage]` methods to `Scheduler.Logging.cs` next to the existing ones, continuing its EventId numbering.

- [ ] **Step 5: Run GREEN.** `bash $W/green.sh "FullyQualifiedName~Scheduler" > $W/t2.log 2>&1; tail -8 $W/t2.log` → all scheduler tests pass (the old `SchedulerConcurrencyTests` still pass through the default `ClaimAsync`; `SchedulerAmbientScopeTests` still pass: one scope per event now). Then the whole suite → 0 warnings, all pass.

- [ ] **Step 6: Commit** (`git add System.Events System.Events.Tests`; message "Scheduler: claim lease, parallel per-event scopes, timeout, parking, health rule, shutdown release (System.Events E2b)" + trailer).

---

### Task 3: Health check, hosted loop, one failure counter, signal during backoff

**Files:**
- Modify: `System.Events/IntegrationEvents/SchedulerHealthCheck.cs`, `System.Events/HostedScheduler.cs`
- Test: `System.Events.Tests/SchedulerHealthCheckTests.cs` (add), create `System.Events.Tests/HostedSchedulerTests.cs`

**Interfaces — Consumes:** `IOutboxStore.CountParkedAsync` (Task 1), `IScheduler.ConsecutiveFailures` (Task 2).
**Produces:** `SchedulerHealthCheck(IScheduler, IOptionsMonitor<SchedulerOptions>, IServiceScopeFactory? scopeFactory = null)`; `HostedScheduler(..., TimeProvider? timeProvider = null)`.

- [ ] **Step 1: Failing tests.** In `SchedulerHealthCheckTests.cs` (reuse its stubs; add a `ParkedOutbox : IOutboxStore` whose `CountParkedAsync` returns a fixed value and other members throw `NotSupportedException`):

```csharp
	[Fact]
	public async Task ParkedEvents_ReportDegraded_WhenRunsAreHealthy()
	{
		ServiceProvider provider = new ServiceCollection().AddScoped<IOutboxStore>(_ => new ParkedOutbox(2)).BuildServiceProvider();
		var check = new SchedulerHealthCheck(new StubScheduler(0), new StaticMonitor(new SchedulerOptions()), provider.GetRequiredService<IServiceScopeFactory>());

		HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext());

		Assert.Equal(HealthStatus.Degraded, result.Status);
		Assert.Equal(2L, result.Data["parkedEvents"]);
	}

	[Fact]
	public async Task ParkedCountUnknown_StaysHealthy()
	{
		ServiceProvider provider = new ServiceCollection().AddScoped<IOutboxStore>(_ => new ParkedOutbox(null)).BuildServiceProvider();
		var check = new SchedulerHealthCheck(new StubScheduler(0), new StaticMonitor(new SchedulerOptions()), provider.GetRequiredService<IServiceScopeFactory>());

		Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
	}
```

(Name the stubs after what the file already has; if it has none, add `StubScheduler(int failures)` and `StaticMonitor`.) Create `HostedSchedulerTests.cs`:

```csharp
using System.Events.IntegrationEvents;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace System.Events.Tests;

public sealed class HostedSchedulerTests
{
	[Fact]
	public async Task SignalDuringABackoff_WakesTheNextRun()
	{
		var scheduler = new FailingOnceScheduler();
		using var trigger = new EventSchedulerTrigger();
		var options = new SchedulerOptions { SchedulerFrequency = 300_000, BackoffBaseDelayMs = 60_000, UseBackoffJitter = false };
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(options), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();                                  // first run: fails, the loop backs off for 60 s
		await scheduler.FirstRun.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await Task.Delay(200);
		trigger.Signal();                                  // must cut the backoff short and run again

		await scheduler.SecondRun.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);
	}

	[Fact]
	public async Task ThrowingRun_BacksOffOnTheSchedulersCount()
	{
		var scheduler = new ThrowingScheduler(consecutiveFailures: 1);
		using var trigger = new EventSchedulerTrigger();
		var options = new SchedulerOptions { SchedulerFrequency = 300_000, BackoffBaseDelayMs = 60_000, UseBackoffJitter = false };
		using var hosted = new HostedScheduler(scheduler, trigger, new Monitor(options), NullLogger<HostedScheduler>.Instance);

		await hosted.StartAsync(CancellationToken.None);
		trigger.Signal();
		await scheduler.Ran.Task.WaitAsync(TimeSpan.FromSeconds(5));
		trigger.Signal();

		// The signal wakes the backoff and the loop runs again at once (it no longer keeps its own error count).
		await scheduler.RanTwice.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await hosted.StopAsync(CancellationToken.None);
	}
	// FailingOnceScheduler: ScheduleAsync completes FirstRun on call 1 (ConsecutiveFailures = 1 afterwards) and SecondRun on call 2 (then 0).
	// ThrowingScheduler: every call throws InvalidOperationException; completes Ran on call 1 and RanTwice on call 2; ConsecutiveFailures fixed.
	// Monitor: IOptionsMonitor<SchedulerOptions> returning the value, OnChange → null. All TaskCompletionSource with RunContinuationsAsynchronously.
}
```

- [ ] **Step 2: Run RED.** `bash $W/green.sh "FullyQualifiedName~SchedulerHealthCheckTests|FullyQualifiedName~HostedSchedulerTests" > $W/t3-red.log 2>&1; tail -20 $W/t3-red.log`. Expected: compile error (3-argument `SchedulerHealthCheck`); once it compiles, `ParkedEvents_ReportDegraded…` fails (Healthy) and both hosted tests time out on the second run (the signal is consumed by the backoff).

- [ ] **Step 3: Implement.**
  - `SchedulerHealthCheck`: optional `IServiceScopeFactory? scopeFactory = null`; `CheckHealthAsync` becomes `async`; after the failure thresholds (Unhealthy first, then Degraded for failures), when `failures == 0` and `scopeFactory` is set: in a scope, `long? parked = await outbox.CountParkedAsync((int)current.MaxSchedulerRetries, cancellationToken)`; put it in `data["parkedEvents"]`; `> 0` → `Degraded($"{parked} integration event(s) failed {MaxSchedulerRetries} times and are parked; they are not retried.")`. A throwing count is reported as `Degraded` with the exception, not thrown.
  - `HostedScheduler`: optional `TimeProvider? timeProvider = null` (`_clock`), `new PeriodicTimer(period, _clock)`, `Task.Delay(delay, _clock, cancellationToken)`. Drop `consecutiveErrors`; the catch uses `SchedulerBackoff.GetDelay(Math.Max(1, _scheduler.ConsecutiveFailures), _options)`. `DelayOrSignalAsync` returns `bool` (true when the signal won); keep a local `bool runNow`; set `runNow = await DelayOrSignalAsync(...)` in both backoff places; at the top of the inner loop, when `runNow` is true, clear it and skip the timer/trigger wait (go straight to step 3).
  - Registration: `AddXSchedulerHealthCheck` needs no change (the check is activated by the health-check builder, which fills the optional parameter from DI).

- [ ] **Step 4: Run GREEN**, then the whole suite (`bash $W/green.sh > $W/t3.log 2>&1; tail -6 $W/t3.log`) → 0 warnings, all pass.

- [ ] **Step 5: Commit** ("Health reports parked events; the hosted loop uses the scheduler's count and wakes on a signal during backoff (System.Events E2b)" + trailer).

---

### Task 4: Inbox protocol and the deferred-event exception

**Files:**
- Modify: `System.Events/IntegrationEvents/IInboxStore.cs`, `System.Events/Data/InboxStore.cs`, `System.Events/IntegrationEvents/InboxEventConsumerBehavior.cs`
- Create: `System.Events/IntegrationEvents/InboxOptions.cs`, `System.Events/IntegrationEvents/InboxEventDeferredException.cs`, `System.Events/Data/SavepointInsert.cs`, `System.Events.Tests/InboxProtocolTests.cs`

**Interfaces — Consumes:** `SchedulerBackoff.GetRetryDelay`, `SchedulerOptions.EventRetryBaseDelay/MaxDelay` (Task 1), `CommandHook` (Task 1).
**Produces:** `InboxReceiveResult.RetryAfter` (`public DateTime? RetryAfter { get; init; }`); `InboxOptions { int MaxAttempts = 10 }`; `InboxEventDeferredException(Guid eventId, string consumer, EventStatus status, DateTime? retryAfter)`; `internal static class SavepointInsert { Task<DbException?> TryInsertAsync<TEntity>(IDataUnitOfWork, IDataRepository<TEntity>, IReadOnlyList<TEntity>, CancellationToken) }` (consumed by Task 6).

- [ ] **Step 1: Failing tests** — `InboxProtocolTests.cs` (SQLite, `FakeTimeProvider`, `CommandHook`; set up like `OutboxClaimTests` with `services.Configure<InboxOptions>(o => o.MaxAttempts = 3)`):

```csharp
	[Fact]
	public async Task Receive_ExpiredProcessingLease_IsReclaimed()
	{
		SqliteShipped shipped = New();
		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped, Lease)).Status);
		_clock.Advance(Lease + TimeSpan.FromSeconds(1));

		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped, Lease)).Status);
	}

	[Fact]
	public async Task Receive_LiveProcessingLease_ReportsProcessingWithItsExpiry()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped, Lease);

		InboxReceiveResult second = await ReceiveAsync(shipped, Lease);

		Assert.Equal(EventStatus.PROCESSING, second.Status);
		Assert.Equal(_clock.GetUtcNow().UtcDateTime.Add(Lease), second.RetryAfter);
	}

	[Fact]
	public async Task Receive_FailedRowBackingOff_ReportsOnErrorWithTheRetryTime()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped, Lease);
		await FailAsync(shipped);

		InboxReceiveResult result = await ReceiveAsync(shipped, Lease);

		Assert.Equal(EventStatus.ONERROR, result.Status);
		Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddSeconds(20), result.RetryAfter);
	}

	[Fact]
	public async Task Receive_TwoRetriesOfAFailedRow_OnlyOneRuns()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped, Lease);
		await FailAsync(shipped);
		_clock.Advance(TimeSpan.FromMinutes(1));
		InboxReceiveResult competitor = default;
		_hook.Once(context => CommandHook.IsUpdateOf(context, "EventInbox"),
			async () => competitor = await ReceiveAsync(shipped, Lease));

		InboxReceiveResult mine = await ReceiveAsync(shipped, Lease);

		Assert.Equal(EventStatus.ACCEPTED, competitor.Status);
		Assert.Equal(EventStatus.PROCESSING, mine.Status);
	}

	[Fact] // guard: rows written by 10.0; passes before and after the change
	public async Task Receive_FailedRowWithoutNextAttempt_IsClaimed()
	{
		SqliteShipped shipped = New();
		await ReceiveAsync(shipped, Lease);
		await FailAsync(shipped);
		await using (SqliteConnection connection = _database.OpenEventDatabase())
		await using (SqliteCommand legacy = connection.CreateCommand())
		{
			legacy.CommandText = "UPDATE \"EventInbox\" SET \"NextAttemptOn\" = NULL, \"AttemptCount\" = 0";
			await legacy.ExecuteNonQueryAsync();
		}

		Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped, Lease)).Status);
	}

	[Fact]
	public async Task Receive_AfterMaxAttempts_IsSuspended()
	{
		SqliteShipped shipped = New();
		for (int attempt = 0; attempt < 3; attempt++)
		{
			Assert.Equal(EventStatus.ACCEPTED, (await ReceiveAsync(shipped, Lease)).Status);
			await FailAsync(shipped);
			_clock.Advance(TimeSpan.FromHours(1));
		}

		Assert.Equal(EventStatus.SUSPENDED, (await ReceiveAsync(shipped, Lease)).Status);
		Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning);
	}

	[Theory]
	[InlineData(EventStatus.PROCESSING)]
	[InlineData(EventStatus.ONERROR)]
	[InlineData(EventStatus.SUSPENDED)]
	public async Task Behavior_DeferredStatus_ThrowsWithoutRunningTheConsumer(EventStatus status)
	{
		var consumer = new CountingConsumer();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>(
			consumer, new FixedInbox(status, retryAfter: new DateTime(2026, 9, 30, 12, 1, 0, DateTimeKind.Utc)),
			NullLogger<InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>>.Instance);
		SqliteShipped shipped = New();

		InboxEventDeferredException deferred = await Assert.ThrowsAsync<InboxEventDeferredException>(() => behavior.ConsumeAsync(shipped));

		Assert.Equal((shipped.EventId, "counting", status), (deferred.EventId, deferred.Consumer, deferred.Status));
		Assert.Equal(new DateTime(2026, 9, 30, 12, 1, 0, DateTimeKind.Utc), deferred.RetryAfter);
		Assert.Equal(0, consumer.Calls);
	}

	[Fact]
	public async Task Behavior_Duplicate_ReturnsWithoutRunningTheConsumer()
	{
		var consumer = new CountingConsumer();
		var behavior = new InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>(
			consumer, new FixedInbox(EventStatus.DUPLICATE, retryAfter: null),
			NullLogger<InboxEventConsumerBehavior<SqliteShipped, CountingConsumer>>.Instance);

		await behavior.ConsumeAsync(New());

		Assert.Equal(0, consumer.Calls);
	}
```

Fixture members: `Lease = TimeSpan.FromMinutes(1)`; `_logger = new ListLogger<InboxStore<DataEventInbox>>()` registered as `services.AddSingleton<ILogger<InboxStore<DataEventInbox>>>(_logger)`; `New()` → `new SqliteShipped { Reference = "I-1" }`; `ReceiveAsync(e, lease)` / `FailAsync(e)` run `IInboxStore.ReceiveAsync(e, "billing", lease)` / `FailAsync(CancellationToken.None, new FailedInboxEvent(e.EventId, "billing", "x"))` in a fresh scope; `CountingConsumer : IEventConsumer<SqliteShipped>, IInboxConsumer` (`Consumer => "counting"`, counts calls); `FixedInbox(EventStatus, DateTime?) : IInboxStore` returning `new InboxReceiveResult(@event.EventId, status) { RetryAfter = retryAfter }`, `Complete`/`Fail` no-ops.

- [ ] **Step 2: Run RED** (`bash $W/green.sh "FullyQualifiedName~InboxProtocolTests|FullyQualifiedName~InboxAndScriptTests" > $W/t4-red.log 2>&1; tail -30 $W/t4-red.log`). Expected: compile errors (`RetryAfter`, `InboxOptions`, `InboxEventDeferredException`); ledger the behavioral failures once stubs compile.

- [ ] **Step 3: Implement.**
  - `IInboxStore.cs`: `InboxReceiveResult` gets `{ public DateTime? RetryAfter { get; init; } }` (doc: "When the event can be received again: the lease expiry for `PROCESSING`, the retry time for `ONERROR`; `null` otherwise"). Update the `ReceiveAsync` doc: `ACCEPTED` (process it), `DUPLICATE` (already processed), `PROCESSING` (another receiver holds it), `ONERROR` (failed, backing off), `SUSPENDED` (failed `InboxOptions.MaxAttempts` times).
  - `InboxOptions.cs`: `public sealed record InboxOptions { [Range(1, 1000)] public int MaxAttempts { get; set; } = 10; }` with docs.
  - `InboxEventDeferredException.cs`: `public sealed class InboxEventDeferredException : Exception` with `EventId`, `Consumer`, `Status`, `RetryAfter`; the main constructor builds the message "Integration event {id} is not processed by {consumer} now ({status}); retry after {retryAfter:o}." (or "later" when null); add the three standard constructors (CA1032). Doc: "Thrown by `InboxEventConsumerBehavior` for an event it must not process now; the message should be redelivered later — let the broker retry (do not acknowledge)."
  - `SavepointInsert.cs` (internal static, in `System.Events.Data`):

```csharp
	/// Inserts, and returns the provider exception instead of throwing it. Inside an active transaction the insert runs
	/// under a savepoint, so a constraint violation rolls back only the insert: the caller can still read (PostgreSQL
	/// refuses every statement of a transaction after an error) and the outer transaction can still commit.
	public static async Task<DbException?> TryInsertAsync<TEntity>(IDataUnitOfWork unitOfWork, IDataRepository<TEntity> repository,
		IReadOnlyList<TEntity> entities, CancellationToken cancellationToken) where TEntity : class
	{
		if (!unitOfWork.HasActiveTransaction)
		{
			try { await repository.InsertAsync(entities, cancellationToken).ConfigureAwait(false); return null; }
			catch (DbException exception) { return exception; }
		}

		IDataTransaction savepoint = await unitOfWork.ConnectionScope.BeginSavepointAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
		await using (savepoint.ConfigureAwait(false))
		{
			try
			{
				await repository.InsertAsync(entities, cancellationToken).ConfigureAwait(false);
				await savepoint.CommitAsync(cancellationToken).ConfigureAwait(false);
				return null;
			}
			catch (DbException exception)
			{
				await savepoint.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
				return exception;
			}
		}
	}
```

  (format the one-line `try`/`catch` blocks the repo's way.)
  - `InboxStore`: keep `_unitOfWork`; optional ctor parameters `IOptionsMonitor<InboxOptions>? inboxOptions = null, IOptionsMonitor<SchedulerOptions>? schedulerOptions = null, TimeProvider? timeProvider = null, ILogger<InboxStore<TDataEventInbox>>? logger = null`. `ReceiveAsync` (now = clock, lease = `visibilityTimeout ?? 5 min`, max = `MaxAttempts`):
    1. read the row by `(KeyId, Consumer)`;
    2. none → entity `PROCESSING`, `ClaimId`, `NextAttemptOn = now + lease`, `AttemptCount = 1`; `SavepointInsert.TryInsertAsync`; on an exception re-read: a row → `PROCESSING` with its `NextAttemptOn`, none → `ExceptionDispatchInfo.Throw(exception)`; else `ACCEPTED`;
    3. `PROCESSED` → `DUPLICATE`; `SUSPENDED` → `SUSPENDED`; `PROCESSING` with `NextAttemptOn > now` → `PROCESSING { RetryAfter = NextAttemptOn }`; `ONERROR` with `NextAttemptOn > now` → `ONERROR { RetryAfter = NextAttemptOn }`;
    4. due (`ONERROR` with `NextAttemptOn` null or `<= now`, or `PROCESSING` with `NextAttemptOn <= now`): when `AttemptCount >= max` → conditional update to `SUSPENDED` (same due filter), log Warning "Inbox event {EventId} for consumer {Consumer} is suspended after {Attempts} attempts", return `SUSPENDED`; else one conditional update — filter `(KeyId, Consumer)` **and** the due condition — setting `PROCESSING`, new `ClaimId`, `NextAttemptOn = now + lease`, `AttemptCount = e.AttemptCount + 1`, `ErrorMessage = null`, `UpdatedOn`; 1 row → `ACCEPTED`, 0 → `PROCESSING` (`RetryAfter` null);
    5. any other status → `DUPLICATE` (as today).
    Write the due condition once as a static expression factory (like the outbox's `Claimable`).
  - `FailAsync`: per failure read `AttemptCount`; `attempts >= max` → `SUSPENDED` (`NextAttemptOn = null`) and the Warning; else `ONERROR`, `NextAttemptOn = now + SchedulerBackoff.GetRetryDelay(max(attempts, 1), base, maxDelay)` from `SchedulerOptions`; `ClaimId = null`; the attempt count is not changed (counted at receive). `CompleteAsync`/`FailAsync` use the clock.
  - `InboxEventConsumerBehavior`: `DUPLICATE` → log skipped, return; `PROCESSING`/`ONERROR`/`SUSPENDED` → log (Debug) and `throw new InboxEventDeferredException(@event.EventId, consumer, receiveResult.Status, receiveResult.RetryAfter)`; `ACCEPTED` → as today.

- [ ] **Step 4: Run GREEN** (Step 2 command, then the whole suite: 0 warnings, all pass; `InboxAndScriptTests.ConcurrentFirstReceive_IsReportedAsProcessing` still passes).

- [ ] **Step 5: Commit** ("Inbox: reclaim expired leases, atomic retry claim, savepoint insert, suspension; the behavior throws for deferred events (System.Events E2b)" + trailer).

---

### Task 5: Subscriptions — own scope per poll, survive failures, commit lag

**Files:**
- Modify: `System.Events/Data/EventStore.cs`, `System.Events/DomainEvents/SubscribeToAllStreamsRequest.cs`
- Create: `System.Events/Data/PollingSubscription.cs`, `System.Events.Tests/SubscriptionTests.cs`

**Interfaces — Produces:** `EventStore(IDataUnitOfWork unitOfWork, IEventConverterProvider converterProvider, IServiceScopeFactory? scopeFactory = null, ILogger<EventStore<TDataEventDomain, TDataEventSnapshot>>? logger = null, TimeProvider? timeProvider = null)` (the `_unitOfWork` field is also consumed by Task 6); `SubscribeToAllStreamsRequest.CommitLag` (`TimeSpan`, default 5 s).

- [ ] **Step 1: Failing tests** — `SubscriptionTests.cs` (SQLite; a `ListLogger<EventStore<DataEventDomain, DataEventSnapshot>>` registered as that `ILogger<>`; helper `AppendAsync(provider, id, amount)` appends one `SqliteDeposited` in a fresh scope with `ExpectedVersion = null`; helper `WaitUntil(Func<bool>, TimeSpan)` polls every 20 ms and fails after the timeout):

```csharp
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
				StreamId = id, FromVersion = 0, PollingInterval = TimeSpan.FromMilliseconds(20),
				OnEvent = @event => { received.Enqueue(@event); return ValueTask.CompletedTask; },
			});
		}

		await AppendAsync(id, 1m);
		await AppendAsync(id, 2m);

		await WaitUntil(() => received.Count == 2, TimeSpan.FromSeconds(5));
		await subscription.DisposeAsync();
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
			StreamId = id, FromVersion = 0, PollingInterval = TimeSpan.FromMilliseconds(20),
			OnEvent = @event =>
			{
				if (Interlocked.Increment(ref calls) == 1) { throw new InvalidOperationException("transient"); }
				seen.Enqueue(@event.StreamVersion);
				return ValueTask.CompletedTask;
			},
		});

		await WaitUntil(() => seen.Count == 2, TimeSpan.FromSeconds(5));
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
			StreamId = id, FromVersion = 0, PollingInterval = TimeSpan.FromMilliseconds(20),
			OnEvent = _ => throw new InvalidOperationException("poison"),
		});
		await WaitUntil(() => _logger.Entries.Count >= 2, TimeSpan.FromSeconds(5));

		Task dispose = subscription.DisposeAsync().AsTask();

		Assert.Same(dispose, await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(2))));
		await dispose;   // does not rethrow the stored failure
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
			FromPosition = 0, PollingInterval = TimeSpan.FromMilliseconds(20), CommitLag = TimeSpan.FromHours(1),
			OnEvent = @event => { lagged.Enqueue(@event); return ValueTask.CompletedTask; },
		});
		await using IAsyncDisposable visible = store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			FromPosition = 0, PollingInterval = TimeSpan.FromMilliseconds(20), CommitLag = TimeSpan.Zero,
			OnEvent = @event => { unlagged.Enqueue(@event); return ValueTask.CompletedTask; },
		});

		await WaitUntil(() => !unlagged.IsEmpty, TimeSpan.FromSeconds(5));
		await Task.Delay(200);

		Assert.Empty(lagged);
	}
```

- [ ] **Step 2: Run RED** (`bash $W/green.sh "FullyQualifiedName~SubscriptionTests" > $W/t5-red.log 2>&1; tail -20 $W/t5-red.log`). Expected: compile error on `CommitLag`; then: the first test fails (ObjectDisposed after the scope — the loop dies silently), the OnEvent test times out (the loop ended on the exception), the dispose test throws the stored exception.

- [ ] **Step 3: Implement.**
  - `SubscribeToAllStreamsRequest`: `public readonly TimeSpan CommitLag { get; init; } = TimeSpan.FromSeconds(5);` with the doc: "Only events stored at least this long ago are delivered, so that an event whose transaction commits after a later one's is not skipped (positions are assigned before commit). A transaction slower than the lag can still be skipped; `TimeSpan.Zero` turns the lag off."
  - `PollingSubscription.cs` — one internal class replacing `StreamSubscription` and `AllStreamsSubscription`:

```csharp
internal sealed partial class PollingSubscription<TEntity> : IAsyncDisposable
	where TEntity : class, IDataEventDomain
{
	private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);
	private readonly Func<long, CancellationToken, Task<List<TEntity>>> _fetch;   // next batch after a position
	private readonly Func<TEntity, long> _position;
	private readonly Func<IDomainEvent, ValueTask> _onEvent;
	private readonly IEventConverter<TEntity, IDomainEvent> _converter;
	private readonly TimeSpan _pollingInterval;
	private readonly ILogger _logger;
	private readonly CancellationTokenSource _cts;
	private readonly Task _loop;

	public PollingSubscription(long lastPosition, Func<long, CancellationToken, Task<List<TEntity>>> fetch, Func<TEntity, long> position,
		Func<IDomainEvent, ValueTask> onEvent, IEventConverter<TEntity, IDomainEvent> converter, TimeSpan pollingInterval,
		ILogger logger, CancellationToken cancellationToken)
	{
		... assign; _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); _loop = RunAsync(lastPosition);
	}

	private async Task RunAsync(long last)
	{
		CancellationToken token = _cts.Token;
		int failures = 0;
		while (!token.IsCancellationRequested)
		{
			try
			{
				List<TEntity> batch = await _fetch(last, token).ConfigureAwait(false);
				foreach (TEntity entity in batch)
				{
					// The position advances only past a delivered event: a failing callback sees it again.
					await _onEvent(_converter.ConvertDataToEvent(entity)).ConfigureAwait(false);
					last = _position(entity);
				}

				failures = 0;
				if (batch.Count == 0)
				{
					await Task.Delay(_pollingInterval, token).ConfigureAwait(false);
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return;
			}
#pragma warning disable CA1031 // A subscription outlives any one failure: it logs and retries until disposed.
			catch (Exception exception)
#pragma warning restore CA1031
			{
				failures++;
				TimeSpan delay = TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, _pollingInterval.Ticks * (1L << Math.Min(failures - 1, 16))));
				LogPollFailed(_logger, exception, last, failures, delay);
				try { await Task.Delay(delay, token).ConfigureAwait(false); }
				catch (OperationCanceledException) { return; }
			}
		}
	}

	public async ValueTask DisposeAsync()
	{
		await _cts.CancelAsync().ConfigureAwait(false);
		await _loop.ConfigureAwait(false);   // RunAsync never faults: it returns on cancellation
		_cts.Dispose();
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Event subscription failed after position {Position} ({Failures} in a row); retrying in {Delay}")]
	private static partial void LogPollFailed(ILogger logger, Exception exception, long position, int failures, TimeSpan delay);
}
```

  - `EventStore`: new optional constructor parameters (Produces), fields `_unitOfWork`, `_scopeFactory`, `_logger` (`NullLogger` default), `_clock`. A private helper runs a query in a poll scope:

```csharp
	// Each poll runs in its own scope and unit of work when a scope factory is available: the subscription outlives the
	// scope that created it, and must not share its connection with that scope's other commands.
	private async Task<List<TDataEventDomain>> PollAsync(DataQuery<TDataEventDomain, TDataEventDomain> query, CancellationToken cancellationToken)
	{
		if (_scopeFactory is null)
		{
			return await ToListAsync(_domainRepository, query, cancellationToken).ConfigureAwait(false);
		}

		AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			IDataRepository<TDataEventDomain> repository = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>().GetRepository<TDataEventDomain>();
			return await ToListAsync(repository, query, cancellationToken).ConfigureAwait(false);
		}
	}
```

  `SubscribeToStream` → `new PollingSubscription<TDataEventDomain>(request.FromVersion - 1, (last, ct) => PollAsync(<StreamId == id && StreamVersion > last && Status != DELETED, OrderBy StreamVersion, Take 100>, ct), e => e.StreamVersion, request.OnEvent, _domainConverter, request.PollingInterval, _logger, cancellationToken)`. `SubscribeToAllStreams` → same with `Sequence > last && Status != DELETED && CreatedOn <= cutoff`, where `cutoff = _clock.GetUtcNow().UtcDateTime - request.CommitLag` is computed inside the fetch delegate (per poll), `OrderBy Sequence`, `Take 100`, position `e => e.Sequence`. Delete `StreamSubscription` and `AllStreamsSubscription` (internal).

- [ ] **Step 4: Run GREEN**, then the whole suite → 0 warnings, all pass (the existing subscription tests in `EventStoreBehaviorTests` still pass; if one relied on a row younger than 5 s through `SubscribeToAllStreams`, set `CommitLag = TimeSpan.Zero` in that test and ledger it).

- [ ] **Step 5: Commit** ("Subscriptions poll in their own scope, survive failures and honour a commit lag (System.Events E2b)" + trailer).

---

### Task 6: EventStreamConcurrencyException

**Files:**
- Modify: `System.Events/Data/EventStore.cs`
- Create: `System.Events/DomainEvents/EventStreamConcurrencyException.cs`
- Test: `System.Events.Tests/EventStoreBehaviorTests.cs` (add)

**Interfaces — Consumes:** `SavepointInsert.TryInsertAsync` (Task 4), `EventStore._unitOfWork` (Task 5).
**Produces:** `public sealed class EventStreamConcurrencyException : InvalidOperationException` with `Guid StreamId`, `long ExpectedVersion`, `long ActualVersion` (consumed by Task 7).

- [ ] **Step 1: Failing test** (in `EventStoreBehaviorTests`, reusing its SQLite provider helpers):

```csharp
	[Fact]
	public async Task Append_WithAStaleExpectedVersion_ThrowsTheConcurrencyException()
	{
		// append two events to a new stream with ExpectedVersion = -1 (stream version 1), then:
		EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
			store.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id, 1m)], ExpectedVersion = 0 }));

		Assert.Equal((id, 0L, 1L), (conflict.StreamId, conflict.ExpectedVersion, conflict.ActualVersion));
		Assert.IsAssignableFrom<InvalidOperationException>(conflict);
	}
```

(Use the file's existing names for the store/scope/event helpers.)

- [ ] **Step 2: Run RED** → compile error (`EventStreamConcurrencyException`).

- [ ] **Step 3: Implement.** The exception: public constructor `(Guid streamId, long expectedVersion, long actualVersion, Exception? innerException = null)` with message "Concurrency conflict on stream {streamId}: expected version {expectedVersion}, found {actualVersion}.", plus the three standard constructors (CA1032), docs ("Thrown when an append was based on a stale version: reload the aggregate and retry"). In `AppendToStreamAsync`: the version check throws `new EventStreamConcurrencyException(request.StreamId, request.ExpectedVersion.Value, current)`; the insert becomes

```csharp
		long expected = request.ExpectedVersion ?? current;
		if (await SavepointInsert.TryInsertAsync(_unitOfWork, _domainRepository, entities, cancellationToken).ConfigureAwait(false) is { } failure)
		{
			// A lost race: another writer appended since the version was read, and the unique (StreamId, StreamVersion)
			// index refused this batch. Any other failure is rethrown as it is.
			long actual = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: true, cancellationToken).ConfigureAwait(false);
			if (actual != current)
			{
				throw new EventStreamConcurrencyException(request.StreamId, expected, actual, failure);
			}

			ExceptionDispatchInfo.Throw(failure);
		}
```

  Converter failures stay `InvalidOperationException`. Check `AggregateStore` for `catch (InvalidOperationException` around the append: the new type derives from it, so callers keep working; no change needed.

- [ ] **Step 4: Run GREEN**, whole suite → 0 warnings, all pass.

- [ ] **Step 5: Commit** ("Appends throw EventStreamConcurrencyException for a stale version or a lost race (System.Events E2b)" + trailer).

---

### Task 7: Integration tests (SQL Server, PostgreSQL)

**Files:**
- Create: `System.Events.IntegrationTests/DeliveryTests.cs`, `System.Events.IntegrationTests/Support/CommandHook.cs`
- Modify: `System.Events.IntegrationTests/Support/EventsFixture.cs`

**Interfaces — Consumes:** `ClaimAsync`/`CompleteAsync` with `ClaimId` (Task 1), `IInboxStore` (Task 4), `EventStreamConcurrencyException` (Task 6).

- [ ] **Step 1: Tests** — an abstract `DeliveryTests(EventsFixture fixture)` with `SqlServerDeliveryTests`/`PostgreSqlDeliveryTests` subclasses as in `EventsCycleTests.cs`:

```csharp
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
				if (claim.Events.Count == 0) { return delivered; }
				delivered.AddRange(claim.Events.Where(e => ((IntegrationShipped)e).Reference.StartsWith(batch, StringComparison.Ordinal)).Select(e => e.EventId));
				await outbox.CompleteAsync([.. claim.Events.Select(e => new CompletedOutboxEvent(e.EventId) { ClaimId = claim.ClaimId })]);
			}
		}

		List<Guid>[] workers = await Task.WhenAll(WorkAsync(), WorkAsync());

		Assert.Empty(workers[0].Intersect(workers[1]));
		Assert.Equal(200, workers[0].Count + workers[1].Count);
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
			catch (Exception exception) { return exception; }
		}

		Exception?[] outcomes = await Task.WhenAll(AppendAsync(), AppendAsync());

		Assert.Single(outcomes, outcome => outcome is null);
		Assert.IsType<EventStreamConcurrencyException>(Assert.Single(outcomes, outcome => outcome is not null));
	}
```

The base class also holds the two races inside an outer transaction (both dialects: the spec requires PostgreSQL, where an
error aborts the whole transaction; SQL Server costs nothing more). The stores read before they insert, so a plain second
call never reaches the colliding insert: a hook runs the rival call on its own connection just before the insert. Copy
`CommandHook`/`HookInterceptor` to `System.Events.IntegrationTests/Support/CommandHook.cs` (namespace
`System.Events.IntegrationTests.Support`) and add
`public static bool IsInsertInto(DataCommandContext context, string table) => context.CommandText.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) && context.CommandText.Contains(table, StringComparison.Ordinal);`.
Extend `EventsFixture.CreateProvider(string? connectionString = null, Action<IServiceCollection>? configure = null, Action<DataBuilder>? configureData = null)`
(`configure` before `BuildServiceProvider`, `configureData` right after `UseDataSource`).

```csharp
	[Fact]
	public async Task InboxInsertRace_InsideAnOuterTransaction_ReportsProcessing_AndTheTransactionCommits()
	{
		var hook = new CommandHook();
		await using ServiceProvider provider = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook), configureData: data => data.AddInterceptor<HookInterceptor>());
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
			configure: services => services.AddSingleton(hook), configureData: data => data.AddInterceptor<HookInterceptor>());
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
			Assert.Equal((-1L, 0L), (conflict.ExpectedVersion, conflict.ActualVersion));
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
```

(If `EventsCycleTests` already has an accessible `Deposit`, reuse it instead.) `TwoWorkers_…` filters by its batch prefix,
so events left claimed by the other tests do not disturb it.

- [ ] **Step 2: Run** `bash $W/integration.sh > $W/t7.log 2>&1; tail -20 $W/t7.log`. Expected: all pass (Docker Desktop must be running; if it is not, start it and rerun — do not skip). If a test fails, it is a finding against Tasks 1–6: fix it there with a failing SQLite test first where possible, and ledger it.

- [ ] **Step 3: Commit** ("Integration: disjoint outbox claims, inbox race and lost append race inside a transaction (System.Events E2b)" + trailer).

---

### Task 8: Docs

**Files:** `System.Events/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `docs/superpowers/backlog/2026-09-29-system-events-e2.md`

- [ ] **Step 1: README** — in the scheduler/outbox section: the claim (lease, `ClaimLease` and its derivation, attempts counted at claim, `BatchSize` ≤ 1000), `EventRetryBaseDelay`/`EventRetryMaxDelay`, parking at `MaxSchedulerRetries` (Warning log, `ParkedEvents`, health Degraded), the health rule (a run fails when more than half of its claimed events failed; empty polls do not clear pending failures), shutdown release, `TimeProvider`. Inbox section: the statuses and `RetryAfter`, `InboxOptions.MaxAttempts`, `InboxEventDeferredException` ("do not acknowledge the message; let the broker redeliver it") with a short example of a broker consumer catching it. Event store section: subscriptions run each poll in their own scope, retry on failure, `CommitLag` (with the "slower transaction can still be skipped" caveat); `EventStreamConcurrencyException` with a reload-and-retry example. Fix the README's `DequeueAsync` example to `ClaimAsync` + `CompleteAsync { ClaimId }`.
- [ ] **Step 2: BREAKING-CHANGES `## 10.1.0`** — an "Xpandables.Events — delivery (E2b)" block: the inbox behavior throws `InboxEventDeferredException` for in-progress/backing-off/suspended events (it used to return, acknowledging them); `ReceiveAsync` returns `ONERROR` (not `PROCESSING`) for a failed event backing off and `SUSPENDED` past `MaxAttempts`; outbox and inbox `AttemptCount` counts at claim/receive (`FailAsync` no longer increments it); `SchedulerOptions.BatchSize` ≤ 1000; health and breaker rules; `FailAsync` retry delays come from the options (20 s doubling to 10 min, was 20…320 s); new default interface members (`ClaimAsync`, `ReleaseAsync`, `CountParkedAsync`); appends throw `EventStreamConcurrencyException` (still an `InvalidOperationException`); `SubscribeToAllStreams` delivers an event only `CommitLag` (5 s) after it was stored; the scheduler publishes each event in its own DI scope. Each with **Migration**.
- [ ] **Step 3: MIGRATION** — a short E2b section: broker consumers must not acknowledge on `InboxEventDeferredException`; `BatchSize` above 1000 → lower it; existing outbox/inbox rows need nothing (a failed row's `AttemptCount` keeps its meaning: attempts made); set `CommitLag = TimeSpan.Zero` to keep the old all-streams behavior.
- [ ] **Step 4: CHANGELOG** — `### Xpandables.Events — E2b` under 10.1.0, one bullet per change, same order as BREAKING.
- [ ] **Step 5: Backlog** — mark E2b done (spec + plan paths); remove `Parallel.ForEachAsync` and the subscription duplication from E2c (done here).
- [ ] **Step 6: Commit** ("Document the System.Events review E2b" + trailer).

---

### Task 9: Dependents

- [ ] Build `AspNetCore.Net`, `AotProbe` (the only other projects referencing System.Events) and run `System.Generators.Tests` (already in `green.sh`) as in E2a Task 9: `LIBS="AspNetCore.Net/AspNetCore.Net.csproj AotProbe/AotProbe.csproj" TESTS="" bash $W/green.sh > $W/t9.log 2>&1; tail -8 $W/t9.log`. Expected: as before E2b (compare with the E2a ledger's Task 9 rows). A new error or warning caused by E2b is fixed in System.Events if it is ours, else recorded as a `docs/superpowers/pending-adjustments.md` row (other libraries are never edited). Ledger the result; commit only if pending-adjustments changed.
