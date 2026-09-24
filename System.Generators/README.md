# 📦 System.Generators (Xpandables.Generators)

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Generators.svg)](https://www.nuget.org/packages/Xpandables.Generators)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Generators.svg)](https://www.nuget.org/packages/Xpandables.Generators)

**Roslyn incremental source generators for the Xpandables libraries — handler registration and mediator dispatch for Xpandables.Handlers, compiled-query argument types for Xpandables.Data — eliminating runtime reflection and enabling Native AOT**

[Features](#-key-features) • [Getting Started](#-getting-started)

---

## 📋 Overview

**Xpandables.Generators** ships every Roslyn incremental source generator of the Xpandables libraries in one package. A generator only reacts to the types its library defines, so referencing the package in a project that uses one library costs nothing for the others.

- **HandlerSourceGenerator** scans the compilation for request handlers and pipeline behaviors and emits `AddXHandlersGenerated()` plus an AOT-safe `IMediator` (`AddMediator()`), replacing the reflection-based `AddXRequestHandlers()`. The generated types are `internal` and named after the assembly, so several assemblies of one application can run it.
- **DataQueryArgsGenerator** implements `IDataQueryArgs<TSelf>` for `[DataQueryArgs]` partial types — `ReadSlots()`, and the static `CreatePlaceholder()` (the real constructor, with the paging markers in place) and `SlotNames` — and registers the type from a module initializer. It is the only way Xpandables.Data learns the shape of an argument type: it never reflects on one.

Both generators are incremental: their models are value-equatable, so an edit that does not touch a handler or an argument type does not re-run them.

---

## 🚀 Getting Started

For **Xpandables.Data** compiled queries, mark a `partial` argument type `[DataQueryArgs]`; the generator emits its `IDataQueryArgs` implementation, `ReadSlots()` and constructor-based placeholder factory. See the Xpandables.Data README, section *Compiled Queries*.

```bash
dotnet add package Xpandables.Generators
```

The generator runs automatically at compile time — no configuration needed.

```csharp
using Microsoft.Extensions.DependencyInjection;

// Instead of reflection-based assembly scanning:
// builder.Services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);

// Use the generator-emitted method instead:
builder.Services.AddXHandlersGenerated();
```

### What gets generated

For each discovered handler and behavior, the generator emits the corresponding strongly-typed registration call. For example, given:

```csharp
public sealed class GetOrderHandler : IRequestHandler<GetOrderQuery, Order> { }
public sealed class AuditOrderBehavior : IPipelineBehavior<GetOrderQuery, Order> { }
```

The generator produces, in an assembly named `MyApp`:

```csharp
internal static class ServiceCollectionGeneratedHandlerExtensions_MyApp
{
    public static IServiceCollection AddXHandlersGenerated(this IServiceCollection services)
    {
        services.AddXRequestHandler<GetOrderQuery, Order, GetOrderHandler>();
        services.AddXPipelineBehavior<GetOrderQuery, Order, AuditOrderBehavior>();
        // ... all discovered handlers and behaviors
        return services;
    }
}
```

Only closed, constructible types are registered: an abstract type, a private nested type or an open generic (`LoggingBehavior<TRequest, TResponse>`) is skipped. Register open generic behaviors with `AddXRequestHandlers(assemblies)`, or with one closed registration per request under native AOT.

### Built-in behaviors

The generator recognizes built-in behaviors `ExceptionBehavior<,>`, `CachingBehavior<,>`, and `AuthorizationBehavior<,>` and uses their dedicated registration methods (`AddXExceptionBehavior`, `AddXCachingBehavior`, `AddXAuthorizationBehavior`) instead of the generic pipeline behavior registration.

---

## 📦 Package Contents

| Namespace | Type |
|-----------|------|
| `System.Handlers` | `HandlerSourceGenerator` (IIncrementalGenerator) |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
