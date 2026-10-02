# 📦 System.Events

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Events.svg)](https://www.nuget.org/packages/Xpandables.Events)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Events.svg)](https://www.nuget.org/packages/Xpandables.Events)

**Event-driven architecture framework with in-process pub/sub, domain event sourcing, outbox/inbox pattern, and aggregate persistence**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Event Bus](#-event-bus-pubsub) • [Event Sourcing](#-event-sourcing) • [Aggregates](#-aggregates) • [Outbox/Inbox](#-outboxinbox-pattern) • [Scheduler](#-background-scheduler) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.Events** provides a complete event-driven architecture for .NET 10 applications. It implements in-process publish-subscribe messaging, domain event sourcing with full stream management (append, read, subscribe, snapshot, truncate), aggregate persistence with state machine support, reliable outbox/inbox patterns for integration events with idempotency and retry, a background scheduler with configurable concurrency and circuit breaker, and SQL DDL scripts for SQL Server, PostgreSQL, and SQLite.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Events
```

Xpandables.Events brings Xpandables.Generators: the consumer registrations, the event-name registry and the data
records of the stores are generated at compile time (see [Native AOT](#-native-aot)).

---

## 📡 Event Bus (Pub/Sub)

```csharp
using System.Events;

// Define an event
public sealed record OrderSubmittedEvent : EventBase
{
    public required Guid OrderId { get; init; }
    public required decimal Amount { get; init; }
}

// Publish
IEventPublisher publisher = new EventPublisherSubscriber(registry);
await publisher.PublishAsync(new OrderSubmittedEvent
{
    OrderId = Guid.NewGuid(),
    Amount = 99.95m
});

// Subscribe
IEventSubscriber subscriber = (IEventSubscriber)publisher;
subscriber.Subscribe<OrderSubmittedEvent>(evt =>
{
    Console.WriteLine($"Order {evt.OrderId} submitted for {evt.Amount}");
});

// Composite publisher (multiple backends)
var composite = new CompositeEventPublisher([publisher, busPublisher]);
await composite.PublishAsync(evt);
```

### Event Consumers

```csharp
public sealed class OrderSubmittedHandler : IEventConsumer<OrderSubmittedEvent>
{
    public async Task ConsumeAsync(OrderSubmittedEvent @event, CancellationToken ct)
    {
        await emailService.SendOrderConfirmationAsync(@event.OrderId, ct);
    }
}

// Register every consumer of the assembly (generated for the assembly "MyApp", in System.Events.Generated:
// using System.Events.Generated;)
services.AddXMyAppEventConsumers();

// ... or one consumer by hand
services.AddXEventConsumer<OrderSubmittedEvent, OrderSubmittedHandler>(factory: null);
```

---

## 📝 Event Sourcing

```csharp
using System.Events.DomainEvents;

// The store is registered by AddXEventStore() over Xpandables.Data (see DI Registration).
IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();

// Append events to a stream: ExpectedVersion is the stream's current version (-1 for a new stream);
// null appends after whatever the stream holds, without a check.
AppendResult result = await store.AppendToStreamAsync(new AppendRequest
{
    StreamId = streamId,
    Events = [new OrderCreatedEvent { StreamId = streamId, OrderNumber = "ORD-1" }],
    ExpectedVersion = -1,
}, ct);
// result.FirstAssignedStreamVersion == 0, result.LastAssignedStreamVersion == 0

// Read a stream: FromVersion is inclusive (0 reads from the first event)
await foreach (EnvelopeResult envelope in store.ReadStreamAsync(
    new ReadStreamRequest { StreamId = streamId, FromVersion = 0, MaxCount = 100 }, ct))
{
    ProcessEvent(envelope.Event);
}

// Subscribe (polling): the callback receives each new event from FromVersion on
await using IAsyncDisposable subscription = store.SubscribeToStream(new SubscribeToStreamRequest
{
    StreamId = streamId,
    FromVersion = 0,
    OnEvent = @event => { ProcessEvent(@event); return ValueTask.CompletedTask; },
}, ct);

// Delete: a soft delete hides the stream and keeps its id taken (a tombstone: appending to it throws
// EventStreamDeletedException); a hard delete removes its events and its snapshots, and frees the id.
await store.DeleteStreamAsync(new DeleteStreamRequest { StreamId = streamId, HardDelete = false }, ct);
```

An append based on a stale version throws `EventStreamConcurrencyException` (`StreamId`, `ExpectedVersion`,
`ActualVersion`; it derives from `InvalidOperationException`) — also when two writers race and the database's unique
`(StreamId, StreamVersion)` index refuses the loser (a PostgreSQL unique violation or serialization failure is recognized
under REPEATABLE READ and SERIALIZABLE too; SQL Server SNAPSHOT isolation surfaces the provider's exception). Reload and retry:

```csharp
try
{
    await aggregateStore.AppendAsync(order, ct);
}
catch (EventStreamConcurrencyException)
{
    order = await aggregateStore.ReadAsync(order.StreamId, ct);   // then apply the command again
}
```

Subscriptions poll. Each poll runs in its own DI scope and unit of work (when the store was resolved from DI), so a
subscription outlives the scope that created it. A failing poll or callback is logged (Warning) and retried after a
backoff capped at 30 s; the position only advances past a delivered event, so a failing callback sees the same event
again; only disposal ends a subscription. `SubscribeToAllStreams` delivers an event only `CommitLag` (default 5 s) after
it was stored: global positions are assigned at insert time, so without the lag a transaction that commits after a later
one's would be skipped. A transaction slower than the lag can still be skipped; `CommitLag = TimeSpan.Zero` turns it off.

### Snapshots

An aggregate implementing `IOriginator` is snapshotted by `AggregateStore` every time an append crosses a multiple of
`SnapshotOptions.SnapshotFrequency` events (default 50; `0` or less disables snapshots). The snapshot stores the
memento **by its own type**, under its `[CacheType]` name (else its type name), with the stream version and the business
version it was taken at;
reading restores the memento, then the store sets the aggregate's identity and version and replays the events after it.
The memento type must therefore be registered with the type resolver (mark it `[CacheType]`: the generated
`AddXCacheTypesGenerated()` registers it) and be known to the JSON serializer context.

```csharp
[CacheType("Orders.OrderMemento")]
public sealed record OrderMemento(string? OrderNumber, decimal TotalAmount) : IMemento;

[JsonSerializable(typeof(OrderMemento))]
internal sealed partial class OrdersJsonContext : JsonSerializerContext;
```

### Supported databases (built-in SQL scripts)

| Database | Script Provider | Tables |
|----------|----------------|--------|
| SQL Server | `SqlServerEventTableScripts` | EventDomain, EventInbox, EventOutbox, EventSnapshot |
| PostgreSQL | `PostgreSqlEventTableScripts` | EventDomain, EventInbox, EventOutbox, EventSnapshot |
| SQLite | `SqliteEventTableScripts` | EventDomain, EventInbox, EventOutbox, EventSnapshot |

The scripts index the snapshot table on `(OwnerId, Sequence DESC)` (loading an aggregate seeks its newest snapshot). On
SQL Server the GUID primary keys are non-clustered and every table is clustered on its `Sequence` identity, so inserts
append instead of splitting pages. The scripts create only missing objects: MIGRATION has the statements for an existing
database.

On SQLite, which has no schemas, the dialect writes bare table names (`"EventDomain"`), so the SQLite script's tables live
in the main database. `new SqliteDialect { SchemaAsAttachedDatabase = true }` (with `DataBuilder.UseSqlDialect`) writes
`"Event"."EventDomain"` instead, for tables kept in a database attached as `Event`.

Scripts can be exported to disk:

```csharp
EventTableScriptExporter.ExportScripts(@"C:\scripts", SqlDialect.PostgreSql);
```

---

## 🏗️ Aggregates

```csharp
using System.Events.Domain;
using System.Events.DomainEvents;

public sealed record OrderCreatedEvent : DomainEvent
{
    public required string OrderNumber { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ItemAddedEvent : DomainEvent
{
    public required decimal Price { get; init; }
}

public sealed class OrderAggregate : Aggregate, IAggregateFactory<OrderAggregate>, IOriginator
{
    public OrderAggregate()
    {
        On<OrderCreatedEvent>(@event => { OrderNumber = @event.OrderNumber; TotalAmount = @event.Amount; });
        On<ItemAddedEvent>(@event => TotalAmount += @event.Price);
    }

    public string? OrderNumber { get; private set; }
    public decimal TotalAmount { get; private set; }

    public static OrderAggregate Create(CreateArgs args) => new();

    public static OrderAggregate Open(Guid id, string orderNumber, decimal amount)
    {
        var aggregate = new OrderAggregate();
        // The first event carries the stream id; the aggregate assigns versions (0, 1, ...).
        aggregate.AppendEvent(new OrderCreatedEvent { StreamId = id, OrderNumber = orderNumber, Amount = amount });
        return aggregate;
    }

    public void AddItem(decimal price) => AppendEvent(new ItemAddedEvent { Price = price });

    public IMemento Save() => new OrderMemento(OrderNumber, TotalAmount);

    public void Restore(IMemento memento)
    {
        var state = (OrderMemento)memento;
        (OrderNumber, TotalAmount) = (state.OrderNumber, state.TotalAmount);
    }
}

// Save aggregate (atomically persists events, enqueues integration events, publishes domain events)
IAggregateStore<OrderAggregate> store = scope.ServiceProvider.GetRequiredService<IAggregateStore<OrderAggregate>>();
var order = OrderAggregate.Open(Guid.CreateVersion7(), "ORD-001", 100m);
order.AddItem(25m);
await store.AppendAsync(order, integrationEvents: [new OrderSubmittedIntegrationEvent(order)]);

// Read aggregate
order = await store.ReadAsync(Guid.Parse("..."), ct);
```

A failed append (a concurrency conflict, a consumer that throws, a cancellation) rolls back and leaves the aggregate's
events uncommitted and the pending integration events queued: retrying `AppendAsync` resends everything. An event
appended from inside a handler gets the next version, after the event being handled.

### Aggregate State Machine

```csharp
public abstract class OrderState : State<OrderStateContext>;
public sealed class DraftState : OrderState;
public sealed class SubmittedState : OrderState;

public sealed class OrderStateContext() : AggregateStateContext<OrderState>(new DraftState())
{
    public void Submit() => TransitionToState(new SubmittedState());
}
```

---

## 📨 Outbox/Inbox Pattern

```csharp
// Outbox — reliable delivery of integration events (IOutboxStore is registered by AddXOutboxStore()).
IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
await outbox.EnqueueAsync([new OrderSubmittedIntegrationEvent(order)], ct);

// A worker claims a batch for a lease; the claim counts as an attempt. Completing (or failing) with the claim id only
// touches rows still held by this claim: a worker whose lease expired cannot overwrite the new owner's row.
OutboxClaim claim = await outbox.ClaimAsync(maxEvents: 10, lease: TimeSpan.FromMinutes(5), maxAttempts: 5, ct);
await outbox.CompleteAsync(claim.Events.Select(e => new CompletedOutboxEvent(e.EventId) { ClaimId = claim.ClaimId }), ct);
```

A claim takes pending events, failed events whose retry is due, and events whose previous claim's lease expired (the
worker died or hung). It returns at most 1000 events. `FailAsync` schedules the retry after
`SchedulerOptions.EventRetryBaseDelay` (20 s), doubled per attempt up to `EventRetryMaxDelay` (10 min); an event that
failed `maxAttempts` times is no longer claimed (it is *parked*, see `CountParkedAsync`). `ReleaseAsync` returns claimed
events that were never attempted, without counting the attempt.

```csharp
// Inbox — idempotent event consumption (IInboxStore is registered by AddXInboxStore()).
IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
// Each consumer of an event has its own inbox row: two consumers of one event are both received.
InboxReceiveResult result = await inbox.ReceiveAsync(integrationEvent, consumer: "OrderHandler",
    visibilityTimeout: TimeSpan.FromSeconds(30), cancellationToken: ct);
```

| Status | Meaning |
|---|---|
| `ACCEPTED` | Process it, then `CompleteAsync` (or `FailAsync`). |
| `DUPLICATE` | Already processed by this consumer. |
| `PROCESSING` | Another receiver holds it; `RetryAfter` is its lease expiry. An expired lease is reclaimed. |
| `ONERROR` | It failed and waits for its retry at `RetryAfter`. |
| `SUSPENDED` | It failed `InboxOptions.MaxAttempts` times (default 10); a warning is logged and it is not processed again. |

Of two receivers retrying the same failed event, only one gets `ACCEPTED`. Inside a transaction, the first receive
inserts under a savepoint, so a concurrent first receive is reported `PROCESSING` and the transaction can still commit.
An `ACCEPTED` result carries a `ClaimId`: pass it to `CompletedInboxEvent`/`FailedInboxEvent` so that a receiver whose
lease expired (`InboxOptions.Lease`, default 5 minutes, when no visibility timeout is passed) cannot overwrite the row
another receiver now owns. Set the lease above the longest time a consumer takes.

### Inbox Consumer Decorator

```csharp
public sealed class OrderSubmittedHandler :
    IEventConsumer<OrderSubmittedIntegrationEvent>, IInboxConsumer
{
    public string Consumer => "OrderHandler";
    public async Task ConsumeAsync(OrderSubmittedIntegrationEvent @event, CancellationToken ct) { }
}

// Register with inbox idempotency: the consumer is wrapped in InboxEventConsumerBehavior
services.AddXInboxEventConsumer<OrderSubmittedIntegrationEvent, OrderSubmittedHandler>();
```

The generated `AddX{Assembly}EventConsumers()` does this for every consumer of an integration event that implements
`IInboxConsumer`.

The behavior returns for a `DUPLICATE` and throws `InboxEventDeferredException` for `PROCESSING`, `ONERROR` and
`SUSPENDED`: the event was not processed, so the message must not be acknowledged.

```csharp
try
{
    await publisher.PublishAsync(message.Event, ct);
    await message.AckAsync();
}
catch (InboxEventDeferredException deferred)
{
    // Not processed now: let the broker redeliver it (after deferred.RetryAfter when known).
    await message.NackAsync(requeue: true);
}
```

---

## ⏰ Background Scheduler

```csharp
// The HostedScheduler runs as a background service: it claims outbox events and publishes them
// in parallel, with a circuit breaker and a backoff shared with its host loop.

builder.Services.Configure<SchedulerOptions>(options =>
{
    options.BatchSize = 20;                     // at most 1000
    options.MaxConcurrentProcessors = 4;        // read at each run
    options.SchedulerFrequency = 5_000;         // ms
    options.EventProcessingTimeout = 30_000;    // ms, per event
    options.MaxSchedulerRetries = 5;            // attempts before an event is parked
    options.CircuitBreakerFailureThreshold = 5;
    options.CircuitBreakerTimeoutMs = 30_000;
});

// Register through AddXHostedScheduler (and AddXSchedulerHealthCheck for health reporting)
```

- **Claim and lease.** Each run claims up to `BatchSize` events for `ClaimLease`; when it is not set, the lease is
  `max(5 min, ceil(BatchSize / MaxConcurrentProcessors) × EventProcessingTimeout)`, long enough to publish the batch.
- **Publishing.** Events are published in parallel (`MaxConcurrentProcessors`), each in its own DI scope, and each bounded
  by `EventProcessingTimeout` even when its consumer ignores the cancellation token; a timeout is a failure.
- **Retries and parking.** A failed event is retried after `EventRetryBaseDelay`, doubled per attempt up to
  `EventRetryMaxDelay`. After `MaxSchedulerRetries` attempts it is parked: a warning is logged, `Scheduler.ParkedEvents`
  counts it, and the health check reports `Degraded` while the outbox holds parked events.
- **Health.** Runs are judged on the events claimed for their first attempt: a run fails when more than half of them
  failed; `ConsecutiveFailures` then grows (health goes `Degraded`, then `Unhealthy` after
  `UnhealthyAfterConsecutiveFailures`), and it is reset by a run that published. A run in which every first attempt failed
  also counts toward the circuit breaker. Retries of an event that already failed do not fail a run: a poison event is
  reported through parking (`Degraded`), not as an outage. A poll that finds nothing does not reset the count while failed
  events wait for their retry. The failures of a run are recorded in one call, and an event is parked only when its
  failure matched its row (a worker whose lease expired no longer holds it).
- **Shutdown.** Claimed events not yet attempted are released (pending again, attempt not counted); an event published
  just before shutdown is still recorded as completed.
- **Wake-up.** `IEventSchedulerTrigger.Signal()` (called once an append's outbox rows are committed — after the
  caller's transaction when the append joined one) wakes the loop, also during a backoff.
- **Clock.** A registered `TimeProvider` drives leases, retry times, timeouts, the breaker and the backoff.

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;
using System.Data;

builder.Services
    .AddXEventContextAccessor()
    .AddXEventPublisher()
    .AddXEventConsumer<OrderSubmittedEvent, OrderSubmittedHandler>(factory: null)
    .AddXAggregateStore<OrderAggregate>()
    .AddXPendingIntegrationEvents()
    .AddXAllEventStores()
    .AddXHostedScheduler()
    .AddXIntegrationEventEnricher()
    .AddXDomainEventEnricher();
```

`AddXAllEventStores()` registers the event store, inbox store, and outbox store. The three stores and `AggregateStore`
take one **events unit of work**, the keyed scoped `IDataUnitOfWork` named `EventStoreServiceKeys.UnitOfWork`, so that an
aggregate's events, its snapshot and its outbox rows are written in one transaction. By default it is the scope's
`IDataUnitOfWork`; to use another database, give it once:

```csharp
services.AddXEventUnitOfWork(sp => sp.GetRequiredKeyedService<IDataUnitOfWork>("events"));
```

Without a factory the events unit of work is the default `IDataUnitOfWork` itself, which the scope then disposes twice: a
custom `IDataUnitOfWork` must tolerate repeated disposal. Without an ambient request scope, the consumers of one publish
are resolved in one scope, shared by the consumers of the event's type, base types and interfaces.

A custom entity is registered through its store type: `AddXEventStore<EventStore<MyDomain, MySnapshot>>()`,
`AddXOutboxStore<OutboxStore<MyOutbox>>()`, `AddXInboxStore<InboxStore<MyInbox>>()`. The stores require Xpandables.Data;
configure it first when using the default registrations:

```csharp
services.AddXDataConnectionPostgreSql(connectionString);
services.AddXDataConnectionScopeFactory();
services.AddXDataConnectionScope();
services.AddXDataSqlServiceAccessorFor(SqlDialect.PostgreSql);
services.AddXDataUnitOfWork();
```

The generated `AddX{Assembly}EventConsumers()` registers every consumer of the assembly, wrapping the inbox consumers of integration events. By hand, use `AddXEventConsumer<TEvent, TConsumer>(factory: null)`, or `AddXInboxEventConsumer<TEvent, TConsumer>()` for inbox idempotency; registering the same consumer type twice registers it once. `services.AddXCacheTypesGenerated()` registers the event-name registry the stores read events back with.

| Method | Purpose |
|---|---|
| `AddXEventContextAccessor` | Registers correlation/causation context access |
| `AddXEventPublisher` | Registers the in-process publisher, subscriber, and consumer registry |
| `AddXEventConsumer<TEvent, TConsumer>` | Registers one event consumer and its wrapper |
| `AddX{Assembly}EventConsumers` (generated) | Registers every consumer of the assembly, closed |
| `AddXInboxEventConsumer<TEvent, TConsumer>` | Registers one consumer wrapped in the inbox behavior |
| `AddXEventConverters` | Registers the four built-in event converters |
| `AddXAllEventStores` | Registers ADO.NET event, inbox, and outbox stores |
| `AddXEventUnitOfWork` | Sets the unit of work the stores and the aggregate store share (default: the scope's) |
| `AddXAggregateStore<TAggregate>` | Registers an aggregate store |
| `AddXHostedScheduler` | Starts the hosted integration-event scheduler |

---

## 🚀 Native AOT

Xpandables.Events has no reflection path: nothing is scanned, no generic type is closed at run time, and no member
requires unreferenced or dynamic code.

- Consumers are registered by the generated `AddX{Assembly}EventConsumers()` or by hand with the closed methods.
- Events are read back through the generated `AddXCacheTypesGenerated()` (name = `[EventName]`, else the type name; two
  events sharing a name fail the build, `XCT001`).
- The built-in entities (`DataEventDomain`, `DataEventSnapshot`, `DataEventInbox`, `DataEventOutbox`) are
  `[DataRecord]`s. A custom entity given to `EventStore<TDomain, TSnapshot>`, `OutboxStore<T>` or `InboxStore<T>` must be
  marked `[DataRecord]` too, or Xpandables.Data throws on first use.
- Aggregates register their handlers with `On<TEvent>(Action<TEvent>)`.

A consumer registered for a base type or an interface (`IEventConsumer<OrderEventBase>`, `IEventConsumer<IIntegrationEvent>`)
receives the derived events too: consumers of the event's own type run first, then those of its base types, then those
of its interfaces. Without an ambient request scope, consumers are resolved in a new scope per dispatch.

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Events` | `IEvent`, `EventBase`, `IEventPublisher`, `IEventSubscriber`, `IEventConsumer<T>`, `EventPublisherSubscriber`, `CompositeEventPublisher`, `EventBusPublisher`, `EventStatus`, `HostedScheduler` |
| `System.Events.IntegrationEvents` | `IIntegrationEvent`, `IEventBus`, `IInboxStore`, `IOutboxStore`, `IPendingIntegrationEvents`, `IScheduler`, `SchedulerOptions`, `InboxEventConsumerBehavior` |
| `System.Events.Data` | `IEventStore`, `EventStore<TDomain, TSnapshot>`, `InboxStore<T>`, `OutboxStore<T>`, `IEventConverter`, `EventConverterProvider`, `IDataEvent`, `DataEventDomain`, `DataEventInbox`, `DataEventOutbox`, `DataEventSnapshot` |
| `System.Events.Data.Scripts` | `IEventTableScriptProvider`, `SqlServerEventTableScripts`, `PostgreSqlEventTableScripts`, `SqliteEventTableScripts`, `EventTableScriptExporter` |
| `System.Events.DomainEvents` | `IDomainEvent`, `DomainEvent`, `ISnapshotEvent`, `SnapshotEvent`, `IEventStore`, `IEventSourcing`, `AppendRequest`, `AppendResult`, `EnvelopeResult`, `ReadStreamRequest` |
| `System.Events.Domain` | `IAggregate`, `Aggregate`, `IAggregateStore`, `AggregateStore<TAggregate>`, `AggregateStateContext<TState>`, `SnapshotOptions` |
| `Microsoft.Extensions.DependencyInjection` | `IEventExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
