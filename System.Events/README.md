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
using System.Events.Data;
using System.Events.DomainEvents;

// Append events to a stream
IEventStore store = new EventStore<DataEventDomain, DataEventSnapshot>(
    connectionFactory, converterProvider, mapper);

var request = new AppendRequest(
    StreamId: streamId,
    Events: [new OrderCreatedEvent { ... }, new ItemAddedEvent { ... }],
    ExpectedVersion: StreamVersion.NoStream);

AppendResult result = await store.AppendToStreamAsync(request, ct);

// Read stream
IAsyncEnumerable<EnvelopeResult> events = store.ReadStreamAsync(
    new ReadStreamRequest(StreamId: streamId, FromVersion: 1, MaxCount: 100), ct);

// Subscribe to stream
await foreach (var envelope in store.SubscribeToStream(
    new SubscribeToStreamRequest(streamId, 1, pollingIntervalMs: 1000), ct))
{
    ProcessEvent(envelope.Event);
}

// Snapshot
await store.AppendSnapshotAsync(new SnapshotEvent
{
    OwnerId = streamId,
    Memento = new OrderMemento { ... }
}, ct);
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

public sealed class OrderAggregate : Aggregate
{
    public string? OrderNumber { get; private set; }
    public decimal TotalAmount { get; private set; }

    public static OrderAggregate Create(string orderNumber, decimal amount)
    {
        var aggregate = new OrderAggregate();
        aggregate.AppendEvent(new OrderCreatedEvent
        {
            OrderNumber = orderNumber,
            Amount = amount
        });
        return aggregate;
    }

    public void AddItem(string productId, decimal price)
    {
        AppendEvent(new ItemAddedEvent { ProductId = productId, Price = price });
    }

    private void On(OrderCreatedEvent evt)
    {
        OrderNumber = evt.OrderNumber;
        TotalAmount = evt.Amount;
    }

    private void On(ItemAddedEvent evt)
    {
        TotalAmount += evt.Price;
    }
}

// Save aggregate (atomically persists events, enqueues integration events, publishes domain events)
IAggregateStore<OrderAggregate> store = new AggregateStore<OrderAggregate>(...);
var order = OrderAggregate.Create("ORD-001", 100m);
order.AddItem("PROD-1", 25m);
await store.AppendAsync(order, integrationEvents: [new OrderSubmittedIntegrationEvent(order)]);

// Read aggregate
order = await store.ReadAsync(Guid.Parse("..."), ct);
```

### Aggregate State Machine

```csharp
public sealed class OrderStateContext : AggregateStateContext<OrderState>
{
    public void Submit() => TransitionToState(new SubmittedState());
    public void Approve() => TransitionToState(new ApprovedState());
}

public sealed class SubmittedState : AggregateStateAbstract<OrderStateContext> { }
public sealed class ApprovedState : AggregateStateAbstract<OrderStateContext> { }
```

---

## 📨 Outbox/Inbox Pattern

```csharp
// Outbox — reliable delivery of integration events
IOutboxStore outbox = new OutboxStore<DataEventOutbox>(connectionFactory, converterProvider);
await outbox.EnqueueAsync([new OrderSubmittedIntegrationEvent(order)], ct);
var dequeued = await outbox.DequeueAsync(batchSize: 10, lockTimeout: TimeSpan.FromSeconds(30), ct);
await outbox.CompleteAsync(dequeued.Select(e => new CompletedOutboxEvent(e.EventId)), ct);

// Inbox — idempotent event consumption
IInboxStore inbox = new InboxStore<DataEventInbox>(connectionFactory, converterProvider);
var status = await inbox.ReceiveAsync(integrationEvent, consumerName: "OrderHandler",
    lockTimeout: TimeSpan.FromSeconds(30), ct);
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

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Events` | `IEvent`, `EventBase`, `IEventPublisher`, `IEventSubscriber`, `IEventConsumer<T>`, `EventPublisherSubscriber`, `CompositeEventPublisher`, `EventBusPublisher`, `EventStatus`, `HostedScheduler` |
| `System.Events.IntegrationEvents` | `IIntegrationEvent`, `IEventBus`, `IInboxStore`, `IOutboxStore`, `IPendingIntegrationEvents`, `IScheduler`, `SchedulerOptions`, `InboxEventConsumerBehavior` |
| `System.Events.Data` | `IEventStore`, `EventStore<TDomain, TSnapshot>`, `InboxStore<T>`, `OutboxStore<T>`, `IEventConverter`, `EventConverterProvider`, `IDataEvent`, `DataEventDomain`, `DataEventInbox`, `DataEventOutbox`, `DataEventSnapshot` |
| `System.Events.Data.Scripts` | `IEventTableScriptProvider`, `SqlServerEventTableScripts`, `PostgreSqlEventTableScripts`, `SqliteEventTableScripts`, `EventTableScriptExporter` |
| `System.Events.DomainEvents` | `IDomainEvent`, `DomainEvent`, `ISnapshotEvent`, `SnapshotEvent`, `IEventStore`, `IEventSourcing`, `AppendRequest`, `AppendResult`, `EnvelopeResult`, `ReadStreamRequest` |
| `System.Events.Domain` | `IAggregate`, `Aggregate`, `IAggregateStore`, `AggregateStore<TAggregate>`, `IAggregateState`, `IAggregateStateContext`, `AggregateStateAbstract`, `AggregateStateContext<TState>`, `SnapshotOptions` |
| `Microsoft.Extensions.DependencyInjection` | `IEventExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
