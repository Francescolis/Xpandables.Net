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
- **E2b (delivery reliability): done** — see `docs/superpowers/specs/2026-09-30-system-events-e2b-design.md` and
  `docs/superpowers/plans/2026-09-30-system-events-e2b.md` (it also brought `Parallel.ForEachAsync` into the scheduler and
  merged the two subscription loops, both listed for E2c).
- **E2c (performance and duplication): done** — see `docs/superpowers/specs/2026-09-30-system-events-e2c-design.md` and
  `docs/superpowers/plans/2026-09-30-system-events-e2c.md` (benchmark results in the spec). **The E2 review of System.Events
  is complete.**
- **Minor domain findings:** done in E2c.
- **E2d (the remaining minors of E2a and E2c): done** — tombstones, business version in snapshots, one scope per publish,
  the scheduler breaker rules, the publisher's invalidation, MIGRATION order; the System.Events rows of
  `docs/superpowers/pending-adjustments.md` are closed except the post-commit hook that waits for System.Data.
- **Post-commit hook: done** (2026-09-30, owner) — `IDataTransaction.OnCommitted`; `AggregateStore` signals after the
  outermost commit. Both pending rows closed; the AspNetCore.Net test doubles got a row.
