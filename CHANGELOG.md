## v10.0.16 - 2026-09-24

Security and corruption fixes. No public API is removed or changed; the behaviour changes are listed
with each fix. Every fix ships with a regression test that fails on 10.0.15.

### Xpandables.Rests — requests built with `RestRequestBuilder` are safe to share

- **Fixed** one caller's credentials being sent on another caller's request. A definition built by
  `RestRequestBuilder` stored the path, authentication header and headers its factories computed in
  its own fields during attribute building, and the composers read them back after the interceptors
  had awaited. A definition kept in a static field and sent concurrently therefore carried another
  send's bearer token (reproduced: 1 999 of 2 000 concurrent sends). The definition is now
  immutable; `RestClient` resolves a per-send snapshot, and each factory runs exactly once per send.
- **Fixed** a built definition changing when its builder, or a collection passed to it, was modified
  after `Build()`. The definition owns a copy of the builder state and hands out read-only views.
- **Fixed** failure results carrying `HttpClient.DefaultRequestHeaders`, typically including the
  `Authorization` header, which a result header writer could then send to a browser.
- **Fixed** request-dependent services resolved from the root provider. `RestClient` now receives the
  services of the scope that resolved it (new constructor, used by the container) and passes them to
  attribute builders (`IRestAttributeProvider.GetRestAttribute(request, serviceProvider)`), to
  composers and interceptors (resolved per send, `RestRequestContext.Services`,
  `RestResponseContext.Services`) and to stream deserializers (new `CreateDeserializer(type,
  serviceProvider)` / `TryGetDeserializer(type, serviceProvider)` overloads). The default
  `RestRequestFactory` and `RestResponseFactory` registrations no longer capture transient
  interceptors in a singleton. The new interface members have default implementations.

### Xpandables.Net — `ElementCollection` storage is never shared implicitly

- **Fixed** `ElementCollection.Empty` being one process-wide mutable instance, which `Copy()` of an
  empty collection and several APIs (`ToErrors()`, validation and exception extensions, the JSON
  converter for `null`) handed out. The first caller to add to it wrote into every later "empty"
  collection — headers and errors of unrelated requests — and concurrent adds corrupted it.
  `Empty` and `Copy()` now return a new collection. Same fix for `ConcurrentElementCollection.Empty`.
- **Fixed** `ElementCollection.Equals` returning `true` for collections of different sizes, and
  `GetHashCode` depending on insertion order and key casing while `Equals` did not.
- **Fixed** `ToDictionary()` and the conversion to `ReadOnlyDictionary` producing case-sensitive
  dictionaries from a case-insensitive collection, and `FromDictionary` storing keys that differ only
  in case twice.
- **Fixed** `Result.ToResult<TValue>()` sharing its headers, errors and extensions with the source
  result.
- **Changed** adding to `default(ElementCollection)` throws `InvalidOperationException` with an
  explanation instead of `NullReferenceException`.
- **Changed** `ConcurrentElementCollection` compares keys case-insensitively, like
  `ElementCollection`, merges values with the same rule (no duplicate values), compares and hashes
  by content rather than enumeration order, and enumerates without taking every lock.

### Xpandables.Handlers — pipeline ordering never mutates the container's array

- **Fixed** behaviors silently dropped or run twice. Pipeline ordering sorted in place the array
  returned by `GetServices`, which the container shares within a scope (and across scopes for
  singletons); concurrent first dispatches interleaved their sorts (reproduced: 199 of 200 cold
  runs), and the corrupted order stayed cached. The array is no longer modified; a sorted copy is
  used only when the registration order differs from the configured order.
- **Fixed** transient behaviors constructed twice per dispatch with containers that do not return an
  array from `GetServices`.
- **Fixed** a cached response being served to callers the authorization behavior would have refused.
  `HandlerOptions.Default` ordered `CachingBehavior` (1) before `AuthorizationBehavior` (2); a cache
  hit returns without running the rest of the pipeline, so once an authorized caller had filled the
  cache, an anonymous caller, or one without the required role, received the same response unchecked.
  The default order is now `ExceptionBehavior` (0), `AuthorizationBehavior` (1), `CachingBehavior`
  (2). Applications that register their own `HandlerOptions` keep their order and should check it.

### Xpandables.Data — compiled queries under concurrency

- **Fixed** a compiled query crashing (`NullReferenceException`) or executing an empty statement when
  several threads ran it for the first time. The cached statement was a nullable struct written
  through `??=`, which is not atomic; it is now published as an immutable reference. The cached
  parameter list is read-only, and the per-builder plan lookup no longer allocates a closure.

### Xpandables.Validations — validators are built in the caller's scope

- **Fixed** `ValidatorFactory` registered as a singleton, so validators were resolved from the root:
  a validator depending on a scoped service was built outside the request (or rejected by scope
  validation), and disposable transient validators were kept by the root until shutdown. The factory
  is now scoped, as its documentation already stated.
- **Fixed** `AddXValidators` registering the default validator, the resolvers and the scanned
  validators again on each call; a validator could run twice.

### Build

- **Changed** packages are generated on build in the `Release` configuration only, so a `Debug`
  build or test run never overwrites the packages in the output folder.

## v10.0.15 - 2026-09-12

### Xpandables.Data — compiled queries and a clearer name for the query object

- **Renamed** `IDataSpecification` → `IDataQuery`, `DataSpecification` → `DataQuery`,
  `DataSpecificationBuilder` → `DataQueryBuilder`, `IJoinSpecification` → `IJoinClause` and
  `OrderSpecification` → `OrderClause`. The type describes a full query (projection, joins, grouping,
  ordering, paging), not a predicate; the *Specification* name now belongs only to
  `System.Validations`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** compiled queries: `DataQuery.Compile(...)` runs the fluent factory once, property reads
  off the argument type — your own `IDataQueryArgs` record, or a ready-made `DataQueryArgs<T1..T8>`
  holder — become SQL parameter placeholders, and `Bind(...)` fills them at execution time. An `int` slot also drives `Skip`, `Take`, `Top` and `Page`, which are then
  parameterised rather than inlined. The SQL is produced once per `IDataSqlBuilder`; the repository
  skips translation entirely. `BuildSelect` drops from 2.5 µs / 6 KB to about 100 ns / 0.5 KB per call.
- **Replaced** `DataQuery.For<T>(string source)` by `For<T>(DataQuerySource)`. The string overload
  guessed the source's nature from its text — `Contains("SELECT")` — and quoted everything else as
  an identifier, so `For<T>("dbo.GetOrders()")` produced `FROM [dbo.GetOrders()]`. `DataQuerySource`
  states the kind: `Table(name, schema)` is quoted by the dialect, `Raw($"…")` and `Subquery($"…")`
  keep their text and turn interpolated values into parameters, `Subquery(IDataQuery)` translates a
  nested query with shared parameters. The SQL-injection caveat on the source is gone with the
  unparameterised path. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `QuoteIdentifier` in the five dialects to escape the closing quote character inside a
  name (`a]b` → `[a]]b]`) instead of only trimming outer quotes.
- **Changed** `DataSqlBuilderBase.AppendPaging` to receive rendered operands (`string?`) instead of
  `int?`, so a dialect emits a parameter reference and a literal the same way. Custom dialects must
  update the override. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `SqlParameter.ArgumentIndex`, `ArgumentTransform` and `IsArgument`; applying an unbound
  placeholder to a command throws.
- **Improved** the mapper: a client-side selector is now compiled once per expression instance and
  shared across readers, instead of once per `QueryAsync`. Materialising 100 rows through an
  untranslatable selector drops from 203 µs to 22 µs when the query is compiled or held in a static
  field.
- **Renamed** the `Xpandables.Handlers.Generators` package to `Xpandables.Generators`: one analyzer
  package now carries every Xpandables source generator. Generators have no runtime dependency and
  react only to the types of their own library, so a single package costs nothing for libraries a
  project does not use. Update the package reference; the generated code is unchanged.
- **Added** `[DataQueryArgs]` and the `DataQueryArgsGenerator` in `Xpandables.Generators`: a
  `partial` argument type gets its `IDataQueryArgs` implementation, `ReadSlots()` and a registration
  of its slot order with a constructor-based placeholder factory, all generated at build time, with
  diagnostics XDQ001–XDQ003 for shapes that could not work. The library discovers nothing about an
  argument type at run time — no reflection, no `GetUninitializedObject`, no compiled lambda — so
  Native AOT behaves exactly like the JIT. A type written without the generator is registered with
  `DataQueryArgs.Register<T>(placeholder, slotNames)`; an unregistered type is rejected by `Compile`.
- **Added** the `System.Data.Benchmarks` project (BenchmarkDotNet) behind these numbers.

## v11.1.0 - 2026-08-10

### Xpandables.AsyncPaged — paged LINQ now shadows the BCL names

- **Renamed** every `IAsyncPagedEnumerable<T>` operator to its `System.Linq.AsyncEnumerable` name,
  dropping the `Paged`/`PagedAsync` suffix. The paged overload wins on the receiver conversion, so
  `source.Where(...).Select(...)` stays paged instead of silently degrading to `IAsyncEnumerable<T>`.
- **Added** `IOrderedAsyncPagedEnumerable<T>` with `ThenBy` and `ThenByDescending`. Multi-key ordering
  applies all keys in a single **stable** sort; previously it was unstable and `ThenBy` was unreachable.
- **Added** the operators that had no paged counterpart: `Order`, `OrderDescending`, `ExceptBy`,
  `IntersectBy`, `UnionBy`, `LeftJoin`, `RightJoin`, `CountBy`, `AggregateBy`, `Index`, `Shuffle`,
  and `Take(Range)`.
- **Completed** overload parity with the BCL — indexed and cancellation-aware asynchronous selectors
  for `Select`, `Where`, `TakeWhile`, `SkipWhile`, `SelectMany`, `DistinctBy`, `GroupBy`, `Join`,
  `GroupJoin`, `LeftJoin`, `RightJoin`, `AggregateBy`, and the three-sequence `Zip`.
- **Removed** three non-BCL overloads that became ambiguous under lambda inference, and narrowed
  `Cast`/`OfType` to a single type argument. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).

## v10.0.1 - 2026-02-20

﻿# 📦 Xpandables.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Results.svg)](https://www.nuget.org/packages/Xpandables.Results)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Results.svg)](https://www.nuget.org/packages/Xpandables.Results)

**A comprehensive, modular .NET library for building modern, scalable applications with clean architecture patterns**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Documentation](#-documentation) • [Architecture](#-architecture) • [Contributing](#-contributing)

---

## 📋 Overview

**Xpandables.Net** is a powerful, production-ready library ecosystem designed to accelerate .NET application development while promoting best practices, clean architecture, and maintainable code. Built with **.NET 10** and leveraging the latest C# language features, it provides a rich set of tools for enterprise-grade applications.

### 💡 Philosophy

- **🧩 Modular Design**: Pick only what you need - each package is independently versioned and maintained
- **⚡ Performance First**: Built for high-performance scenarios with AOT compatibility
- **🔒 Type Safety**: Leverage strong typing to catch errors at compile time
- **✅ Testability**: Designed with unit testing and integration testing in mind
- **📖 Well Documented**: Comprehensive XML documentation for IntelliSense support

---

## 🎯 Key Features

### Core Capabilities

| Feature | Description | Package |
|---------|-------------|---------|
| ✅ **Result Pattern** | Robust error handling with HTTP-aware result types | [Xpandables.Results](./System.Results/README.md) |
| 🎁 **Optional Values** | Null-safe optional value handling (like Rust's Option) | [Xpandables.Optionals](./System.Optionals/README.md) |
| 📡 **Mediator Pattern** | CQRS and request/response pipeline implementation | [Xpandables.Results.Tasks](./System.Results.Tasks/README.md) |
| 🔗 **Pipeline Decorators** | Validation, transaction, and event decorators | [Xpandables.Results.Pipelines](./System.Results.Pipelines/README.md) |
| ✔️ **Validation** | Flexible validation framework with specifications | [Xpandables.Validation](./System.Validation/README.md) |
| 💾 **Repository Abstractions** | Generic repository and unit of work interfaces | [Xpandables.Entities](./System.Entities/README.md) |
| 🗃️ **EF Core Repository** | Entity Framework Core repository with DataContext | [Xpandables.Entities.EntityFramework](./System.Entities.EntityFramework/README.md) |
| 🛢️ **ADO.NET Data Access** | ADO.NET repository with SQL builders and connection management | [Xpandables.Data](./System.Data/README.md) |
| 🌐 **REST Client** | Type-safe, attribute-based HTTP client | [Xpandables.Rests](./System.Rests/README.md) |
| 📝 **Event Sourcing** | Complete event sourcing with W3C trace context support | [Xpandables.Events](./System.Events/README.md) |
| 🗄️ **Event Store** | ADO.NET event store with outbox/inbox pattern | [Xpandables.Events.Data](./System.Events.Data/README.md) |
| 🔄 **Async Paging** | Asynchronous enumerable extensions and pagination | [Xpandables.AsyncPaged](./System.AsyncPaged/README.md) |
| 🌐 **W3C Trace Context** | Distributed tracing with traceparent header support | [AspNetCore.Events](./AspNetCore.Events/README.md) |

---

## 🚀 Getting Started

### Prerequisites

- **.NET 10 SDK** or later
- **Visual Studio 2026 (or later)** or **JetBrains Rider 2025.3+** (recommended)
- Basic understanding of C# and async/await patterns

### Installation

Install the packages you need via NuGet Package Manager:

```bash
# Core operation result handling
dotnet add package Xpandables.Results

# Optional value handling
dotnet add package Xpandables.Optionals

# Mediator and pipeline support
dotnet add package Xpandables.Results.Tasks

# Pipeline decorators
dotnet add package Xpandables.Results.Pipelines

# Validation framework
dotnet add package Xpandables.Validation

# Repository abstractions
dotnet add package Xpandables.Entities

# EF Core repository implementation
dotnet add package Xpandables.Entities.EntityFramework

# ADO.NET data access
dotnet add package Xpandables.Data

# REST client
dotnet add package Xpandables.Rests

# Event sourcing
dotnet add package Xpandables.Events
dotnet add package Xpandables.Events.Data

# Async paging
dotnet add package Xpandables.AsyncPaged
dotnet add package Xpandables.AsyncPaged.Linq
dotnet add package Xpandables.AsyncPaged.Json

# ASP.NET Core integration
dotnet add package Xpandables.AspNetCore.Net
dotnet add package Xpandables.AspNetCore.AsyncPaged
dotnet add package Xpandables.AspNetCore.Events
dotnet add package Xpandables.AspNetCore.Results
dotnet add package Xpandables.AspNetCore.Composition
```

### Quick Example

```csharp
using System.Results;
using System.Results.Requests;
using System.Optionals;

// Define a request
public sealed record GetUserQuery(Guid UserId) : IRequest<User>;

// Handle the request
public sealed class GetUserHandler : IRequestHandler<GetUserQuery, User>
{
    private readonly IUserRepository _repository;
    
    public GetUserHandler(IUserRepository repository) 
        => _repository = repository;
    
    public async Task<Result<User>> HandleAsync(
        GetUserQuery request, 
        CancellationToken cancellationToken)
    {
        // Fetch user with Optional to handle null cases
        Optional<User> user = await _repository
            .FindByIdAsync(request.UserId, cancellationToken);
        
        return user
            .Bind(u => Result.Success(u).Build())
            .Empty(() => Result
                .NotFound<User>("userId", "User not found"));
    }
}
```

---

## 📚 Documentation

### Package Documentation

Each package has detailed documentation with examples and API references:

#### Foundation Packages
- 🔧 [**Xpandables.Primitives**](./System.Primitives/README.md) - Core primitives and utilities
- ✅ [**Xpandables.Results**](./System.Results/README.md) - Result pattern handling with request/handler pattern
- 🎁 [**Xpandables.Optionals**](./System.Optionals/README.md) - Null-safe optional value types

#### Application Layer
- 📡 [**Xpandables.Results.Tasks**](./System.Results.Tasks/README.md) - Mediator pattern and request dispatching
- 🔗 [**Xpandables.Results.Pipelines**](./System.Results.Pipelines/README.md) - Pipeline decorators for validation, transactions, events
- ✔️ [**Xpandables.Validation**](./System.Validation/README.md) - Specification pattern and rule validators
- 🧩 [**Xpandables.Composition**](./System.Composition/README.md) - MEF-based service composition

#### Data Access
- 💾 [**Xpandables.Entities**](./System.Entities/README.md) - Repository and Unit of Work abstractions
- 🗃️ [**Xpandables.Entities.EntityFramework**](./System.Entities.EntityFramework/README.md) - EF Core repository with DataContext
- 🛢️ [**Xpandables.Data**](./System.Data/README.md) - ADO.NET repository with SQL builders

#### Event Handling
- 📝 [**Xpandables.Events**](./System.Events/README.md) - Event sourcing and domain events
- 🗄️ [**Xpandables.Events.Data**](./System.Events.Data/README.md) - ADO.NET event store with outbox/inbox pattern

#### HTTP & REST
- 🌐 [**Xpandables.Rests**](./System.Rests/README.md) - Type-safe REST client with attribute-based routing

#### Async & Utilities
- 🔄 [**Xpandables.AsyncPaged**](./System.AsyncPaged/README.md) - Async paged collections
- 🔄 [**Xpandables.AsyncPaged.Linq**](./System.AsyncPaged.Linq/README.md) - LINQ extensions for async paging
- 📄 [**Xpandables.AsyncPaged.Json**](./System.AsyncPaged.Json/README.md) - JSON serialization for paged data

#### ASP.NET Core Integration
- 🌐 [**Xpandables.AspNetCore.Net**](./AspNetCore.Net/README.md) - ASP.NET Core minimal API with endpoint routing
- 📄 [**Xpandables.AspNetCore.AsyncPaged**](./AspNetCore.AsyncPaged/README.md) - Async paged response formatters
- 🌐 [**Xpandables.AspNetCore.Events**](./AspNetCore.Events/README.md) - W3C trace context middleware
- ✅ [**Xpandables.AspNetCore.Results**](./AspNetCore.Results/README.md) - Result type HTTP integrations
- 🔌 [**Xpandables.AspNetCore.Composition**](./AspNetCore.Composition/README.md) - MEF-based service composition

---

## 🏗️ Architecture

Xpandables.Net follows clean architecture principles with clear separation of concerns:

```
┌─────────────────────────────────────────┐
│         Presentation Layer              │
│  (AspNetCore.Net, AspNetCore.Events,    │
│   AspNetCore.AsyncPaged,                │
│   AspNetCore.Results)                   │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│         Application Layer               │
│  (Xpandables.Results, Xpandables.Results.Tasks, │
│   Xpandables.Results.Pipelines,         │
│   Xpandables.Composition)               │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│           Domain Layer                  │
│ (Xpandables.Events, Xpandables.Optionals,       │
│  Xpandables.Primitives, Xpandables.Validation,  │
│  Xpandables.AsyncPaged)                 │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│       Infrastructure Layer              │
│  (Xpandables.Entities.EntityFramework,  │
│   Xpandables.Data, Xpandables.Events.   │
│   Data, Xpandables.Rests,               │
│   Xpandables.AsyncPaged.Linq)           │
└─────────────────────────────────────────┘
```

### Design Patterns Implemented

- 📂 **Repository Pattern** - Abstraction over data access
- 🔄 **Unit of Work** - Transaction management
- 📡 **Mediator Pattern** - Decoupled request handling
- 🎨 **Decorator Pattern** - Pipeline behaviors
- 📋 **Specification Pattern** - Business rule encapsulation
- 📝 **Event Sourcing** - Event-driven architecture
- 🔀 **CQRS** - Command Query Responsibility Segregation
- ✅ **Result Pattern** - Functional error handling

---

## 💎 Highlights

### 1. Operation Results - Railway Oriented Programming

```csharp
using System.Results;

public async Task<Result<Order>> CreateOrderAsync(CreateOrderRequest request)
{
    // Validate
    if (string.IsNullOrEmpty(request.CustomerId))
        return Result.Failure<Order>("customerId", "Customer ID is required");

    // Create order
    var order = new Order { CustomerId = request.CustomerId };
    await _repository.AddAsync(order);

    return Result.Created(order)
        .WithLocation($"/api/orders/{order.Id}");
}
```

### 2. Type-Safe REST Client

```csharp
using System.Rests;

[RestPost("/api/users")]
public sealed record CreateUserRequest(string Name, string Email) 
    : IRestRequest<User>, IRestString;

var response = await _restClient.SendAsync(
    new CreateUserRequest("John", "john@example.com"));
    
var user = response.Result;
```

### 3. Fluent Validation with Specifications

```csharp
using System.ComponentModel.DataAnnotations;

// Create specifications using factory methods
var nameSpec = Specification.IsNotNull<User, string>(u => u.Name);
var emailSpec = Specification.Contains<User>(u => u.Email, "@");
var ageSpec = Specification.GreaterThan<User, int>(u => u.Age, 18);

// Combine specifications
var validUser = Specification.All(nameSpec, emailSpec, ageSpec);

// Check if satisfied
if (validUser.IsSatisfiedBy(user))
{
    Console.WriteLine("User meets all criteria");
}

// Use in LINQ queries
var activeAdults = users.Where(validUser.Expression.Compile());
```

### 4. Event Sourcing with Aggregates

```csharp
using System.Events.Aggregates;

public sealed class OrderAggregate : Aggregate
{
    public string OrderNumber { get; private set; } = string.Empty;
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

    // Event handlers (called automatically)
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

// Usage
var order = OrderAggregate.Create("ORD-001", 100m);
order.AddItem("PROD-1", 25m);
await _aggregateStore.SaveAsync(order);
```

### 5. W3C Trace Context for Distributed Tracing

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Register event context with W3C trace support
builder.Services.AddXEventContext();
builder.Services.AddXEventContextMiddleware();

var app = builder.Build();

// Middleware reads traceparent header (W3C format) and establishes EventContext
app.UseXEventContextMiddleware();

app.MapPost("/api/orders", async (
    CreateOrderRequest request,
    IEventContextAccessor context,
    CancellationToken ct) =>
{
    // CorrelationId is automatically populated from traceparent header
    // or Activity.Current.Id, or generated as GUID string
    var correlationId = context.Current.CorrelationId; // W3C trace ID string

    // Events inherit correlation/causation for distributed tracing
    var order = OrderAggregate.Create(request.OrderNumber, request.Amount);
    await orderStore.SaveAsync(order, ct);

    return Results.Created($"/api/orders/{order.StreamId}", order);
});

app.Run();
```

---

## 🧪 Testing

The library includes comprehensive unit tests demonstrating usage patterns:

```bash
# Run all tests
dotnet test

# Run specific test project
dotnet test Xpandables.Net.UnitTests
```

---

## 📦 All Packages

| Package | Description |
|---------|-------------|
| **Xpandables.Results** | Result pattern types with request/handler pattern |
| **Xpandables.Results.Tasks** | Mediator for dispatching requests to handlers |
| **Xpandables.Results.Pipelines** | Pipeline decorators (validation, transactions, events) |
| **Xpandables.Optionals** | Null-safe optional value handling |
| **Xpandables.Primitives** | Core primitives and utilities |
| **Xpandables.Validation** | Specification pattern and rule validators |
| **Xpandables.Composition** | MEF-based service composition |
| **Xpandables.Events** | Domain events and event sourcing with W3C trace IDs |
| **Xpandables.Events.Data** | ADO.NET event store with outbox/inbox pattern |
| **Xpandables.Entities** | Repository and Unit of Work abstractions |
| **Xpandables.Entities.EntityFramework** | EF Core repository with DataContext |
| **Xpandables.Data** | ADO.NET repository with SQL builders and connection management |
| **Xpandables.Rests** | Type-safe REST client |
| **Xpandables.AsyncPaged** | Async paged collections |
| **Xpandables.AsyncPaged.Linq** | LINQ extensions for async paging |
| **Xpandables.AsyncPaged.Json** | JSON serialization for paged data |
| **Xpandables.AspNetCore.Net** | ASP.NET Core minimal API integrations |
| **Xpandables.AspNetCore.AsyncPaged** | ASP.NET Core async paged response formatters |
| **Xpandables.AspNetCore.Events** | W3C trace context middleware for event correlation |
| **Xpandables.AspNetCore.Results** | ASP.NET Core result type integrations |
| **Xpandables.AspNetCore.Composition** | MEF-based ASP.NET Core service composition |

---

## 🤝 Contributing

Contributions are welcome! Please feel free to submit a Pull Request. For major changes, please open an issue first to discuss what you would like to change.

### Development Setup

1. Clone the repository
   ```bash
   git clone https://github.com/Francescolis/Xpandables.Net.git
   ```

2. Open in Visual Studio 2026 (or later) or Rider 2025.3+

3. Build the solution
   ```bash
   dotnet build
   ```

4. Run tests
   ```bash
   dotnet test
   ```

---

## 📄 License

This project is licensed under the **Apache License 2.0** - see the [LICENSE](LICENSE) file for details.

```
Copyright © Kamersoft 2025
Licensed under the Apache License, Version 2.0
```

---

## 👤 Author

**Francescolis**
- GitHub: [@Francescolis](https://github.com/Francescolis)
- Company: Kamersoft

---

## 💬 Support

If you find this library useful, please consider:
- ⭐ Starring the repository
- 🐛 Reporting issues
- 💡 Suggesting new features
- 📝 Improving documentation

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>

