# System.Events (Xpandables.Events) review E1 — builds on 10.1.0, generators rule — design

## Goal

Make Xpandables.Events build again on Xpandables.Net and Xpandables.Data 10.1.0 and align it with the rule applied to
Data, Net, AsyncPaged and Handlers: the library references and flows Xpandables.Generators, registration is generated at
compile time, and no member depends on reflection (no assembly scanning, no `MakeGenericType`/`MakeGenericMethod`, no
`Delegate.DynamicInvoke`, no `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`). A full review (correctness,
performance, duplication) follows as E2.

## Ground rules

- Version stays `10.1.0`; public API and behavior changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG
  (`### Xpandables.Events — E1`) and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Generators: gated, value-equatable models, a tracking name per step.

## Survey (2026-09-29)

System.Events (81 files, ~9.3k lines, 154 tests) has never been reviewed; AspNetCore.Net and AotProbe depend on it. It
does not build: `AddXEventTypes` calls the removed `CacheTypeResolver.RegisterAssemblies` and `AddXCacheTypeResolver()`;
behind those, Data 10.1.0 requires its entities to be data records (`[DataRecord]`, generated metadata). Reflection paths:
`AddXEventTypes(assemblies)` and `AddXEventConsumers(assemblies)` (scanning, `MakeGenericMethod`),
`AddXEventConsumerInboxBehavior()` (rewrites registered consumers, `MakeGenericType` of
`InboxEventConsumerBehavior<TEvent, TConsumer>` and `ILogger<>`), `Aggregate.Mutate` (`Delegate.DynamicInvoke` on every
applied event, fed by `On<TEvent>(Delegate)` and `On(Type, Delegate)`). `EventStore`, `InboxStore`, `OutboxStore` and
their registrations carry "Expression compilation" `[RequiresDynamicCode]` and `DynamicallyAccessedMembers(PublicProperties)`
that Data 10.1.0 no longer needs. `AggregateStore` rolls back with the caller's token (a cancelled operation cannot roll
back) and, inside an outer unit of work (its transaction joins the outer one and its commit does nothing), signals the
scheduler before the rows it enqueued are visible. The JSON event converters already go through `JsonTypeInfo`.

## Decisions (owner, 2026-09-29)

| # | Question | Decision |
|---|---|---|
| E0 | Scope | Split: E1 (this spec) = build on 10.1.0 + generators rule + the pending rows; E2 = full review, recorded in the backlog |
| E1a | Replacement for consumer scanning and the `MakeGenericType` inbox decoration | Generated per assembly: `AddX{Assembly}EventConsumers()`, plus a closed `AddXInboxEventConsumer<TEvent, TConsumer>()` |
| E1b | Signal inside an outer unit of work | Do not signal when the unit of work already had an active transaction (the next poll delivers); record a Data row asking for a public post-commit hook |

## Section 1 — Generator flow, data records, reflection removal, AggregateStore

- **Flow.** `System.Events.csproj` references `..\System.Generators\System.Generators.csproj` with
  `OutputItemType="Analyzer" Private="false" PrivateAssets="none"`; the Xpandables.Events nuspec lists
  `Xpandables.Generators` `10.1.0`. Every generator that runs while System.Events builds must add no warning and nothing
  to its public surface beyond what this spec names (in particular the generators discovering `IEvent` types and consumers
  must not emit registrations into System.Events itself).
- **Data records.** `DataEventDomain`, `DataEventSnapshot`, `DataEventInbox` and `DataEventOutbox` are marked
  `[DataRecord]`. The "Expression compilation" `[RequiresDynamicCode]` on `EventStore<,>`, its nested stream readers,
  `InboxStore<>`, `OutboxStore<>` and on the `AddXEventStore`/`AddXOutboxStore`/`AddXInboxStore`/`AddXAllEventStores`
  overloads, the `RequiresUnreferencedCode` on `AddXAllEventStores`, and the `DynamicallyAccessedMembers(PublicProperties)`
  on their entity type parameters are removed. A custom entity type given to them must be a `[DataRecord]` (documented).
- **Removed** (public, breaking): `IEventExtensions.AddXEventTypes(IServiceCollection, params IEnumerable<Assembly>)`
  (use `services.AddXCacheTypesGenerated()`), `AddXEventConsumers(IServiceCollection, params IEnumerable<Assembly>)`,
  `AddXEventConsumerInboxBehavior(IServiceCollection)`, the private `GetMethod` lookup they used, `AddXEventConverters(IServiceCollection, params IEnumerable<Assembly>)` (scanning; replaced by a parameterless `AddXEventConverters()` registering the four built-in converters — added while planning); `Aggregate.On<TEvent>(Delegate)`
  and `Aggregate.On(Type, Delegate)` (protected). `Aggregate` stores each handler registered by `On<TEvent>(Action<TEvent>)`
  as an `Action<IDomainEvent>` and invokes it directly; an event without a handler still throws
  `UnauthorizedAccessException` (the 403 mapping is confirmed as intended).
- **Added**: `AddXInboxEventConsumer<TEvent, TEventConsumer>(this IServiceCollection)` where `TEvent : class,
  IIntegrationEvent` and `TEventConsumer : class, IEventConsumer<TEvent>, IInboxConsumer`: registers `TEventConsumer`
  (transient) and `IEventConsumer<TEvent>` as `InboxEventConsumerBehavior<TEvent, TEventConsumer>` (transient, closed,
  built by the container), and the consumer wrapper of `TEvent`.
- **Generated consumer registration.** A new `EventConsumerRegistrationGenerator` emits, for each assembly declaring event
  consumers, `System.Events.Generated.{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers(IServiceCollection)`
  (`{Assembly}` as for the handler registrations). For every accessible, non-abstract class implementing
  `IEventConsumer<TEvent>`, one closed registration per implemented interface: `AddXInboxEventConsumer<TEvent, TConsumer>()`
  when `TEvent` is an `IIntegrationEvent` and the class implements `IInboxConsumer`, else
  `AddXEventConsumer<TEvent, TConsumer>(factory: null)`. An open generic consumer whose type parameter is the event is
  closed over every concrete, accessible `IEvent` type of the assembly that satisfies its constraints; if none does,
  warning `XEC002`. An inaccessible consumer: warning `XEC001`, not registered. Gate: nothing when the compilation does
  not reference `System.Events.IEventConsumer`1`, nothing in the assembly that declares it.
- **AggregateStore.** Both rollbacks use `CancellationToken.None`. When `IDataUnitOfWork.HasActiveTransaction` is true
  before `BeginTransactionAsync` (the transaction joins an outer one), the store does not call
  `IEventSchedulerTrigger.Signal()`; outside an outer transaction it signals after the commit, as today.
- **Kept**: `AddXAggregateStore()` registers the open `AggregateStore<>` (`TAggregate : class`: the container closes it
  under Native AOT — the DI model, as ruled for Xpandables.Net's decorators); the JSON converters.

## Section 2 — Tests, docs

- Tests (each change RED first):
  - generator (`System.Generators.Tests` references System.Events): closed consumers, one registration per interface;
    integration consumer implementing `IInboxConsumer` → `AddXInboxEventConsumer`; domain consumer implementing
    `IInboxConsumer` → not wrapped; open consumer closed over the matching events / `XEC002`; inaccessible → `XEC001`;
    no contracts → nothing; the contracts assembly → nothing; the output compiles without warnings;
  - `System.Events.Tests` (analyzer reference to System.Generators, as System.Handlers.Tests):
    `Library_HasNoTrimmingOrDynamicCodeRequirement`; the generated `AddXSystemEventsTestsEventConsumers()` registers the
    assembly's consumers and wraps the inbox ones (a published integration event goes through the inbox);
    `AddXInboxEventConsumer<,>` resolves the behavior over the consumer; `Aggregate` applies events through
    `On<TEvent>(Action<TEvent>)` and throws `UnauthorizedAccessException` for an unhandled one; `AggregateStore` rolls back
    a cancelled append, does not signal inside an active transaction, signals outside one; the stores work over SQLite
    with the `[DataRecord]` entities (append/read a stream, snapshot, outbox enqueue/dequeue, inbox receive/complete),
    adding what `EventSourcingIntegrationTests` does not cover; `EventNameTests` per its pending rows (the
    `RegisterAssemblies` tests deleted, `new CacheTypeResolver()` → the dictionary constructor).
- Flow check: packing Xpandables.Events writes `<dependency id="Xpandables.Generators" version="10.1.0" … />`.
- Docs: System.Events README (consumers and inbox through the generated method and `AddXInboxEventConsumer`;
  `AddXEventTypes` → `AddXCacheTypesGenerated()`; `[DataRecord]` for custom entities; an AOT section); System.Generators
  README (`EventConsumerRegistrationGenerator`, `XEC001`/`XEC002`); BREAKING-CHANGES (removed members, removed `On`
  overloads, no signal inside an outer transaction, rollback not cancellable); MIGRATION; CHANGELOG; pending-adjustments
  (System.Events rows marked fixed, the 403 row confirmed; new System.Data row: a public post-commit hook on
  `IDataUnitOfWork`/`IDataTransaction` so that a joined participant can act after the outer commit); backlog entry
  `docs/superpowers/backlog/2026-09-29-system-events-e2.md` for the full review.

## Verification

System.Generators and System.Events build with 0 warnings; System.Generators.Tests and System.Events.Tests pass
(Docker); the nuspec carries the dependency; AspNetCore.Net and AotProbe build or fail only on their own recorded rows
(new breakages recorded); one final review on the most capable model.

## Out of scope

- E2: correctness, performance and duplication of the rest (converters, scheduler, publisher/subscriber, stores).
- Rows owned by AspNetCore.Net and AotProbe.
- A Data post-commit hook (requested through pending-adjustments).
