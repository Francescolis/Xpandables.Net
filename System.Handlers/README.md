# 📦 System.Handlers

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)

**Lightweight mediator/CQRS implementation with pipeline behaviors, authorization, caching, and exception handling**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Requests & Handlers](#-requests--handlers) • [Pipeline Behaviors](#-pipeline-behaviors) • [Mediator](#-mediator) • [DI Registration](#-di-registration) • [Source Generator](#-source-generator) • [Stream & Paged](#-stream--paged-requests)

---

## 📋 Overview

**Xpandables.Handlers** provides a lightweight mediator/CQRS implementation for .NET 10 supporting four request shapes:

| Shape | Interface | Handler |
|-------|-----------|---------|
| Void | `IRequest` | `IRequestHandler<TRequest>` |
| Response | `IRequest<TResponse>` | `IRequestHandler<TRequest, TResponse>` |
| Stream | `IStreamRequest<TResponse>` | `IStreamRequestHandler<TRequest, TResponse>` |
| Paged Stream | `IStreamPagedRequest<TResponse>` | `IStreamPagedRequestHandler<TRequest, TResponse>` |

The library includes an extensible pipeline system (`IPipelineBehavior`, `IPipelinePreBehavior`, `IPipelinePostBehavior`) with built-in behaviors for authorization, caching, and exception handling. A companion source generator (`Xpandables.Generators`) eliminates runtime reflection — it generates a complete AOT-safe `IMediator` implementation and handler registrations at compile time.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Handlers
```

---

## 📨 Requests & Handlers

### Void request

```csharp
public sealed record SendEmailCommand(string To, string Body) : IRequest;

public sealed class SendEmailHandler : IRequestHandler<SendEmailCommand>
{
    public ValueTask HandleAsync(SendEmailCommand request, CancellationToken ct)
    {
        // send email...
        return ValueTask.CompletedTask;
    }
}
```

### Response request

```csharp
public sealed record GetOrderQuery(Guid OrderId) : IRequest<Order>;

public sealed class GetOrderHandler : IRequestHandler<GetOrderQuery, Order>
{
    private readonly IOrderRepository _repository;

    public GetOrderHandler(IOrderRepository repository) => _repository = repository;

    public async ValueTask<Order> HandleAsync(GetOrderQuery request, CancellationToken ct)
    {
        return await _repository.GetByIdAsync(request.OrderId, ct)
            ?? throw new KeyNotFoundException($"Order {request.OrderId} not found");
    }
}
```

---

## 🔗 Pipeline Behaviors

Behaviors wrap around handlers to provide cross-cutting concerns:

```csharp
using System.Handlers;
using System.Security.Claims;

// Custom pipeline behavior
public sealed class LoggingBehavior<TRequest, TResponse>
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    private readonly ILogger _logger;

    public async ValueTask<TResponse> HandleAsync(
        TRequest request,
        RequestHandler<TResponse> nextHandler,
        CancellationToken ct)
    {
        _logger.LogInformation("Handling {Request}", typeof(TRequest).Name);
        var response = await nextHandler();
        _logger.LogInformation("Handled {Request}", typeof(TRequest).Name);
        return response;
    }
}
```

### Built-in behaviors

| Behavior | Interface Required | Description |
|----------|-------------------|-------------|
| `AuthorizationBehavior` | `IAuthorizedRequest` | Checks `ClaimsPrincipal` from `IPipelinePrincipalAccessor`. Enforces `RequiredRoles` and, through `IPipelinePolicyEvaluator`, the optional `PolicyName` |
| `CachingBehavior` | `ICacheableRequest` | Caches successful handler results in `IMemoryCache` using `CacheKey` with configurable `AbsoluteExpirationRelativeToNow` |
| `ExceptionBehavior` | — | Catches exceptions and delegates to `IRequestHandlerException<TRequest, TResponse>`. Combines failures into `AggregateException` if handler also fails. The caller's own cancellation is never handed to the handler |

`StreamAuthorizationBehavior`/`PagedAuthorizationBehavior` and `StreamExceptionBehavior`/`PagedExceptionBehavior`
do the same for stream and paged requests. Without a registered exception handler, the stream and paged
exception behaviors return the handler's sequence unchanged, so a failure surfaces where it happens with
its own stack trace.

### Authorization example

```csharp
public sealed record DeleteOrderCommand(Guid OrderId)
    : IRequest<Result>, IAuthorizedRequest
{
    public string? PolicyName => "OrderWriter";
    public IReadOnlyCollection<string> RequiredRoles => ["Admin"];
}
```

The caller must be authenticated and hold one of `RequiredRoles`. A request that names a `PolicyName` must
also satisfy that policy, evaluated by the registered `IPipelinePolicyEvaluator`; **without an evaluator the
request is refused**. ASP.NET Core applications register the evaluator built on `IAuthorizationService` with
`AddXAuthorizationPolicyEvaluator()` (Xpandables.AspNetCore.Net), which passes the request as the resource
being authorized. For stream and paged requests the policy is evaluated when the sequence (or its
pagination) is first requested, before the handler runs.

An unauthenticated caller is refused with `UnauthorizedAccessException` (HTTP 401). An authenticated caller
who lacks the roles or does not satisfy the policy is refused with `ForbiddenAccessException` (HTTP 403),
which derives from `UnauthorizedAccessException`. ASP.NET Core applications provide the current user with
`AddXHttpContextPrincipalAccessor()`.

### Caching example

```csharp
public sealed record GetProductQuery(int ProductId)
    : IRequest<Product>, ICacheableRequest
{
    public string CacheKey => $"product:{ProductId}";
    public TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(10);
}
```

### Exception handler example

```csharp
public sealed class GetOrderExceptionHandler
    : IRequestHandlerException<GetOrderQuery, Order>
{
    public async ValueTask<Order> HandleAsync(
        GetOrderQuery request, Exception exception, CancellationToken ct)
    {
        if (exception is KeyNotFoundException)
            return Order.Empty; // fallback

        ExceptionDispatchInfo.Throw(exception); // rethrow, keeping the original stack trace
        return default!;
    }
}
```

The exception handler is not called for a cancellation the caller requested (an
`OperationCanceledException` while the dispatch token, or for streams the enumeration token, is
cancelled): that cancellation propagates as is. A cancellation the caller did not request, such as a
timeout inside the handler, is handed to it like any other failure.

---

## 📡 Mediator

```csharp
using System.Handlers;

public class OrderController
{
    private readonly IMediator _mediator;

    public OrderController(IMediator mediator) => _mediator = mediator;

    // Typed dispatch (preferred — fully AOT-safe)
    public async Task<Order> GetOrder(Guid orderId, CancellationToken ct)
    {
        return await _mediator.SendAsync<GetOrderQuery, Order>(
            new GetOrderQuery(orderId), ct);
    }

    // Convenience dispatch (TResponse inferred from request type)
    public async Task<Order> GetOrderConvenience(Guid orderId, CancellationToken ct)
    {
        return await _mediator.SendAsync<Order>(
            new GetOrderQuery(orderId), ct);
    }
}
```

The mediator resolves the pipeline — behaviors are composed in order, nested around the handler:

```
PreBehaviors → Behaviors(reversed) → Handler → Behaviors → PostBehaviors
```

Pre-behaviors run for every request shape. For stream and paged requests they run when the sequence (or
its pagination) is first requested, and nothing after them — behaviors or handler — runs if one fails.

### Pipeline order configuration

A lower order runs further out. The default order is
`ExceptionBehavior(0) → AuthorizationBehavior(1) → CachingBehavior(2)`; behaviors without a configured
order run innermost, in registration order.

```csharp
builder.Services.AddXHandlerOptions(defaults => defaults with
{
    BehaviorOrders =
    [
        new() { PipelineName = "ExceptionBehavior", Order = 0 },
        new() { PipelineName = "AuthorizationBehavior", Order = 1 },
        new() { PipelineName = "CachingBehavior", Order = 2 },
        new() { PipelineName = "AuditBehavior", Order = 3 },
    ]
});
```

> **Keep authorization outside caching.** A cache hit returns without running the rest of the
> pipeline. A caching behavior ordered before the authorization behavior would hand a response cached
> for an authorized caller to any later caller, without checking them.

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;

// === AOT-safe registration (requires source generator) ===

// Registers the compile-time generated mediator — zero reflection
builder.Services.AddMediator();

// Registers all handlers and behaviors discovered by the source generator
builder.Services.AddXHandlersGenerated();


// === Manual registration (works without the source generator) ===

// Register mediator (convenience overloads look the handler up by request type — AOT-safe)
builder.Services.AddXMediator();

// Register handler
builder.Services.AddXRequestHandler<GetOrderQuery, Order, GetOrderHandler>();

// Register pipeline behaviors
builder.Services.AddXPipelineBehavior<GetOrderQuery, Order, LoggingBehavior<GetOrderQuery, Order>>();

// Register built-in behaviors
builder.Services.AddXAuthorizationBehavior();
builder.Services.AddXCachingBehavior();
builder.Services.AddXExceptionBehavior();

// Register exception handler
builder.Services.AddXRequestHandlerException<GetOrderQuery, Order, GetOrderExceptionHandler>();

// Or scan all handlers from assemblies (requires reflection)
builder.Services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);
```

The scanners (`AddXRequestHandlers`, `AddXPipelineBehaviors`) register every handler or behavior interface a
sealed class implements. An open generic class is registered as an open generic service when it implements
the interface over exactly its own type parameters (`LoggingBehavior<TRequest, TResponse> :
IPipelineBehavior<TRequest, TResponse>`); any other open generic shape throws `NotSupportedException` at
registration, naming the type.

---

## 🌊 Stream & Paged Requests

### Stream request

```csharp
public sealed record OrderStreamRequest(int CustomerId) : IStreamRequest<Order>;

public sealed class OrderStreamHandler : IStreamRequestHandler<OrderStreamRequest, Order>
{
    public async IAsyncEnumerable<Order> HandleAsync(
        OrderStreamRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (Order order in GetOrdersAsync(request.CustomerId, ct))
            yield return order;
    }
}
```

### Stream pipeline behavior

```csharp
public sealed class StreamLoggingBehavior<TRequest, TResponse>
    : IStreamPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IStreamRequest<TResponse>
{
    public IAsyncEnumerable<TResponse> HandleAsync(
        TRequest context,
        Func<IAsyncEnumerable<TResponse>> nextHandler,
        CancellationToken cancellationToken)
    {
        return Transform(nextHandler());
    }

    private static async IAsyncEnumerable<TResponse> Transform(
        IAsyncEnumerable<TResponse> inner)
    {
        await foreach (var item in inner)
        {
            yield return item;
        }
    }
}
```

### Paged stream request

```csharp
public sealed record PagedProductRequest(int CategoryId)
    : IStreamPagedRequest<Product>;

public sealed class PagedProductHandler
    : IStreamPagedRequestHandler<PagedProductRequest, Product>
{
    public IAsyncPagedEnumerable<Product> HandleAsync(
        PagedProductRequest request, CancellationToken ct)
    {
        return AsyncPagedEnumerable.Create(GetProductsAsync(request.CategoryId, ct));
    }

    private static async IAsyncEnumerable<Product> GetProductsAsync(
        int categoryId, [EnumeratorCancellation] CancellationToken ct)
    {
        // yield return products...
    }
}
```

### Stream DI registration

```csharp
// Stream handler
builder.Services.AddXStreamHandler<OrderStreamRequest, Order, OrderStreamHandler>();

// Stream pipeline behavior
builder.Services.AddXStreamPipelineBehavior<OrderStreamRequest, Order, StreamLoggingBehavior<OrderStreamRequest, Order>>();

// Stream pipeline post-behavior
builder.Services.AddXStreamPipelinePostBehavior<OrderStreamRequest, Order, MyStreamPostBehavior>();

// Paged stream handler
builder.Services.AddXStreamPagedHandler<PagedProductRequest, Product, PagedProductHandler>();

// Paged stream pipeline behavior
builder.Services.AddXStreamPagedPipelineBehavior<PagedProductRequest, Product, MyPagedBehavior>();

// Paged stream pipeline post-behavior
builder.Services.AddXStreamPagedPipelinePostBehavior<PagedProductRequest, Product, MyPagedPostBehavior>();
```

### Sending stream requests through the mediator

```csharp
// Typed (AOT-safe)
await foreach (Order order in mediator.CreateStreamAsync<OrderStreamRequest, Order>(request))
    Process(order);

// Convenience (TResponse inferred)
await foreach (Order order in mediator.CreateStreamAsync<Order>(request))
    Process(order);

// Paged — typed
IAsyncPagedEnumerable<Product> page = mediator.CreateStreamPagedAsync<PagedProductRequest, Product>(request);

// Paged — convenience
IAsyncPagedEnumerable<Product> page = mediator.CreateStreamPagedAsync<Product>(request);
```

---

## ⚡ Source Generator

The companion package `Xpandables.Generators` generates AOT-safe mediator and registration code at compile time. It eliminates all runtime reflection, `MakeGenericMethod`, and `ConcurrentDictionary` dispatch — every call becomes a direct typed invocation through the pipeline caches.

```bash
dotnet add package Xpandables.Generators
```

### How it works

When added as an analyzer, the generator scans your project's types and produces two source files:

1. **`Handlers.GeneratedMediator.g.cs`** — an internal `GeneratedMediator_<Assembly>` class implementing `IMediator` with all 7 methods. Every method dispatches through `MediatorDispatch`, the paths of the built-in mediator, so the request scope (`RequestScopeAccessor.Current`) is ambient for the whole pipeline and for every step of a stream.
   - **Typed overloads** (`SendAsync<TRequest>`, `SendAsync<TRequest, TResponse>`, `CreateStreamAsync<TRequest, TResponse>`, `CreateStreamPagedAsync<TRequest, TResponse>`) — go straight to the static pipeline caches.
   - **Convenience overloads** (`SendAsync<TResponse>`, `CreateStreamAsync<TResponse>`, `CreateStreamPagedAsync<TResponse>`) — a compile-time chain over every `(TRequest, TResponse)` pair of the assembly, matching the exact request type; any other request goes through the registered handlers. No `MakeGenericMethod` — fully AOT-safe.

2. **`Handlers.GeneratedRegistration.g.cs`** — an internal `ServiceCollectionGeneratedHandlerExtensions_<Assembly>.AddXHandlersGenerated()` method that registers every discovered handler, behavior, pre/post-behavior, and exception handler using the typed `AddXRequestHandler<>`, `AddXPipelineBehavior<>`, etc. methods. Abstract, private nested and open generic types are skipped.

### Registration methods generated

| Method | Purpose |
|--------|---------|
| `services.AddMediator()` | Registers the generated mediator as `IMediator` (scoped), replacing any earlier one, with the services `AddXMediator()` registers |
| `services.AddXHandlersGenerated()` | Registers all handlers and behaviors discovered at compile time |

### Supported interfaces (all 4 shapes)

The generator automatically detects classes implementing any of:

- `IRequestHandler<TRequest>` _(void)_
- `IRequestHandler<TRequest, TResponse>` _(response)_
- `IStreamRequestHandler<TRequest, TResponse>` _(stream)_
- `IStreamPagedRequestHandler<TRequest, TResponse>` _(paged)_
- `IPipelineBehavior<TRequest>` _(void behavior)_
- `IPipelineBehavior<TRequest, TResponse>` _(response behavior)_
- `IStreamPipelineBehavior<TRequest, TResponse>` _(stream behavior)_
- `IStreamPagedPipelineBehavior<TRequest, TResponse>` _(paged behavior)_
- `IPipelinePreBehavior<TRequest>` _(shared pre-behavior)_
- `IPipelinePostBehavior<TRequest>` _(void post-behavior)_
- `IPipelinePostBehavior<TRequest, TResponse>` _(response post-behavior)_
- `IStreamPipelinePostBehavior<TRequest, TResponse>` _(stream post-behavior)_
- `IStreamPagedPipelinePostBehavior<TRequest, TResponse>` _(paged post-behavior)_
- `IRequestHandlerException<TRequest>` _(void exception handler)_
- `IRequestHandlerException<TRequest, TResponse>` _(response exception handler)_

### AOT compatibility

With the source generator, no `[RequiresDynamicCode]` or `[RequiresUnreferencedCode]` attributes are needed anywhere in your pipeline. The generated `AddMediator()` and `AddXHandlersGenerated()` methods are fully compatible with Native AOT and trimming.

Without the generator, the library's built-in `AddXMediator()` works under native AOT too (its convenience overloads look the handler up by request type among the explicit registrations), and the reflection-based `AddXRequestHandlers(assemblies)` assembly scanner is available but annotated with trimming warnings.

### Usage

```csharp
using Microsoft.Extensions.DependencyInjection;

// 1. Register the generated AOT-safe mediator
builder.Services.AddMediator();

// 2. Register all handlers and behaviors (compile-time discovered)
builder.Services.AddXHandlersGenerated();

// 3. Built-in behaviors still need explicit registration
builder.Services.AddXAuthorizationBehavior();
builder.Services.AddXCachingBehavior();
builder.Services.AddXExceptionBehavior();

// Done — all dispatch is now zero-reflection, fully AOT-safe.
```

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Handlers` | `IRequestBase`, `IRequest`, `IRequest<TResponse>`, `IStreamRequest<TResponse>`, `IStreamPagedRequest<TResponse>`, `IRequestHandler<TRequest>`, `IRequestHandler<TRequest, TResponse>`, `IStreamRequestHandler<TRequest, TResponse>`, `IStreamPagedRequestHandler<TRequest, TResponse>`, `IMediator`, `IPipelineBehavior<TRequest>`, `IPipelineBehavior<TRequest, TResponse>`, `IStreamPipelineBehavior<TRequest, TResponse>`, `IStreamPagedPipelineBehavior<TRequest, TResponse>`, `IPipelinePreBehavior<TRequest>`, `IPipelinePostBehavior<TRequest>`, `IPipelinePostBehavior<TRequest, TResponse>`, `IStreamPipelinePostBehavior<TRequest, TResponse>`, `IStreamPagedPipelinePostBehavior<TRequest, TResponse>`, `IRequestHandlerException<TRequest>`, `IRequestHandlerException<TRequest, TResponse>`, `IAuthorizedRequest`, `ICacheableRequest`, `IPipelinePrincipalAccessor`, `IPipelinePolicyEvaluator`, `HandlerOptions`, `AuthorizationBehavior<TRequest, TResponse>`, `CachingBehavior<TRequest, TResponse>`, `ExceptionBehavior<TRequest, TResponse>` |
| `Microsoft.Extensions.DependencyInjection` | `ServiceCollectionExtensions` |
| `System.Handlers.Generated` *(generated, internal)* | `GeneratedMediator_<Assembly>`, `GeneratedMediatorRegistration_<Assembly>`, `ServiceCollectionGeneratedHandlerExtensions_<Assembly>` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
