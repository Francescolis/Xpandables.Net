# System.Events (Xpandables.Events) review E2c — performance and duplication — design

## Goal

Finish the System.Events review: one unit of work for every event store and the aggregate's transaction, one
registration path, lighter publishing and conversion hot paths, table layouts that do not scan or split pages, the E2b
follow-ups (the health rule for a poison event and the six deferred minors) and the remaining domain findings. Behavior
does not change except where a leftover defect is fixed; the gains are measured.

## Ground rules

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Events — E2c`)
  and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Public members are not deleted for lack of in-repo usage; interface additions are default interface members. A member
  whose behavior cannot be kept is removed and documented (BREAKING-CHANGES, MIGRATION), never `[Obsolete]`: System.Events
  carries no `[Obsolete]` member after E2c (E2c-5). The store factory overloads are removed (E2c-1).
- System.Events is `IsAotCompatible`; no reflection path; libraries build with 0 warnings.

## Survey (2026-09-30)

The E2 backlog's E2c line (`docs/superpowers/backlog/2026-09-29-system-events-e2.md`), the review passes
(`.superpowers/e2-findings/persistence.md` #13/#14/#15 and duplication, `publish-consume.md` #8/#12/#13/#14, `domain.md`
#11/#13/#14/#15), the E2b final review's I5 and its six deferred minors. E2b is merged (master `fe9f57e9`).

## Decisions (owner, 2026-09-30)

| # | Question | Decision |
|---|---|---|
| E2c-0 | Scope | One spec: performance, duplication, E2b follow-ups, domain minors |
| E2c-1 | Append and outbox atomicity under factory registrations | One keyed "events" unit of work shared by the three stores and `AggregateStore`; the per-store factory overloads are removed (owner: no `[Obsolete]` forwarding) |
| E2c-2 | Scheduler health for a poison event (E2b I5) | Run health and the breaker count first attempts only |
| E2c-3 | Table layout | Snapshot `(OwnerId, Sequence DESC)` index, SQL Server non-clustered GUID keys with a clustered `Sequence` index, redundant indexes dropped; MIGRATION has a cheap block and an optional heavy key rebuild |
| E2c-4 | Evidence for the performance changes | A System.Events.Benchmarks project (BenchmarkDotNet); before/after results recorded here |
| E2c-5 | `[Obsolete]` members | None left in System.Events: the E2a ones (`EventConsumerRegistry`, `AddXEventSubscriber(ServiceLifetime)`) are removed, and E2c adds none |

## Section 1 — Unit of work, registrations, converters

- **One events unit of work.** New public `EventStoreServiceKeys.UnitOfWork` (a `const string`) names a keyed scoped
  `IDataUnitOfWork`. New `AddXEventUnitOfWork(Func<IServiceProvider, IDataUnitOfWork>? factory = null)`: without a factory
  the keyed service is the scope's default `IDataUnitOfWork` (same instance, same connection); with one, the factory's
  result, created once per scope; a later call with a factory replaces an earlier registration.
- **Stores.** `EventStore`, `OutboxStore`, `InboxStore` and `AggregateStore` take
  `[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork`: the aggregate's transaction, its events, its
  snapshot and its outbox rows share one unit of work. A store constructed with `new` is unaffected. The E2b subscription
  poll (which resolves the store from its scope) follows automatically.
- **Registrations.** `AddXEventStore()`, `AddXOutboxStore()`, `AddXInboxStore()`, `AddXAllEventStores()` and
  `AddXAggregateStore*()` call `AddXEventUnitOfWork()` (TryAdd). The factory overloads are removed (owner decision,
  overriding the no-deletion rule for these members): `AddXEventStore(factory)`,
  `AddXEventStore<TDataEventDomain, TDataEventSnapshot>(factory)`, `AddXOutboxStore(factory)`,
  `AddXOutboxStore<TDataEventOutbox>(factory)`, `AddXInboxStore(factory)`, `AddXInboxStore<TDataEventInbox>(factory)` and
  `AddXAllEventStores(factory)` lose their factory parameter; the entity-typed generic forms go (their parameterless
  signature would collide with `AddXOutboxStore<TOutboxStore>()` / `AddXInboxStore<TInboxStore>()`): custom entities
  register `AddXEventStore<EventStore<TDomain, TSnapshot>>()`, `AddXOutboxStore<OutboxStore<TOutbox>>()`,
  `AddXInboxStore<InboxStore<TInbox>>()`. A custom unit of work is given once, to `AddXEventUnitOfWork(factory)`. The
  `ActivatorUtilities` factory paths go.
- **Consumers.** `AddXEventConsumer<TEvent, TConsumer>()` without a factory registers with `TryAddEnumerable`: the same
  consumer registered twice runs once.
- **Obsolete members removed (E2c-5).** `EventConsumerRegistry` (use `StaticEventConsumerRegistry`, which
  `EventRegistryMode.Default` registers) and `AddXEventSubscriber(ServiceLifetime)` (use `AddXEventSubscriber()`) are
  deleted, with their tests.
- **Converters.** One internal `JsonEventPayload` helper (composition: a public class cannot derive from an internal one)
  holds the serialization, the type resolution and the exception wrapping. The four public converters stay public sealed
  classes with their API; their bodies keep only the column mapping. No type-info cache: `JsonSerializerOptions.GetTypeInfo`
  already caches.

## Section 2 — Hot paths

- **Publisher.** `EventPublisherSubscriber` keeps its three handler kinds in copy-on-write arrays per subscribed type;
  subscribe and unsubscribe replace an array and bump a version. Publish reads a snapshot cached per runtime event type —
  the invokers of every subscribed type the event is assignable to, in the current order — rebuilt only when the version
  changed. No scan of all subscriptions, no `IsAssignableFrom` per subscription, no `ConcurrentDictionary.Values` copies,
  no `List<Task>`; a single task is awaited directly. Semantics are unchanged: every invoker is started, a synchronous
  throw becomes a faulted task, the DI wrappers run in order, the first exception surfaces.
- **Registries.** `DynamicEventConsumerRegistry.GetWrappers` becomes polymorphic (as the static registry) with a per-type
  cache cleared by `Register`/`Unregister`; `CompositeEventConsumerRegistry` caches its merged array per event type,
  invalidated by the dynamic registry's version.
- **Aggregate.** `LoadFromHistory` sorts only when the history is out of order. (`AggregateStore.ReadAsync` already skips
  the snapshot query when `TAggregate` is not an `IOriginator`, since E2a.)
- **Outbox failures.** `FailAsync` reads the attempt counts of all its failures in one fenced query (was one read per
  event); updates stay per event. The scheduler fails a run's failures in one call.

## Section 3 — Table scripts

- All three dialects: an `(OwnerId, Sequence DESC)` index on the snapshot table; `IX_{domain}_StreamId` dropped (covered by
  the unique `(StreamId, StreamVersion)` index); `IX_{inbox|outbox}_Status_NextAttemptOn` dropped (covered by
  `IX_…_Processing (Status, NextAttemptOn, Sequence)`).
- SQL Server: the domain, outbox and snapshot tables have `PRIMARY KEY NONCLUSTERED (KeyId)`; every table's
  `IX_{table}_Sequence` is a `UNIQUE CLUSTERED` index (`Sequence` is an identity: unique, and no uniquifier); the inbox
  keeps its non-clustered `(KeyId, Consumer)` key.
- The scripts still create only missing objects. MIGRATION gets, per dialect, a cheap block (create the snapshot index,
  drop the redundant ones) and, for SQL Server, an optional heavy block rebuilding the keys (it rewrites each table: a
  maintenance-window operation).

## Section 4 — E2b follow-ups, domain minors

- **Health rule (E2c-2).** Run health and the breaker count only events on their first attempt
  (`OutboxClaim.AttemptCounts[id] == 1`; events of a store that does not report attempts count as first attempts): a run
  fails when more than half of its first-attempt events failed; an all-failed run counts for the breaker when it had
  first attempts; a run of retries only neither fails nor clears the count unless it published. A poison event is
  reported through parking (Degraded).
- **E2b minors.**
  1. `CountParkedAsync` also counts pending rows at or over the limit (released after the limit was lowered): every row
     with `AttemptCount >= max` except processed ones and live `PROCESSING` leases.
  2. The scheduler counts and logs an event as parked only when its fenced failure matched the row: `OutboxStore`
     reports the matched rows through an internal interface the scheduler tests for.
  3. `SchedulerOptions.ClaimLease` must be positive: setting zero or a negative value throws `ArgumentOutOfRangeException`.
  4. A `DbException` whose `SqlState` is `23505` (unique violation) or `40001` (serialization failure) on append is also
     an `EventStreamConcurrencyException`, even when the re-read shows no change (PostgreSQL REPEATABLE READ /
     SERIALIZABLE); MIGRATION notes that other stricter isolation levels surface the provider's exception.
  5. The inbox reports `PROCESSING` (and logs nothing) when its suspending update matched no row.
  6. `SavepointInsert`: when the savepoint rollback throws, the original `DbException` is kept — an `AggregateException`
     carries both.
- **Domain minors.** `AggregateStateContext` sets its initial state without virtual calls or events from its
  constructor, and runs the transition hooks and events outside its lock (the swap stays under it);
  `AppendVersioningEvent` throws `ArgumentException` for an event of another stream; events without metadata share one
  empty dictionary; metadata values are documented as `JsonElement` after a round trip (unchanged);
  the `IEventSourcingExtensions.DequeueUncommittedEvents` extension, shadowed by the `IEventSourcing` member and never
  reached by a call, is removed (`Replay` stays: `IEventSourcing` has no such member); the `DeleteStream`/`TruncateStream` docs
  match the behavior.

## Section 5 — Tests, benchmarks, docs

- A test asserts that no public type or member of System.Events carries `[Obsolete]` (source scan of the project).
- Tests (each change RED first), System.Events.Tests over SQLite with `FakeTimeProvider` where time matters: an append and
  its outbox write under `AddXEventUnitOfWork(factory)` commit and roll back together; the stores and `AggregateStore`
  resolve the same unit of work instance; a consumer registered twice runs once; converters round-trip as before; publisher snapshots see a subscribe
  and an unsubscribe made after the first publish (and polymorphic order is kept); the dynamic and composite registries
  see `Register`/`Unregister`; out-of-order history still replays in order; the scheduler health rule (poison event
  retries leave the count at zero; a failed first attempt counts); each E2b minor; each domain minor.
- System.Events.IntegrationTests: the cheap MIGRATION block runs against tables created by the E2b scripts; the SQL Server
  table keys are non-clustered with a clustered `Sequence` index; on PostgreSQL an append losing a race under REPEATABLE
  READ throws `EventStreamConcurrencyException`.
- System.Events.Benchmarks (BenchmarkDotNet, not packed, run by hand in the SDK container): publish with 1/5/20
  subscribers plus DI consumers, aggregate replay of 1000 events, converter round-trip. Results before and after go in a
  table in this spec (appended when measured).
- Docs: System.Events README (the events unit of work, registrations, schema, health rule), BREAKING-CHANGES, MIGRATION
  (the index blocks, the optional key rebuild, the isolation note), CHANGELOG, the E2 backlog (E2 complete).

## Verification

System.Events and System.Generators build with 0 warnings; System.Events.Tests and System.Events.IntegrationTests pass
(Docker, Testcontainers); dependents build as before; the benchmark table is filled; one final review on the most
capable model.

## Out of scope

- A new storage provider, a DB-side clock, or cross-version (10.0/10.1) rolling-deploy compatibility.
- Changing metadata round-trip types (documented only).

## Results

BenchmarkDotNet v0.15.8, short job, `mcr.microsoft.com/dotnet/sdk:10.0` container (Linux Ubuntu 24.04.5, 12th Gen Intel
Core i7-12650H, .NET SDK 10.0.401). Publish: `Subscribers` handlers of the event type plus as many of `IEvent`, and one DI
consumer.

| Benchmark | Before mean | Before allocated | After mean | After allocated |
|---|---|---|---|---|
| Publish (1) | 1.721 μs | 960 B | 231.2 ns | 504 B |
| Publish (5) | 1.986 μs | 1264 B | 339.4 ns | 568 B |
| Publish (20) | 3.081 μs | 2320 B | 700.7 ns | 808 B |
| Replay (1000 events) | 20.92 μs | 480 B | 10.60 μs | 480 B |
| Converter round trip | 1.668 μs | 1.18 KB | 1.586 μs | 1.1 KB |

Publishing no longer scans every subscription, copies the handler dictionaries or builds a task list; replay no longer
sorts a history that is already in order. The converter change is a refactor (no hot-path change intended).
