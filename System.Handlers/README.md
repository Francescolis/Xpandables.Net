# 📦 System.Handlers

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)

**Lightweight mediator/CQRS implementation with pipeline behaviors, authorization, caching, and exception handling**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Requests & Handlers](#-requests--handlers) • [Pipeline Behaviors](#-pipeline-behaviors) • [Mediator](#-mediator) • [DI Registration](#-di-registration) • [Source Generator](#-source-generator)

---

## 📋 Overview

**Xpandables.Handlers** provides a lightweight mediator/CQRS implementation for .NET 10. It defines `IRequest<TResponse>`, `IRequestHandler<TRequest, TResponse>`, and `IMediator` abstractions with an extensible pipeline system via `IPipelineBehavior`, `IPipelinePreBehavior`, and `IPipelinePostBehavior`. Includes built-in behaviors for authorization (`AuthorizationBehavior`), caching (`CachingBehavior`), and exception handling (`ExceptionBehavior`). A companion source generator (`Xpandables.Handlers.Generators`) can auto-register all handlers at compile time.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Handlers
```

---

## 📨 Requests & Handlers

```csharp
using System.Handlers;

// Define a request
public sealed record GetOrderQuery(Guid OrderId) : IRequest<Order>;

// Define a handler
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
| `AuthorizationBehavior` | `IAuthorizedRequest` | Checks `ClaimsPrincipal` from `IPipelinePrincipalAccessor`. Enforces `RequiredRoles` and optional `PolicyName` |
| `CachingBehavior` | `ICacheableRequest` | Caches successful handler results in `IMemoryCache` using `CacheKey` with configurable `AbsoluteExpirationRelativeToNow` |
| `ExceptionBehavior` | — | Catches exceptions and delegates to `IRequestHandlerException<TRequest, TResponse>`. Combines failures into `AggregateException` if handler also fails |

### Authorization example

```csharp
public sealed record DeleteOrderCommand(Guid OrderId)
    : IRequest<Result>, IAuthorizedRequest
{
    public string? PolicyName => "OrderWriter";
    public IReadOnlyCollection<string> RequiredRoles => ["Admin"];
}
```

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
        throw; // rethrow
    }
}
```

---

## 📡 Mediator

```csharp
using System.Handlers;

public class OrderController
{
    private readonly IMediator _mediator;

    public OrderController(IMediator mediator) => _mediator = mediator;

    public async Task<Order> GetOrder(Guid orderId, CancellationToken ct)
    {
        return await _mediator.SendAsync<GetOrderQuery, Order>(
            new GetOrderQuery(orderId), ct);
    }
}
```

The mediator resolves the pipeline — behaviors are composed in order, nested around the handler:

```
PreBehaviors → Behaviors(reversed) → Handler → Behaviors → PostBehaviors
```

### Pipeline order configuration

```csharp
builder.Services.Configure<HandlerOptions>(options =>
{
    options.BehaviorOrders =
    [
        new HandlerOptions.PipelineOrder("ExceptionBehavior", Order: 0),
        new HandlerOptions.PipelineOrder("CachingBehavior", Order: 1),
        new HandlerOptions.PipelineOrder("AuthorizationBehavior", Order: 2),
    ];
});

// Default order: ExceptionBehavior(0) → CachingBehavior(1) → AuthorizationBehavior(2)
```

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;

// Register mediator
builder.Services.AddXMediator();

// Register handler
builder.Services.AddXHandler<GetOrderQuery, Order, GetOrderHandler>();

// Register pipeline behaviors
builder.Services.AddXPipelineBehavior<GetOrderQuery, Order, LoggingBehavior<GetOrderQuery, Order>>();

// Register built-in behaviors
builder.Services.AddXAuthorizationBehavior();
builder.Services.AddXCachingBehavior();
builder.Services.AddXExceptionBehavior();

// Register exception handler
builder.Services.AddXHandlerException<GetOrderQuery, Order, GetOrderExceptionHandler>();

// Or scan all handlers from assemblies (requires reflection)
builder.Services.AddXHandlers(typeof(GetOrderHandler).Assembly);
```

---

## ⚡ Source Generator

The companion package `Xpandables.Handlers.Generators` (added as a `<PackageReference>` with `OutputItemType="Analyzer"`) generates compile-time registration code:

```csharp
// Instead of AddXHandlers (reflection-based), use the generated method:
builder.Services.AddXHandlersGenerated();
```

This eliminates runtime reflection and enables full AOT/trimming compatibility. The generator scans for all types implementing `IRequestHandler<,>`, `IPipelineBehavior<,>`, `IPipelinePreBehavior<,>`, `IPipelinePostBehavior<,>`, and `IRequestHandlerException<,>`, and emits the corresponding `AddXHandler<>`, `AddXPipelineBehavior<>`, etc. calls at compile time.

```bash
dotnet add package Xpandables.Handlers.Generators
```

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Handlers` | `IRequest<TResponse>`, `IRequestHandler<TRequest, TResponse>`, `IMediator`, `IPipelineBehavior<TRequest, TResponse>`, `IPipelinePreBehavior<TRequest, TResponse>`, `IPipelinePostBehavior<TRequest, TResponse>`, `IRequestHandlerException<TRequest, TResponse>`, `IAuthorizedRequest`, `ICacheableRequest`, `IPipelinePrincipalAccessor`, `HandlerOptions`, `AuthorizationBehavior<TRequest, TResponse>`, `CachingBehavior<TRequest, TResponse>`, `ExceptionBehavior<TRequest, TResponse>` |
| `Microsoft.Extensions.DependencyInjection` | `ServiceCollectionExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
