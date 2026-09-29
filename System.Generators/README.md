# 📦 System.Generators (Xpandables.Generators)

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Generators.svg)](https://www.nuget.org/packages/Xpandables.Generators)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Generators.svg)](https://www.nuget.org/packages/Xpandables.Generators)

**Roslyn incremental source generators for the Xpandables libraries — AOT-safe handler registration for Xpandables.Handlers, compiled-query argument types for Xpandables.Data — eliminating runtime reflection and enabling Native AOT**

[Features](#-key-features) • [Getting Started](#-getting-started)

---

## 📋 Overview

**Xpandables.Generators** ships every Roslyn incremental source generator of the Xpandables libraries in one package. A generator only reacts to the types its library defines, so referencing the package in a project that uses one library costs nothing for the others.

- **HandlerSourceGenerator** writes, for each assembly that declares request handlers or pipeline behaviors, `{Assembly}HandlerRegistrations.AddX{Assembly}Handlers(HandlerBehaviors)`: every handler and behavior registered with closed types, the built-in behaviors per request — Native AOT safe, replacing the reflection-based `AddXRequestHandlers()`.
- **DataRecordGenerator** generates, for each type marked `[DataRecord]` (or listed with `[assembly: DataRecord(typeof(T))]`), the `DataRecordMetadata<T>` Xpandables.Data reads and writes it with — table, columns, keys, constructors, a row reader — and a module initializer registering them.
- **CompiledQueryOverloadGenerator** writes the compiled-query execution overloads of Xpandables.Data into the class carrying its internal marker; only Xpandables.Data has it.
- **DataRepositoryRegistrationGenerator** writes `AddXDataRepositoriesGenerated(lifetime)` for an assembly that declares sealed repository classes, replacing assembly scanning.
- **DataQueryArgsGenerator** implements `IDataQueryArgs` for `[DataQueryArgs]` partial types — `ReadSlots()`, and a registration of the slot order with a constructor-based placeholder factory — which is the only way Xpandables.Data learns the shape of an argument type: it never reflects on one.
- **ServiceRegistrationGenerator** replaces the reflection-based discovery of Xpandables.Net and Xpandables.AspNetCore.Net: from the `IAddService`, `IUseService`, `[CacheType]` and `IEvent` types it finds, it emits `AddXServicesGenerated()`, `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` and `AddXCacheTypesGenerated()`.
- **PagedOperatorGenerator** is a repository tool, not a shipped generator: it writes the paged LINQ overloads of Xpandables.AsyncPaged. See [Paged operators](#-paged-operators-repository-tool).

---

## 🚀 Getting Started

**Xpandables.Net** depends on this package: every closed `Optional<T>` a project names gets its JSON converter registered
at compile time (warning `XOJ001` for a `T` generated code cannot reach), and the service and cache-type registrations
are generated as described in the Xpandables.Net README.

**Xpandables.Data** depends on this package, so its consumers get the data generators without referencing it: mark entities `[DataRecord]` and compiled-query argument types `[DataQueryArgs]`. See the Xpandables.Data README, sections *Data Records* and *Compiled Queries*. Value objects are marked `[DataValue]`. The Xpandables.Data diagnostics are `XDR001`–`XDR004` and `XDR006` (data records: `XDR006` when two properties map to one column), the warning `XDR005` (a database-generated column without a setter is not refreshed after writes), `XDV001`–`XDV003` (data values: no single scalar value, a primitive that is not a column type, an unsupported type) and `XDQ001`–`XDQ003` (argument types), plus the warning `XDQ004` for a `DataQueryBuilder<T>` call whose result is dropped (the builder is immutable, so the call changes nothing).

```bash
dotnet add package Xpandables.Generators
```

The generator runs automatically at compile time — no configuration needed.

```csharp
using System.Handlers;
using System.Handlers.Generated;

using Microsoft.Extensions.DependencyInjection;

// Instead of reflection-based assembly scanning:
// builder.Services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);

// Use the method generated for the assembly (here "Shop.Orders"):
builder.Services.AddXMediator();
builder.Services.AddXShopOrdersHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization);
```

### What gets generated

One file, `{Assembly}HandlerRegistrations.g.cs`, per assembly that declares handlers or behaviors. `{Assembly}` is the
assembly name as an identifier: dots dropped with each segment capitalized, other characters removed, `_` before a
leading digit (`Shop.Orders` → `ShopOrders`, `My.App-2` → `MyApp2`). Given:

```csharp
public sealed class GetOrderHandler : IRequestHandler<GetOrderQuery, Order> { }
public sealed class LoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse> { }
```

the generator produces (namespaces shortened):

```csharp
namespace System.Handlers.Generated
{
    public static class ShopOrdersHandlerRegistrations
    {
        public static IServiceCollection AddXShopOrdersHandlers(
            this IServiceCollection services, HandlerBehaviors behaviors = HandlerBehaviors.None)
        {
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

- Handlers, behaviors, pre- and post-behaviors and exception handlers of every shape (void, response, stream, paged
  stream) are registered with closed types; classes and records are both discovered.
- A generic behavior whose type parameters are those of its pipeline interface is registered for every request of the
  assembly whose shape and type arguments satisfy its constraints.
- `HandlerBehaviors` selects the built-in behaviors, registered closed per request: `Exception` for every request,
  `Authorization` for `IAuthorizedRequest`, `Caching` for void and response `ICacheableRequest`.
- Behaviors and exception handlers are registered even when the request's handler lives in another assembly.
- The class and method carry the assembly name, so several assemblies using the generator coexist in one application.
  The 10.0 names `AddXHandlersGenerated()` and `AddMediator()` are still emitted, `internal` and `[Obsolete]`.

| Diagnostic | Severity | Meaning |
|------------|----------|---------|
| `XHG001` | Warning | A handler or behavior is not accessible from the generated code (private or protected nested, file-local) and is not registered. |
| `XHG002` | Warning | A generic behavior matches no request of the assembly and is not registered. |
| `XHG003` | Info | A request has behaviors but no handler in the assembly; the behaviors are registered. |

---

## 🧩 Service Registration (Xpandables.Net)

`ServiceRegistrationGenerator` replaces the reflection-based discovery of Xpandables.Net and Xpandables.AspNetCore.Net with code generated at compile time, so service modules and cache types register under trimming and Native AOT. The generator is not embedded in the Xpandables.Net package: add it to the project that calls the generated methods.

```xml
<ItemGroup>
  <PackageReference Include="Xpandables.Generators" Version="10.1.0" PrivateAssets="all" />
</ItemGroup>
```

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services
    .AddXServicesGenerated(builder.Configuration)
    .AddXCacheTypesGenerated();

var app = builder.Build();
await app.UseXServicesGeneratedAsync();
```

### Generated methods

A file is emitted only when its contract type is referenced by the project. The generated classes are `internal`: every assembly running the generator gets its own copy, and the copies of referenced assemblies are invisible to it. The exception is `InternalsVisibleTo`: when an assembly that runs the generator grants its internals to another that also runs it, the second sees both copies — the same type names in the same namespaces — and gets type-conflict warnings (CS0436) and ambiguous-call errors (CS0121) on the generated extension methods. Run the generator in only one of two such assemblies, or do not link them with `InternalsVisibleTo`.

| Method | Class (namespace) | Emitted when | Behaviour |
|--------|-------------------|--------------|-----------|
| `AddXServicesGenerated(this IServiceCollection, IConfiguration)` and `AddXServicesGenerated(this IServiceCollection)` | `GeneratedServiceRegistrationExtensions` (`Microsoft.Extensions.DependencyInjection`) | `System.Composition.IAddService` is referenced | Calls `AddServices(services, configuration)` / `AddServices(services)` on a new instance of every discovered `IAddService` |
| `UseXServicesGenerated(this WebApplication)` and `UseXServicesGeneratedAsync(this WebApplication, CancellationToken)` | `GeneratedApplicationServiceExtensions` (`Microsoft.AspNetCore.Builder`) | `Microsoft.AspNetCore.Builder.IUseService` (Xpandables.AspNetCore.Net) is referenced | Calls `UseServices` / awaits `UseServicesAsync` on a new instance of every discovered `IUseService`, in ascending `Order`; equal orders keep the full-name order |
| `AddXCacheTypesGenerated(this IServiceCollection)` | `GeneratedCacheTypeExtensions` (`Microsoft.Extensions.DependencyInjection`) | `System.CacheTypeAttribute` is referenced | Registers a singleton `ICacheTypeResolver` built with `new CacheTypeResolver(map)`, mapping every cache name to its type |

### What is discovered

- Types declared in the project, and the public types of referenced assemblies that are named `Xpandables.*` or reference an `Xpandables.*` assembly (plugins). Only *direct* references are inspected: an assembly whose types implement a contract only through a base class declared in an intermediate assembly, without itself referencing an `Xpandables.*` assembly, is not scanned.
- Only concrete, non-generic types the project can access: abstract, static and open generic types, private nested types, and types not accessible from the consuming project (internal ones unless `InternalsVisibleTo`) are ignored.
- `IAddService` and `IUseService` implementations need an accessible parameterless constructor.
- Cache types are the `[CacheType]` types and the concrete `System.Events.IEvent` implementations, each named by its own rule:
  - Non-event cache types: the `[CacheType("name")]` argument, else the simple type name.
  - Events (`IEvent` implementers): the `[EventName("name")]` argument, else the simple type name; `[CacheType]`'s argument is ignored.

```csharp
[CacheType("orders.summary")]
public sealed record OrderSummary(string Id, decimal Total);          // "orders.summary"

[CacheType]
public sealed record CustomerView(string Id);                          // "CustomerView"

[EventName("Ordering.OrderPlaced.v1")]
public sealed record OrderPlaced : EventBase;                          // "Ordering.OrderPlaced.v1"
```

### Diagnostics

| ID | Severity | Meaning |
|----|----------|---------|
| `XSR001` | Warning | An `IAddService` or `IUseService` implementation has no accessible parameterless constructor; it is not registered. For a type of a referenced assembly the warning has no source location. |
| `XCT001` | Error | Two cache types share a name. The message names both types and the name; it is reported once per pair, always with no source location. |
| `XCT002` | Error | A `[CacheType("...")]` name (non-event types) or an `[EventName("...")]` name (events) is empty or whitespace. An empty or whitespace `[CacheType]` argument on an event is ignored, not reported: `[CacheType]` does not name events. For a type of a referenced assembly the diagnostic has no source location. |

## 🧭 Paged operators (repository tool)

`PagedOperatorGenerator` writes the paged LINQ overloads of **Xpandables.AsyncPaged**: for every deferred operator
of `System.Linq.AsyncEnumerable` it emits the same signature with an `IAsyncPagedEnumerable<T>` receiver and return
type, whose body calls the BCL operator and wraps the result.

**It is not a registered generator.** The class carries no `[Generator]` attribute, so although the
Xpandables.Generators package contains it, no consumer's compiler ever runs it, and System.AsyncPaged does not
reference System.Generators. Xpandables.AsyncPaged builds from the committed files
`System.AsyncPaged/System.Linq/Generated/{Class}.PagedOperators.g.cs`.

**Who runs it: the drift test** in `System.Generators.Tests` (`PagedOperatorGeneratorTests`). It compiles the
sources of `System.AsyncPaged/` (without `Generated/`) against the running .NET's `System.Linq.AsyncEnumerable`, runs
the generator, checks that the result compiles, and compares the generated files with the committed ones. A
hand-written overload with the same CLR shape always wins: the generator skips it. Which class receives an operator
is set by `[OwnsPagedOperators("Name", …)]` on the owning `partial` class (a `[Conditional]` attribute, absent from
the compiled assembly).

**Regenerating** — after changing a hand-written overload or moving to a newer .NET SDK:

```bash
XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
```
```powershell
$env:XPANDABLES_REGENERATE = '1'
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
Remove-Item Env:XPANDABLES_REGENERATE
```

`-p:BuildProjectReferences=false` lets the test run while Xpandables.AsyncPaged does not compile (a hand-written
overload removed, its generated replacement not written yet): the test project reaches the library through
System.Handlers, and the flag reuses the assemblies of the last successful build (build the test project normally
once before). The flag also skips building the library: build `System.AsyncPaged` again afterwards.

The test rewrites every generated file (CRLF, UTF-8), deletes stale ones, and passes. Review and commit the `.g.cs`
diff; the Xpandables.AsyncPaged build, its BCL coverage test and its public-API snapshot confirm the result. Without
the variable the test only compares, and fails on any difference.

| ID | Meaning (all Usage, Error; reported only inside the drift test) |
|----|---------|
| `XPG001` | A BCL operator has no paged overload and cannot be generated: declare it by hand in System.AsyncPaged/System.Linq |
| `XPG002` | A class owning paged operators is not `partial` |
| `XPG003` | A required type (`AsyncEnumerable`, the paged interfaces, the owner attribute) was not found |
| `XPG004` | An operator name is claimed by two owning classes |

---

## 📦 Package Contents

| Namespace | Type |
|-----------|------|
| `System.Handlers` | `HandlerSourceGenerator` (IIncrementalGenerator) |
| `System.Data` | `DataRecordGenerator`, `DataQueryArgsGenerator`, `CompiledQueryOverloadGenerator`, `DataRepositoryRegistrationGenerator` (IIncrementalGenerator) |
| `System.Composition` | `ServiceRegistrationGenerator` (IIncrementalGenerator) |
| `System.Linq` | `PagedOperatorGenerator` (IIncrementalGenerator, not registered: never runs in a consumer build) |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
