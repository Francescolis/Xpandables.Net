# System.Events review E2 — full review (backlog)

Recorded 2026-09-29 when the owner split the System.Events review: E1 (build on 10.1.0, generators rule) is done;
E2 is the full review, to schedule.

- Correctness: HostedScheduler/Scheduler (retry, backoff, claim/visibility timeouts, concurrency), EventPublisherSubscriber,
  CompositeEventPublisher, EventBusPublisher, InboxEventConsumerBehavior failure paths, snapshot policy.
- Performance: the stores' queries and allocations, the scheduler loop, the converters' JSON path.
- Duplication: EventConverterDomain/Outbox/Snapshot/Inbox are near-identical; the four store registration families.
- SQLite: the built-in entities' schema `Event` needs an attached database on SQLite (see the System.Data row in
  `docs/superpowers/pending-adjustments.md`); the SQL Server and PostgreSQL scripts were not run against the stores in E1.
- Carry-over from E1: its deferred minors (see its ledger) and the System.Data post-commit hook row (AggregateStore still
  signals, and marks events committed, before an outer transaction commits).

## Status (2026-09-30)

- **E2a (correctness and data): done** — see `docs/superpowers/specs/2026-09-29-system-events-e2a-design.md` and its
  plan; the findings of the four review passes are in `.superpowers/e2-findings/*.md` (git-ignored).
- **E2b (delivery reliability), next:** outbox claim race and lease/fencing of Complete/Fail, health/backoff blind to
  publish failures, silently parked events, runtime `MaxConcurrentProcessors` change, shutdown handling, per-event
  timeout, inbox `PROCESSING` expiry and skip-as-success, atomic inbox retry claim, subscriptions (own connection, silent
  death, out-of-order global positions), concurrency-exception translation, `TimeProvider`.
- **E2c (performance and duplication):** one generic JSON converter, the store registration families, the publisher hot
  path, `Parallel.ForEachAsync` in the scheduler, snapshot `(OwnerId, Sequence)` index and SQL Server clustered keys,
  `Aggregate.Apply` cost, the remaining duplication (AppendVersioningEvent/IEventSourcingExtensions, envelope projections,
  subscriptions).
- **Minor domain findings:** `AggregateStateContext` constructor hooks and handlers under the lock, metadata numeric
  widening, `AppendVersioningEvent` accepting a foreign `StreamId`, `DeleteStream`/`Truncate` doc mismatches.
