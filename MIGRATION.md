# Migration Guide: Architectural Enhancements (v2.0)

## Migrating to Xpandables.Net 10.1.0

| Removed / changed | Use instead |
|---|---|
| `AddXServiceExports`, `IAddServiceExport`, `AddServiceExport`, `ExportOptions`, `RecursiveDirectoryCatalog` (MEF) | Implement `IAddService` (or derive `AddService`), add `Xpandables.Generators`, call `services.AddXServicesGenerated(configuration)` |
| `AddXServices(assemblies)` (reflection) | `services.AddXServicesGenerated(configuration)` |
| `CacheTypeResolver.RegisterAssemblies(...)`, `AddXCacheTypeResolver()` | `[CacheType("name")]` on the types + `services.AddXCacheTypesGenerated()`; or register `new CacheTypeResolver(map)` yourself |
| `ElementCollection` struct, `ElementCollection.Empty`, implicit conversion to `ReadOnlyDictionary` | `ElementCollection` is a class: create with `[]`, convert with `ToReadOnlyDictionary()`; it can now be `null` |
| `ConcurrentElementCollection` | `ElementCollection` (thread-safe) |
| `ChangeTypeNullable` | `T.Parse` / `T.TryParse` through `IParsable<T>` / `ISpanParsable<T>`, or `JsonSerializer` with a `JsonTypeInfo<T>` |
| `StaticConfiguration` | Build `IConfiguration` in the host (`WebApplication.CreateBuilder`, `Host.CreateApplicationBuilder`) |
| `MemoryAwareCache`, `WeakCacheEntry` | `IMemoryCache` / `HybridCache` (Microsoft.Extensions.Caching.*) |
| `MimeTypes` | `System.Net.Mime.MediaTypeNames` (constants); `FileExtensionContentTypeProvider` (ASP.NET Core) for extension lookup |
| `StringFormat(...)` | `string.Format`, interpolated strings, `string.Create(culture, $"...")`, `CompositeFormat` for reused templates |
| `DateOnlyJsonConverter`, `TimeOnlyJsonConverter` (+ nullable variants) | Nothing: System.Text.Json handles `DateOnly` / `TimeOnly` natively (ISO 8601) |
| Open-generic `XTryDecorate<TService, TDecorator, TMarker>` / `XTryDecorate(Type, Type, Type)` | Closed-type `XTryDecorate<TService, TDecorator>` per service |
| `GetException` / `GetHttpStatusCode` mappings | See BREAKING-CHANGES.md 10.1.0: unmatched codes now use `HttpRequestException(message, inner, statusCode)` |
| `TextCryptography` values encrypted before 10.1.0 | Re-encrypt: key derivation now uses 600 000 PBKDF2 iterations |
| `Optional.Some<string?>(null)` reporting a value (`IsEmpty == false`, `Value` throwing) | `Optional.Some(null)` is now empty (`IsEmpty == true`); represent "present but null" with a sentinel value or a dedicated type |
| `int value = optional;` (implicit `Optional<T>` → `T` conversion) | `int value = (int)optional;` or `optional.Value` |
| `Optional` as a record struct (`new Optional()`, `default(Optional)`, a variable typed `Optional`) | `Optional` is a static factory class (`Optional.Some(...)`, `Optional.Empty<T>()`); remove the struct usages |
| `operator <`, `<=`, `>`, `>=` between `Optional<T>` and `T` | removed; use `optional.CompareTo(value)` or `optional.CompareTo(Optional.Some(value))` (recompiling with a `T` that is an interface fails with `CS0019`, it is not source-compatible in that case) |
| `IStructuralComparable.CompareTo(object, comparer)` ignoring the `comparer` argument | the `comparer` is honoured; pass `Comparer<T>.Default` to reproduce the previous ordering, and pass a non-null comparer (`null` now throws `ArgumentNullException`) |
| `string text = entry;` (implicit `ElementEntry` → `string` conversion) | `entry.ToString()` for the `"key: values"` display text; `entry.Values` (a `StringValues`) for the value |
| `new QueryableEmpty<T>()` | `Array.Empty<T>().AsQueryable()` |
| `statusCode.IsTooManyRequestsOfficial` | `statusCode.IsTooManyRequests` |
| `ResultException.GetObjectData(SerializationInfo, StreamingContext)` / its serialization constructor | removed (`BinaryFormatter`-era `ISerializable`); serialize `ResultException.Result` with `ResultJsonContext` instead |
| `json.DeserializeAnonymousType(sample, options)` | `JsonSerializer.Deserialize(json, MyContext.Default.MyType)` with a named type in a `JsonSerializerContext` |
| `TextCryptography.Decrypt` with an empty `EncryptedValue.Value` returning `""` | throws `CryptographicException`; treat an empty cipher text as invalid input |

See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md) 10.1.0 for the full rationale behind each row, and
[docs/superpowers/pending-adjustments.md](./docs/superpowers/pending-adjustments.md) for the adjustments still
pending in other libraries of this repository.

---

This guide documents breaking changes introduced in version 2.0 of Xpandables.Net, which includes comprehensive architectural enhancements to the Result pattern, REST response handling, and ADO.NET repository infrastructure.

## Overview of Changes

### Breaking Changes (v1.x → v2.0)

1. **Result Pattern**: Removed implicit `Exception` conversion to `Result<TValue>`
2. **RestResponse**: Removed implicit conversion from `RestResponse` to `RestResponse<TResult>`
3. **Factory Pattern**: `IDataUnitOfWorkFactory.CreateAsync()` returns `ValueTask` instead of `Task`
4. **Repository**: `IDataRepository.InsertAsync<TIdentity>` relaxes generic constraint

### Non-Breaking Enhancements

1. ✅ Added `Result.TryGetValue<TValue>()` for safe type-aware value extraction
2. ✅ Added `Result.Merge(Result other, MergeStrategy)` with configurable merge semantics
3. ✅ Added `IEquatable<Result>` and `IEquatable<Result<TValue>>` for structural equality
4. ✅ Added `ConcurrentElementCollection` for thread-safe metadata scenarios
5. ✅ Improved factory allocation efficiency with `ValueTask`

---

## Breaking Change #1: Result Exception Handling

### ❌ Old Pattern (v1.x)

```csharp
// Implicit exception-to-result conversion
try
{
	var product = await GetProductAsync(id);
	Result<Product> result = product; // Direct assignment
	return result;
}
catch (Exception ex)
{
	// Implicit conversion allowed in older versions
	Result<Product> failureResult = ex; // ❌ NO LONGER WORKS
	return failureResult;
}
```

### ✅ New Pattern (v2.0)

```csharp
// Explicit failure construction required
try
{
	var product = await GetProductAsync(id);
	return Result.Success(product);
}
catch (ValidationException ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.BadRequest,
		error: ex.Message);
}
catch (NotFoundException ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.NotFound,
		error: ex.Message);
}
catch (Exception ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.InternalServerError,
		error: "An unexpected error occurred");
}
```

### Why This Change?

- **Eliminates Silent Failure**: Explicit construction makes error handling intent clear
- **Improves Debugging**: Stack trace and exception context are preserved via `.WithException()`
- **Type Safety**: Compiler ensures failures and successes are handled distinctly
- **Better Observability**: Exception details can be logged separately from Result metadata

### Migration Checklist

- [ ] Search codebase for `Result<T> =` assignments from catch blocks
- [ ] Replace implicit conversions with `Result.Failure()` or `Result.Failure<T>()`
- [ ] Use `.WithException(ex)` to preserve full exception context if needed
- [ ] Add explicit status codes to failures
- [ ] Update error messages to be user-facing rather than exception messages
- [ ] Run tests to verify all failure paths work

---

## Breaking Change #2: RestResponse Type Conversion

### ❌ Old Pattern (v1.x)

```csharp
// Implicit conversion from RestResponse to RestResponse<T>
RestResponse response = await httpClient.GetAsync(url);

// Implicit conversion - could silently fail
RestResponse<Product> typed = response; // ❌ NO LONGER WORKS
```

### ✅ New Pattern (v2.0)

```csharp
// Explicit validated conversion required
RestResponse response = await httpClient.GetAsync(url);

// Explicit conversion with validation
var typed = response.ToRestResponseValidated<Product>(
	throwOnMismatch: true);  // (default)

// Or with silent fallback
var typedSilent = response.ToRestResponseValidated<Product>(
	throwOnMismatch: false);
```

### Extension Method Details

```csharp
public static RestResponse<TResult> ToRestResponseValidated<TResult>(
	this RestResponse response,
	bool throwOnMismatch = true)
```

**Parameters:**
- `throwOnMismatch`: If `true`, throws `InvalidOperationException` when type mismatch detected
- Default is `true` for fail-fast behavior

**Behavior:**
- Returns `RestResponse<TResult>` with validated type conversion
- Throws `InvalidOperationException` if `throwOnMismatch=true` and types incompatible
- Returns result with default value if `throwOnMismatch=false` and types incompatible

### Migration Checklist

- [ ] Search for `RestResponse<T> =` assignments from non-generic `RestResponse`
- [ ] Replace with explicit `.ToRestResponseValidated<T>()` calls
- [ ] Evaluate error handling: should mismatches throw or use fallback?
- [ ] Add tests for type mismatch scenarios
- [ ] Review REST API contracts to ensure type consistency

---

## Breaking Change #3: Unit of Work Factory Returns ValueTask

### ❌ Old Pattern (v1.x)

```csharp
// Factory returned Task<IDataUnitOfWork>
Task<IDataUnitOfWork> CreateAsync(CancellationToken cancellationToken = default);

// Usage
IDataUnitOfWork unitOfWork = await unitOfWorkFactory.CreateAsync(ct);
```

### ✅ New Pattern (v2.0)

```csharp
// Factory now returns ValueTask<IDataUnitOfWork>
ValueTask<IDataUnitOfWork> CreateAsync(CancellationToken cancellationToken = default);

// Direct usage - same as before
IDataUnitOfWork unitOfWork = await unitOfWorkFactory.CreateAsync(ct);

// Or explicit ValueTask handling
var valueTask = unitOfWorkFactory.CreateAsync(ct);
if (valueTask.IsCompletedSuccessfully)
{
	unitOfWork = valueTask.Result;
}
else
{
	unitOfWork = await valueTask;
}
```

### Why This Change?

- **Allocation Efficiency**: Eliminates Task heap allocation when result is synchronous
- **Performance**: Reduces GC pressure in high-throughput scenarios
- **Modern .NET**: Aligns with .NET 10 best practices for async APIs
- **Backward Compatible Usage**: `await valueTask` works identically to `await task`

### Migration Checklist

- [ ] Update code calling `CreateAsync()` - should work unchanged with `await`
- [ ] If using explicit Task handling, convert to ValueTask patterns
- [ ] Benchmark to verify performance improvements in your scenarios
- [ ] Ensure no code assumes Task-specific behavior (e.g., `.ContinueWith()`)
- [ ] Update factory mock implementations in tests

### Impact Analysis

**No Impact On:**
- Direct `await` usage (most common pattern)
- LINQ chains with result (e.g., `.Select()`)
- Fire-and-forget patterns (not recommended anyway)
- Exception handling

**Potential Issues:**
- Code explicitly checking `task.IsCompleted` before awaiting
- Custom async utilities expecting Task
- Reflection-based code examining return type

---

## Breaking Change #4: Repository InsertAsync Generic Constraint Relaxed

### ❌ Old Pattern (v1.x)

```csharp
// TIdentity had struct constraint
Task<TIdentity> InsertAsync<TIdentity>(TData entity, CancellationToken cancellationToken = default)
	where TIdentity : struct;  // ← Constraint required

// Only worked with value types
long id = await repo.InsertAsync<long>(product, ct);      // ✅ Works
Guid id = await repo.InsertAsync<Guid>(product, ct);      // ✅ Works
string id = await repo.InsertAsync<string>(product, ct);  // ❌ Compile error!
```

### ✅ New Pattern (v2.0)

```csharp
// TIdentity has no constraint now
Task<TIdentity> InsertAsync<TIdentity>(TData entity, CancellationToken cancellationToken = default);

// Works with both value and reference types
long id = await repo.InsertAsync<long>(product, ct);      // ✅ Works
Guid id = await repo.InsertAsync<Guid>(product, ct);      // ✅ Works
string id = await repo.InsertAsync<string>(product, ct);  // ✅ Now works!
"custom-123" = await repo.InsertAsync<string>(product, ct); // ✅ Now works!
```

### Why This Change?

- **Greater Flexibility**: Supports reference type identities (strings, custom types)
- **Domain-Driven Design**: Allows TypedIds or custom identity objects
- **Backward Compatible**: Existing code using value type identities continues working
- **Modern Patterns**: Aligns with preference for reference-based identities

### Migration Checklist

- [ ] No code changes required in most cases
- [ ] If using custom identity types (reference types), they now compile
- [ ] Verify SQL builder generates correct IDENTITY retrieval for your types
- [ ] Update type constraints elsewhere if copying this pattern

### Custom Identity Type Example

```csharp
// Now possible with v2.0
public class ProductId
{
	public ProductId(string value) => Value = value;
	public string Value { get; }

	public override string ToString() => Value;
}

// Usage
var productId = await repository.InsertAsync<ProductId>(product, ct);
var product = await repository.GetByIdAsync(productId, ct);
```

---

## Non-Breaking Enhancements

### Enhancement #1: TryGetValue<TValue>()

```csharp
// New method for safe type-aware value extraction
bool TryGetValue<TValue>(out TValue? value);

// Usage
var result = new Result<Product> { Value = new Product { Id = 1 } };

if (result.TryGetValue(out Product? product))
{
	Console.WriteLine($"Got product: {product.Id}");
}
else
{
	Console.WriteLine("No value available");
}

// Type mismatch example
if (result.TryGetValue(out string? text))  // Fails - wrong type
{
	// Not executed
}
```

**Benefits:**
- Type-safe extraction without casting
- Avoids exception throwing for value absence
- Supports null values correctly
- High-performance pattern for hot paths

---

### Enhancement #2: MergeStrategy & Merge()

```csharp
// New enum for merge behavior control
public enum MergeStrategy
{
	Concat = 0,         // Merge duplicate keys: combine values
	Replace = 1,        // Replace existing with new value
	KeepExisting = 2,   // Keep existing, discard new value
	Throw = 3           // Throw on duplicate key
}

// New merge method
Result Merge(Result other, MergeStrategy strategy = MergeStrategy.Concat);

// Usage
var base Result = Result.Success("Operation completed");
var additional = new Result()
	.WithError("Warning", "Performance may be degraded");

var merged = baseResult.Merge(additional, MergeStrategy.Concat);
// Errors now contains both: original errors + "Warning"
```

**Merge Behaviors:**
- `Concat`: Merge values for duplicate keys (default)
- `Replace`: New value replaces existing
- `KeepExisting`: Keep original value, ignore new
- `Throw`: Throw `InvalidOperationException` on duplicate

---

### Enhancement #3: Structural Equality

```csharp
// Result now implements IEquatable<Result>
Result result1 = new Result().WithStatusCode(HttpStatusCode.OK);
Result result2 = new Result().WithStatusCode(HttpStatusCode.OK);

Assert.Equal(result1, result2);  // ✅ Now true

// Generic version
Result<string> typed1 = new() { Value = "test" };
Result<string> typed2 = new() { Value = "test" };

Assert.Equal(typed1, typed2);  // ✅ Now true
```

**Equality Considerations:**
- Compares StatusCode, Title, Detail, Location
- Compares Errors, Headers, Extensions collections by content
- Compares Value field (for generic Result<T>)
- Two instances with same content are equal (not reference equality)

---

### Enhancement #4: ConcurrentElementCollection

For multi-threaded scenarios, use `ConcurrentElementCollection` instead of default `ElementCollection`:

```csharp
// Thread-safe collection for concurrent access
var concurrent = ConcurrentElementCollection.With(
	new ElementEntry { Key = "header", Values = new StringValues("value1") });

// Concurrent Add is thread-safe
Task.Run(() => concurrent.Add("concurrent-key", "value"));

// ElementCollection is NOT thread-safe
var notConcurrent = new Result().Errors;  // ElementCollection
// Don't use in multi-threaded scenarios without external locking
```

---

## Migration Timeline

**Phase 1: Preparation (Week 1)**
- [ ] Update all NuGet package references to v2.0
- [ ] Run build and identify all compiler errors
- [ ] Review this migration guide thoroughly

**Phase 2: Update Failure Handling (Week 2)**
- [ ] Search for `Result<T> = ex` patterns
- [ ] Replace with `Result.Failure<T>()` constructions
- [ ] Add appropriate status codes and error messages
- [ ] Run unit tests

**Phase 3: Update REST Response Handling (Week 3)**
- [ ] Search for implicit `RestResponse` conversions
- [ ] Replace with `.ToRestResponseValidated<T>()`
- [ ] Add type mismatch tests
- [ ] Run integration tests

**Phase 4: Factory Updates (Week 4)**
- [ ] Update factory call sites (minimal changes expected)
- [ ] Verify `await` patterns work unchanged
- [ ] Remove any Task-specific code
- [ ] Run performance tests

**Phase 5: Testing & Validation (Week 5)**
- [ ] Run full test suite
- [ ] Perform integration testing
- [ ] Load testing if applicable
- [ ] Production deployment

---

## Troubleshooting

### "CS1929: Instance method not found" on Exception-to-Result

**Problem:**
```csharp
Result<Product> result = exception;  // ❌ CS1929
```

**Solution:**
```csharp
Result<Product> result = Result.Failure<Product>(
	statusCode: HttpStatusCode.InternalServerError,
	error: exception.Message);
```

---

### "CS0029: Cannot implicitly convert type" on RestResponse

**Problem:**
```csharp
RestResponse<int> typed = response;  // ❌ CS0029
```

**Solution:**
```csharp
RestResponse<int> typed = response.ToRestResponseValidated<int>();
```

---

### ValueTask Compatibility Issues

**Problem:**
```csharp
Task<IDataUnitOfWork> task = factory.CreateAsync(ct);  // ❌ Type mismatch
```

**Solution:**
```csharp
// Just use await - works identically
var unitOfWork = await factory.CreateAsync(ct);

// Or if you need the ValueTask:
ValueTask<IDataUnitOfWork> valueTask = factory.CreateAsync(ct);
```

---

## Support

For questions or issues during migration:

1. Check this document's troubleshooting section
2. Review example code in the repository
3. Search GitHub Issues for similar problems
4. Open a new discussion on GitHub

---

## See Also

- [Result Pattern Documentation](./RESULT_PATTERN.md)
- [Security Guide](./SECURITY.md)
- [API Reference](./API_REFERENCE.md)
