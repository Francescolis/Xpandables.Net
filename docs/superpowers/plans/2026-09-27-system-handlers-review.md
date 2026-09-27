# System.Handlers (Xpandables.Handlers) Review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's choice: inline execution by the
> plan author, one final whole-branch review). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the security/correctness defects of the Xpandables.Handlers pipeline and built-ins, make it Native-AOT
clean end to end (built-ins and generated registration included), unify the three pipeline flavors internally, bring
`HandlerSourceGenerator` to the `PagedOperatorGenerator` quality bar, merge the two test projects — release 10.1.0.

**Architecture:** Tasks in dependency order on branch `review/system-handlers`: test-project merge and API baseline
(0–1); internal pipeline core, ordering, mediator/registry (2–4); built-in behaviors (5–7); registration API (8);
generator (9–10); docs (11); final verification (12). Every behaviour change is pinned by a test run RED first.

**Tech Stack:** .NET 10 / C# latest, xUnit 2.9.3, Microsoft.Extensions.DependencyInjection/Caching.Memory 10.0.11,
Roslyn (netstandard2.0, Microsoft.CodeAnalysis.CSharp 5.9.0), PublicApiGenerator 11.5.4 (tests only).

**Spec:** `docs/superpowers/specs/2026-09-27-system-handlers-review-design.md` (binding; finding IDs C*/I*/M*/D* refer
to it and to the analysis summary in it).

## Global Constraints

- Version: System.Handlers → `10.1.0` (AssemblyVersion/FileVersion `10.1.0.0`). Other projects unchanged.
- Never edit another library (System.Net, System.AsyncPaged, AspNetCore.*, System.Events, System.Data, System.Rests,
  AotProbe). Breakages → rows in `docs/superpowers/pending-adjustments.md`.
- No library project references System.Generators. `HandlerSourceGenerator` keeps `[Generator]` (consumer generator).
- Public NuGet: no public API deleted except the spec's documented `*PipelineCache` internalization; every
  signature/behaviour change listed in BREAKING-CHANGES `## 10.1.0` (Before/After, **Why**, **Migration**), MIGRATION,
  CHANGELOG (`### Xpandables.Handlers — System.Handlers review`).
- Green after every commit: `dotnet build System.Handlers/System.Handlers.csproj -c Release -p:GeneratePackageOnBuild=false`
  → 0 warnings; `dotnet test System.Handlers.Tests/System.Handlers.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
  → all pass; from Task 9 on also System.Generators build (0 warnings) and System.Generators.Tests all pass.
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF, final newline; Apache header on new shipped files; check
  encoding with python byte counts. Commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Execution ruling carried from the spec: code is written in each task under TDD (test first, watched RED); the plan
  specifies the tests (name + exact assertion) and the implementation shape, not every line, because the author
  executes it inline with the code in context.

## Review Focus

1. A cached response is never served to a caller who fails authorization, for every shape and registration path.
2. Under Native AOT, a value-type response or stream item works with every built-in registered (closed overloads and
   generated registration).
3. A request cancelled by its token surfaces `OperationCanceledException`, never a handler-provided fallback.
4. Two assemblies using the generator can be referenced by one consumer, and each registers its own handlers.
5. Disposing a paged result disposes its source exactly once through every built-in behavior.

---

### Task 0: Merge System.Handlers.UnitTests into System.Handlers.Tests (Q7, D8, I20 partial)

**Files:** move unique tests from `System.Handlers.UnitTests/*.cs` into `System.Handlers.Tests/`; delete
`System.Handlers.UnitTests/` (`git rm -r`); remove it from `Xpandables.Net.slnx`; fix
`AddXMediator_RegistersIMediatorAsSingleton` (name → `…AsScoped` or assertion, whichever matches the code).

- [ ] Baseline: run both test projects, record counts (128 / 63).
- [ ] For each UnitTests file, compare every test with Tests (same arrange/act/assert = duplicate). Move the unique
  ones (at least `MediatorConvenienceOverloadsTests` and the unique `HandlerRegistrationsTests`) into the matching
  Tests file or a new file of the same name; adapt namespaces/usings/test doubles (rename colliding doubles).
- [ ] Remove the project from the solution file; `git rm -r System.Handlers.UnitTests`.
- [ ] Run System.Handlers.Tests: all pass; count = 128 + unique moved tests. Commit
  "Merge System.Handlers.UnitTests into System.Handlers.Tests".

### Task 1: Setup — version, csproj, docs sections, public-API baseline

**Files:** `System.Handlers/System.Handlers.csproj` (10.1.0, one `GenerateDocumentationFile`, description);
`System.Handlers.Tests/System.Handlers.Tests.csproj` (PublicApiGenerator 11.5.4, `AssemblyMetadata`
`HandlersTestsSourceDir`); `System.Handlers.Tests/PublicApiSnapshotTests.cs` (same shape as
System.AsyncPaged.Tests' test, assembly `typeof(IMediator).Assembly`, file `PublicApi/Xpandables.Handlers.approved.txt`);
`.gitignore` (received file); `CHANGELOG.md`, `BREAKING-CHANGES.md` (intro sentence names Xpandables.Handlers).

- [ ] Commit 1: baseline approved file produced from the merge-base code (scratch `git archive` copy, as in the
  AsyncPaged review) — "Add the pre-review public-API baseline of Xpandables.Handlers". Ledger its hash (`APIBASE`).
- [ ] Commit 2: the snapshot test + csproj changes + version bump + CHANGELOG subsection with the version bullet; the
  test passes (API unchanged so far).

### Task 2: Internal pipeline core (Q4, Q5, Q11; I6, I7, M1, M3, D1)

**Files:** `RequestPipelineCache.cs`, `StreamPipelineCache.cs`, `StreamPagedPipelineCache.cs` (types → `internal`),
new `PipelineServices.cs` (internal helper), `Mediator.cs` (eager stream resolution).

Tests (System.Handlers.Tests, new `PipelineCoreTests.cs`), each RED first:
- `Dispatch_DoesNotReorderTheContainersBehaviorArray`: resolve `IPipelineBehavior<Q,R>[]` from a scope, dispatch once
  with two behaviors registered in reverse of their configured order, resolve again → same element order as before.
- `StreamDispatch_RunsPreBehaviors` and `PagedDispatch_RunsPreBehaviors`: a pre-behavior records a call before the
  first item is produced.
- `CreateStreamAsync_MissingHandler_ThrowsAtTheCall`: `Assert.Throws<InvalidOperationException>` synchronously on
  `CreateStreamAsync` (typed and untyped), no enumeration.
- `Dispatch_ResolvesEachBehaviorOnce`: a transient behavior counts constructions; one dispatch → 1 (container that
  returns a non-array: wrap `IServiceProvider` returning `IEnumerable` via LINQ).
- `PipelineCaches_AreNotPublic`: `typeof(IMediator).Assembly.GetType("System.Handlers.RequestPipelineCache`1")!.IsPublic == false` (×4).

Implementation: `PipelineServices.Resolve<T>(IServiceProvider)` returns `T[]` — `GetServices<T>()` once; if the result
is `T[]` with `Length > 1` copy it (`[.. array]`), else materialize once; sorting operates on the copy. Stream/paged
pipelines resolve `IPipelinePreBehavior<TRequest>[]`, sort by `PreBehaviorOrders`, and run them before building the
chain: the stream variant becomes an async iterator wrapper that awaits the pre-behaviors on first `MoveNextAsync`;
the paged variant awaits them lazily inside the paged source (pre-behaviors are async while the paged API is
synchronous: wrap with `AsyncPagedEnumerable.Create(iterator, pagination factory awaiting pre-behaviors first)`), and the
handler is still resolved eagerly (`GetRequiredService` at call). Keep the closure chain (**ruling**: an index-based
invoker is incompatible with behaviors that call `next` more than once, e.g. retries; the per-behavior closure stays;
fixed-cost reductions come from Task 4). Update the four `*PipelineCache` to `internal static`.
- [ ] Tests RED → implement → GREEN → full suite → commit "Share one internal pipeline core; run pre-behaviors for streams".
- [ ] BREAKING entry (internal caches; eager stream handler; pre-behaviors on streams), CHANGELOG bullet.

### Task 3: Ordering by type and new defaults (Q6; C1, I8, M6)

**Files:** `HandlerOptions.cs`, `PipelineOrdering.cs`.

Tests (`PipelineOrderingTests.cs`), RED first:
- `CachedResponse_IsNotServedToAnUnauthorizedCaller` (C1): register Exception, Caching, Authorization (default order),
  a principal accessor switchable between authenticated-with-role and anonymous, an `IAuthorizedRequest,
  ICacheableRequest` query; call authenticated → "SECRET"; switch to anonymous; call → throws
  `AuthenticationException` (after Task 5; in this task assert `Assert.ThrowsAnyAsync<Exception>` and that the handler
  output was not returned).
- `StreamBuiltIns_AreOrderedExceptionFirst`: register `StreamAuthorizationBehavior` before `StreamExceptionBehavior`,
  exception handler returns a fallback item; anonymous caller → the stream yields the fallback (exception wraps
  authorization).
- `Order_ByBehaviorType_DoesNotCollideAcrossNamespaces`: two behaviors with the same simple name in different
  namespaces, `PipelineOrder { BehaviorType = typeof(NsA.Logging<,>), Order = 0 }` → only NsA's moves first.
- `HandlerOptions_CanSetOneOrderCollectionOnly`: `new HandlerOptions { BehaviorOrders = [...] }` compiles and the other
  two collections are empty (compile-time test = the test file compiling).

Implementation: `PipelineOrder` gets `Type? BehaviorType { get; init; }`; `PipelineName` loses `required`
(`string? PipelineName`, public type changes from `string` to `string?` — nullable annotation only). Matching in
`GetOrder`: `BehaviorType` first (`behaviorType == order.BehaviorType || (behaviorType.IsGenericType &&
behaviorType.GetGenericTypeDefinition() == order.BehaviorType)`), then name. Default table from the spec (1.2).
`HandlerOptions` properties drop `required`. Pre-sort the configured orders once per `HandlerOptions` instance is not
needed (≤ 16 entries, linear scan).
- [ ] RED → GREEN → commit "Order behaviors by type; authorize before caching"; BREAKING (defaults; `required`),
  CHANGELOG.

### Task 4: Mediator scope and typed untyped-dispatch registry (I17, I22, D6, M17)

**Files:** `Mediator.cs`, `ScopedAsyncPagedEnumerable.cs`, `IRequestProvider.cs`, `RequestFactory.cs`,
`RequestResolver.cs`, `RequestPipelineCacheAdapter.cs`.

Tests (`MediatorScopeTests.cs`, `RequestProviderTests.cs`), RED first:
- `NestedDispatch_InSameScope_DoesNotAllocateANewScope`: inside a handler, `RequestScopeAccessor.Current` is the
  provider; a nested `SendAsync` from a handler measured with `GC.GetAllocatedBytesForCurrentThread` allocates less
  than the outer call by at least the scope object (assert delta ≤ outer − 24 bytes; synchronous completion asserted).
- `TryGetHandler_Typed_ReturnsTheTypedDelegate`: `provider.TryGetHandler<int>(typeof(Q), out var h)` → true and `h`
  runs the pipeline; unknown type → false.
- `DelegateMembers_AreObsolete`: reflection check of `[Obsolete]` on the four `Delegate?` members.

Implementation: `Mediator` begins a scope only when `!ReferenceEquals(RequestScopeAccessor.Current, provider)`
(`using IDisposable? scope = …`); same in `ScopedAsyncEnumerable`/`ScopedAsyncPagedEnumerable`. `IRequestProvider`
adds default interface members `bool TryGetHandler<TResponse>(Type, out Func<IServiceProvider, IRequest<TResponse>,
CancellationToken, ValueTask<TResponse>>?)` and the stream/paged equivalents (implemented over the existing members);
`RequestFactory` overrides them with a `FrozenDictionary<Type, Delegate>` built once and one lookup body; `Mediator`
uses the typed members. Mark the `Delegate?` members `[Obsolete("Use the typed TryGet… overload.")]`.
- [ ] RED → GREEN → commit; CHANGELOG (+ BREAKING for obsolete members).

### Task 5: Authorization — 401, shared guard, policy evaluator (C4, I1, M7, D3)

**Files:** `AuthorizationBehavior.cs` (+ internal `AuthorizationGuard`), new public `IPipelinePolicyEvaluator` (same
file).

Tests (`AuthorizationBehaviorTests.cs` in Tests), RED first:
- `Unauthenticated_ThrowsAuthenticationException` for all four behaviors (was `UnauthorizedAccessException`); update the
  existing tests asserting the old type.
- `MissingRole_ThrowsUnauthorizedAccessException` (kept, 403).
- `PolicyWithoutEvaluator_IsDenied` (all four shapes) → `UnauthorizedAccessException`.
- `PolicyEvaluatorFalse_IsDenied`, `PolicyEvaluatorTrue_Passes`, `EvaluatorReceivesPrincipalPolicyAndRequest`.
- Replace `HandleAsync_WithPolicyName_DoesNotAffectAuthorization` (asserted the bug) by the tests above.
- `Guard_AllocatesNothingWithoutPolicy`: authorized call with roles, no policy — allocation of the guard ≤ baseline
  (no array copy).

Implementation: constructors gain an optional `IPipelinePolicyEvaluator? policyEvaluator = null` parameter via a new
overload constructor (keep the existing single-parameter constructor for binary compatibility; DI picks the longest
satisfiable). Guard: sync path when no policy; `ValueTask` async path when a policy must be evaluated. Stream and
paged behaviors check authentication and roles synchronously before calling `next`; when a policy is declared, the
policy is evaluated asynchronously on the first `MoveNextAsync` (and, for paged, before the first
`GetPaginationAsync`) of the returned sequence, and `next` is only called after it passed (documented).
- [ ] RED → GREEN → commit; BREAKING (401; policy enforced), CHANGELOG; remove the AuthorizationBehavior pending row.

### Task 6: Exception behavior (Q8; I2, I3, I4, I5, M8, M9, D4)

**Files:** `ExceptionBehavior.cs` (+ internal `ExceptionRecovery`, internal paged wrapper).

Tests (`ExceptionBehaviorTests.cs`), RED first, for void/response/stream/paged where applicable:
- `CancelledToken_IsNotRoutedToTheHandler`: a registered handler returning a fallback; handler throws
  `OperationCanceledException(token)` with a cancelled token → `OperationCanceledException` propagates.
- `OtherCancellation_IsRoutedToTheHandler`: OCE from an unrelated token → fallback returned.
- `HandlerRethrow_PropagatesTheHandlerException`: exception handler throws `KeyNotFoundException` → that type
  propagates (no `AggregateException`); `GetHttpStatusCode()` → 404.
- `HandlerRethrowsOriginal_KeepsTheOriginalStack`: stack trace contains the original throwing method.
- `NoHandler_RethrowKeepsTheStack` (stream/paged): stack contains the source iterator method.
- `ArgumentNullException_IsRoutedToTheHandler`.
- `GetAsyncEnumeratorFailure_IsRecovered` (stream, paged).
- `PagedDispose_DisposesTheSourceOnce` (I2): tracking paged source, dispose result → DisposeCount 1.

Implementation: filter `catch (Exception ex) when (!IsCancellationOf(ex, cancellationToken))` where
`IsCancellationOf = ex is OperationCanceledException && cancellationToken.IsCancellationRequested`; recovery helper
calls the handler; if the handler throws, the handler's exception propagates (`throw;` inside the catch of the handler
call keeps its stack). Without a handler: `ExceptionDispatchInfo.Capture(original).Throw()`. One guarded iterator for
stream and paged; paged result = internal `sealed class ForwardingPagedEnumerable<T>(IAsyncEnumerable<T> items,
IAsyncPagedEnumerable<T>? source)` — `GetPaginationAsync` from source (or `FromTotalCount(1)` when the factory failed),
`DisposeAsync` disposes the source once (Interlocked guard), `WithStrategy` forwards.
- [ ] RED → GREEN → commit; BREAKING (cancellation, no AggregateException, ANE routed), CHANGELOG; remove the
  ExceptionBehavior pending row.

### Task 7: Caching (Q10; I18, M14, D5)

**Files:** `CachingBehavior.cs`.

Tests (`CachingBehaviorTests.cs`), RED first:
- `Keys_ArePrefixedByRequestType`: two request types with the same `CacheKey` → both handlers run.
- `SizeLimitedCache_DoesNotThrow`: `new MemoryCache(new MemoryCacheOptions { SizeLimit = 10 })` → call succeeds,
  second call is a hit.
- `NullResponse_IsCachedAndServed`: handler returns null once; second call does not invoke the handler, returns null.
- `FailedResult_IsNotCachedByDefault`: response `Result` with failure status → handler runs twice.
- `ShouldCacheOverride_IsHonoured`.
- `VoidRequest_RepeatedWithinWindow_IsSkipped` (documents de-duplication).

Implementation: internal `CacheEntries` helper: key `$"{typeof(TRequest).FullName}:{request.CacheKey}"`, options with
`Size = 1`; a private sentinel boxes null; `ICacheableRequest.ShouldCache(object? response) => response is not Result
{ IsSuccess: false }` (namespace `System.Results`, Xpandables.Net).
- [ ] RED → GREEN → commit; BREAKING (keys, failures not cached), CHANGELOG.

### Task 8: Registration API (C2, I9, I10, D7, M12)

**Files:** `DependencyInjection/HandlerServiceCollectionExtensions.cs`.

Tests (`ServiceCollectionExtensionsTests.cs`), RED first:
- `BuiltIns_RegisteredTwice_RunOnce`: `AddXExceptionBehavior()` ×2 → one instance in the pipeline.
- `ClosedBuiltIns_Register` for each new generic overload (descriptor with closed service and implementation types).
- `OpenGenericBuiltIns_AreRequiresDynamicCode`: reflection check of `RequiresDynamicCodeAttribute` on the three
  parameterless methods.
- `StreamExceptionHandler_Registration` and paged: handler is used by the stream/paged exception behavior.
- `Scanning_And_TableDriven_Rules_Unchanged`: the existing scanning tests stay green (refactor safety net).

Implementation: `TryAddEnumerable(ServiceDescriptor.Scoped(open, open))` for the open built-ins with
`[RequiresDynamicCode("…use AddXExceptionBehavior<TRequest, TResponse>() or the generated AddX{Assembly}Handlers(HandlerBehaviors)…")]`;
closed overloads per spec Lot 3 (`TryAddEnumerable` too); `AddXStreamRequestHandlerException<,,>` and
`AddXStreamPagedRequestHandlerException<,,>`; scanning loops rewritten over one rule table (interface definition →
registration kind) shared by both scanning methods; XML docs on the `GetCallingAssembly` fallback.
- [ ] RED → GREEN → commit; BREAKING (RequiresDynamicCode warning), CHANGELOG; pending row for AspNetCore.Net if it
  calls the open methods (grep).

### Task 9: Generator — structure, per-assembly names, no generated mediator (Q2, Q3; C3, I11, I13, I14, I15, I16)

**Files:** split `System.Generators/HandlerSourceGenerator.cs` into `HandlerSourceGenerator.cs` (pipeline),
`.Parser.cs`, `.Model.cs` (equatable records, `EquatableArray<T>` — reuse the pattern of PagedOperatorGenerator but a
separate private copy, no cross-dependency), `.Emitter.cs`; new public `HandlerBehaviors` flags enum in System.Handlers
(`HandlerBehaviors.cs`); `System.Generators.Tests/HandlerSourceGeneratorTests.cs`.

Tests (generator), RED first:
- `TwoLibraries_OneConsumer_Compiles` (C3): compile lib A and lib B with the generator (in-memory), then a consumer
  referencing both metadata references calling `AddXLibAHandlers()` and `AddXLibBHandlers()` → no errors.
- `Output_HasAutoGeneratedHeaderAndNullable`.
- `GeneratedMediator_IsNotEmitted`; `LegacyNames_AreInternalAndObsolete` (`AddXHandlersGenerated`, `AddMediator`).
- `Output_Compiles_ForEveryShape` (void, response, stream, paged handlers + behaviors + post-behaviors).
- `UnrelatedEdit_KeepsOutputCached` (step tracking with `IncrementalGeneratorRunStep` reasons Cached/Unchanged).
- `AssemblyName_IsSanitized` (`My.App-2` → `MyApp2`, leading digit → `_`).

Implementation per spec 4.1/4.2; the existing generator tests are updated to the new names (their assertions on
`GeneratedMediator` are replaced).
- [ ] RED → GREEN → commit "Restructure HandlerSourceGenerator; name registrations per assembly"; BREAKING (generated
  API), CHANGELOG; `AnalyzerReleases.Unshipped.md`.

### Task 10: Generator — AOT-complete output, filtering, diagnostics, parity (C2, I10, I12, M10, M11, D9, D10)

**Files:** generator parser/emitter; `AnalyzerReleases.Unshipped.md`; generator tests; System.Handlers.Tests parity
test.

Tests, RED first:
- `OpenGenericBehavior_IsClosedPerRequest` (respects constraints; `XHG002` when none matches).
- `BuiltIns_EmittedClosed_PerMarker`: `HandlerBehaviors.Authorization` emits authorization only for
  `IAuthorizedRequest` requests; Caching only for `ICacheableRequest`; Exception for all shapes.
- `PrivateNestedHandler_IsSkippedWithXHG001`; `AbstractHandler_IsSkipped`.
- `BehaviorWithoutLocalHandler_IsRegistered` (`XHG003` info).
- `StreamAndPagedExceptionHandlers_AreRegistered`; `PreBehaviors_AreRegistered_ForEveryShape`.
- Parity (System.Handlers.Tests or Generators.Tests): same test types → `AddXRequestHandlers`+`AddXPipelineBehaviors`
  descriptors equal generated descriptors after closing the open generics of the scan.
- `HNR001` removed; `XHG001–XHG003` declared.
- [ ] RED → GREEN → commit; CHANGELOG.

### Task 11: Documentation and pending adjustments (I19, I21, M5, M13)

- [ ] README of System.Handlers rewritten (every sample compiled in a scratch project against the library).
- [ ] CA1711 `<Pending>` justifications.
- [ ] MIGRATION section "Migrating to Xpandables.Handlers 10.1.0" (one row per BREAKING heading); CHANGELOG
  completeness (every commit covered); BREAKING intro.
- [ ] pending-adjustments: remove the 2 Handlers rows (if not yet); add AspNetCore.Net (principal accessor, policy
  evaluator bridge, IL3050 if applicable, Validation/UnitOfWork orders by name), AotProbe (coverage); build the
  solution at the merge-base and at HEAD and add a row per new error location.
- [ ] Commit "Document the System.Handlers review".

### Task 12: Final verification

- [ ] 0-warning builds (System.Handlers, System.Generators); all tests (Handlers, Generators).
- [ ] Public-API diff baseline (`APIBASE`) → HEAD: only documented changes.
- [ ] Native AOT probe (scratch, spec 5.2): publish 0 IL warnings; run OK.
- [ ] Final whole-branch review (most capable model), one fix pass, then finishing-a-development-branch.
