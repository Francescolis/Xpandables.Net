# Architecture & Design

## Executive Summary

Xpandables.Net is a set of .NET 11 libraries built around a few shared ideas:

1. **Result Pattern** — operation outcomes as values (`Result`, `Result<TValue>`), carrying an HTTP status code and rich metadata
2. **REST Response Handling** — typed REST responses that wrap a `Result` and own the HTTP resources behind them
3. **ADO.NET Data Access** — provider-agnostic persistence with parameterized SQL, generated record metadata and allocation-efficient factories
4. **Generation instead of reflection** — every registration, record map and converter is written at compile time, so the libraries behave the same under trimming and Native AOT

This document explains the "why" behind each design decision.

---

## Table of Contents

1. [Package Layout](#package-layout)
2. [Design Principles](#design-principles)
3. [Core Domains](#core-domains)
4. [Performance Considerations](#performance-considerations)
5. [Security Model](#security-model)
6. [Thread Safety & Concurrency](#thread-safety--concurrency)
7. [AOT & Trimming](#aot--trimming)

---

## Package Layout

| Package | Depends on |
|---|---|
| Xpandables.Generators | — (an analyzer package, `netstandard2.0`) |
| Xpandables.Net | Generators |
| Xpandables.Validations | Generators |
| Xpandables.AsyncPaged | — (Generators runs when the library builds; it is not a package dependency) |
| Xpandables.Handlers | Net, AsyncPaged, Generators |
| Xpandables.Rests | Net, AsyncPaged, Generators |
| Xpandables.Data | AsyncPaged, Generators |
| Xpandables.Events | Net, Data, Generators |
| Xpandables.AspNetCore.Net | Data, Events, Handlers, Validations, Generators |
| Xpandables.AspNetCore.AsyncPaged | AspNetCore.Net |
| Xpandables.AspNetCore.Mvc | AspNetCore.Net |
| Xpandables.EntityFramework | EF Core only |

- **Xpandables.Net** is the foundation: results, optionals, element collections, states, JSON contexts and utilities.
- **Xpandables.Generators** is an analyzer package. The libraries that need generated code in the consumer's project
  depend on it without making it private, so a consumer gets the generation by installing the library alone.
  Xpandables.AsyncPaged uses it only to generate its own paged LINQ operators, so it references it privately.
- The table lists the Xpandables dependencies; the Microsoft.Extensions, ASP.NET Core and EF Core references are left
  out.
- **Xpandables.EntityFramework** and **Xpandables.AspNetCore.Mvc** are the two packages that do not claim Native AOT
  compatibility: EF Core compiles queries at run time, and ASP.NET Core MVC is not supported with Native AOT.

---

## Design Principles

### 1. Explicit Over Implicit

**Why:** A failure should be visible where it is created.

```csharp
// A failure is built explicitly, with its status code and errors
Result<Product> failure = Result
	.Failure<Product>(HttpStatusCode.BadRequest)
	.WithError("name", "Name is required");

// An exception becomes a result through a named conversion
Result fromException = exception.ToResult();
```

The only implicit conversion into a result is from a value: `Result<Product> ok = product;` is
`Result.Success(product)`, and a `null` value is `Result.NotFound<TValue>()` (404).

**Benefits:**
- Code intent is visible at call site
- Compiler catches more errors
- AOT tooling can see dependencies
- Easier to debug and maintain

### 2. Type Safety First

**Why:** Type errors should be caught at compile-time, not runtime.

```csharp
// ✅ Safe: the value is returned only when it is a Product
if (result.TryGetValue(out Product? product))
{
	// product is a Product
}

// ❌ Unsafe: runtime type check needed
object? obj = result.GetObjectValue();
var cast = obj as Product;
```

### 3. Allocation Efficiency

**Why:** Every allocation adds GC pressure and latency.

```csharp
// No heap allocation when the unit of work is created synchronously
ValueTask<IDataUnitOfWork> CreateAsync(CancellationToken cancellationToken = default);
```

### 4. Fail Fast, Clear Blame

**Why:** Errors should be detected immediately with clear context.

```csharp
// Explicit error with full context; the exception keeps its stack trace
Result<Order> failure = Result
	.Failure<Order>(HttpStatusCode.BadRequest)
	.WithError("total", "The total must be positive")
	.WithException(ex);
```

### 5. Security by Default

**Why:** Security should require no special knowledge.

```csharp
// Every value in a DataQuery predicate becomes a parameter
DataQuery<Product, Product> query = DataQuery
	.For<Product>()
	.Where(p => p.Id == userId)   // WHERE [Id] = @p0
	.Build();

// Raw SQL takes its values as SqlParameter
IAsyncEnumerable<Product> products = repository.QueryRawAsync<Product>(
	"SELECT * FROM Products WHERE Id = @id",
	[new SqlParameter { Name = "id", Value = userId }]);
```

### 6. Generated, Not Discovered

**Why:** Reflection-based discovery breaks under trimming and Native AOT, and fails at run time rather than at build time.

Handlers, event consumers, services, validators, minimal endpoint routes, data records, value objects, compiled-query
argument types, REST requests and `Optional<T>` JSON converters are all handled by code that Xpandables.Generators
writes during the build. A shape the generated code cannot handle is a build diagnostic, not a run-time failure.

---

## Core Domains

### 1. Result Pattern (System.Results)

#### Purpose

Represent operation outcomes as values rather than exceptions, enabling railway-oriented programming.

#### Core Types

```csharp
// Non-generic: "Did operation succeed?"
public partial class Result : IEquatable<Result>
{
	public bool IsSuccess { get; }                         // from StatusCode
	public bool IsFailure { get; }
	public bool IsInformational { get; }

	public HttpStatusCode StatusCode { get; init; }         // HttpStatusCode.OK by default
	public string? Title { get; init; }
	public string? Detail { get; init; }
	public Uri? Location { get; init; }

	public ElementCollection Errors { get; init; }          // key → multi-values
	public ElementCollection Headers { get; init; }         // HTTP-style headers
	public ElementCollection Extensions { get; init; }      // custom metadata

	[JsonIgnore]
	public Exception? Exception { get; internal set; }      // preserves the stack trace

	public object? GetObjectValue();                        // the untyped value
	public bool TryGetValue<TValue>(out TValue? value);
}

// Generic: "Did operation succeed with value?"
public class Result<TValue> : Result, IEquatable<Result<TValue>>
{
	public new TValue Value { get; init; }
	public static implicit operator Result<TValue>(TValue? value); // a value: Result.Success(value); null: Result.NotFound<TValue>()
}
```

Results are created with the static factories (`Result.Success`, `Result.Failure`, `Result.NotFound`, …) and
completed with the `With*` extension methods, which mutate the instance and return it.

#### Key Algorithms

**1. TryGetValue Extraction**
```
Input: Result, requested type TReq
Process:
  Is a value set AND value is TReq?
  ├─ Yes: return (true, value)
  └─ No: return (false, default)
Output: (success: bool, value: TReq?)
```

Benefits: one type check, exception-free

**2. Merge with Strategy**
```
Input: Result A, Result B, MergeStrategy
Process:
  New result with the failure that wins (a failure over a non-failure, else the higher failure);
  Title/Detail come with the status kept (B's non-empty ones when both have the same status);
  Location and value are A's
  For each key of A's then B's errors, headers and extensions:
	Already present?
	├─ Concat: Combine values (default)
	├─ Replace: Use B's value
	├─ KeepExisting: Use A's value
	└─ Throw: Raise InvalidOperationException
  Exceptions of A and B are combined
Output: New Result; A and B are unchanged
```

Benefits: Flexible aggregation, predictable duplicate handling

**3. Equality Comparison**
```
Input: Result X, Result Y
Process:
  Compare:
	Same runtime type?         (a Result never equals a Result<TValue>)
	StatusCode == StatusCode?
	Title == Title?
	Detail == Detail?
	Location == Location?
	Errors == Errors?          (same entries, any order)
	Headers == Headers?
	Extensions == Extensions?
	Value == Value?            (Result<TValue>: typed, a value never set is the default one)
Output: bool
```

The exception is not compared. Benefits: content-based equality, no reference-based quirks.

#### ElementCollection Design

**Why not use Dictionary<string, List<string>>?**

Because we need:
- ✅ Multi-value semantics (one key → `StringValues`)
- ✅ Merge behavior (adding an existing key merges its values)
- ✅ Case-insensitive keys (HTTP header names are case-insensitive)
- ✅ Insertion order
- ✅ AOT serialization (source-generated JSON contexts)
- ✅ Content-based equality (for Result equality)
- ✅ Thread safety (results are shared across threads)

**Trade-offs:**
- ✅ Thread-safe: `ElementCollection` locks internally and enumerates an immutable snapshot
- ✅ Snapshot cached until the next write, so repeated reads do not copy the entries
- ❌ Mutable: its hash code changes with its keys, so it is not a dictionary key or set element
- ✅ JSON-serializable without special handling

---

### 2. REST Response Handling (System.Rests)

#### Purpose

Wrap HTTP responses with type safety and Result integration.

#### Core Types

```csharp
public abstract class Response : Disposable
{
	public required Version Version { get; init; }
	public string? ReasonPhrase { get; init; }
	public virtual bool IsGeneric { get; }
}

public sealed class RestResponse : Response
{
	public required Result Result { get; init; }
	public RestResponse<TResult> ToRestResponse<TResult>();
}

public sealed class RestResponse<TValue> : Response
{
	public required Result<TValue> Result { get; init; }
	public RestResponse ToRestResponse();
}

// Extension for a checked conversion
public static RestResponse<TResult> ToRestResponseValidated<TResult>(
	this RestResponse response,
	bool throwOnMismatch = true)
```

A response owns what it was built from: the result value and, for a streamed response, the `HttpResponseMessage` and
its timeout source. A conversion (`ToRestResponse`, `ToRestResponseValidated` or the implicit operators between
`RestResponse` and `RestResponse<TValue>`) moves that ownership to the converted response, except a result value that
is not of the target type: that value stays with the original, which disposes it when disposed. Dispose the converted
response, and the original too when its value was not carried over.

#### Conversion Algorithm

```
Input: RestResponse, requested type T, throwOnMismatch flag
Process:
  Value set AND not a T AND throwOnMismatch?
  └─ Yes: Throw InvalidOperationException with type details
  Otherwise:
	  Create RestResponse<T> with the same status, metadata and headers;
	  its value is the response's value when it is a T, otherwise default(T)
Output: RestResponse<T> (owns the original's HTTP resources, and its value when that value is a T)
```

**Why an extension method?**

- ✅ Non-intrusive (doesn't modify RestResponse)
- ✅ Explicit at call site
- ✅ Trimming-friendly (explicit dependency)

---

### 3. ADO.NET Data Access (System.Data)

#### Purpose

Provide provider-agnostic SQL generation, connection management, and repository patterns.

#### Architecture Layers

```
┌─────────────────────────────────────┐
│  Application Code                   │
│  (Services, Handlers, Endpoints)    │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  Repository Layer                   │
│  (IDataRepository<TData>)           │
│  - Query, Insert, Update, Delete    │
│  - Raw SQL with SqlParameter        │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  Unit of Work Layer                 │
│  (IDataUnitOfWork)                  │
│  - Transaction management           │
│  - Repository factory               │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  SQL Builder Layer                  │
│  (IDataSqlBuilder)                  │
│  - Dialect-specific SQL generation  │
│  - Parameterization                 │
│  - Pagination, identity handling    │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  Connection Management              │
│  (IDataConnectionScope)             │
│  - One connection per scope         │
│  - Transactions and savepoints      │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  Database                           │
│  (SQL Server, PostgreSQL, MySQL,    │
│   Oracle, SQLite)                   │
└─────────────────────────────────────┘
```

#### Generated Metadata

Xpandables.Data reflects over no user type. Xpandables.Generators — a dependency of the package, so it runs in every
consumer build — turns each `[DataRecord]` type into a `DataRecordMetadata<T>`:

```
[DataRecord] class Order ──build──▶ OrderDataRecordMetadata : DataRecordMetadata<Order>
                                     (table, columns, keys, constructors, Read, GetValue, SetValue, IncrementVersion)
                                                   │ [ModuleInitializer]
                                                   ▼
                                              DataRecords  ◀── DataSqlBuilder     (tables, columns, values)
                                                           ◀── DataSqlMapper      (rows → records, per-reader DataRecordPlan)
                                                           ◀── DataRepository     (update/delete by key, generated columns read back)

[DataValue] struct OrderId ──build──▶ DataValues.Register<OrderId, Guid>(unwrap, wrap)   [ModuleInitializer]
                                              DataValues   ◀── DataScalarConverter (primitive → value object)
                                                           ◀── SqlParameterBinder  (value object → primitive)
                                                           ◀── DataSqlBuilder      (o.Id.Value, argument slots)
```

A data value is stored as its primitive: the record's metadata carries the primitive as the column's `ClrType` and the
value object as `ValueType`, and the generated reader wraps what it reads.

Projections to other types (anonymous types, DTOs) are compiled from the selector alone and cached by the selector's
shape; the compiled-query overloads and the repository registrations are generated too. The library therefore behaves
the same whether or not the application is trimmed or published with Native AOT.

#### SQL Builder Strategy

**One translator, one definition per dialect.** `DataSqlBuilder` holds every translation rule — expression visiting,
column bindings, null semantics, constant folding, set membership, statement shapes. A `SqlDialectDefinition` holds what
a database spells differently: data (parameter prefix, limits, boolean literals, `TOP` or `LIMIT`) and a few hooks
(quoting, paging, inserts and updates that return generated columns, concatenation, `LIKE`, trimming, date parts, bitwise operators, set membership).

```
DataQuery ──▶ DataSqlBuilder ──writes──▶ SqlWriter (one buffer per statement) ──▶ SqlQueryResult
                   │                          ▲
                   │ hooks with SqlFragments  │ writes
                   ▼                          │
            SqlDialectDefinition ─────────────┘
            (SqlServer, PostgreSql, MySql, Oracle, Sqlite, or a user's subclass)
```

- `DataSqlBuilder` has no virtual member: a custom dialect cannot change the rules, only how its database writes them.
  The named builders (`MsDataSqlBuilder`, …) are `DataSqlBuilder`s over the built-in definitions.
- A hook receives its operands as `SqlFragment`s. The first `writer.Write(fragment)` translates the operand in place; a
  later one copies the text already written, so a hook can repeat an operand (NULL-safe comparisons, `COALESCE(x, '')`)
  without translating it twice or declaring its parameters twice.
- Every statement is written from start to end into one `SqlWriter`: no translated piece is copied into the one
  enclosing it, and text folded away (with its parameters) is discarded once. The column list of a `SELECT` is written,
  cut and rewritten once, so building a statement still costs time linear in its size. Parameters are named as their
  placeholders are written.
- `DataQueryBuilder<TData>` is immutable; its predicate calls are merged when the query is built.

**Example: paging**

```csharp
// SQL Server - OFFSET/FETCH
// SELECT ... OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY

// PostgreSQL, MySQL, SQLite - LIMIT/OFFSET
// SELECT ... LIMIT 5 OFFSET 10
```

#### Parameterization Strategy

**All dynamic values are parameterized:**

```csharp
// Input
DataQuery<Order, Order> query = DataQuery.For<Order>()
	.Where(o => o.Status == "Active" && o.Total > 100m)
	.Build();

// Output SQL (SQL Server)
// SELECT ... FROM [Order] WHERE [Status] = @p0 AND [Total] > @p1
// with @p0 = "Active", @p1 = 100m
```

Table and column names come from the generated record metadata (`[Table]`, `[Column]`, else the type and property
names) and are quoted by the dialect; they never come from a value. Every `DataQueryBuilder<TData>` method returns a new
builder: a call whose result is dropped changes nothing and is reported as error `XDQ004`.

**Column names cannot be parameterized in raw SQL:**

```csharp
// Safe: column names from a known set
var allowedColumns = new[] { "Id", "Name", "Status" };
if (!allowedColumns.Contains(columnName))
	throw new ArgumentException($"Invalid column: {columnName}");

var sql = $"SELECT [{columnName}] FROM Orders";

// Unsafe: column name from user input
// var sql = $"SELECT [{userInputColumnName}] FROM Orders";
```

**See:** [SECURITY.md](./SECURITY.md) for comprehensive guide

#### ValueTask Factory Design

**Why `ValueTask<IDataUnitOfWork>`?**

```csharp
// When the unit of work is created synchronously:
// no heap allocation, IsCompletedSuccessfully = true
await using IDataUnitOfWork unitOfWork = await factory.CreateAsync(cancellationToken);
```

A `Task` would allocate on every call even when the result is available at once; `ValueTask` allocates only when the
creation actually completes asynchronously.

---

## Performance Considerations

### Allocation Budget

| Operation | Allocations |
|-----------|-------------|
| `IDataUnitOfWorkFactory.CreateAsync` | No task allocation on the synchronous path |
| `Result.Success(value)` | 1 Result and its 3 empty `ElementCollection`s (a value type is boxed once) |
| `Result.Merge(other)` | 1 new Result and its collections |
| `TryGetValue<T>` | 0 |
| `ElementCollection` enumeration | Snapshot cached until the next write |

### String Allocation

**Minimize string allocations in Result:**

```csharp
// ❌ Allocates a new string each time
result.WithTitle($"Error for user {userId}");

// ✅ Use constant strings when possible
result.WithTitle("Error");

// ✅ Keep variable data in errors or extensions
result.WithExtension("userId", userId.ToString(CultureInfo.InvariantCulture));
```

---

## Security Model

### SQL Injection Prevention

**Strategy: Parameterized Queries Only**

```csharp
// ✅ Safe: all dynamic values are parameters
await foreach (User user in repository.QueryRawAsync<User>(
	"SELECT * FROM Users WHERE Email = @email",
	[new SqlParameter { Name = "email", Value = userEmail }],
	cancellationToken))
{
	// ...
}

// ❌ Dangerous: string interpolation
var sql = $"SELECT * FROM Users WHERE Email = '{userEmail}'";
// If userEmail = "' OR '1'='1'", query becomes:
// SELECT * FROM Users WHERE Email = '' OR '1'='1'
```

### Key Security Checkpoints

1. **Input Validation**
   ```csharp
   ArgumentNullException.ThrowIfNull(value);
   if (string.IsNullOrWhiteSpace(value))
	   throw new ArgumentException(...);
   ```

2. **Type Checking**
   ```csharp
   if (!allowedTypes.Contains(type))
	   throw new InvalidOperationException(...);
   ```

3. **Parameter Binding**
   ```csharp
   var sql = "SELECT * FROM Orders WHERE Id = @id";
   parameters.Add(new SqlParameter { Name = "id", Value = orderId });
   ```

4. **Whitelist Validation**
   ```csharp
   var validColumns = new[] { "Id", "Name", "Email" };
   if (!validColumns.Contains(columnName))
	   throw new ArgumentException(...);
   ```

**See:** [SECURITY.md](./SECURITY.md) for comprehensive security guide

---

## Thread Safety & Concurrency

### ElementCollection (Thread-Safe)

`ElementCollection` is a `sealed class` that locks internally on every read and write and enumerates an
immutable snapshot, so concurrent mutations from multiple threads are safe:

```csharp
// ✅ Safe: concurrent mutations
Task.Run(() => result.Errors.Add("key1", "value"));
Task.Run(() => result.Errors.Add("key2", "value"));
```

### Unit of Work Transaction Safety

Inside a DI scope, the unit of work and every repository share one `IDataConnectionScope`: one connection, one
transaction. A connection runs one command at a time, so the queries of one scope must not run concurrently.

```csharp
await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

// Multiple repositories share the same transaction
await unitOfWork.GetRepository<Order>().InsertAsync(order, cancellationToken);
await unitOfWork.GetRepository<OrderItem>().InsertAsync(items, cancellationToken);

await transaction.CommitAsync(cancellationToken);  // All-or-nothing
```

Disposing a transaction that was not committed rolls it back, so `await using` is the whole error path. A transaction
begun while another is active is a participant of it: its commit does nothing, and its rollback (or its disposal without
a commit) marks the outer transaction rollback-only, whose commit then rolls back and throws `InvalidOperationException`.

---

## AOT & Trimming

### Why AOT Matters

Native AOT compilation improves:
- **Startup time**: No JIT compilation
- **Memory**: No runtime compilation overhead
- **Distribution**: Single executable file

### How the Libraries Support AOT

**1. Source-Generated JSON**
```csharp
// The library's contexts cover ElementCollection, ElementEntry and Optional<T>; a Result is not serialized
var json = JsonSerializer.Serialize(headers, ElementCollectionContext.Default.ElementCollection);
```

**2. Result<T> on a minimal API endpoint**
```csharp
// The Request Delegate Generator asks for the metadata of each declared return type when it builds the endpoint
// (the result filter writes the value or the problem details, never the result)
[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(Result<Order>))]
internal sealed partial class AppJsonContext : JsonSerializerContext;
```

**3. Generated registrations**
```csharp
builder.Services.AddXServicesGenerated(builder.Configuration);   // IAddService implementations
builder.Services.AddXMyAppCacheTypes();                          // [CacheType] / [EventName] map (each project its own)
builder.Services.AddXMyAppHandlers();                            // handlers, behaviors, marker built-ins
```

**4. No reflection fallback**

No public member of the AOT-compatible packages carries `RequiresUnreferencedCode` or `RequiresDynamicCode`, and none
switches to reflection when generated code is missing: a missing registration is a build diagnostic. The
[AotProbe](./AotProbe/README.md) applications publish with Native AOT and fail CI on any trim, AOT or generator warning.

---

## Related Documentation

| Document | Purpose |
|----------|---------|
| [SECURITY.md](./SECURITY.md) | SQL injection prevention and security practices |
| [RESULT_PATTERN.md](./RESULT_PATTERN.md) | Complete Result API documentation |
| [CHANGELOG.md](./CHANGELOG.md) | What each package provides |
| [System.Net README](./System.Net/README.md) | Result pattern overview and examples |
| [System.Data README](./System.Data/README.md) | Data access layer overview |
| [System.Generators README](./System.Generators/README.md) | The generators and their diagnostics |

---

## Glossary

| Term | Definition |
|------|-----------|
| **AOT** | Ahead-Of-Time compilation (native code at build-time) |
| **ElementCollection** | Thread-safe, case-insensitive key-value collection with multi-value support |
| **MergeStrategy** | Enum controlling duplicate key handling in Result.Merge |
| **RestResponse** | HTTP response wrapper with Result integration |
| **SqlDialectDefinition** | What a database spells differently, used by the one SQL translator |
| **TryGetValue** | Safe value extraction with type checking |
| **Unit of Work** | Pattern grouping related repository operations with transaction scope |
| **ValueTask** | Allocation-efficient async value type |

---

## Contact & Support

For questions about architecture or design decisions:

1. **Issues**: Check existing GitHub issues for discussions
2. **Documentation**: See the package READMEs and the related .md files in the root directory
3. **Security**: Report privately (see [SECURITY.md](./SECURITY.md))
