# System.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Net.svg)](https://www.nuget.org/packages/Xpandables.Net)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Net.svg)](https://www.nuget.org/packages/Xpandables.Net)

**Shared foundation package providing Result types, optionals, collections, JSON contexts, caching, correlation state, and general utilities**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Result Pattern](#-result-pattern) • [Collections](#-element-collections) • [Utilities](#-utilities) • [AOT Compatibility](#-aot-compatibility)

---

## 📋 Overview

**Xpandables.Net** is the shared foundation package for the Xpandables ecosystem. It contains the `System.Results`, `System.Collections`, `System.Optionals`, `System.States`, and shared JSON, cache, correlation, cryptography, and HTTP utilities used by the other packages. It targets .NET 10 and is AOT-compatible.

---

## 🎯 Key Features

| Feature | Description |
|---------|-------------|
| ✅ **Result Pattern** | `Result` / `Result<TValue>` with HTTP-aware status codes, fluent builder, monadic operations, and implicit conversions |
| 🔗 **Element Collections** | `ElementCollection` — immutable-by-design key-value collection with `ElementEntry`, AOT-ready JSON serialization |
| 🌐 **HTTP Status Extensions** | Extension methods on `HttpStatusCode` — `.IsSuccess`, `.Title`, `.Detail`, `.EnsureFailure()`, and exception mapping |
| ⚠️ **Exception Utilities** | Exception-to-Result conversion, `GetHttpStatusCode()`, `GetElementEntries()`, `GetFullExceptionMessage()` |
| 🧹 **Disposable Pattern** | `Disposable` abstract base class implementing `IDisposable` with the standard dispose pattern |
| 🚀 **AOT Ready** | Source-generated JSON serialization contexts for all Result and Collection types |

---

## 🚀 Getting Started

### Installation

```bash
dotnet add package Xpandables.Net
```

## 🔧 Dependency Injection

The package is usable without dependency injection. Register the optional infrastructure services only when the application needs them:

```csharp
using Microsoft.Extensions.DependencyInjection;

// The options need a source-generated resolver: DefaultJsonSerializerContext refuses options without one.
services.AddSingleton(new JsonSerializerOptions
{
    TypeInfoResolverChain = { AppJsonContext.Default, ResultJsonContext.Default, OptionalJsonContext.Default },
});
services.AddXJsonSerializerContext();
services.AddXHttpStatusCodeExtension();
```

Use a custom JSON context when required:

```csharp
services.AddXJsonSerializerContext<MyJsonContext>();
```

### Service discovery (source-generated)

Xpandables.Net brings Xpandables.Generators with it: there is nothing to install. The generated entry points
(`AddXServicesGenerated`, `AddXCacheTypesGenerated`) always exist in an application (an executable project), so the call
compiles before the first `IAddService` or `[CacheType]` is declared; a library gets them only when it declares
something to register (so a library and its `InternalsVisibleTo` test project never both carry an empty one).


Every concrete `IAddService` implementation in the application and in referenced assemblies that depend on
an `Xpandables.*` package is discovered at compile time:

```csharp
public sealed class OrderingServices : AddService
{
    public override void AddServices(IServiceCollection services) =>
        services.AddScoped<IOrderRepository, OrderRepository>();
}

// Program.cs
builder.Services.AddXServicesGenerated(builder.Configuration);
```

No reflection, no assembly scanning: the call list is emitted by the compiler and is Native AOT safe. The
generated `AddXServicesGenerated` extension class is `internal`, so call it from the application project itself
(it is not visible from a downstream package).

---

## ✅ Result Pattern

The Result pattern represents the outcome of an operation using HTTP status codes. It enables railway-oriented programming where errors are captured as values rather than exceptions.

### Creating Results

Use the static factory methods on `Result`:

```csharp
using System.Results;

// Success
Result ok = Result.Success();
Result<User> userResult = Result.Success(new User { Id = 1, Name = "Alice" });
Result created = Result.Created();
Result<User> createdResult = Result.Created(new User { Id = 2 });

// Failure
Result failure = Result.Failure(); // HTTP 400
Result<User> notFound = Result.Failure<User>(HttpStatusCode.NotFound);
Result<User> conflict = Result.Conflict<User>("orderId", "Order already exists");

// Named helpers
Result forbidden = Result.Forbidden();
Result unauthorized = Result.Unauthorized();
Result serviceDown = Result.ServiceUnavailable();
```

### Fluent Builder

All `With*` methods mutate the instance and return it for chaining:

```csharp
Result result = Result
    .Failure(HttpStatusCode.BadRequest)
    .WithTitle("Validation failed")
    .WithError("email", "Email is required")
    .WithError("age", "Must be at least 18")
    .WithException(new ValidationException("Invalid input"));
```

### Monadic Operations

`Match`, `Switch`, `Map`, `Bind`, `Select`, and `SelectMany` enable functional composition:

```csharp
Result<User> result = FetchUser(id);

// Match — fold into a single value
string message = result.Match(
    ok: user => $"Found: {user.Name}",
    fail: r => $"Error: {r.StatusCode}"
);

// Map — transform the value
Result<string> nameResult = result.Map(user => user.Name);

// Bind — chain with another result-returning operation
Result<Order> orderResult = result.Bind(user => FetchOrders(user.Id));

// Switch — execute side effects
result.Switch(
    ok: user => Console.WriteLine($"Found {user.Name}"),
    fail: r => Console.WriteLine($"Error {r.StatusCode}")
);

// LINQ query syntax
Result<OrderSummary> summary =
    from user in FetchUser(id)
    from order in FetchOrders(user.Id)
    select new OrderSummary(user.Name, order.Total);
```

### Implicit Conversions

```csharp
// Value → Result<TValue>
Result<User> result1 = new User { Id = 1, Name = "Alice" };

// Exception → Result<TValue>
Result<User> result2 = new InvalidOperationException("Service unavailable");
```

### Try/TryAsync — Exception to Result

```csharp
using System.Results;

// Synchronous
Result<int> result = ((Func<int>)(() => int.Parse("123"))).Try();
Result parseResult = ((Action)(() => Console.WriteLine("ok"))).Try();

// Asynchronous
Task<Result<User>> userTask = FetchUserAsync(id).TryAsync();
Task<Result> voidTask = SaveAsync(order).TryAsync();
```

### Validation Results

Convert `System.ComponentModel.DataAnnotations.ValidationResult` collections to Results:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Results;

var results = new List<ValidationResult>
{
    new ValidationResult("Email is required", ["email"]),
    new ValidationResult("Age must be 18+", ["age"])
};

Result validationResult = results.ToResult();
// HTTP 400 with errors: { email → "Email is required", age → "Age must be 18+" }
```

An error that names no member (an `IValidatableObject` rule across properties) is kept under
`ValidationResultExtensions.ObjectLevelKey`, `$`, as System.Text.Json and ASP.NET Core name the root object.

### Exception-to-Result Conversion

```csharp
using System.Results;

try
{
    // some operation
}
catch (Exception ex)
{
    // Auto-maps exception type to HTTP status code:
    // ArgumentNullException → 400, UnauthorizedAccessException → 403,
    // AuthenticationException → 401, KeyNotFoundException → 404, TimeoutException → 408, etc.
    Result result = ex.ToResult();
}
```

The title is the status title, or the `reason` you pass (`ex.ToResult(reason: ex.Message)`): the exception message
never becomes the title by itself, and no environment variable is read. The exception stays on the result, and a
problem-details `errors` object carried by the message (a downstream API's failure) is copied into its errors.

### Merge Results

Combine two Results into a new instance:

```csharp
Result first = Result.Failure().WithError("email", "Required");
Result second = Result.Failure().WithError("age", "Must be 18+");

Result combined = first.Merge(second);
// New Result with both errors: { email → "Required", age → "Must be 18+" }
// Original instances are not modified.
```

### Equality

Results support value equality:

```csharp
var a = Result.Success(42);
var b = Result.Success(42);
bool equal = a == b; // true — same StatusCode and Value
```

### Safe Value Extraction with TryGetValue

Extract values safely with automatic type checking:

```csharp
Result<Product> result = FetchProduct(id);

// ✅ Type-safe extraction without casting
if (result.TryGetValue(out Product? product))
{
    Console.WriteLine($"Found: {product.Name}");
}
else
{
    Console.WriteLine("No product or type mismatch");
}
```

**Benefits:**
- No casting or `as` operators
- Type checking built-in
- Avoids exceptions on type mismatch
- High-performance for hot paths

### Advanced Merging with Strategies

Combine results with explicit duplicate key handling:

```csharp
Result first = Result.Failure().WithError("code", "error1");
Result second = new Result().WithError("code", "error2");

// Concatenate (default): "code" has ["error1", "error2"]
var merged = first.Merge(second, MergeStrategy.Concat);

// Replace: "code" has ["error2"]
var replaced = first.Merge(second, MergeStrategy.Replace);

// KeepExisting: "code" has ["error1"]
var kept = first.Merge(second, MergeStrategy.KeepExisting);

// Throw: Raises InvalidOperationException on duplicate
var strict = first.Merge(second, MergeStrategy.Throw);
```

---

## Current API Notes

### Explicit Result Construction

All failures now require explicit construction, eliminating implicit exception conversions:

```csharp
// ✅ RECOMMENDED: Explicit and clear
Result.Failure<Product>(HttpStatusCode.BadRequest, "Invalid input");

// ❌ NO LONGER WORKS: Implicit exception conversion removed for safety
// Result<Product> result = new ValidationException();
```

**Why?** Explicit APIs are:
- Safer (no silent conversions)
- More debuggable (clear intent in code)
- Better for AOT (no runtime type assumptions)
- Trim-friendly (explicit dependencies visible to tooling)

### Validated REST response conversion

Type-safe conversion with validation, no implicit conversions:

```csharp
RestResponse response = await httpClient.GetAsync(url);

// ✅ Explicit validated conversion
var typed = response.ToRestResponseValidated<Product>(throwOnMismatch: true);

// Safe fallback without throwing
var silent = response.ToRestResponseValidated<Product>(throwOnMismatch: false);
```

### ValueTask-based factories

The unit-of-work factory now returns `ValueTask` to eliminate allocations when result is synchronous:

```csharp
// Faster for synchronous completion (no Task heap allocation)
IDataUnitOfWork unitOfWork = await factory.CreateAsync(ct);
// Same API as before, better performance under the hood
```

### Reference-type identities

Repositories now support both value type and reference type identities:

```csharp
// ✅ Value types: still works
long id = await repo.InsertAsync<long>(entity, ct);

// ✅ Reference types: now works too!
string customId = await repo.InsertAsync<string>(entity, ct);
ProductId typed = await repo.InsertAsync<ProductId>(entity, ct);
```

### Thread-safe metadata collections

`ElementCollection` is a thread-safe `sealed class`: every read and write takes an internal lock and
enumeration walks an immutable snapshot, so it is safe to share across threads (a `Result`'s `Errors` /
`Headers` / `Extensions` included):

```csharp
ElementCollection concurrent = ElementCollection.With("key", "value");

// Multiple threads can safely add/read the same instance
Task.Run(() => concurrent.Add("thread1-key", "value"));
Task.Run(() => concurrent.Add("thread2-key", "value"));
```

**See:** [Architectural Highlights](#-architectural-highlights)

---

## 📖 Architectural Highlights

**v2.0 introduces significant improvements while maintaining backward compatibility:**

| Aspect | Improvement | Impact |
|--------|-------------|--------|
| **Safety** | Explicit APIs, validated conversions, no implicit ops | Code is self-documenting and AOT-friendly |
| **Performance** | `ValueTask` factories, `TryGetValue` optimization | Zero-allocation paths for fast completion |
| **Flexibility** | Reference type identities, configurable merge strategies | Supports modern domain-driven design patterns |
| **Concurrency** | `ElementCollection` is a thread-safe sealed class (internal lock, snapshot enumeration) | Safe async/multi-threaded scenarios |
| **Observability** | Exception preservation, structured metadata, merge tracking | Better diagnostics and error correlation |

**Key Breaking Changes:**
- ❌ Implicit exception-to-result conversion removed
- ❌ Implicit RestResponse-to-RestResponse<T> conversion removed
- ✅ All APIs have explicit replacement methods
- ✅ See [MIGRATION.md](../MIGRATION.md) for detailed upgrade guide

**For Complete API Documentation:**
- See [RESULT_PATTERN.md](../RESULT_PATTERN.md) for Result/Result<T> API reference
- See [SECURITY.md](../SECURITY.md) for SQL safety and parameterized query guidance
- See [MIGRATION.md](../MIGRATION.md) for migration steps and replacement patterns

---

## 🔗 Element Collections

`ElementCollection` is a key-value collection where each key maps to one or more string values. It is used by `Result` for errors, headers, and extensions.

### ElementEntry

```csharp
using System.Collections;

// A single-valued entry
var entry1 = new ElementEntry("email", "Email is required");

// A multi-valued entry (errors keyed by the same property)
var entry2 = new ElementEntry("roles", new StringValues(["admin", "user"]));
```

### ElementCollection

`ElementCollection` is a thread-safe `sealed class` (not a struct): it keeps entries in insertion order,
keys are case-insensitive, and there is no static `Empty` — use `[]` to create an empty instance. It
converts to `ReadOnlyDictionary<string, StringValues>` with `ToReadOnlyDictionary()`, not implicitly.

```csharp
using System.Collections;

// Create collections
ElementCollection empty = [];
ElementCollection errors = ElementCollection.With("email", "Required");
ElementCollection errors2 = [
    new ElementEntry("name", "Name is required"),
    new ElementEntry("age", "Must be 18+")
];

// Add and merge
errors.Add("age", "Must be 18+");
errors.AddRange([new ElementEntry("email", "Invalid format")]);
errors.Merge(errors2);

// Lookup
if (errors.TryGetValue("email", out ElementEntry entry))
{
    Console.WriteLine(entry.Key);   // "email"
    Console.WriteLine(entry.Values); // "Required,Invalid format"
}

// Subtraction
var reduced = errors - "email";

// Conversion
ReadOnlyDictionary<string, StringValues> dict = errors.ToReadOnlyDictionary();
Dictionary<string, StringValues> mutable = errors.ToDictionary();
```

### Serialization

`ElementCollection` and `ElementEntry` serialize as JSON arrays:

```json
[
  { "key": "email", "values": ["Required", "Invalid format"] },
  { "key": "age", "values": ["Must be 18+"] }
]
```

Use the source-generated contexts for AOT:

```csharp
var options = new JsonSerializerOptions
{
    TypeInfoResolver = ResultJsonContext.Default
};

string json = JsonSerializer.Serialize(result, options);
```

---

## 🌐 HTTP Status Code Extensions

```csharp
using System.Net;

HttpStatusCode code = HttpStatusCode.NotFound;

bool isSuccess = code.IsSuccess;     // false
bool isFailure = code.IsFailure;     // true
string title = code.Title;           // "Not Found"
string detail = code.Detail;         // "Please refer to the errors property for additional details"
bool isClientError = code.IsClientError; // true
bool isServerError = code.IsServerError; // false

// Guard
code.EnsureFailure();  // OK — it's a failure code
// code.EnsureSuccess();  // throws InvalidOperationException — it IS a failure code

// Map to .NET exception
Exception ex = code.GetException("User not found");
// Returns KeyNotFoundException for 404
```

---

## ⚠️ Exception Extensions

```csharp
using System;

// Get HTTP status code from exception type
HttpStatusCode code = new ArgumentNullException("id").GetHttpStatusCode();
// Returns HttpStatusCode.BadRequest (400)

// Extract error details from exception message (including problem-details JSON)
ElementCollection errors = new HttpRequestException("Response: 400 {\"errors\":{\"email\":[\"Required\"]}}")
    .GetElementEntries();

// Full exception chain as string
string fullMessage = new InvalidOperationException("Outer",
    new ArgumentException("Inner")).GetFullExceptionMessage();
```

---

### Status code ⇄ exception mapping

`HttpStatusCode.GetException(message)` and `Exception.GetHttpStatusCode()` are inverse functions: for every
4xx and 5xx code, `code.GetException(m).GetHttpStatusCode() == code`. Codes without a matching .NET exception
produce an `HttpRequestException` that carries the status code.

---

## 🧭 Type resolution by name

`ICacheTypeResolver` maps a persisted name back to a CLR type. Mark the types with `[CacheType]`
(or implement `System.Events.IEvent`, named by `[EventName]`) and register the generated map:

```csharp
[CacheType("order-placed")]
public sealed record OrderPlaced(Guid OrderId);

builder.Services.AddXCacheTypesGenerated();
```

Two types sharing a name is a compile-time error (`XCT001`). For an `IEvent` type, the resolver registers it
under its persisted `[EventName]` (or the type name when none is set); `[CacheType]` naming applies to every
other type. The generated `AddXCacheTypesGenerated` extension class is `internal`, so call it from the
application project.

---

## 🧰 Utilities

### MIME types

```csharp
string? type = MimeTypes.GetMimeType("reports/2026.pdf");      // "application/pdf"

// Allocation-free lookup on a span
if (MimeTypes.TryGetMimeType(path.AsSpan(), out string? mimeType)) { /* ... */ }
```

`MimeTypes.Mappings` is the read-only extension → MIME type table. Extensions are matched case-insensitively
(`".PDF"` and `".pdf"` both match); a path without an extension returns `null`.

### Weak-reference cache

`MemoryAwareCache<TKey, TValue>` holds its values through `WeakReference<T>` (`WeakCacheEntry<T>`), so a value no
longer referenced elsewhere can be garbage collected. A timer removes collected entries and entries older than
`maxAge` (measured from insertion) every `cleanupInterval`; `TimeSpan.Zero` disables the cleanup.

```csharp
using var cache = new MemoryAwareCache<string, Template>(
    cleanupInterval: TimeSpan.FromMinutes(1),
    maxAge: TimeSpan.FromMinutes(30));

Template template = cache.GetOrAdd("invoice", key => LoadTemplate(key));

// Tests: pass a TimeProvider to control the timer and the entry ages
using var testCache = new MemoryAwareCache<string, Template>(
    TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(30), fakeTimeProvider);
```

### String formatting

```csharp
string a = "Total: {0:N2}".StringFormat(CultureInfo.GetCultureInfo("de-DE"), 1234.5); // "Total: 1.234,50"
string b = "{0}-{1}".StringFormat(1.5, 2);                                            // invariant culture: "1.5-2"
```

For a template formatted many times, parse it once with `CompositeFormat.Parse` and call
`string.Format(provider, compositeFormat, args)`.

---

## 🧹 Disposable Base Class

```csharp
using System;

public sealed class MyResource : Disposable
{
    private readonly FileStream _stream = File.OpenRead("data.bin");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stream.Dispose();
        }
        base.Dispose(disposing);
    }
}

using var resource = new MyResource();
// Automatically disposed when scope exits
```

---

## 🚀 AOT Compatibility

The package contains no `RequiresUnreferencedCode` or `RequiresDynamicCode` API and no reflection fallback: an
application behaves the same whether or not it is trimmed or published with Native AOT. Xpandables.Net brings
Xpandables.Generators, which generates at compile time:

- the `IAddService` registration (`AddXServicesGenerated`) and the cache-type map (`AddXCacheTypesGenerated`);
- the JSON converter of every `Optional<T>` your code names (a property, a field, a parameter, a local, a generic
  argument or a `[JsonSerializable(typeof(Optional<X>))]`), registered from a module initializer. A `T` generated code
  cannot reach (a private nested or file-local type) is reported as warning `XOJ001`; register it yourself with
  `OptionalJsonConverters.Register<T>()`. The built-in value types (`int`, `long`, `Guid`, `DateTime`, …) need nothing.
  An `Optional<T>` your code never names closed — the member `Optional<T> Item` of a generic `Page<T>` serialized as
  `Page<Money>` — gets no converter: name it once (`[JsonSerializable(typeof(Optional<Money>))]`) or call
  `OptionalJsonConverters.Register<Money>()` at startup.

`XTryDecorate` builds decorators with `ActivatorUtilities`, annotated for the trimmer: that is how Microsoft's
dependency injection activates every registered type, so it is as AOT-safe as the container itself.
`DefaultJsonSerializerContext` requires a source-generated `TypeInfoResolver` on its options, so JSON never falls back
to reflection.

It also provides source-generated JSON serialization contexts for Native AOT:

| Context | Types |
|---------|-------|
| `ResultJsonContext` | `Result`, `Result<TValue>` (for `object`, `string`, `int`, `long`, `bool`, `Guid`, `DateTime`, `DateTimeOffset`), `ElementCollection`, `ElementEntry` |
| `ElementCollectionContext` | `ElementCollection`, `ElementEntry`, `StringValues`, dictionary variants |
| `ElementEntryContext` | `ElementEntry`, `StringValues` |

Declare other `Result<TValue>` variants on your own context and put it in the resolver chain next to the library's
(a partial class cannot span assemblies, so `ResultJsonContext` itself cannot be extended):

```csharp
[JsonSerializable(typeof(Result<MyCustomType>))]
internal sealed partial class AppJsonContext : JsonSerializerContext;

options.TypeInfoResolverChain.Add(AppJsonContext.Default);
options.TypeInfoResolverChain.Add(ResultJsonContext.Default);
```

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Results` | `Result`, `Result<TValue>`, `ResultException`, `ResultJsonContext` |
| `System.Collections` | `ElementCollection`, `ElementEntry`, `ElementCollectionContext`, `ElementEntryContext` |
| `System` | `Disposable`, `HttpStatusCodeExtensions`, `ExceptionExtensions`, `JsonPayloadParser`, `CacheTypeAttribute`, `CacheTypeResolver`, `ICacheTypeResolver`, `MimeTypes`, `MemoryAwareCache<TKey, TValue>`, `WeakCacheEntry<T>`, `StringExtensions` |

---

## 📄 License

This project is licensed under the **Apache License 2.0** - see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
