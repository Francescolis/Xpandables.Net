# System.Events (Xpandables.Events) review E2a — correctness and data — design

## Goal

Fix the correctness and data defects found by the E2 review of Xpandables.Events: lost events, unreadable snapshots,
wrong versions, resurrected deletes, publishing setups that fail, inbox consumers that collide, and table scripts that
do not match the entities. E2b (delivery reliability) and E2c (performance and duplication) follow.

## Ground rules

- Version stays `10.1.0`; public API and behavior changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG
  (`### Xpandables.Events — E2a`) and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Public members are not deleted for lack of in-repo usage: a member whose behavior cannot be kept is `[Obsolete]`-forwarded.

## Survey (2026-09-29)

Four read-only review passes (scheduler/outbox, publish/consume/inbox, persistence, domain) over System.Events after E1;
their findings are kept in `.superpowers/e2-findings/` (git-ignored). E2a takes the Critical findings and the Important
correctness/data ones; delivery reliability (outbox claim/lease/fencing, health/backoff/parking, inbox expiry and
skip-as-success, atomic inbox retry claim, subscriptions) is E2b; performance and duplication are E2c.

## Decisions (owner, 2026-09-29)

| # | Question | Decision |
|---|---|---|
| E2-0 | Split of E2 | E2a correctness and data → E2b delivery reliability → E2c performance and duplication |
| E2a-1 | Snapshot persistence | The memento is serialized by its runtime type, its name resolved through `ICacheTypeResolver` (memento types marked `[CacheType]`); the snapshot records the aggregate's `StreamVersion` and the store restores identity and version |
| E2a-2 | Meaning of `FromVersion` / `FromPosition` on reads | Inclusive, as documented; `AggregateStore` reads from `StreamVersion + 1` |
| E2a-3 | DI consumers and derived events | Polymorphic dispatch like `Subscribe`: consumers of the event's type, base types and interfaces, most-derived first, each once, cached per runtime type |

## Section 1 — Domain and event store

- **AggregateStore — no lost events.** The store reads the uncommitted events without dequeuing them
  (`GetUncommittedEvents`) and calls `MarkEventsAsCommitted()` only after `CommitAsync`; pending integration events are
  taken from `IPendingIntegrationEvents` and put back when the transaction rolls back. A retry after a failed append
  resends everything.
- **One append path.** Both `AppendAsync` overloads call one private core: domain events → snapshot → publish → drain
  pending integration events → outbox → commit → mark committed → signal. Draining after publishing keeps integration
  events added by domain consumers in this transaction. No domain events but integration events: a transaction is still
  opened and they are enqueued; neither: `AppendResult.Empty`.
- **Snapshot policy.** A snapshot is taken when the append crosses a multiple of `SnapshotFrequency`
  (`expected / f != last / f`, versions counted from 0), not only when the last version is one; `SnapshotFrequency <= 0`
  disables snapshots (today `DivideByZeroException` in every append); no snapshot query or write when `TAggregate` is not
  an `IOriginator`. The unused private `ShouldCreateSnapshot` goes.
- **Snapshot read.** After `Restore(memento)`, the store sets the aggregate's `StreamId` and `StreamVersion` from the
  snapshot through an internal `Aggregate` hook, then reads the stream from `StreamVersion + 1`. A user's `Restore` only
  rebuilds state.
- **Aggregate.** `AppendEvent` assigns the version, enqueues the event and advances `StreamVersion` before invoking the
  handler, so an event raised from a handler gets the next version in causal order; appending while replaying history
  throws `InvalidOperationException`. `ExpectedStreamVersion` returns the persisted version (tracked by
  `LoadFromHistory`, the snapshot hook and `MarkEventsAsCommitted`); `AggregateStore` uses it as `ExpectedVersion`.
- **Snapshots (E2a-1).** `EventConverterSnapshot` serializes `SnapshotEvent.Memento` by its runtime type through
  `IJsonSerializerContext` into `EventData` and stores its name (`[CacheType]` name, else the type name) in `EventName`;
  reading resolves the name through `ICacheTypeResolver` and deserializes through `IJsonSerializerContext`. The snapshot
  row gains a `StreamVersion` column (`DataEventSnapshot.StreamVersion`); `SnapshotEvent` gains `StreamVersion`;
  `GetLatestSnapshotAsync` reports it (not the table's `Sequence`). Existing snapshot rows (`"Memento":{}`) could never be
  read: documented for deletion.
- **EventStore.** `ExpectedVersion = null` numbers from the stream's current version (and the empty-batch result uses it);
  `AppendResult.Create(ids, first, last)` receives first and last in that order; reads are inclusive (E2a-2):
  `StreamVersion >= FromVersion`, `Sequence >= FromPosition`, the subscriptions keep their inclusive start;
  `ReadAllStreamsRequest.MaxCount = 0` means no limit; soft delete sets `Status = DELETED` and `DeletedOn`, and every read,
  `GetStreamVersionAsync`, `StreamExistsAsync`, the subscriptions and the snapshot lookup skip deleted rows; hard delete
  also deletes the owner's snapshots; `AppendToStreamAsync` throws `ArgumentException` for an event that is not an
  `IDomainEvent` (instead of dropping it).

## Section 2 — Publishing, inbox, table scripts

- **Composite publisher.** `CompositeEventPublisher` does not pass an event that is not an `IIntegrationEvent` to its
  `EventBusPublisher` members; `EventBusPublisher` still throws when used directly with one.
- **One subscriber instance.** `AddXEventSubscriber()` forwards `IEventSubscriber` to the `EventPublisherSubscriber`
  singleton used by `AddXEventPublisher`/`AddXCompositeEventPublisher`; its `lifetime` parameter is `[Obsolete]` (a
  non-singleton subscriber loses its subscriptions) and ignored.
- **Sequential batches.** `IEventPublisherExtensions.PublishAsync(IEnumerable<IEvent>)` publishes one event after another,
  in order.
- **A scope for consumers.** `EventConsumerWrapper<TEvent>` creates an `AsyncServiceScope` (and makes it the ambient
  request scope) for the dispatch when no ambient scope exists, instead of resolving from the root provider.
- **Polymorphic dispatch (E2a-3).** Publishing resolves the wrappers of the event's runtime type, its base types and its
  interfaces, most-derived first, each wrapper once; the resolved list is cached per runtime type in the static and
  composite registries. The default registry mode maps to `StaticEventConsumerRegistry`; `EventConsumerRegistry` becomes
  `[Obsolete]`, forwarding to it.
- **Correlation fallback.** `IIntegrationEvent<out TDomainEvent>` is covariant, so `IntegrationEventEnricher`'s domain-event
  fallback matches `IntegrationEvent<OrderPlaced>`.
- **Synchronous subscriber failures.** A subscriber that throws synchronously becomes a faulted task; the other subscribers
  and the DI consumers still run and `Task.WhenAll` surfaces the failure.
- **Inbox key.** `DataEventInbox` has the composite key `(KeyId, Consumer)` (a second `[Key]`); the three scripts declare
  that primary key and drop the redundant unique index. Two inbox consumers of one event work. A concurrent first insert of
  the same `(KeyId, Consumer)` (unique violation) is reported as `EventStatus.PROCESSING`. (Inbox expiry, skip semantics
  and the atomic retry claim: E2b.)
- **Scripts.** SQL Server create defaults become `EventDomain`/`EventInbox`/`EventOutbox`/`EventSnapshot` (matching the
  entities, the interface and the drop script); the SQLite drop script is interpolated (`$$"""`); column widths match the
  entities' `StringLength` (`CausationId`/`CorrelationId` 100, `EventName` 500, `StreamName` 500, `Consumer` 500);
  PostgreSQL date columns are `TIMESTAMPTZ`; the snapshot table has `StreamVersion` in the three scripts. `CREATE … IF NOT
  EXISTS` does not alter existing tables: MIGRATION gives the `ALTER` statements per dialect.
- **Request.** AspNetCore.Net's `EventContextMiddleware` copies an unbounded `X-Correlation-Id` header onto every event:
  a pending-adjustments row asks it to cap the length at 100.

## Section 3 — Tests, docs

- Tests (each fix RED first), System.Events.Tests over SQLite with the real stores: AggregateStore (failed append keeps
  the events and a retry saves them; rolled-back integration events come back; integration events without domain events;
  a domain consumer's pending integration event lands in the same outbox; snapshot on a crossed boundary;
  `SnapshotFrequency = 0` disables; snapshot round trip with a `[CacheType]` memento restoring version and identity;
  `ReadAsync` from a snapshot then its tail); Aggregate (re-entrant `AppendEvent` gives consecutive causal versions; append
  during replay throws; `ExpectedStreamVersion`); EventStore (`ExpectedVersion = null` on a new and an existing stream;
  `AppendResult` bounds; inclusive `FromVersion`/`FromPosition`; `MaxCount = 0`; soft delete hides; hard delete removes
  snapshots; a non-domain event throws); inbox (two consumers of one event; concurrent first insert → `PROCESSING`);
  publishing (composite + bus with a domain event; `AddXEventSubscriber` + composite; batch order with an asynchronous
  fake; a consumer resolved in a new scope without an ambient one, `ValidateScopes = true`; base-type and interface
  consumers most-derived first, once each; enricher fallback on `IntegrationEvent<OrderPlaced>`; a synchronously throwing
  subscriber does not stop the others); the SQLite drop script drops the tables.
- New `System.Events.IntegrationTests` (as `System.Data.IntegrationTests`: Testcontainers SQL Server and PostgreSQL, run
  in the SDK container with the Docker socket): each provider's script with default arguments, then one
  append/read/snapshot/outbox/two-consumer inbox/delete cycle through the stores.
- Docs: System.Events README (samples naming APIs that no longer exist — `AggregateStateAbstract`, `IAggregateState`, a
  positional `ReadStreamRequest`, events without `StreamId` — corrected; snapshots with `[CacheType]` mementos; inclusive
  reads; polymorphic consumers); BREAKING-CHANGES; MIGRATION (per-dialect `ALTER` statements); CHANGELOG; pending-adjustments
  (AspNetCore.Net correlation header row); the E2 backlog updated (E2a done; E2b and E2c scope).

## Verification

System.Events and System.Generators build with 0 warnings; System.Events.Tests, System.Generators.Tests and
System.Events.IntegrationTests pass (Docker, Testcontainers); dependents build as before; one final review on the most
capable model.

## Out of scope

- E2b: outbox claim race, lease and Complete/Fail fencing, health/backoff/parked events, runtime option changes, shutdown,
  per-event timeout, inbox `PROCESSING` expiry and skip-as-success, atomic inbox retry claim, subscriptions (connection,
  silent death, out-of-order global positions), concurrency-exception translation.
- E2c: generic JSON converter, registration families, publisher hot path, `Parallel.ForEachAsync`, indexes and clustered
  keys, aggregate `Apply` cost, other duplication.
- Minor domain findings (`AggregateStateContext` constructor hooks, metadata numeric widening, `AppendVersioningEvent`
  with a foreign `StreamId`): recorded in the E2 backlog.
