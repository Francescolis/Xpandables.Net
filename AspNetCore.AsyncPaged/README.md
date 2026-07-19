# 📦 AspNetCore.AsyncPaged

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.AspNetCore.AsyncPaged.svg)](https://www.nuget.org/packages/Xpandables.AspNetCore.AsyncPaged)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.AspNetCore.AsyncPaged.svg)](https://www.nuget.org/packages/Xpandables.AspNetCore.AsyncPaged)

**ASP.NET Core integration for streaming large or paged datasets asynchronously as JSON — endpoint filter, IResult wrapper, and DI extensions**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Streaming Responses](#-streaming-responses) • [Endpoint Filter](#-endpoint-filter) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.AspNetCore.AsyncPaged** bridges `IAsyncPagedEnumerable<T>` into ASP.NET Core by providing an `AsyncPagedResult<TResult>` (implementing `IResult`) that streams serialized JSON directly to `PipeWriter`, and an `AsyncPagedEndpointFilter<TResult>` (implementing `IEndpointFilter`) that automatically intercepts endpoint results returning `IAsyncPagedEnumerable<TResult>` and wraps them in the streaming result.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.AspNetCore.AsyncPaged
```

---

## 🌊 Streaming Responses

### Direct IResult

```csharp
using Microsoft.AspNetCore.Http;
using System.Collections.Generic;

app.MapGet("/api/events", async (IEventStore store, CancellationToken ct) =>
{
    IAsyncPagedEnumerable<Event> events = store.ReadAllAsync(ct);

    // Wrap in streaming IResult
    return events.ToResult(ResultJsonContext.Default.Event);
});
// Response: JSON array streamed asynchronously with Transfer-Encoding: chunked
```

### AsyncPagedResult

```csharp
// Manual creation
IAsyncPagedEnumerable<Event> events = store.ReadAllAsync(ct);
var result = new AsyncPagedResult<Event>(events, ResultJsonContext.Default);
await result.ExecuteAsync(httpContext);
```

---

## 🔧 Endpoint Filter

### Automatic interception

```csharp
using Microsoft.AspNetCore.Http;

app.MapGet("/api/events", async (IEventStore store, CancellationToken ct) =>
{
    // Return IAsyncPagedEnumerable<T> directly
    return store.ReadAllAsync(ct);
})
.WithXAsyncPagedSupport<Event>(); // Adds AsyncPagedEndpointFilter
```

The `AsyncPagedEndpointFilter<TResult>` intercepts endpoint results that are:
- `IAsyncPagedEnumerable<TResult>` directly, or
- Wrapped in `ObjectResult { Value = IAsyncPagedEnumerable<TResult> }`

And converts them to `AsyncPagedResult<TResult>` using the `IJsonSerializerContext` resolved from DI.

### Generic endpoint filter

```csharp
// Strongly-typed
app.MapGet("/api/events", handler)
   .WithXAsyncPagedSupport<Event>();

// Generic builder
app.MapGet("/api/events", handler)
   .WithXAsyncPagedSupport(builder => ...);
```

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;

// The package has no service registrations. Add the typed endpoint filter per route.
app.MapGet("/api/events", handler)
   .WithXAsyncPagedSupport<Event>();
```

`AsyncPagedResult<TResult>` serializes through the application's configured `System.Text.Json` options. Configure source-generated type metadata in the host application when publishing with Native AOT.

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `Microsoft.AspNetCore.Http` | `AsyncPagedResult<TResult>`, `AsyncPagedExtensions`, `AsyncPagedEndpointFilter<TResult>` |
| `Microsoft.Extensions.DependencyInjection` | `ServiceCollectionExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
