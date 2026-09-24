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

// Register in DI
services.AddXEventConsumer<OrderSubmittedEvent, OrderSubmittedHandler>(factory: null);
```

---

## 📝 Event Sourcing

```csharp
using System.Events.Data;
using System.Events.DomainEvents;

// IEventStore is registered by AddXAllEventStores (resolve it from the container: subscriptions need it).

// Append events to a stream (-1: the stream must not exist yet; null: after whatever is there)
AppendResult result = await store.AppendToStreamAsync(new AppendRequest
{
    StreamId = streamId,
    Events = [new OrderCreatedEvent { ... }, new ItemAddedEvent { ... }],
    ExpectedVersion = -1
}, ct); // a stale expected version throws StreamConcurrencyException

// Read a stream (FromVersion is exclusive: -1 reads from the start)
await foreach (EnvelopeResult envelope in store.ReadStreamAsync(
    new ReadStreamRequest { StreamId = streamId, FromVersion = -1, MaxCount = 100 }, ct))
{
    Process(envelope.Event);
}

// Subscribe: polls through its own scope; dispose to stop
await using IAsyncDisposable subscription = store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
{
    FromPosition = checkpoint,
    OnEvent = @event => ProjectAsync(@event),
    OnError = exception => ReportAsync(exception),   // otherwise rethrown on dispose
    GapTimeout = TimeSpan.FromSeconds(10)            // waits for transactions committed late
}, ct);
```

### Snapshots

```csharp
// An aggregate opts in by being an IOriginator<TMemento>. The store takes a snapshot each time an append
// crosses a multiple of SnapshotOptions.SnapshotFrequency, and restores the aggregate from the latest one
// (identity and version included) before reading the events after it.
[MementoName("Ordering.Order.v1")]            // stable persisted name; defaults to the type name
public sealed record OrderMemento(decimal Total, int Lines) : IMemento;

public sealed class Order : Aggregate, IAggregateFactory<Order>, IOriginator<OrderMemento>
{
    public OrderMemento Save() => new(Total, Lines);
    public void Restore(OrderMemento memento) => (Total, Lines) = (memento.Total, memento.Lines);
    // ...
}

// Register the memento types with the event types:
services.AddXEventTypes(typeof(Order).Assembly);
```

Aggregates that are not originators never look a snapshot up. A snapshot that cannot be read — written
before 10.1, or whose memento type no longer resolves — is ignored: the aggregate is rebuilt from its
events and the next snapshot replaces it.

### Supported databases (built-in SQL scripts)

| Database | Script Provider | Tables |
|----------|----------------|--------|
| SQL Server | `SqlServerEventTableScripts` | EventDomain, EventInbox, EventOutbox, EventSnapshot |
| PostgreSQL | `PostgreSqlEventTableScripts` | EventDomain, EventInbox, EventOutbox, EventSnapshot |
| SQLite | `SqliteEventTableScripts` | EventDomain, EventInbox, EventOutbox, EventSnapshot |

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
// Outbox — reliable delivery of integration events (IOutboxStore is registered by AddXAllEventStores)
await outbox.EnqueueAsync([new OrderSubmittedIntegrationEvent(order)], ct);

// Claiming counts an attempt; the claim fences what follows against a worker whose lease expired.
OutboxClaim claim = await outbox.ClaimAsync(maxEvents: 10, visibilityTimeout: TimeSpan.FromMinutes(5),
    maxAttempts: 5, ct);
await outbox.CompleteAsync(claim.Events.Select(e => new CompletedOutboxEvent(e.EventId) { ClaimId = claim.ClaimId }), ct);
// or FailAsync (schedules a retry) / ReleaseAsync (hands back unprocessed, the attempt is given back)

// Inbox — idempotent event consumption
InboxReceiveResult received = await inbox.ReceiveAsync(integrationEvent, consumer: "OrderHandler",
    visibilityTimeout: TimeSpan.FromMinutes(5), ct);
// ACCEPTED (process it, then complete or fail with received.ClaimId), DUPLICATE (already processed),
// or PROCESSING (held by another worker or waiting for its retry: deliver it again later)
```

### Inbox Consumer Decorator

```csharp
public sealed class OrderSubmittedHandler :
    IEventConsumer<OrderSubmittedIntegrationEvent>, IInboxConsumer
{
    public string Consumer => "OrderHandler";
    public async Task ConsumeAsync(OrderSubmittedIntegrationEvent @event, CancellationToken ct) { }
}

// Register with inbox idempotency
services.AddXEventConsumer<OrderSubmittedIntegrationEvent, OrderSubmittedHandler>(factory: null);
services.AddXEventConsumerInboxBehavior();
```

---

## ⏰ Background Scheduler

```csharp
// The HostedScheduler runs as a background service, claiming and processing
// integration events with configurable concurrency and circuit breaker.
// Events sharing an OrderingKey (by default, the stream of the domain event) are delivered strictly in
// outbox order: an event waits while an earlier one of its key is pending, in progress or waiting for its
// retry. An event that exhausted its attempts stops holding its key back and stays failed for inspection.
// A delivery deferred by a consumer's inbox, or interrupted by shutdown, is handed back without spending
// an attempt.

builder.Services.Configure<SchedulerOptions>(options =>
{
    options.BatchSize = 20;
    options.MaxConcurrentProcessors = 4;
    options.SchedulerFrequency = 5000;          // ms
    options.EventProcessingTimeout = 30000;     // ms, per event
    options.ClaimTimeoutMs = 300000;            // must exceed EventProcessingTimeout
    options.DeferredRetryDelayMs = 5000;
    options.CircuitBreakerFailureThreshold = 10;
    options.CircuitBreakerTimeoutMs = 30000;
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

For explicit consumers use `AddXEventConsumer<TEvent, TConsumer>(factory: null)`. `AddXEventConsumers(assemblies)` discovers sealed consumers through reflection. Call `AddXEventConsumerInboxBehavior()` after consumer registrations to wrap integration consumers that implement `IInboxConsumer` with inbox idempotency.

| Method | Purpose |
|---|---|
| `AddXEventContextAccessor` | Registers correlation/causation context access |
| `AddXEventPublisher` | Registers the in-process publisher, subscriber, and consumer registry |
| `AddXEventConsumer<TEvent, TConsumer>` | Registers one event consumer and its wrapper |
| `AddXEventConsumers(assemblies)` | Reflection-scans sealed consumers |
| `AddXAllEventStores` | Registers ADO.NET event, inbox, and outbox stores |
| `AddXAggregateStore<TAggregate>` | Registers an aggregate store |
| `AddXHostedScheduler` | Starts the hosted integration-event scheduler |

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
