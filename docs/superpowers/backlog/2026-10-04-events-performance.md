# System.Events: performance of each process, findings and resolution plan

Measured with `System.Events.Benchmarks` (BenchmarkDotNet 0.15.8, .NET 10, Docker linux-x64, one launch). The stores run
on SQLite in memory (shared cache, pooled connections), so a statement costs a few microseconds and the library's own
work stays visible. Each process is compared with the minimal work that does the same thing: the consumer called
directly, or the minimal ADO.NET statements on the same tables with the same JSON payloads. Reports:
`.superpowers/sdd/events-benchmarks/baseline-*.md`, `cycle2-IntegrationCycleBenchmarks.md` and `anatomy*-AnatomyBenchmarks.md`.

## Measurements

### Publishing (`PublishPathBenchmarks`)

| | Time | Allocated |
|---|---|---|
| Consumer called directly | 0.03 ns | - |
| No handler for the event | **2,482 ns** | 456 B |
| One delegate subscriber | 22 ns | 32 B |
| One DI consumer, no ambient scope | 169 ns | 384 B |
| One DI consumer, in an ambient scope | 96 ns | 131 B |

### Aggregate (`AggregateBenchmarks`)

| Events | Raise and dequeue | Replay from a list | Replay from an array |
|---|---|---|---|
| 1 | 642 ns, 936 B | 110 ns | 93 ns |
| 10 | 4.4 µs, 4.3 KB | 217 ns | 190 ns |
| 100 | 42.9 µs, 37 KB (429 ns, 371 B per event) | 1.46 µs | 1.38 µs |

### Event store and aggregate store (`StoreAppendBenchmarks`, `StoreReadBenchmarks`)

| | Raw ADO.NET | `IEventStore` | `IAggregateStore` | Commands (library / raw) |
|---|---|---|---|---|
| Append 1 event | 37.8 µs, 5 KB | 73.4 µs, 29 KB | 101.4 µs, 39 KB | 2 / 2 |
| Append 10 events | 114 µs, 22 KB | 361 µs, 128 KB | 427 µs, 144 KB | 2 / 2 |
| Read 10 events | 34.3 µs, 11 KB | 90.5 µs, 38 KB | 98.7 µs, 41 KB | 1 / 1 |
| Read 100 events | 169 µs, 96 KB | 511 µs, 188 KB | 526 µs, 193 KB | 1 / 1 |

### Outbox and inbox (`IntegrationCycleBenchmarks`)

An outbox cycle is the events enqueued, then one scheduler run that claims, publishes and completes them.

| | Raw ADO.NET | Library | Library, one event at a time | Commands (library / raw) |
|---|---|---|---|---|
| Outbox cycle, 10 events | 197 µs, 27 KB | 3,734 µs (19x), 477 KB | 1,774 µs (9x) | 14 / 3 |
| Outbox cycle, 100 events | 1,456 µs, 228 KB | 27,468 µs (19x), 3.8 MB | 19,387 µs (13x) | 105 / 3 |
| Inbox receive and complete | 46 µs, 2.3 KB | 114 µs, 46 KB | | 3 / 2 |

## Anatomy (`AnatomyBenchmarks`)

| Step | Time | Allocated |
|---|---|---|
| Creating a domain event (`Guid.CreateVersion7`, `DateTime.UtcNow`) | 300 ns | 112 B |
| Converting 10 domain events to entities | 6.9 µs | 7.6 KB |
| Inserting 10 entities through the repository (with their conversion) | 301 µs | 116 KB |
| The same statement, bound by System.Data's binder, sent on a raw connection | 285 µs | 64 KB |
| A scope, `IEventPublisher` and `IOutboxStore` resolved | 1.4 µs | 2.9 KB |
| A scope, its services and one `IOutboxStore.CompleteAsync` | 38 µs | 22 KB |
| Enqueuing 10 integration events | 401 µs | 140 KB |
| Enqueuing 10, claiming them, completing them in one call | 964 µs | 278 KB |

What the numbers are made of:

- **Raising an event.** 300 of the 430 ns are the event's own creation: a version 7 GUID (random bytes from the OS) and
  the clock. The library's part is about 130 ns and 260 B: the event is cloned up to three times (F6).
- **Appending.** The statement is the cost. The repository sends one multi-row insert with every column bound as a
  parameter: 12 per event, 120 for 10 events. On a raw connection that statement costs 285 µs; System.Data adds 16 µs
  (5%), the conversion 0.7 µs per event. The raw baseline binds 3 parameters per event and inlines the rest: both cost
  about 2.6 µs per bound parameter in Microsoft.Data.Sqlite (raw 8.5 µs per event for 3, library 32 µs for 12). At
  every append 2 of the 12 values are always null (`UpdatedOn`, `DeletedOn`), 2 more unless the enricher sets them
  (`CausationId`, `CorrelationId`).
- **Outbox cycle.** For 10 events, one at a time (1,774 µs): enqueuing is 401 µs (13 parameters per event, 7 of them
  null); claiming and completing once is 563 µs; the scheduler's per-event work is the remaining 810 µs, 81 µs per
  event, almost all of it the completion each event sends on its own (38 µs in an empty table, more when the row is
  updated). Running the events concurrently adds 40% (100 events) to 110% (10 events) on top: SQLite's shared cache
  locks the table, so concurrent writers wait on each other. That part belongs to the benchmark's database, not to the
  library.
- **Inbox.** A first delivery is a lookup that finds nothing, an insert, then the completion: 3 commands against the
  minimal 2. Each statement is built from its expression tree on every call (F3).
- **Reading.** 3.4 µs per event above the raw read: every column of the row is read (13 against 3), the statement is
  built from its expression tree, and the aggregate store collects the envelopes in a list before replaying them.

## Measured again on master after System.Data #20 (2026-10-05)

System.Data now reads columns typed, maps rows through one row mapper per result set, builds statements and inserts with
fewer allocations. Reports: `.superpowers/sdd/events-benchmarks/rebased-*.md` (one launch). Ratios to the raw ADO.NET
work of the same run.

| | Before #20 | After #20 |
|---|---|---|
| Append 1 / 10 events, event store | 73.4 µs, 29 KB / 361 µs, 128 KB | 67.6 µs, 20 KB / 354 µs (3.0x), 88 KB |
| Append 1 / 10 events, aggregate store | 101 µs, 39 KB / 427 µs, 144 KB | 101 µs, 30 KB / 420 µs (3.6x), 104 KB |
| Read 10 / 100 events, event store | 90.5 µs, 38 KB / 511 µs, 188 KB | 89.0 µs (2.5x), 32 KB / 523 µs (3.1x), 177 KB |
| Outbox cycle, 10 events | 2,081 µs, 477 KB | 2,020 µs (11.4x), 352 KB |
| Outbox cycle, 10 events one at a time | 1,774 µs | 1,465 µs (8.2x) |
| Outbox cycle, 100 events | 26.3 ms, 3.8 MB | 25.9 ms (19.1x), 2.9 MB |
| Inbox receive and complete | 103 µs, 45.8 KB | 98 µs (2.3x), 33.3 KB |
| A completion in its scope | 38 µs, 22 KB | 36.7 µs, 18 KB |
| Enqueue 10 integration events | 401 µs, 140 KB | 354 µs, 80 KB |
| 10 entities through the repository / the same statement raw | 301 / 285 µs | 311 / 291 µs |

Publishing and the aggregate do not use System.Data: unchanged (no handler 2.71 µs and 456 B, a DI consumer 185 ns and
384 B, raising 444 ns per event). What remains is System.Events' own: the statements still carry 12 and 13 parameters
per event (on SQLite, 2.6 µs each: the insert statement is 94% of an append), the scheduler still completes each event
alone (in a sequential run of 10 events, 608 of 1,465 µs: 61 µs per event), the reads stay at 2.5 to 3x, the publish and
aggregate findings are untouched. The findings below stand; their measured costs are the ones above where they differ.

## Findings

| # | Process | Finding | Measured cost |
|---|---|---|---|
| F1 | Outbox cycle | The scheduler completes each published event in its own command, in the event's scope | 81 µs per event, 46% of a sequential cycle; 90 of 105 commands for 100 events |
| F2 | Append, enqueue | A null value is bound as a parameter in a multi-row insert: 2 to 4 of 12 per domain event, 7 of 13 per integration event | about 2.6 µs per parameter on SQLite: 5 to 10 µs per domain event, 18 µs per integration event |
| F3 | Every store | Fixed-shape statements are built from their expression tree on every call (stream version, read stream, inbox lookup, snapshot); `LatestRowAsync` reads the whole row, `EventData` included, to learn a version | the translation of each statement on each call; a row read for a number |
| F4 | Publish | `Trace.WriteLine` with an interpolated string when an event has no handler | 2.48 µs and 456 B for doing nothing |
| F5 | Publish | `EventConsumerWrapper` resolves `IServiceScopeFactory` from the root provider on every publish made without an ambient scope | one root lookup per publish (169 ns, 384 B against 96 ns, 131 B in a scope) |
| F6 | Aggregate | `AppendVersioningEvent` clones the event once per missing value: stream id (when empty), stream name (whitespace by default, so nearly always), version (always) | about 130 ns and 260 B per raised event |
| F7 | Read | `AggregateStore` collects the stream into a list, then copies it into an array to replay it | one list and one array per load (replay from an array 1.38 µs against 1.46 µs from a list for 100 events) |
| F8 | Inbox | `new InboxOptions()` on every call when no options monitor is registered | one allocation per receive |

Checked and not a finding: `EventSchedulerTrigger.Signal` catches the `SemaphoreFullException` of a lost race; the
event registries are frozen, names cached, JSON source-generated, row readers generated and inserts multi-row.

## Resolution plan

Every change is in System.Events, except D2, which asks for one change in System.Data. Each step is measured with the
benchmark that showed the finding and kept only if it gains.

### Decisions for the owner

Owner's answers (2026-10-05): **D1, option A** (one completion per run). A redelivered event is not the consumer's
concern: a consumer registered with `AddXInboxEventConsumer` runs behind `InboxEventConsumerBehavior`, whose
`IInboxStore.ReceiveAsync` answers `DUPLICATE` for an event already processed, so a run republished after a crash is
absorbed by the inbox. **D2** belongs to System.Data and was fixed there first (System.Data #21: a null value an insert or
an update writes is the `NULL` literal; on SQL Server 100 rows went from 9.6 to 6.2 ms).

- **D1 (F1): complete the published events of a run in one call.** The scheduler collects the ids of the events it
  published and completes them in one `CompleteAsync` after the batch, in its own scope, as failures already are
  (`RecordFailuresAsync`). Gain: 10 events one at a time 1,465 µs to about 900 µs; 100 events 105 commands to 6.
  Cost: a process that dies between publishing and completing republishes the events of its run already published,
  instead of the one event in flight; the inbox absorbs the redelivery (see above).
- **D2 (F2): System.Data writes `NULL` for a null value in a multi-row insert, instead of binding a parameter.** One
  internal change in `DataSqlBuilder`'s insert batch (the value is null: the literal, no parameter). Gain: 2 to 4
  parameters fewer per domain event, 7 per integration event, on every provider. Cost: the statement text varies with
  which columns are null, so a provider caching plans by text (SQL Server) caches a few more shapes; the text already
  varies with the row count. Recommended: yes. The alternative, inside System.Events only, is to accept the cost: the
  event store cannot choose which columns `InsertAsync` binds.

### Steps

1. **F4.** `EventPublisherSubscriber` returns when an event has no handler, without tracing: an event nobody consumes is
   a valid state. Test: publishing an unhandled event completes and allocates nothing.
2. **F5.** `EventConsumerWrapper` takes `IServiceScopeFactory` once (constructor) and creates its scope from it. Test:
   a publish without an ambient scope consumes in a scope of its own and disposes it.
3. **F6.** `IDomainEvent` (internal default or `DomainEvent`) gets one clone that sets stream id, name and version
   together; `AppendVersioningEvent` calls it once, and not at all when the three values are already right. Tests: the
   raised event carries the aggregate's id, name and version; an event with all three already set is not cloned.
4. **F3.** The fixed-shape statements become compiled queries (`DataQuery.Compile`) held by the stores: the stream's
   last version (projected to `StreamVersion` alone), the stream read, the inbox lookup, the latest snapshot. The
   statements with an IN-list (claim, complete, fail) stay built per call: an IN-list cannot be compiled. Tests: the
   existing store tests, plus the version of a stream whose last event is deleted.
5. **F7.** `AggregateStore` replays the envelopes as they are read, without the list and the array. Test: an aggregate
   loaded from 100 events has the replayed state and version.
6. **F8.** A static default `InboxOptions` when no monitor is registered.
7. **D1**. Tests: a run of N events completes them in one command; an event that fails is recorded and not
   completed; a cancelled run completes what was published before the cancellation.
8. **D2**: done in System.Data #21.
9. Final benchmark (three launches), results appended here, README notes where behavior changes (D1: what a crash
   republishes).

Expected after the plan (from the measurements after System.Data #20): an outbox cycle of 10 events one at a time from
1,465 µs to about 700 µs; enqueue from 35 to about 17 µs per event; append of 10 events from 354 µs to about 290 µs on
SQLite; publish without a handler from 2.7 µs to a few nanoseconds.

## Results (2026-10-05, final code on System.Data #20 and #21, three launches per benchmark)

Reports: `.superpowers/sdd/events-benchmarks/final-*.md`. "Before" is the first measurement of this document (one launch,
master before System.Data #20). Ratios to the raw ADO.NET work of the same run.

| | Before | After |
|---|---|---|
| Outbox cycle, 10 events | 2,081 µs (13x), 477 KB, 14 commands | **921 µs (5.5x), 172 KB, 5 commands** |
| Outbox cycle, 10 events one at a time | 1,774 µs | 916 µs |
| Outbox cycle, 100 events | 26.3 ms (19.6x), 3.8 MB, 105 commands | **6.9 ms (5.2x), 1.0 MB, 6 commands** |
| Outbox cycle, 100 events one at a time | 19.4 ms | 6.2 ms |
| Append 1 event, event store / aggregate store | 73.4 / 101 µs | 59.2 / 69.2 µs |
| Append 10 events, event store / aggregate store | 361 µs (3.2x), 128 KB / 427 µs | **226 µs (1.9x), 65 KB** / 245 µs |
| Read 10 events, event store / aggregate store | 90.5 / 98.7 µs | 97.6 / 82.6 µs |
| Read 100 events, event store / aggregate store | 511 / 526 µs (3x), 188 KB | 542 / 530 µs (3.1x), 170 KB |
| Inbox receive and complete | 103 µs, 45.8 KB | 89 µs, 24 KB |
| Publish, no handler | 2,482 ns, 456 B | **14 ns, 0 B** |
| Publish, one DI consumer without an ambient scope | 169 ns, 384 B | 184 ns, 384 B |
| Raise and dequeue 100 events | 42.9 µs, 37 KB | 42.6 µs, 26 KB |

Anatomy: enqueuing 10 integration events 401 µs → 177 µs (System.Data #21: the 7 null columns of each event are
`NULL`), the insert of 10 domain events 301 µs → 204 µs, a completion in its scope 38 → 35 µs (now sent once per run).

What remains:

- **Reads stay at about 3x** the raw read: the raw baseline reads 3 columns and deserializes; the store reads the columns
  of an envelope (id, name, version, stream, position, time, causation, correlation, data) through the generated row
  reader and converts each event. Equal on SQL Server's typed reads; on SQLite each column is read as stored and
  converted. Not a finding of this plan: a narrower read would drop envelope fields the API returns.
- **A publish without an ambient scope** still creates a scope per consumer wrapper (184 ns): the factory lookup the
  plan removed was a small part; the scope itself is required to resolve scoped consumers.
- **Raising an event** is dominated by the event's own creation (a version 7 GUID and the clock, 300 ns of 430 ns); the
  saved copies show in the allocations (37 → 26 KB for 100 events).
