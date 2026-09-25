# Xpandables.Net 10.1.0 — design note and delivery plan

Status: **draft for review** · Branch: `feature/data-connection-lifetime` · Baseline: 10.0.15 (`a7029876`)

This note records what a line-by-line review of the eleven libraries found, the rules every change in
10.1.0 must follow, the source-generator family that removes reflection from the hot paths, and the
order in which the work ships. Nothing here is implemented yet. Each section marks what was
**verified** (read in code, reproduced by a probe program, or confirmed by a build) and what is
**inferred** and must be proven by a test before it is acted on.

---

## 1. Goals and constraints

The libraries are general-purpose and public. They are not shaped by any one consumer.

| Goal | What it means in practice |
|---|---|
| **Safe** | No shared mutable state reachable by two callers; no credential or header leaking between requests; no silent loss of events, validations or pipeline stages. |
| **Thread-safe** | Every type documents its intended sharing (static, singleton, scoped, per call, caller-owned) and is correct under it. Races found by review ship with a regression test built from the probe that proved them. |
| **Native AOT** | Zero trim/AOT warnings (`IL2xxx`, `IL3xxx`) for an application that uses the generated paths. Reflection that remains lives only in annotated fallbacks that the trimmer removes under `PublishAot`. |
| **Fast, low memory** | No reflection, no `GetType()`-keyed dictionary, no `MakeGenericType`, no per-row boxing on a hot path. Every performance change is measured before and after. |
| **Generated where possible** | Anything knowable at compile time — attributes, column maps, routes, handler graphs, validators, event names — is generated. |

**Versioning.** Stay aligned with .NET (`10.x`). Breaking changes are allowed in **10.1.0** and are all
listed in `BREAKING-CHANGES.md`, `MIGRATION.md` and `CHANGELOG.md`. No pre-release packages, ever.

---

## 2. Findings summary

### 2.1 Security and data corruption (fix first)

| # | Library | Defect | Evidence |
|---|---|---|---|
| S1 | Rests | `RestRequestDefinition.Build()` stores the resolved auth header, headers and path **on the definition**, which is normally a shared `static readonly`. Concurrent sends read each other's values: one user's bearer token goes out on another user's request (`RequestBuilders/RestRequestDefinitionTypes.cs:29-39`). | Verified in code; probe: 1 999 / 2 000 requests carried a foreign token. |
| S2 | Net | `ElementCollection.Empty` is one process-wide mutable instance; `Copy()` returns it when empty and `operator +` then adds to it (`ElementCollection.cs:44, 527-531, 645-650`). Same for `ConcurrentElementCollection.Empty`. Headers/errors leak into every later "empty" collection; concurrent adds corrupt the list. | Verified in code; probe: `Empty.Count == 1` after `new ElementCollection() + entry`. |
| S3 | Handlers | `PipelineOrdering.Sort` sorts in place the array returned by `GetServices`, which the DI container caches per scope (or per process for singletons). Concurrent first dispatches duplicate one behavior and drop another — possibly authorization or validation. | Verified in code; probe: 199 / 200 cold runs corrupted. |
| S4 | Data | `CompiledDataQuery.Plan` caches `SqlQueryResult?` (a nullable `readonly record struct` with two references) through `??=`. The write is not atomic; a concurrent cold read sees `HasValue` with a null `Sql` or `Parameters` → `NullReferenceException` or empty command text (`CompiledDataQuery.cs:179-187`). | Verified in code; probe of the pattern: 3.7 M torn reads in 20 s on x64. |
| S5 | Rests | `RestClient` copies `HttpClient.DefaultRequestHeaders` (including `Authorization`) into failure results, which `ResultHeaderWriter` can write to an HTTP response (`RestClient.cs:102, 208, 221`). | Verified in code. |
| S6 | Rests, Validations | Singletons resolve from the root provider: `RestAttributeProvider`, `ValidatorFactory`, Rest request/response factories capturing transient interceptors. Scoped services become process-wide; disposable validators leak in the root container. | Verified in code. |
| S7 | Events | Inbox primary key is `KeyId` alone in the three DDL scripts, so a second inbox consumer of the same event violates the key and never runs; the event is eventually stranded. | Verified in code. |
| S8 | Events | `InboxStore.ReceiveAsync` returns "processing" for an expired PROCESSING row and for an ONERROR row inside its back-off; the inbox decorator treats both as success and the outbox marks the event PROCESSED — lost event. Two redeliveries can both retry the same ONERROR row. | Verified in code. |
| S9 | Events | Outbox/inbox `Complete`/`Fail` are not fenced on `ClaimId`; claiming does not count an attempt (a poison message is reclaimed forever); `Fail` is a read-then-write increment. | Verified in code. |
| S10 | Events | `AggregateStore.AppendAsync` dequeues uncommitted events before the transaction: a failed append retried on the same instance reports success with nothing written. The two-argument overload drains pending integration events before domain handlers add theirs. | Verified in code. |

### 2.2 Correctness (wrong results, crashes, silent no-ops)

- **Rests** — client-side 405 when body metadata is missing (`RestStringComposer` catches `InvalidOperationException`, `DefaultJsonSerializerContext` throws `NotSupportedException`); binary responses returned with an already-disposed stream; cancellation reported as 504, network failure as 500; retries applied to POST/PUT; response conversions drop owned resources; `Accept-Language` forced from `CurrentCulture`; location flags silently ignored.
- **AsyncPaged** — the JSON pagination reader consumes the items when the body is a top-level array or has no `pagination` property; `Pagination?` cache read outside the gate (torn struct); `AsyncPagedEnumerable` lifecycle races (double enumeration of a single-shot source, semaphore disposed under waiters).
- **Handlers** — paged/stream exception behaviors drop the consumer's cancellation token, never dispose the source, and lose stack traces; pre-behaviors never run for stream/paged requests; assembly scan registers only one handler interface per class.
- **AspNetCore** — validation filter treats a failure without per-member errors as success; problem+json content type likely set on paged and bodiless success responses (to confirm with `curl -I`); `DataUnitOfWorkBehavior` collides with `AggregateStore` ("transaction already active") and commits failed `Result`s; `IMinimalEndpointRoute.AddServices/UseServices` never called; `ResultMiddleware` resolves its writer on the error path.
- **Events** — `DynamicInvoke` wraps `Apply` exceptions in `TargetInvocationException`; snapshots cannot round-trip `IMemento` yet are on by default; `[EventName]` makes an event unreadable (write name ≠ registered name); `ExpectedVersion == null` always collides; subscriptions poll the request's connection from a background task and skip rows committed out of order; raising scheduler concurrency at runtime throws; parallel batches break per-stream order.
- **Data** — mapper per-reader caches grow without bound (Npgsql reuses one reader object per physical connection); `NullabilityInfoContext` fails under trimming (inferred); keyed repository registration ignores its key; two repository overloads leak their scope; `BuildInsertBatch` has no parameter-limit chunking; PostgreSQL `DateTime` forced to `DbType.DateTime` (timestamptz); stale factory cached after a configuration reload; silent SQL Server default provider.
- **Validations** — `DefaultValidator<T>` closed by DI from an open generic: under AOT the trimmer may remove the validated properties and validation silently passes (inferred, strong); `IAuthorizedRequest.PolicyName` never checked.

### 2.3 Performance

- **Connections are held for the whole DI scope.** A connection opened by the first command is released only when the scope ends: across response streaming, external HTTP calls, and whole scheduler batches. Each owned-scope repository pins one pool slot.
- **The logging interceptor writes every SQL command at Information** with its text.
- **Row mapping** checks shape per row, boxes every value through `GetValue`, and uses delegates that run *interpreted* under Native AOT. Client-side selectors built per call are recompiled per call (203 µs / 100 rows vs 22 µs cached).
- **Events:** each append reads the whole stream to learn its version (no `LIMIT`); dequeue takes three round trips and no `SKIP LOCKED`; 6–8 record clones per event; `GetServices` of every consumer wrapper per publish.
- **HTTP pipeline:** endpoint filters constructed per request; expected 4xx travel as exceptions through ten middleware layers and are logged at Error.
- **Rests:** attribute reflection and composer selection per request; three copies of every JSON response body.

### 2.4 Native AOT

- The annotations are honest but the promise is nominal: `AotProbe` exercises none of the repository, mapper, builders, stores, `RestClient`, validators or ASP.NET paths.
- **Most `[RequiresDynamicCode]` in System.Data and System.Events are unnecessary** (verified by rebuilding without them): `Expression.Compile()` falls back to the interpreter under AOT. Only two genuine IL3050 sites exist — `DataQuery.BuildJoinedLambda` and `MakeGenericMethod` in `AddXEventConsumers`. The real AOT problem is **speed** (interpreted delegates per row), not crashes.
- The CI gate only matches five warning codes; `IL2070`, `IL2072`, `IL2091`, `IL2111` pass silently.
- The existing generators are not incremental; `HandlerSourceGenerator` is unused at runtime, emits public fixed-name types that collide across assemblies, and its generated mediator skips scope handling.

---

## 3. Cross-cutting rules for every change

### 3.1 Sharing and immutability

1. No `static` field holds a mutable object reachable by callers. `Empty`-style members return a new instance or a truly immutable one.
2. Caches publish **immutable** values: `FrozenDictionary`, `ImmutableArray<T>`, or a sealed class published once with `Volatile.Write` / `Interlocked.CompareExchange`. Never cache a nullable struct wider than a pointer behind `??=`.
3. Never mutate what the DI container returns (`GetServices` arrays, resolved singletons).
4. A singleton never resolves request-dependent services from the root provider. The caller's provider flows through the call, or the component is scoped.
5. Dispose is idempotent and atomic: `if (Interlocked.Exchange(ref _disposed, 1) != 0) return;`.
6. Options are snapshotted at construction (`FrozenDictionary`, readonly fields); nothing reads a mutable options object on a hot path.
7. `JsonSerializerOptions` supplied by the caller are never mutated.
8. Background work never captures a request scope; it creates its own.
9. Types that are single-owner by design (aggregates, builders) say so and drop the concurrency primitives that suggest otherwise.

### 3.2 Generated contracts

Two shapes, chosen by one question: **does an instance exist at the point of use?**

- **Instance contract** — for objects that exist (REST requests, mediator requests, validatable models, events being written, entities being inserted). A `partial` type gets an explicit interface member returning a `static readonly` singleton:

  ```csharp
  partial record GetOrder : IRestRequestContract
  {
      RestRequestContract IRestRequestContract.Contract => __XpContract.Instance;
  }
  ```

  One virtual call, no allocation, usable through any interface-typed path (interceptors, `object` arguments). Static abstract members cannot serve these paths: an interface with static abstract members cannot be a type argument (CS8920), which rules out DI and `IEnumerable<>`.

- **Static contract** — for objects that must be *created* (materialising a row, compiled-query argument placeholders, module service registration before the container exists):

  ```csharp
  partial record Product : IDataEntity<Product>          // static abstract, used only as a constraint
  {
      static DataEntityContract<Product> IDataEntity<Product>.EntityContract => __XpData.Instance;
      DataEntityContract IDataEntity.Contract => __XpData.Instance;  // instance bridge
  }
  ```

  Unconstrained generic code reads a **static generic cache**, `DataContracts<T>.Value`, filled by a `[ModuleInitializer]`. The hot path is a static field read, never a dictionary lookup.

- Generated helper types are `file`-scoped or nested `private`; the only public generated names are assembly-qualified entry points (`AddX<Assembly>Handlers()`), never fixed names that collide across assemblies.

### 3.3 Reflection fallback

Types that are not `partial` (third-party, legacy) keep working through the current reflection path, which moves behind a feature switch per library:

```csharp
[FeatureSwitchDefinition("Xpandables.Data.ReflectionFallback.IsSupported")]
[FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]
internal static bool IsSupported =>
    AppContext.TryGetSwitch("Xpandables.Data.ReflectionFallback.IsSupported", out bool on) ? on : true;
```

The package's `build/*.props` sets the switch to `false` when `PublishAot == true`. The trimmer then removes the fallback and its warnings; a miss throws `NotSupportedException` naming the type and the fix ("mark `Product` `partial` and `[DataEntity]`"). Nothing degrades silently.

### 3.4 Annotations and the AOT gate

- Remove `[RequiresDynamicCode]` wherever the only dynamic operation is `Expression.Compile()`. Keep `[RequiresUnreferencedCode]` exactly on the fallback members.
- No `UnconditionalSuppressMessage` with a `<Pending>` justification; every suppression states why it is safe.
- CI fails on any `IL[23]\d{3}` warning, and on any Warning-level Xpandables diagnostic, when publishing `AotProbe`.
- `AotProbe` gains one stage per library covering the real runtime path with the fallback switched **off** (§6.3).

### 3.5 Evidence required for every change

1. A test that fails before and passes after (a concurrency test built from the probe for every race).
2. A benchmark before/after for every performance claim (`*.Benchmarks`, BenchmarkDotNet; a typed fake reader so Npgsql-style boxing is measured).
3. An `AotProbe` stage for every AOT claim.
4. Documentation: XML docs, README of the library, `BREAKING-CHANGES.md` / `MIGRATION.md` when applicable.
5. Package validation against the baseline, with every accepted break listed in the suppression file and in `BREAKING-CHANGES.md`.

---

## 4. The generator family

### 4.1 Shared infrastructure (`System.Generators/Common/`)

- `EquatableArray<T>` and record-struct models holding only strings, numbers, booleans and enums — never `ISymbol`, `Compilation`, `SyntaxNode` or `Location`.
- `DiagnosticInfo` + `LocationInfo` (path, span, line span) reported from a separate `RegisterSourceOutput`, so diagnostics never break caching.
- `ForAttributeWithMetadataName` wherever an attribute drives generation; narrow syntax predicates otherwise; `CompilationProvider` only through `.Select` to a small equatable value.
- One diagnostic catalog (`DiagnosticDescriptors.cs`), `AnalyzerReleases.Shipped.md` / `Unshipped.md` kept current (XDQ001–003 move to *Shipped* under 10.0.15), RS2008 enforced.
- `SourceWriter` (indent-aware) and `NameHelpers` (`global::` qualification, hint names from metadata name + arity).
- Tests: compile against the **real** library references; snapshot output (Verify); diagnostics tests; a mandatory **caching test** (two runs with step tracking, every tracked step `Cached`/`Unchanged` after an unrelated edit); a runtime test that the generated contract equals the reflection fallback for the same type.

**Packaging.** The single `Xpandables.Generators` package stays. Each runtime package declares a dependency on it (same version) so the analyzer flows transitively — consumers cannot forget it, and there is exactly one copy (no duplicate generation). `build/*.props` sets `InterceptorsNamespaces` where needed and the feature switches under `PublishAot`.

### 4.2 Catalogue

| ID | Generator | Library | Trigger | Replaces | Diagnostics |
|---|---|---|---|---|---|
| G1 | **Data entity / result** | Data | `[DataEntity]`, `[DataResult]` on `partial` types | Mapper reflection and compiled setters, `NullabilityInfoContext`, per-call insert reflection, `op_Implicit` via `MethodInfo.Invoke` | XDE001–008 |
| G2 | **Query arguments v2** | Data | `[DataQueryArgs]` (existing) | Type-keyed slot registry; adds `static abstract` placeholder creation, 64-slot check at compile time | XDQ001–004 |
| G3 | **Client projection interceptor** | Data | `.Select(lambda)` call sites on `DataQueryBuilder<T>` | Runtime `Expression.Compile` of client selectors; plus a plain `SelectInMemory(Func<,>)` API | XDS001–002 |
| G4 | **Event contracts** | Events | `[EventName]` / `[assembly: EventRegistry(typeof(Ctx))]`; `IMemento` implementations | `GetCustomAttribute` per event, `AppDomain` scan, name/type mismatch, `JsonTypeInfo` lookup by runtime type; registers memento names (`[MementoName]`) for snapshots | XEV001–005 |
| G5 | **Event registrations** | Events | `IEventConsumer<T>`, `IEventConverter<,>` implementations | `MakeGenericMethod` registration; per-resolution `MakeGenericType` inbox decorator (emitted closed); converter scan; registration-order trap | XEC001–002 |
| G6 | **Aggregate dispatch** | Events | `partial` aggregates with `Apply(TEvent)` | `DynamicInvoke`, per-instance handler dictionaries; constant `StreamName` | XAG001–003 |
| G7 | **Handlers** (rewrite of `HandlerSourceGenerator`) | Handlers | request/handler/behavior types (classes and records) | `GetType()` dispatch dictionary (request contract), assembly scanning, runtime closing of open-generic behaviors (closed and constraint-filtered at compile time), runtime pipeline ordering | XHD001–005 (HNR001 retired) |
| G8 | **REST request contracts** | Rests | every `Rest*Attribute` on `partial` requests | `GetCustomAttribute` per request, composer scans, string path replacement, boxed JSON by runtime type, stream-deserializer scan | XRS001–008 (XRS001: body/result type absent from every `[JsonSerializable]` — the client-side 405 becomes a build warning) |
| G9 | **Validators** | Validations | `partial` types implementing `IRequiresValidation`; user `IValidator<T>` classes | `Validator.TryValidateObject` (reflection), validator scans, linear resolver lookups | XVL001–005 |
| G10 | **JSON aggregation** | Net / AspNetCore | `JsonSerializerContext` types; `[assembly: XJsonContext]` in references | Resolver chain assembled by hand (and appended after the reflection resolver); `Optional<T>` converters built with `MakeGenericType` | XJS001–002 |
| G11 | **Modules and endpoints** | Net / AspNetCore | `IAddService`/`IUseService` exports, `IMinimalEndpointRoute` types; host reads `[assembly: XModule]` | MEF `DirectoryCatalog`, `AddXServices`/`AddXMinimalEndpointRoutes` scans, repository/validator/handler scans; calls the ignored `AddServices`/`UseServices` hooks | XMD001–005 |
| G12 | **Type registry** | Net | `[assembly: XTypeRegistry(typeof(TBase))]` | `CacheTypeResolver` `AppDomain` scan (generalises G4 for non-event types) | XTR001 |
| G13 | **Decorators** (optional) | Net | `[Decorates(typeof(IFoo))]` | `MakeGenericType` + `ActivatorUtilities` per resolution | XDC001 |

Decisions taken during review:

- **No call-site interceptors for the mediator.** The request contract already removes the dictionary and reflection; interceptors would save one type test, require consumer opt-in and duplicate scope logic.
- **Validators: our own generator,** not `Microsoft.Extensions.Validation`. That generator discovers types only in the assembly that calls `AddValidation()`, marks `[ValidatableType]` experimental in .NET 10, and targets Minimal APIs/Blazor; `System.Validations` is transport-agnostic. Endpoints using `WithXValidationSupport()` document `DisableValidation()` to avoid double validation.
- **Modules never emit `Map*` calls.** Route delegates stay in user code so Microsoft's Request Delegate Generator can intercept them; G11 only replaces discovery.
- **Generators never read another generator's output.** They may *reference* generated members by name (`MyContext.Default`) but cannot inspect them. JSON metadata can therefore be diagnosed (XRS001, XEV003, XJS) but never added.

### 4.3 Representative output (G1)

```csharp
[DataEntity, Table("Products", Schema = "dbo")]
public sealed partial record Product(int Id)
{
    [Column("ProductName")] public string? Name { get; init; }
}

// generated
partial record Product : global::System.Data.IDataEntity<Product>
{
    static global::System.Data.DataEntityContract<Product>
        global::System.Data.IDataEntity<Product>.EntityContract => __XpData.Instance;
    global::System.Data.DataEntityContract global::System.Data.IDataEntity.Contract => __XpData.Instance;

    private sealed class __XpData : global::System.Data.DataEntityContract<Product>
    {
        internal static readonly __XpData Instance = new();
        public override string Table => "Products";
        public override string? Schema => "dbo";
        // columns: property, column, CLR type, nullability (compile time), key, identity
        public override Product Materialize(global::System.Data.Common.DbDataReader r,
                                            global::System.ReadOnlySpan<int> o)
            => new(global::System.Data.DataRead.Get<int>(r, o[0]))
               { Name = global::System.Data.DataRead.GetNullable<string>(r, o[1]) };
        public override void BindInsert(Product e, ref global::System.Data.DataParameterWriter w)
            => w.Add(1, e.Name);
    }
}
```

`DataRead.Get<T>` keeps provider widening (`long` → `int`, text `Guid`); `[DataEntity(ExactTypes = true)]`
switches to `GetFieldValue<T>` with no boxing. Ordinals are resolved once per reader shape; each row
costs one virtual call.

---

## 5. Library-by-library runtime changes (non-generator)

### 5.1 System.Data

- **Connection per command.** The scope stops holding a connection. Each command takes a lease from the data source and returns it immediately; the connection is **pinned** only while a transaction is active, while a reader is open, or when the caller touches `Connection`/`CreateCommand()` explicitly (backward-compatible path). `Task.WhenAll` over one scope becomes legal outside a transaction and fails loudly inside one. Paged queries take their own lease for the count outside a transaction, or a single `DbBatch` inside one.
- **`DbDataSource` first.** `IDataConnectionFactory` exposes a `DbDataSource` (the provider-factory constructor wraps `CreateDataSource`). `AddXDataSource(name, dialect)` consumes a keyed `DbDataSource` registered by the application (e.g. `AddNpgsqlDataSource(..., serviceKey: "main")`). No provider dependency in the library.
- **One scope per database per request.** Keyed scoped `IDataConnectionScope`; `AddXDataRepository<TData>(name)` registers a **scoped** repository on it; `DataUnitOfWork` uses the same scope so injected and `GetRepository` repositories share the transaction. Singleton repository lifetime is rejected.
- **Mapping.** Materializer created once per `ExecuteReader` (no per-row dictionary lookups or shape checks); typed getters; client projections cached structurally, reading only the columns they use (fixes the unbounded per-reader cache).
- **SQL building.** Cached INSERT SQL and binders; cached compiled UPDATE; one-pass select + count; pooled builders; `= ANY(@array)` for PostgreSQL lists regardless of size (stable SQL, and array slots become possible in compiled queries); `First`/`Single` add `LIMIT 1/2` and `CommandBehavior.SingleRow`.
- **Fixes.** Eager compiled plans (S4); bounded mapper caches; `Executed` logged at Debug with an `ExecutedLogLevel` option (slow-command warning kept); `NullabilityInfoContext` fallback; keyed registration honours its key; owned scopes in every repository overload; `BuildInsertBatch` chunking by the provider's parameter limit; no forced `DbType` for PostgreSQL `DateTime`; factory cache keyed by connection string; no silent SQL Server default; `TryAdd` registrations; typed joined `Where` lambdas (removes the last Data IL3050); atomic dispose.

### 5.2 System.Events

- **Inbox:** primary key `(KeyId, Consumer)` with a migration script per dialect; expired PROCESSING leases taken over by a conditional UPDATE; retries guarded by status and back-off, requiring exactly one affected row; a "deferred" result instead of success so the outbox keeps the event; unique-key violation on insert mapped to DUPLICATE.
- **Outbox:** claim in one statement per dialect (PostgreSQL/MySQL/Oracle `FOR UPDATE SKIP LOCKED`, SQL Server `UPDLOCK, READPAST` + `OUTPUT`, SQLite conditional UPDATE); attempt counted at claim; `Complete`/`Fail` fenced on `ClaimId`; `Fail` as one atomic UPDATE; lease duration configurable and validated against batch × timeout; lease clock from the database; drain while batches are full; batch completion in one UPDATE; shutdown releases claims without counting an attempt; batches partitioned by stream so per-stream order holds within an instance.
- **Append:** no version pre-read (unique index + typed concurrency exception mapped from the provider's unique violation); `ExpectedVersion == null` appends after the current version; uncommitted events kept until commit; correct drain order in both overloads; rollback with `CancellationToken.None`; typed `Action<IDomainEvent>` handlers (no `DynamicInvoke`), then G6.
- **Snapshots — fixed, not disabled.** Today they cannot work: `SnapshotEvent.Memento` is declared as
  `IMemento`, an empty marker interface. System.Text.Json serialises an interface-typed property with
  the *declared* contract, so every memento is written as `{}`, and deserialising into an interface
  throws `NotSupportedException`. No test covers the round trip, and every load still pays a snapshot
  query, even for aggregates that are not `IOriginator` (verified in `SnapshotEvent`,
  `EventConverterSnapshot`, `AggregateStore`). The fix does **not** use polymorphic JSON (a library
  interface cannot carry `[JsonDerivedType]` for types it does not know):
  1. The stored snapshot carries the memento's **stable name** and its **own JSON**, serialised with
     the memento's concrete `JsonTypeInfo` — the same name → type → `JsonTypeInfo` path events use.
  2. `IOriginator<TMemento> where TMemento : IMemento` makes the memento type known at compile time;
     G6 emits the aggregate's snapshot contract (name, typed save/restore, `JsonTypeInfo` lookup), and
     G4 registers memento names (`[MementoName]`, defaulting to the type name) with the event names.
  3. The snapshot lookup runs only for originator aggregates (static check), the "version crossed a
     multiple of the frequency" test replaces "version is an exact multiple", and an
     `(OwnerId, Sequence DESC)` index serves the lookup.
  4. Rows in the old format (memento `{}`) are unreadable by construction; the reader treats them as
     absent and rebuilds from the stream, then the next snapshot replaces them.
  5. A PostgreSQL round-trip test (save → load → restore → state equality) and an `AotProbe` stage
     prove it. Snapshots stay enabled by default: with the static check they cost nothing to
     aggregates that do not opt in.
- **Serialization:** dedicated persistence `JsonSerializerOptions` (compact, stable), independent of the HTTP options.
- **Publishing:** static consumer registry by default; subscribers and DI consumers awaited sequentially when they share a scope; composite publisher always awaits what it started; no `Trace.WriteLine` per event.
- **Subscriptions:** own connection scope; exceptions surfaced; idempotent dispose; read by commit order (PostgreSQL `pg_snapshot_xmin`/xid8, SQL Server `MIN_ACTIVE_ROWVERSION()`) or a settle window.
- **Scheduler:** concurrency limiter with an unbounded semaphore plus a debt counter (runtime increase/decrease both correct).
- **Housekeeping:** index clean-up; retention sweep for PROCESSED outbox/inbox rows; soft-deleted streams filtered on read.

### 5.3 System.Handlers

- Pass-through fast paths when a behavior has nothing to do (no exception handler, no unit of work).
- `PagedExceptionBehavior`/`StreamExceptionBehavior`: return the source when there is no handler; `[EnumeratorCancellation]`; forward disposal; `ExceptionDispatchInfo.Throw`.
- Pre-behaviors run for stream and paged requests (or the constraint excludes them).
- Pipeline order computed once per closed request type from `Type`-keyed options; never sorts the container's array (S3).
- The ambient request scope is written only when it changes.
- `RequestFactory` stores typed delegates in a `FrozenDictionary`.
- `CachingBehavior`: stampede-safe (`HybridCache` or `Lazy<Task<T>>`), keyed by request type, caching immutable values only.

### 5.4 System.Rests

- S1: resolved auth/headers/path returned as a per-call snapshot; `Build()` freezes builder state.
- S5: `DefaultRequestHeaders` never copied into results.
- S6: caller's provider flows through the call; composer lists built once.
- 405 trap: composers catch `NotSupportedException`; configuration failures surface as a typed exception, never as an HTTP status.
- Cancellation rethrown; network failures mapped from `HttpRequestError`; client-side failures flagged as such.
- Binary responses detached from the disposed message; ownership transferred on conversions; request disposed on failure.
- Retries on idempotent methods only (opt-in per request for others).
- `Accept-Language` no longer set by default (opt-in, `CurrentUICulture`).
- One UTF-8 copy for request bodies; typed streaming deserialisation for responses; lazy response headers; no `Task.Yield`.
- `RestAttribute` properties become `init`-only.

### 5.5 System.Net

- S2: `ElementCollection` becomes truly immutable (array-backed with a frozen index and a builder); `Result.WithHeader`/`WithError` reassign instead of mutating shared storage, so the fluent API keeps its shape. `Empty` members are immutable or factories.
- `Result.ToResult<T>()` stops sharing collections; `RestResponse.Empty` / `RestRequest.Empty` become factories.
- JSON converter factories never mutate the options they receive.
- `MemoryAwareCache.GetOrAdd` returns one value to all callers.
- `DefaultJsonSerializerContext` throws the documented exception type.
- `LazyResolved<T>` becomes lazy; `StaticConfiguration` removed; `ExportOptions` stops touching `Assembly.Location`; reflective `ChangeTypeNullable` replaced by typed `ISpanParsable<T>` conversion.
- **MEF moves to a separate `Xpandables.Composition` package** for genuine drop-in plugin folders; compile-time modules (G11) are the default.

### 5.6 System.Validations

- Validators resolved from the caller's scope (no root-provider resolution); `DefaultValidator<>` registered once (`TryAdd`); frozen resolver lookup; composite validators sorted once; parallel composite mode documented as unsafe with shared scoped dependencies.
- `Specification<T>` compiles its predicate once.

### 5.7 System.AsyncPaged

- Pagination reader never consumes items (returns `Pagination.Empty` for top-level arrays; stops at `items` without advancing).
- Pagination published as an immutable reference with `Volatile`; materialisation shared through one async lazy; single-use enumeration guarded; semaphores never disposed under waiters.

### 5.8 AspNetCore.Net / AspNetCore.AsyncPaged

- Validation filter fixed; content type written only for actual problem responses (confirm first).
- Filters built once per endpoint through filter factories (validation plan per endpoint, header writer singleton).
- Expected exceptions (`ResultException`, validation, unauthorized) converted inside the result filter and logged at Debug; `ResultMiddleware` handles only the unexpected and resolves its dependencies at construction.
- `DataUnitOfWorkBehavior` joins an existing transaction, rolls back a failed `Result`, and gets a registration method; `AggregateStore` joins rather than begins when a transaction is active.
- `EventContextMiddleware` becomes a singleton reading `CurrentValue`.
- Content negotiation of `WithXAsyncPagedSupport` unaffected.

### 5.9 System.EntityFramework

- Not AOT-capable (EF Core compiles its model and queries at run time); stays excluded from `IsAotCompatible`, with the precompiled-model recipe documented.
- Repository factory cached per type; concurrency exceptions preserved by type; no mutation of resolved services.

---

## 6. Breaking changes in 10.1.0 (to document)

| Area | Change |
|---|---|
| Data | `IDataConnectionScope` gains a lease API; connection no longer held between commands outside a transaction (session state such as `SET` or temp tables requires a transaction or an explicit pin). |
| Data | `IDataConnectionFactory.DataSource`; repositories registered per named database as scoped; singleton repository lifetime rejected. |
| Data | `IDataSqlMapper` materializer API; `Executed` log level Debug. |
| Data | `First`/`Single` add `LIMIT`; PostgreSQL lists always `= ANY(@array)`. |
| Events | Inbox schema (`(KeyId, Consumer)` key), outbox/inbox status contract (`Deferred`), persistence JSON options, snapshot storage format (memento name + typed data) and `IOriginator<TMemento>`, `Aggregate.On(Type, Delegate)` obsolete, `IEventStore` append semantics for `ExpectedVersion == null`. |
| Handlers | Paged/stream errors surface at dispatch when no exception handler is registered; pipeline order options keyed by `Type`; generated mediator names. |
| Rests | Resolved-definition contract; no default `Accept-Language`; retries on idempotent methods only; `RestAttribute` `init`-only; stream-deserializer registration removed; client-side failure mapping. |
| Net | Immutable `ElementCollection`; `Empty` members; `Result.ToResult<T>()` copy semantics; `StaticConfiguration` and reflective `ChangeTypeNullable` removed; MEF in `Xpandables.Composition`. |
| Validations | Scoped resolution; attribute-level reflective path behind the fallback switch. |
| Generators | `HandlerSourceGenerator` replaced; diagnostic IDs harmonised; runtime packages depend on `Xpandables.Generators`. |

---

## 7. Delivery plan

Each step is one pull request against `master`, with tests, benchmarks, an `AotProbe` stage where it
applies, and documentation. Steps 1–3 contain no API break beyond what their fix requires.

| # | Pull request | Content |
|---|---|---|
| 1 | **Security and corruption → 10.0.16** | S1–S6: Rest definition snapshot, `ElementCollection.Empty`/`Copy` no longer shared, pipeline order without in-place sort, eager compiled plans, default-header leak, root-provider resolutions. Probe-based regression tests. Non-breaking; package validation against 10.0.15. |
| 2 | **Events correctness** | S7–S10 and §2.2 Events items: inbox key + migration scripts, leases, fences, attempts, append and snapshot fixes. |
| 3 | **Remaining correctness** | Rests (405, streams, cancellation, retries, leaks), AsyncPaged reader and lifecycle, Handlers paged behaviors and pre-behaviors, AspNetCore validator/content type/unit-of-work, Data bugs, Validations resolution. |
| 4 | **Generator infrastructure and AOT gate** | `System.Generators/Common`, caching tests, G2, retirement of `HandlerSourceGenerator` scaffolding, CI regex `IL[23]\d{3}`, `AotProbe` stages skeleton, spurious `RequiresDynamicCode` removed, feature-switch plumbing. |
| 5 | **Data connections** | Lease per command, `DbDataSource`, keyed scopes, scoped repositories, paged count, benchmark with a real PostgreSQL (Testcontainers). |
| 6 | **Data mapping and SQL** | G1, G3, materializer and builder performance, `ANY` arrays, typed joined `Where` lambdas (the combined predicate reuses the delegate type of one of the typed lambdas: removes the last Data IL3050, and with it the `RequiresDynamicCode` of `OutboxStore`, `AddXOutboxStore` and `AddXAllEventStores`; an `AotProbe` stage for the outbox claim). |
| 7 | **Events performance and generators** | G4, G5, G6, outbox claim and throughput, persistence options, subscriptions. |
| 8 | **Handlers** | G7 and pass-through paths. |
| 9 | **Rests** | G8 and request/response performance. |
| 10 | **Validations and JSON** | G9, G10. |
| 11 | **Modules** | G11, G12 (G13 if kept), `Xpandables.Composition`. |
| 12 | **Release 10.1.0** | `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, benchmark report, package validation baseline moved to 10.1.0. |

### 7.1 Measurements to take before step 1

- `System.Data.Benchmarks` as is, plus a typed fake `DbDataReader` so provider boxing is measured.
- A PostgreSQL scenario: pool occupancy and latency for a request resolving several repositories, a streamed response, and an outbox batch.
- Mediator dispatch, Rest `SendAsync` against a stub handler, endpoint filter overhead (new benchmark projects where missing).

---

## 8. Decisions (review of 2026-09-24)

1. **Release cadence.** The security and corruption fixes (step 1, non-breaking) ship first as
   **10.0.16**; everything else ships in 10.1.0.
2. **`ElementCollection`** becomes fully immutable in 10.1.0; `Result`'s fluent API keeps its shape.
   10.0.16 carries only the non-breaking `Empty`/`Copy` fix.
3. **Feature switches:** one per library.
4. **Diagnostic prefixes:** the scheme in §4.2.
5. **MEF** moves to a separate `Xpandables.Composition` package.
6. **Snapshots** are fixed in 10.1.0 (§5.2), not disabled; enabled by default, active only for
   `IOriginator<TMemento>` aggregates.
