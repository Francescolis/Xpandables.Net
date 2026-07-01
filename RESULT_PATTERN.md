# Result Pattern API Documentation

## Overview

The `Result` and `Result<TValue>` types provide a comprehensive pattern for representing operation outcomes with explicit success/failure semantics, structured error handling, and rich metadata support.

## Table of Contents

1. [Core Types](#core-types)
2. [Creating Results](#creating-results)
3. [Accessing Values](#accessing-values)
4. [Error Handling](#error-handling)
5. [Metadata Management](#metadata-management)
6. [Merging Results](#merging-results)
7. [Type Conversions](#type-conversions)
8. [Best Practices](#best-practices)
9. [Performance Considerations](#performance-considerations)

---

## Core Types

### Result

Non-generic result type for operations that don't return a specific value.

```csharp
public partial class Result : IEquatable<Result>
{
	public HttpStatusCode StatusCode { get; internal set; }
	public string? Title { get; internal set; }
	public string? Detail { get; internal set; }
	public Uri? Location { get; internal set; }
	public ElementCollection Errors { get; init; }
	public ElementCollection Headers { get; init; }
	public ElementCollection Extensions { get; init; }
	public object? Value { get; internal set; }
	public Exception? Exception { get; internal set; }

	// Key methods documented below
}
```

### Result<TValue>

Generic result type for operations returning a specific value type.

```csharp
public class Result<TValue> : Result, IEquatable<Result<TValue>>
{
	public TValue? Value { get; init; }

	// All Result methods plus generic-specific methods
}
```

### MergeStrategy

Enum controlling duplicate key handling during merge operations.

```csharp
public enum MergeStrategy
{
	/// <summary>Concatenate values for duplicate keys (default)</summary>
	Concat = 0,

	/// <summary>Keep the existing value, discard new value</summary>
	KeepExisting = 1,

	/// <summary>Replace existing value with new value</summary>
	Replace = 2,

	/// <summary>Throw InvalidOperationException on duplicate key</summary>
	Throw = 3
}
```

---

## Creating Results

### Success Result

```csharp
// Non-generic success
Result success = Result.Success();
Result withStatus = Result.Success(HttpStatusCode.Created);

// Generic success
Result<int> intResult = Result.Success(42);
Result<string> stringResult = Result.Success("value", HttpStatusCode.OK);

// Using implicit conversion
Result<int> implicit = 42;  // ✅ Works
Result<string> implicit2 = "text";  // ✅ Works
```

**Parameters:**
- `value`: The business result value (for generic Result<T>)
- `statusCode`: HTTP status code (default: `HttpStatusCode.OK`)

### Failure Result

```csharp
// Non-generic failure
Result failure = Result.Failure(HttpStatusCode.BadRequest, "Validation failed");

// Generic failure
Result<Product> failureTyped = Result.Failure<Product>(
	statusCode: HttpStatusCode.NotFound,
	error: "Product not found");

// With multiple errors
Result failed = Result.Failure(HttpStatusCode.BadRequest)
	.WithError("field1", "error message 1")
	.WithError("field2", "error message 2");
```

**Parameters:**
- `statusCode`: HTTP status code for the failure
- `error`: Single error message (optional)

### Failure from Exception

```csharp
// Direct exception handling
try
{
	var result = await GetDataAsync();
	return Result.Success(result);
}
catch (ValidationException ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.BadRequest,
		error: ex.Message)
		.WithException(ex);
}
```

---

## Accessing Values

### Direct Property Access (Unsafe)

```csharp
var result = new Result<Product> { Value = new Product { Id = 1 } };

// ❌ Dangerous: Exception if value is null
var product = result.Value;

// ❌ Dangerous: No type checking
var value = result.Value as User;  // Returns null if type mismatch
```

### TryGetValue<TValue>() (Safe)

**Signature:**
```csharp
public bool TryGetValue<TValue>(out TValue? value)
```

**Returns:**
- `true`: Value exists and is compatible with TValue
- `false`: No value or type mismatch

**Usage:**

```csharp
var result = new Result<Product> { Value = new Product { Id = 1 } };

// ✅ Safe: Explicit type checking
if (result.TryGetValue(out Product? product))
{
	Console.WriteLine($"Product: {product.Id}");
}
else
{
	Console.WriteLine("No product found");
}

// ✅ Type mismatch handled gracefully
if (result.TryGetValue(out string? text))  // Returns false
{
	// Not executed - types don't match
}
```

**Performance:**
- No boxing/unboxing for value types
- Single type check via `is` operator
- High-performance pattern for hot paths
- Commonly used in result aggregation

**Best Practices:**
- Use `TryGetValue` instead of casting when type is known at compile time
- Prefer in high-frequency code paths
- Combines safety with performance

### IsSuccess / IsFailure / IsInformational

```csharp
var result = Result.Success(HttpStatusCode.OK);

if (result.IsSuccess)  // ✅ 200-299 range
{
	// Process successful result
}

if (result.IsFailure)  // ❌ 400-599 range
{
	// Handle error
}

if (result.IsInformational)  // ℹ️ 100-199 range
{
	// Handle info response
}
```

---

## Error Handling

### Adding Errors

```csharp
Result result = Result.Success();

// Add single error
result.WithError("fieldName", "Error message");

// Add multiple errors at once
result.WithErrors(
	new ElementEntry { Key = "email", Values = "Invalid format" },
	new ElementEntry { Key = "password", Values = "Too short" }
);
```

### Accessing Errors

```csharp
Result result = Result.Success()
	.WithError("name", "Required field")
	.WithError("email", "Invalid format");

// Check if errors exist
if (result.Errors.Count > 0)
{
	// Enumerate errors
	foreach (var error in result.Errors)
	{
		Console.WriteLine($"{error.Key}: {error.Values}");
	}
}

// Check specific field
if (result.Errors.ContainsKey("email"))
{
	var emailErrors = result.Errors.First(e => e.Key == "email").Values;
}
```

### Exception Handling

```csharp
Result result = Result.Success()
	.WithException(new InvalidOperationException("Details"));

// Access exception
if (result.Exception is not null)
{
	Console.WriteLine($"Exception: {result.Exception.Message}");
}
```

**Use Cases:**
- Preserve original exception stack trace
- Track nested errors during result propagation
- Logging and diagnostics

### Error Collection Semantics

```csharp
// ElementCollection auto-merges duplicate keys
var result = Result.Success();
result.WithError("field", "error1");
result.WithError("field", "error2");

// Result: field contains ["error1", "error2"]
var fieldErrors = result.Errors.First(e => e.Key == "field").Values;
// fieldErrors: ["error1", "error2"]
```

---

## Metadata Management

### Headers

```csharp
Result result = Result.Success()
	.WithHeader("X-RateLimit", "100")
	.WithHeader("X-Custom", "value");

// Access headers
foreach (var header in result.Headers)
{
	Console.WriteLine($"{header.Key}: {header.Values}");
}
```

### Extensions

```csharp
// Add custom metadata
Result result = Result.Success()
	.WithExtension("correlationId", "abc-123")
	.WithExtension("userId", "user-456");

// Access extensions
if (result.Extensions.TryGetValue("correlationId", out var entry))
{
	Console.WriteLine($"Correlation: {entry.Values}");
}
```

### Batch Operations

```csharp
// Add multiple items
result.WithHeaders(
	new ElementEntry { Key = "X-Total-Count", Values = "10" },
	new ElementEntry { Key = "X-Link", Values = "next-page" }
);

result.WithExtensions(
	new ElementEntry { Key = "cached", Values = "true" }
);
```

---

## Merging Results

### Basic Merge (Concatenation)

**Signature:**
```csharp
public Result Merge(Result other)
```

**Behavior:**
- Adopts non-empty Title/Detail from `other`
- Concatenates errors, headers, extensions (duplicates merge values)
- Combines exceptions

**Example:**

```csharp
var baseResult = Result.Success(HttpStatusCode.OK)
	.WithError("general", "Processing initiated");

var additionalResult = new Result()
	.WithStatusCode(HttpStatusCode.PartialContent)
	.WithError("general", "Some items had warnings");

var merged = baseResult.Merge(additionalResult);

// Result:
// - StatusCode: OK (from baseResult)
// - Error 'general': ["Processing initiated", "Some items had warnings"]
// - Other metadata combined
```

### Merge with Strategy

**Signature:**
```csharp
public Result Merge(Result other, MergeStrategy strategy)
```

**Parameters:**
- `strategy`: Controls duplicate key handling

**Strategy Behaviors:**

#### Concat (Default)
```csharp
var result1 = Result.Success().WithError("code", "error1");
var result2 = new Result().WithError("code", "error2");

var merged = result1.Merge(result2, MergeStrategy.Concat);
// "code" errors: ["error1", "error2"]
```

#### Replace
```csharp
var result1 = Result.Success().WithError("code", "old");
var result2 = new Result().WithError("code", "new");

var merged = result1.Merge(result2, MergeStrategy.Replace);
// "code" errors: ["new"]  (old value discarded)
```

#### KeepExisting
```csharp
var result1 = Result.Success().WithError("code", "first");
var result2 = new Result().WithError("code", "second");

var merged = result1.Merge(result2, MergeStrategy.KeepExisting);
// "code" errors: ["first"]  (new value ignored)
```

#### Throw
```csharp
var result1 = Result.Success().WithError("code", "error1");
var result2 = new Result().WithError("code", "error2");

try
{
	var merged = result1.Merge(result2, MergeStrategy.Throw);
	// ❌ Throws InvalidOperationException: Duplicate key 'code'
}
catch (InvalidOperationException ex)
{
	// Handle
}
```

### Use Cases for Merging

```csharp
// Aggregating validation errors from multiple services
async Task<Result> ValidateOrderAsync(Order order)
{
	var result = Result.Success();

	var inventoryValidation = await inventoryService.ValidateAsync(order.Items);
	result = result.Merge(inventoryValidation);

	var paymentValidation = await paymentService.ValidateAsync(order.Payment);
	result = result.Merge(paymentValidation);

	var shippingValidation = await shippingService.ValidateAsync(order.Address);
	result = result.Merge(shippingValidation);

	return result;
}

// Combining operation results with different status codes
Result<AggregateData> CombineResults(
	Result<Data1> data1Result,
	Result<Data2> data2Result)
{
	// If either failed, merge their errors
	if (!data1Result.IsSuccess || !data2Result.IsSuccess)
	{
		var errors = new Result();
		if (!data1Result.IsSuccess)
			errors = errors.Merge(data1Result);
		if (!data2Result.IsSuccess)
			errors = errors.Merge(data2Result);

		return Result.Failure<AggregateData>(errors.StatusCode);
	}

	// Both succeeded
	return Result.Success(new AggregateData
	{
		Data1 = data1Result.Value!,
		Data2 = data2Result.Value!
	});
}
```

---

## Type Conversions

### Result to Result<T>

```csharp
var nonGeneric = Result.Success();

// Convert to generic with default value
Result<string> typed = nonGeneric.ToResult<string>();

// Convert to generic with value
Result<Product> typed2 = Result.Success()
	.ToResult<Product>();
```

### Result<T> to Result

```csharp
var typed = new Result<Product> { Value = new Product() };

// Implicit conversion
Result nonGeneric = typed;  // ✅ Works

// Or explicit
Result explicit = typed.ToString();  // ✅ Works
```

### Exception Conversion

```csharp
// Convert result's exception to Result
Result<T> result = Result.Success<T>(value);
if (result.Exception is not null)
{
	var exceptionResult = result.ToResultException();
	// Returns Result with failure status and exception
}
```

### RestResponse Conversion

```csharp
// Non-generic to generic with validation
RestResponse response = await httpClient.GetAsync(url);

var typed = response.ToRestResponseValidated<Product>(throwOnMismatch: true);
// Throws InvalidOperationException if type mismatch

var typedSilent = response.ToRestResponseValidated<Product>(throwOnMismatch: false);
// Returns default Result<Product> if type mismatch
```

---

## Equality and Hashing

### Structural Equality

```csharp
// Two Results with same content are equal
Result result1 = new Result().WithStatusCode(HttpStatusCode.OK);
Result result2 = new Result().WithStatusCode(HttpStatusCode.OK);

Assert.True(result1 == result2);  // ✅ Structural equality
Assert.True(result1.Equals(result2));  // ✅ IEquatable

// Generic Results
Result<string> r1 = "test";
Result<string> r2 = "test";

Assert.True(r1 == r2);  // ✅ Equal values
```

### Equality Comparison Details

- **StatusCode**: Compared by value
- **Title, Detail, Location**: String comparison (null-safe)
- **Value**: Content comparison (for Result<T>)
- **Errors, Headers, Extensions**: Content-based collection comparison
- **Exception**: Not compared (metadata only)

### Hash Code

```csharp
var result = Result.Success(HttpStatusCode.OK);

int hash = result.GetHashCode();

// Consistent hashing for dictionary/set usage
var dict = new Dictionary<Result, string>
{
	{ result, "value" }
};
```

**Hash Code Composition:**
- Combines StatusCode, Title, Detail, Location
- Includes Values from all collections (Errors, Headers, Extensions)
- Consistent across multiple calls for same content

---

## Best Practices

### 1. Always Use Explicit Failure Construction

```csharp
// ✅ GOOD: Explicit, clear intent
catch (ValidationException ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.BadRequest,
		error: "Product validation failed");
}

// ❌ AVOID: Implicit conversion
catch (ValidationException ex)
{
	return Result.Failure<Product>(HttpStatusCode.InternalServerError);
}
```

### 2. Use TryGetValue for Type-Safe Access

```csharp
// ✅ GOOD: Safe type checking
if (result.TryGetValue(out Product? product))
{
	ProcessProduct(product);
}

// ❌ AVOID: Casting, null checking
var product = result.Value as Product;
if (product != null)
{
	ProcessProduct(product);
}
```

### 3. Preserve Exception Context

```csharp
// ✅ GOOD: Preserve exception for diagnostics
catch (Exception ex)
{
	_logger.LogError(ex, "Operation failed");
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.InternalServerError,
		error: "Internal error")
		.WithException(ex);
}

// ❌ AVOID: Losing exception information
catch (Exception ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.InternalServerError,
		error: ex.Message);
	// Stack trace and context lost
}
```

### 4. Use Merge for Aggregation

```csharp
// ✅ GOOD: Aggregate results from multiple sources
Result validationResult = Result.Success();
validationResult = validationResult.Merge(
	await ValidateInventory());
validationResult = validationResult.Merge(
	await ValidatePayment());

return validationResult.IsSuccess 
	? Result.Success() 
	: validationResult;

// ❌ AVOID: Manual error collection
Result validationResult = Result.Success();
try
{
	await ValidateInventory();
	await ValidatePayment();
}
catch
{
	// Loses structured error details
}
```

### 5. Choose Appropriate Merge Strategy

```csharp
// ✅ Concat: Preserve all information
result.Merge(other, MergeStrategy.Concat);

// ✅ Replace: Newer values override
result.Merge(other, MergeStrategy.Replace);

// ✅ KeepExisting: Conservative approach
result.Merge(other, MergeStrategy.KeepExisting);

// ✅ Throw: Strict validation
result.Merge(other, MergeStrategy.Throw);
```

---

## Performance Considerations

### Allocation Efficiency

```csharp
// ✅ ValueTask minimizes allocations
ValueTask<IDataUnitOfWork> CreateAsync(...);

// Result structs are cheaper than classes
public readonly record struct ElementCollection { ... }
```

### Concurrency Notes

```csharp
// ⚠️ ElementCollection is NOT thread-safe
var result = new Result();
// Don't use result.Errors/Headers/Extensions from multiple threads

// ✅ Use ConcurrentElementCollection for multi-threaded scenarios
var concurrent = ConcurrentElementCollection.With(...);
```

### Value Type Performance

```csharp
// ✅ TryGetValue avoids boxing
if (result.TryGetValue(out int value))
{
	// No boxing for value type
	ProcessValue(value);
}

// ❌ Could box if Value property used carelessly
object boxed = result.Value;  // Boxes if int
```

### String Operations

```csharp
// ✅ Status code is enum (efficient)
if (result.StatusCode == HttpStatusCode.OK) { }

// ✅ String fields only when needed
var title = result.Title;  // Null if not set

// ❌ Avoid unnecessary string allocations
string description = $"{result.Title} - {result.Detail}";
```

---

## See Also

- [Migration Guide](./MIGRATION.md)
- [Security Guide](./SECURITY.md)
- [Architecture Documentation](./ARCHITECTURE.md)
