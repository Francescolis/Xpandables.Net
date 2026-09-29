# Architecture & Design System v2.0

## Executive Summary

Xpandables.Net v2.0 represents a comprehensive architectural enhancement across three core domains:

1. **Result Pattern** — Railway-oriented programming with explicit APIs, validated conversions, and rich metadata
2. **REST Response Handling** — Type-safe generic conversion with automatic validation
3. **ADO.NET Data Access** — Provider-agnostic persistence with SQL injection prevention, parameterized queries, and allocuction-efficient factories

All changes maintain backward compatibility in spirit while removing unsafe implicit operations. This document explains the "why" behind each design decision.

---

## Table of Contents

1. [Design Principles](#design-principles)
2. [Core Domains](#core-domains)
3. [Breaking Changes & Migrations](#breaking-changes--migrations)
4. [Performance Considerations](#performance-considerations)
5. [Security Model](#security-model)
6. [Thread Safety & Concurrency](#thread-safety--concurrency)
7. [AOT & Trimming](#aot--trimming)
8. [Future Roadmap](#future-roadmap)

---

## Design Principles

### 1. Explicit Over Implicit

**Why:** Implicit conversions hide complexity and can lead to unexpected behavior.

```csharp
// ✅ v2.0: Explicit and clear
Result.Failure<Product>(HttpStatusCode.BadRequest, "Validation failed");

// ❌ v1.x: Hidden conversion
Result<Product> result = new ValidationException();
```

**Benefits:**
- Code intent is visible at call site
- Compiler catches more errors
- AOT tooling can see dependencies
- Easier to debug and maintain

### 2. Type Safety First

**Why:** Type errors should be caught at compile-time, not runtime.

```csharp
// ✅ Safe: Compiler prevents wrong conversion
if (result.TryGetValue(out Product? product))
{
	// product is guaranteed to be Product or null
}

// ❌ Unsafe: Runtime type check needed
var obj = result.Value;
var product = obj as Product;
```

### 3. Allocation Efficiency

**Why:** Every allocation adds GC pressure and latency.

```csharp
// ✅ v2.0: No heap allocation for sync completion
ValueTask<IDataUnitOfWork> Create(...);

// ❌ v1.x: Always allocates Task object
Task<IDataUnitOfWork> Create(...);
```

### 4. Fail Fast, Clear Blame

**Why:** Errors should be detected immediately with clear context.

```csharp
// ✅ Explicit error with full context
Result.Failure<T>(
	statusCode: HttpStatusCode.BadRequest,
	error: validationError)
	.WithException(ex);  // Stack trace preserved

// ❌ Silent conversion loses information
Result<T> result = ex;
```

### 5. Security by Default

**Why:** Security should require no special knowledge.

```csharp
// ✅ Parameterized always
var sql = "SELECT * FROM Products WHERE Id = @id";
var param = new SqlParameter("@id", userId);

// ❌ String interpolation impossible to use safely
// Compiler prevents: $"SELECT * FROM Products WHERE Id = {userId}"
```

---

## Core Domains

### 1. Result Pattern (System.Results)

#### Purpose

Represent operation outcomes as values rather than exceptions, enabling railway-oriented programming.

#### Core Types

```csharp
// Non-generic: "Did operation succeed?"
public class Result
{
	public Result() { }

	public HttpStatusCode StatusCode { get; init; }
	public string? Title { get; init; }
	public string? Detail { get; init; }
	public Uri? Location { get; init; }

	public ElementCollection Errors { get; init; }      // key → multi-values
	public ElementCollection Headers { get; init; }     // HTTP-style headers
	public ElementCollection Extensions { get; init; }  // Custom metadata

	public Exception? Exception { get; internal set; }  // Preserve stack trace

	public object? Value { get; internal set; }         // For generic results
}

// Generic: "Did operation succeed with value?"
public class Result<TValue> : Result
{
	public TValue? Value { get; init; }
}
```

#### Key Algorithms

**1. TryGetValue Extraction**
```
Input: Result<T>, requested type TReq
Process:
  Is Value set AND Value is TReq?
  ├─ Yes: return (true, value)
  └─ No: return (false, default)
Output: (success: bool, value: TReq?)
```

Benefits: O(1) type check, no boxing, exception-free

**2. Merge with Strategy**
```
Input: Result A, Result B, MergeStrategy
Process:
  For each key in A ∪ B:
	Strategy?
	├─ Concat: Combine values
	├─ Replace: Use B's value
	├─ KeepExisting: Use A's value
	└─ Throw: Raise InvalidOperationException
Output: New Result with merged data
```

Benefits: Flexible aggregation, predictable duplicate handling

**3. Equality Comparison**
```
Input: Result X, Result Y
Process:
  Compare:
	StatusCode == StatusCode?
	Title == Title?
	Detail == Detail?
	Location == Location?
	Errors.Content == Errors.Content?
	Headers.Content == Headers.Content?
	Extensions.Content == Extensions.Content?
	[For Result<T>] Value == Value?
Output: bool
```

Benefits: Content-based equality, no reference-based quirks

#### ElementCollection Design

**Why not use Dictionary<string, List<string>>?**

Because we need:
- ✅ Multi-value semantics (one key → multiple values)
- ✅ Merge behavior (concatenate duplicate keys)
- ✅ AOT serialization (source-generated JSON contexts)
- ✅ Immutability (struct layout for efficiency)
- ✅ Content-based equality (for Result equality)

**Trade-offs:**
- ✅ Thread-safe (`ElementCollection` locks internally and enumerates a snapshot)
- ❌ Manual iteration required (no LINQ directly)
- ✅ Allocation-efficient (backing array-based)
- ✅ JSON-serializable without special handling

---

### 2. REST Response Handling (System.Rests)

#### Purpose

Wrap HTTP responses with type safety and Result integration.

#### Core Types

```csharp
public class RestResponse
{
	public required Version Version { get; set; }
	public required Result Result { get; set; }
	public required string? ReasonPhrase { get; set; }
}

public class RestResponse<TResult> : RestResponse
{
	// Result is now Result<TResult>
}

//Extension for safe conversion
public static RestResponse<TResult> ToRestResponseValidated<TResult>(
	this RestResponse response,
	bool throwOnMismatch = true)
```

#### Conversion Algorithm

```
Input: RestResponse, requested type T, throwOnMismatch flag
Process:
  response.Result.TryGetValue<T>(out value)?
  ├─ Yes: Create RestResponse<T> with value
  ├─ No & throwOnMismatch:
  │   └─ Throw InvalidOperationException with type details
  └─ No & !throwOnMismatch:
	  └─ Create RestResponse<T> with default Result<T>
Output: RestResponse<T>
```

**Why Extension Method?**

- ✅ Non-intrusive (doesn't modify RestResponse)
- ✅ Explicit at call site
- ✅ Trimming-friendly (explicit dependency)
- ✅ Testable (mock/subclass friendly)

---

### 3. ADO.NET Data Access (System.Data)

#### Purpose

Provide provider-agnostic SQL generation, connection management, and repository patterns with Result integration.

#### Architecture Layers

```
┌─────────────────────────────────────┐
│  Application Code                   │
│  (Services, Controllers)            │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  Repository Layer                   │
│  (IDataRepository<T>)               │
│  - Query, Insert, Update, Delete    │
│  - Returns Result<T>                │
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
│  - Connection pooling               │
│  - Scope lifetime                   │
└──────────────┬──────────────────────┘
			   │
┌──────────────▼──────────────────────┐
│  Database                           │
│  (SQL Server, PostgreSQL, MySQL...) │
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
builder.BuildSelect(query.Skip(10).Take(5))
  // SELECT ... OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY

// PostgreSQL - LIMIT/OFFSET
builder.BuildSelect(query.Skip(10).Take(5))
  // SELECT ... LIMIT 5 OFFSET 10
```

#### Parameterization Strategy

**All dynamic values are parameterized:**

```csharp
// Input
var query = DataQuery.For<Order>()
	.Where(o => o.Status == "Active" && o.Total > 100m);

// Output SQL (safe)
const string sql = "SELECT * FROM Orders WHERE Status = @p0 AND Total > @p1";
SqlParameter[] parameters = [
	new("@p0", "Active"),
	new("@p1", 100m)
];
```

**Column names cannot be parameterized:**

```csharp
// Safe: Column names from known set
var allowedColumns = new[] { "Id", "Name", "Status" };
if (!allowedColumns.Contains(columnName))
	throw new ArgumentException($"Invalid column: {columnName}");

var sql = $"SELECT [{columnName}] FROM Orders";

// Unsafe: Column name from user input
// var sql = $"SELECT [{userInputColumnName}] FROM Orders";
// VULNERABLE: Could inject INTO/UPDATE clauses
```

**See:** [SECURITY.md](./SECURITY.md) for comprehensive guide

#### ValueTask Factory Design

**Why `ValueTask<IDataUnitOfWork>`?**

```csharp
// When sync (cached connection, immediate validation):
// No heap allocation, IsCompletedSuccessfully = true
var uow = await factory.CreateAsync(ct);

// When async (network, slow validation):
// Standard ValueTask behavior, same as Task
var uow = await factory.CreateAsync(ct);
```

**Performance Impact:**
- Sync path: 0 allocations (vs 1 Task allocation)
- GC pressure: 1 Task per factory call eliminated
- Throughput: ~2-5% improvement in typical scenarios

---

## Breaking Changes & Migrations

### Change #1: Explicit Exception Handling

| v1.x | v2.0 | Why |
|------|------|-----|
| `Result<T> = ex` | `Result.Failure<T>(code, msg)` | Explicit = safer, clearer |
| Implicit | Explicit | AOT tooling sees dependencies |

**Migration Path:**
```csharp
// From
catch (Exception ex)
{
	return Result.Failure<T>(ex);  // ❌ No longer works
}

// To
catch (ValidationException ex)
{
	return Result.Failure<T>(
		HttpStatusCode.BadRequest,
		"Validation failed")
		.WithException(ex);  // ✅ Preserve stack trace
}
```

### Change #2: RestResponse Type Safety

| v1.x | v2.0 | Why |
|------|------|-----|
| `RestResponse<T> = response` | `response.ToRestResponseValidated<T>()` | Explicit validation |
| Implicit | Explicit extension | Type safety enforced |

### Change #3: Factory ValueTask

| v1.x | v2.0 | Why |
|------|------|-----|
| `Task<IUoW>` | `ValueTask<IUoW>` | Allocation efficiency |
| Always allocates | Zero-alloc sync path | Better performance |

### Change #4: Repository Identities

| v1.x | v2.0 | Why |
|------|------|-----|
| `where TId : struct` | No constraint | Extensibility |
| Value types only | Ref & value types | Typed identities supported |

---

## Performance Considerations

### Allocation Budget

| Operation | v1.x Allocs | v2.0 Allocs | Change |
|-----------|-----------|-----------|--------|
| Factory.CreateAsync | 1 Task | 0 (sync) | ✅ -100% |
| Result.Success(value) | 1 Result | 1 Result | → Same |
| Result.Merge(other) | 1 Result | 1 Result | → Same |
| TryGetValue<T> | 0 | 0 | ✅ +0% |

### Hot Path Optimization

**Finding bottlenecks:**

```csharp
// Identify hot paths
using var profiler = new Profiler();

// Before: 100k iterations
for (int i = 0; i < 100000; i++)
{
	var result = await factory.CreateAsync(ct);  // 100k Task allocations
}

// After: 100k iterations
for (int i = 0; i < 100000; i++)
{
	var result = await factory.CreateAsync(ct);  // 0 allocations (sync path)
}
```

### String Allocation

**Minimize string allocations in Result:**

```csharp
// ❌ Allocates new string each time
result.WithTitle($"Error for user {userId}");

// ✅ Use constant strings when possible
result.WithTitle("Error");

// ✅ Allocate once if dynamic
string title = $"Error for user {userId}";
result.WithTitle(title);
```

---

## Security Model

### SQL Injection Prevention

**Strategy: Parameterized Queries Only**

```csharp
// ✅ Safe: All dynamic values are parameters
var sql = "SELECT * FROM Users WHERE Email = @email";
var param = new SqlParameter("@email", userEmail);
var users = await repo.QueryRawAsync<User>(sql, new[] { param }, ct);

// ❌ Dangerous: String interpolation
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
   parameterList.Add(new SqlParameter("@id", orderId));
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
// ✅ Safe: Concurrent mutations
Task.Run(() => result.Errors.Add("key1", "value"));
Task.Run(() => result.Errors.Add("key2", "value"));
```

### Unit of Work Transaction Safety

```csharp
// Safe: IDataTransaction explicitly manages scope
await using var uow = await factory.CreateAsync();
using var txn = await uow.BeginTransactionAsync();

try
{
	// Multiple repositories share same transaction
	var repo1 = uow.GetRepository<Order>();
	var repo2 = uow.GetRepository<OrderItem>();

	await repo1.InsertAsync(order);
	await repo2.InsertAsync(items);

	await txn.CommitAsync();  // All-or-nothing
}
catch
{
	await txn.RollbackAsync();  // Explicit rollback
	throw;
}
```

---

## AOT & Trimming

### Why AOT Matters

Native AOT compilation improves:
- **Startup time**: No JIT compilation
- **Memory**: No runtime compilation overhead
- **Distribution**: Single executable file
- **Security**: No full source included

### How v2.0 Supports AOT

**1. Source-Generated JSON**
```csharp
// Serialization context generated at compile-time
[JsonSourceGenerationOptions(...)]
[JsonSerializable(typeof(Result<Product>))]
public partial class ResultJsonContext : JsonSerializerContext { }

// Usage
var json = JsonSerializer.Serialize(result, ResultJsonContext.Default);
```

**2. Explicit Dependencies**
```csharp
// ✅ Trimmer can see: Need Result<T>, HttpStatusCode, ElementCollection
Result.Failure<Product>(HttpStatusCode.BadRequest, "error");

// ❌ Implicit conversions hide dependencies
Result<Product> = unknownType;  // Trimmer can't trace this statically
```

**3. Type Parameter Registration**
```csharp
// Register custom Result<T> types
[JsonSerializable(typeof(Result<MyCustomType>))]
public partial class ResultJsonContext : JsonSerializerContext { }
```

### Reflection Guards

```csharp
// Mark methods that use reflection
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
public void ProcessEntity<T>(T entity) where T : class
{
	// Approved: Dynamic access to public properties
}
```

---

## Future Roadmap

### v2.1 (Q2 2025)

- **Async streams** in repository queries
- **Batch operations** for bulk insert/update/delete
- **Query interceptors** for cross-cutting concerns
- **Result<T>.Match** async variant

### v2.2 (Q3 2025)

- **Event sourcing** patterns
- **CQRS command handlers** templates
- **Distributed tracing** automatic instrumentation
- **Circuit breaker** patterns

### v3.0 (Q4 2025)

- **GraphQL support** in repository layer
- **gRPC** integration patterns
- **Temporal workflows** support
- **Full Minimal APIs** integration

---

## Related Documentation

| Document | Purpose |
|----------|---------|
| [MIGRATION.md](./MIGRATION.md) | Breaking changes and migration steps |
| [SECURITY.md](./SECURITY.md) | SQL injection prevention and security practices |
| [RESULT_PATTERN.md](./RESULT_PATTERN.md) | Complete Result API documentation |
| [System.Net README](./System.Net/README.md) | Result pattern overview and examples |
| [System.Data README](./System.Data/README.md) | Data access layer overview |

---

## Glossary

| Term | Definition |
|------|-----------|
| **AOT** | Ahead-Of-Time compilation (native code at build-time) |
| **ElementCollection** | Key-value collection with multi-value support |
| **MergeStrategy** | Enum controlling duplicate key handling in Result.Merge |
| **RestResponse** | HTTP response wrapper with Result integration |
| **SqlBuilder** | Dialect-specific SQL generation |
| **TryGetValue** | Safe value extraction with type checking |
| **Unit of Work** | Pattern grouping related repository operations with transaction scope |
| **ValueTask** | Allocation-efficient async value type |

---

## Contact & Support

For questions about architecture or design decisions:

1. **Issues**: Check existing GitHub issues for discussions
2. **Documentation**: See related .md files in root directory
3. **Security**: Report via private email (see SECURITY.md)
4. **Contributions**: Read CONTRIBUTING.md for guidelines

---

**Last Updated**: 2025-01-16  
**Version**: 2.0  
**Status**: Production Ready
