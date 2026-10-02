# 📦 AspNetCore.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.AspNetCore.Net.svg)](https://www.nuget.org/packages/Xpandables.AspNetCore.Net)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.AspNetCore.Net.svg)](https://www.nuget.org/packages/Xpandables.AspNetCore.Net)

**ASP.NET Core integration layer — middleware, filters, pipeline behaviors, routing abstractions, and DI extensions for the Xpandables ecosystem**

[Getting Started](#-getting-started) • [Native AOT](#-native-aot) • [Result Middleware](#-result-middleware) • [Endpoint Validation](#%EF%B8%8F-endpoint-validation) • [Minimal API Routing](#%EF%B8%8F-minimal-api-routing) • [Event Context Middleware](#-event-context-middleware) • [Pipeline Behaviors](#-pipeline-behaviors) • [IUseService](#-iuseservice) • [DI Methods](#-all-di-methods)

---

## 📋 Overview

**Xpandables.AspNetCore.Net** bridges the Xpandables ecosystem (Result pattern, event sourcing, handlers) into ASP.NET Core minimal APIs: `ResultMiddleware` and `ResultEndpointFilter` turn results and exceptions into responses and problem details, `ResultEndpointValidationFilter` validates `IRequiresValidation` arguments, `EventContextMiddleware` propagates correlation, `IMinimalEndpointRoute` groups routes in modules, `IUseService` runs startup hooks, and the validation, unit-of-work and authorization pieces plug into the Xpandables.Handlers pipeline.

The package is Native AOT compatible: its registrations are generated (Xpandables.Generators flows with it) and nothing in it uses reflection. MVC support lives in [Xpandables.AspNetCore.Mvc](../AspNetCore.Mvc/README.md), which is not Native AOT compatible (ASP.NET Core MVC is not).

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.AspNetCore.Net
```

Xpandables.Generators comes with the package: no separate install.

```csharp
var builder = WebApplication.CreateSlimBuilder(args);

builder.Services
    .AddXJsonSerializerOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default))
    .AddXResultMiddleware()
    .AddXResultProblemDetails()
    .AddXResultEndpointValidator()
    .AddXValidator<CreateOrder, CreateOrderValidator>()
    .AddXMinimalEndpointRoutesGenerated()   // generated: every IMinimalEndpointRoute of the application
    .AddXServicesGenerated();               // generated: every IAddService

var app = builder.Build();

app.UseXResultMiddleware();
await app.UseXServicesGeneratedAsync();     // generated: every IUseService, in ascending Order
app.UseXMinimalEndpointRoutes();

await app.RunAsync();
```

---

## ⚡ Native AOT

- **Registrations are generated.** `AddXMinimalEndpointRoutesGenerated()`, `AddXServicesGenerated()`,
  `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` and `AddX{Assembly}Handlers(behaviors)` are emitted in
  your application by Xpandables.Generators; nothing is discovered by scanning assemblies.
- **JSON metadata.** `AddXJsonSerializerOptions` adds the library's own source-generated metadata
  (`ResultJsonContext`, `ElementCollectionContext`, `ElementEntryContext`) to the HTTP JSON options and registers them
  as `JsonSerializerOptions` and `IJsonSerializerContext`. Add your own context for your payloads, including every
  `Result<T>` an endpoint returns: the Request Delegate Generator asks for that metadata when it builds the endpoint.

  ```csharp
  [JsonSerializable(typeof(CreateOrder))]
  [JsonSerializable(typeof(Order))]
  [JsonSerializable(typeof(Result<Order>))]
  internal sealed partial class AppJsonContext : JsonSerializerContext;
  ```

  System.Text.Json reads `DateOnly` and `TimeOnly` natively: no converter to add.
- **Validators are registered explicitly** with `AddXValidator<TArgument, TValidator>()` (Xpandables.Validations).
- **One open-generic registration remains**: `AddXLazyResolved()` registers `Lazy<>`, closed by the container at run
  time; under Native AOT it works for reference types only (`Lazy<int>` fails). Every other registration is closed.

---

## ✅ Result Middleware

```csharp
builder.Services.AddXResultMiddleware();
builder.Services.AddXResultProblemDetails();

app.UseXResultMiddleware();

app.MapPost("/api/orders", (CreateOrder request) =>
    Result.Created(order).WithLocation($"/api/orders/{order.Id}"))
   .WithXResultSupport();
```

A failure is written the same way from the middleware, the endpoint filter and the validator:

1. the registered `IResultHeaderWriter` (or the default `ResultHeaderWriter`) writes the status and the result's headers;
2. `IProblemDetailsService.TryWriteAsync` writes the problem details (`AddXResultProblemDetails()` registers one that
   fills them from the result: `HttpValidationProblemDetails` with the member errors for a 4xx);
3. when no writer accepts the request, `TypedResults.Problem` writes them as `application/problem+json`.

An exception caught by `ResultMiddleware` becomes a result with the mapped status (403 for
`UnauthorizedAccessException`, 404 for `KeyNotFoundException`…) and the registered status texts
(`IHttpStatusCodeExtension`). A request the client aborted is not answered (the exception goes back to the host);
any other cancellation is 504 when it wraps a `TimeoutException`, 500 otherwise. The exception message reaches the
problem title — and a `BadHttpRequestException`'s message its error, keyed by the parameter name — only when the host's
`IWebHostEnvironment.IsDevelopment()`; a host without one is production.

`ResultMiddleware` and `ResultEndpointFilter` work without `AddXResultProblemDetails()`: the problem details are then
written as JSON. With it, `UseExceptionHandler` is answered with the exception's mapped status too (ASP.NET Core
supplies a bare 500, which the service replaces), while a status the application chose
(`ExceptionHandlerOptions.StatusCodeSelector`, an `IExceptionHandler`) and problem details it filled itself are kept.

### Result Endpoint Filter

`WithXResultSupport()` adds `ResultEndpointFilter`: a successful `Result` is written with its status, headers and value;
a failure as above. A content type is set only for a success with a value: the one the endpoint declares for that
status (`Produces…`), else the framework default. A `string` value is written as text (`text/plain; charset=utf-8`,
unless a non-JSON type is declared), as minimal APIs write strings.

It also rewrites the response metadata (OpenAPI): a `Result<T>` endpoint is described as returning `T` (`text/plain`
for a string), a `Result` endpoint as returning no body. The failure statuses depend on the endpoint: declare them
with `Produces400BadRequest()`, `Produces404NotFound()`…

### Result Header Writer

```csharp
builder.Services.AddXResultHeaderWriter();                     // TryAdd: keeps one registered earlier
builder.Services.AddXResultHeaderWriter<CustomHeaderWriter>(); // replaces it
```

`ResultHeaderWriter` writes the status, the `Location` of a success (escaped: non-ASCII characters percent-encoded, the
host in IDN form) and the result's headers; a header whose name is not an RFC 9110 token, or whose value holds
anything but visible ASCII, space and tab, is dropped (Kestrel rejects it). It writes no `WWW-Authenticate` challenge: a 401 from a result carries none, the authentication handler
owns the challenge (`Results.Challenge()`).

### Result to Problem Details

```csharp
ProblemDetails problem = result.ToProblemDetails(httpContext);
```

---

## 🛡️ Endpoint Validation

```csharp
public sealed record CreateOrder(string Name) : IRequiresValidation;

public sealed class CreateOrderValidator : Validator<CreateOrder>
{
    public override IReadOnlyCollection<ValidationResult> Validate(CreateOrder instance) =>
        string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required.", ["Name"])] : [];
}

builder.Services.AddXResultEndpointValidator();   // TryAdd: keeps a validator or provider registered earlier
builder.Services.AddXValidator<CreateOrder, CreateOrderValidator>();

app.MapPost("/api/orders", (CreateOrder request) => Result.Created(request))
   .WithXValidationSupport()
   .WithXResultSupport();
```

`ResultEndpointValidator` validates each `IRequiresValidation` argument before the endpoint runs. A failure — with or
without member errors, or a `ResultException` with its own status — stops the endpoint and is written as problem
details (400 with the member errors by default), whatever the order of the filters. An `IRequiresValidation` argument
without a registered validator throws `InvalidOperationException` naming the `AddXValidator<…>` call to add.

- Every validator registered for a type runs (they are composed); validators are resolved from the request scope, so
  they can depend on scoped services (a `DbContext` for a uniqueness check).
- A type validated by its DataAnnotations attributes gets a generated validator (Xpandables.Validations), registered by
  the generated `services.AddX{Assembly}Validators()`, which also registers the assembly's validator classes.

---

## 🗺️ Minimal API Routing

### Modular Endpoints

```csharp
using Microsoft.AspNetCore.Routing;

public sealed class OrderEndpoints(TimeProvider clock) : MinimalEndpointRoute
{
    public override void AddRoutes(IEndpointRouteBuilder app)
    {
        // Per-request services are handler parameters, resolved for each request.
        app.MapGet("/api/orders/{id}", (Guid id, IOrderRepository repository, CancellationToken ct) =>
                repository.GetByIdAsync(id, ct))
           .WithXResultSupport();

        app.MapGet("/api/time", () => Result.Success(clock.GetUtcNow()))
           .WithXResultSupport();
    }
}

// Program.cs
builder.Services.AddXMinimalEndpointRoutesGenerated(); // generated
var app = builder.Build();
app.UseXMinimalEndpointRoutes();                       // maps every registered route
```

- A route is built once, when the routes are mapped, from a scope disposed right after: its constructor takes
  singletons only. A scoped service captured there would be shared by every request, and already disposed.
- Every concrete, non-generic route class of the application is registered (it need not be sealed), and so are the
  public routes of the referenced libraries that reference an Xpandables assembly. A concrete base route and its
  subclass are both mapped: make a base route abstract. A route that cannot be registered (private, a struct,
  `[Obsolete]`, no public constructor) is reported by warning `XSR002`.
- A route that needs services or startup work also implements `IAddService` / `IUseService`.

### Produces Annotations

```csharp
app.MapGet("/api/users/{id}", handler)
   .Produces200OK<User>()
   .Produces404NotFound()
   .Produces400BadRequest()
   .Produces401Unauthorized()
   .Produces500InternalServerError();
```

---

## 🌐 Event Context Middleware

```csharp
// Register with W3C trace context support (traceparent header)
builder.Services.AddXEventContextMiddleware();
// or: builder.Services.AddXEventContextMiddleware<CustomEventContextMiddleware>();

// Configure header names (read on each request)
builder.Services.Configure<EventContextOptions>(options =>
{
    options.CorrelationIdHeaderName = "traceparent"; // default
    options.CausationIdHeaderName = "X-Causation-Id"; // default
});

var app = builder.Build();
app.UseXEventContextMiddleware();

// Access in endpoints
app.MapPost("/api/orders", (ICorrelationContextAccessor context) =>
{
    string? correlationId = context.Current.CorrelationId;
    // Populated from the traceparent header, else Activity.Current.Id
});
```

The identifiers are written to the event tables, whose columns hold 100 characters: a header longer than that, or with
characters outside visible ASCII, is ignored (the correlation falls back to `Activity.Current.Id`, the causation is
`null`) and not echoed back.

---

## 🔗 Pipeline Behaviors

The generated handler registration closes the behaviors for each request that asks for them:

```csharp
builder.Services
    .AddXMediator()
    .AddXApplicationHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization) // the handlers' library
    .AddXWebHostHandlers(                                                                  // the web host
        HandlerBehaviors.Validation        // ValidationBehavior for each request implementing IRequiresValidation
        | HandlerBehaviors.DataUnitOfWork); // DataUnitOfWorkBehavior for each request implementing IRequiresDataUnitOfWork
```

`Validation` and `DataUnitOfWork` are closed by the generated registration of an assembly that references
Xpandables.AspNetCore.Net: for its own requests, and for the public requests of the referenced libraries that do not
reference it — the usual application layer. Call the web host's `AddX{Host}Handlers` with these flags (it is generated
as soon as the host has a handler or a referenced library has a marked request). The closed registrations can also be called directly:
`AddXValidationBehavior<TRequest>()` / `<TRequest, TResponse>()`, `AddXStreamValidationBehavior<TRequest, TResponse>()`,
`AddXStreamPagedValidationBehavior<TRequest, TResponse>()`, `AddXDataUnitOfWorkBehavior<TRequest>()` / `<TRequest, TResponse>()`.

- **Validation** (every request shape, reference-type requests): runs every validator registered for the request with
  `AddXValidator<TRequest, TValidator>()`; a failure throws `MultipleValidationException` before the handler runs, which
  `ResultMiddleware` answers with 400 problem details. A request without a validator throws `InvalidOperationException`
  naming the registration to add. A stream or paged request is validated when it is first enumerated.
- **Data unit of work** (void and response requests): runs the handler in a transaction; a failed `Result` is not
  committed (the transaction is disposed, which rolls it back), a handler exception is not committed, a commit failure
  surfaces as is. Nested units join the active transaction. A stream request gets none — a transaction cannot span a
  lazily enumerated stream — and warning `XHG004` says so.
- **Authorization** (Xpandables.Handlers): `AddXHttpContextPrincipalAccessor()` gives it the request's
  `HttpContext.User`, and `AddXAuthorizationPolicyEvaluator()` evaluates a request's `PolicyName` with
  `IAuthorizationService`.

---

## 🧩 IUseService

```csharp
using Microsoft.AspNetCore.Builder;

public sealed class SeedDataService : UseService
{
    public override int Order => 100;

    public override async Task UseServicesAsync(WebApplication application, CancellationToken ct)
    {
        await SeedDatabaseAsync(application.Services, ct);
    }
}

// Program.cs — generated: runs every IUseService of the application in ascending Order
await app.UseXServicesGeneratedAsync();
```

---

## 🔧 All DI Methods

| Method | Description |
|--------|-------------|
| `AddXJsonSerializerOptions(configure)` | Library JSON metadata, then yours; registers `JsonSerializerOptions` and `IJsonSerializerContext` |
| `AddXMinimalEndpointRoutesGenerated()` | (generated) Registers the application's `IMinimalEndpointRoute` implementations |
| `AddXServicesGenerated()` | (generated) Runs the application's `IAddService` implementations |
| `AddXResultMiddleware()` | Registers `ResultMiddleware` |
| `AddXResultProblemDetails()` | Registers the result-aware `IProblemDetailsService` |
| `AddXResultHeaderWriter()` / `AddXResultHeaderWriter<T>()` | Header writer (TryAdd / replace) |
| `AddXResultEndpointValidator()` / `AddXResultEndpointValidator<T>()` | Endpoint argument validator, with the validator provider (TryAdd / replace) |
| `AddXValidationBehavior<TRequest>()` / `<TRequest, TResponse>()` | Closed validation behavior (void / response request) |
| `AddXStreamValidationBehavior<TRequest, TResponse>()` / `AddXStreamPagedValidationBehavior<TRequest, TResponse>()` | Closed validation behavior (stream / paged request) |
| `AddXDataUnitOfWorkBehavior<TRequest>()` / `<TRequest, TResponse>()` | Closed unit-of-work behavior (void / response request) |
| `AddXHttpContextPrincipalAccessor()` | `IPipelinePrincipalAccessor` over `HttpContext.User` |
| `AddXAuthorizationPolicyEvaluator()` | `IPipelinePolicyEvaluator` over `IAuthorizationService` (adds the authorization services) |
| `AddXEventContextMiddleware()` | Registers the event context middleware |
| `AddXLazyResolved()` | Registers `Lazy<T>` resolution |
| `WithXResultSupport()` | Adds `ResultEndpointFilter` to an endpoint |
| `WithXValidationSupport()` | Adds `ResultEndpointValidationFilter` to an endpoint |
| `UseXResultMiddleware()` | Adds `ResultMiddleware` to the pipeline |
| `UseXEventContextMiddleware()` | Adds the event context middleware |
| `UseXMinimalEndpointRoutes()` | Maps the registered routes |
| `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` | (generated) Runs the application's `IUseService` implementations |
| `Produces200OK<T>()`, `Produces400BadRequest()`, etc. | OpenAPI metadata annotations |

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `Microsoft.AspNetCore` | `EventContextMiddleware`, `EventContextOptions` |
| `Microsoft.AspNetCore.Http` | `ResultMiddleware`, `ResultEndpointFilter`, `ResultEndpointValidationFilter`, `ResultHeaderWriter`, `ResultEndpointValidator`, `ResultProblemDetailsService`, `ResultExtensions`, `HttpContextExtensions`, `IResultHeaderWriter`, `IResultEndpointValidator` |
| `Microsoft.AspNetCore.Routing` | `IMinimalEndpointRoute`, `MinimalEndpointRoute` |
| `Microsoft.AspNetCore.Builder` | `IUseService`, `UseService` |
| `System.Handlers` | `ValidationBehavior<TRequest>`, `ValidationBehavior<TRequest, TResponse>`, `StreamValidationBehavior<TRequest, TResponse>`, `PagedValidationBehavior<TRequest, TResponse>`, `DataUnitOfWorkBehavior<TRequest>`, `DataUnitOfWorkBehavior<TRequest, TResponse>`, `HttpContextPrincipalAccessor`, `AuthorizationServicePolicyEvaluator` |
| `Microsoft.Extensions.DependencyInjection` | `ServiceCollectionExtensions`, `AspNetCoreBehaviorServiceCollectionExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-aspnetcorenet)

</div>
