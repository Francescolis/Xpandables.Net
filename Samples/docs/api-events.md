# Xpandables.Events (System.Events) — API cheat sheet for a Native AOT minimal API on PostgreSQL

Sources: `System.Events/**` (signatures copied), `System.Events/README.md`, `System.Events.Tests` (esp.
`AggregateStoreSqliteTests.cs`, `AggregateStateContextTests.cs`, `PublishingBehaviorTests.cs`),
`System.Events.IntegrationTests/Support/EventsFixture.cs` (the PostgreSQL wiring, Testcontainers `postgres:16-alpine`),
`AotProbe/Program.cs` (`ExerciseEventStoreSqliteAsync`, published with `PublishAot=true`).

Package `Xpandables.Events` (assembly `Xpandables.Events`, root namespace `System.Events`). Depends on
`Xpandables.Net` (`System`, `System.States`) and `Xpandables.Data` (`System.Data`), and flows the
`Xpandables.Generators` analyzer to the app (no extra reference needed when consuming the NuGet package; in-repo
projects add `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`).

## Namespaces

| Namespace | What you use from it |
|---|---|
| `System.Events` | `IEvent`, `EventBase`, `EventNameAttribute`, `EventNameAliasAttribute`, `EventTypeRegistry`, `EventSerializer`, `IEventUpcaster`, `IEventConsumer<T>`, `IEventPublisher`, `IEventSubscriber`, `EventPublisherSubscriber`, `EventRegistryMode`, `EventStatus`, `HostedScheduler`, `EventStoreServiceKeys` |
| `System.Events.DomainEvents` | `IDomainEvent`, `DomainEvent`, `SnapshotEvent`, `IEventStore`, `AppendRequest`, `AppendResult`, `EnvelopeResult`, `ReadStreamRequest`, `EventStreamConcurrencyException`, `EventStreamDeletedException`, `IDomainEventEnricher` |
| `System.Events.Domain` | `Aggregate`, `IAggregate`, `IAggregateFactory<T>`, `CreateArgs`, `IAggregateStore<T>`, `AggregateStore<T>`, `AggregateStateContext<TState>`, `SnapshotOptions` |
| `System.Events.IntegrationEvents` | `IIntegrationEvent`, `IntegrationEvent`, `IntegrationEvent<TDomainEvent>`, `IPendingIntegrationEvents`, `IOutboxStore`, `IInboxStore`, `IInboxConsumer`, `InboxOptions`, `InboxEventDeferredException`, `IEventBus`, `IntegrationEventEnvelope`, `IIntegrationEventReceiver`, `ParkedOutboxEvent`, `SuspendedInboxEvent`, `DeferredOutboxEvent`, `ReleasedInboxEvent`, `EventRetentionOptions`, `EventRetentionService`, `IRetentionPurge`, `IScheduler`, `IHostedScheduler`, `IEventSchedulerTrigger`, `SchedulerOptions`, `SchedulerHealthCheck`, `SchedulerHealthOptions` |
| `System.Events.Integration` | `Scheduler` (the default `IScheduler`) |
| `System.Events.Data` | `EventStore<TDomain,TSnapshot>`, `OutboxStore<T>`, `InboxStore<T>`, `DataEventDomain/Snapshot/Outbox/Inbox`, `JsonEventConverter<,>` |
| `System.Events.Data.Scripts` | `IEventTableScriptProvider`, `EventTableScriptProviders`, `PostgreSqlEventTableScripts`, `EventTableScriptExporter` |
| `System.Events.Generated` | generated `{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers()` |
| `Microsoft.Extensions.DependencyInjection` | all `AddX...` (class `IEventExtensions`), `AddXData`/`DataBuilder`, generated `AddX{Assembly}CacheTypes()` (each project its own) |
| `System` (Xpandables.Net) | `IJsonSerializerContext`, `DefaultJsonSerializerContext`, `ICacheTypeResolver`, `CacheTypeResolver`, `CacheTypeAttribute`, `RequestScopeAccessor` |
| `System.States` (Xpandables.Net) | `State<TContext>`, `IState`, `IOriginator`, `IMemento` |
| `System.Data` (Xpandables.Data) | `SqlDialect` (enum: `SqlDialect.PostgreSql`), `IDataUnitOfWork`, `IDataTransaction` |

---

## 1. Events

### Base types (copied)

```csharp
// System.Events
public interface IEvent
{
    DateTime OccurredOn { get; init; }
    Guid EventId { get; init; }
    string? CausationId { get; init; }
    string? CorrelationId { get; init; }
    bool TryGetCausationGuidId(out Guid causationId) => Guid.TryParse(CausationId, out causationId);
    bool TryGetCorrelationGuidId(out Guid correlationId) => Guid.TryParse(CorrelationId, out correlationId);
}
public abstract record EventBase : IEvent
{
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
    public Guid EventId { get; init; } = Guid.CreateVersion7();
    public string? CausationId { get; init; }
    public string? CorrelationId { get; init; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class EventNameAttribute(string name) : Attribute { public string Name { get; } public int Version { get; set; } }   // blank -> ArgumentException; Version >= 1 (default 1)
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = true)]
public sealed class EventNameAliasAttribute(string name) : Attribute { public string Name { get; } }   // a former name, read back as this type

// System.Events.DomainEvents
public abstract record DomainEvent : EventBase, IDomainEvent
{
    public required Guid StreamId { get; init; }          // REQUIRED member: every object initializer must set it
    public string StreamName { get; init; } = string.Empty;
    public long StreamVersion { get; init; }
    [JsonConverter(typeof(DomainEventMetaDataJsonStringConverter))]
    public IReadOnlyDictionary<string, object?> Metadata { get; init; } = ReadOnlyDictionary<string, object?>.Empty;
    public virtual IDomainEvent WithStreamVersion(long streamVersion);
    public virtual IDomainEvent WithStreamId(Guid streamId);
    public virtual IDomainEvent WithStreamName(string streamName);
    public virtual IDomainEvent WithStream(Guid streamId, string streamName, long streamVersion);
    public virtual IDomainEvent WithCausation(string causationId);
    public virtual IDomainEvent WithCorrelation(string correlationId);
    public virtual IDomainEvent WithMetadata(string key, object? value);   // JSON primitives only
}

// System.Events.IntegrationEvents
public abstract record IntegrationEvent : EventBase, IIntegrationEvent
{
    public virtual IIntegrationEvent WithCausation(string causationId);
    public virtual IIntegrationEvent WithCorrelation(string correlationId);
}
public abstract record IntegrationEvent<TDomainEvent> : IntegrationEvent, IIntegrationEvent<TDomainEvent>
    where TDomainEvent : notnull, IDomainEvent
{
    public TDomainEvent DomainEvent { get; init; }
    protected IntegrationEvent(TDomainEvent domainEvent);
}
```

The persisted name is the `[EventName]` value, else the simple type name, stored with the `Version` (1 by default). It is
the wire contract (stores read events back by it, or by a former name kept in `[EventNameAlias]`) — declare it on every
persisted event. The names come from the generated `EventTypeRegistry` (`AddX{Assembly}CacheTypes()` of each project); a row stored at an
older version is upcast by the `IEventUpcaster`s registered with `AddXEventUpcaster<T>()`. Two event types with the same
name: build error `XCT001`.

### Examples (README / tests)

```csharp
using System.Events;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

[EventName("Ordering.OrderCreated.v1")]
public sealed record OrderCreatedEvent : DomainEvent
{
    public required string OrderNumber { get; init; }
    public decimal Amount { get; init; }
}

public sealed record ItemAddedEvent : DomainEvent { public required decimal Price { get; init; } }

// Integration event (outbox/inbox/bus). Positional records are fine.
public sealed record OrderSubmittedIntegrationEvent(Guid OrderId, decimal Total) : IntegrationEvent;

// Integration event carrying its domain event (PublishingBehaviorTests.WrappedCounted); the enricher copies its ids.
public sealed record WrappedCounted : IntegrationEvent<ProbeCounted>
{
    public WrappedCounted(ProbeCounted domainEvent) : base(domainEvent) { }
}

// In-process-only event (never persisted): derive from EventBase.
public sealed record OrderSubmittedEvent : EventBase { public required Guid OrderId { get; init; } }
```

---

## 2. Event-sourced aggregate

### Aggregate base (copied, `System.Events.Domain`)

```csharp
public abstract class Aggregate : IAggregate
{
    protected Aggregate() { }
    public Guid StreamId { get; protected set; } = Guid.Empty;
    public virtual string StreamName => GetType().Name;
    public long StreamVersion { get; protected set; } = -1;        // last event, uncommitted included
    public int BusinessVersion { get; protected set; } = 1;
    public bool IsEmpty => StreamId == Guid.Empty;
    public long ExpectedStreamVersion => _persistedVersion;        // what the store appends against
    public IReadOnlyCollection<IDomainEvent> GetUncommittedEvents();
    public IReadOnlyCollection<IDomainEvent> DequeueUncommittedEvents();
    public void LoadFromHistory(IEnumerable<IDomainEvent> events);
    public void LoadFromHistory(IDomainEvent @event);
    public void MarkEventsAsCommitted();
    public void AppendEvent(IDomainEvent @event);                  // == AppendVersioningEvent
    public void AppendVersioningEvent(IDomainEvent @event);
    public void AppendVersioningEvent<TEvent>(Func<long, TEvent> eventFactory) where TEvent : notnull, IDomainEvent;
    protected void On<TEvent>(Action<TEvent> handler) where TEvent : notnull, IDomainEvent;
    protected virtual void UpdateBusinessVersionFromEvent(IDomainEvent @event);
    protected virtual bool IsSignificantBusinessEvent(IDomainEvent @event) => false;
}

// Factory: the store needs a static Create (no reflection).
public record CreateArgs { public static readonly CreateArgs Empty = new(); }
public interface IAggregateFactory<TAggregate> : IAggregateFactory
    where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
{
    static new abstract TAggregate Create(CreateArgs args);
}
```

There is no `Apply`/`Mutate`/`Push` to call: you call `AppendEvent(...)`; it stamps id/name/next version and runs
the `On<T>` handler (private `Apply`); replay (`LoadFromHistory`) runs the same handlers (private `Mutate`).

Rules (README "Aggregate rules", verified in `Aggregate.cs`):
- Register handlers in the constructor with `On<TEvent>(Action<TEvent>)`, keyed by **exact** event type; a second
  `On` for the same type is ignored; an event without a handler throws `InvalidOperationException`.
- **StreamId assignment**: the first event must carry a non-empty `StreamId` (else `InvalidOperationException`
  "Aggregate is not initialized..."); the aggregate takes it as its `StreamId`. Later events may pass
  `StreamId = StreamId` (or `Guid.Empty`; `required` still forces you to write it). An event of another stream throws `ArgumentException`.
- Versions start at 0 (`StreamVersion` is -1 on a new aggregate). A handler that throws rolls back its event.
- Appends from inside a handler are ignored while replaying (history already has them).
- Events with a duplicate `EventId` among the uncommitted ones are ignored.

### Example (README, matches `SnapshotCounter` in `AggregateStoreSqliteTests`)

```csharp
using System.Events.Domain;
using System.Events.DomainEvents;
using System.States;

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
        aggregate.AppendEvent(new OrderCreatedEvent { StreamId = id, OrderNumber = orderNumber, Amount = amount });
        return aggregate;
    }

    public void AddItem(decimal price) => AppendEvent(new ItemAddedEvent { StreamId = StreamId, Price = price });

    // IOriginator (optional): enables snapshots. Restore only rebuilds state; the store sets id/versions itself.
    public IMemento Save() => new OrderMemento(OrderNumber, TotalAmount);
    public void Restore(IMemento memento)
    {
        var state = (OrderMemento)memento;
        (OrderNumber, TotalAmount) = (state.OrderNumber, state.TotalAmount);
    }
}

[CacheType("Orders.OrderMemento")]                 // System.CacheTypeAttribute: the name the snapshot is stored under
public sealed record OrderMemento(string? OrderNumber, decimal TotalAmount) : IMemento;
```

### State machine aggregate: `AggregateStateContext<TState>` (copied)

```csharp
public abstract class AggregateStateContext<TState> : Aggregate, IStateContext<TState>
    where TState : class, IState
{
    protected AggregateStateContext(TState initialState);       // initial state: no hook, no event
    public TState CurrentState { get; }                          // thread-safe
    public event EventHandler<StateTransitionEventArgs>? StateTransitioning;   // throwing vetoes
    public event EventHandler<StateTransitionEventArgs>? StateTransitioned;
    public void TransitionToState(TState state);                 // InvalidOperationException if CanTransitionTo refuses / raced
    protected virtual bool CanTransitionTo(TState newState) => true;
    protected virtual void OnStateTransitioning(TState? currentState, TState newState) { }
    protected virtual void OnStateTransitioned(TState? previousState, TState currentState) { }
}

// System.States
public abstract class State<TStateContext> : State, IState<TStateContext> where TStateContext : class, IStateContext
{
    protected TStateContext Context { get; }
    protected virtual void OnEnteringStateContext(TStateContext context) { }
    protected virtual void OnExitingStateContext(TStateContext context) { }
}
```

Example (README + `AggregateStateContextTests`; add `IAggregateFactory<T>` to persist it with the store):

```csharp
public abstract class OrderState : State<OrderStateContext>;
public sealed class DraftState : OrderState;
public sealed class SubmittedState : OrderState;

public sealed class OrderStateContext() : AggregateStateContext<OrderState>(new DraftState()),
    IAggregateFactory<OrderStateContext>
{
    public static OrderStateContext Create(CreateArgs args) => new();
    public void Submit() => TransitionToState(new SubmittedState());
    protected override bool CanTransitionTo(OrderState newState) => CurrentState is DraftState;
}
```

The current state is NOT persisted by itself: drive transitions from `On<T>` handlers (so replay rebuilds it), e.g.
`On<OrderSubmitted>(_ => TransitionToState(new SubmittedState()));` with `Submit()` doing
`AppendEvent(new OrderSubmitted { StreamId = StreamId })`. If the aggregate is also an `IOriginator`, the memento must
carry the state and `Restore` must re-establish it. (No repo test combines a state context with the store — this is
derived from `AggregateStore.cs`/`Aggregate.cs`.)

---

## 3. Loading and saving: `IAggregateStore<TAggregate>` (copied)

```csharp
public interface IAggregateStore<TAggregate> : IAggregateStore
    where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
{
    Task<AppendResult> AppendAsync(TAggregate aggregate, CancellationToken cancellationToken = default);
    Task<AppendResult> AppendAsync(TAggregate aggregate, IEnumerable<IIntegrationEvent> integrationEvents, CancellationToken cancellationToken = default);
    new Task<TAggregate> ReadAsync(Guid streamId, CancellationToken cancellationToken = default);
}

public readonly record struct AppendResult
{
    public static readonly AppendResult Empty;     // EventIds = [], First = 0, Last = -1
    public readonly required IReadOnlyCollection<Guid> EventIds { get; init; }
    public readonly long FirstAssignedStreamVersion { get; init; }
    public readonly long LastAssignedStreamVersion { get; init; }
}
```

Implementation `AggregateStore<TAggregate>` (sealed) constructor — what DI must supply:

```csharp
public sealed partial class AggregateStore<TAggregate>(
    IEventStore eventStore,
    IDomainEventEnricher eventEnricher,
    IOptions<SnapshotOptions> options,
    IOutboxStore outboxStore,
    IEventPublisher publisher,
    [FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork unitOfWork,
    IPendingIntegrationEvents pendingIntegrationEvents,
    IEventSchedulerTrigger schedulerTrigger,
    IServiceProvider? serviceProvider = null,
    ILogger<AggregateStore<TAggregate>>? logger = null) : IAggregateStore<TAggregate>
```

Usage (README):

```csharp
IAggregateStore<OrderAggregate> store = sp.GetRequiredService<IAggregateStore<OrderAggregate>>();   // scoped
var order = OrderAggregate.Open(Guid.CreateVersion7(), "ORD-001", 100m);
order.AddItem(25m);
await store.AppendAsync(order, integrationEvents: [new OrderSubmittedIntegrationEvent(order.StreamId, order.TotalAmount)], ct);
order = await store.ReadAsync(order.StreamId, ct);
```

`AppendAsync` sequence (one transaction of the events unit of work, `AggregateStore.cs`):
1. drain `IPendingIntegrationEvents` (queued before the call); nothing at all to write -> `AppendResult.Empty`;
2. enrich uncommitted events (`IDomainEventEnricher`), `BeginTransactionAsync`;
3. `IEventStore.AppendToStreamAsync` with `ExpectedVersion = aggregate.ExpectedStreamVersion`;
4. snapshot if due; 5. publish each domain event through `IEventPublisher` (domain consumers run **inside** the transaction, in the store's scope);
6. enqueue `integrationEvents` + carried + whatever consumers added to `IPendingIntegrationEvents` into the outbox;
7. commit -> `aggregate.MarkEventsAsCommitted()` -> `IEventSchedulerTrigger.Signal()` after commit (if outbox rows).
Any failure rolls back and rethrows; the aggregate keeps its uncommitted events (retry `AppendAsync` resends).
If the caller already opened a transaction on the same unit of work, the append joins it (signal fires after the outer commit).

`ReadAsync`: `Guid.Empty` -> `ArgumentOutOfRangeException`; **missing (or soft-deleted) stream ->
`System.ComponentModel.DataAnnotations.ValidationException`** ("The Order Aggregate was not found.") — map it to 404.

### Optimistic concurrency

```csharp
public sealed class EventStreamConcurrencyException : InvalidOperationException   // System.Events.DomainEvents
{
    public EventStreamConcurrencyException(Guid streamId, long expectedVersion, long? actualVersion, Exception? innerException = null);
    public Guid StreamId { get; }
    public long ExpectedVersion { get; }
    public long? ActualVersion { get; }   // null under REPEATABLE READ/SERIALIZABLE or after a DB rollback
}
```

Raised on a stale `ExpectedVersion` and when the unique `(StreamId, StreamVersion)` index rejects a racing writer
(verified on PostgreSQL in `PostgreSqlDeliveryTests.ConcurrentAppenders_OneWins_OneGetsTheConcurrencyException`).
Appending to a soft-deleted stream throws `EventStreamDeletedException`.

```csharp
try { await aggregateStore.AppendAsync(order, ct); }
catch (EventStreamConcurrencyException) { order = await aggregateStore.ReadAsync(order.StreamId, ct); /* re-apply command */ }
```

### Snapshots (no separate snapshot store: `IEventStore` writes them to the `EventSnapshot` table)

```csharp
public sealed record SnapshotOptions          // System.Events.Domain
{
    public bool IsSnapshotEnabled { get; set; } = true;
    public long SnapshotFrequency { get; set; } = 50;   // <= 0 disables
}
builder.Services.Configure<SnapshotOptions>(o => o.SnapshotFrequency = 100);   // every 100 events
```

Snapshots apply only when `TAggregate : IOriginator`. Taken in the append's transaction whenever the append crosses a
multiple of `SnapshotFrequency` (`(expected+1)/f != (StreamVersion+1)/f`). `ReadAsync` loads the newest snapshot,
calls `Restore`, sets id/versions, replays the tail. The memento must be resolvable by name (`[CacheType]` +
`AddX{Assembly}CacheTypes()` of its project) and be in the JSON context, else `InvalidOperationException` on read.
Low-level: `IEventStore.AppendSnapshotAsync(ISnapshotEvent, ct)` / `GetLatestSnapshotAsync(Guid ownerId, ct)`.

### Raw event store (if you skip aggregates) — `IEventStore` (copied)

```csharp
Task<AppendResult> AppendToStreamAsync(AppendRequest request, CancellationToken cancellationToken = default);
IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(ReadStreamRequest request, CancellationToken cancellationToken = default);
IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(ReadAllStreamsRequest request, CancellationToken cancellationToken = default);
Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default);   // -1 if none
Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default);
Task DeleteStreamAsync(DeleteStreamRequest request, CancellationToken cancellationToken = default);
Task TruncateStreamAsync(TruncateStreamRequest request, CancellationToken cancellationToken = default);
IAsyncDisposable SubscribeToStream(SubscribeToStreamRequest request, CancellationToken cancellationToken = default);
IAsyncDisposable SubscribeToAllStreams(SubscribeToAllStreamsRequest request, CancellationToken cancellationToken = default);
Task<EnvelopeResult?> GetLatestSnapshotAsync(Guid ownerId, CancellationToken cancellationToken = default);
Task AppendSnapshotAsync(ISnapshotEvent @event, CancellationToken cancellationToken = default);

public readonly record struct AppendRequest
{
    public readonly required Guid StreamId { get; init; }
    public readonly required IEnumerable<IEvent> Events { get; init; }
    public readonly long? ExpectedVersion { get; init; }   // -1 = new stream; null = no check
}
```

AotProbe (Native AOT, SQLite) usage:

```csharp
await events.AppendToStreamAsync(new AppendRequest
{
    StreamId = id,
    Events = [new ProbeDeposited { StreamId = id, Amount = 1m }, new ProbeDeposited { StreamId = id, Amount = 2m }],
});
long head = await events.GetStreamVersionAsync(id);   // 1
await foreach (EnvelopeResult envelope in events.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = 0, MaxCount = 0 }))
    total += ((ProbeDeposited)envelope.Event).Amount;
```

---

## 4. Consumers and pending integration events

```csharp
public interface IEventConsumer<in TEvent> where TEvent : class, IEvent      // System.Events
{
    Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default);
}

public interface IPendingIntegrationEvents                                   // System.Events.IntegrationEvents
{
    void Add(IIntegrationEvent @event);
    void AddRange(IEnumerable<IIntegrationEvent> events);
    IReadOnlyCollection<IIntegrationEvent> Snapshot();
    IEnumerable<IIntegrationEvent> Drain();
}

public interface IInboxConsumer { string Consumer { get; } }               // System.Events.IntegrationEvents
```

- **Domain event consumers run inside the append's transaction** (published between the event insert and the
  outbox insert, before commit). A consumer that throws rolls the whole append back and the exception propagates
  out of `AppendAsync`. Consumers resolve from the store's scope (it opens `RequestScopeAccessor.BeginScope(sp)` when
  no ambient scope exists), so a scoped `IPendingIntegrationEvents` injected into the consumer is the same instance
  the store drains -> its integration events land in the outbox **in the same transaction**.
- Consumers are transient. Dispatch order: exact type, then base types, then interfaces; one after another.

Example (test `PendingAddingConsumer`, `Append_ConsumerAddsPendingIntegrationEvent_LandsInThisOutbox`):

```csharp
public sealed class OrderCreatedConsumer(IPendingIntegrationEvents pending) : IEventConsumer<OrderCreatedEvent>
{
    public Task ConsumeAsync(OrderCreatedEvent @event, CancellationToken cancellationToken = default)
    {
        pending.Add(new OrderSubmittedIntegrationEvent(@event.StreamId, @event.Amount));
        return Task.CompletedTask;
    }
}
```

You can also queue before calling the store: `pending.Add(...)` in the endpoint then `store.AppendAsync(aggregate)` —
or pass them as the `integrationEvents` argument (an append with only integration events is allowed).

Integration-event consumer with inbox idempotency (README):

```csharp
public sealed class OrderSubmittedHandler : IEventConsumer<OrderSubmittedIntegrationEvent>, IInboxConsumer
{
    public string Consumer => "OrderHandler";                 // blank -> full type name
    public Task ConsumeAsync(OrderSubmittedIntegrationEvent @event, CancellationToken ct) => Task.CompletedTask;
}
```

Registration:

```csharp
using System.Events.Generated;
services.AddXMyAppEventConsumers();   // generated: every IEventConsumer<T> of assembly "MyApp" (dots removed, segments capitalized: "My.App" -> AddXMyAppEventConsumers)
// by hand (signatures copied):
public static IServiceCollection AddXEventConsumer<TEvent, TEventConsumer>(this IServiceCollection services, Func<IServiceProvider, TEventConsumer>? factory)
    where TEvent : class, IEvent where TEventConsumer : class, IEventConsumer<TEvent>;
public static IServiceCollection AddXIntegrationEventConsumer<TEvent, TEventConsumer>(this IServiceCollection services, Func<IServiceProvider, TEventConsumer>? factory = null)
    where TEvent : class, IIntegrationEvent where TEventConsumer : class, IEventConsumer<TEvent>;
services.AddXEventConsumer<OrderCreatedEvent, OrderCreatedConsumer>(factory: null);   // factory is NOT optional: pass null
```

Every consumer of an integration event runs through the inbox: the generated method uses `AddXIntegrationEventConsumer`
(wrapped in `InboxEventConsumerBehavior<TEvent, TConsumer>`; inbox name = `IInboxConsumer.Consumer`, else
`"{consumer type} -> {event type}"` by `Type.ToString()`), and `AddXEventConsumer` routes a consumer of an integration
event there too (a concrete consumer type only); a consumer of a domain event is registered directly. The behavior:
`ACCEPTED` -> run + complete; `DUPLICATE` -> return silently; `PROCESSING`/`ONERROR`/`SUSPENDED` -> throws
`InboxEventDeferredException` (`EventId`, `Consumer`, `Status`, `RetryAfter`); a consumer failure is recorded then
rethrown; a consumer cancelled through its token releases its receipt (no attempt counted). Register an `IInboxStore`.

---

## 5. DI registration for PostgreSQL (Native AOT minimal API)

Assembled from README "Getting Started" + `EventsFixture.PostgreSqlEventsFixture` + `AggregateStoreSqliteTests.Build`:

```csharp
using System.Data;                      // SqlDialect
using System.Events.Data.Scripts;
using System.Events.Domain;
using System.Events.Generated;          // AddX{Assembly}EventConsumers
using System.Events.IntegrationEvents;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;

var builder = WebApplication.CreateSlimBuilder(args);
string cs = builder.Configuration.GetConnectionString("Events")!;
NpgsqlDataSource dataSource = NpgsqlDataSource.Create(cs);          // not disposed by the library
builder.Services.AddSingleton(dataSource);

// Xpandables.Data (provides the scoped IDataUnitOfWork the stores share). Either:
builder.Services.AddXData(data => data.UseDataSource(dataSource, SqlDialect.PostgreSql));   // EventsFixture
// or (README): DbProviderFactories.RegisterFactory("Npgsql", NpgsqlFactory.Instance); AddXData(d => d.UsePostgreSql(cs));

// JSON for every persisted event + memento (source-generated)
builder.Services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
    new JsonSerializerOptions { TypeInfoResolver = EventsJsonContext.Default }));
// Event-name -> Type registry (generated, internal, per assembly)
builder.Services.AddXSocialApiCacheTypes();

builder.Services
    .AddXEventContextAccessor()          // ICorrelationContextAccessor (singleton)
    .AddXDomainEventEnricher()           // needed by AggregateStore
    .AddXIntegrationEventEnricher()      // needed by OutboxStore
    .AddXEventPublisher()                // EventPublisherSubscriber (singleton) as IEventPublisher + IEventSubscriber + static registry
    .AddXMyAppEventConsumers()           // generated
    .AddXEventConverterProvider()
    .AddXEventConverters()               // domain, snapshot, outbox, inbox converters
    .AddXAllEventStores()                // IEventStore + IOutboxStore + IInboxStore (scoped) + events unit of work
    .AddXPendingIntegrationEvents()
    .AddXAggregateStore<OrderAggregate>()   // closed, AOT-safe; repeat per aggregate
    .AddXScheduler()                     // IScheduler = System.Events.Integration.Scheduler (singleton)
    .AddXHostedScheduler()               // HostedScheduler BackgroundService + IEventSchedulerTrigger
    .AddXSchedulerHealthCheck();         // name "scheduler"

builder.Services.Configure<SnapshotOptions>(o => o.SnapshotFrequency = 100);
builder.Services.Configure<SchedulerOptions>(o => { o.SchedulerFrequency = 1_000; o.BatchSize = 100; o.MaxConcurrentProcessors = 4; });
builder.Services.Configure<InboxOptions>(o => { o.MaxAttempts = 5; o.Lease = TimeSpan.FromMinutes(2); });

var app = builder.Build();
await using (NpgsqlConnection c = await dataSource.OpenConnectionAsync())
await using (NpgsqlCommand cmd = c.CreateCommand())
{
    cmd.CommandText = EventTableScriptProviders.PostgreSql.GetCreateAllTablesScript();   // idempotent (IF NOT EXISTS)
    await cmd.ExecuteNonQueryAsync();
}
app.MapHealthChecks("/health");

[JsonSerializable(typeof(OrderCreatedEvent))]
[JsonSerializable(typeof(ItemAddedEvent))]
[JsonSerializable(typeof(OrderSubmittedIntegrationEvent))]
[JsonSerializable(typeof(OrderMemento))]
internal sealed partial class EventsJsonContext : JsonSerializerContext;
```

### Extension signatures (copied from `DependencyInjection/IEventExtensions.cs`, class `IEventExtensions`)

```csharp
AddXEventContextAccessor(this IServiceCollection services)
AddXDomainEventEnricher(this IServiceCollection services)                 // + <TDomainEventEnricher>
AddXIntegrationEventEnricher(this IServiceCollection services)            // + <TIntegrationEventEnricher>
AddXEventPublisher(this IServiceCollection services, EventRegistryMode registryMode = EventRegistryMode.Default, ServiceLifetime lifetime = ServiceLifetime.Singleton)
AddXEventPublisher<TEventPublisher>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Singleton)
AddXEventSubscriber(this IServiceCollection services)                     // + <TEventSubscriber>(lifetime)
AddXEventConsumer<TEvent, TEventConsumer>(this IServiceCollection services, Func<IServiceProvider, TEventConsumer>? factory)
AddXIntegrationEventConsumer<TEvent, TEventConsumer>(this IServiceCollection services, Func<IServiceProvider, TEventConsumer>? factory = null)
AddXEventConsumerWrapper<TEvent>(this IServiceCollection services)
AddXEventBus<TEventBus>(this IServiceCollection services) where TEventBus : class, IEventBus
AddXIntegrationEventReceiver(this IServiceCollection services)
AddXEventRetention(this IServiceCollection services, Action<EventRetentionOptions>? configure = null)   // hosted EventRetentionService + built-in IRetentionPurge
AddXEventConverterProvider(this IServiceCollection services)              // + <TEventConverterProvider>
AddXEventConverters(this IServiceCollection services)
AddXEventConverter<TDataEvent, TEvent, TEventConverter>(this IServiceCollection services)
AddXEventStore(this IServiceCollection services)                          // EventStore<DataEventDomain, DataEventSnapshot>; + <TEventStore>
AddXOutboxStore(this IServiceCollection services)                         // OutboxStore<DataEventOutbox>; + <TOutboxStore>
AddXInboxStore(this IServiceCollection services)                          // InboxStore<DataEventInbox>; + <TInboxStore>
AddXAllEventStores(this IServiceCollection services)
AddXEventUnitOfWork(this IServiceCollection services, Func<IServiceProvider, IDataUnitOfWork>? factory = null)
AddXPendingIntegrationEvents(this IServiceCollection services)
AddXAggregateStore<TAggregate>(this IServiceCollection services) where TAggregate : class, IAggregate, IAggregateFactory<TAggregate>
AddXAggregateStore(this IServiceCollection services)                      // open generic AggregateStore<>
AddXAggregateStore(this IServiceCollection services, Type aggregateStoreType)
AddXScheduler(this IServiceCollection services)                           // + <TScheduler>
AddXHostedScheduler(this IServiceCollection services)                     // + <THostedScheduler>
AddXSchedulerHealthCheck(this IServiceCollection services, string name = "scheduler", HealthStatus? failureStatus = null, params IEnumerable<string> tags)
```

### Scheduler (outbox delivery) — `SchedulerOptions` (copied)

```csharp
public sealed record SchedulerOptions
{
    public bool IsEventSchedulerEnabled { get; set; } = true;
    [Range(1, 100)]          public uint MaxSchedulerRetries { get; set; } = 5;           // attempts before parking
    [Range(1000, 300000)]    public uint SchedulerFrequency { get; set; } = 15000;        // polling period, ms
    public const int MaxBatchSize = 1000;
    [Range(1, MaxBatchSize)] public ushort BatchSize { get; set; } = 100;
    public TimeSpan? ClaimLease { get; set; }                                             // <= 0 throws
    public TimeSpan EventRetryBaseDelay { get; set; } = TimeSpan.FromSeconds(20);
    public TimeSpan EventRetryMaxDelay { get; set; } = TimeSpan.FromMinutes(10);
    [Range(1, 50)]           public int MaxConcurrentProcessors { get; set; } = Environment.ProcessorCount;
    [Range(1000, 300000)]    public uint EventProcessingTimeout { get; set; } = 30000;    // ms per event
    [Range(1, 100)]          public int CircuitBreakerFailureThreshold { get; set; } = 10;
    [Range(5000, 600000)]    public uint CircuitBreakerTimeoutMs { get; set; } = 60000;
    [Range(100, 10000)]      public uint BackoffBaseDelayMs { get; set; } = 1000;
    [Range(5000, 600000)]    public uint BackoffMaxDelayMs { get; set; } = 300000;
    public bool UseBackoffJitter { get; set; } = true;
    public bool EnableMetrics { get; set; } = true;
    public bool EnableHealthChecks { get; set; } = true;
    [Range(1, 100)]          public int UnhealthyAfterConsecutiveFailures { get; set; } = 3;
}
```

Flow: `HostedScheduler` loop -> `Scheduler` claims outbox rows (own scope) -> publishes each through the scope's
`IEventPublisher` (so in-process `IEventConsumer<TIntegrationEvent>`s, or the bus) -> completes in one call. The
aggregate store's `IEventSchedulerTrigger.Signal()` wakes the loop right after a commit, so latency is not bounded by
`SchedulerFrequency`. Ranges are only enforced if you call `AddOptions<SchedulerOptions>().ValidateDataAnnotations()`.
`Scheduler` ctor: `(IServiceScopeFactory, IOptionsMonitor<SchedulerOptions>, ILogger<Scheduler>, TimeProvider? = null)`.

Scheduled integration events: `IIntegrationEvent.NotBefore` (`DateTimeOffset?`, `init` on `IntegrationEvent`). The
outbox stores it in UTC in `NextAttemptOn`; `ClaimAsync` takes a PENDING row only once `NextAttemptOn` is null or
reached (index `(Status, NextAttemptOn, Sequence)`), so a waiting row never takes a batch slot. After a run that did not
fill its batch, `Scheduler` reads `IOutboxStore.GetNextDueOnAsync` (earliest waiting row, read after the consumers ran,
so a next occurrence written by the run is seen; default interface member returns null) into `Scheduler.NextDueOn`, and
`HostedScheduler` runs at that time when it comes before the next tick. A failing read logs event 1027 and leaves the
events to the next tick. Null, `default` or a past time = deliver on the next run. Cancel = the
consumer re-reads state and does nothing. Repeat = the consumer enqueues the next occurrence; register it with
`AddXIntegrationEventConsumer` + the events unit of work so a redelivered occurrence is a `DUPLICATE` and writes no second
next occurrence (tests: `ScheduledIntegrationEventTests`, `Append_ScheduledIntegrationEvent_IsNotClaimedBeforeItsTime`).

```csharp
public sealed record ShipmentDue(Guid OrderId) : IntegrationEvent;
await orders.AppendAsync(order, [new ShipmentDue(order.Id) { NotBefore = order.ShipOn }], ct);
```

### Bus / receiver

`IEventBus { Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default); }`.
In-repo implementations: none shipped (only test doubles). `IEventPublisher` publishes in process only
(`EventPublisherSubscriber`); `AddXEventBus<T>()` registers the bus for the outbox relay, never as `IEventPublisher`.
`IntegrationEventEnvelope` (`EventId`, `EventName`, `EventVersion`, `PartitionKey`, `CorrelationId`, `CausationId`,
`TraceParent`, `TraceState`, UTF-8 JSON `Payload`, `OccurredOn`) is the adapter's wire contract. The consuming process
hands each received message to `IIntegrationEventReceiver.ReceiveAsync(envelope, ct)` (`AddXIntegrationEventReceiver()`,
also registered by `AddXScheduler()`): it resolves the event by name and version and runs every consumer, each one even
when another failed; it throws `InboxEventDeferredException` when every consumer that did not complete deferred the event.

```csharp
services.AddXEventPublisher();          // in-process consumers
services.AddXEventBus<RabbitBus>();     // the relay publishes integration events to the bus
services.AddXIntegrationEventReceiver(); // the consuming side: broker messages -> consumers
```

### Inbox store (manual use)

```csharp
Task<InboxReceiveResult> ReceiveAsync(IIntegrationEvent @event, string consumer, TimeSpan? visibilityTimeout = default, CancellationToken cancellationToken = default);
Task CompleteAsync(CancellationToken cancellationToken, params CompletedInboxEvent[] events);   // token FIRST
Task FailAsync(CancellationToken cancellationToken, params FailedInboxEvent[] failures);
public sealed record InboxOptions { [Range(1, 1000)] public int MaxAttempts { get; set; } = 10; public TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(5); }
```

---

## 6. Database schema (PostgreSQL)

```csharp
public interface IEventTableScriptProvider        // System.Events.Data.Scripts
{
    string GetCreateAllTablesScript(string schema = "Event", string eventDomain = "EventDomain", string eventInbox = "EventInbox", string eventOutbox = "EventOutbox", string eventSnapshot = "EventSnapshot");
    string GetDropAllTablesScript(string schema = "Event", string eventDomain = "EventDomain", string eventInbox = "EventInbox", string eventOutbox = "EventOutbox", string eventSnapshot = "EventSnapshot");
}
public static class EventTableScriptProviders
{
    public static IEventTableScriptProvider SqlServer { get; }
    public static IEventTableScriptProvider PostgreSql { get; }   // new PostgreSqlEventTableScripts()
    public static IEventTableScriptProvider Sqlite { get; }
}
public static class EventTableScriptExporter
{
    public static void ExportScripts(IEventTableScriptProvider provider, string directory, string schema = "Event", ...);   // writes CreateEventTables.sql / DropEventTables.sql
}
```

The PostgreSQL script is one multi-statement string (Npgsql executes it in one command, as `EventsFixture` does):
`CREATE SCHEMA IF NOT EXISTS "Event"`, tables `"Event"."EventDomain"` (`KeyId UUID PK`, `StreamId`, `StreamVersion`,
`StreamName`, `Status`, `CausationId`, `CorrelationId`, `CreatedOn/UpdatedOn/DeletedOn TIMESTAMPTZ`, `EventName`,
`EventData TEXT`, `Sequence BIGSERIAL`), `"EventInbox"` (PK `KeyId, Consumer`, `AttemptCount`, `NextAttemptOn`,
`ClaimId`), `"EventOutbox"`, `"EventSnapshot"` (`OwnerId`, `StreamVersion`, `BusinessVersion`), plus
`UNIQUE ("StreamId","StreamVersion")` (the concurrency check relies on it) and claim/retry indexes. All `IF NOT EXISTS`.
Names are validated (`[A-Za-z0-9_]` only). Keep the defaults: the built-in `[DataRecord]` entities are mapped to
schema `Event` / these table names; other names need your own entities + converters + `AddXEventStore<T>()` etc.

---

## 7. AOT / JSON requirements

- **Serialization**: converters (`JsonEventConverter<TDataEvent,TEvent>`) write through `EventSerializer`, which calls
  `JsonSerializer.Serialize(value, _context.ResolveJsonTypeInfo(type))` on the registered `IJsonSerializerContext` — by
  **runtime type**. Every concrete domain event, integration event and memento type must
  be `[JsonSerializable]` in a source-generated `JsonSerializerContext` passed as `TypeInfoResolver`.
  `DefaultJsonSerializerContext` throws `InvalidOperationException` if `TypeInfoResolver` is null, and
  `ResolveJsonTypeInfo` throws `InvalidOperationException("No JsonTypeInfo registered for type ...")` for a missing type.
  To combine contexts: `TypeInfoResolver = JsonTypeInfoResolver.Combine(EventsJsonContext.Default, Other.Default)`.
  This is separate from ASP.NET's HTTP JSON (`ConfigureHttpJsonOptions`).
- **Reading back**: events are written and read by `EventSerializer` (`System.Events`, registered by
  `AddXEventConverters()`) through the `EventTypeRegistry`: written under their name and version, read back by their
  stored name or an `[EventNameAlias]`, and upcast from the stored version by the registered `IEventUpcaster`s
  (`AddXEventUpcaster<T>()`). `AddX{Assembly}CacheTypes()` is generated (public class `{Assembly}CacheTypeRegistrations`,
  namespace `Microsoft.Extensions.DependencyInjection`) for executables; it registers (`TryAddSingleton`) the
  `EventTypeRegistry` of every concrete, accessible, non-generic `IEvent` type (name = `[EventName]` else type name,
  `Version`, aliases) and an `ICacheTypeResolver` of the `[CacheType]` types, of the app and of referenced assemblies
  that reference Xpandables. `ICacheTypeResolver` (`System`) resolves only snapshot mementos (`[CacheType]`). A hand
  registration (tests) is
  `services.AddSingleton(new EventTypeRegistry([new EventTypeInfo(typeof(OrderPlaced), "Ordering.OrderPlaced", 1, [])]));`
  (`EventTypeInfo(Type type, string name, int version, IReadOnlyList<string> aliases)`).
- **Consumers**: generated `AddX{Assembly}EventConsumers()`; no scanning at run time.
- **Aggregate store**: prefer closed `AddXAggregateStore<TAggregate>()`; the open generic overloads leave MS.DI to close
  `AggregateStore<>` at run time. Aggregates construct via static abstract `Create(CreateArgs)` (no `Activator`).
- **Entities**: `DataEventDomain/Snapshot/Outbox/Inbox` are `[DataRecord]` with generated mapping; nothing to declare.
- AotProbe (`PublishAot=true`, `TrimmerSingleWarn=false`) passes with exactly: `AddXData`, `AddXAotProbeCacheTypes()`,
  `AddXEventUpcaster<ProbeRenamedFromVersionOne>()`, `IJsonSerializerContext`, `AddXEventContextAccessor`, `AddXEventConverterProvider`, `AddXEventConverters`, `AddXEventStore`
  — plus `services.AddOptions()` and an `ILogger<>` (it uses a bare `ServiceCollection`; a web host provides both).

---

## 8. Pitfalls

1. `DomainEvent.StreamId` is `required`: `new XEvent { StreamId = StreamId, ... }` even for follow-up events.
2. First event must have a non-empty `StreamId` (use `Guid.CreateVersion7()`), else `InvalidOperationException`.
3. `ReadAsync` of an unknown/soft-deleted id throws `System.ComponentModel.DataAnnotations.ValidationException`, not null.
4. Domain consumers run inside the append transaction: a slow or throwing consumer blocks/rolls back the write.
   Side effects that must survive go through `IPendingIntegrationEvents` -> outbox -> scheduler.
5. `AddXEventBus<T>()` does not make `IEventPublisher` publish to the bus: integration events reach other processes
   through the outbox (`IPendingIntegrationEvents`), and the consuming process hands broker messages to `IIntegrationEventReceiver`.
6. `AddXEventPublisher` called twice with different `EventRegistryMode`s throws `InvalidOperationException`.
7. `AddXEventConsumer<TEvent,TConsumer>(factory)` has no default for `factory`: pass `factory: null`.
8. `IInboxStore.CompleteAsync/FailAsync` take the `CancellationToken` first (params array after).
9. Forgetting a type in the JSON context or name registry: write fails (`InvalidOperationException`), or the outbox
   claim fails the row and eventually parks it; a missing memento type fails snapshot reads.
10. Changing a type name without `[EventName]` breaks reading of already-stored events. `XCT001` = duplicate name
    (error), `XCT002` = empty name (error).
11. `XEC001` (warning): a consumer the generated code cannot reference (non-accessible, nested in a generic type,
    `[Obsolete(error: true)]`) is silently NOT registered — treat as an error. `XEC002`: open-generic consumer matches
    nothing. `XGN001`: generated registration class name collides with a referenced assembly's.
12. `AddXHostedScheduler()` without `AddXScheduler()`: `HostedScheduler` needs `IScheduler`; register both.
13. Health check needs `app.MapHealthChecks(...)`; it reports `Degraded` while parked outbox events exist.
14. The schema script is idempotent but two instances running it concurrently at startup can still race inside
    PostgreSQL catalog creation; run it from one place (migration step) under load tests with several replicas.
15. Outbox delivery is at-least-once (lease expiry republishes); make integration consumers `IInboxConsumer` for
    idempotency. `InboxEventDeferredException` from a publish means "not processed, retry later".
16. `SchedulerFrequency`/`EventProcessingTimeout`/`CircuitBreakerTimeoutMs` are `uint` milliseconds, `BatchSize` is `ushort`.
17. `AggregateStateContext` state is not persisted on its own (see section 2).
