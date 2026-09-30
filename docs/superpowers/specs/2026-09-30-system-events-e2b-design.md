# System.Events (Xpandables.Events) review E2b — delivery reliability — design

## Goal

Make the delivery paths of Xpandables.Events reliable: the outbox scheduler claims, leases, retries and parks events
without double deliveries or silent loss; the inbox never acknowledges an event it did not process; subscriptions survive
their creator's scope and failures and do not skip events committed out of order; a lost version race surfaces as one
catchable exception. E2c (performance and duplication) follows.

## Ground rules

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Events — E2b`)
  and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Public members are not deleted for lack of in-repo usage; interface additions are default interface members so that
  custom implementations keep compiling.
- System.Events is `IsAotCompatible`; libraries build with 0 warnings.

## Survey (2026-09-30)

The E2 review passes (`.superpowers/e2-findings/scheduler.md`, `publish-consume.md` #3/#11, `persistence.md` #11/#12,
`domain.md` #12) and the E2a deferred minors (inbox insert race inside an outer PostgreSQL transaction). E2a is merged
(master `ac5a9be3`).

## Decisions (owner, 2026-09-30)

| # | Question | Decision |
|---|---|---|
| E2b-0 | Scope | One spec: outbox scheduler, inbox protocol, subscriptions, concurrency exception |
| E2b-1 | Inbox event in progress elsewhere / backing off | `InboxEventConsumerBehavior` throws the retryable `InboxEventDeferredException`; `DUPLICATE` still returns; an expired `PROCESSING` lease is reclaimed |
| E2b-2 | Out-of-order global positions in the all-streams subscription | Safety lag window: `SubscribeToAllStreamsRequest.CommitLag` (default 5 s), documented |

## Section 1 — Outbox and scheduler

- **Claim.** `OutboxStore` claims a batch with one claim id: candidates selected by the eligibility condition (pending;
  failed with `NextAttemptOn <= now` and `AttemptCount < maxAttempts`; `PROCESSING` whose lease expired), then
  `UPDATE … SET Status = PROCESSING, ClaimId = @claim, NextAttemptOn = now + lease, AttemptCount = AttemptCount + 1
  WHERE KeyId IN (candidates) AND <the same eligibility condition>`, then the rows carrying `@claim` are read back. The
  condition is written once. A row completed, failed or claimed by another worker in between is not claimed. The attempt
  counts at claim time, so a crashing or hanging event reaches the limit. `SchedulerOptions.BatchSize` is capped at 1000
  (parameter limits).
- **Fencing.** New `IOutboxStore.ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts, CancellationToken)` returning
  `OutboxClaim` (`Guid ClaimId`, `IReadOnlyList<IIntegrationEvent> Events`) — a default interface member over
  `DequeueAsync` (claim id `Guid.Empty`, no fencing). `CompletedOutboxEvent` and `FailedOutboxEvent` gain an optional
  `Guid? ClaimId` (init property); when set, `CompleteAsync`/`FailAsync` update only rows still holding that claim.
- **Lease.** `SchedulerOptions.ClaimLease` (`TimeSpan?`); when null, derived as
  `max(5 min, ceil(BatchSize / MaxConcurrentProcessors) × EventProcessingTimeout)`; the scheduler passes it to `ClaimAsync`.
- **Processing.** `Parallel.ForEachAsync` over the claimed events with `MaxDegreeOfParallelism = MaxConcurrentProcessors`
  (read per run) replaces `CreateBatches`, the `SemaphoreSlim` and `AdjustConcurrencyLimiter`: changing the option at
  runtime cannot throw. Each event gets its own DI scope (and ambient request scope); the claim scope is disposed before
  processing. The per-event timeout also bounds a consumer that ignores its token (`WaitAsync`); a timeout is a failure.
- **Retry and parking.** The per-event retry delay comes from `SchedulerOptions.EventRetryBaseDelay` (default 20 s) and
  `EventRetryMaxDelay` (default 10 min) through `SchedulerBackoff`; the hard-coded ladder goes. When an event reaches
  `MaxSchedulerRetries`, the scheduler logs a Warning and increments a `ParkedEvents` count; new
  `IOutboxStore.CountParkedAsync(int maxAttempts, CancellationToken)` (default interface member returning `null`) lets
  `SchedulerHealthCheck` report Degraded while parked events exist.
- **Health and breaker.** A run is failed when more than half of the *claimed* events failed; an empty poll does not reset
  the failure count while failed events await a retry (the count resets after a run that published at least one event);
  a run in which every claimed event failed counts toward the circuit breaker. One failure counter:
  `HostedScheduler` reads `IScheduler.ConsecutiveFailures` instead of its own copy.
- **Shutdown.** Claimed events not yet attempted are released in one batched update (pending, claim cleared, attempt
  count restored); `CompleteAsync` runs with `CancellationToken.None`.
- **Signal and clock.** A trigger signal that arrives during a backoff wakes the next run. `TimeProvider` (default
  `TimeProvider.System`, resolved from DI when registered) drives leases, retry times, the breaker and the backoff.

## Section 2 — Inbox, subscriptions, concurrency exception

- **Inbox.** `ReceiveAsync` reclaims a `PROCESSING` row whose lease (`NextAttemptOn`) expired. Moving a row from failed (retry
  due) or expired-`PROCESSING` to `PROCESSING` is one conditional update keyed on `(KeyId, Consumer)` plus that condition;
  only the receiver whose update affected a row proceeds (`ACCEPTED`), the others get `PROCESSING`. The first insert runs
  under a savepoint when a transaction is active (Xpandables.Data savepoints), so a unique violation rolls back only the
  savepoint and is reported as `PROCESSING`. New `InboxOptions.MaxAttempts` (default 10): past it, the row is `SUSPENDED`
  (a Warning is logged) and receives return `SUSPENDED`. The retry delay uses the shared backoff settings.
- **Deferred events (E2b-1).** `InboxEventConsumerBehavior` throws the new public `InboxEventDeferredException`
  (`EventId`, `Consumer`, `Status`, `RetryAfter`) for `PROCESSING`, for a failed event still backing off and for
  `SUSPENDED`; `DUPLICATE` returns; a failing `FailAsync` is logged and the consumer's exception rethrown.
- **Subscriptions.** `EventStore` takes an optional `IServiceScopeFactory`; when present, each poll of a subscription runs
  in its own scope and unit of work (not the request's), so the subscription survives its creator's scope. Each iteration
  catches, logs (Warning) and backs off exponentially (capped at 30 s); only cancellation ends the loop; `DisposeAsync`
  does not rethrow a stored failure. An `OnEvent` exception is logged and the event retried on the next poll (the position
  does not advance past it).
- **Commit lag (E2b-2).** `SubscribeToAllStreamsRequest.CommitLag` (`TimeSpan`, default 5 s): the all-streams subscription
  reads only rows with `CreatedOn <= now - CommitLag`; a transaction slower than the lag can still be skipped
  (documented).
- **Concurrency exception.** New public `EventStreamConcurrencyException : InvalidOperationException` (`StreamId`,
  `ExpectedVersion`, `ActualVersion`). `AppendToStreamAsync` throws it for a version mismatch and when the insert fails
  with a `DbException` and a re-read shows the stream's version moved (a lost race). Converter failures stay
  `InvalidOperationException`.

## Section 3 — Tests, docs

- Tests (each change RED first), System.Events.Tests over SQLite with `FakeTimeProvider`
  (Microsoft.Extensions.TimeProvider.Testing, test project only): outbox claim (a row completed/failed between candidate
  read and claim is not claimed; expired lease reclaimed with an attempt counted; `BatchSize` over 1000 capped;
  Complete/Fail with a claim id do not touch another claim's row); scheduler (derived lease; raising
  `MaxConcurrentProcessors` at runtime does not throw and later listeners see the change; all-failed run counts for health
  and breaker; empty poll with pending retries keeps the count; parked event → Warning + Degraded; shutdown releases
  unattempted claims without an attempt; a consumer ignoring its token times out; a signal during backoff wakes the next
  run); inbox (expired lease reclaimed; two concurrent retries of a failed row → one runs; `MaxAttempts` suspends; the
  behavior throws `InboxEventDeferredException` for in-progress/backing-off/suspended and returns for a duplicate);
  subscriptions (keeps delivering after the creating scope is disposed; `OnEvent` exception logged and retried;
  `CommitLag` hides a younger row); concurrency (stale expected version → `EventStreamConcurrencyException` with both
  versions).
- System.Events.IntegrationTests (containers): two outbox workers claim disjoint events, each delivered once; PostgreSQL:
  the inbox insert race inside an outer transaction reports `PROCESSING` and the outer transaction commits; SQL Server and
  PostgreSQL: two concurrent appenders → one winner, one `EventStreamConcurrencyException`.
- Docs: System.Events README (scheduler options, the inbox contract, subscriptions, the concurrency exception);
  BREAKING-CHANGES (inbox throws for deferred events; `AttemptCount` counted at claim; `BatchSize` cap; health/breaker
  behavior; new default interface members); MIGRATION; CHANGELOG; the E2 backlog (E2b done).

## Verification

System.Events and System.Generators build with 0 warnings; System.Events.Tests and System.Events.IntegrationTests pass
(Docker, Testcontainers); dependents build as before; one final review on the most capable model.

## Out of scope

- E2c: generic JSON converter, registration families, publisher hot path, indexes and clustered keys, remaining duplication,
  the composite registry cache.
- E2a deferred minors other than the inbox race: post-commit steps inside the try, reusing a soft-deleted stream id,
  `BusinessVersion` from snapshots, per-wrapper scopes.
