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
