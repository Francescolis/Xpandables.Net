# 📦 System.Handlers

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)

**Mediator, request handlers and pipeline behaviors for requests, streams and paged streams — Native AOT ready with Xpandables.Generators**

[Overview](#-overview) • [Getting Started](#-getting-started) • [Requests & Handlers](#-requests--handlers) • [Pipeline Behaviors](#-pipeline-behaviors) • [Mediator](#-mediator) • [Registration](#-registration) • [Stream & Paged](#-stream--paged-requests) • [Source Generator](#-source-generator)

---

## 📋 Overview

**Xpandables.Handlers** dispatches four request shapes to their handler through a pipeline of behaviors:

| Shape | Request | Handler | Mediator |
|-------|---------|---------|----------|
| Void | `IRequest` | `IRequestHandler<TRequest>` | `SendAsync<TRequest>` |
| Response | `IRequest<TResponse>` | `IRequestHandler<TRequest, TResponse>` | `SendAsync<TRequest, TResponse>` / `SendAsync<TResponse>` |
| Stream | `IStreamRequest<TResponse>` | `IStreamRequestHandler<TRequest, TResponse>` | `CreateStreamAsync<TRequest, TResponse>` / `CreateStreamAsync<TResponse>` |
| Paged stream | `IStreamPagedRequest<TResponse>` | `IStreamPagedRequestHandler<TRequest, TResponse>` | `CreateStreamPagedAsync<TRequest, TResponse>` / `CreateStreamPagedAsync<TResponse>` |

Every shape runs its pre-behaviors, then its behaviors (outermost first), the handler, and its post-behaviors. Three
behaviors are built in: exception handling, authorization and caching. The mediator and the pipelines work under
Native AOT; register them with closed types — by hand or with the registration that
[Xpandables.Generators](../System.Generators/README.md) writes at compile time.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Handlers
dotnet add package Xpandables.Generators
```

```csharp
using System.Handlers;
using System.Handlers.Generated;

using Microsoft.Extensions.DependencyInjection;

// The mediator, then every handler and behavior of the assembly "Shop.Orders", with the built-in
// behaviors registered per request, closed: nothing is discovered at run time.
services.AddXMediator();
services.AddXShopOrdersHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization | HandlerBehaviors.Caching);
```

`AddXShopOrdersHandlers` is generated for the assembly named `Shop.Orders`: the method is named after the assembly
(`AddX{Assembly}Handlers`), so several assemblies using the generator can be referenced by one application.

---

## 📨 Requests & Handlers

### Void request

```csharp
public sealed record SendEmailCommand(string To, string Body) : IRequest;

public sealed class SendEmailHandler : IRequestHandler<SendEmailCommand>
{
    public ValueTask HandleAsync(SendEmailCommand request, CancellationToken cancellationToken = default)
    {
        // send the email...
        return ValueTask.CompletedTask;
    }
}
```

### Response request

```csharp
public sealed record GetOrderQuery(Guid OrderId) : IRequest<Order>;

public sealed class GetOrderHandler(IOrderRepository repository) : IRequestHandler<GetOrderQuery, Order>
{
    public async ValueTask<Order> HandleAsync(GetOrderQuery request, CancellationToken cancellationToken = default) =>
        await repository.FindAsync(request.OrderId, cancellationToken)
            ?? throw new KeyNotFoundException($"Order {request.OrderId} not found.");
}
```

---

## 🔗 Pipeline Behaviors

A behavior wraps the rest of the pipeline; `nextHandler` runs it:

```csharp
public sealed class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    public async ValueTask<TResponse> HandleAsync(
        TRequest request,
        RequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Handling {Request}", typeof(TRequest).Name);
        TResponse response = await nextHandler().ConfigureAwait(false);
        logger.LogInformation("Handled {Request}", typeof(TRequest).Name);
        return response;
    }
}
```

A pre-behavior runs before the behaviors, for every shape; a post-behavior can replace the response:

```csharp
public sealed class AuditPreBehavior(IAuditLog audit) : IPipelinePreBehavior<GetOrderQuery>
{
    public ValueTask HandleAsync(GetOrderQuery request, CancellationToken cancellationToken = default) =>
        audit.WriteAsync($"order {request.OrderId} read", cancellationToken);
}

public sealed class MaskingPostBehavior : IPipelinePostBehavior<GetOrderQuery, Order>
{
    public ValueTask<Order> HandleAsync(GetOrderQuery request, Order response, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(response with { CardNumber = "****" });
}
```

### Built-in behaviors

| Behavior | Applies to | What it does |
|----------|------------|--------------|
| `ExceptionBehavior<>`, `ExceptionBehavior<,>`, `StreamExceptionBehavior<,>`, `PagedExceptionBehavior<,>` | every request | Hands a failure to the request's `IRequestHandlerException<…>`, whose result becomes the response (streams end with that one item). A cancellation of the request is never handed over; an exception the handler throws propagates unchanged; without a handler the original exception propagates with its stack trace (streams pass through untouched). |
| `AuthorizationBehavior<>`, `AuthorizationBehavior<,>`, `StreamAuthorizationBehavior<,>`, `PagedAuthorizationBehavior<,>` | `IAuthorizedRequest` | Unauthenticated caller → `AuthenticationException` (401). Caller holding none of `RequiredRoles` → `UnauthorizedAccessException` (403). A `PolicyName` is evaluated by the registered `IPipelinePolicyEvaluator`; without one the request is denied (403). |
| `CachingBehavior<>`, `CachingBehavior<,>` | `ICacheableRequest` (void and response) | Caches the response in `IMemoryCache` under `"{request type}:{CacheKey}"` for `AbsoluteExpirationRelativeToNow`, when `ShouldCache(response)` allows it (by default, anything but a failed `Result`, `null` included). For a void request, a repeated request within the window is skipped (de-duplication). |

The principal comes from an `IPipelinePrincipalAccessor` you register (in ASP.NET Core, one that reads
`HttpContext.User`).

### Authorization

```csharp
public sealed record DeleteOrderCommand(Guid OrderId) : IRequest<Result>, IAuthorizedRequest
{
    public IReadOnlyCollection<string> RequiredRoles => ["Admin"];

    public string? PolicyName => "OrderWriter";
}

// Evaluates PolicyName; register it as a service. In ASP.NET Core, forward to IAuthorizationService.
public sealed class OrderPolicyEvaluator : IPipelinePolicyEvaluator
{
    public ValueTask<bool> EvaluateAsync(
        ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken) =>
        ValueTask.FromResult(policyName == "OrderWriter" && principal.HasClaim("department", "sales"));
}
```

For streams and paged streams, authentication and roles are checked when the pipeline is composed — when the stream
is created, or on the first `MoveNextAsync` (or `GetPaginationAsync`) when the request has pre-behaviors; a policy is
evaluated on the first `MoveNextAsync` (or `GetPaginationAsync`), before the handler's sequence is requested.

### Caching

```csharp
public sealed record GetProductQuery(int ProductId) : IRequest<Product>, ICacheableRequest
{
    public string CacheKey => ProductId.ToString(CultureInfo.InvariantCulture);

    public TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(10);

    // Optional: the default caches everything but a failed Result.
    public bool ShouldCache(object? response) => response is Product { IsDiscontinued: false };
}
```

Entries have a size of 1, so an `IMemoryCache` with a `SizeLimit` accepts them.

### Exception handling

```csharp
public sealed class GetOrderExceptionHandler : IRequestHandlerException<GetOrderQuery, Order>
{
    public ValueTask<Order> HandleAsync(GetOrderQuery request, Exception exception, CancellationToken cancellationToken = default) =>
        exception is TimeoutException
            ? ValueTask.FromResult(Order.Empty)                  // a fallback response
            : throw new KeyNotFoundException("Order unavailable.", exception); // propagates as is (404)
}
```

---

## 📡 Mediator

```csharp
public sealed class OrderEndpoints(IMediator mediator)
{
    // Typed dispatch.
    public ValueTask<Order> GetAsync(Guid orderId, CancellationToken cancellationToken) =>
        mediator.SendAsync<GetOrderQuery, Order>(new GetOrderQuery(orderId), cancellationToken);

    // Untyped dispatch: the request type is looked up in a frozen map built once.
    public ValueTask<Order> GetUntypedAsync(IRequest<Order> query, CancellationToken cancellationToken) =>
        mediator.SendAsync(query, cancellationToken);
}
```

The mediator makes its scoped `IServiceProvider` ambient (`RequestScopeAccessor.Current`) for the whole dispatch,
including the enumeration of a stream; a nested dispatch in the same scope does not enter it again.

### Pipeline order

Behaviors run outermost first by `HandlerOptions.BehaviorOrders`; behaviors not listed run after the listed ones, in
registration order. The default order, for every shape:

| Order | Behaviors |
|-------|-----------|
| 0 | exception behaviors |
| 10 | authorization behaviors |
| 20 | a behavior named `ValidationBehavior` |
| 30 | caching behaviors |
| 40 | a behavior named `DataUnitOfWorkBehavior` |

Authorization runs before caching, so a cached response is never returned to a caller who is not authorized; custom
options keep these defaults for every behavior they do not list. To
change the order, register options; match a behavior by type (a generic type definition matches every closed form)
or, for a type you cannot reference, by simple name:

```csharp
services.AddXHandlerOptions(options => options with
{
    BehaviorOrders =
    [
        .. options.BehaviorOrders,
        new() { BehaviorType = typeof(LoggingBehavior<,>), Order = 5 },
    ],
});
```

---

## 🔧 Registration

### Generated (Native AOT)

`services.AddX{Assembly}Handlers(HandlerBehaviors behaviors = HandlerBehaviors.None)` registers every handler,
behavior, pre- and post-behavior and exception handler of the assembly, for every shape, with closed types. A generic
behavior such as `LoggingBehavior<TRequest, TResponse>` is registered for each request of the assembly that satisfies
its constraints. The `behaviors` flags add the built-in behaviors, closed, per request: `Exception` for every request,
`Authorization` for `IAuthorizedRequest`, `Caching` for void and response `ICacheableRequest`.

### Explicit

```csharp
services.AddXMediator();

services.AddXRequestHandler<SendEmailCommand, SendEmailHandler>();
services.AddXRequestHandler<GetOrderQuery, Order, GetOrderHandler>();
services.AddXPipelinePreBehavior<GetOrderQuery, AuditPreBehavior>();
services.AddXPipelineBehavior<GetOrderQuery, Order, LoggingBehavior<GetOrderQuery, Order>>();
services.AddXPipelinePostBehavior<GetOrderQuery, Order, MaskingPostBehavior>();
services.AddXRequestHandlerException<GetOrderQuery, Order, GetOrderExceptionHandler>();

// Built-in behaviors, closed per request: Native AOT safe.
services.AddXExceptionBehavior<GetOrderQuery, Order>();
services.AddXAuthorizationBehavior<DeleteOrderCommand, Result>();
services.AddXCachingBehavior<GetProductQuery, Product>();
services.AddSingleton<IPipelinePolicyEvaluator, OrderPolicyEvaluator>();
```

`AddXExceptionBehavior()`, `AddXAuthorizationBehavior()` and `AddXCachingBehavior()` without type arguments register
the built-ins as open generics for every request. They are `[RequiresDynamicCode]`: under Native AOT the container
cannot close an open generic over a value-type response. Every built-in registration adds its behavior once, however
often it is called.

### Assembly scanning (not trimming or AOT safe)

```csharp
services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);
services.AddXPipelineBehaviors(typeof(GetOrderHandler).Assembly);
```

Scanning registers the same services as the generated method, with open generics left open. Pass the assemblies:
without them the calling assembly is scanned, and `Assembly.GetCallingAssembly()` can return another assembly when
the JIT inlines the caller.

---

## 🌊 Stream & Paged Requests

```csharp
public sealed record OrderStreamRequest(int CustomerId) : IStreamRequest<Order>;

public sealed class OrderStreamHandler(IOrderRepository repository) : IStreamRequestHandler<OrderStreamRequest, Order>
{
    public IAsyncEnumerable<Order> HandleAsync(OrderStreamRequest request, CancellationToken cancellationToken = default) =>
        repository.StreamByCustomerAsync(request.CustomerId, cancellationToken);
}

public sealed record ProductPageRequest(int CategoryId) : IStreamPagedRequest<Product>;

public sealed class ProductPageHandler(IProductRepository repository) : IStreamPagedRequestHandler<ProductPageRequest, Product>
{
    public IAsyncPagedEnumerable<Product> HandleAsync(ProductPageRequest request, CancellationToken cancellationToken = default) =>
        AsyncPagedEnumerable.Create(
            repository.StreamByCategoryAsync(request.CategoryId, cancellationToken),
            token => repository.PaginationAsync(request.CategoryId, token));
}

public sealed class StreamTimingBehavior<TRequest, TResponse> : IStreamPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IStreamRequest<TResponse>
{
    public async IAsyncEnumerable<TResponse> HandleAsync(
        TRequest request,
        StreamRequestHandler<TResponse> nextHandler,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        long started = Stopwatch.GetTimestamp();
        await foreach (TResponse item in nextHandler().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }

        Console.WriteLine($"{typeof(TRequest).Name}: {Stopwatch.GetElapsedTime(started)}");
    }
}
```

```csharp
services.AddXStreamRequestHandler<OrderStreamRequest, Order, OrderStreamHandler>();
services.AddXStreamPipelineBehavior<OrderStreamRequest, Order, StreamTimingBehavior<OrderStreamRequest, Order>>();
services.AddXStreamExceptionBehavior<OrderStreamRequest, Order>();
services.AddXStreamPagedRequestHandler<ProductPageRequest, Product, ProductPageHandler>();
services.AddXStreamPagedExceptionBehavior<ProductPageRequest, Product>();

await foreach (Order order in mediator.CreateStreamAsync<OrderStreamRequest, Order>(new OrderStreamRequest(42)))
{
    Console.WriteLine(order.Id);
}
```

The handler is resolved when the stream is created: a missing handler throws from `CreateStreamAsync`. Pre-behaviors
run before the first item. A paged result forwards the source's pagination and disposes the source when disposed.

---

## ⚡ Source Generator

`HandlerSourceGenerator` (package **Xpandables.Generators**) runs in every project that references the package and
declares handlers or behaviors. It writes one file, `{Assembly}HandlerRegistrations.g.cs`:

```csharp
namespace System.Handlers.Generated
{
    public static class ShopOrdersHandlerRegistrations
    {
        public static IServiceCollection AddXShopOrdersHandlers(
            this IServiceCollection services, HandlerBehaviors behaviors = HandlerBehaviors.None)
        {
            // global::Shop.Orders.GetOrderQuery -> global::Shop.Orders.Order (Response)
            HandlerServiceCollectionExtensions.AddXRequestHandler<GetOrderQuery, Order, GetOrderHandler>(services);
            HandlerServiceCollectionExtensions.AddXPipelineBehavior<GetOrderQuery, Order, LoggingBehavior<GetOrderQuery, Order>>(services);

            if ((behaviors & HandlerBehaviors.Exception) != 0)
            {
                HandlerServiceCollectionExtensions.AddXExceptionBehavior<GetOrderQuery, Order>(services);
            }

            return services;
        }
    }
}
```

| Diagnostic | Severity | Meaning |
|------------|----------|---------|
| `XHG001` | Warning | A handler or behavior is not accessible from the generated code (private or protected nested, file-local) and is not registered. |
| `XHG002` | Warning | A generic behavior matches no request of the assembly (shape or constraints) and is not registered. |
| `XHG003` | Info | A request has behaviors but no handler in the assembly; the behaviors are registered, the handler must be registered by its own assembly. |

The 10.0 names `AddXHandlersGenerated()` and `AddMediator()` are still generated, `internal` and `[Obsolete]`, and
forward to `AddX{Assembly}Handlers()` and `AddXMediator()`.

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Handlers` | `IMediator`, `IRequest`, `IRequest<T>`, `IStreamRequest<T>`, `IStreamPagedRequest<T>`, the handler, behavior and exception-handler interfaces, `RequestHandler`, `RequestHandler<T>`, `StreamRequestHandler<T>`, `StreamPagedRequestHandler<T>`, the built-in behaviors, `IAuthorizedRequest`, `IPipelinePrincipalAccessor`, `IPipelinePolicyEvaluator`, `ICacheableRequest`, `HandlerOptions`, `HandlerBehaviors`, `IRequestProvider`, `IRequestResolver` |
| `Microsoft.Extensions.DependencyInjection` | `HandlerServiceCollectionExtensions` |
| `System.Handlers.Generated` *(generated)* | `{Assembly}HandlerRegistrations` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-systemhandlers)

</div>
