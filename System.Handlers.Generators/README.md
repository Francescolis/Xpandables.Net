# 📦 System.Handlers.Generators

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Handlers.Generators.svg)](https://www.nuget.org/packages/Xpandables.Handlers.Generators)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Handlers.Generators.svg)](https://www.nuget.org/packages/Xpandables.Handlers.Generators)

**Roslyn incremental source generator for compile-time registration of Xpandables.Handlers — eliminates runtime reflection and enables AOT compatibility**

[Features](#-key-features) • [Getting Started](#-getting-started)

---

## 📋 Overview

**Xpandables.Handlers.Generators** is a Roslyn incremental source generator (implementing `IIncrementalGenerator`) that scans your compilation at build time for all types implementing `IRequestHandler<,>`, `IPipelineBehavior<,>`, `IPipelinePreBehavior<,>`, `IPipelinePostBehavior<,>`, and `IRequestHandlerException<,>`, and emits a `ServiceCollectionGeneratedHandlerExtensions.AddXHandlersGenerated()` method. This replaces the runtime reflection-based `AddXHandlers()` call, enabling full Native AOT and trimming compatibility.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Handlers.Generators
```

The generator runs automatically at compile time — no configuration needed.

```csharp
using Microsoft.Extensions.DependencyInjection;

// Instead of reflection-based assembly scanning:
// builder.Services.AddXHandlers(typeof(GetOrderHandler).Assembly);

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
        services.AddXHandler<GetOrderQuery, Order, GetOrderHandler>();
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
