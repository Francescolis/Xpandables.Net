# 📦 System.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Net.svg)](https://www.nuget.org/packages/Xpandables.Net)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Net.svg)](https://www.nuget.org/packages/Xpandables.Net)

**Base implementation package providing Result pattern, Element collections, Disposable base class, and HTTP/exception utilities**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Result Pattern](#-result-pattern) • [Collections](#-element-collections) • [Utilities](#-utilities) • [AOT Compatibility](#-aot-compatibility)

---

## 📋 Overview

**Xpandables.Net** is the foundation package for the Xpandables ecosystem. It provides the core **Result pattern** implementation for railway-oriented programming, a **key-value collection** system (`ElementCollection`), and essential utilities including HTTP status code extensions and exception handling. Built with **.NET 10** and **Native AOT** compatibility.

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
    // ArgumentNullException → 400, UnauthorizedAccessException → 401,
    // KeyNotFoundException → 404, TimeoutException → 408, etc.
    Result result = ex.ToResult();
}
```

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

## ✨ What's New in v2.0

### 🔒 Explicit Failure Construction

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

### 🎯 Validated RestResponse Conversion

Type-safe conversion with validation, no implicit conversions:

```csharp
RestResponse response = await httpClient.GetAsync(url);

// ✅ Explicit validated conversion
var typed = response.ToRestResponseValidated<Product>(throwOnMismatch: true);

// Safe fallback without throwing
var silent = response.ToRestResponseValidated<Product>(throwOnMismatch: false);
```

### ⚡ ValueTask Factory Allocation Efficiency

The unit-of-work factory now returns `ValueTask` to eliminate allocations when result is synchronous:

```csharp
// Faster for synchronous completion (no Task heap allocation)
IDataUnitOfWork unitOfWork = await factory.CreateAsync(ct);
// Same API as before, better performance under the hood
```

### 🧹 Relaxed Repository Identity Typing

Repositories now support both value type and reference type identities:

```csharp
// ✅ Value types: still works
long id = await repo.InsertAsync<long>(entity, ct);

// ✅ Reference types: now works too!
string customId = await repo.InsertAsync<string>(entity, ct);
ProductId typed = await repo.InsertAsync<ProductId>(entity, ct);
```

### 🧵 Thread-Safe Metadata Collections

Use `ConcurrentElementCollection` for multi-threaded scenarios:

```csharp
// ⚠️ ElementCollection is NOT thread-safe
Result result = new();
// Don't use result.Errors/Headers from multiple threads

// ✅ Use this for concurrent access
ConcurrentElementCollection concurrent = 
    ConcurrentElementCollection.With("key", "value");

// Now multiple threads can safely add/read
Task.Run(() => concurrent.Add("thread1-key", "value"));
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
| **Concurrency** | Documented ElementCollection limitations, ConcurrentElementCollection option | Safe async/multi-threaded scenarios |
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

```csharp
using System.Collections;

// Create collections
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

The package provides source-generated JSON serialization contexts for Native AOT:

| Context | Types |
|---------|-------|
| `ResultJsonContext` | `Result`, `Result<TValue>` (for `object`, `string`, `int`, `long`, `bool`, `Guid`, `DateTime`, `DateTimeOffset`), `ElementCollection`, `ElementEntry` |
| `ElementCollectionContext` | `ElementCollection`, `ElementEntry`, `StringValues`, dictionary variants |
| `ElementEntryContext` | `ElementEntry`, `StringValues` |

Register additional `Result<TValue>` variants by extending the partial class:

```csharp
[JsonSerializable(typeof(Result<MyCustomType>))]
public partial class ResultJsonContext : JsonSerializerContext { }
```

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Results` | `Result`, `Result<TValue>`, `ResultException`, `ResultJsonContext` |
| `System.Collections` | `ElementCollection`, `ElementEntry`, `ElementCollectionContext`, `ElementEntryContext`, `QueryableEmpty<T>` |
| `System` | `Disposable`, `HttpStatusCodeExtensions`, `ExceptionExtensions`, `JsonPayloadParser` |

---

## 📄 License

This project is licensed under the **Apache License 2.0** - see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
