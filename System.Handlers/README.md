# 📦 System.Handlers

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Handlers.svg)](https://www.nuget.org/packages/Xpandables.Handlers)

**Mediator, request handlers and pipeline behaviors for requests, streams and paged streams — Native AOT ready with Xpandables.Generators**

[Overview](#-overview) • [Getting Started](#-getting-started) • [Requests & Handlers](#-requests--handlers) • [Pipeline](#-pipeline) • [Built-in Behaviors](#-built-in-behaviors) • [Mediator](#-mediator) • [Pipeline Order](#-pipeline-order) • [Registration](#-registration) • [Stream & Paged](#-stream--paged-requests) • [Source Generator](#-source-generator)

---

## 📋 Overview

**Xpandables.Handlers** dispatches four request shapes to their handler through a pipeline of behaviors:

| Shape | Request | Handler | Mediator |
|-------|---------|---------|----------|
| Void | `IRequest` | `IRequestHandler<TRequest>` | `SendAsync<TRequest>` |
| Response | `IRequest<TResponse>` | `IRequestHandler<TRequest, TResponse>` | `SendAsync<TRequest, TResponse>` / `SendAsync<TResponse>` |
| Stream | `IStreamRequest<TResponse>` | `IStreamRequestHandler<TRequest, TResponse>` | `CreateStreamAsync<TRequest, TResponse>` / `CreateStreamAsync<TResponse>` |
| Paged stream | `IStreamPagedRequest<TResponse>` | `IStreamPagedRequestHandler<TRequest, TResponse>` | `CreateStreamPagedAsync<TRequest, TResponse>` / `CreateStreamPagedAsync<TResponse>` |

Every request interface derives from the marker `IRequestBase`; request types are classes (records included).

Every shape runs its pre-behaviors, then its behaviors (outermost first), the handler, and its post-behaviors. Three
behaviors are built in: exception handling, authorization and caching. Everything is registered with closed types —
by hand, or by the `AddX{Assembly}Handlers` method that [Xpandables.Generators](../System.Generators/README.md), which
comes with this package, writes at compile time — so the mediator and the pipelines run under trimming and Native AOT
without reflection.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Handlers
```

```csharp
using System.Handlers;
using System.Handlers.Generated;

using Microsoft.Extensions.DependencyInjection;

// The mediator, then every handler and behavior of the assembly "Shop.Orders", with the built-in
// behaviors registered per request, closed: nothing is discovered at run time.
services.AddXMediator();
services.AddXShopOrdersHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization | HandlerBehaviors.Caching);

// Required by the authorization behavior: where the current user comes from.
services.AddScoped<IPipelinePrincipalAccessor, HttpContextPrincipalAccessor>();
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

Stream and paged-stream requests are described in [Stream & Paged Requests](#-stream--paged-requests).

---

## 🔗 Pipeline

| Stage | Void | Response | Stream | Paged stream |
|-------|------|----------|--------|--------------|
| Pre-behavior | `IPipelinePreBehavior<TRequest>` | same | same | same |
| Behavior | `IPipelineBehavior<TRequest>` | `IPipelineBehavior<TRequest, TResponse>` | `IStreamPipelineBehavior<TRequest, TResponse>` | `IStreamPagedPipelineBehavior<TRequest, TResponse>` |
| Next delegate | `RequestHandler` | `RequestHandler<TResponse>` | `StreamRequestHandler<TResponse>` | `StreamPagedRequestHandler<TResponse>` |
| Post-behavior | `IPipelinePostBehavior<TRequest>` | `IPipelinePostBehavior<TRequest, TResponse>` | `IStreamPipelinePostBehavior<TRequest, TResponse>` | `IStreamPagedPipelinePostBehavior<TRequest, TResponse>` |
| Exception handler | `IRequestHandlerException<TRequest>` | `IRequestHandlerException<TRequest, TResponse>` | same | same |

For each dispatch the pipeline resolves, from the scoped provider, the handler and every registered pre-behavior,
behavior and post-behavior of the request, and runs, outermost first:

1. the behaviors ordered below `HandlerOptions.PreBehaviorsOrder` (35): exception, authorization, idempotency,
   validation, caching;
2. the pre-behaviors, one after the other;
3. the other behaviors — the unit of work (40), then every behavior without a configured order — each calling the
   next through `nextHandler`;
4. the handler then, for void and response requests, the post-behaviors one after the other, each receiving (and able
   to replace) the response.

A pre-behavior therefore never runs for a caller the authorization behavior refuses, for a request the validation
behavior rejects, or on a cache hit; a pre- or post-behavior failure reaches the exception behavior; the post-behaviors
run inside the unit of work, before it commits, and a failure in the chain skips them. For streams, the pre-behaviors
run on the first enumeration step (the sequence is returned at once), and each post-behavior wraps the whole sequence,
the first one outermost.

The pipeline of a request type is known after its first dispatch in a container: the kinds of behaviors it has and
their order (registrations are fixed once the container is built; a container that adds registrations per scope is
not supported). Later dispatches do not resolve a kind that has no behavior and do not compute the order again; a
request type with no behavior of any kind goes straight to its handler.
A behavior may call `nextHandler` more than once (a retry): each call runs the rest of the chain again.

A behavior wraps the rest of the pipeline; `nextHandler` runs it:

```csharp
public sealed class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    public async ValueTask<TResponse> HandleAsync(
        TRequest context,
        RequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling {Request}", typeof(TRequest).Name);
        TResponse response = await nextHandler().ConfigureAwait(false);
        logger.LogInformation("Handled {Request}", typeof(TRequest).Name);
        return response;
    }
}
```

A pre-behavior serves every shape; a post-behavior can replace the response:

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

---

## 🧱 Built-in Behaviors

| Behavior | Applies to | What it does |
|----------|------------|--------------|
| `ExceptionBehavior<>`, `ExceptionBehavior<,>`, `StreamExceptionBehavior<,>`, `PagedExceptionBehavior<,>` | every request | Hands a failure to the request's `IRequestHandlerException<…>`, whose result becomes the response (streams end with that one item). |
| `AuthorizationBehavior<>`, `AuthorizationBehavior<,>`, `StreamAuthorizationBehavior<,>`, `PagedAuthorizationBehavior<,>` | `IAuthorizedRequest` | Checks authentication, roles and policy before the handler runs. |
| `CachingBehavior<>`, `CachingBehavior<,>` | `ICacheableRequest` (void and response) | Caches the response in `IMemoryCache`; de-duplicates a void request. |

Each is registered per request with closed types: by the generated method's `HandlerBehaviors` flags, or with the
`AddX…Behavior` methods listed under [Registration](#-registration).

### Exception handling

```csharp
public sealed class GetOrderExceptionHandler : IRequestHandlerException<GetOrderQuery, Order>
{
    public ValueTask<Order> HandleAsync(GetOrderQuery request, Exception exception, CancellationToken cancellationToken = default) =>
        exception is TimeoutException
            ? ValueTask.FromResult(Order.Empty)                  // a fallback response
            : throw new KeyNotFoundException("Order unavailable.", exception); // propagates as is
}
```

- The exception handler is resolved optionally. **Without one**, the behavior is a pass-through: a void or response
  request lets the original exception propagate with its stack trace, and a stream or paged stream is passed through
  untouched.
- **Every exception is handed over** except an `OperationCanceledException` raised while the request's
  `CancellationToken` is cancelled: a cancelled request stays cancelled.
- The exception behavior is outermost by default (order 0), so it also receives the failures of the behaviors inside
  it, such as authorization and validation.
- For a void request (`IRequestHandlerException<TRequest>`) the handler only observes the failure: when it returns,
  the request completes normally.
- **An exception the handler throws propagates unchanged**. Rethrowing the received exception (`throw exception;`)
  propagates it with its original stack trace.
- **Streams**: a failure of the handler call, of `GetAsyncEnumerator` or of any `MoveNextAsync` ends the stream with
  the one recovered item; the items already produced stay produced.
- **Paged streams**: the same, and the pagination is the source's; when the handler call itself failed, the
  pagination describes the one recovered item (a total count of 1). Disposing the result disposes the source, once.

### Authorization

```csharp
public sealed record DeleteOrderCommand(Guid OrderId) : IRequest<Result>, IAuthorizedRequest
{
    public IReadOnlyCollection<string> RequiredRoles => ["Admin"];

    public string? PolicyName => "OrderWriter";
}

// Supplies the current user; register it as a service. In ASP.NET Core, read HttpContext.User.
public sealed class HttpContextPrincipalAccessor(IHttpContextAccessor accessor) : IPipelinePrincipalAccessor
{
    public ClaimsPrincipal? Principal => accessor.HttpContext?.User;
}

// Evaluates PolicyName; register it as a service. In ASP.NET Core, forward to IAuthorizationService.
public sealed class OrderPolicyEvaluator : IPipelinePolicyEvaluator
{
    public ValueTask<bool> EvaluateAsync(
        ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken) =>
        ValueTask.FromResult(policyName == "OrderWriter" && principal.HasClaim("department", "sales"));
}
```

`IAuthorizedRequest` has two members with defaults: `PolicyName` (`null`: no policy) and `RequiredRoles` (empty: no
role). The checks run in this order:

| Check | Failure |
|-------|---------|
| `IPipelinePrincipalAccessor.Principal` is set and its identity is authenticated | `AuthenticationException` (401) |
| When `RequiredRoles` is not empty, the principal is in **at least one** of them (`IsInRole`) | `UnauthorizedAccessException` (403) |
| When `PolicyName` is not null or empty, the registered `IPipelinePolicyEvaluator` returns `true` | `UnauthorizedAccessException` (403) |

`IPipelinePrincipalAccessor` is required: the behavior cannot be resolved without it. `IPipelinePolicyEvaluator` is
optional; a request that names a policy is denied (403) when none is registered (fail closed). The evaluator receives
the request as the resource.

For streams and paged streams, authentication and roles are checked when the pipeline is composed (the built-in
behaviors outside it call it at once) — when the stream is created;
a policy is evaluated on the first `MoveNextAsync` (or
`GetPaginationAsync`), before the handler's sequence is requested. A stream evaluates its policy again on each
enumeration. For a paged stream, once the check passes and the handler's sequence is obtained, the returned sequence
keeps it (its views and later enumerations share it); a denied, cancelled or failed attempt is evaluated again on the
next use of that sequence. Each request builds its own sequence and checks again.

### Caching

```csharp
public sealed record GetProductQuery(int ProductId) : IRequest<Product>, ICacheableRequest
{
    public string CacheKey => ProductId.ToString(CultureInfo.InvariantCulture);

    public TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(10);

    // Optional: the default caches everything but a result that is not a success (2xx).
    public bool ShouldCache(object? response) => response is Product { IsDiscontinued: false };
}
```

| Member | Default | Meaning |
|--------|---------|---------|
| `CacheKey` | — (required) | Identifies the result among the requests of the same type. |
| `AbsoluteExpirationRelativeToNow` | 5 minutes | Lifetime of the entry. |
| `ShouldCache(object? response)` | `true` except for a result that is not a success (2xx): a failure, or a redirect | Whether a response is stored; `null` is stored too. |

- Entries live in `IMemoryCache` under `"{request type full name}:{CacheKey}"`, so two request types never share an
  entry. Each entry has a size of 1, so an `IMemoryCache` with a `SizeLimit` accepts it.
- **Response request**: a hit returns the cached response (a cached `null` included) without calling the behaviors
  inside the caching behavior or the handler; a miss runs them and stores the response when `ShouldCache` allows it.
- **Void request**: the behavior de-duplicates. Once a request completed, a request of the same type and `CacheKey` is
  skipped until the entry expires. A failed request is not recorded; `ShouldCache` is not consulted.
- Pre- and post-behaviors run inside the caching behavior: a hit runs neither, and the cached response is the one the
  post-behaviors returned.
- Concurrent requests with the same key are not coalesced: each one that misses runs the rest of the pipeline, and the
  last to complete writes the entry.
- `AddXCachingBehavior` also calls `AddMemoryCache()`.
- Authorization (order 10) runs before caching (order 30), so a cached response is never returned to a caller who is
  not authorized.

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

- `IMediator` is scoped and dispatches with the provider of its scope. Every method reports `ArgumentNullException`
  for a `null` request (through the returned task for `SendAsync`).
- Every failure of `SendAsync`, the container's included, is reported through the returned task.
- **Typed dispatch** (`SendAsync<TRequest>`, `SendAsync<TRequest, TResponse>`, `CreateStreamAsync<TRequest, TResponse>`,
  `CreateStreamPagedAsync<TRequest, TResponse>`) builds the pipeline of `TRequest`; a missing handler throws
  `InvalidOperationException` from the container.
- **Untyped dispatch** (`SendAsync<TResponse>`, `CreateStreamAsync<TResponse>`, `CreateStreamPagedAsync<TResponse>`)
  finds the pipeline of the request's run-time type through `IRequestProvider`, a singleton map from request type to
  `IRequestResolver` frozen once for the container. The resolvers are registered by
  `AddXRequestHandler<TRequest, TResponse, THandler>`, `AddXStreamRequestHandler` and `AddXStreamPagedRequestHandler`
  (and by the generated method), or directly with `AddXRequestResolver`, `AddXStreamRequestResolver` and
  `AddXStreamPagedRequestResolver`. The lookup is by the exact run-time type, and the call's `TResponse` must be the
  one the resolver was registered with: a request type without a resolver of that kind throws
  `InvalidOperationException` (no handler, stream handler or paged stream handler registered), and a call made through
  a covariant view (`IRequest<object>` for an `IRequest<Order>`) throws `InvalidOperationException` naming the response
  type its handler returns. A void request is always
  dispatched typed. When several resolvers target one request type, the last registered wins.
- The mediator makes its scoped `IServiceProvider` ambient (`RequestScopeAccessor.Current`, from
  [Xpandables.Net](../System.Net/README.md)) for the whole dispatch, including every step of the enumeration and
  pagination of a stream after the method returned. Singleton services can resolve the request's scoped services
  through it.
  - Entering it is one `AsyncLocal` write per dispatch (and per stream step); a dispatch whose caller already has the
    provider ambient (a nested dispatch, or a unit of work that opened it once) writes nothing.
  - `HandlerOptions.FlowRequestScope` (`true` by default) turns it off: an application whose pipeline never reads
    `RequestScopeAccessor.Current` sets it to `false`, a dispatch then writes nothing, and a stream is the pipeline's
    sequence itself. The pipeline then sees whatever provider the caller has ambient, possibly another scope's or none.

```csharp
services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
```

---

## 🔢 Pipeline Order

Behaviors run outermost first by `HandlerOptions.BehaviorOrders`. The default order (`HandlerOptions.Default`), for
every shape:

| Order | Behaviors |
|-------|-----------|
| 0 | exception behaviors |
| 10 | authorization behaviors |
| 15 | a behavior named `IdempotencyBehavior` |
| 20 | a behavior named `ValidationBehavior`, `StreamValidationBehavior` or `PagedValidationBehavior` |
| 30 | caching behaviors |
| 35 | the pre-behaviors (`HandlerOptions.PreBehaviorsOrder`) |
| 40 | a behavior named `DataUnitOfWorkBehavior` |

```text
ExceptionBehavior                          0
 └ AuthorizationBehavior                  10
    └ IdempotencyBehavior                 15
       └ ValidationBehavior               20
          └ CachingBehavior               30
             └ pre-behaviors              35  HandlerOptions.PreBehaviorsOrder
                └ DataUnitOfWorkBehavior  40
                   └ behaviors without an order, in registration order
                      └ handler, then post-behaviors
```

- Each `HandlerOptions.PipelineOrder` matches a behavior by `BehaviorType` (a generic type definition such as
  `typeof(LoggingBehavior<,>)` matches every closed form; a closed or non-generic type matches itself) or, when
  `BehaviorType` is not set, by `PipelineName`: the simple type name without namespace or generic arity, for a type you
  cannot reference. Two behaviors with the same simple name in different namespaces both match.
- A lower `Order` runs first (outermost). Behaviors with the same order keep their registration order.
- A behavior the configured `BehaviorOrders` do not match keeps its order from `HandlerOptions.Default`, so custom
  options do not need to repeat the defaults; a behavior matched by neither runs after all the ordered ones, in
  registration order.
- `PreBehaviorOrders` and `PostBehaviorOrders` order the pre- and post-behaviors the same way; they are empty by
  default (registration order).
- `PreBehaviorsOrder` places the pre-behaviors among the behaviors: a behavior ordered below it runs before them, the
  others after them.

`AddXMediator` registers `HandlerOptions.Default`. To change the order, replace the options — from the defaults with a
`with` expression, or with an instance:

```csharp
services.AddXHandlerOptions(options => options with
{
    BehaviorOrders =
    [
        .. options.BehaviorOrders,
        new() { BehaviorType = typeof(LoggingBehavior<,>), Order = 5 },
    ],
});

services.AddXHandlerOptions(new HandlerOptions
{
    BehaviorOrders = [new() { PipelineName = "AuditBehavior", Order = 15 }],
});
```

`AddXHandlerOptions(Func<HandlerOptions, HandlerOptions>)` hands the function `HandlerOptions.Default` (not the options
registered so far) and throws `InvalidOperationException` when it returns `null`. Each `AddXHandlerOptions` call
replaces the registered options, before or after `AddXMediator`, which does not overwrite them.

---

## 🔧 Registration

### Generated (Native AOT)

`services.AddX{Assembly}Handlers(HandlerBehaviors behaviors = HandlerBehaviors.None)` registers every handler,
behavior, pre- and post-behavior and exception handler of the assembly, for every shape, with closed types. A generic
behavior such as `LoggingBehavior<TRequest, TResponse>` is registered for each request of the assembly that satisfies
its shape and constraints. The `behaviors` flags add the built-in behaviors, closed, per request of the assembly:

| `HandlerBehaviors` | Registers |
|--------------------|-----------|
| `None` | no built-in behavior |
| `Exception` | the exception behavior, for every request |
| `Authorization` | the authorization behavior, for the requests implementing `IAuthorizedRequest` |
| `Caching` | the caching behavior, for the void and response requests implementing `ICacheableRequest` |
| `Validation` | the validation behavior of [Xpandables.AspNetCore.Net](../AspNetCore.Net/README.md), for the requests of every shape implementing `IRequiresValidation` |
| `DataUnitOfWork` | the unit-of-work behavior of Xpandables.AspNetCore.Net, for the void and response requests implementing `IRequiresDataUnitOfWork` |

`Validation` and `DataUnitOfWork` are written only in an assembly that references Xpandables.AspNetCore.Net (usually
the web host). There they cover the host's requests and those of the referenced libraries that do not reference it,
so the application layer gets them from the host's `AddX{Host}Handlers` call with these flags.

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
services.AddScoped<IPipelinePrincipalAccessor, HttpContextPrincipalAccessor>();
services.AddSingleton<IPipelinePolicyEvaluator, OrderPolicyEvaluator>();
```

All methods are extensions of `IServiceCollection` in `HandlerServiceCollectionExtensions`
(namespace `Microsoft.Extensions.DependencyInjection`):

| Purpose | Void | Response | Stream | Paged stream |
|---------|------|----------|--------|--------------|
| Handler | `AddXRequestHandler<TRequest, THandler>` | `AddXRequestHandler<TRequest, TResponse, THandler>` | `AddXStreamRequestHandler<TRequest, TResponse, THandler>` | `AddXStreamPagedRequestHandler<TRequest, TResponse, THandler>` |
| Pre-behavior | `AddXPipelinePreBehavior<TRequest, TBehavior>` | same | same | same |
| Behavior | `AddXPipelineBehavior<TRequest, TBehavior>` | `AddXPipelineBehavior<TRequest, TResponse, TBehavior>` | `AddXStreamPipelineBehavior<…>` | `AddXStreamPagedPipelineBehavior<…>` |
| Post-behavior | `AddXPipelinePostBehavior<TRequest, TBehavior>` | `AddXPipelinePostBehavior<TRequest, TResponse, TBehavior>` | `AddXStreamPipelinePostBehavior<…>` | `AddXStreamPagedPipelinePostBehavior<…>` |
| Exception handler | `AddXRequestHandlerException<TRequest, THandler>` | `AddXRequestHandlerException<TRequest, TResponse, THandler>` | `AddXStreamRequestHandlerException<…>` | `AddXStreamPagedRequestHandlerException<…>` |
| Exception behavior | `AddXExceptionBehavior<TRequest>` | `AddXExceptionBehavior<TRequest, TResponse>` | `AddXStreamExceptionBehavior<TRequest, TResponse>` | `AddXStreamPagedExceptionBehavior<TRequest, TResponse>` |
| Authorization behavior | `AddXAuthorizationBehavior<TRequest>` | `AddXAuthorizationBehavior<TRequest, TResponse>` | `AddXStreamAuthorizationBehavior<TRequest, TResponse>` | `AddXStreamPagedAuthorizationBehavior<TRequest, TResponse>` |
| Caching behavior | `AddXCachingBehavior<TRequest>` | `AddXCachingBehavior<TRequest, TResponse>` | — | — |
| Untyped dispatch | — | `AddXRequestResolver<TRequest, TResponse>` | `AddXStreamRequestResolver<TRequest, TResponse>` | `AddXStreamPagedRequestResolver<TRequest, TResponse>` |

The response, stream and paged handler registrations also register the resolver for untyped dispatch.
`AddXMediator()` registers `IMediator`, `IRequestProvider` and `HandlerOptions.Default`;
`AddXHandlerOptions(...)` replaces the options.

### Lifetimes and repeated registration

| Service | Lifetime | Registered again |
|---------|----------|------------------|
| `IMediator` | scoped | ignored |
| `IRequestProvider`, `IRequestResolver`, `HandlerOptions` | singleton | ignored (`AddXHandlerOptions` replaces) |
| Handlers, exception handlers | scoped, or the `lifetime` passed (`AddXRequestHandler<TRequest, THandler>(ServiceLifetime.Singleton)`) | ignored: the first registration for a request wins, so register yours before the generated `AddX{Assembly}Handlers` to choose its lifetime |
| Pre-behaviors, behaviors, post-behaviors (built-in or yours) | scoped | a behavior type is added once per request, however often it is registered — also after `XTryDecorate` wrapped it |

A second call of the generated `AddX{Assembly}Handlers` therefore registers nothing more. Registration is always
explicit and closed: the library does not scan assemblies or register open generic types, which need run-time
reflection that trimming and Native AOT do not support; the generated method writes those closed calls for you. The
registration methods annotate their implementation types with `[DynamicallyAccessedMembers(PublicConstructors)]`, so
the trimmer keeps their constructors.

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
        TRequest context,
        StreamRequestHandler<TResponse> nextHandler,
        [EnumeratorCancellation] CancellationToken cancellationToken)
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

IAsyncPagedEnumerable<Product> page = mediator.CreateStreamPagedAsync<ProductPageRequest, Product>(new ProductPageRequest(7));
Pagination pagination = await page.GetPaginationAsync();
```

- The handler and behaviors are resolved when the stream is created: a missing handler throws from
  `CreateStreamAsync` / `CreateStreamPagedAsync`. Nothing is enumerated until the caller does.
- Without pre-behaviors the pipeline is composed at the call. With pre-behaviors, the behaviors ordered below
  `PreBehaviorsOrder` are composed at the call; the pre-behaviors run, and the rest of the pipeline is composed, on the
  first `MoveNextAsync` of each enumeration of a stream; for a paged stream, once, on its first
  `MoveNextAsync` or `GetPaginationAsync` (its views and later enumerations share the result). For a paged stream,
  cancelling the request or that first use cancels them, and a composition that failed runs them again on the next
  use.
- Stream post-behaviors receive the sequence and return a (possibly wrapped) sequence; the first one is outermost.
- A paged result forwards the source's pagination and disposes the source when disposed.

---

## ⚡ Source Generator

`HandlerSourceGenerator` (package **Xpandables.Generators**, a dependency of Xpandables.Handlers) runs in every project
that references Xpandables.Handlers. In an assembly that declares handlers or behaviors, or that references
Xpandables.AspNetCore.Net and receives the marked requests of the libraries it references, it writes one file,
`{Assembly}HandlerRegistrations.g.cs` (abridged here: the file uses `global::` names throughout):

```csharp
namespace System.Handlers.Generated
{
    public static class ShopOrdersHandlerRegistrations
    {
        public static IServiceCollection AddXShopOrdersHandlers(
            this IServiceCollection services, HandlerBehaviors behaviors = HandlerBehaviors.None)
        {
            ArgumentNullException.ThrowIfNull(services);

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

What it collects:

- Concrete, non-static classes and records (not record structs) implementing a handler, behavior, pre-behavior,
  post-behavior or exception-handler interface, for every shape; a partial type is read once.
- Generic behaviors whose type parameters are those of their pipeline interface (`LoggingBehavior<TRequest, TResponse>
  : IPipelineBehavior<TRequest, TResponse>`): closed for every request of the assembly whose shape and type arguments
  satisfy the constraints. A generic pre-behavior with one type parameter serves every shape.
- The requests the assembly declares or handles, for the built-in behaviors selected by `HandlerBehaviors`.
- A request with behaviors but no handler in the assembly keeps its behaviors; its handler is registered by the
  assembly that declares it.

| Diagnostic | Severity | Meaning |
|------------|----------|---------|
| `XHG001` | Warning | A handler or behavior cannot be referenced by the generated code (private or protected nested, file-local, nested in a generic type, `[Obsolete]` as an error, or its request or response type is not accessible) and is not registered. |
| `XHG002` | Warning | A generic behavior matches no request of the assembly (shape or constraints) and is not registered. |
| `XHG003` | Info | A request has behaviors but no handler in the assembly; the behaviors are registered, the handler must be registered by its own assembly. |
| `XHG004` | Warning | A request implements a marker that no built-in behavior applies to its shape (`IRequiresDataUnitOfWork` on a stream or paged request, or either marker on a value type): it is not applied. |
| `XGN001` | Warning | The generated class has the same name as one generated in a referenced assembly whose name maps to the same identifier (`My.App` and `MyApp`): rename one of the assemblies. |

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Handlers` | `IMediator`; `IRequestBase`, `IRequest`, `IRequest<T>`, `IStreamRequest<T>`, `IStreamPagedRequest<T>`; the handler, behavior and exception-handler interfaces; `RequestHandler`, `RequestHandler<T>`, `StreamRequestHandler<T>`, `StreamPagedRequestHandler<T>`; the built-in behaviors; `IAuthorizedRequest`, `IPipelinePrincipalAccessor`, `IPipelinePolicyEvaluator`; `ICacheableRequest`; `HandlerOptions`, `HandlerBehaviors`; `IRequestProvider`, `IRequestResolver`, `IRequestResolver<TRequest, TResponse>`, `IStreamRequestResolver<TRequest, TResponse>`, `IStreamPagedRequestResolver<TRequest, TResponse>` |
| `Microsoft.Extensions.DependencyInjection` | `HandlerServiceCollectionExtensions` |
| `System.Handlers.Generated` *(generated)* | `{Assembly}HandlerRegistrations` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE.txt) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-systemhandlers)

</div>
