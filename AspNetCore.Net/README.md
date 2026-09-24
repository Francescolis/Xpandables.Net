# 📦 AspNetCore.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.AspNetCore.Net.svg)](https://www.nuget.org/packages/Xpandables.AspNetCore.Net)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.AspNetCore.Net.svg)](https://www.nuget.org/packages/Xpandables.AspNetCore.Net)

**ASP.NET Core integration layer — middleware, filters, pipeline behaviors, routing abstractions, and DI extensions for the Xpandables ecosystem**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Result Middleware](#-result-middleware) • [Minimal API Routing](#-minimal-api-routing) • [Event Context Middleware](#-event-context-middleware) • [MVC Integration](#-mvc-integration) • [Pipeline Behaviors](#-pipeline-behaviors) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.AspNetCore.Net** bridges the Xpandables ecosystem (Result pattern, Event sourcing, Handlers) into ASP.NET Core minimal APIs and MVC. Provides `ResultMiddleware` for standardized problem-details error handling, `ResultEndpointFilter` for endpoint result processing, `EventContextMiddleware` for W3C trace context propagation, `IMinimalEndpointRoute` for self-registering route modules, `IUseService` for application startup hooks, and MVC filters (`ControllerResultFilter`, `ControllerResultValidationFilterAttribute`).

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.AspNetCore.Net
```

---

## ✅ Result Middleware

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Register
builder.Services.AddXResultMiddleware();
builder.Services.AddXResultProblemDetails();

var app = builder.Build();

app.UseXResultMiddleware();

// Results are automatically converted to Problem Details responses
app.MapPost("/api/orders", async (CreateOrderRequest request) =>
{
    return Result.Created(order).WithLocation($"/api/orders/{order.Id}");
});

app.Run();
```

An unhandled exception is written as problem details with the status it maps to. The exception message is
used as the title only when the host runs in the Development environment (`IWebHostEnvironment`); otherwise
the title is the status title. When no problem details writer accepts the request (a client that accepts only
`text/html`), the problem details are written as JSON. No `IResultHeaderWriter` registration is required.

### Result Endpoint Filter

```csharp
// Automatically converts Result<T> to IResult:
// - IsSuccess → 200/201/204 with value
// - IsFailure → Problem Details with status code

builder.Services.AddXResultMiddleware();

app.MapPost("/api/orders", handler)
   .WithXResultSupport(); // adds ResultEndpointFilter
```

### Result Header Writer

```csharp
// Writes Result headers (Location, custom headers) to HTTP response
builder.Services.AddXResultHeaderWriter();

app.MapPost("/api/orders", async (CreateOrderRequest request) =>
{
    return Result.Created(order)
        .WithLocation($"/api/orders/{order.Id}")
        .WithHeader("X-Correlation-Id", correlationId);
}).WithXResultSupport();
```

### Result to Problem Details

```csharp
// Convert any Result to RFC 9457 Problem Details
ProblemDetails problem = result.ToProblemDetails(httpContext);
IActionResult actionResult = result.ToActionResult(); // for MVC
```

---

## 🗺️ Minimal API Routing

### Modular Endpoints

```csharp
using Microsoft.AspNetCore.Routing;

public sealed class OrderEndpoints : MinimalEndpointRoute
{
    public override void AddRoutes(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/orders/{id}", GetOrderAsync);
        app.MapPost("/api/orders", CreateOrderAsync);
    }

    public override void AddServices(IServiceCollection services)
    {
        services.AddScoped<IOrderRepository, OrderRepository>();
    }

    private async Task<Order> GetOrderAsync(Guid id, IOrderRepository repo, CancellationToken ct)
        => await repo.GetByIdAsync(id, ct);
}

// Program.cs
builder.Services.AddXMinimalEndpointRoutes(typeof(OrderEndpoints).Assembly);
// or, to call AddServices(services, configuration):
// builder.Services.AddXMinimalEndpointRoutes(builder.Configuration, typeof(OrderEndpoints).Assembly);
var app = builder.Build();
app.UseXMinimalEndpointRoutes(); // calls UseServices, then AddRoutes, on each route
```

`AddServices` is called on an instance created with the route's public parameterless constructor, before
the container exists; a route without one only maps its endpoints.

### Produces Annotations

```csharp
app.MapGet("/api/users/{id}", handler)
   .Produces200OK<User>()
   .Produces404NotFound()
   .Produces400BadRequest()
   .Produces401Unauthorized()
   .Produces500InternalServerError();
```

The content type of a successful response with a body is the one declared for its status
(`Produces200OK<User>()` → `application/json`); a bodiless response gets none, and a failure is written as
`application/problem+json` by the problem details writer.

### Validation

`WithXValidationSupport()` validates the endpoint arguments that implement `IRequiresValidation`. Any
validation result or validation exception stops the endpoint — including an error that names no member (kept
under the `$` key) and a `ResultException`, whose status is kept (a 409 stays a 409). The failure is written as
problem details whatever the order of `WithXValidationSupport()` and `WithXResultSupport()`.

```csharp
builder.Services.AddXResultEndpointValidator(); // keeps any validator, provider or header writer you registered

app.MapPost("/api/orders", handler)
   .WithXValidationSupport()
   .WithXResultSupport();
```

---

## 🌐 Event Context Middleware

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

// Register with W3C trace context support (traceparent header)
builder.Services.AddXEventContextMiddleware();
builder.Services.AddXEventContextMiddleware<CustomEventContextMiddleware>();

var app = builder.Build();
app.UseXEventContextMiddleware();

// Configure header names
builder.Services.Configure<EventContextOptions>(options =>
{
    options.CorrelationIdHeaderName = "traceparent"; // default
    options.CausationIdHeaderName = "X-Causation-Id"; // default
});

// Access in endpoints
app.MapPost("/api/orders", async (IEventContextAccessor context) =>
{
    var correlationId = context.Current.CorrelationId;
    // Automatically populated from traceparent header or Activity.Current.Id
});
```

---

## 🎬 MVC Integration

```csharp
// Register MVC result support
builder.Services.AddXControllerResultMvcOptions();

// Auto-converts Result<T> to IActionResult in MVC controllers
public sealed class OrdersController : ControllerBase
{
    [HttpPost]
    public async Task<Result<Order>> Create(CreateOrderRequest request)
    {
        var order = await _service.CreateOrderAsync(request);
        return Result.Created(order).WithLocation($"/api/orders/{order.Id}");
    }
    // ControllerResultFilter automatically converts to IActionResult
}
```

A failed `Result` becomes problem details with its status; a success without a value becomes an empty response
with its status. `AddXControllerResultMvcOptions()` leaves endpoint routing as the application configured it.

### Validation Filter

```csharp
[ControllerResultValidationFilter]
public sealed class OrdersController : ControllerBase
{
    // Automatically validates IRequiresValidation requests before action execution
}
```

---

## 🔗 Pipeline Behaviors

### Validation Behavior

```csharp
using System.Handlers;

// Validates requests that implement IRequiresValidation before handler execution
builder.Services.AddXValidationBehavior();
```

### Data Unit of Work Behavior

```csharp
// Wraps handler execution in a database transaction
builder.Services.AddXDataUnitOfWorkBehavior();
```

The transaction is committed when the handler succeeds, and rolled back when it throws or returns a failed
`Result`. A request sent while a transaction is already active joins it, and the outer owner commits or rolls
back. With the default `HandlerOptions`, validation runs before the transaction is opened.

### Authorization policies

`IAuthorizedRequest.PolicyName` is evaluated with the application's ASP.NET Core policies once the
evaluator is registered. Without it, a request that names a policy is refused.

```csharp
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("OrderWriter", policy => policy.RequireRole("orders:write"));

builder.Services.AddXAuthorizationBehavior();
builder.Services.AddXHttpContextPrincipalAccessor();  // the user of the current HTTP request
builder.Services.AddXAuthorizationPolicyEvaluator(); // AuthorizationServicePolicyEvaluator

// The request is passed as the resource, so resource-based handlers
// (AuthorizationHandler<TRequirement, DeleteOrderCommand>) receive it.
```

An unauthenticated caller is refused with `UnauthorizedAccessException` (401); an authenticated caller who
lacks a required role or does not satisfy the policy is refused with `ForbiddenAccessException` (403).

---

## 🧩 IUseService / IUseServiceExport

```csharp
using Microsoft.AspNetCore.Builder;

// Self-registering application startup hooks
public sealed class SeedDataService : UseService
{
    public override int Order => 100;

    public override async Task UseServicesAsync(WebApplication application, CancellationToken ct)
    {
        await SeedDatabaseAsync(application.Services, ct);
    }
}

// Program.cs — discovers and runs all IUseService implementations
app.UseXServices(typeof(SeedDataService).Assembly);

// Or use MEF-based export discovery
app.UseXServiceExports();
```

---

## 🔧 All DI Methods

| Method | Description |
|--------|-------------|
| `AddXJsonSerializerOptions()` | Configure JSON serialization options |
| `AddXMinimalEndpointRoutes(assemblies)` | Discover and register `IMinimalEndpointRoute` implementations |
| `AddXResultMiddleware()` | Register Result middleware for problem-details handling |
| `AddXResultProblemDetails()` | Register custom `IProblemDetailsService` |
| `AddXResultHeaderWriter()` | Register header writer for Result headers |
| `AddXResultEndpointValidator()` | Register endpoint argument validator |
| `AddXControllerResultMvcOptions()` | Register MVC result conversion options |
| `AddXEventContextMiddleware()` | Register W3C trace context middleware |
| `AddXValidationBehavior()` | Register the validation pipeline behavior for `IRequiresValidation` requests |
| `AddXDataUnitOfWorkBehavior()` | Register the transaction pipeline behavior for `IRequiresDataUnitOfWork` requests |
| `AddXAuthorizationPolicyEvaluator()` | Evaluate `IAuthorizedRequest.PolicyName` with ASP.NET Core authorization policies |
| `AddXHttpContextPrincipalAccessor()` | Authorize pipeline requests against the user of the current HTTP request |
| `WithXResultSupport()` | Add Result endpoint filter to route handler |
| `WithXValidationSupport()` | Add validation endpoint filter |
| `UseXResultMiddleware()` | Enable Result middleware in pipeline |
| `UseXEventContextMiddleware()` | Enable event context middleware |
| `UseXMinimalEndpointRoutes()` | Enable modular endpoint routes |
| `UseXServices(assemblies)` | Run `IUseService` implementations |
| `UseXServiceExports()` | Run MEF-exported `IUseServiceExport` implementations |
| `Produces200OK<T>()`, `Produces400BadRequest()`, etc. | OpenAPI metadata annotations |

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `Microsoft.AspNetCore` | `EventContextMiddleware`, `EventContextOptions` |
| `Microsoft.AspNetCore.Http` | `ResultMiddleware`, `ResultEndpointFilter`, `ResultEndpointValidationFilter`, `ResultHeaderWriter`, `ResultEndpointValidator`, `ResultProblemDetailsService`, `ResultExtensions`, `HttpContextExtensions`, `IResultHeaderWriter`, `IResultEndpointValidator` |
| `Microsoft.AspNetCore.Routing` | `IMinimalEndpointRoute`, `MinimalEndpointRoute` |
| `Microsoft.AspNetCore.Mvc` | `ControllerResultMvcOptions` |
| `Microsoft.AspNetCore.Mvc.Filters` | `ControllerResultFilter`, `ControllerResultValidationFilterAttribute` |
| `Microsoft.AspNetCore.Builder` | `IUseService`, `IUseServiceExport`, `UseService`, `UseServiceExport` |
| `System.Handlers` | `ValidationBehavior<TRequest, TResponse>`, `DataUnitOfWorkBehavior<TRequest, TResponse>`, `AuthorizationServicePolicyEvaluator`, `HttpContextPrincipalAccessor` |
| `Microsoft.Extensions.DependencyInjection` | `ServiceCollectionExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
