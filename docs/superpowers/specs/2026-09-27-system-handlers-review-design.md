# System.Handlers (Xpandables.Handlers) review — design

Date: 2026-09-27 · Branch: `review/system-handlers` · Target version: **10.1.0** (Xpandables.Handlers; System.Generators
is already 10.1.0)

## Goal

Third library of the library-by-library modernization program (after System.Net and System.AsyncPaged). Fix the
security and correctness defects of the mediator pipeline and its built-in behaviors, make the library fully
Native-AOT clean (including the built-in behaviors and the source-generated registration), unify the three pipeline
flavors behind one internal core, bring `HandlerSourceGenerator` to the quality bar of `PagedOperatorGenerator`, and
merge the two overlapping test projects. Public API is improved rather than removed; every break is documented.

The analysis this design rests on (read-only probes, Native AOT publish, generator probes over two libraries and a
consumer) is summarized in the finding IDs below (C = critical, I = important, M = minor). "Verified" findings were
reproduced by running code.

## Ground rules (agreed)

- Breaking changes are allowed and documented in `BREAKING-CHANGES.md` `## 10.1.0` (Before/After, **Why**,
  **Migration**) and in `MIGRATION.md`. Public NuGet: "no consumer in the repo" is never a reason to remove an API.
- Other libraries of the repo are never edited here. Their breakages are recorded in
  `docs/superpowers/pending-adjustments.md`. The two System.Handlers rows already there are fixed here and removed.
- "Green" = `System.Handlers`, `System.Handlers.Tests`, `System.Generators`, `System.Generators.Tests` build in
  Release with 0 warnings (TreatWarningsAsErrors, AnalysisMode=All) and all their tests pass.
- Every behaviour change has a regression test written and run RED before the change.
- Execution: inline (the implementer is the controller), one final whole-branch review on the most capable model.

## Decisions (owner, 2026-09-27)

| # | Question | Decision |
|---|---|---|
| Q1 | Reflection scanning vs generator | Keep both. Close the generator gaps; scanning stays, annotated not-AOT; a parity test pins them. |
| Q2 | Generated mediator | Stop generating `GeneratedMediator`. The runtime `Mediator` already works under Native AOT (verified). |
| Q3 | Generated names | Per-assembly class and method name (no cross-assembly collision). |
| Q4 | Pipeline unification | Shared internal helpers only; no public delegate change. |
| Q5 | `*PipelineCache` statics | Made **internal** (documented break: recompile against the new generator). |
| Q6 | Behavior ordering | By generic type definition, name as fallback; new defaults for every shape. |
| Q7 | Test projects | Merge `System.Handlers.UnitTests` into `System.Handlers.Tests`. |
| Q8 | Exception behavior | Never route a real cancellation; rethrow the handler's exception unchanged; drop the `ArgumentNullException` exclusion. |
| Q9 | `PolicyName` | New `IPipelinePolicyEvaluator`; a declared policy with no evaluator fails closed. |
| Q10 | Caching | Improve `IMemoryCache` use; HybridCache later as an option. |
| Q11 | Pre-behaviors on streams | Run them for stream and paged requests too. |

## Definition of done

1. Green (see ground rules).
2. Every finding C1–C4 and I1–I22 below is fixed or has a recorded ruling; each behaviour change is pinned by a test.
3. A throwaway Native AOT probe referencing only System.Handlers publishes with 0 IL warnings and runs correctly with
   value-type responses, streams, paged streams, all three built-in behaviors and the generated registration.
4. No library project references System.Generators (unchanged rule); the handler generator stays a consumer
   generator with `[Generator]` and only emits when handler types exist.
5. `System.Handlers.UnitTests` no longer exists; `System.Handlers.Tests` holds every unique test.
6. Public-API snapshot (PublicApiGenerator, test-only) committed as a pre-review baseline, then the reviewed API.
7. Version 10.1.0; README rewritten with compiling samples; BREAKING-CHANGES, MIGRATION, CHANGELOG complete;
   pending-adjustments updated (2 rows removed, new rows added).

## Lot 1 — Pipeline core (internal)

### 1.1 One internal pipeline core for the three shapes (Q4; I6, I7, I17, M1, M3, D1, D2)

- `RequestPipelineCache<TRequest>`, `RequestPipelineCache<TRequest, TResponse>`, `StreamPipelineCache<,>`,
  `StreamPagedPipelineCache<,>` become `internal static` (Q5, breaking; see Breaking changes).
- One internal helper resolves services once per dispatch: `GetServices<T>()` is called once; when the container
  returns an array it is **copied** before sorting (the container caches that array per scope/root — the in-place
  sort mutated shared state, verified); otherwise it is materialized once (no double resolution of transients).
- Behaviors are chained by an index-based invoker (a small struct/class holding the sorted array, the handler and the
  current index) instead of one closure plus one delegate per behavior. Target: 0 extra allocation per behavior beyond
  the invoker itself; measured before/after with `GC.GetAllocatedBytesForCurrentThread` in a test (typed dispatch with
  0 and 3 behaviors; baseline verified 112 B / 528 B).
- Pre-behaviors (`IPipelinePreBehavior<TRequest>`) run for stream and paged requests too, before the handler is
  invoked (Q11, I7). Post-behaviors keep their current semantics.
- The handler is resolved eagerly for every shape (stream overloads resolved it lazily at enumeration; a missing
  stream handler now fails at the call, like paged).

### 1.2 Ordering by type (Q6; C1, I8)

- `HandlerOptions.PipelineOrder` gains `public Type? BehaviorType { get; init; }` (a generic type definition such as
  `typeof(ExceptionBehavior<,>)`, or a closed/non-generic type). `PipelineName` is no longer `required`; an order
  matches a behavior when `BehaviorType` equals the behavior's type or its generic type definition, else when
  `PipelineName` equals its simple name (arity suffix ignored, as today). Unmatched behaviors keep `int.MaxValue`
  (last), stable by registration order.
- `HandlerOptions` properties drop `required` (they already have initializers; `required` made setting one of them
  fail with CS9035 — M6).
- New `HandlerOptions.Default.BehaviorOrders` (all shapes):

  | Order | Behaviors |
  |---|---|
  | 0 | `ExceptionBehavior<>`, `ExceptionBehavior<,>`, `StreamExceptionBehavior<,>`, `PagedExceptionBehavior<,>` |
  | 10 | `AuthorizationBehavior<>`, `AuthorizationBehavior<,>`, `StreamAuthorizationBehavior<,>`, `PagedAuthorizationBehavior<,>` |
  | 20 | name `ValidationBehavior` (AspNetCore.Net) |
  | 30 | `CachingBehavior<>`, `CachingBehavior<,>` |
  | 40 | name `DataUnitOfWorkBehavior` (AspNetCore.Net) |

  Caching now runs **after** authorization: a cached response can no longer be served to a caller who is not
  authorized (C1, verified exploit).

### 1.3 Mediator (I17)

- `Mediator` enters the ambient `RequestScopeAccessor` scope only when the current scope is not already the one being
  entered (no AsyncLocal write and no ExecutionContext copy on nested or repeated dispatch in the same scope).
- `ScopedAsyncEnumerable`/`ScopedAsyncPagedEnumerable` enter the scope once per `MoveNextAsync`, not twice.
- Untyped overloads (`SendAsync<TResponse>(IRequest<TResponse>)` etc.) keep going through `IRequestProvider` (1.4).

### 1.4 Untyped resolution registry (I22, D6)

- The internal registry behind `IRequestProvider` is a `FrozenDictionary<Type, …>` built once from the registered
  resolvers. `RequestFactory`'s four identical bodies become one.
- `IRequestProvider` gains typed accessors that return the typed delegate instead of `Delegate?`:
  `bool TryGetHandler<TResponse>(Type requestType, [NotNullWhen(true)] out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler)`
  and the stream/paged equivalents (`Func<IServiceProvider, IStreamRequest<T>, CancellationToken, IAsyncEnumerable<T>>`,
  `Func<IServiceProvider, IStreamPagedRequest<T>, CancellationToken, IAsyncPagedEnumerable<T>>`), as default interface members over the
  existing ones so third-party implementations keep compiling. The `Delegate?`-returning members become `[Obsolete]`;
  the non-generic `TryGetHandler(Type)` (no caller) becomes `[Obsolete]`.
- `IRequestResolver.Resolve(IServiceProvider)` keeps its signature; the resolver classes stop ignoring the provider.

## Lot 2 — Built-in behaviors

### 2.1 Authorization (C4, I1, M7, D3)

- One internal guard used by the four authorization behaviors; no per-call array or delegate allocation.
- Unauthenticated principal (null or `Identity.IsAuthenticated == false`) → `System.Security.Authentication.AuthenticationException`
  (maps to 401 through `GetHttpStatusCode`). Authenticated but missing a required role → `UnauthorizedAccessException`
  (403). This is the pending-adjustments row; the row is removed.
- New public interface:

  ```csharp
  public interface IPipelinePolicyEvaluator
  {
      ValueTask<bool> EvaluateAsync(ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken);
  }
  ```

  When `IAuthorizedRequest.PolicyName` is non-null and non-empty, the guard resolves `IPipelinePolicyEvaluator`
  (optional service); no evaluator registered → `UnauthorizedAccessException` (fail closed); evaluator returns false →
  `UnauthorizedAccessException`. Roles are checked before the policy. The authorization behaviors take the evaluator as
  an optional constructor dependency (`IPipelinePolicyEvaluator? policyEvaluator = null`), keeping their existing
  constructor for binary compatibility.

### 2.2 Exception (Q8; I2, I3, I4, I5, M8, M9, D4)

- An `OperationCanceledException` whose token is the request's `cancellationToken` and that token is cancelled is
  never passed to `IRequestHandlerException`; it propagates unchanged. Other `OperationCanceledException`s (timeouts
  from inner calls) go to the handler as before.
- When the exception handler throws, its exception propagates unchanged (`ExceptionDispatchInfo.Capture(ex).Throw()`,
  original stack kept). No more `AggregateException(handlerException, original)`. When the handler rethrows the
  original instance, the original propagates with its stack.
- The `ArgumentNullException` exclusion is removed: an `ArgumentNullException` thrown inside the handler is routed to
  the exception handler like any other exception. (Argument validation of the behavior's own parameters still throws
  before the `try`.)
- `throw exception;` sites are replaced by `ExceptionDispatchInfo` (stack kept, I5).
- Stream and paged variants share one guarded iterator and one recovery helper; a failure of
  `GetAsyncEnumerator`/the first `MoveNextAsync` is inside the guard (M9).
- `PagedExceptionBehavior` wraps the source in an internal paged wrapper that forwards `DisposeAsync` to the source and
  exposes the source's pagination (the pending-adjustments row, removed). After a mid-stream recovery the pagination
  still describes the source; documented.

### 2.3 Caching (Q10; I18, M14, D5)

- Cache key = `$"{typeof(TRequest).FullName}:{request.CacheKey}"` (no collision between request types).
- Every entry is created with `Size = 1` (no throw when the app sets `MemoryCacheOptions.SizeLimit`).
- A `null` response is cached and served (a sentinel wraps it).
- New default interface member on `ICacheableRequest`: `bool ShouldCache(object? response) => response is not Result { IsSuccess: false };`
  — a failed `System.Results.Result` (Xpandables.Net, already referenced) is not cached by default; any other response
  is. The check is a type test (AOT-safe). A request overrides it to change the rule. Additive.
- The void `CachingBehavior<TRequest>` is documented as command de-duplication (a repeated command within the
  expiration window is skipped) — behavior unchanged.
- Shared internal helper for key and entry options.

## Lot 3 — Registration (dependency injection)

- Built-in behaviors are registered with `TryAddEnumerable` (a second `AddXExceptionBehavior()` call no longer runs the
  behavior twice — I9).
- The open-generic `AddXExceptionBehavior()`, `AddXAuthorizationBehavior()`, `AddXCachingBehavior()` stay and are
  annotated `[RequiresDynamicCode]` with a message pointing to the closed overloads and the generated registration
  (C2: under Native AOT the container cannot close them over a value type — verified runtime failure with 0 publish
  warnings).
- New closed, AOT-safe overloads: `AddXExceptionBehavior<TRequest>()`, `AddXExceptionBehavior<TRequest, TResponse>()`,
  `AddXStreamExceptionBehavior<TRequest, TResponse>()`, `AddXStreamPagedExceptionBehavior<TRequest, TResponse>()`, the
  same four for authorization, and `AddXCachingBehavior<TRequest>()`, `AddXCachingBehavior<TRequest, TResponse>()`.
- New typed exception-handler registrations: `AddXStreamRequestHandlerException<TRequest, TResponse, THandler>()`,
  `AddXStreamPagedRequestHandlerException<TRequest, TResponse, THandler>()` (I10).
- Reflection scanning (`AddXRequestHandlers`, `AddXPipelineBehaviors`) stays annotated; it is made table-driven (one
  rule table shared by both methods — D7) and follows the same candidate rules as the generator (Lot 4, parity).
- The `Assembly.GetCallingAssembly()` fallback of the parameterless scanning overloads (M12) keeps its behavior; its
  XML docs state that inlining can make it return another assembly and recommend passing the assemblies explicitly.

## Lot 4 — HandlerSourceGenerator

### 4.1 Structure and incrementality (I13)

Parser / model / emitter split (as `PagedOperatorGenerator`); a value-equatable model (`EquatableArray<T>`, records of
strings/enums only); no combine with `CompilationProvider`; the well-known symbols are resolved once per compilation,
not per class. A step-tracking test asserts that an unrelated edit leaves the output step cached.

### 4.2 Names per assembly (Q3; C3, I16)

- Emitted: `namespace System.Handlers.Generated; public static class {Asm}HandlerRegistrations` with
  `public static IServiceCollection AddX{Asm}Handlers(this IServiceCollection services, HandlerBehaviors behaviors = HandlerBehaviors.None)`.
  `{Asm}` is the assembly name with every non-identifier character removed and dots dropped (PascalCase segments),
  prefixed with `_` if it starts with a digit.
- Also emitted, **internal** and `[Obsolete]`: `AddXHandlersGenerated()` forwarding to the new method, and
  `AddMediator()` forwarding to `AddXMediator()` — existing code inside the same assembly keeps compiling, and two
  assemblies can no longer collide (internal types are not visible across assemblies).
- `GeneratedMediator` is no longer emitted (Q2; I11, I15).
- New public `[Flags] enum HandlerBehaviors { None = 0, Exception = 1, Authorization = 2, Caching = 4 }` in
  System.Handlers.

### 4.3 AOT-complete output (C2, I10, I12)

- Handlers, pre/post behaviors, stream/paged behaviors and exception handlers (all shapes) are registered with closed
  types.
- Open-generic behaviors declared in the assembly (e.g. `LoggingBehavior<TRequest, TResponse>`) are registered
  **closed** for every request of the assembly whose shape and type arguments satisfy the behavior's constraints.
- Built-ins selected by `behaviors` are emitted closed per request: Exception for every request; Authorization only for
  requests implementing `IAuthorizedRequest`; Caching only for `ICacheableRequest` (void and response shapes).
- Behaviors and exception handlers are emitted even when the request's handler lives in another assembly.
- Candidate rules (shared with scanning): public or internal (accessible from the generated file), non-abstract,
  non-static classes. Inaccessible candidates (private/protected nested) are skipped with a diagnostic.

### 4.4 Output quality and diagnostics (I14, M10, M11)

- Header `// <auto-generated/>`, `#nullable enable`, deterministic ordering (types by fully-qualified name), CRLF.
- Diagnostics (category `Usage`, declared in `AnalyzerReleases.Unshipped.md`, with a source location):
  `XHG001` (Warning) handler type skipped: not accessible from generated code; `XHG002` (Warning) open-generic behavior
  matches no request; `XHG003` (Info) request type has no handler in this assembly (behaviors registered anyway).
  `HNR001` is removed (it could never fire for a real consumer).

### 4.5 Tests (System.Generators.Tests)

Snapshot tests for every shape; compile check of the generated output against System.Handlers; two libraries plus a
consumer referencing both compile (C3 regression); private nested and abstract candidates; open-generic behavior
closing; built-ins per marker; step-tracking incrementality; parity test (same types → scanning and generated
registration produce the same `ServiceDescriptor` set, modulo closed vs open generics).

## Lot 5 — Tests, documentation, verification

### 5.1 Test projects (Q7; I20, D8, M15)

- Merge `System.Handlers.UnitTests` into `System.Handlers.Tests`: unique tests (e.g. `MediatorConvenienceOverloadsTests`,
  parts of `HandlerRegistrationsTests`) move; duplicates are deleted; the project is removed from the solution and the
  folder deleted. Test names that contradict their assertions are fixed (`AddXMediator_RegistersIMediatorAsSingleton`).
- Static counters/logs in tests become per-instance or thread-safe.
- Public-API snapshot test (as in System.AsyncPaged.Tests): baseline committed first from the pre-review code, then the
  reviewed API; the diff must equal the documented breaking/additive changes.

### 5.2 Native AOT verification

Throwaway probe (scratch, not committed) referencing only System.Handlers: typed and untyped dispatch with `int`
responses, a stream of `int`, a paged stream, all three built-ins registered through the closed overloads and through
the generated method with `HandlerBehaviors.Exception | Authorization | Caching`. Publish: 0 IL warnings; run: every
check passes.

### 5.3 Documentation (I19, M16)

- README rewritten; every code sample compiles (extracted into a test or checked by hand against the API).
- `System.Handlers.csproj`: version 10.1.0, duplicate `GenerateDocumentationFile` removed, description improved.
- BREAKING-CHANGES `## 10.1.0`, MIGRATION section "Migrating to Xpandables.Handlers 10.1.0", CHANGELOG subsection
  `### Xpandables.Handlers — System.Handlers review`.
- CA1711 "<Pending>" suppressions get a real justification (M5); names stay (renaming `IRequestHandlerException` is out
  of scope).

## Breaking changes (to document)

1. Default behavior order (Authorization before Caching; stream/paged built-ins ordered) — behavioral.
2. `RequestPipelineCache<>`, `StreamPipelineCache<>`, `StreamPagedPipelineCache<>` internal — binary for code compiled
   against the old generator; migration: recompile with the new Xpandables.Generators.
3. Generated API: `AddX{Asm}Handlers` replaces the public `AddXHandlersGenerated`/`AddMediator` (now internal,
   obsolete); `GeneratedMediator` gone — source compatible within the assembly, binary break for cross-assembly callers.
4. Unauthenticated → `AuthenticationException` (401) instead of `UnauthorizedAccessException` (403).
5. `PolicyName` is enforced; no evaluator → denied.
6. Exception behavior: cancellation not routed; handler exception propagates unchanged (no `AggregateException`);
   `ArgumentNullException` routed.
7. Caching: keys prefixed by request type (existing cache entries not reused after upgrade); failed results not cached.
8. Stream handlers resolved eagerly; pre-behaviors run for stream/paged requests.
9. `[RequiresDynamicCode]` on the open-generic built-in registrations (new IL3050 warnings for AOT consumers).
10. `HandlerOptions` properties no longer `required`; `PipelineOrder.PipelineName` optional.
11. `IRequestProvider` `Delegate?` members obsolete.

## Pending adjustments in other libraries (recorded, not done here)

- Remove the two System.Handlers rows (AuthorizationBehavior 401, ExceptionBehavior disposal).
- AspNetCore.Net: provide an `HttpContext`-based `IPipelinePrincipalAccessor`; bridge `IPipelinePolicyEvaluator` to
  `IAuthorizationService`; its calls to the open-generic built-in registrations (if any) now warn IL3050; its
  `ValidationBehavior`/`DataUnitOfWorkBehavior` get their default orders 20/40 by name.
- AotProbe: cover the built-ins with value-type responses and the generated registration.
- Any compile break found by building the solution at the merge-base and at HEAD (error-set diff, as in the
  System.AsyncPaged review).

## Review Focus (for the final reviewer)

1. A cached response is never served to a caller who fails authorization, for every shape and registration path.
2. Under Native AOT, a value-type response or stream item works with every built-in registered (closed overloads and
   generated registration).
3. A request cancelled by its token surfaces `OperationCanceledException`, never a handler-provided fallback.
4. Two assemblies using the generator can be referenced by one consumer, and each registers its own handlers.
5. Disposing a paged result disposes its source exactly once through every built-in behavior.

## Out of scope

Renaming `IRequestHandlerException`; HybridCache; entry-assembly aggregation of generated registrations; changing the
public pipeline delegates; channels/dataflow (not useful here).
