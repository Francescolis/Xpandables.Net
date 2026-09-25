# Migrating to 10.1.0

10.1.0 is assembled lot by lot; this guide grows with each one. Each change is described, with its reason,
in [BREAKING-CHANGES.md](BREAKING-CHANGES.md#1010).

## Xpandables.Events

### 1. Upgrade the event tables

Run the create script of your dialect again. The PostgreSQL and SQL Server scripts upgrade 10.0 tables in
place, do nothing once they are up to date, and can run at every start:

```csharp
string script = EventTableScriptProviders.PostgreSql.GetCreateAllTablesScript(); // or .SqlServer
```

They change three tables: the inbox key becomes `(KeyId, Consumer)`, the outbox gains `OrderingKey`, the
snapshot table gains `StreamVersion`, each with its index.

**SQLite.** 10.0 could not store an event in SQLite (`Sequence` was never generated), so there is nothing
to keep. `CREATE TABLE IF NOT EXISTS` would keep the old tables: drop them first.

```csharp
await ExecuteAsync(EventTableScriptProviders.Sqlite.GetDropAllTablesScript());
await ExecuteAsync(EventTableScriptProviders.Sqlite.GetCreateAllTablesScript());
```

**SQL Server databases created with the 10.0 default names** (`DomainEvents`, `InboxEvents`,
`OutboxEvents`, `SnapshotEvents`): no store ever read those tables. Create the tables under the new
defaults; if your own code wrote rows into the old ones, rename them first (`EXEC sp_rename
'Event.DomainEvents', 'EventDomain'`, and so on) and then run the script.

#### If you manage the schema yourself

PostgreSQL (default schema and table names):

```sql
-- Inbox: one entry per (event, consumer). Find the current key with
-- SELECT conname FROM pg_constraint WHERE conrelid = '"Event"."EventInbox"'::regclass AND contype = 'p';
ALTER TABLE "Event"."EventInbox" DROP CONSTRAINT "<current primary key>";
ALTER TABLE "Event"."EventInbox" ADD CONSTRAINT "PK_EventInbox" PRIMARY KEY ("KeyId", "Consumer");
DROP INDEX IF EXISTS "Event"."IX_EventInbox_EventId_Consumer_Unique";

-- Outbox: strict ordering per key.
ALTER TABLE "Event"."EventOutbox" ADD COLUMN IF NOT EXISTS "OrderingKey" VARCHAR(256) NULL;
CREATE INDEX IF NOT EXISTS "IX_EventOutbox_OrderingKey_Sequence"
    ON "Event"."EventOutbox" ("OrderingKey", "Sequence") WHERE "OrderingKey" IS NOT NULL;

-- Snapshots: the stream version they were taken at.
ALTER TABLE "Event"."EventSnapshot" ADD COLUMN IF NOT EXISTS "StreamVersion" BIGINT NULL;
CREATE INDEX IF NOT EXISTS "IX_EventSnapshot_OwnerId_Sequence"
    ON "Event"."EventSnapshot" ("OwnerId", "Sequence" DESC);
```

SQL Server:

```sql
-- Inbox. Find the current key with
-- SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('[Event].[EventInbox]') AND type = 'PK';
ALTER TABLE [Event].[EventInbox] DROP CONSTRAINT [<current primary key>];
ALTER TABLE [Event].[EventInbox] ADD CONSTRAINT [PK_EventInbox] PRIMARY KEY ([KeyId], [Consumer]);
DROP INDEX IF EXISTS [IX_EventInbox_EventId_Consumer_Unique] ON [Event].[EventInbox];

ALTER TABLE [Event].[EventOutbox] ADD [OrderingKey] NVARCHAR(256) NULL;
GO
CREATE INDEX [IX_EventOutbox_OrderingKey_Sequence]
    ON [Event].[EventOutbox] ([OrderingKey], [Sequence]) WHERE [OrderingKey] IS NOT NULL;

ALTER TABLE [Event].[EventSnapshot] ADD [StreamVersion] BIGINT NULL;
CREATE INDEX [IX_EventSnapshot_OwnerId_Sequence] ON [Event].[EventSnapshot] ([OwnerId], [Sequence] DESC);
```

Existing rows need no conversion. Outbox events enqueued by 10.0 have no ordering key and are delivered
as before; 10.0 snapshots have no version and are ignored until the next snapshot replaces them.

### 2. Snapshots

An aggregate takes snapshots by implementing `IOriginator<TMemento>`; the untyped `IOriginator` alone
is no longer enough.

```csharp
[MementoName("Ordering.Order.v1")]            // optional: a stable name, the type name otherwise
public sealed record OrderMemento(decimal Total, int Lines) : IMemento;

public sealed class Order : Aggregate, IAggregateFactory<Order>, IOriginator<OrderMemento>
{
    public OrderMemento Save() => new(Total, Lines);

    // The store restores StreamId and StreamVersion: restore the domain state only.
    public void Restore(OrderMemento memento) => (Total, Lines) = (memento.Total, memento.Lines);
}
```

Register the memento types with the event types (`services.AddXEventTypes(assemblies)` registers both).
`SnapshotEvent` requires `StreamVersion` if you create snapshots yourself.

### 3. Outbox and scheduler

- Nothing to change for the built-in stores and scheduler. Review `SchedulerOptions.ClaimTimeoutMs`
  (5 minutes; must exceed `EventProcessingTimeout`) and `DeferredRetryDelayMs` (5 seconds).
- Events built from a domain event are delivered in order per aggregate. Override
  `IntegrationEvent.OrderingKey` to choose another key; return `null` to deliver an event without order.
  A key must fit in 256 characters.
- An event that exhausted its attempts stays failed for inspection and no longer holds its key back.
- A custom `IOutboxStore` keeps working; implement `ClaimAsync`, `ReleaseAsync` and the `ClaimId` fences
  to get their guarantees. A custom `IDataEventOutbox` adds `OrderingKey`.

### 4. Inbox

- Consumers implementing `IInboxConsumer` go through the inbox wherever `AddXEventConsumerInboxBehavior`
  is called in the registration.
- A delivery the inbox defers throws `EventDeferredException`: the scheduler delivers the event again. If
  you call the inbox or publish integration events yourself, treat it as "deliver again later".

### 5. Publishing

- Handlers of one event run one after another, and all of them run. Expect `AggregateException` when
  several fail; a single failure keeps its type.
- `PublishAsync(IEnumerable<IEvent>)` no longer wraps failures in `InvalidOperationException`.
- A consumer registered for an interface or a base event type (`IEventConsumer<IIntegrationEvent>`)
  now receives the derived events.
- `EventRegistryMode.Default` is the static registry. Consumer wrappers registered with a scoped lifetime
  (not the built-in registrations) need `EventRegistryMode.Dynamic` or a registration of their own.

### 6. Event store and subscriptions

- Resolve `IEventStore` from the container to subscribe (or pass an `IServiceScopeFactory` to the new
  constructor).
- Set `OnError` on long-lived subscriptions; without it a failure is rethrown when the subscription is
  disposed.
- `SubscribeToAllStreamsRequest.GapTimeout` (10 seconds) must exceed your longest transaction that appends
  events.
- Soft-deleted streams disappear from every read. Catch `StreamConcurrencyException` for append conflicts
  (it is an `InvalidOperationException`, so existing handlers keep working).

### 7. Type registry

- Give a stable name to persisted types with `[EventName]`, `[MementoName]` or `[RegisteredTypeName]`.
- A simple name shared by two types without a declared name is now ambiguous: resolving it throws and
  names both types.

## Xpandables.Data

1. **Connection strings.** A connection string read from configuration must name its provider:
   `Host=…;Database=…;Provider=Npgsql`. Without it, `DataConnectionFactoryProvider` throws instead of assuming
   SQL Server.
2. **Registrations.** Register one connection factory, or the one you want last: the last one now wins, as for
   the SQL builder. A repository whose connection scope and SQL builder disagree on the dialect throws when it
   is created — fix the registration it names.
3. **Batch inserts** may run several statements; outside a transaction they run in one the repository opens.
4. Nothing to change for identity inserts, null parameters, wrapped identifiers or PostgreSQL `DateTime`
   values: they now work as documented.
5. **Connections.** Scopes lease a connection per command. Code that relies on session state across commands
   (`SET` options, temporary tables) runs in a transaction or on a scope created with `pinConnection: true`.
   Inside a transaction, finish reading a query (complete or dispose the enumeration) before the next command,
   and do not run the transaction's commands with `Task.WhenAll`. With Npgsql, add `No Reset On Close=true` to
   the connection string: otherwise every command pays the pool's `DISCARD ALL` reset, which shows on a
   saturated pool (see the System.Data README).
6. **Unit of work.** Register it with `AddXDataUnitOfWork()`: it runs on the request's connection scope, shared
   with the injected repositories, so their writes join its transaction. Do not dispose that scope yourself.
7. **Repositories** are Scoped by default; replace a `ServiceLifetime.Singleton` registration by Scoped.
8. **Logs.** A successful command is logged at `Debug`; set
   `services.Configure<DataCommandInterceptorOptions>(o => o.ExecutedLogLevel = LogLevel.Information)` to keep
   the previous level.
9. **Joined predicates.** Under native AOT, write predicates over several joined entities as one lambda
   (`Where<A, B>((e, a, b) => ...)`) rather than `Where<A>(...)` then `Where<B>(...)`.
10. **Named databases.**Register the provider's data source under a key, then the database and its repositories:

   ```csharp
   services.AddNpgsqlDataSource(connectionString, serviceKey: "main");
   services.AddXDataSource("main", SqlDialect.PostgreSql);
   services.AddXDataRepository<Order>("main");
   // [FromKeyedServices("main")] IDataUnitOfWork, [FromKeyedServices("main")] IDataRepository<Order>
   ```

## Xpandables.Handlers

1. **Policies.** A request declaring `PolicyName` is refused until an `IPipelinePolicyEvaluator` is registered.
   In ASP.NET Core: `services.AddXAuthorizationPolicyEvaluator()` (policies from `AddAuthorization`), and
   `services.AddXHttpContextPrincipalAccessor()` for the current user.
2. **403.** A caller who is authenticated but not allowed gets `ForbiddenAccessException` (403). It derives from
   `UnauthorizedAccessException`, so existing `catch` blocks still see it.
3. **Cancellation.** An `IRequestHandlerException` no longer receives the caller's own cancellation; it
   propagates.
4. **Streams and paged requests.** Pre-behaviors now run for them, when the sequence (or its pagination) is
   first requested. Without an exception handler, a failure building the sequence surfaces at dispatch.
5. **Scanning.** `AddXRequestHandlers` registers every handler interface of a class; an open generic class
   that implements the interface over something other than its own type parameters is rejected.

## Xpandables.Rests

1. Catch `RestConfigurationException` where a misconfiguration used to come back as a `405`/`500` failure — or
   better, fix what it names (JSON metadata, `Location`, `BodyFormat`, path).
2. Catch `OperationCanceledException` where the caller cancels; check `Result.Exception` (an
   `HttpRequestException`) to tell a `502`/`503` raised by the client from one returned by the server.
3. Add a method to `RestRetryOptions.RetryableMethods` only for endpoints that are idempotent.
4. Call `services.AddXRestAcceptLanguage()` to keep sending `Accept-Language`.
5. After `ToRestResponse…`, dispose the converted response.

## Xpandables.AsyncPaged

Nothing to change. Views returned by `WithStrategy` share their source and lifetime with the instance they
come from.

## Xpandables.AspNetCore.Net

1. Replace manual behavior registrations with `AddXValidationBehavior()` and `AddXDataUnitOfWorkBehavior()`.
2. A handler returning a failed `Result` now has its transaction rolled back.
3. Routes' `AddServices` and `UseServices` are now called: remove any manual call you made to work around it,
   and pass `builder.Configuration` to `AddXMinimalEndpointRoutes` if a route reads configuration.
4. Set `MvcOptions.EnableEndpointRouting = false` yourself if the application relies on `UseMvc`.

## Xpandables.Validations

1. Every `IRequiresValidation` type needs a validator — `AddXValidators(assemblies)`, or explicit
   registrations under Native AOT. A type without one now fails instead of passing.
2. DataAnnotations and custom validators now all run on the endpoint path; errors that name no member are
   reported under the `$` key.

## Xpandables.Generators

1. Nothing to change in the assembly that runs the generator: `AddXHandlersGenerated()` and `AddMediator()`
   keep their names. Code that named the generated classes (`System.Handlers.Generated.
   ServiceCollectionGeneratedHandlerExtensions.AddXHandlersGenerated(services)`) calls the extension method
   instead.
2. A library that let applications call its generated `AddXHandlersGenerated()` exposes a public method of its
   own that calls it: the generated types are `internal`.
3. Call `AddMediator()` last among mediator registrations; it replaces the ones before it.
4. Register open generic behaviors yourself (`AddXRequestHandlers(assemblies)`, or one closed registration per
   request under native AOT): the generator registers closed types only.
5. Split a `[DataQueryArgs]` type with more than 64 public properties (XDQ004).

## Native AOT

1. `DataRepository`, `DataUnitOfWork` and the event stores still map rows reflectively and remain annotated
   `RequiresUnreferencedCode`; the SQL builders, connection scopes, leases and scalar mapping are free of
   annotations. `AddXDataSource` and `AddXDataRepository<TData>(name)` register them, and are annotated too.
   `OutboxStore` and its registrations no longer require dynamic code.
2. In ASP.NET Core, test for `HttpValidationProblemDetails` where code tested for `ValidationProblemDetails`.

---

# Migration Guide: Architectural Enhancements (v2.0)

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
