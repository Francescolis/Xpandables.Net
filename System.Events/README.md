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

// Register every consumer of the assembly (generated for the assembly "MyApp")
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

// Delete: a soft delete hides the stream from reads (appends continue its numbering);
// a hard delete removes its events and its snapshots.
await store.DeleteStreamAsync(new DeleteStreamRequest { StreamId = streamId, HardDelete = false }, ct);
```

### Snapshots

An aggregate implementing `IOriginator` is snapshotted by `AggregateStore` every time an append crosses a multiple of
`SnapshotOptions.SnapshotFrequency` events (default 50; `0` or less disables snapshots). The snapshot stores the
memento **by its own type**, under its `[CacheType]` name (else its type name), with the stream version it was taken at;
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

On SQLite, the built-in entities' schema `Event` names an attached database: `"Event"."EventDomain"` is read from a
database attached as `Event` (`ATTACH DATABASE 'events.db' AS "Event"` on every connection), where the SQLite script's
tables are created.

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
// Outbox — reliable delivery of integration events
IOutboxStore outbox = new OutboxStore<DataEventOutbox>(connectionFactory, converterProvider);
await outbox.EnqueueAsync([new OrderSubmittedIntegrationEvent(order)], ct);
var dequeued = await outbox.DequeueAsync(maxEvents: 10, visibilityTimeout: TimeSpan.FromSeconds(30), cancellationToken: ct);
await outbox.CompleteAsync(dequeued.Select(e => new CompletedOutboxEvent(e.EventId)), ct);

// Inbox — idempotent event consumption
IInboxStore inbox = new InboxStore<DataEventInbox>(connectionFactory, converterProvider);
// Each consumer of an event has its own inbox row: two consumers of one event are both received.
var status = await inbox.ReceiveAsync(integrationEvent, consumer: "OrderHandler",
    visibilityTimeout: TimeSpan.FromSeconds(30), cancellationToken: ct);
// Returns Received (first time) or Duplicate (already processed)
```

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

---

## ⏰ Background Scheduler

```csharp
// The HostedScheduler runs as a background service, dequeuing and processing
// integration events with configurable concurrency and circuit breaker.

builder.Services.Configure<SchedulerOptions>(options =>
{
    options.BatchSize = 20;
    options.MaxConcurrentProcessors = 4;
    options.SchedulerFrequency = TimeSpan.FromSeconds(5);
    options.CircuitBreakerFailureThreshold = 0.5;
    options.CircuitBreakerTimeout = TimeSpan.FromSeconds(30);
});

// Register through AddXHostedScheduler
```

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

`AddXAllEventStores()` registers the event store, inbox store, and outbox store. Those ADO.NET stores require an `IDataUnitOfWork`; configure `Xpandables.Data` first when using the default registrations:

```csharp
services.AddXDataConnectionPostgreSql(connectionString);
services.AddXDataConnectionScopeFactory();
services.AddXDataConnectionScope();
services.AddXDataSqlServiceAccessorFor(SqlDialect.PostgreSql);
services.AddXDataUnitOfWork();
```

The generated `AddX{Assembly}EventConsumers()` registers every consumer of the assembly, wrapping the inbox consumers of integration events. By hand, use `AddXEventConsumer<TEvent, TConsumer>(factory: null)`, or `AddXInboxEventConsumer<TEvent, TConsumer>()` for inbox idempotency. `services.AddXCacheTypesGenerated()` registers the event-name registry the stores read events back with.

| Method | Purpose |
|---|---|
| `AddXEventContextAccessor` | Registers correlation/causation context access |
| `AddXEventPublisher` | Registers the in-process publisher, subscriber, and consumer registry |
| `AddXEventConsumer<TEvent, TConsumer>` | Registers one event consumer and its wrapper |
| `AddX{Assembly}EventConsumers` (generated) | Registers every consumer of the assembly, closed |
| `AddXInboxEventConsumer<TEvent, TConsumer>` | Registers one consumer wrapped in the inbox behavior |
| `AddXEventConverters` | Registers the four built-in event converters |
| `AddXAllEventStores` | Registers ADO.NET event, inbox, and outbox stores |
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
  `[DataRecord]`s. A custom entity given to `AddXEventStore<TDomain, TSnapshot>()`, `AddXOutboxStore<T>()` or
  `AddXInboxStore<T>()` must be marked `[DataRecord]` too, or Xpandables.Data throws on first use.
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
