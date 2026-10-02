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

- **HandlerSourceGenerator** writes, for each assembly that declares request handlers or pipeline behaviors, `{Assembly}HandlerRegistrations.AddX{Assembly}Handlers(HandlerBehaviors)`: every handler and behavior registered with closed types, the built-in behaviors per request — Native AOT safe; nothing is discovered at run time.
- **EventConsumerRegistrationGenerator** writes, for each assembly that declares event consumers, `{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers()` (namespace `System.Events.Generated`): every `IEventConsumer<TEvent>` registered with closed types, the inbox consumers of integration events wrapped in the inbox behavior, and an open consumer `C<TEvent>` closed over the assembly's events that satisfy its constraints. Diagnostics: `XEC001` (consumer not accessible from generated code, warning), `XEC002` (open consumer matching no event, warning). Xpandables.Events depends on this package.
- **DataRecordGenerator** generates, for each type marked `[DataRecord]` (or listed with `[assembly: DataRecord(typeof(T))]`), the `DataRecordMetadata<T>` Xpandables.Data reads and writes it with — table, columns, keys, constructors, a row reader — and a module initializer registering them.
- **CompiledQueryOverloadGenerator** writes the compiled-query execution overloads of Xpandables.Data into the class carrying its internal marker; only Xpandables.Data has it.
- **DataRepositoryRegistrationGenerator** writes `AddXDataRepositoriesGenerated(lifetime)` for an assembly that declares sealed repository classes, replacing assembly scanning.
- **DataQueryArgsGenerator** implements `IDataQueryArgs` for `[DataQueryArgs]` partial types — `ReadSlots()`, and a registration of the slot order with a constructor-based placeholder factory — which is the only way Xpandables.Data learns the shape of an argument type: it never reflects on one.
- **ServiceRegistrationGenerator** replaces the reflection-based discovery of Xpandables.Net and Xpandables.AspNetCore.Net: from the `IAddService`, `IUseService`, `[CacheType]` and `IEvent` types it finds, it emits `AddXServicesGenerated()`, `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` and `AddXCacheTypesGenerated()`.
- **RestRequestGenerator** completes each Xpandables.Rests request in a generated `partial` declaration: `IRestAttributeBuilder` from its `[Rest…]` attribute, and the stream deserializer interface of a streamed response. The **RestRequestPartialAnalyzer** reports a request that is not `partial` (`XRR005`) as you type, and the "Make partial" code fix (Xpandables.Generators.CodeFixes, in this package) adds the modifier.
- **PagedOperatorGenerator** writes the paged LINQ overloads of Xpandables.AsyncPaged while that library builds, and nothing in any other project. See [Paged operators](#-paged-operators-systemasyncpaged).

---

## 🚀 Getting Started

**Xpandables.Net** depends on this package: every closed `Optional<T>` a project names gets its JSON converter registered
at compile time (warning `XOJ001` for a `T` generated code cannot reach), and the service and cache-type registrations
are generated as described in the Xpandables.Net README.

**Xpandables.Rests** depends on this package: declare requests `partial` and they are completed at compile time. The
diagnostics are the errors `XRR001` (an attribute generated code cannot rebuild), `XRR002` (a `file`-local request),
`XRR003` (a stream element type generated code cannot name), `XRR004` (several `[Rest…]` attributes) and `XRR005` (a
request that is not `partial`, reported by an analyzer: `RunAnalyzers=false` skips it while the generator still runs).
See the Xpandables.Rests README.

**Xpandables.Handlers** depends on this package: every assembly that declares handlers or behaviors gets
`AddX{Assembly}Handlers(HandlerBehaviors)` without referencing it (below).

**Xpandables.Data** depends on this package, so its consumers get the data generators without referencing it: mark entities `[DataRecord]` and compiled-query argument types `[DataQueryArgs]`. See the Xpandables.Data README, sections *Data Records* and *Compiled Queries*. Value objects are marked `[DataValue]`. The Xpandables.Data diagnostics are `XDR001`–`XDR004` and `XDR006` (data records: `XDR006` when two properties map to one column), the warning `XDR005` (a database-generated column without a setter is not refreshed after writes), `XDV001`–`XDV003` (data values: no single scalar value, a primitive that is not a column type, an unsupported type) and `XDQ001`–`XDQ003` (argument types), plus the warning `XDQ004` for a `DataQueryBuilder<T>` call whose result is dropped (the builder is immutable, so the call changes nothing).

```bash
dotnet add package Xpandables.Generators
```

The generator runs automatically at compile time — no configuration needed.

```csharp
using System.Handlers;
using System.Handlers.Generated;

using Microsoft.Extensions.DependencyInjection;

// The method generated for the assembly (here "Shop.Orders"):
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
  `Authorization` for `IAuthorizedRequest`, `Caching` for void and response `ICacheableRequest`, and — in an
  assembly that references Xpandables.AspNetCore.Net — `Validation` for `IRequiresValidation` (every shape) and
  `DataUnitOfWork` for void and response `IRequiresDataUnitOfWork`. Such an assembly (the web host) also closes these
  two for the public marked requests of the referenced libraries that reference Xpandables.Handlers but not
  Xpandables.AspNetCore.Net: call the host's `AddX{Host}Handlers(HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork)`.
- Behaviors and exception handlers are registered even when the request's handler lives in another assembly.
- The class and method carry the assembly name, so several assemblies using the generator coexist in one application.
  Two assembly names that map to one identifier (`My.App`, `MyApp`) generate the same class: the generator reports
  `XGN001` when a referenced assembly already declares it (the event consumer and validator registrations too).
  The 10.0 names `AddXHandlersGenerated()` and `AddMediator()` are no longer emitted.
- A generic behavior's `new()` constraint skips a request with required members unless its parameterless constructor
  is `[SetsRequiredMembers]`; `struct`, `notnull` and non-nullable `class` constraints skip nullable type arguments.

| Diagnostic | Severity | Meaning |
|------------|----------|---------|
| `XHG001` | Warning | A handler or behavior cannot be referenced by the generated code (private or protected nested, file-local, nested in a generic type) and is not registered; the message says which. |
| `XHG002` | Warning | A generic behavior matches no request of the assembly and is not registered. |
| `XHG003` | Info | A request has behaviors but no handler in the assembly; the behaviors are registered. |
| `XHG004` | Warning | A request carries a marker no built-in behavior serves (`IRequiresDataUnitOfWork` on a stream or paged request, a marker on a value-type request); it is not applied. |
| `XGN001` | Warning | A referenced assembly whose name maps to the same identifier already declares the generated registration class; calls to its methods are ambiguous where both are visible. Rename one of the assemblies. Reported with no source location; not reported through an extern alias, nor in a project that references two such assemblies without generating the class itself (CS0121 at the call). |

A handler, behavior or request marked `[Obsolete]` (warning form) or `[Experimental]` is registered, the generated file
disabling the ids it raises; the error form of `[Obsolete]` cannot be suppressed: the type is reported (`XHG001`) and
not registered. The same rule holds for event consumers and events (`XEC001`) and for validators and validated types
(`XVA001`).

---

## 🧩 Service Registration (Xpandables.Net)

`ServiceRegistrationGenerator` replaces the reflection-based discovery of Xpandables.Net and Xpandables.AspNetCore.Net with code generated at compile time, so service modules, endpoint routes and cache types register under trimming and Native AOT. Xpandables.Net and Xpandables.AspNetCore.Net bring the generator with them; a project that references neither adds it explicitly:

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
| `AddXMinimalEndpointRoutesGenerated(this IServiceCollection)` | `GeneratedEndpointRouteExtensions` (`Microsoft.Extensions.DependencyInjection`) | `Microsoft.AspNetCore.Routing.IMinimalEndpointRoute` (Xpandables.AspNetCore.Net) is referenced, in an executable or an assembly declaring routes | Registers every discovered route once (`TryAddEnumerable`) as a transient `IMinimalEndpointRoute`, built by the container (constructor injection); `UseXMinimalEndpointRoutes` maps them |
| `AddXCacheTypesGenerated(this IServiceCollection)` | `GeneratedCacheTypeExtensions` (`Microsoft.Extensions.DependencyInjection`) | `System.CacheTypeAttribute` is referenced | Registers a singleton `ICacheTypeResolver` built with `new CacheTypeResolver(map)`, mapping every cache name to its type |

### What is discovered

- Types declared in the project, and the public types of referenced assemblies that are named `Xpandables.*` or reference an `Xpandables.*` assembly (plugins). Only *direct* references are inspected: an assembly whose types implement a contract only through a base class declared in an intermediate assembly, without itself referencing an `Xpandables.*` assembly, is not scanned.
- Only concrete, non-generic types the project can access: abstract, static and open generic types, private nested types, and types not accessible from the consuming project (internal ones unless `InternalsVisibleTo`) are ignored.
- `IAddService` and `IUseService` implementations need an accessible parameterless constructor.
- `IMinimalEndpointRoute` implementations are classes with a public constructor, built by the container; they need not
  be sealed. A concrete base route and its subclass are both mapped (twice the same routes): make a base route
  abstract. The public routes of referenced libraries are mapped too.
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
| `XSR001` | Warning | An `IAddService` or `IUseService` implementation cannot be instantiated by the generated code and is not registered: no accessible, non-`[Obsolete]` parameterless constructor (marked `[SetsRequiredMembers]` when the type has required members), the type or a containing type is `[Obsolete]`, or it is nested in a generic type (reported where it is declared). The message says which. An `[Experimental]` one is registered, its id disabled in the generated file. For a type of a referenced assembly the warning has no source location. |
| `XSR002` | Warning | An `IMinimalEndpointRoute` the project declares cannot be registered (not accessible, nested in a generic type, a struct, `[Obsolete]`, or no public constructor); the message says which. An `[Experimental]` route is registered, its id disabled in the generated file. |
| `XCT001` | Error | Two cache types share a name. The message names both types and the name; it is reported once per pair, always with no source location. |
| `XCT002` | Error | A `[CacheType("...")]` name (non-event types) or an `[EventName("...")]` name (events) is empty or whitespace. An empty or whitespace `[CacheType]` argument on an event is ignored, not reported: `[CacheType]` does not name events. For a type of a referenced assembly the diagnostic has no source location. |

## ✔️ Validators (Xpandables.Validations)

`ValidatorGenerator` runs in every project that references Xpandables.Validations (which brings the generator):

- for every type that implements `IRequiresValidation` and declares DataAnnotations rules (validation attributes on its
  public properties or on the type, or `IValidatableObject`), an `internal sealed` validator in
  `System.ComponentModel.DataAnnotations.Generated` with the semantics of
  `Validator.TryValidateObject(…, validateAllProperties: true)`: `[Required]` first for each property, then its other
  attributes; the type's attributes only when no property failed; `IValidatableObject` only when nothing failed. The
  attributes are rebuilt from the compilation and checked through `GeneratedValidation`; no reflection;
- `AddX{Assembly}Validators()` (`Microsoft.Extensions.DependencyInjection.{Assembly}ValidatorRegistrations`), which
  registers every validator class of the assembly (`IValidator<T>`) and every generated validator through
  `AddXValidator<T, TValidator>()` — idempotent; emitted when there is something to register, and always in an
  executable.

| Diagnostic | Severity | Meaning |
|------------|----------|---------|
| `XVA001` | Warning | A validator class or a validated type with rules is not accessible from the generated code (private nested, file-local), or a validator has no public constructor; it is not registered. |
| `XVA002` | Warning | A validator class or a validated type with rules is generic; register its closed forms with `AddXValidator<T, TValidator>()`. |
| `XVA003` | Error | An attribute cannot be rebuilt by the generated code (inaccessible constructor or type, or an argument that cannot be written as C#). |

---

## 🧭 Paged operators (System.AsyncPaged)

`PagedOperatorGenerator` writes the paged LINQ overloads of **Xpandables.AsyncPaged**: for every deferred operator
of `System.Linq.AsyncEnumerable` it emits the same signature with an `IAsyncPagedEnumerable<T>` receiver and return
type, whose body calls the BCL operator and wraps the result. A hand-written overload with the same CLR shape always
wins: the generator skips it. Which class receives an operator is set by `[OwnsPagedOperators("Name", …)]` on the
owning `partial` class (an internal `[Conditional]` attribute, absent from the compiled assembly).

It is a registered generator, referenced by System.AsyncPaged at build time only, and gated on that attribute in the
compilation's own source: it runs when System.AsyncPaged builds and generates nothing — and reports nothing — in any
other project, including those that reference Xpandables.AsyncPaged. The public-API snapshot of System.AsyncPaged pins
the generated surface.

| ID | Meaning (all Usage, Error; reported only while System.AsyncPaged builds) |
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
| `System.Data` | `DataRecordGenerator`, `DataValueGenerator`, `DataQueryArgsGenerator`, `CompiledQueryOverloadGenerator`, `DataRepositoryRegistrationGenerator` (IIncrementalGenerator) |
| `System.Composition` | `ServiceRegistrationGenerator` (IIncrementalGenerator) |
| `System.Linq` | `PagedOperatorGenerator` (IIncrementalGenerator, gated: runs only when System.AsyncPaged builds) |
| `System.Optionals` | `OptionalJsonConverterGenerator` (IIncrementalGenerator) |
| `System.ComponentModel.DataAnnotations` | `ValidatorGenerator` (IIncrementalGenerator) |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
