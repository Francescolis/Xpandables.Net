# Result Pattern API Documentation

## Overview

The `Result` and `Result<TValue>` types (namespace `System.Results`, package `Xpandables.Net`) represent operation outcomes with explicit success/failure semantics, structured error handling, and rich metadata support. A result carries an `HttpStatusCode`, so it maps directly to an HTTP response or to problem details.

## Table of Contents

1. [Core Types](#core-types)
2. [Creating Results](#creating-results)
3. [Accessing Values](#accessing-values)
4. [Error Handling](#error-handling)
5. [Metadata Management](#metadata-management)
6. [Merging Results](#merging-results)
7. [Functional Composition](#functional-composition)
8. [Type Conversions](#type-conversions)
9. [Equality and Hashing](#equality-and-hashing)
10. [Serialization](#serialization)
11. [Best Practices](#best-practices)
12. [Performance Considerations](#performance-considerations)

---

## Core Types

### Result

Non-generic result type for operations that don't return a specific value.

```csharp
public partial class Result : IEquatable<Result>
{
	public bool IsSuccess { get; }         // 2xx
	public bool IsFailure { get; }         // 4xx and 5xx (a 3xx is not a failure)
	public bool IsInformational { get; }   // 1xx

	public HttpStatusCode StatusCode { get; init; }  // HttpStatusCode.OK by default
	public string? Title { get; init; }
	public string? Detail { get; init; }
	public Uri? Location { get; init; }
	public ElementCollection Errors { get; init; }
	public ElementCollection Headers { get; init; }
	public ElementCollection Extensions { get; init; }

	[JsonIgnore]
	public Exception? Exception { get; internal set; }

	public object? GetObjectValue();
	public bool TryGetValue<TValue>(out TValue? value);
	public Result Merge(Result other);
	public Result Merge(Result other, MergeStrategy strategy);
	public Result<TValue> ToResult<TValue>(object? value = null);
	public ResultException ToResultException();
}
```

The properties are set through the static factories and the `With*` extension methods, not directly.
`new Result()` is a success with `HttpStatusCode.OK`.

### Result<TValue>

Generic result type for operations returning a specific value type.

```csharp
public class Result<TValue> : Result, IEquatable<Result<TValue>>
{
	public new TValue Value { get; init; }   // default when no value of type TValue is set: read as maybe null

	public static implicit operator Result<TValue>(TValue? value);   // a value: Result.Success(value); null: Result.NotFound<TValue>()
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

### ResultException

An exception that carries a failure `Result`. Its constructors that take a `Result` require a failure status code
(`EnsureFailure()` throws `InvalidOperationException` for any code that is not 4xx/5xx: 1xx, 2xx, 3xx); the
constructors without a `Result` throw `NotSupportedException`. `Try`/`TryAsync` return a `ResultException`'s own
result; `exception.ToResult()` returns a new failure with its status code, errors, headers and
extensions (see Failure from Exception).

---

## Creating Results

### Success Result

```csharp
// Non-generic success
Result success = Result.Success();
Result withStatus = Result.Success(HttpStatusCode.Accepted);
Result created = Result.Created();
Result noContent = Result.NoContent();
Result accepted = Result.Accepted();

// Generic success
Result<int> intResult = Result.Success(42);
Result<string> stringResult = Result.Success("value", HttpStatusCode.OK);
Result<Product> createdProduct = Result.Created(product);

// Using implicit conversion (a value is a success, null a 404)
Result<int> fromInt = 42;
Result<string> fromText = "text";
```

**Parameters:**
- `value`: The business result value (for generic Result<T>)
- `statusCode`: HTTP status code (default: `HttpStatusCode.OK`)

### Failure Result

```csharp
// Non-generic failure (HttpStatusCode.BadRequest by default)
Result failure = Result.Failure();
Result notFound = Result.Failure(HttpStatusCode.NotFound);

// Generic failure
Result<Product> failureTyped = Result.Failure<Product>(HttpStatusCode.NotFound);

// With errors
Result failed = Result.Failure(HttpStatusCode.BadRequest)
	.WithTitle("Validation failed")
	.WithError("field1", "error message 1")
	.WithError("field2", "error message 2");
```

### Named Factories

| Factory | Status | Content |
|---|---|---|
| `NotFound(key, message)` / `NotFound<T>(key, message)` | 404 | one error |
| `NotFound<T>()` | 404 | no error (what a `null` converts to) |
| `Conflict(key, message)` / `Conflict<T>(key, message)` | 409 | one error |
| `InternalServerError(exception)` / `InternalServerError<T>(exception)` | 500 | the exception |
| `Unauthorized()` / `Unauthorized<T>()` | 401 | — |
| `Forbidden()` / `Forbidden<T>()` | 403 | — |
| `UnprocessableEntity()` / `UnprocessableEntity<T>()` | 422 | — |
| `ServiceUnavailable()` / `ServiceUnavailable<T>()` | 503 | — |

### Failure from Exception

```csharp
try
{
	Product product = await GetProductAsync(id);
	return Result.Success(product);
}
catch (Exception ex)
{
	// Status code from the exception type, title from the status code,
	// the exception kept, problem-details errors in the message copied into Errors
	return ex.ToResult().ToResult<Product>();
}
```

The signature `ToResult(HttpStatusCode? statusCode = null, string? reason = null,
JsonNamingPolicy? namingPolicy = null)` uses the status code mapped from the exception type unless one is
given, and the status title unless a `reason` is given: the exception message never becomes the title by
itself. Two exception types ignore `statusCode` and `reason`:

- a `ValidationException` becomes a 400 failure titled "One or more validation errors occurred." with its validation
  errors, without the exception attached;
- a `ResultException` becomes a new failure with the status code, errors, headers and extensions of its result, and
  the title and detail of that status code.

### Try / TryAsync

```csharp
Result<int> parsed = ((Func<int>)(() => int.Parse(text, CultureInfo.InvariantCulture))).Try();
Result done = ((Action)(() => Save(order))).Try();
Result withArgs = ((Action<Order>)Save).Try(order);

Result<User> user = await FetchUserAsync(id).TryAsync();
Result saved = await SaveAsync(order).TryAsync();
```

Each returns a success, or the exception converted with `ToResult()` (a `ResultException` keeps its own result).

### From Validation Results

```csharp
IEnumerable<ValidationResult> validations = ...;   // must not be empty
Result invalid = validations.ToResult();
// 400, title "One or more validation errors occurred.", one error per member

Result fromException = validationException.ToResult();
```

An error that names no member is kept under `ValidationResultExtensions.ObjectLevelKey` (`$`).

---

## Accessing Values

### The Value Property

```csharp
Result<Product> result = Result.Success(new Product { Id = 1 });

if (result.IsSuccess && result.Value is { } product)
{
	// a success may carry no value (NoContent, Accepted, Success(null)): Value is read as maybe null
}
```

`Value` is `default` when no value of type `TValue` is set, including on a failure and on a success without a value.

### TryGetValue<TValue>()

**Signature:**
```csharp
public bool TryGetValue<TValue>(out TValue? value)
```

**Returns:**
- `true`: A value is set and is a `TValue`
- `false`: No value or type mismatch

**Usage:**

```csharp
Result<Product> result = Result.Success(new Product { Id = 1 });

// ✅ Safe: explicit type checking
if (result.TryGetValue(out Product? product))
{
	Console.WriteLine($"Product: {product.Id}");
}

// ✅ Type mismatch handled gracefully
if (result.TryGetValue(out string? text))  // Returns false
{
	// Not executed - types don't match
}
```

`TryGetValue` is defined on the non-generic `Result`, so it also reads the value of a result typed as `Result`.
`GetObjectValue()` returns the untyped value.

### IsSuccess / IsFailure / IsInformational

```csharp
Result result = Result.Success(HttpStatusCode.OK);

if (result.IsSuccess)        // 200-299
{
	// Process successful result
}

if (result.IsFailure)        // 400-599
{
	// Handle error
}

if (result.IsInformational)  // 100-199
{
	// Handle info response
}
```

---

## Error Handling

### Adding Errors

```csharp
Result result = Result.Failure();

// Add single error
result.WithError("fieldName", "Error message");
result.WithError(new ElementEntry("email", "Invalid format"));

// Add multiple errors at once
result.WithErrors(
[
	new ElementEntry("email", "Invalid format"),
	new ElementEntry("password", "Too short")
]);
```

`WithError`, `WithErrors` and `WithException` have `Result<TValue>` overloads that keep the generic type.

### Accessing Errors

```csharp
Result result = Result.Failure()
	.WithError("name", "Required field")
	.WithError("email", "Invalid format");

// Check if errors exist
if (!result.Errors.IsEmpty)
{
	// Enumerate errors
	foreach (ElementEntry error in result.Errors)
	{
		Console.WriteLine($"{error.Key}: {error.Values}");
	}
}

// Check a specific field
if (result.Errors.TryGetEntry("email", out ElementEntry? emailErrors))
{
	StringValues messages = emailErrors.Values;
}
```

### Exception Handling

```csharp
Result result = Result.Failure()
	.WithException(new InvalidOperationException("Details"));

// Access exception
if (result.Exception is not null)
{
	Console.WriteLine($"Exception: {result.Exception.Message}");
}
```

Attaching a second exception combines both into an `AggregateException`.

**Use Cases:**
- Preserve original exception stack trace
- Track nested errors during result propagation
- Logging and diagnostics

The exception is not serialized (`[JsonIgnore]`).

### Error Collection Semantics

```csharp
// Adding an existing key merges its values (keys are case-insensitive)
Result result = Result.Failure();
result.WithError("field", "error1");
result.WithError("Field", "error2");

StringValues fieldErrors = result.Errors.GetStringValues("field");
// fieldErrors: ["error1", "error2"]
```

Adding values identical to the key's current values (the same sequence) adds nothing; otherwise the new values are
appended, even one already present: adding `"error1"` to `["error1", "error2"]` gives `["error1", "error2", "error1"]`.

---

## Metadata Management

### Headers

```csharp
Result result = Result.Success()
	.WithHeader("X-RateLimit", "100")
	.WithHeader("X-Custom", "value");

// Access headers
foreach (ElementEntry header in result.Headers)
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
if (result.Extensions.TryGetEntry("correlationId", out ElementEntry? entry))
{
	Console.WriteLine($"Correlation: {entry.Values}");
}
```

### Batch Operations

```csharp
result.WithHeaders(
[
	new ElementEntry("X-Total-Count", "10"),
	new ElementEntry("X-Link", "next-page")
]);

result.WithExtensions(ElementCollection.With("cached", "true"));
```

### Other Properties

```csharp
result
	.WithStatusCode(HttpStatusCode.Created)
	.WithTitle("Created")
	.WithDetail("The order was created.")
	.WithLocation(new Uri("/orders/42", UriKind.Relative))
	.WithValue(order);
```

---

## Merging Results

### Basic Merge (Concatenation)

**Signature:**
```csharp
public Result Merge(Result other)
```

**Behavior:**
- Returns a new `Result`; neither instance is modified
- Keeps the failure's status (a failure is a 4xx or 5xx status): the current one, unless `other` fails and the
  current does not, or both fail and `other`'s is greater
- Title/Detail come with the status kept (`other`'s non-empty ones when both have the same status); location and
  value are the current result's
- Concatenates errors, headers, extensions (duplicates merge values)
- Combines exceptions

**Example:**

```csharp
Result baseResult = Result.Failure(HttpStatusCode.BadRequest)
	.WithError("general", "Processing failed");

Result additionalResult = Result.Failure(HttpStatusCode.Conflict)
	.WithError("general", "Some items had conflicts");

Result merged = baseResult.Merge(additionalResult);

// - StatusCode: Conflict (the higher failure, from additionalResult)
// - Error 'general': ["Processing failed", "Some items had conflicts"]
```

### Merge with Strategy

**Signature:**
```csharp
public Result Merge(Result other, MergeStrategy strategy)
```

**Strategy Behaviors:**

#### Concat (Default)
```csharp
Result result1 = Result.Failure().WithError("code", "error1");
Result result2 = Result.Failure().WithError("code", "error2");

Result merged = result1.Merge(result2, MergeStrategy.Concat);
// "code" errors: ["error1", "error2"]
```

#### Replace
```csharp
Result merged = result1.Merge(result2, MergeStrategy.Replace);
// "code" errors: ["error2"]  (old value discarded)
```

#### KeepExisting
```csharp
Result merged = result1.Merge(result2, MergeStrategy.KeepExisting);
// "code" errors: ["error1"]  (new value ignored)
```

#### Throw
```csharp
try
{
	Result merged = result1.Merge(result2, MergeStrategy.Throw);
}
catch (InvalidOperationException ex)
{
	// Duplicate key 'code' encountered during merge with MergeStrategy.Throw.
}
```

The strategy applies to errors, headers and extensions alike.

### Use Cases for Merging

```csharp
// Aggregating validation errors from multiple services
async Task<Result> ValidateOrderAsync(Order order)
{
	Result result = Result.Success();

	result = result.Merge(await inventoryService.ValidateAsync(order.Items));
	result = result.Merge(await paymentService.ValidateAsync(order.Payment));
	result = result.Merge(await shippingService.ValidateAsync(order.Address));

	return result.Errors.IsEmpty
		? result
		: result.WithStatusCode(HttpStatusCode.BadRequest);
}
```

---

## Functional Composition

```csharp
Result<User> result = FetchUser(id);

// Match — fold into a single value
string message = result.Match(
	ok: user => $"Found: {user?.Name}",
	fail: failure => $"Error: {failure.StatusCode}");

// Switch — execute side effects
result.Switch(
	ok: user => Console.WriteLine($"Found {user?.Name}"),
	fail: failure => Console.WriteLine($"Error {failure.StatusCode}"));

// Map — transform the value of a success
Result<string?> name = result.Map(user => user?.Name);

// Bind — chain a result-returning operation onto a success
Result<Order> order = result.Bind(user => user is null ? Result.NotFound<Order>("user", "No user.") : FetchLatestOrder(user.Id));

// LINQ query syntax (Select / SelectMany)
Result<OrderSummary> summary =
	from user in FetchUser(id)
	from latest in FetchLatestOrder(user!.Id)   // FetchUser never succeeds without a user
	select new OrderSummary(user.Name, latest!.Total);
```

`fail` receives every result that is not a success (2xx): a failure, and also a redirect (3xx) or an informational
result; `Map`/`Bind` carry it over unchanged.

Their delegates receive a `TValue?`: a success may carry no value (`NoContent`, `Accepted`), and then receives the
default one. On a failure, `Map`, `Bind`, `Select` and `SelectMany` return the failure converted to the new value type (status,
title, detail, location, errors, headers, extensions and exception kept). On a success, `Map` and `Select` return the
success with the mapped value: everything else it carries is kept (its status, a `201 Created` staying 201, its title,
detail, location, errors, headers, extensions and exception), the collections copied.

---

## Type Conversions

### Result to Result<T>

```csharp
Result nonGeneric = Result.Success();

// Convert to generic with the current value (when it is a T) or default
Result<string> typed = nonGeneric.ToResult<string>();

// Convert to generic with a value
Result<Product> typed2 = Result.Created().ToResult<Product>(product);
```

`ToResult<TValue>` copies the status code, title, detail, location, exception, errors, headers and extensions: the
converted result has collections of its own, so an error added to one result is not seen by the other.

### Result<T> to Result

```csharp
Result<Product> typed = Result.Success(new Product());

// Result<T> derives from Result
Result nonGeneric = typed;
```

### Result to Exception

```csharp
Result failure = Result.NotFound("id", "No such product");

ResultException exception = failure.ToResultException();
// Requires a failure status code; throws InvalidOperationException for a success
```

### RestResponse Conversion (Xpandables.Rests)

```csharp
RestResponse response = await restClient.SendAsync(request);

RestResponse<Product> typed = response.ToRestResponseValidated<Product>(throwOnMismatch: true);
// Throws InvalidOperationException when a value is set and is not a Product

RestResponse<Product> lenient = response.ToRestResponseValidated<Product>(throwOnMismatch: false);
// A value that is not a Product becomes default(Product); status and metadata are kept
```

The converted response takes over the original's resources, except a value that is not a `Product` (the lenient
case), which stays with the original: dispose both in that case.

---

## Equality and Hashing

### Structural Equality

```csharp
// Two Results with the same content are equal
Result result1 = Result.Success(HttpStatusCode.OK);
Result result2 = Result.Success(HttpStatusCode.OK);

bool same = result1 == result2;        // true
bool equal = result1.Equals(result2);  // true

// Generic Results
Result<string> r1 = "test";
Result<string> r2 = "test";

bool sameValue = r1 == r2;             // true
```

### Equality Comparison Details

- **StatusCode**: Compared by value
- **Title, Detail, Location**: Compared by value (null-safe)
- **Value**: Compared with the default equality comparer of `TValue` on `Result<TValue>` (a value never set is the
  default one), of `object` on `Result`
- **Errors, Headers, Extensions**: Same entries in any order; keys case-insensitive, values ordinal and in order
- **Exception**: Not compared
- **Type**: Compared: a `Result` never equals a `Result<TValue>`, through `Equals` or `==`, in either order.

### Hash Code

`GetHashCode()` combines the status code, title, detail, location, collections and value. A result is mutable through
the `With*` methods, so its hash code changes with it: do not use a result as a dictionary key or set element while it
can still change.

---

## Serialization

A `Result` is an outcome, not a payload: it is not serialized. ASP.NET Core writes its value, or its problem details;
System.Rests reads a response's value and problem details into one. A Native AOT minimal API lists each `Result` and
`Result<T>` its endpoints return on its own source-generated context, because the Request Delegate Generator asks for the metadata
of the declared return type when it builds the endpoint; that metadata is never used to write the result.

`ElementCollection` serializes on its own (`ElementCollectionContext`) as an array of
`{ "key": ..., "values": [...] }` objects.

---

## Best Practices

### 1. Construct Failures Explicitly

```csharp
// ✅ GOOD: explicit status code and errors
catch (ValidationException ex)
{
	return ex.ToResult().ToResult<Product>();
}

// ✅ GOOD: a named factory
return Result.NotFound<Product>("id", $"No product {id}");
```

### 2. Use TryGetValue for Type-Safe Access

```csharp
// ✅ GOOD: safe type checking
if (result.TryGetValue(out Product? product))
{
	ProcessProduct(product);
}

// ❌ AVOID: casting, null checking
var cast = result.GetObjectValue() as Product;
if (cast != null)
{
	ProcessProduct(cast);
}
```

### 3. Preserve Exception Context

```csharp
// ✅ GOOD: preserve exception for diagnostics
catch (Exception ex)
{
	_logger.LogError(ex, "Operation failed");
	return Result.InternalServerError<Product>(ex);
}

// ❌ AVOID: losing exception information
catch (Exception ex)
{
	return Result.Failure<Product>(HttpStatusCode.InternalServerError)
		.WithError("error", ex.Message);
	// Stack trace lost, and the message may leak internals
}
```

### 4. Use Merge for Aggregation

```csharp
// ✅ GOOD: aggregate results from multiple sources
Result validation = Result.Success()
	.Merge(await ValidateInventory())
	.Merge(await ValidatePayment());
```

### 5. Choose Appropriate Merge Strategy

```csharp
result.Merge(other, MergeStrategy.Concat);        // Preserve all information
result.Merge(other, MergeStrategy.Replace);       // Newer values override
result.Merge(other, MergeStrategy.KeepExisting);  // Conservative approach
result.Merge(other, MergeStrategy.Throw);         // Strict validation
```

---

## Performance Considerations

### Allocation Efficiency

- The `With*` methods mutate the instance and return it: a fluent chain creates no intermediate result.
- `Merge` allocates one new result (with its own collections).
- `ElementCollection` caches its enumeration snapshot until the next write.

### Concurrency Notes

```csharp
// ✅ ElementCollection is thread-safe: safe to share across threads
Result result = Result.Failure();
Task.Run(() => result.Errors.Add("key1", "value"));
Task.Run(() => result.Errors.Add("key2", "value"));
```

The `With*` methods themselves set properties without synchronization: build a result on one thread before sharing it.

### Value Type Performance

```csharp
// ✅ TryGetValue reads the stored value with one type test, without allocating
if (result.TryGetValue(out int value))
{
	ProcessValue(value);
}

// ❌ Returns the stored box: the caller still has to test and unbox it
object? boxed = result.GetObjectValue();
```

A result stores its value as `object`: a value-type value is boxed once, when the result is created.

### String Operations

```csharp
// ✅ Status code is an enum (efficient)
if (result.StatusCode == HttpStatusCode.OK) { }

// ✅ String fields only when needed
string? title = result.Title;  // Null if not set
```

---

## See Also

- [System.Net README](./System.Net/README.md)
- [Security Guide](./SECURITY.md)
- [Architecture Documentation](./ARCHITECTURE.md)
