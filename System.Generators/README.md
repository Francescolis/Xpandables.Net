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

- **HandlerSourceGenerator** scans the compilation for request handlers and pipeline behaviors and emits `ServiceCollectionGeneratedHandlerExtensions.AddXHandlersGenerated()` plus an AOT-safe `IMediator`, replacing the reflection-based `AddXRequestHandlers()`.
- **DataQueryArgsGenerator** implements `IDataQueryArgs` for `[DataQueryArgs]` partial types — `ReadSlots()`, and a registration of the slot order with a constructor-based placeholder factory — which is the only way Xpandables.Data learns the shape of an argument type: it never reflects on one.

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
public sealed class LoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> { }
```

The generator produces:

```csharp
public static class ServiceCollectionGeneratedHandlerExtensions
{
    public static IServiceCollection AddXHandlersGenerated(this IServiceCollection services)
    {
        services.AddXRequestHandler<GetOrderQuery, Order, GetOrderHandler>();
        services.AddXPipelineBehavior<GetOrderQuery, Order, LoggingBehavior<GetOrderQuery, Order>>();
        // ... all discovered handlers and behaviors
        return services;
    }
}
```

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
