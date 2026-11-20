# RFC 0001 — Xpandables.Sagas

| | |
|---|---|
| Status | **Implemented** (2026-11-21) — see section 32.2 for where the implementation departs from the sketches |
| Date | 2026-11-20 |
| Target | Xpandables 11.x (additive: a new package, no breaking change to existing ones) |
| Builds on | Xpandables.Events 11.0.0, Xpandables.Data 11.0.0, Xpandables.Net 11.0.0, Xpandables.Generators 11.0.0 |
| Out of scope | A RabbitMQ (or any broker) transport: separate RFC (see [ADR-9](#adr-9--the-transport-is-out-of-scope)) |

---

## Table of contents

1. [Summary](#1-summary)
2. [Context and motivation](#2-context-and-motivation)
3. [Goals and non-goals](#3-goals-and-non-goals)
4. [What Xpandables already provides](#4-what-xpandables-already-provides)
5. [Architectural principles](#5-architectural-principles)
6. [Architecture decisions](#6-architecture-decisions)
7. [The three models](#7-the-three-models)
8. [Architecture overview](#8-architecture-overview)
9. [Core abstractions](#9-core-abstractions)
10. [Default implementations](#10-default-implementations)
11. [Saga state](#11-saga-state)
12. [State machine](#12-state-machine)
13. [Compensation engine](#13-compensation-engine)
14. [Timeout management](#14-timeout-management)
15. [Retry and failure policies](#15-retry-and-failure-policies)
16. [Event bus integration](#16-event-bus-integration)
17. [Transactional consistency and transaction boundaries](#17-transactional-consistency-and-transaction-boundaries)
18. [Outbox, inbox and idempotence](#18-outbox-inbox-and-idempotence)
19. [Delivery guarantees](#19-delivery-guarantees)
20. [Reliability model](#20-reliability-model)
21. [Auditing](#21-auditing)
22. [Observability](#22-observability)
23. [Developer experience](#23-developer-experience)
24. [Persistence](#24-persistence)
25. [Versioning and evolution](#25-versioning-and-evolution)
26. [Testing](#26-testing)
27. [Native AOT](#27-native-aot)
28. [Packages](#28-packages)
29. [Complete examples](#29-complete-examples)
30. [Comparative analysis](#30-comparative-analysis)
31. [Changes required in other libraries](#31-changes-required-in-other-libraries)
32. [Delivery plan](#32-delivery-plan)
33. [Open questions](#33-open-questions)
34. [Appendix A — Mapping of the requested contracts](#appendix-a--mapping-of-the-requested-contracts)

---

## 1. Summary

Xpandables.Sagas adds **long-running, distributed business transactions** to Xpandables: a business process spanning
several services (payment, stock, delivery, …), each with its own database, made consistent **without distributed
transactions** by a sequence of local transactions and, on failure, **compensations**.

It is a thin, coordination-only layer over what Xpandables.Events already provides: the transactional outbox, the
idempotent inbox, the relay (scheduler), scheduled integration events, correlation, telemetry and the events unit of
work. Sagas adds what is missing:

- a **persistent saga instance** (state, data, version) with optimistic concurrency;
- a **saga engine** that routes each integration event to its saga instance, applies a declarative **state machine**,
  and writes the outgoing messages **in the same local transaction** as the new saga state and the inbox receipt;
- **compensation**, **timeouts**, **step retries**, **auditing** and **observability** of sagas;
- a fluent **developer API** (`Saga<TData>`) and Native AOT compatible registration.

The three models are supported: **orchestration** (a saga sends commands and waits for replies), **choreography**
(services react to each other's events; Sagas optionally *observes* such a flow), and **hybrid** (an orchestrated core
publishes events that other services consume independently).

---

## 2. Context and motivation

Xpandables is the foundation of several distributed platforms: marketplace, live commerce, payments, bookings,
deliveries, subscriptions, auctions, dating, services. Each needs business processes that cross service boundaries:

> Order placed → payment captured → stock reserved → delivery created → order completed; and if delivery cannot be
> created, the stock is released and the payment refunded.

Today each team rebuilds this with ad-hoc consumers, status columns and timers. The outcome is uneven: missing
compensations, timers that do not survive a restart, duplicate processing, no view of the processes in flight. Sagas
makes this a framework concern, at the level of quality of the Xpandables.Events relay.

Two-phase commit is excluded: it couples the availability of every participant, needs a transaction coordinator
across heterogeneous stores and brokers, and does not exist for most brokers. Sagas trade atomicity for **eventual
consistency with explicit compensation**.

---

## 3. Goals and non-goals

### Goals

- G1. Orchestrated, choreographed (observed) and hybrid sagas, on one engine.
- G2. Saga state that survives restarts, deployments and crashes.
- G3. Every state change, its outgoing messages and the inbox receipt of the message that caused it: **one local
  transaction**. No lost message, no ghost message, no partial commit.
- G4. Effectively-once business processing of each message by a saga, under at-least-once delivery.
- G5. Compensation in reverse order, timeouts, step retries, failure policies.
- G6. Auditing of every saga lifecycle event; OpenTelemetry traces, metrics, health checks, structured logs.
- G7. Contracts first, replaceable providers, no business dependency, Native AOT compatible.
- G8. A fluent API that hides the engine from business code; deterministic unit testing of a saga without a database.

### Non-goals

- N1. **A new outbox, inbox, idempotency store or event bus.** Xpandables.Events has them (section 4). Gaps are filled
  in Xpandables.Events itself (section 31).
- N2. **A broker transport** (RabbitMQ, Kafka, Azure Service Bus). `IEventBus` is the seam; transports are separate
  RFCs (ADR-9).
- N3. **Workflow-as-code with deterministic replay** (Temporal, Dapr Workflows style). Sagas persists state, not an
  execution history to replay; see section 30 for the trade-off.
- N4. Distributed transactions, 2PC, `System.Transactions` escalation to a distributed coordinator.
- N5. A visual designer, BPMN, or a hosted workflow server.
- N6. In v1: sub-sagas, an Entity Framework saga store (section 32). Parallel steps are in v1 (section 13.6).

---

## 4. What Xpandables already provides

The request listed several components to build. Most exist. Sagas **reuses** them and adds no parallel contract;
a parallel contract would bring nothing new and would split the operational model (two outboxes to monitor, two
dead-letter procedures, two retention policies).

| Requested | Existing component (Xpandables.Events unless stated) | Sagas |
|---|---|---|
| Outbox (`IOutbox`, store, dispatcher, retry, cleanup, metrics, health) | `IOutboxStore` (fenced claims with leases, retries with backoff, parking, requeue, purge), `Scheduler`/`IHostedScheduler` (the relay: parallel delivery, per-key ordering, circuit breaker, drain on shutdown), `EventRetentionService`, `SchedulerHealthCheck`, outbox metrics | Reused as is |
| Inbox (`IInbox`, store, processor, deduplication) | `IInboxStore` (receipt per consumer, leases, retries, suspension), `InboxEventConsumerBehavior`, `IInboxConsumer`, `IIntegrationEventReceiver` | Reused: each saga is an inbox consumer |
| Idempotence (`ISagaProcessedMessageStore`, deduplication store, idempotency provider) | The inbox receipt **in the same transaction** as the consumer's writes (events unit of work); Xpandables.Handlers `IIdempotencyStore` for HTTP commands | Reused |
| Timers | Scheduled integration events (`IIntegrationEvent.NotBefore`), delivered on time by the relay (`IOutboxStore.GetNextDueOnAsync`) | Timeouts are scheduled events (ADR-6) |
| Retry, exponential backoff, circuit breaker, dead letter | Relay and inbox retries (`SchedulerOptions.EventRetryBaseDelay`/`MaxDelay`, jitter), `SchedulerBackoff.GetRetryDelay`, the relay's circuit breaker, parking and suspension (dead letters) with list/requeue/purge | Reused for transport-level failures; step retries reuse `SchedulerBackoff` (section 15) |
| Transaction boundaries | Events unit of work (`EventStoreServiceKeys.UnitOfWork`, an `IDataUnitOfWork`), savepoints, `IDataTransaction.OnCommitted`, `DataCommitOutcomeUnknownException`, `IPendingIntegrationEvents`, `IAggregateStore.AppendAsync(aggregate, integrationEvents)` | Reused: the saga store writes through the events unit of work |
| Event bus | `IEventBus` (outbound transport seam), `IntegrationEventEnvelope` (wire contract), `IIntegrationEventReceiver` (inbound), `IEventPublisher`/`IEventSubscriber` (in process) | Reused, nothing new (ADR-1) |
| Correlation | `ICorrelationContextAccessor`, enrichers; a consumer run by the receiver runs with the event's correlation id and the event id as causation id, so what it enqueues carries them | Basis of reply correlation (ADR-5) |
| State machine | `System.States` (`IState`, `StateContext<TState>`), `AggregateStateContext<TState>` | Not reused for the saga machine (ADR-4) |
| Telemetry | `ActivitySource`/`Meter` `Xpandables.Events`, W3C trace context stored with each outbox row, `consume` spans | Sagas adds its own source and meter, parented by the existing spans |
| Dialects | SQL Server, PostgreSQL, SQLite (event store scripts and dialects); Xpandables.Data also has MySQL and Oracle | Sagas follows Xpandables.Events: the same three |
| Paging | Xpandables.AsyncPaged | Monitoring queries return `IAsyncPagedEnumerable<T>` |

What does **not** exist, and is the subject of this RFC: a saga instance and its store, the engine that correlates
messages to instances and runs a state machine, compensation, step-level timeouts and retries, saga auditing, saga
telemetry, and the developer API.

---

## 5. Architectural principles

The principles of the Xpandables.Events relay, applied to Sagas:

| Principle | Application |
|---|---|
| Contracts first | Every component is behind an interface (`ISagaStore`, `ISagaEngine`, `ISagaRegistry`, `ISagaFailurePolicy`, `ISagaAuditSink`, …); defaults are registered only when none is. |
| Decoupled infrastructure | The engine knows integration events, the events unit of work and `ISagaStore`; nothing about brokers, SQL or EF. |
| Replaceable providers | Store, engine, failure policy, audit sinks, serializer context: registered with `AddX…<T>()` overloads replacing the default. |
| Null business dependency | No business type in the framework; saga data is the application's own `TData`. |
| High cohesion | One package; the saga engine owns correlation, transitions and compensation; persistence owns SQL. |
| Low coupling | Participants never reference Sagas: they consume and publish ordinary integration events. |
| No reinvention | Outbox, inbox, relay, timers, backoff, retention, dialects, paging, serialization context: reused (section 4). |

---

## 6. Architecture decisions

### ADR-1 — Build on Xpandables.Events; no parallel outbox, inbox or idempotency store

**Decision.** Sagas depends on Xpandables.Events and uses its outbox, inbox, relay, events unit of work and scheduled
events. It defines no `IOutbox*`, `IInbox*` or deduplication contract.

**Why.** The requested properties (no lost events, no ghost events, no partial commit, duplicate protection, replay
safety) are those the Events outbox and inbox already guarantee, with fencing, leases, ordering, parking and
retention. A second implementation would add nothing and double the operations surface.

**Consequence.** Any gap found during implementation is fixed in Xpandables.Events (section 31), where every consumer
benefits.

### ADR-2 — Saga messages are integration events

**Decision.** Commands sent by a saga (`ProcessPaymentRequested`), the participants' replies (`PaymentSucceeded`),
the events a saga publishes (`OrderConfirmed`) and the saga's own timeouts are all `IIntegrationEvent`s, named and
versioned with `[EventName]`, serialized through the registered `JsonSerializerContext`.

**Why.** One wire contract (`IntegrationEventEnvelope`), one delivery path (outbox → relay → bus or receiver → inbox),
one naming and upcasting model. Participants stay ignorant of sagas: a payment service consumes
`ProcessPaymentRequested` like any other integration event.

**Consequence.** "Command" is a naming convention (`…Requested`), not a type. Point-to-point routing of commands, when
a broker is used, is a transport concern (the envelope's name is the routing key).

### ADR-3 — State-based persistence of the saga instance

**Status.** Accepted (2026-11-20).

**Decision.** A saga instance is **one row** (state, data as JSON, version) updated with optimistic concurrency, plus
an append-only **history** table written in the same transaction. Not an event-sourced aggregate.

**Options considered.**

| | State-based row (chosen) | Event-sourced aggregate (`AggregateStateContext`) |
|---|---|---|
| Reuse | Xpandables.Data (`[DataRecord]` mapping, dialects, unit of work) | `IAggregateStore`, snapshots, optimistic concurrency of the event store |
| Queries (monitor: running, failed, past deadline) | Direct, indexed | Needs a projection (eventually consistent) |
| Audit trail | History table, same transaction | The stream itself |
| Saga data | One JSON document of `TData` | Must be rebuilt by replaying events: every data change becomes an event type, generic over `TData`, registered in the compile-time `EventTypeRegistry` |
| Familiarity | MassTransit and NServiceBus sagas work this way | Closer to Temporal's history |

**Why.** Monitoring (find stuck or failed sagas) is a first-class requirement and needs indexed queries on status and
deadline; the event-sourced option would need a projection and per-saga event types for data changes. The audit
requirement is met by the history table in the same transaction.

**Consequence.** New tables (section 24), with scripts for the three dialects of Xpandables.Events.

### ADR-4 — A declarative state machine, persisted by name

**Decision.** A saga definition declares its states by **name** and its transitions as a table `(state, event name,
guard) → (actions, next state)`. The current state is persisted as its name. `System.States` is not used for it.

**Why.** `System.States` implements the GoF State pattern: states are objects entering and exiting an in-memory
context. A saga's state must be persisted, resolved after a restart, versioned, and changed only by messages; a
transition table is the model that gives that, and lets the engine reject unexpected events deterministically.
`AggregateStateContext` remains the right tool for a state machine inside an aggregate.

### ADR-5 — Correlation strategies

**Decision.** An incoming event is routed to a saga instance by, in this order:

1. **Saga id** — the saga's own messages (timeouts, cancellation requests) carry it.
2. **Causation** — a reply enqueued by a participant **while consuming** a saga command carries that command's event id
   as its `CausationId` (existing behavior of the receiver's ambient correlation context). The engine records the id
   of each command it sends as a correlation key of the instance.
3. **Business key** — `CorrelateBy<TEvent>(e => e.OrderId.ToString())`, declared in the definition, for start events
   and for replies produced outside the command's consumer (a payment webhook arriving an hour later).

**Why.** Causation correlation needs no cooperation from participants; business keys cover asynchronous replies. The
flow's `CorrelationId` is not a reliable key: one request may start several sagas, and it is kept for tracing.

**Consequence.** A correlation index table `(SagaName, Key) → SagaId`, unique, used for both strategies; a start
event whose key already exists does not start a second instance (idempotent start).

### ADR-6 — Timeouts are scheduled integration events with a token

**Decision.** Arming a timeout enqueues a `SagaTimeoutElapsed` integration event (saga id, step, token) with
`NotBefore`, in the transaction of the transition. On delivery, the engine ignores it unless the instance is still in
that step with that token. Nothing is ever deleted.

**Why.** It is the "Cancelling: nothing to delete" pattern Xpandables.Events documents for scheduled events: durable,
transactional, delivered on time by the existing relay, and safe under redelivery.

### ADR-7 — Two levels of retry

**Decision.** Transport-level failures (an exception in the saga engine, a database deadlock, a broker outage) are
retried by the existing inbox and relay machinery. Business-level failures (a participant replies `PaymentDeclined`
with a transient reason, a step times out) are retried by the **saga** with a persisted attempt count and a scheduled
resend, then handed to the failure policy (compensate or fail).

**Why.** The two have different owners and different horizons: seconds for infrastructure, minutes or hours for
business retries that must survive restarts.

### ADR-8 — One package, the existing conventions

**Decision.** One project `System.Sagas`, package `Xpandables.Sagas`, namespace `System.Sagas`, depending on
Xpandables.Events. The ADO.NET store and the SQL scripts of the three dialects are inside, as in Xpandables.Events. The
optional generated registration lives in Xpandables.Generators. See section 28 for the requested split and why it is
not followed.

### ADR-9 — The transport is out of scope

**Decision.** No broker transport in this RFC. Sagas states what it **requires** from any `IEventBus` transport:

- at-least-once delivery, with the consumer acknowledging only after `IIntegrationEventReceiver.ReceiveAsync` returns;
- a negative acknowledgment with redelivery on `InboxEventDeferredException` (after `RetryAfter` when the broker
  supports a delay);
- the envelope's headers carried intact: event id, name, version, partition key, correlation id, causation id, W3C
  trace context;
- ordering per partition key when the broker supports it (a saga's commands use the saga id as partition key);
- tolerance of duplicates and reordering is **not** required: the inbox and the state machine handle them.

**Why.** A transport is useful without sagas, has its own decisions (topology, routing, confirms, Native AOT support of
the client library) and its own test matrix. A RabbitMQ transport RFC is recommended as a separate work item.

---

## 7. The three models

### Choreography

Services react to each other's events; no coordinator.

```mermaid
flowchart LR
    O[Ordering] -- OrderCreated --> P[Payments]
    P -- PaymentSucceeded --> I[Inventory]
    I -- InventoryReserved --> D[Delivery]
    D -- DeliveryCreated --> O
```

**What exists.** Everything a choreography needs is in Xpandables.Events: each service consumes through the inbox,
writes its state and its next event in one transaction, and the relay delivers it. Sagas adds no runtime to a pure
choreography.

**What Sagas adds: observing sagas.** A choreography has no place that knows whether the process finished. An
*observing saga* is a saga definition that **only consumes** the flow's events (`Observe<TEvent>()`): it tracks the
process's state, exposes it to monitoring, and arms timeouts ("no `DeliveryCreated` 48 hours after
`PaymentSucceeded`"). When a timeout elapses it may **publish** an event (`OrderStalled`) that the participants react to
— which is a step towards orchestration, and is the boundary of the model.

Compensation in a choreography is each participant's reaction to failure events (`PaymentRefunded` on
`InventoryReservationFailed`); it is designed per flow, not by the framework.

### Orchestration

A saga instance sends commands and waits for replies; it owns the process's state and its compensation.

```mermaid
sequenceDiagram
    participant S as OrderSaga
    participant P as Payments
    participant I as Inventory
    participant D as Delivery
    S->>P: ProcessPaymentRequested
    P-->>S: PaymentSucceeded
    S->>I: ReserveInventoryRequested
    I-->>S: InventoryReserved
    S->>D: CreateDeliveryRequested
    D-->>S: DeliveryFailed
    S->>I: ReleaseInventoryRequested
    S->>P: RefundPaymentRequested
```

### Hybrid

An orchestrated core (payment, stock) where consistency matters; everything else (notifications, analytics, search
indexing) consumes the events the saga **publishes**, with no reply expected.

```mermaid
flowchart LR
    subgraph Orchestrated
      S[OrderSaga] -->|ProcessPaymentRequested| P[Payments]
      P -->|PaymentSucceeded| S
      S -->|ReserveInventoryRequested| I[Inventory]
      I -->|InventoryReserved| S
    end
    S -- OrderConfirmed --> N[Notifications]
    S -- OrderConfirmed --> A[Analytics]
    S -- OrderConfirmed --> X[Search indexing]
```

`saga.Publish(...)` enqueues an event in the saga's transaction; the services consuming it are ordinary inbox
consumers. A failure in a choreographed consumer never affects the saga.

---

## 8. Architecture overview

### Components

```mermaid
flowchart TB
    subgraph App[Application code]
      SD[Saga&lt;TData&gt; definitions]
    end
    subgraph Sagas[Xpandables.Sagas]
      REG[ISagaRegistry]
      ENG[ISagaEngine]
      CON[SagaEventConsumer&lt;TSaga,TEvent&gt;]
      STO[ISagaStore - SagaStore over Xpandables.Data]
      POL[ISagaFailurePolicy]
      AUD[ISagaAuditSink]
      MAN[ISagaManager]
      TEL[Telemetry: ActivitySource / Meter Xpandables.Sagas]
      HC[SagaHealthCheck]
    end
    subgraph Events[Xpandables.Events - existing]
      RCV[IIntegrationEventReceiver]
      INB[InboxEventConsumerBehavior + IInboxStore]
      OUT[IOutboxStore]
      REL[Scheduler relay]
      BUS[IEventBus - optional transport]
      UOW[Events unit of work - IDataUnitOfWork]
    end
    SD --> REG
    BUS -.inbound adapter.-> RCV
    REL --> BUS
    REL --> RCV
    RCV --> INB --> CON --> ENG
    ENG --> REG
    ENG --> STO
    ENG --> POL
    ENG --> OUT
    ENG --> AUD
    STO --> UOW
    OUT --> UOW
    INB --> UOW
    MAN --> OUT
    HC --> STO
```

### Handling one message

All the writes below commit in **one transaction** of the events unit of work.

```mermaid
sequenceDiagram
    participant R as Receiver (relay or broker adapter)
    participant IB as Inbox behavior
    participant E as Saga engine
    participant ST as Saga store
    participant OB as Outbox store
    R->>IB: PaymentSucceeded
    IB->>IB: begin transaction, inbox ReceiveAsync (saga:Marketplace.Order)
    alt DUPLICATE
      IB-->>R: return (already processed)
    else ACCEPTED
      IB->>E: HandleAsync(event)
      E->>ST: FindByKey(causation id / business key)
      E->>E: transition: guard, actions, next state (pure)
      E->>ST: Update(instance, expectedVersion) + history rows
      E->>OB: Enqueue(ReserveInventoryRequested, SagaTimeoutElapsed@NotBefore)
      IB->>IB: inbox CompleteAsync, COMMIT
      E-->>R: after commit: signal the relay, audit sinks
    end
```

A concurrency conflict (another message updated the instance first), a database failure or a bug throws inside the
consumer: the inbox behavior rolls the consumer's writes back to its savepoint (instance, history, outbox rows, and the
post-commit callbacks registered after the savepoint), records the failure on the receipt and commits that; the message
is retried with backoff, then suspended (dead letter) after `InboxOptions.MaxAttempts`. A crash before the commit keeps
nothing: the receipt's lease expires and the message is received again. (Verified in phase 0, section 32.1.)

### Engine core: a pure decision function

The engine is split in two:

- **Decide** (pure): `(definition, instance, data, event, now) → Decision` — the next state, the new data, the
  messages to send, publish and schedule, the history records. No I/O, no clock other than `now`, no randomness. It is
  what unit tests exercise (section 26).
- **Apply** (effects): load the instance, call Decide, persist, enqueue, signal, record telemetry.

---

## 9. Core abstractions

The code below is a **design sketch**: names and shapes are binding for the review, signatures may be refined during
implementation. All types are in namespace `System.Sagas`.

### 9.1 Authoring

```csharp
/// The base class of a saga definition. TData is the saga's business data, persisted as JSON.
public abstract class Saga<TData> where TData : class, new()
{
    /// Declares the saga: start events, steps or states, transitions, timeouts, policies. Runs once, at registration.
    protected internal abstract void Configure(ISagaBuilder<TData> saga);
}

/// Names a saga. The name and version are persisted with every instance: never derive them from the class name.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SagaNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public int Version { get; init; } = 1;
}

/// A reusable step, for steps shared by several sagas or too large to declare inline.
public abstract class SagaStep<TData> where TData : class, new()
{
    public abstract string Name { get; }
    protected internal abstract void Configure(ISagaStepBuilder<TData> step);
}
```

### 9.2 Builder

```csharp
public interface ISagaBuilder<TData> where TData : class, new()
{
    // Starting
    ISagaBuilder<TData> StartWith<TEvent>(Func<TEvent, string> correlateBy, Action<TData, TEvent>? initialize = null)
        where TEvent : class, IIntegrationEvent;

    // Correlation of a later event by business key (ADR-5)
    ISagaBuilder<TData> CorrelateBy<TEvent>(Func<TEvent, string> key) where TEvent : class, IIntegrationEvent;

    // Linear orchestration: steps run in declaration order
    ISagaStepBuilder<TData> Step(string name);
    ISagaBuilder<TData> Step<TStep>() where TStep : SagaStep<TData>, new();
    ISagaBuilder<TData> Parallel(string name, Action<ISagaParallelBuilder<TData>> branches);   // fork/join (section 13.6)

    // Explicit state machine (non-linear processes)
    ISagaStateBuilder<TData> During(string state);

    // Choreography observation
    ISagaBuilder<TData> Observe<TEvent>(Action<ISagaContext<TData>, TEvent>? then = null)
        where TEvent : class, IIntegrationEvent;

    // Lifetime
    ISagaBuilder<TData> Deadline(TimeSpan afterStart);                 // whole-saga timeout
    ISagaBuilder<TData> OnCompleted(Func<TData, IIntegrationEvent> publish);
    ISagaBuilder<TData> OnCompensated(Func<TData, SagaEnd, IIntegrationEvent> publish);
    ISagaBuilder<TData> OnFailed(Func<TData, SagaEnd, IIntegrationEvent> publish);
    ISagaBuilder<TData> WhenUnexpected(UnexpectedEventPolicy policy);  // section 12
}

public interface ISagaStepBuilder<TData> where TData : class, new()
{
    ISagaStepBuilder<TData> Send(Func<TData, IIntegrationEvent> command);
    ISagaStepBuilder<TData> On<TReply>(Action<TData, TReply>? apply = null) where TReply : class, IIntegrationEvent;
    ISagaStepBuilder<TData> FailOn<TReply>(Func<TReply, SagaFailure> failure) where TReply : class, IIntegrationEvent;
    ISagaStepBuilder<TData> Timeout(TimeSpan timeout);
    ISagaStepBuilder<TData> Retry(SagaRetryPolicy policy);
    ISagaStepBuilder<TData> CompensateWith(Func<TData, IIntegrationEvent> command);
    ISagaStepBuilder<TData> CompensationConfirmedBy<TReply>() where TReply : class, IIntegrationEvent;
    ISagaStepBuilder<TData> Pivot();       // section 13
    ISagaStepBuilder<TData> Retriable();   // section 13
    ISagaStepBuilder<TData> Publish(Func<TData, IIntegrationEvent> @event); // hybrid fan-out when the step completes
}

public interface ISagaStateBuilder<TData> where TData : class, new()
{
    ISagaTransitionBuilder<TData, TEvent> On<TEvent>() where TEvent : class, IIntegrationEvent;
}

public interface ISagaTransitionBuilder<TData, TEvent>
    where TData : class, new() where TEvent : class, IIntegrationEvent
{
    ISagaTransitionBuilder<TData, TEvent> When(Func<TData, TEvent, bool> guard);
    ISagaTransitionBuilder<TData, TEvent> Then(Action<ISagaContext<TData>, TEvent> action);
    ISagaStateBuilder<TData> TransitionTo(string state);
    ISagaStateBuilder<TData> Stay();
    ISagaStateBuilder<TData> Complete();
    ISagaStateBuilder<TData> Compensate(Func<TEvent, SagaFailure> reason);
}
```

Every generic method of the builder knows its event type at compile time: registering the saga's inbox consumer for
that event is a closed generic call (`AddXIntegrationEventConsumer<TEvent, SagaEventConsumer<TSaga, TEvent>>()`),
which is what makes the registration Native AOT safe without a generator (section 27).

### 9.3 Context seen by business code

```csharp
/// What an action sees while the engine handles one message. Writes are buffered and applied in the transaction.
public interface ISagaContext<TData> where TData : class, new()
{
    SagaInstanceInfo Instance { get; }      // id, name, version, state, step, attempt, correlation id
    TData Data { get; }
    IIntegrationEvent Message { get; }      // the message being handled
    DateTimeOffset Now { get; }             // from TimeProvider: the only clock an action may read

    void Send(IIntegrationEvent command);                    // partition key = saga id; recorded for causation
    void Publish(IIntegrationEvent @event);                  // choreographed fan-out
    void Schedule(IIntegrationEvent @event, DateTimeOffset notBefore);
    void SetMetadata(string key, string? value);
}
```

It replaces the requested `ISagaContext`, `ISagaExecutionContext`, `ISagaTransitionContext` and
`ISagaCompensationContext`: one context, because an action, a transition and a compensation see the same things.

### 9.4 Runtime contracts

```csharp
/// The compiled, immutable model of a saga: built once from Configure.
public interface ISagaDefinition
{
    string Name { get; }
    int Version { get; }
    Type DataType { get; }
    IReadOnlyList<string> States { get; }
    IReadOnlyList<SagaStepDefinition> Steps { get; }
    IReadOnlyList<SagaTransitionDefinition> Transitions { get; }
    IReadOnlyCollection<string> StartEventNames { get; }
    IReadOnlyCollection<string> HandledEventNames { get; }
    TimeSpan? Deadline { get; }
    string ToMermaid();   // the state machine as a Mermaid diagram (operations, documentation)
}

/// Every saga definition of the process, by name and version, and by the event names they handle.
public interface ISagaRegistry
{
    ISagaDefinition Get(string name, int version);
    IReadOnlyList<ISagaDefinition> GetHandlers(string eventName);
    IReadOnlyCollection<ISagaDefinition> Definitions { get; }
}

/// Applies one integration event to the saga instances it concerns, in the ambient events unit of work.
public interface ISagaEngine
{
    Task HandleAsync<TSaga, TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent;
}

/// Persists saga instances, their correlation keys and their history, through the events unit of work.
public interface ISagaStore
{
    Task<SagaInstance?> FindAsync(string sagaName, string correlationKey, CancellationToken cancellationToken = default);
    Task<SagaInstance?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default);
    Task InsertAsync(SagaWrite write, CancellationToken cancellationToken = default);
    /// Throws SagaConcurrencyException when the stored version is not write.ExpectedVersion.
    Task UpdateAsync(SagaWrite write, CancellationToken cancellationToken = default);

    // Read side (monitoring, operations)
    IAsyncPagedEnumerable<SagaInstance> QueryAsync(SagaQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SagaHistoryRecord>> ReadHistoryAsync(Guid sagaId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<SagaStatus, long>> CountByStatusAsync(string? sagaName, CancellationToken cancellationToken = default);
}

/// Decides what a business failure leads to. The default reads the step's declared policies.
public interface ISagaFailurePolicy
{
    SagaFailureDecision Decide(SagaFailureContext context);   // Retry(after) | Compensate | Fail
}

/// Receives the audit records of committed transitions (section 21).
public interface ISagaAuditSink
{
    ValueTask WriteAsync(IReadOnlyList<SagaHistoryRecord> records, CancellationToken cancellationToken = default);
}

/// Reads the audit trail of a saga instance (section 21). The default reads the history table of ISagaStore.
public interface ISagaAuditStore
{
    Task<IReadOnlyList<SagaHistoryRecord>> ReadAsync(Guid sagaId, CancellationToken cancellationToken = default);
}

/// Operations on instances. Every command is a message to the saga, so it goes through the same single-writer path.
public interface ISagaManager
{
    Task CancelAsync(Guid sagaId, string reason, CancellationToken cancellationToken = default);
    Task RetryAsync(Guid sagaId, CancellationToken cancellationToken = default);   // a Failed saga: resume compensation or the step
    Task<SagaInstance?> GetAsync(Guid sagaId, CancellationToken cancellationToken = default);
}
```

`CancelAsync` and `RetryAsync` enqueue `SagaCancellationRequested` / `SagaRetryRequested` (integration events carrying
the saga id) through the outbox: an operator action is serialized with the messages in flight by the instance's
version, instead of racing them.

### 9.5 Values

```csharp
public enum SagaStatus { Running, Compensating, Completed, Compensated, Failed }

public sealed record SagaActiveStep(string Step, int Attempt, Guid TimeoutToken);
public sealed record SagaFailure(string Reason, bool IsTransient = false);
public sealed record SagaEnd(SagaEndReason Reason, string? Detail);
public enum SagaEndReason { Completed, StepFailed, TimedOut, DeadlineExceeded, Cancelled, CompensationFailed }

public sealed record SagaRetryPolicy(int MaxAttempts, TimeSpan BaseDelay, TimeSpan MaxDelay, bool Jitter = true);
public enum UnexpectedEventPolicy { Ignore, Defer, Fail }

public sealed class SagaConcurrencyException : Exception { /* SagaId, ExpectedVersion, ActualVersion */ }
public sealed class SagaNotFoundException : Exception { /* SagaName, CorrelationKey */ }
```

The complete mapping of the requested contracts (kept, merged, replaced by an existing component, dropped) is in
[Appendix A](#appendix-a--mapping-of-the-requested-contracts).

---

## 10. Default implementations

| Contract | Default | Lifetime | Notes |
|---|---|---|---|
| `ISagaRegistry` | `SagaRegistry` | Singleton | Built from the registered definitions at startup; validates them (section 12) and fails fast |
| `ISagaEngine` | `SagaEngine` | Scoped | Decide (pure) + Apply; uses the scope's events unit of work |
| `ISagaStore` | `SagaStore<TInstance, TCorrelation, THistory>` | Scoped | ADO.NET over Xpandables.Data, `[DataRecord]` entities, SQL Server / PostgreSQL / SQLite |
| `ISagaFailurePolicy` | `SagaFailurePolicy` | Singleton | Step retry policy, then compensation; `Pivot`/`Retriable` rules |
| `ISagaAuditStore` | `SagaAuditStore` | Scoped | Reads `SagaHistory` |
| `ISagaAuditSink` | none (the history table is the audit) | — | Zero or more sinks, run after commit |
| `ISagaManager` | `SagaManager` | Scoped | Enqueues operator messages through the outbox |
| Inbox consumers | `SagaEventConsumer<TSaga, TEvent>` | Transient | One per (saga, event), registered by the builder through `AddXIntegrationEventConsumer`; inbox name `saga:{SagaName}` |
| Health | `SagaHealthCheck` | Singleton | Section 22 |
| Retention | `SagaRetentionPurge` : `IRetentionPurge` | Scoped | Run by the existing `EventRetentionService` |
| Serialization | — | — | `IJsonSerializerContext` (Xpandables.Net): `TData` must be in the registered context |

The requested `DefaultSagaFactory`, `DefaultSagaSerializer`, `DefaultSagaCoordinator`, `DefaultSagaManager`,
`DefaultSagaExecutionEngine`, `DefaultSagaStateMachine` and `DefaultSagaMonitor` map onto the table above; the naming
convention of the repository is the plain name (`Scheduler`, `OutboxStore<T>`), not a `Default` prefix.

---

## 11. Saga state

### 11.1 The instance

```csharp
public sealed record SagaInstance
{
    public required Guid Id { get; init; }                       // version 7 GUID
    public required string Name { get; init; }                   // [SagaName]
    public required int DefinitionVersion { get; init; }
    public required string CorrelationId { get; init; }          // the flow's correlation id (tracing, logs)
    public required SagaStatus Status { get; init; }
    public required string CurrentState { get; init; }
    public required IReadOnlyList<SagaActiveStep> ActiveSteps { get; init; } // steps awaiting a reply: step, attempt, timeout token (several in a parallel group)
    public DateTimeOffset? DeadlineOn { get; init; }
    public required IReadOnlyList<string> CompletedSteps { get; init; }  // the compensation stack
    public required string Data { get; init; }                   // TData as JSON
    public required long Version { get; init; }                  // optimistic concurrency
    public required DateTimeOffset CreatedOn { get; init; }
    public required DateTimeOffset ModifiedOn { get; init; }
    public DateTimeOffset? CompletedOn { get; init; }
    public SagaEnd? End { get; init; }
    public string? Error { get; init; }
    public IReadOnlyDictionary<string, string?> Metadata { get; init; } = ImmutableDictionary<string, string?>.Empty;
}
```

It covers the required minimum (Id, CorrelationId, Name, Status, CurrentStep — `ActiveSteps`, several in a parallel
group —, CreatedAt, ModifiedAt, CompletedAt,
Version, Metadata) and adds what the engine needs (definition version, state, attempt, timeout token, deadline,
compensation stack, end reason).

### 11.2 Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Running: start event
    Running --> Running: step completed / transition
    Running --> Completed: last step completed
    Running --> Compensating: step failed (no retry left), timeout, deadline, cancellation
    Compensating --> Compensated: every completed step compensated
    Compensating --> Failed: a compensation exhausted its retries
    Running --> Failed: failure after the pivot with no retry left
    Failed --> Compensating: operator RetryAsync (before the pivot)
    Failed --> Running: operator RetryAsync (after the pivot)
    Completed --> [*]
    Compensated --> [*]
```

`Completed` and `Compensated` are terminal: a message reaching a terminal instance is recorded in the history as
ignored, and the inbox completes it. `Failed` is not terminal: it waits for an operator.

### 11.3 Durability

The instance survives restarts, deployments and crashes because every change is committed with its causes and effects
(section 17), timers are outbox rows (section 14), and nothing lives only in memory: an engine that crashes mid-message
leaves no trace of the attempt, and the inbox lease expiry makes the message available again.

---

## 12. State machine

### 12.1 Model

A definition compiles to:

- **States**: names. Linear steps generate them (`Payment`, `Payment.Compensating`, …); `During("Bidding")` declares
  them explicitly. A state name is a persisted contract, like an event name.
- **Transitions**: `(from state, event name, guard?) → (actions, to state | stay | complete | compensate)`.
- **Start transitions**: `(event name) → (initialize, first state)`.

Linear example (`Marketplace.Order`):

```mermaid
stateDiagram-v2
    [*] --> Payment: OrderPlaced
    Payment --> Inventory: PaymentSucceeded
    Payment --> Compensating: PaymentDeclined / timeout
    Inventory --> Delivery: InventoryReserved
    Inventory --> Compensating: InventoryUnavailable / timeout
    Delivery --> Completed: DeliveryCreated
    Delivery --> Compensating: DeliveryFailed / timeout
    Compensating --> Compensated: compensations confirmed
    Completed --> [*]
    Compensated --> [*]
```

### 12.2 Rules (checked at startup by the registry)

- Every state is reachable from a start transition; every non-terminal state has a way out (a transition, a step
  timeout or the saga deadline). A violation fails the registration with the saga name and the state.
- At most one transition per `(state, event)` without guard; guarded transitions are evaluated in declaration order;
  the first guard that matches wins.
- Guards and actions are deterministic: they read `TData`, the event and `ISagaContext.Now` only.
- An event handled in some state but arriving in another is **unexpected**: `UnexpectedEventPolicy.Ignore` (record in
  history, complete the inbox receipt — the default for replies to a step already left), `Defer` (throw, so that the
  inbox retries it later — for events that may legitimately arrive before the transition that expects them), or `Fail`
  (the saga goes `Failed`).
- A **late success reply** of a step that was abandoned (timed out, then compensated) is not ignored: the engine sends
  that step's compensation (section 13.4).

The requested `ISagaStateMachine`, `ISagaTransition`, `ISagaTransitionRule` and `ISagaStateResolver` are the compiled
definition (`ISagaDefinition` with `SagaTransitionDefinition` records and guard delegates). There is no resolver:
states are names.

---

## 13. Compensation engine

### 13.1 Step kinds

Following the classification of sagas into compensatable, pivot and retriable transactions:

| Kind | Declared with | On a later failure |
|---|---|---|
| Compensatable (default) | `CompensateWith(...)` | Its compensation runs, in reverse order of completion |
| Pivot | `Pivot()` | The point of no return: once it completed, no step before it is compensated; the saga can only go forward |
| Retriable | `Retriable()` | A step after the pivot: retried until it succeeds (its policy has no limit, or the saga goes `Failed` for an operator) |

A step without compensation before the pivot is allowed (a read, a validation) and is skipped when compensating.

### 13.2 Order and stack

The instance keeps `CompletedSteps` (a stack). Compensating pops it: for each step, send its compensation command,
then wait for `CompensationConfirmedBy<TReply>()` when declared, else continue at once. When the stack is empty the saga
is `Compensated` and `OnCompensated` publishes its event.

### 13.3 The step in flight

When a step times out, its outcome is unknown: the command may have been processed. The engine therefore **also
compensates the step in flight** when it declares a compensation. A compensation must be:

- **idempotent** — it may be delivered more than once (the participant's inbox protects one delivery, not two
  different compensation messages sent after a retry);
- **tolerant of "nothing to undo"** — refunding a payment that was never captured succeeds as a no-op;
- **unable to fail for business reasons** — only for technical ones, which are retried.

### 13.4 Late replies

A success reply for an abandoned step (the saga already compensated it, or left it after a timeout) triggers that
step's compensation again; a failure reply for it is ignored. Both are recorded in the history.

### 13.5 Compensation failure

A compensation that fails (failure reply, or timeout) is retried with its step's retry policy. When the retries are
exhausted the saga is `Failed` with `SagaEndReason.CompensationFailed`: it holds its stack, appears in monitoring and
health, and `ISagaManager.RetryAsync` resumes it.

The requested `ISagaCompensation`, `ISagaCompensationHandler`, `ICompensableStep`, `CompensationContext` and
`CompensationPolicy` are covered by `CompensateWith` (the compensation is a message; its handler is the participant's
ordinary consumer), `ISagaContext<TData>`, and the step's retry policy.

---

### 13.6 Parallel steps (fork/join)

```csharp
saga.Parallel("Fulfilment", parallel =>
{
    parallel.Step<ReserveInventory>();
    parallel.Step<BookCarrier>();
});   // joins when every branch completed
```

- **Fork.** Entering the group sends every branch's command in the same transaction; each branch has its own entry in
  `ActiveSteps` (attempt count, timeout token) and its command its own causation correlation key.
- **Join: all branches.** The saga leaves the group when every branch completed. A "first branch wins" join is not in
  v1: it compensates the other branches by design, and no scenario of section 29 needs it.
- **A branch fails** (no retry left): the saga enters `Compensating`, sends no new command, and waits for the reply or
  the timeout of every branch still in flight. Then it compensates every completed branch, including those completed
  after the failure, and the steps before the group, in reverse order of completion.
- **Concurrent replies** of two branches: the instance version lets one commit; the other rolls back to its savepoint
  and is retried by the inbox (correct, at the cost of a retry delay).
- A parallel group contains neither a pivot nor a nested group (checked by the registry).

## 14. Timeout management

| Timeout | Declared with | Mechanism |
|---|---|---|
| Step | `Step(...).Timeout(15 min)` | Arming a step enqueues `SagaTimeoutElapsed(sagaId, step, token)` with `NotBefore = now + timeout`; the instance stores the token |
| Saga deadline | `Deadline(72 h)` | One scheduled `SagaDeadlineElapsed(sagaId)` at start; `DeadlineOn` stored for monitoring |
| Expiration of a hold | a step whose success *is* the expiry (a reservation held 30 min) | `context.Schedule(new ReservationExpired(...), notBefore)` in a state machine transition |

On delivery, a timeout is **ignored** unless the instance is still in that step with that token (ADR-6). A timeout that
applies triggers the step's retry (re-send with a new token) or the failure policy.

**Precision.** A scheduled event is claimed once the database clock reaches `NotBefore`; the relay wakes at the next due
time (`IOutboxStore.GetNextDueOnAsync`). Precision is that of the relay (a run's duration), not of a timer: suitable
for business timeouts (minutes, hours), not for sub-second ones.

**Heartbeat.** A participant whose work is long (a delivery in progress for days) may send progress events; declaring
`Step(...).ExtendedBy<TProgress>()` re-arms the step timeout with a new token on each one. This is the requested
`ISagaHeartbeat`, without a contract of its own.

The requested `ISagaTimeoutPolicy`, `ISagaTimeoutManager`, `ISagaExpirationStrategy` and `ISagaTimeoutHandler` are the
declarations above and the engine's handling of `SagaTimeoutElapsed` / `SagaDeadlineElapsed`.

---

## 15. Retry and failure policies

### 15.1 Transport level (existing, unchanged)

| Failure | Handled by |
|---|---|
| The saga engine throws (database down, deadlock, concurrency conflict, bug) | Inbox: transaction rolled back, failure recorded, retry after `EventRetryBaseDelay` doubled up to `EventRetryMaxDelay` with jitter; `SUSPENDED` after `InboxOptions.MaxAttempts` |
| The relay cannot deliver (bus down) | Relay: retry with backoff, circuit breaker, parking after `MaxSchedulerRetries` |
| Poison message | Suspension (inbox) or parking (outbox): the dead letters, listed, requeued and purged with the existing APIs |

### 15.2 Business level (Sagas)

```csharp
saga.Step("Payment")
    .Send(d => new ProcessPaymentRequested(d.OrderId, d.Amount))
    .On<PaymentSucceeded>((d, e) => d.PaymentId = e.PaymentId)
    .FailOn<PaymentDeclined>(e => new SagaFailure(e.Reason, IsTransient: e.Code == "issuer_unavailable"))
    .Timeout(TimeSpan.FromMinutes(15))
    .Retry(new SagaRetryPolicy(MaxAttempts: 3, BaseDelay: TimeSpan.FromMinutes(1), MaxDelay: TimeSpan.FromMinutes(10)));
```

- A transient failure or a timeout increments the step's attempt count (`SagaActiveStep.Attempt`) and **schedules** the resend (`NotBefore = now + delay`),
  the delay computed by the existing `SchedulerBackoff.GetRetryDelay(attempt, baseDelay, maxDelay)` and
  `SchedulerBackoff.Jitter`. No in-memory wait: the retry survives a restart.
- A non-transient failure, or attempts exhausted: `ISagaFailurePolicy` decides — compensate (before the pivot), fail
  (after it, or when the step is `Retriable` with a bounded policy).
- **Circuit breaker.** There is no saga-level breaker: a saga instance is a single process, not a stream of calls. The
  relay's breaker protects the transport; participants protect their own dependencies (for HTTP,
  `Microsoft.Extensions.Http.Resilience`).

The requested `IRetryPolicy` and `ISagaRetryPolicy` are `SagaRetryPolicy` (a value) and the existing backoff; the
requested `ISagaFailurePolicy` is kept.

---

## 16. Event bus integration

Sagas does not define a bus. It uses the Xpandables.Events seams exactly as any consumer does.

### Publication

Everything a saga sends, publishes or schedules is **enqueued in the outbox** in the transaction of the transition
(`IOutboxStore.EnqueueAsync` through the events unit of work), enriched by `IIntegrationEventEnricher` (correlation,
causation). `IOutboxStore.EnqueueAsync` does not wake the relay by itself (only `AggregateStore` does); the engine
therefore registers `IEventSchedulerTrigger.Signal` with `IDataTransaction.OnCommitted` on the unit of work's current
transaction, as `AggregateStore` does: it runs after the outermost commit, never after a rollback, and is dropped with a
savepoint rollback (verified in phase 0). Without the signal, delivery waits for the next poll.
The relay delivers each row to the registered `IEventBus`, else in process to `IIntegrationEventReceiver`. A saga's
commands carry the saga id as `PartitionKey`, so one saga's commands are delivered in order.

### Subscription

A saga subscribes by declaring the events it handles. Each `(saga, event)` pair registers one inbox consumer,
`SagaEventConsumer<TSaga, TEvent>`, through `AddXIntegrationEventConsumer`. The consumer's only code is a call to
`ISagaEngine.HandleAsync`. Delegate subscriptions (`IEventSubscriber.Subscribe`) are not used: they run for in-process
publishes only and have no inbox.

### Transport

| Deployment | Path |
|---|---|
| Single process, no broker | Outbox → relay → `IIntegrationEventReceiver` → inbox → saga engine |
| Several services, a broker | Outbox → relay → `IEventBus` adapter → broker → inbound adapter → `IIntegrationEventReceiver` → inbox → saga engine |

The saga, its participants and the relay do not change between the two. Requirements on a transport: ADR-9.

### Replay

- **Redelivery** of an event already processed by a saga: inbox `DUPLICATE`, nothing runs.
- **Deliberate replay** after an incident (requeuing parked outbox events or suspended inbox receipts with the existing
  APIs): safe, the inbox and the state machine reject what was already applied.
- **Re-running a saga's history** is not a feature: state is persisted, not rebuilt (ADR-3). The history table explains
  how the state was reached.
- **Inbox retention.** Once an inbox receipt is purged, a redelivery runs the consumer again. Keep
  `EventRetentionOptions.InboxProcessed` above the longest redelivery window of the transport; for a saga the state
  machine is a second barrier (a reply for a step already left is unexpected and ignored).

---

## 17. Transactional consistency and transaction boundaries

### 17.1 The rule

```
BEGIN
  inbox receipt of the incoming message            (IInboxStore.ReceiveAsync)
  saga instance update  (WHERE Version = @expected)
  saga history rows, correlation keys
  outbox rows: commands, published events, timeouts
  inbox completion
COMMIT
  → then, and only then, the relay publishes the outbox rows
```

Nothing is published before the commit; nothing committed is lost (the relay retries until delivery or parking).

| Hazard | Prevented by |
|---|---|
| Lost event (state committed, message never sent) | The message is an outbox row of the same commit; the relay retries |
| Ghost event (message sent, state rolled back) | Publication only reads committed outbox rows |
| Partial commit | One local transaction |
| Double processing | Inbox receipt in the same transaction; optimistic version on the instance |
| Concurrent messages for one saga | `UPDATE … WHERE Version = @expected`; the loser rolls back and is retried by the inbox |
| Commit outcome unknown (connection lost during COMMIT) | `DataCommitOutcomeUnknownException`: the inbox receipt is either committed (redelivery is a `DUPLICATE`) or not (the message is processed again from the previous state) — both are correct |

**Constraint.** The saga tables, the outbox and the inbox must be in **the database of the events unit of work**. A saga
whose tables are elsewhere loses the single transaction; this is rejected at startup when detectable, and documented.

### 17.2 Consistency, reliability, recovery, eventual consistency

- **Consistency** inside a service: the local transaction. Across services: eventual, by messages and compensations.
- **Reliability**: durable outbox, inbox and instance; leases and fencing (claim ids) against zombie workers.
- **Recovery**: no recovery procedure at startup. Expired leases and due retries make every interrupted piece of work
  available again (section 20).
- **Eventual consistency, visible**: between two steps, the system is inconsistent by design (paid, not yet reserved).
  APIs read the saga's state (`ISagaManager.GetAsync`) or expose the participants' intermediate statuses (`Pending`)
  rather than pretending to be atomic. Isolation anomalies (another saga reading the reserved stock) are handled by
  semantic locks in participants (a `Reserved` status), not by Sagas.

### 17.3 Integration with units of work

| Integration | How |
|---|---|
| **Xpandables.Data unit of work** (native) | The saga store, outbox and inbox use the keyed scoped `IDataUnitOfWork` `EventStoreServiceKeys.UnitOfWork` (`AddXEventUnitOfWork`). A saga action needing local writes uses the same unit of work (its repositories, an `IAggregateStore.AppendAsync`, which joins the transaction). |
| **Entity Framework Core** | A `DbContext` built on the unit of work's connection (`UseSqlite(unitOfWork.ConnectionScope.Connection)`, `UseNpgsql(...)`, `UseSqlServer(...)`) joins its transaction with `EntityUnitOfWork.UseTransactionAsync(transaction.DbTransaction)` (Xpandables.EntityFramework); its saves commit or roll back with the saga's writes, and a savepoint rollback undoes them. No adapter is needed (verified on SQLite in phase 0, section 32.1; SQL Server and PostgreSQL in phase 1). A context with a connection of its own does **not** join: it commits separately. |
| **`TransactionScope`** | Xpandables.Data enlists in an ambient transaction; supported for **one** database only. Limits inherited from the inbox: no savepoints (a failing consumer cannot be rolled back to a savepoint; on PostgreSQL a lost insert race leaves the scope to be disposed without completing). Escalation to a distributed transaction is excluded (N4). Not recommended; the events unit of work is the default. |
| **Custom provider** | Implement `ISagaStore` over the events unit of work (another schema, another mapping), or register another `IDataUnitOfWork` as the events unit of work. The store's contract: every write joins the ambient transaction of the unit of work; `UpdateAsync` checks the version. |

Saga actions must not call external systems (HTTP, e-mail, payment providers): they cannot be rolled back with the
transaction, and the message may be processed again. External calls belong to participants, behind their own inbox,
with an idempotency key (Xpandables.Rests and AspNetCore.Net idempotency support).

---

## 18. Outbox, inbox and idempotence

All three are **existing** components (section 4). What Sagas adds is the way it uses them:

| Concern | Sagas usage |
|---|---|
| Outbox | Every outgoing message of a transition, enqueued in its transaction; partition key = saga id for commands; scheduled rows for timeouts and step retries |
| Inbox | One consumer name per saga (`saga:{SagaName}`): a redelivered event is a `DUPLICATE` for that saga, while other consumers of the same event keep their own receipts |
| Idempotence | Three barriers: the inbox receipt (same message), the instance version (concurrent messages), the state machine (late or out-of-place messages) |
| Dead letters | Suspended inbox receipts of `saga:*` consumers and parked outbox rows are the saga's dead letters; the existing list/requeue/purge APIs apply |
| Metrics, health | The existing outbox and inbox metrics and `SchedulerHealthCheck`; Sagas adds its own (section 22) |
| Retention | `SagaRetentionPurge` registered as an `IRetentionPurge`, run by the existing `EventRetentionService` |

The requested `IOutbox`, `IOutboxStore`, `IOutboxDispatcher`, `IOutboxMessage`, `IOutboxProcessor`,
`IOutboxSerializer`, `IOutboxRetryPolicy`, `IOutboxCleanupPolicy`, `IOutboxMetrics`, `IOutboxHealthCheck`, `IInbox`,
`IInboxStore`, `IInboxMessage`, `IInboxProcessor`, `IInboxDeduplicationStore`, `ISagaProcessedMessageStore`,
`ISagaDeduplicationStore` and `ISagaIdempotencyProvider` map onto these (Appendix A).

---

## 19. Delivery guarantees

| Guarantee | Meaning | In Xpandables |
|---|---|---|
| At most once | Delivered zero or one time; a crash loses it | Not offered for saga messages (it would lose state transitions) |
| At least once | Delivered one or more times; never lost | The outbox and relay (and the transport, ADR-9) |
| Exactly once (business level) | Its **effects** are applied once, although delivered several times | Outbox + inbox + idempotence, below |

**How the three give effectively-once processing:**

1. **Outbox**: the message exists if and only if the transaction that caused it committed → no loss, no ghost.
2. **At-least-once delivery**: the relay retries until acknowledged → the message arrives, maybe several times.
3. **Inbox in the same transaction as the effects**: the first delivery commits the receipt and the effects together;
   a later delivery finds the receipt (`DUPLICATE`) and does nothing. A delivery that crashes commits neither.
4. **Instance version and state machine**: concurrent or late deliveries of different messages cannot apply twice.

**Limits** (stated, not hidden):

- Effects outside the transaction (an HTTP call, an e-mail) are at least once: they need the remote side's idempotency
  key.
- After the inbox retention window, a redelivery is processed again (the state machine still rejects most of them).
- A consumer writing to another database than the inbox commits separately: at least once for that write.

---

## 20. Reliability model

| Case | Detection | Recovery | Compensation | Retry |
|---|---|---|---|---|
| **Service crash** during a message | Inbox lease expiry (`InboxOptions.Lease`); relay claim lease expiry | Transaction never committed: nothing applied; the message is received again after the lease | None (nothing happened) | Inbox retry; the attempt counts toward suspension |
| **Application restart / deployment** | Hosted scheduler drain (`DrainTimeout`) | In-flight deliveries end or are released (attempt not counted); timers are outbox rows, still due | None | The relay resumes at start |
| **Broker failure** | `IEventBus.PublishAsync` fails | Outbox rows stay pending; circuit breaker opens, half-open probe | None | Relay backoff; parking after `MaxSchedulerRetries`, requeue when the broker is back |
| **Database failure** | Command failure; `DataCommitOutcomeUnknownException` at commit | Rollback; on unknown outcome, the redelivery finds the receipt (committed) or processes again (rolled back) | None | `DataRetryOptions` for transient errors; inbox and relay retries |
| **Network partition** (a worker isolated from the database) | Its lease expires | Another worker claims the rows; the isolated worker's late writes are rejected by the claim id (fencing) and the instance version | None | Normal |
| **Delayed messages** | Step timeout elapses first | The step is retried or abandoned; the late reply is handled by section 13.4 | The abandoned step, if a late success arrives | Per step policy |
| **Duplicate events** | Inbox receipt exists | `DUPLICATE`, nothing applied | None | None |
| **Out-of-order events** | Event not expected in the current state | `UnexpectedEventPolicy`: `Ignore`, `Defer` (inbox retries it later, when the expected state may be reached), or `Fail` | Per policy | `Defer` uses inbox retries; ordering per saga is also helped by the partition key on commands |

---

## 21. Auditing

Every transition writes **history records** in its transaction (`SagaHistory` table): the audit trail is consistent
with the state by construction.

| Record | Written when |
|---|---|
| `SagaCreated` | An instance is inserted (start event, correlation key) |
| `SagaStarted` | The first state is entered (its first command sent) |
| `SagaStepStarted` | A step's command is sent (attempt number) |
| `SagaStepCompleted` | A step's success reply is applied |
| `SagaStepFailed` | A failure reply or timeout (reason, transient, attempt) |
| `SagaCompensationStarted` | The saga enters `Compensating` (reason) |
| `SagaStepCompensated` | A compensation is sent / confirmed |
| `SagaCompensated` | The stack is empty |
| `SagaCompleted` | The last step completed |
| `SagaCancelled` | A cancellation request was applied |
| `SagaTimedOut` | A step timeout or the deadline applied |
| `SagaFailed` | The saga needs an operator |
| `SagaMessageIgnored` | A message was unexpected, late or for a terminal instance |

Each record: saga id, name, sequence, kind, state before/after, step, event id and name of the cause, correlation id,
causation id, timestamp (database clock), detail (JSON). `ISagaAuditStore` reads them.

`ISagaAuditSink`s (zero or more) receive the records **after the commit** (`IDataTransaction.OnCommitted`), for
forwarding to a SIEM or a data lake; a failing sink is logged and does not affect the saga. A sink that must not lose
records reads the history table instead (it is the source of truth).

---

## 22. Observability

OpenTelemetry through the BCL APIs only: `ActivitySource` and `Meter` named `Xpandables.Sagas`. Nothing is recorded
unless something listens.

### Tracing

| Span | Kind | Parent |
|---|---|---|
| `saga {SagaName} {EventName}` | Internal | The existing `consume {EventName} {Consumer}` span of the inbox consumer |

Attributes: `xpandables.saga.name`, `xpandables.saga.id`, `xpandables.saga.state.from`, `xpandables.saga.state.to`,
`xpandables.saga.step`, `xpandables.saga.outcome` (`transitioned`, `ignored`, `completed`, `compensating`, …). The
messages a transition enqueues store the current trace context in the outbox (existing), so a whole saga is one
distributed trace across services and brokers.

### Metrics

| Instrument | Type | Tags |
|---|---|---|
| `xpandables.sagas.started`, `.completed`, `.compensated`, `.failed`, `.timed_out` | counter (`{saga}`) | `xpandables.saga.name` |
| `xpandables.sagas.steps.completed`, `.failed`, `.retried`, `.compensated` | counter (`{step}`) | `xpandables.saga.name`, `xpandables.saga.step` |
| `xpandables.sagas.messages.ignored`, `xpandables.sagas.concurrency_conflicts` | counter | `xpandables.saga.name` |
| `xpandables.sagas.duration` | histogram (`s`), start to terminal status | `xpandables.saga.name`, `xpandables.saga.end` |
| `xpandables.sagas.step.duration` | histogram (`s`), command sent to reply applied | `xpandables.saga.name`, `xpandables.saga.step` |
| `xpandables.sagas.instances` | observable gauge, counted at most every 30 s while observed | `xpandables.saga.name`, `xpandables.saga.status` |

The tag naming follows `xpandables.events.*`.

### Health checks

`AddXSagaHealthCheck(name, failureStatus, tags)` registers `SagaHealthCheck`:

- `Degraded` while `Failed` instances exist (`failedSagas`), or instances are `Running` more than
  `SagaHealthOptions.OverdueGrace` past their `DeadlineOn` (`overdueSagas`: their deadline message did not apply —
  parked or suspended);
- `Healthy` otherwise. Transport health remains `SchedulerHealthCheck`'s.

### Logging

Source-generated `LoggerMessage` methods, in a scope carrying `SagaId`, `SagaName`, `CorrelationId`, `EventId`,
`EventName`. Warnings: compensation started, saga failed, message ignored (debug for `DUPLICATE`), concurrency
conflict (debug: it is retried).

### Dashboards

A dashboard depends on the metrics backend (its query language and the metric names its OTLP translation produces).
The repository ships a **tested reference** for Prometheus and Grafana, and a zero-configuration development option:

| Deliverable | Content |
|---|---|
| `Samples/observability/` | `docker-compose` with Prometheus 3 (native OTLP receiver, `--web.enable-otlp-receiver`), Grafana (provisioned data sources and dashboards) and the standalone Aspire dashboard (`mcr.microsoft.com/dotnet/aspire-dashboard`) for development |
| Export from applications | OTLP with `OpenTelemetry.Exporter.OpenTelemetryProtocol` (the Prometheus exporter for .NET is still prerelease, and its documentation recommends OTLP in production) |
| Grafana dashboards | *Xpandables Sagas*: started/completed/compensated/failed per minute by saga, p50/p95 duration, step failures and retries by step, instances by status, failed and overdue instances (SQL panel on `SagaInstance`). *Xpandables Events*: outbox delivered/failed/parked, lag p95, pending and parked rows, inbox completed/duplicates/suspended |
| Prometheus alert rules | Failed sagas, overdue sagas, parked outbox events, suspended inbox receipts, outbox lag above a threshold |
| Consistency test | A unit test reads the dashboards and the rules and checks that every metric they query is one the libraries emit, after the backend's name translation (`.` → `_`, type and unit suffixes) |

Other backends (Azure Monitor, Datadog) need their own artifacts (a KQL workbook, …): produced when a platform uses
them.

### Operations

| Capability | Where |
|---|---|
| Event operations endpoints: parked outbox events and suspended inbox receipts (list, requeue one or all, purge) | `Xpandables.AspNetCore.Net`, `MapXEventOperations(policy)` (it already references Xpandables.Events) |
| Saga operations endpoints: query (status, name, deadline), detail, history, cancel, retry, definition diagram | `Xpandables.AspNetCore.Sagas` (new, like `Xpandables.AspNetCore.AsyncPaged`), `MapXSagaOperations(policy)` |
| Authorization | Both mappers **require** an authorization policy name: no anonymous operations endpoint can be mapped |
| Operator audit | Cancel and retry record the operator (the `ClaimsPrincipal` name) in the saga history |
| Idempotency | The operations are idempotent by nature (a requeue or purge done twice changes nothing more; the saga ignores a cancellation when it no longer runs and a retry when it has not failed), so no `Idempotency-Key` is needed |
| Definition diagram | `ISagaDefinition.ToMermaid()`: the state machine as a Mermaid diagram, from the registered definition |
| Orphan versions | Running instances whose definition version is no longer registered: `SagaHealthCheck` reports `Degraded` (`orphanSagas`) and the engine logs an error when one receives a message |
| Runbooks | README section: failed saga, compensation failed, parked/suspended messages, draining an old saga version, inbox retention vs redelivery window |

An administration UI (a product of its own) is out of scope.

---

## 23. Developer experience

### 23.1 A saga

```csharp
public sealed class OrderSagaData
{
    public Guid OrderId { get; set; }
    public Guid BuyerId { get; set; }
    public decimal Amount { get; set; }
    public Guid? PaymentId { get; set; }
    public Guid? ReservationId { get; set; }
    public Guid? DeliveryId { get; set; }
}

[SagaName("Marketplace.Order", Version = 1)]
public sealed class OrderSaga : Saga<OrderSagaData>
{
    protected override void Configure(ISagaBuilder<OrderSagaData> saga)
    {
        saga.StartWith<OrderPlaced>(
                correlateBy: e => e.OrderId.ToString("N"),
                initialize: (d, e) => (d.OrderId, d.BuyerId, d.Amount) = (e.OrderId, e.BuyerId, e.Total))
            .Deadline(TimeSpan.FromHours(72));

        saga.Step<ProcessPayment>();
        saga.Step<ReserveInventory>();

        saga.Step("Delivery")
            .Send(d => new CreateDeliveryRequested(d.OrderId, d.ReservationId!.Value))
            .On<DeliveryCreated>((d, e) => d.DeliveryId = e.DeliveryId)
            .FailOn<DeliveryRejected>(e => new SagaFailure(e.Reason))
            .Timeout(TimeSpan.FromHours(48))
            .Pivot();

        saga.OnCompleted(d => new OrderConfirmed(d.OrderId));
        saga.OnCompensated((d, end) => new OrderCancelled(d.OrderId, end.Reason.ToString()));
    }
}

public sealed class ProcessPayment : SagaStep<OrderSagaData>
{
    public override string Name => "Payment";

    protected override void Configure(ISagaStepBuilder<OrderSagaData> step) => step
        .Send(d => new ProcessPaymentRequested(d.OrderId, d.BuyerId, d.Amount))
        .On<PaymentSucceeded>((d, e) => d.PaymentId = e.PaymentId)
        .FailOn<PaymentDeclined>(e => new SagaFailure(e.Reason, IsTransient: e.Retryable))
        .Timeout(TimeSpan.FromMinutes(15))
        .Retry(new SagaRetryPolicy(3, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10)))
        .CompensateWith(d => new RefundPaymentRequested(d.OrderId, d.PaymentId!.Value))
        .CompensationConfirmedBy<PaymentRefunded>();
}
```

The developer writes data, messages and declarations. Correlation, persistence, concurrency, transactions, inbox,
outbox, timers, retries, compensation order, audit and telemetry are the engine's.

### 23.2 Registration

```csharp
builder.Services
    .AddXData(data => data.UsePostgreSql(connectionString))
    .AddXEventContextAccessor()
    .AddXIntegrationEventEnricher()
    .AddXEventConverterProvider()
    .AddXEventConverters()
    .AddXOutboxStore()
    .AddXInboxStore()
    .AddXScheduler()
    .AddXHostedScheduler()
    .AddXSagas()                       // engine, registry, store, manager, failure policy
    .AddXSaga<OrderSaga>()             // one saga: definition + its inbox consumers
    .AddXSagaHealthCheck("sagas");

// or, generated for the assembly MyApp (Xpandables.Generators), like AddX{Assembly}EventConsumers():
builder.Services.AddXMyAppSagas();
```

### 23.3 Participant side (unchanged Xpandables.Events code)

```csharp
public sealed class ProcessPaymentHandler(IPaymentGateway gateway, IOutboxStore outbox)
    : IEventConsumer<ProcessPaymentRequested>
{
    public async Task ConsumeAsync(ProcessPaymentRequested command, CancellationToken ct)
    {
        PaymentResult result = await gateway.CaptureAsync(command.OrderId, command.Amount,
            idempotencyKey: command.EventId.ToString("N"), ct);

        // Enqueued while consuming: the reply carries the command's id as causation id (ADR-5).
        await outbox.EnqueueAsync([result.Succeeded
            ? new PaymentSucceeded(command.OrderId, result.PaymentId)
            : new PaymentDeclined(command.OrderId, result.Reason, result.Retryable)], ct);
    }
}
```

---

## 24. Persistence

### 24.1 Tables (schema `Saga`)

| Table | Key | Columns | Indexes |
|---|---|---|---|
| `SagaInstance` | `Id` | Name, DefinitionVersion, CorrelationId, Status, CurrentState, ActiveSteps (JSON: step, attempt, timeout token per step), DeadlineOn, CompletedSteps (JSON), Data (JSON), Version, CreatedOn, ModifiedOn, CompletedOn, EndReason, Error, Metadata (JSON), `Sequence` identity | `(Status, Name)`, `(Status, DeadlineOn)`, `(CompletedOn)` for retention |
| `SagaCorrelation` | `(SagaName, CorrelationKey)` unique | SagaId, CreatedOn | `(SagaId)` |
| `SagaHistory` | `(SagaId, Sequence)` | Kind, FromState, ToState, Step, EventId, EventName, CorrelationId, CausationId, Detail (JSON), CreatedOn | `(CreatedOn)` for retention |

Conventions of the event tables: version 7 GUIDs, `Sequence` identity (clustered on SQL Server, rowid on SQLite), times
from the database clock, statuses stored by name.

### 24.2 Implementation

- Entities `[DataRecord]` (generated mapping, Native AOT), `SagaStore<TInstance, TCorrelation, THistory>` with
  converters, as `OutboxStore<TOutbox>` / `InboxStore<TInbox>`; custom entities for custom table names.
- Dialects: SQL Server, PostgreSQL, SQLite, the three of Xpandables.Events (`SqlDialect`). MySQL and Oracle exist in
  Xpandables.Data but not in Xpandables.Events; they would come with Events support for them.
- Scripts: `ISagaTableScriptProvider` with `SqlServerSagaTableScripts`, `PostgreSqlSagaTableScripts`,
  `SqliteSagaTableScripts`, exportable like `EventTableScriptExporter`; they create only missing objects.
- Optimistic concurrency: `UPDATE … SET Version = Version + 1 … WHERE Id = @id AND Version = @expected`; zero rows
  → `SagaConcurrencyException`.
- Idempotent start: inserting the correlation key `(SagaName, key)` first; a unique violation means the saga exists
  (the start event is then applied to the existing instance as an unexpected event, normally ignored).

### 24.3 Retention

`SagaRetentionOptions.Completed` and `.Compensated` (default: keep 30 days), `.History` (follows its instance by
default). Purged by `SagaRetentionPurge` within the existing `EventRetentionService` schedule and lease. `Failed`
instances are never purged automatically.

### 24.4 Entity Framework

No EF Core saga store in v1: Xpandables.Events has none either, and the ADO.NET store is what gives the single
transaction with the outbox and inbox. EF Core participates as described in section 17.3.

---

## 25. Versioning and evolution

| Change | Rule |
|---|---|
| Rename the saga class | Free: the persisted name is `[SagaName]` |
| Add a step at the end, add an optional field to `TData` | Compatible: same version |
| Remove or rename a state, reorder steps, change a field's meaning | New version: `[SagaName("Marketplace.Order", Version = 2)]` on a new class. New instances start on version 2; running ones finish on version 1, whose class stays registered until `CountByStatusAsync` shows none running |
| Change a message contract | Event versioning and upcasting of Xpandables.Events (`[EventName(Version = n)]`, `IEventUpcaster`) |

The registry refuses two definitions with the same name and version, and a start event claimed by two versions of the
same saga (only the newest starts instances).

---

## 26. Testing

- **Unit (no database)**: `SagaTestHarness<TSaga, TData>` drives the pure Decide function:

  ```csharp
  var harness = SagaTestHarness.For<OrderSaga, OrderSagaData>();
  harness.Given(new OrderPlaced(orderId, buyerId, 100m))
         .Then(sent: [typeof(ProcessPaymentRequested)], state: "Payment");
  harness.When(new PaymentDeclined(orderId, "insufficient_funds", Retryable: false))
         .Then(status: SagaStatus.Compensated, published: [typeof(OrderCancelled)]);
  harness.AdvanceTime(TimeSpan.FromMinutes(16));   // fires due timeouts
  ```

  It ships in `Xpandables.Sagas` (no extra dependency; no Xpandables library has a `.Testing` package).
- **Integration**: the real store on SQLite (in memory) and on SQL Server / PostgreSQL with Testcontainers, as
  `System.Events.IntegrationTests` does; crash and concurrency tests (two messages for one instance, a lease expiring
  mid-message, commit outcome unknown).
- **Native AOT**: the AotProbe exercises a saga end to end (in process relay, SQLite).

---

## 27. Native AOT

- No reflection-based discovery: sagas are registered by `AddXSaga<TSaga>()` (closed) or the generated
  `AddX{Assembly}Sagas()`.
- The builder's generic methods (`On<TEvent>`, `StartWith<TEvent>`, …) register closed consumers
  (`SagaEventConsumer<TSaga, TEvent>`) at compile-time-known types; nothing is closed with `MakeGenericType`.
- `TData` and every message are serialized through the registered `JsonSerializerContext` (`JsonTypeInfo<T>`); a
  missing type fails at startup (the registry asks for each `JsonTypeInfo`), not at the first message.
- Entities are `[DataRecord]`s; message names come from the generated `EventTypeRegistry`.
- `IsAotCompatible` and the trimming analyzers on, as for every shipped project.

---

## 28. Packages

The requested split, and the decision under the repository's conventions (ADR-8):

| Requested package | Decision |
|---|---|
| `Xpandables.Sagas` | **Created**: contracts, engine, ADO.NET store, scripts, telemetry, health, retention |
| `Xpandables.Sagas.Abstractions` | Not created: no Xpandables library splits its abstractions; the dependency footprint (Xpandables.Events) is the same |
| `Xpandables.Sagas.Persistence` | In `Xpandables.Sagas`, as the stores are in Xpandables.Events |
| `Xpandables.Sagas.Outbox`, `Xpandables.Sagas.Inbox` | Not created: Xpandables.Events (ADR-1) |
| `Xpandables.Sagas.StateMachine` | In `Xpandables.Sagas`: the machine is the saga definition |
| `Xpandables.Sagas.Diagnostics` | In `Xpandables.Sagas`, as telemetry is in every library |
| `Xpandables.Sagas.EntityFramework` | Not created: phase 0 showed EF Core joins the saga's transaction with the existing API (sections 17.3, 32.1) |
| `Xpandables.Sagas.PostgreSql` | Not created: dialects are built in (SQL Server, PostgreSQL, SQLite) |
| `Xpandables.Sagas.RabbitMQ` | Not created: transport, separate RFC (ADR-9) |
| (not requested) `Xpandables.AspNetCore.Sagas` | **Created**: saga operations endpoints (section 22, Operations), so that neither ASP.NET Core is imposed on saga workers nor Sagas on Xpandables.AspNetCore.Net users |

Project layout: `System.Sagas/` (package `Xpandables.Sagas`, namespace `System.Sagas`), `System.Sagas.Tests/`,
`System.Sagas.IntegrationTests/`, `System.Sagas.Benchmarks/` (handling throughput, contention). The generated
registration goes in `System.Generators`.

```
Xpandables.Sagas
 ├── Xpandables.Events
 │    ├── Xpandables.Data
 │    ├── Xpandables.Net
 │    └── Xpandables.Generators (analyzer)
 └── Microsoft.Extensions.Diagnostics.HealthChecks, Microsoft.Extensions.Hosting (as Xpandables.Events)
```

---

## 29. Complete examples

Conventions: `→` command sent, `←` reply consumed, `⇒` event published (choreographed). Every row of a "Transitions"
table is one transaction (section 17).

### 29.1 Marketplace order

The saga of section 23.

| | |
|---|---|
| Model | Hybrid: orchestrated payment, stock, delivery; notifications, analytics, search consume `OrderConfirmed`/`OrderCancelled` |
| Start | `OrderPlaced` (key: order id) |
| Data | order, buyer, amount, payment id, reservation id, delivery id |
| Deadline | 72 h |

| State | Event | Actions | Next |
|---|---|---|---|
| — | `OrderPlaced` | → `ProcessPaymentRequested`; timeout 15 min | `Payment` |
| `Payment` | `PaymentSucceeded` | store payment id; → `ReserveInventoryRequested`; timeout 10 min | `Inventory` |
| `Payment` | `PaymentDeclined` (transient) / timeout | resend after backoff (3 attempts) | `Payment` |
| `Payment` | `PaymentDeclined` (final) | nothing to compensate | `Compensated`, ⇒ `OrderCancelled` |
| `Inventory` | `InventoryReserved` | → `CreateDeliveryRequested`; timeout 48 h | `Delivery` |
| `Inventory` | `InventoryUnavailable` | → `RefundPaymentRequested` | `Compensating` |
| `Delivery` | `DeliveryCreated` | (pivot) | `Completed`, ⇒ `OrderConfirmed` |
| `Delivery` | `DeliveryRejected` / timeout | → `ReleaseInventoryRequested`, → `RefundPaymentRequested` | `Compensating` |
| `Compensating` | `PaymentRefunded` | stack empty | `Compensated`, ⇒ `OrderCancelled` |

Compensations: payment → refund (confirmed by `PaymentRefunded`); inventory → release; delivery is the pivot.
Persistence: one `SagaInstance`, correlation keys `order:{id}` and the causation id of each command, ~10 history rows.

### 29.2 Subscription purchase

| | |
|---|---|
| Model | Orchestration, then a long-lived recurring state machine |
| Start | `SubscriptionRequested` (key: subscription id) |
| Data | plan, customer, payment method, period end, failed renewals |

| State | Event | Actions | Next |
|---|---|---|---|
| — | `SubscriptionRequested` | → `ChargeFirstPeriodRequested` | `Charging` |
| `Charging` | `ChargeSucceeded` | → `ProvisionAccessRequested` | `Provisioning` |
| `Charging` | `ChargeFailed` | — | `Compensated`, ⇒ `SubscriptionRejected` |
| `Provisioning` | `AccessProvisioned` | schedule `RenewalDue` at period end | `Active` |
| `Provisioning` | `ProvisioningFailed` | → `RefundChargeRequested` | `Compensating` |
| `Active` | `RenewalDue` | → `ChargeRenewalRequested` | `Renewing` |
| `Renewing` | `ChargeSucceeded` | period end += 1 period; schedule next `RenewalDue` | `Active` |
| `Renewing` | `ChargeFailed` | failed renewals += 1; schedule retry (dunning: 1, 3, 7 days) | `Renewing` |
| `Renewing` | 4th `ChargeFailed` | → `RevokeAccessRequested` | `Completed` (ended: unpaid) |
| `Active` | `SubscriptionCancelled` | access until period end; schedule `AccessEnds` | `Ending` |
| `Ending` | `AccessEnds` | → `RevokeAccessRequested` | `Completed` |

Note: a subscription lives for years; its history is long. `SagaRetentionOptions.History` may prune the history of a
running instance older than a horizon: `SagaRetentionOptions.RunningHistoryHorizon` (off by default) keeps the creation
record and the most recent records.

### 29.3 Service booking

| | |
|---|---|
| Model | Orchestration with a hold |
| Start | `BookingRequested` (key: booking id) |

| State | Event | Actions | Next |
|---|---|---|---|
| — | `BookingRequested` | → `HoldSlotRequested` | `Holding` |
| `Holding` | `SlotHeld` | → `AuthorizeDepositRequested`; schedule `HoldExpired` (30 min) | `AwaitingDeposit` |
| `Holding` | `SlotUnavailable` | — | `Compensated`, ⇒ `BookingRejected` |
| `AwaitingDeposit` | `DepositAuthorized` | → `RequestProviderConfirmation`; timeout 24 h | `AwaitingProvider` |
| `AwaitingDeposit` | `HoldExpired` | → `ReleaseSlotRequested` | `Compensating` |
| `AwaitingProvider` | `ProviderConfirmed` | → `CaptureDepositRequested` (pivot) | `Confirmed` → `Completed`, ⇒ `BookingConfirmed` |
| `AwaitingProvider` | `ProviderDeclined` / timeout | → `VoidDepositRequested`, → `ReleaseSlotRequested` | `Compensating` |

Compensations: slot → release; deposit authorization → void. Persistence: one instance; `HoldExpired` uses a scheduled
event with the token rule.

### 29.4 Auction workflow

| | |
|---|---|
| Model | State machine; **bids are not saga messages** |
| Start | `AuctionOpened` (key: auction id) |

Bids are high-frequency and contended: they belong to an `Auction` aggregate (event-sourced, optimistic concurrency),
not to the saga, which would serialize them on one row. The saga orchestrates the **settlement**.

| State | Event | Actions | Next |
|---|---|---|---|
| — | `AuctionOpened` | schedule `AuctionClosingTime` at end | `Open` |
| `Open` | `AuctionExtended` (anti-sniping) | re-arm the closing timeout (new token) | `Open` |
| `Open` | `AuctionClosingTime` | → `CloseAuctionRequested` | `Closing` |
| `Closing` | `AuctionClosed` with winner | → `ChargeWinnerRequested`; timeout 1 h | `Charging` |
| `Closing` | `AuctionClosed` without winner | — | `Completed`, ⇒ `AuctionUnsold` |
| `Charging` | `ChargeSucceeded` | → `TransferItemRequested` | `Transferring` |
| `Charging` | `ChargeFailed` (final) | → `OfferToRunnerUpRequested` | `Closing` (next bidder) or `Completed` (none) |
| `Transferring` | `ItemTransferred` | → `PaySellerRequested` (pivot) | `Completed`, ⇒ `AuctionSettled` |
| `Transferring` | `TransferFailed` | → `RefundWinnerRequested` | `Compensating` |

### 29.5 Delivery workflow

| | |
|---|---|
| Model | Hybrid; the carrier's tracking events are choreographed, the saga observes them and escalates |
| Start | `DeliveryCreated` (key: delivery id) |

| State | Event | Actions | Next |
|---|---|---|---|
| — | `DeliveryCreated` | → `AssignCarrierRequested`; timeout 2 h | `Assigning` |
| `Assigning` | `CarrierAssigned` | timeout 48 h (heartbeat: `ExtendedBy<ParcelScanned>`) | `InTransit` |
| `Assigning` | timeout (3 attempts) | ⇒ `DeliveryEscalated` | `Failed` (operator) |
| `InTransit` | `ParcelScanned` | update location; re-arm timeout | `InTransit` |
| `InTransit` | `ParcelDelivered` | — | `Completed`, ⇒ `OrderDelivered` |
| `InTransit` | timeout (no scan for 48 h) | ⇒ `DeliveryStalled` | `Investigating` |
| `Investigating` | `ParcelLost` | → `RefundOrderRequested`, → `ReplaceOrderRequested` | `Completed` (ended: lost) |
| any | `DeliveryCancelled` | → `CancelCarrierPickupRequested` | `Compensating` |

### 29.6 Live commerce purchase

| | |
|---|---|
| Model | Orchestration under burst load (a flash sale during a live stream) |
| Start | `LiveItemClaimed` (key: claim id) |

| State | Event | Actions | Next |
|---|---|---|---|
| — | `LiveItemClaimed` | → `ReserveStockRequested`; timeout 30 s | `Reserving` |
| `Reserving` | `StockReserved` | schedule `CheckoutWindowElapsed` (10 min); ⇒ `CheckoutOpened` (push to the viewer) | `AwaitingCheckout` |
| `Reserving` | `StockExhausted` | — | `Compensated`, ⇒ `ItemSoldOut` |
| `AwaitingCheckout` | `CheckoutSubmitted` | → `ProcessPaymentRequested`; timeout 2 min | `Paying` |
| `AwaitingCheckout` | `CheckoutWindowElapsed` | → `ReleaseStockRequested` | `Compensating` |
| `Paying` | `PaymentSucceeded` | → `CreateOrderRequested` (pivot) | `Completed`, ⇒ `LivePurchaseConfirmed` |
| `Paying` | `PaymentDeclined` | → `ReleaseStockRequested` | `Compensating` |

Load notes: one instance per claim (no shared row); stock contention is the inventory service's (semantic lock), not
the saga's; the 30 s timeout relies on the relay's due-time wake-up (section 14, precision).

---

## 30. Comparative analysis

State of the products on 2026-11-20, from their official documentation, NuGet and repositories (links below). "Not
verified" marks what the sources did not state.

### 30.1 Products

| | MassTransit 9.3 | NServiceBus 10.2 | Temporal (.NET SDK 1.22, server 1.32) | Dapr Workflows (SDK 1.19, runtime 1.19) |
|---|---|---|---|---|
| License | v9 commercial (annual subscription; free under US$1M revenue, without support); v8 OSS, support ends 2026-12-31 | Source under RPL 1.5; paid in production, per logical endpoint and daily messages (free tier: 3 endpoints, 10k msg/day) | MIT (SDK and server); Temporal Cloud paid by usage | Apache-2.0, CNCF |
| Model | Persisted state machine (`MassTransitStateMachine<T>`), message-driven; Routing Slips for activity itineraries | Persisted saga (`Saga<TData>`), message-driven | Workflow-as-code, replayed from an event history | Workflow-as-code, replayed (durabletask-go in the sidecar) |
| Correlation | `CorrelateById` (Guid) or `CorrelateBy` expression (needs a query repository) | Message property → saga property mapping (`ConfigureHowToFindSaga`) | Workflow id (signals, updates, queries) | Instance id (external events) |
| State storage | EF Core, NHibernate, Marten, Dapper, MongoDB, Cosmos DB, DynamoDB, Azure Table, Redis; optimistic recommended | SQL, NHibernate, RavenDB, MongoDB, Cosmos DB, DynamoDB, Azure Table; optimistic or pessimistic by persister | Server (Cassandra, PostgreSQL, MySQL); executions serialized by the server | Any actor-capable state store |
| Timeouts | Needs a scheduler (Quartz.NET, Hangfire) or transport delay (RabbitMQ delayed exchange, ASB, SQS ≤ 12 h, SQL transport) | `RequestTimeout<T>` on the transport's native delayed delivery (all but MSMQ); not revocable | Durable server timers | Durable timers (actor reminders) |
| Compensation | Declarative in Routing Slips (compensation log); hand-written in state machines | Hand-written (no dedicated API found: not verified) | Hand-written `try/catch`, reverse order (documented pattern) | Hand-written, reverse order (documented pattern) |
| Outbox / inbox | Bus outbox and consumer outbox (deduplication by `MessageId`) on EF Core or MongoDB | Outbox with deduplication by `MessageId` in the business transaction | None: the server history replaces it; activities must be idempotent | None for workflows; activities at least once, must be idempotent |
| OpenTelemetry | Native (`ActivitySource`, `Meter`) | Native, on by default since v10 (metrics "not yet finalized") | Extensions packages (tracing interceptor, `Meter`) | Sidecar tracing (W3C); workflow metrics not verified |
| Native AOT | Not stated, no `IsAotCompatible` found: not verified, unlikely (expressions, reflection) | Not supported ("not ready for trimming or AOT support yet", 2026-07); source generators in 10.2 reduce the warnings | Not supported (trimming issue open since 2024; native Rust core) | Not supported for the SDK (issues open) |
| Determinism constraints | None | None | Strict: no `DateTime.Now`, `Guid.NewGuid`, `Random`, I/O, `Task.Run`…; workflow versioning | Strict: same family of rules; patching or named versions |
| Infrastructure | Broker (or SQL transport) + saga storage | Transport (broker or SQL) + persister | Temporal cluster + database (+ visibility store) + workers | daprd sidecar, placement, scheduler, state store |

Sources: [MassTransit NuGet](https://www.nuget.org/packages/MassTransit), [Massient](https://massient.com/),
[v9 announcement](https://masstransit.massient.com/introduction/v9-announcement),
[sagas](https://masstransit.massient.com/documentation/patterns/saga),
[scheduling](https://masstransit.massient.com/documentation/configuration/scheduling),
[routing slips](https://masstransit.massient.com/documentation/concepts/routing-slips),
[outbox](https://masstransit.massient.com/documentation/patterns/transactional-outbox),
[observability](https://masstransit.io/documentation/configuration/observability);
[NServiceBus sagas](https://docs.particular.net/nservicebus/sagas/),
[timeouts](https://docs.particular.net/nservicebus/sagas/timeouts),
[outbox](https://docs.particular.net/nservicebus/outbox/),
[OpenTelemetry](https://docs.particular.net/nservicebus/operations/opentelemetry),
[licensing](https://docs.particular.net/nservicebus/licensing/), [pricing](https://particular.net/pricing),
[trimming and AOT](https://particular.net/blog/preparing-for-trimming-and-aot);
[Temporal NuGet](https://www.nuget.org/packages/Temporalio), [pricing](https://temporal.io/pricing),
[message passing](https://docs.temporal.io/develop/dotnet/workflows/message-passing),
[persistence](https://docs.temporal.io/temporal-service/persistence),
[saga pattern](https://docs.temporal.io/design-patterns/saga-pattern),
[workflow basics](https://docs.temporal.io/develop/dotnet/workflows/basics),
[observability](https://docs.temporal.io/develop/dotnet/observability),
[trimming issue #286](https://github.com/temporalio/sdk-dotnet/issues/286);
[Dapr.Workflow NuGet](https://www.nuget.org/packages/Dapr.Workflow),
[workflow architecture](https://docs.dapr.io/developing-applications/building-blocks/workflow/workflow-architecture/),
[workflow patterns](https://docs.dapr.io/developing-applications/building-blocks/workflow/workflow-patterns/),
[tracing](https://docs.dapr.io/operations/observability/tracing/tracing-overview/),
[AOT issue #1447](https://github.com/dapr/dotnet-sdk/issues/1447).

### 30.2 Xpandables.Sagas against them

**Advantages**

- **Native AOT by design**: none of the four supports it today.
- **No extra infrastructure**: the outbox, inbox, relay and timers are database tables and a hosted service already
  running for Xpandables.Events; no broker is required in one process, no scheduler (unlike MassTransit), no cluster or
  sidecar (unlike Temporal and Dapr).
- **Timers without a scheduler**: scheduled outbox rows, as MassTransit's SQL transport does, on any of the three
  databases.
- **Declarative compensation in state-machine sagas** (a compensation stack, pivot and retriable steps): MassTransit
  offers it only in Routing Slips; the others leave it to hand-written code.
- **Correlation without expressions or reflection** (typed delegates, causation ids), AOT-friendly.
- **License**: Apache-2.0, in the same repository as the libraries it builds on.
- **No determinism constraint** on business code, unlike replay-based engines.

**Disadvantages**

- **Maturity and ecosystem**: no production history, no storage choice beyond the three relational databases, no
  transport yet (a separate RFC); MassTransit and NServiceBus have years of field use and many transports.
- **Relational database required** in each service running sagas, in the database of the events unit of work.
- **Timer precision** bound to the relay (fine for business timeouts, not sub-second).
- **Explicit modeling**: a process is declared as states and messages; Temporal and Dapr let it be written as ordinary
  `async` code.
- **Tooling**: no visual tooling (Temporal UI, ServicePulse/ServiceInsight) in v1.

**Trade-offs**

| Choice | Gain | Cost |
|---|---|---|
| Persisted state, message-driven (as MassTransit, NServiceBus) rather than replayed workflow (Temporal, Dapr) | No determinism rules, indexed monitoring, no server | Processes written as state machines, not as code |
| Reuse of the Events outbox and inbox | One operational model, no new contract | Sagas tied to Xpandables.Events and its databases |
| Database timers | No scheduler or broker feature needed | Precision of the relay |
| AOT first | Small, fast-starting services | No reflection conveniences (expression correlation, convention scanning) |

---

## 31. Changes required in other libraries

After phase 0 (section 32.1), none is breaking and none is needed in Xpandables.Events or Xpandables.EntityFramework.

| Library | Change | Why |
|---|---|---|
| Xpandables.Events | None. The relay wake-up after a consumer's enqueue is done by the saga engine (`OnCommitted` + `IEventSchedulerTrigger`); documenting that pattern in the Events README for consumers that enqueue directly is optional | Phase 0 (b) |
| Xpandables.EntityFramework | None (a `DbContext` on the unit of work's connection joins its transaction) | Phase 0 (c) |
| Xpandables.Generators | None for the consumer generator: it already honours `[ExcludeFromRegistration]` (matched by name), which `SagaEventConsumer<TSaga, TEvent>` carries | Phase 0 (d) |
| Xpandables.Generators | `AddX{Assembly}Sagas()` generator (`SagaRegistrationGenerator`, diagnostic `XSG001`) | Section 23.2 |
| Xpandables.AspNetCore.Net | `MapXEventOperations(policy)`: endpoints for parked outbox events and suspended inbox receipts | Section 22, Operations |
| Samples | `observability/`: Prometheus, Grafana (dashboards, alert rules), Aspire dashboard | Section 22 |
| AotProbe | A saga scenario | Section 26 |

---

## 32. Delivery plan

| Phase | Content | Exit criteria |
|---|---|---|
| 0 — Spikes | Saga consumer inside the inbox transaction with the events unit of work; relay wake-up after a consumer's enqueue; EF Core `DbContext` on the same transaction; closed consumer registration from builder generics under Native AOT | **Done** (2026-11-20): section 32.1 |
| 1 — Core | `Saga<TData>`, builder (linear steps, parallel groups), registry and validation, Decide/Apply engine, ADO.NET store (SQLite, PostgreSQL, SQL Server), correlation (saga id, causation, business key), compensation, step timeouts, step retries, history | **Done**: 34 unit and SQLite tests, 12 PostgreSQL and SQL Server tests; AOT probe 0 warnings |
| 2 — Machine and operations | `During/On/When/Then`, observing sagas, unexpected-event policies, deadline, heartbeat, `ISagaManager` (cancel, retry), health check, metrics, retention, audit sinks, test harness, `ToMermaid()`, orphan versions | **Done** (same tests) |
| 2b — Operations | `MapXEventOperations` (Xpandables.AspNetCore.Net), `Xpandables.AspNetCore.Sagas` (`MapXSagaOperations`), spike (e): Native AOT of minimal API endpoints declared in a library; `Samples/observability/` (dashboards, alert rules, consistency test); runbooks | **Done**: TestHost tests; AOT probe stage on Kestrel; dashboards and alert rules fed by `Samples/Marketplace.Api` and checked against Prometheus (section 32.2) |
| 3 — Release | README, samples (marketplace order in `Samples/`), benchmarks, generator `AddX{Assembly}Sagas()`, CHANGELOG | **Done**, except the package version, which is the maintainer's release decision (CHANGELOG: Unreleased) |
| Later | First-branch-wins joins, sub-sagas; RabbitMQ transport (separate RFC); other monitoring backends on demand | — |

### 32.1 Phase 0 results

Run on 2026-11-20 against the repository's `master` (Xpandables 11.0.0), .NET SDK 11.0.100, SQLite. The spikes were
throwaway code, not committed; each item below states what was executed and observed.

| # | Question | Method | Result |
|---|---|---|---|
| a | Does a consumer standing for the saga engine run inside the inbox transaction, with its writes kept or undone with the receipt? | Three xUnit tests in `System.Events.Tests` with the real stack (`AddXEventUnitOfWork`, `AddXIntegrationEventConsumer`, `IIntegrationEventReceiver`, SQLite): the consumer inserts a row through the keyed events unit of work and enqueues an outbox event | **Yes.** Success: the row, the outbox event and the `PROCESSED` receipt committed together; a redelivery is a duplicate (consumer not run, nothing added). Failure: row and outbox event rolled back, receipt `ONERROR`, exception rethrown. Confirmed by `InboxEventConsumerBehavior`: receipt, consumer under a savepoint, completion, one commit |
| b | Does a consumer's `IOutboxStore.EnqueueAsync` wake the relay? | Same tests, a counting `IEventSchedulerTrigger`; code reading of `OutboxStore` and `AggregateStore` | **No, by itself** (0 signal): only `AggregateStore` signals. `transaction.OnCommitted(trigger.Signal)` on the unit of work's current transaction signals once, after the commit (the row was visible from another connection when the signal ran), and not at all when the consumer fails (dropped with the savepoint). The engine does this; no change to Events |
| c | Can an EF Core `DbContext` join the events unit of work's transaction? | Console app: `IDataUnitOfWork` (Xpandables.Data, SQLite) begins a transaction, writes a row with ADO.NET; a `DataContext` built on `unitOfWork.ConnectionScope.Connection` joins with `EntityUnitOfWork.UseTransactionAsync(transaction.DbTransaction)` and saves an entity | **Yes.** Commit keeps both rows; rollback keeps neither; an EF save inside a savepoint rolled back is undone while the ADO.NET row written before the savepoint is kept. No adapter needed. SQL Server and PostgreSQL to be covered by phase 1 integration tests |
| d | Are inbox consumers registered from the builder's generic methods Native AOT safe? | Console app published with `PublishAot` (linux-x64, trim and AOT analyzers, `TrimmerSingleWarn=false`): `AddXSaga<OrderSaga>()` runs `Configure`, whose `On<TEvent>()` calls `AddXIntegrationEventConsumer<TEvent, SagaEventConsumer<TSaga, TEvent>>()`; the native binary receives two events and a redelivery | **Yes.** Publish: 0 IL2xxx/IL3xxx warnings; native ELF binary ran, both consumers ran once, the redelivery was a duplicate, two `PROCESSED` receipts under the single inbox name `saga:OrderSaga` across two event types. One generator warning, `XEC002`, for the generic consumer type: section 31 |

---

### 32.2 Implementation notes

Where the implementation departs from, or settles, the sketches of sections 9 to 24:

| Topic | Sketch | Implementation and why |
|---|---|---|
| Start action | `StartWith(correlateBy, Action<TData, TEvent>)` | `StartWith(correlateBy, Action<ISagaContext<TData>, TEvent>)`: a start may also schedule or send (the auction's closing time); one overload avoids an ambiguous lambda |
| Commands | `Send(Func<TData, IIntegrationEvent>)` | `Send(Func<TData, IntegrationEvent>)`: a retry is scheduled with `NotBefore`, set with `with` on the record |
| Business retry | The command scheduled again | A `SagaTimeoutElapsed` with `IsRetry` is scheduled, and the command is sent when it falls due: a saga cancelled meanwhile never sends it |
| Active steps | `CurrentStep`, `StepAttempt`, `TimeoutToken` | `ActiveSteps`: step, phase (executing or compensating), attempt, token, start time (for `xpandables.sagas.step.duration`) |
| Saga messages | One inbox consumer per saga and message type | One consumer `saga:messages` for every saga: each message names its instance, so a per-saga receipt is not needed |
| Engine's view of failures | Rollback of the whole transaction | The inbox behavior rolls the consumer back to its savepoint, records the failure and commits that (phase 0 a) |
| Registration under Native AOT | Closed consumers from the builder's generic methods (phase 0 d, a CRTP spike) | `Saga.Build<TSaga>()`, a generic virtual method called with the saga's type by `AddXSaga<TSaga>()`; the AOT probe confirms it (0 warnings, flow passes) |
| Operations endpoints, spike (e) | Native AOT of minimal API endpoints declared in a library | Plain `RequestDelegate` handlers writing source-generated JSON: no Request Delegate Generator involved, AOT-safe by construction; the AOT probe maps them on Kestrel |
| Monitoring gauges | `xpandables.sagas.instances` | Also `xpandables.sagas.overdue` and `xpandables.sagas.orphans`, refreshed every 30 s while observed, so that the overdue and orphan alerts have a metric |
| Sample | The marketplace order in `Samples/` (phase 3) | `Samples/Marketplace.Api` (Native AOT, 0 warnings) feeds `Samples/observability` |

Checked against the real stack (2026-11-21): the sample ran 300 orders through PostgreSQL (223 completed, 77
compensated, 0 failed); Prometheus stored the metrics under the names `ObservabilityTests` expects
(`xpandables_sagas_started_total`, `xpandables_sagas_duration_seconds_bucket`, `xpandables_events_outbox_lag_seconds_bucket`,
…); every query of both Grafana dashboards ran without error, the SQL panel included; the seven alert rules loaded, and
the compensation-rate rule went pending (77 of 300 is above 20 %).

## 33. Open questions

1. ~~**Persistence model** (ADR-3)~~ — resolved 2026-11-20: state-based row.
2. ~~Test harness packaging~~ — resolved: in `Xpandables.Sagas`.
3. ~~History of long-lived sagas~~ — resolved: optional horizon, off by default (section 29.2).
4. ~~Dashboards~~ — resolved: Prometheus + Grafana reference with alert rules and a consistency test, Aspire dashboard
   for development (section 22).
5. ~~Parallel steps~~ — resolved: in v1, join on all branches (section 13.6).
6. ~~Operations endpoints~~ — resolved: `MapXEventOperations` in Xpandables.AspNetCore.Net, `MapXSagaOperations` in
   Xpandables.AspNetCore.Sagas, authorization policy required (section 22).

No question is open.

---

## Appendix A — Mapping of the requested contracts

| Requested | Decision | Where |
|---|---|---|
| `ISaga` | Replaced | `Saga<TData>` (base class of a definition) |
| `ISagaContext`, `ISagaExecutionContext`, `ISagaTransitionContext`, `ISagaCompensationContext`, `CompensationContext` | Merged | `ISagaContext<TData>` |
| `ISagaOrchestrator`, `ISagaCoordinator`, `ISagaManager`, `ISagaExecutionEngine` | Merged into two | `ISagaEngine` (message handling), `ISagaManager` (operations) |
| `ISagaDefinition` | Kept | `ISagaDefinition` |
| `ISagaRegistry` | Kept | `ISagaRegistry` |
| `ISagaFactory` | Dropped | DI and `new TData()`; definitions are built once by the registry |
| `ISagaMonitor` | Merged | `ISagaStore` read side + metrics + `SagaHealthCheck` |
| `ISagaStore`, `ISagaRepository`, `ISagaPersistenceProvider` | Merged | `ISagaStore` |
| `ISagaSerializer` | Replaced by existing | `IJsonSerializerContext` (Xpandables.Net) |
| `ISagaState` | Replaced | `SagaInstance` (record) |
| `ISagaStateMachine`, `ISagaStateTransition`, `ISagaTransition`, `ISagaTransitionRule`, `ISagaStateResolver` | Merged | `ISagaDefinition` (states, `SagaTransitionDefinition`, guards); no resolver (states are names) |
| `ISagaEventHandler` | Replaced | `SagaEventConsumer<TSaga, TEvent>` (an `IEventConsumer<TEvent>`) |
| `ISagaStep` | Kept as a class | `SagaStep<TData>` |
| `ISagaCompensation`, `ISagaCompensationHandler`, `ICompensableStep`, `CompensationPolicy` | Merged | `CompensateWith`, `CompensationConfirmedBy`, step retry policy, `Pivot`/`Retriable` |
| `ISagaTimeoutHandler`, `ISagaTimeoutPolicy`, `ISagaTimeoutManager`, `ISagaExpirationStrategy` | Merged | `Timeout`, `Deadline`, engine handling of `SagaTimeoutElapsed`/`SagaDeadlineElapsed` |
| `ISagaHeartbeat` | Merged | `ExtendedBy<TProgress>()` |
| `IRetryPolicy`, `ISagaRetryPolicy` | Replaced | `SagaRetryPolicy` + existing `SchedulerBackoff` |
| `ISagaFailurePolicy` | Kept | `ISagaFailurePolicy` |
| `ISagaReliabilityPolicy`, `ISagaConsistencyPolicy` | Dropped | Not runtime choices: the guarantees are fixed by design (sections 17–20) |
| `ISagaAuditStore` | Kept | `ISagaAuditStore` |
| `ISagaAuditSink` | Kept | `ISagaAuditSink` |
| `IOutbox`, `IOutboxStore`, `IOutboxDispatcher`, `IOutboxMessage`, `IOutboxProcessor`, `IOutboxSerializer`, `IOutboxRetryPolicy`, `IOutboxCleanupPolicy`, `IOutboxMetrics`, `IOutboxHealthCheck` | Existing | `IOutboxStore`, `Scheduler`, `IntegrationEventEnvelope`, `EventSerializer`, `SchedulerOptions`, `EventRetentionService`, outbox metrics, `SchedulerHealthCheck` |
| `IInbox`, `IInboxStore`, `IInboxMessage`, `IInboxProcessor`, `IInboxDeduplicationStore` | Existing | `IInboxStore`, `InboxEventConsumerBehavior`, `IIntegrationEventReceiver` |
| `ISagaProcessedMessageStore`, `ISagaDeduplicationStore`, `ISagaIdempotencyProvider` | Existing | Inbox receipt in the transaction; instance version |
