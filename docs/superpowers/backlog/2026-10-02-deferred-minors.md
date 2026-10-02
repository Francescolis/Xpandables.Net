# Deferred minors of the early reviews — inventory and batches

Every minor the reviews deferred (18 ledgers, 144 lines, 118 rows after deduplication) was classified against
master 8c78b76e on 2026-10-02. 57 rows are open. The owner ruled that every open item is fixed, in five batches,
each on its own branch with TDD and one final review.

## Owner decisions (2026-10-02)

| Item | Decision |
|---|---|
| AP13 | `PagedOperators.Wrap` owns the source only, not the operator's result iterator. |
| AP14 | A sequence without a pagination factory reports its total only (`PageSize` 0, `CurrentPage` 0). |
| H6 | `AddX{Assembly}Handlers` registers user behaviors idempotently (`TryAddEnumerable`). |
| NR2 | `OptionalJsonConverters.Register<T>` becomes visible (no `EditorBrowsable(Never)`). |
| N3 | Document the ABA case in `StateContext`, and test that `CanTransitionTo` = false runs nothing; no version stamp. |
| N13 | The generated file suppresses the diagnostic IDs of `[Experimental]` and `Obsolete(DiagnosticId)` cached types. |
| N14a | No transitive discovery: documented design, closed. |
| E1-8 | Report a diagnostic on an assembly-name collision; generated names are not changed. |
| E2b-4 | Detect SQL Server SNAPSHOT update-conflict error 3960. |
| E2d-2 | Won't fix. |
| D3b#8c | The thread-static test counter stays. |
| X1 | The UTF-8 BOM is removed from the csproj files that carry one. |

## Batches

| Batch | Scope | Status |
|---|---|---|
| 1 | System.AsyncPaged: AP1b–d, AP2, AP6a/b, AP8, AP10–AP15, AP18, AP21, AP23; X1 for every csproj | Done on `review/deferred-minors-asyncpaged` |
| 2 | System.Generators: AP9, AP16, AP19, AP20, N10–N15, NR5, H1, H2, H5, HR2, HR4, E1-3, E1-6, E1-8 | Done on `review/deferred-minors-generators` |
| 3 | System.Net: N1–N7b, N9b/c, N16b, N17, N18, N20, NR1–NR4, NR6a | Done on `review/deferred-minors-net` |
| 4 | System.Handlers: H6, H7, HR1, HR3 | Done on `review/deferred-minors-handlers` |
| 5 | System.Events: E1-2, E1-4, E1-5, E2b-4, and the batch-4 review's M8 (`AddXEventConsumer` with a factory) | Done on `review/deferred-minors-events` |

Batch 1 notes:

- AP15: the windowed extremum's own index has no test, since a test would need 2^31 items. The final review found
  that the shared `AsyncPagedEnumerator` index overflowed first; that one is fixed and tested.
- AP12 and AP18 add coverage over existing behaviour, so those tests passed when written. The final review found that
  AP18's synchronous-dispose test hid a leak of an `IAsyncDisposable`-only inner sequence; it is fixed.
- X1: the inventory listed 6 csproj files; 15 carried a BOM. All 15 are fixed here, and `.editorconfig` now gives
  project files `charset = utf-8`, since its `[*]` rule (`utf-8-bom`) would add the BOM back.

Batch 2 notes:

- AP9: the paged-operator diagnostics now carry their descriptor (the shared `DiagnosticInfo`), so the id switch and its
  untested arm are gone; the existing XPG001–XPG004 tests cover them.
- AP16, N10 (contract types once per compilation) and N14b (accessibility checked once) change no output: no test.
- N10's empty catch in the test references (kept by ruling D3) is removed: a missing assembly now fails the test.
- Beyond the inventory: `[Experimental]` services and routes, and the handler generator's `new()` constraint over a
  request with required members (the same cause as E1-6), broke the generated code; both are fixed and tested.
- Final review (1 Important, 14 Minor, all fixed): `[Obsolete]` (warning form) and `[Experimental]` handlers, behaviors,
  events, consumers, validators and validated types are registered with the ids they raise disabled in the generated
  file (the N13 rule, now everywhere); the error form (CS0619) is reported and not registered. An `[Experimental]`
  service or route is registered the same way (the first pass had skipped it); `[Obsolete]` services keep their earlier
  rule (reported, not registered). Constraint checks cover non-nullable type constraints and `unmanaged`; XEC001, XSR001
  and XSR002 name types nested in a generic type; every generated file is CRLF; the service, data-repository and
  compiled-query steps are tracked and cached; XGN001 skips extern aliases.

Batch 3 notes:

- N1: the exception filters were not redundant for the analyzers (they kept CA1031 quiet); they are replaced by an
  explicit, justified suppression. N2, N5 and N20 are covered by one whitespace-only commit over the whole library and
  its tests (28 files).
- N5: `AreEqual(default, …)` returns `false`, now without deriving a key.
- Final review (8 Minor): structural `CompareTo(null)` and `Equals` of two empties aligned with `CompareTo(T?)` and
  record equality; the converter message handles arrays, nullable values and types nested in a generic type; the
  concurrent-enumeration test reports the reader's own failure and always stops it; `GenerateSalt` catches its
  exception directly. Asynchronous argument validation (the batch-2 N12 class): the owner chose to fix it here; the 24
  asynchronous public methods throw `ArgumentNullException` at the call (each validates, then returns the task of a
  private `…CoreAsync` holding the original body).

Batch 4 notes:

- H6: the nine behavior registrations use `TryAddEnumerable`; tested by direct double calls and by a double call of
  the generated `AddX{Assembly}Handlers`.
- H7: the request pipelines call the shared `RunPreBehaviorsAsync` (not ruled a deliberate inline); no test, the
  pipeline tests cover the order.
- Final review (1 Important, 8 Minor): the Important was the H6 remarks pasted onto an exception-handler registration;
  fixed with the docs, the generated method's summary, MIGRATION and the test. M8 (the factory overload of
  `AddXEventConsumer` still adds a second descriptor) belongs to System.Events: added to batch 5.

Batch 5 notes:

- E2b-4: SqlClient sets no `SqlState`; its `SqlException` writes the server's error number into
  `Data["HelpLink.EvtID"]` (with `Data["HelpLink.EvtSrc"]` = `"MSSQLServer"`, checked in SqlClient's source), read without
  any reference to SqlClient or reflection. Besides 3960 (the owner's decision), the unique index's 2601 counts for the
  event store and the primary key's 2627 for the inbox (an event's 2627 is a duplicate event id, not a race). The final
  review found the first fix inert inside a transaction (SQL Server rolls the transaction back on 3960, so the savepoint
  rollback failed) and too broad at READ COMMITTED: the codes now count only under a snapshot (SNAPSHOT, REPEATABLE READ,
  SERIALIZABLE) or when the transaction was rolled back, `ActualVersion` became `long?`, and the inbox reports
  `PROCESSING`. Tested over SQLite and against real SQL Server 2022 and PostgreSQL containers.
- E1-2: the rollback failure is logged (the store's logger), the append's failure rethrown.
- E1-5: `AddXEventConsumer` with a factory replaces the same consumer's earlier registration (generated or not); a factory
  typed as the interface or an abstract class is always added.

## Inventory (master 8c78b76e, read-only)

I classified every "minor (deferred)" / "deferred minor" line in the 18 ledgers. That is 144 lines. One of them (D3c line 64) is a ruling about keeping the workspace, not a minor, so 143 remain. Many lines bundle several sub-points, and some repeat across ledgers (Task line plus Final line, AsyncPaged re-review plus Handlers re-review). After deduplication there are **118 rows** below. Each row is classified by sub-point where the parts differ.

The two System.Data backlog files say System.Data is closed, and the code agrees with one exception (Data-D3b#8 below). The backlog files have no other open item: d3d is closed by D4, E2 is closed by E2a–E2d plus the post-commit hook, and Rests R2 is closed.

Effort: S means under an hour, M means a few hours. **[OWNER]** marks an item that needs an owner decision (behavior change, public API, overturning an earlier ruling).

---

### 1. Tables

### System.AsyncPaged (runtime, docs, tests)

| # | Ledger | Minor | Status | Evidence | Fix / effort |
|---|---|---|---|---|---|
| AP1 | AP T1 | (a) exceptions from the sync Release not observed; (b) no test for a factory that honours cancel during DisposeAsync; (c) no test for join-while-pending then fault; (d) concurrent-callers test does not force overlap | (a) FIXED; (b–d) OPEN | (a) `AsyncPagedEnumerable.cs:605-616` marks the task observed (`_ = owned.Task.Exception`), test `Dispose_BackgroundReleaseFailureNobodyJoins_IsNotReportedAsUnobserved`. (b) `AsyncPagedStateTests.cs:130-162`: the only factory ignores the token. (d) `:29-43`: Task.Run with no barrier | Add 2 tests and a barrier. S |
| AP2 | AP T2 | Remarks say the count is "called once" | OPEN | `AsyncPagedEnumerableFactory.cs:83`. Also `:112` says the factory is "invoked once", but `Core.GetStateAsync` (`AsyncPagedEnumerable.cs:252-268`) and `Source.GetInnerAsync` retry after a failure | Change to "once per successful attempt". S |
| AP3 | AP T3 | Helper parameter named `beforeName` while callers say `beforeToken` | OBSOLETE | The parser was replaced by `PagedJsonParser` (ed1dc5b4, port of 99f1a3e3). Neither identifier exists any more | — |
| AP4 | AP T5 | Depth check weakens the rewind tests; nested-only pagination scanned to the end; `PaginationFactory` consumes items | OBSOLETE | `PaginationFactory`/`ItemsIterator` are gone. `PagedJsonParser` (`JsonDeserializerExtensions.cs:235`) queues items instead of consuming them. Reading to the end when there is no root pagination is inherent | — |
| AP5 | AP T5 | Factory enumerable's Dispose leaks while `_inner` initialises, and disposes the lock under a waiter | FIXED | f971e5af. The lock is never disposed and a late inner is disposed (`AsyncPagedEnumerable.cs:680-725`). Test `DisposedDuringFirstUse_WaitersFail_AndTheLateSequenceIsDisposed` | — |
| AP6 | AP T6 | (a) stale BeginDisposal remark; (b) Dispose remark nit; (c) sync Release never disposes an IAsyncDisposable-only source; (d) two GC-based tests are best-effort | (a,b) OPEN; (c) FIXED; (d) accept | (a) `:296-301` says every caller joins, but a `Dispose()` joiner returns at once (`:440-444`). (b) `:152-156` does not say the release runs inline and may throw when nothing is in flight. (c) `StartRelease` prefers IAsyncDisposable (`:543-556`) | Doc edits. S |
| AP7 | AP T9 | Async-key ThenBy untested | FIXED | `OrderedAsyncPagedEnumerableTests.cs:155-211` | — |
| AP8 | AP T10 + Final | NotSupportedException says "ThenBy" on the ThenByDescending path | OPEN | `System.Linq/OrderingExtensions.cs:235-236` | Pass the operator name. S |
| AP10 | AP T16 + Final | Stray blank line before the class's closing brace | OPEN | `System.Linq/PaginationExtensions.cs:91` | S |
| AP11 | AP Final | Mixed indentation in the tests | OPEN | Tabs and spaces mixed within `FactoryTests.cs`, `JsonExtensionsTests.cs`, `PaginationExtensionsTests.cs`, `MaterializationExtensionsTests.cs`, `ProjectionExtensionsTests.cs`, `QueryPaginationNormalizerTests.cs` | Normalise. S |
| AP12 | AP T17 + Final | B19 null test covers 5 of 13 SelectMany shapes | OPEN | `AlignedSelectManyOperatorTests.cs:28-42` | Add the shapes. S |
| AP13 | AP Final | `Wrap` disposes the BCL iterator `result` (DisposeAsync during MoveNextAsync throws) | OPEN | `System.Linq/PagedOperators.cs:41-55`: `result` is the Core source and is released | Own only `source`, or document. S **[OWNER: disposal semantics]** |
| AP14 | AP Final | Factory-less pagination reports PageSize = count, CurrentPage = 1 | OPEN | `AsyncPagedEnumerable.cs:170-171` | Decide the values (for example total only). S **[OWNER: observable values]** |
| AP15 | AP Final | `int` index in WindowedMin/Max overflows after int.MaxValue items | OPEN | `System.Linq/WindowingExtensions.cs:473,477`. `CheckForOverflowUnderflow` is true (csproj:65), so it throws OverflowException | Use `long` for the index and the `indices` array. S |
| AP18 | AP re-review | `ConcurrentFirstUse_OneFactoryCall` factory completes synchronously; sync Dispose of an initialised factory enumerable untested | OPEN | `FactoryViewTests.cs:71-80`. The only sync Dispose test (`:110`) runs before the inner exists | Gated async factory test plus a sync-dispose test. S |
| AP21 | AP re-review #24 = Handlers re-review #21 | ObjectDisposedException names the private nested `Source` type | OPEN | `AsyncPagedEnumerable.cs:694,703,713` (`ThrowIf(…, this)` inside `Source`) | Use `ThrowIf(bool, typeof(AsyncPagedFactoryEnumerable<T>))`. S |
| AP23 | Handlers re-review #22 | `Create(factory, strategy)` doc says the default is None; the signature defaults to Manual | OPEN | `AsyncPagedEnumerableFactory.cs:118` vs `:122` | S |

AP T14 also had "Minors (deferred)" (capital M, so it is outside the counts): the drift-test message and `Metadata()!`. The drift test is deleted, so it is OBSOLETE.

### System.Net

| # | Ledger | Minor | Status | Evidence | Fix / effort |
|---|---|---|---|---|---|
| N1 | Net T1 | Redundant `when (exception is not ResultException)` in the Try overloads | OPEN | `Results/ResultExtensions.cs:163,190,234,267` | Drop the filters. S |
| N2 | Net T2 | `ElementCollectionEqualityTests.cs` has no final newline | OPEN | The file ends `}` with no newline | S |
| N3 | Net T6 | ABA not detected; no test that CanTransitionTo=false runs nothing | OPEN | `States/StateContext.cs:100-106` is a reference CAS. `StateContextTests` has 3 tests, none for this. Events' `RejectingContext` only tests the initial state | Test S. ABA: document or add a version stamp, M **[OWNER]** |
| N4 | Net T6 | Remarks omit that ExitStateContext can run for a race loser | OPEN | `StateContext.cs:29-32` lists the pre-swap callbacks without `ExitStateContext` (`:100`) | S |
| N5 | Net T7 | Test file indented with spaces (mixed); length-mismatch and `default(EncryptedValue)` AreEqual cases untested | OPEN | `TextCryptographyTests.cs` (79 space lines, 16 tab lines); AreEqual tests at `:53-79` | S |
| N6 | Net T8 | A retry after a throwing Dispose(true) is a silent no-op (undocumented); concurrency tests weak | OPEN | `Disposable.cs:62-71` sets the flag before `Dispose(true)`; remarks `:49-59` say nothing. Same in `DisposableAsync.cs`. `DisposableTests` | Document, harden tests. S |
| N7 | Net T15 | (a) README said 401 for UnauthorizedAccessException; (b) BREAKING "every other code" Before column elides the 411/413/414/416 types | (a) FIXED; (b) OPEN | (a) `README.md:221` says 403. (b) `BREAKING-CHANGES.md:138` "..." | S |
| N8 | Net T16, T22, T23 | xUnit2013 warnings | FIXED | Fixed in the final wave (Assert.Single); no `Assert.Equal(1, x.Count)` left | — |
| N9 | Net T16 | (a) ElementEntry Read does not Skip unknown values; (b) Equals allocates a dictionary even when empty; (c) concurrent-enumeration test may not overlap; no cross-Merge deadlock test | (a) FIXED; (b,c) OPEN | (a) `ElementEntryJsonSerialization.cs` calls `reader.Skip()`. (b) `Collections/ElementCollection.cs:577-588`. (c) `ElementCollectionTests.cs`. Merge snapshots before locking (`:508-521`), so the deadlock-freedom is by construction and untested | Early return; tests. S |
| N16 | Net T23 | (a) `s_isDevelopment` fixed at type init; (b) Merge-equivalence test is tautological | (a) OBSOLETE; (b) OPEN | (a) 94eee3a4: System.Net reads no environment variable. (b) `ResultTests.cs:1015` vs `Result.cs:173` (`Merge(o) => Merge(o, Concat)`) | Drop the line. S |
| N17 | Net T24 | No test that the unwrap is explicit; duplicated empty-ordering ternary; empty enumeration allocates an iterator; structural branches untested; `OptionalOperators.cs` has no final newline | OPEN (structural mostly covered) | `Optionals/Optional.Comparison.cs:28-35` and `:51-57`; `Optional.cs:99-105` (yield); `OptionalTests.cs:87-104` leaves the `T`-on-empty and `_ => -1` arms; `OptionalOperators.cs` ends with no newline | S |
| N18 | Net T26 | No async-flow tests for AsyncLocalScope | OPEN | `AsyncLocalScopeTests.cs`: 5 synchronous tests | S |
| N20 | Net T28 | `OptionalJsonSerialization.cs` indented with 4 spaces | OPEN | 25 space lines, 0 tab lines, no final newline. `OptionalOperators.cs` and `OptionalJsonConverterFactory.cs` are also space-indented | S |
| N21 | Net Final | (a) DOTNET_ENVIRONMENT checked before ASPNETCORE_ENVIRONMENT; (b) ElementEntryContext declares `[JsonSerializable(ElementEntryJsonConverterFactory)]` | (a) OBSOLETE; (b) FIXED | (a) No environment-variable reading (A2 ruling: IWebHostEnvironment only). (b) `Collections/ElementEntry.cs:106-112` | — |
| NR1 | Net gen re-review | Removing that `[JsonSerializable]` deleted a generated property; not in BREAKING-CHANGES | OPEN | Only `CHANGELOG.md:100` mentions it | S |
| NR2 | Net gen re-review | `OptionalJsonConverters.Register<T>` is `[EditorBrowsable(Never)]` although it is the documented fix | OPEN | `Optionals/OptionalJsonConverters.cs:40` | S **[OWNER: public API visibility]** |
| NR3 | Net gen re-review | Message uses `FullName`/`Name` (`List\`1`) | OPEN | `Optionals/OptionalJsonConverterFactory.cs:73-75` | Format generic names. S |
| NR4 | Net gen re-review | `Register_Twice_KeepsTheFirst` cannot observe "first"; ResultJsonContext doc suggests extending the partial across assemblies | OPEN | `OptionalJsonConvertersTests.cs:47-53`; `Results/ResultJsonContext.cs:34-37` | S |
| NR6a | Net gen re-review | README double blank line | OPEN | `System.Net/README.md:69-70` | S |

### System.Handlers

| # | Ledger | Minor | Status | Evidence | Fix / effort |
|---|---|---|---|---|---|
| H3 | Handlers Final | Legacy shim class names collide (CS0436) | OBSOLETE | Shims removed in 307a801c | — |
| H4 | Handlers Final | Open and closed built-in registrations stack | OBSOLETE | The open parameterless built-ins were removed in the generators re-review. Only the closed `AddX*Behavior<…>` remain (`DependencyInjection/HandlerServiceCollectionExtensions.cs:311-398`, via AddBuiltIn) | — |
| H6 | Handlers Final | User behaviors are registered with Add, so a second `AddX{Asm}Handlers` call doubles them | OPEN | `HandlerServiceCollectionExtensions.cs:164,182,198,214,231` and the stream variants (`AddScoped`). Scanning is gone; a double call still doubles | TryAddEnumerable. S **[OWNER: behavior change]** |
| H7 | Handlers Final | RunPreBehaviorsAsync used only by stream/paged; request pipelines inline the loop | OPEN | `RequestPipelineCache.cs:63-66,148-151` vs `PipelineServices.cs:70-80` | Use the helper, or rule it a deliberate inline. S |
| H8 | Handlers Final | Doc wording on when stream authorization throws | FIXED | `AuthorizationBehavior.cs:278-283` | — |
| HR1 | Handlers gen re-review | Docs say the paged policy is evaluated on first use; since H1 a denied check is re-evaluated on each use | OPEN | `AuthorizationBehavior.cs:343-347`; `System.Handlers/README.md:155-157` | S |
| HR3 | Handlers gen re-review | CHANGELOG presents the Xpandables.Generators dependency as new (Xpandables.Net already flowed it) | OPEN | `CHANGELOG.md:380` | One clause. S |

### System.Generators (generator code and tests; owning library in brackets)

| # | Ledger | Minor | Status | Evidence | Fix / effort |
|---|---|---|---|---|---|
| AP9 | AP T13 + Final | `Descriptor` unknown-ID throw arm untested [AsyncPaged] | OPEN | `PagedOperatorGenerator.Diagnostics.cs:55-62` | Carry the descriptor in the model, or test. S |
| AP16 | AP Final | Cancellation checked only in the BCL loop of the parser | OPEN | `PagedOperatorGenerator.Parser.cs:179` only; loops at `:228-297` unchecked | S |
| AP17 | AP Final | Unused usings in generator tests | FIXED | Every using in `PagedOperatorGeneratorTests.cs` is now used (for example `Encoding.UTF8` `:609`, `AnalyzerFileReference` `:633`) | — |
| AP19 | AP re-review | `GeneratedPagedOperators_CompileWithTheSources` only asserts a non-empty output | OPEN | `PagedOperatorGeneratorTests.cs:588` | Assert the 10 hint names. S |
| AP20 | AP re-review | Plan step of PagedOperatorGenerator has no tracking name | OPEN | `PagedOperatorGenerator.cs:58-61` | S |
| N10 | Net T19 + ruling D3 | Mixed line endings in generated text; KnownTypes rebuilt per candidate; empty catch in test GetReferences; no tests for struct, protected ctor, nested-in-generic or record [Net] | OPEN | `ServiceRegistrationGenerator.cs:528-745` (raw literals plus AppendLine); `:103` (new KnownTypes per declaration); `ServiceRegistrationGeneratorTests.cs:1372`; no such IAddService tests | Normalise newlines; KnownTypes via CompilationProvider; tests. M. The empty catch was kept by ruling D3 **[OWNER: close?]** |
| N11 | Net T19 | (a) XSR001 wording wrong for [Obsolete] types; (b) no test for an obsolete containing type or warning-form Obsolete; (c) location-less XSR001 for referenced assemblies | (a,b) OPEN; (c) FIXED (documented) | (a) Message `:42-48` ("no accessible parameterless constructor") is used for obsolete types (`:282-286`). (b) The only test is error-form on the type itself (`Tests:469-492`). (c) `:446-453` | S |
| N12 | Net T20 | Pipeline kind filter untested; ThrowIfNull inside an async method; no cancellation check between services | OPEN | Test `:538-566` uses Contains only; generated `UseXServicesGeneratedAsync` (`:637-648`) | S |
| N13 | Net T21 | Obsolete with DiagnosticId / [Experimental] cache types not suppressed by the pragma; escaping test would pass if the type were skipped | OPEN | `:724` suppresses only CS0612/CS0618; `Tests:847-861` only AssertCompiles | S–M **[OWNER: skip with a diagnostic or suppress by ID]** |
| N14 | Net T22 | (a) No transitive qualification (documented); (b) accessibility checked twice | (a) OPEN by design; (b) OPEN | (a) `:446-450`. (b) `DiscoverType :510` and `Classify :157` | (b) S; (a) M **[OWNER: feature]** |
| N15 | Net T22 | PE-variant test asserts a subset | OPEN | `Tests:1047-1110` (Contains only) | S |
| NR5 | Net gen re-review | RegisterImplementationSourceOutput for the never-referenced registration file [Net] | OPEN | `OptionalJsonConverterGenerator.cs:50` uses RegisterSourceOutput | S |
| H1 | Handlers Final | `Head()` does not escape keyword-named generic behaviors (`@struct<,>`) | OPEN | `HandlerSourceGenerator.Parser.cs:488-493` uses raw `type.Name` | Reuse `Identifiers.Member` (`Shared/Identifiers.cs:82`). S |
| H2 | Handlers Final | `int?` satisfies `struct`; `notnull` ignored | OPEN | `Parser.cs:385` (IsValueType is true for Nullable), `:416-417` (no NotNull in the model); `Emitter.cs:222-224` | S |
| H5 | Handlers Final | Types nested in generic types skipped without XHG001 | OPEN | `Parser.cs:60` | Report XHG001. S |
| HR2 | Handlers gen re-review | csproj comment names the removed AddXRequestHandlers | OPEN | `System.Generators.csproj:55-61` | S |
| HR4 | Handlers gen re-review | Generated-registration test asserts containment, not the exact set | OPEN | `HandlerSourceGeneratorTests.cs:787` | S |
| E1-3 | Events E1 | EventConsumerRegistrationGenerator has no incremental caching test | OPEN | No Cached/Unchanged assertion in `EventConsumerRegistrationGeneratorTests.cs` | S |
| E1-6 | Events E1 | Constraints matched by display string miss ones that mention T (`IEquatable<T>`); `new()` over an event with required members gives CS9040 | OPEN | `EventConsumerRegistrationGenerator.cs:166`; `:134` and `:272` ignore required members | M |
| E1-8 | Events E1 | `Identifiers.Assembly` maps My.App / MyApp / My-App to one identifier (shared by all generators) | OPEN | `Shared/Identifiers.cs:48-66` | Collision diagnostic or naming change. M **[OWNER: generated public names]** |

### System.Data (D1–D4 and the post-commit hook)

| # | Ledger | Minor | Status | Evidence |
|---|---|---|---|---|
| D1-95 | D1 | Nullable enum name vs NULL | FIXED (opt-in) | `NullSemantics.cs:20-35` (D3b; CSharp mode treats NULL as ""). Relational stays the default by owner ruling |
| D1-96 | D1 | Paged total cached as "unknown" | FIXED | D4 Task 7 (c8f713fe..deb089f8) and final M-d |
| D1-97 | D1 | A throwing RollbackAsync in batch insert replaces the original exception | FIXED | `DataRepository.cs:650-683` RollbackKeepingTheFailureAsync (58a0aaae) |
| D1-98 | D1 | `.Where<B>().Where<A,B>()` order-dependent | FIXED | `DataQuery.cs:1016-1083` (271f3da4: widest shape, parameters mapped by type) |
| D1-99 | D1 | A DataSqlBuilderBase subclass's BuildSelect override is bypassed | OBSOLETE | DataSqlBuilderBase is gone; DataSqlBuilder has no virtual or protected member (`DataSqlBuilder.cs:37-45`) |
| D1-100 | D1 | An interceptor's OCE traced as an error | FIXED | `DataCommandInterceptorChain.cs:113-126` (da9f8b3e): Debug log; without a logger, a Trace warning |
| D1-101 | D1 | Container coverage gaps; AOT probe has no reference slot | FIXED | D4 Task 9 (ac843992) and Task 10 (compiled string slot) |
| D2 M1, M3–M9 | D2 | Savepoint in TransactionScope, flat interceptor telemetry, HasActiveTransaction, participant rollback, rollback-only message, reader spans, listener throw, savepoint name length | FIXED | D4 Tasks 5–6 (18e0fb51..c8f713fe), for example `DataConnectionScope.cs:162,227,248,278`, dialect `MaxSavepointNameLength` |
| D2 M12, M13 | D2 | Docs | FIXED | `DataConnectionFactory.cs:113-114`; D2 spec `:95` |
| D3a ×9 | D3a | Per-row TryGet, shape cache, generator gating, duplicate columns, version-increment doc, generator edges, slot nullability, TData in the cache key, spec wording | FIXED | D3c (54719d9d, 1bdda3fc, 6a8b04bc), for example `DataSqlMapper.cs:213-223`, `SelectorCompiler.cs:41-47`, README `:369`, `:487-489`. Slot nullability in D3b |
| D3b #4–#7 | D3b | Quadratic discard, Oracle '' in sets, dialect API edges, SQL Server Take | FIXED | 885c45dc, f82d467c; `SqlFragment.cs:37`, `SqlValueSet.cs:63`, `SqlWriter.cs:55`, `SqlServerDialect.cs:59-82` |
| D3b #8 | D3b | (a) ARCHITECTURE wording; (b) unused constructor; (c) test-only thread-static counter on the write path | (a,b) FIXED; (c) OPEN | (a) `ARCHITECTURE.md:358`. (c) `SqlWriter.cs:35-39,87,97,354`: `_appendedCharacters` and `_discardVisits` are written on every append. D3c §3.7 kept them as the linearity pin. Fix: S **[OWNER: confirm or remove]** |
| D3c ×8 | D3c | Probe race, cross-assembly DataValue, mixed operators, read-back telemetry, Oracle '' value, TVP lookup, docs, XDR006 location | FIXED | D4 Task 8 (deb089f8..ecab2b01) and Task 6. For example `DataValues.cs:112-115`, `IDataRepository.cs:197,217,249` |
| D4 M-a…M-i (7) | D4 | — | FIXED | Ledger "Final (owner: fix every minor)", merged in bb74a62b |
| PC ×3 | post-commit hook | ObjectDisposedException, callbacks skipped, test gaps | FIXED | Ledger "Minors fixed: M1/M2/M3" (82d9c893) |

### System.Events

| # | Ledger | Minor | Status | Evidence | Fix / effort |
|---|---|---|---|---|---|
| E1-1 | E1 | Pending row marked Fixed although MarkEventsAsCommitted runs before the outer commit | OBSOLETE | `pending-adjustments.md` is empty; post-commit hook done. Marking at once is documented design (`Domain/AggregateStore.cs:199-203`) | — |
| E1-2 | E1 | A failing rollback after a failed commit replaces the original exception | OPEN | `AggregateStore.cs:192-197`: RollbackAsync unguarded in the catch. E2a ruled it "pre-existing" and never fixed it | Same pattern as `DataRepository.RollbackKeepingTheFailureAsync`. S |
| E1-4 | E1 | README/MIGRATION samples miss `using System.Events.Generated;` | OPEN | `MIGRATION.md:159`; `System.Events/README.md:75` | S |
| E1-5 | E1 | Non-sealed consumer hierarchies now register both classes (undocumented) | OPEN | `BREAKING-CHANGES.md:911-914` silent | S |
| E1-7 | E1 | Consumer registered by the generator and by hand runs twice | FIXED | f8d66369, `DependencyInjection/IEventExtensions.cs:482-485` TryAddEnumerable (the factory overload must stay Add) | — |
| E2a ×6 | E2a | Post-commit steps in the try; soft-deleted id reuse; BusinessVersion from snapshot; GetWrappers cache; inbox race; scopes per wrapper | FIXED | 55666e2c, 2acc8c6f, 096bcdb9, `IEventConsumerRegistry.cs:219-240`, 73256525 (`InboxStore.cs:299`), 72d4b675 / 84ca2088 | — |
| E2b-1,2,3,5,6 | E2b | CountParked, "parked" log, ClaimLease validation, SUSPENDED on 0 rows, savepoint loses the DbException | FIXED | `OutboxStore.cs:318-328`, 8147e2f5, `SchedulerOptions.cs:67-72`, 0f2a0114 (InboxStore, SavepointInsert) | — |
| E2b-4 | E2b | Lost-race detection relies on READ COMMITTED | Partly fixed | PostgreSQL fixed: `Data/EventStore.cs:146-148` (23505/40001) plus an integration test. **OPEN for SQL Server SNAPSHOT**: the re-read sees the snapshot and SqlClient sets no SqlState | M **[OWNER: approach]** |
| E2c ×8 | E2c | Breaker, public FailMatchedAsync, composite order and BREAKING, double dispose, Parallel.ForEachAsync escape, publisher O(n), MIGRATION order, half-open | FIXED | c7e59460, 06957855 (method gone), d4ae4536 + `BREAKING-CHANGES.md:1418-1419`, `IEventExtensions.cs:644` (documented), b27e3f65, 7df7cf45 | — |
| E2d-1 | E2d | Unused DI scope for DI-free publishes | FIXED | 84ca2088 | — |
| E2d-2 | E2d | O(1) duplicate check degrades for non-capturing lambdas of one class | OPEN, ruled "keep" | E2d ledger ruling: telling them apart needs `Delegate.Method` (reflection). Still correct | **[OWNER: close as won't-fix]** |

### Others (cross-cutting)

| # | Ledger | Minor | Status | Evidence | Fix / effort |
|---|---|---|---|---|---|
| X1 (AP22, NR6b, E1-9) | AP re-review, Net gen re-review, E1 | UTF-8 BOM added to csproj files | OPEN | `System.AsyncPaged.csproj`, `System.Net.csproj`, `System.Net.Tests.csproj`, `System.Events.csproj`, `System.Events.Tests.csproj`, `System.Generators.Tests.csproj` start with EF BB BF. Data and Handlers csproj do not | S **[OWNER: convention]** |
| N19 | Net T27 | pending-adjustments lacks an AotProbe note | OBSOLETE | The table is empty since 2026-10-02 | — |

---

### 2. Summary

**Counts by row** (a row with any open part counts as OPEN):

| Library | OPEN | FIXED | OBSOLETE |
|---|---|---|---|
| System.AsyncPaged | 12 | 2 | 2 |
| System.Net | 17 | 2 | 0 |
| System.Handlers | 4 | 1 | 2 |
| System.Generators | 16 | 1 | 0 |
| System.Data | 1 (partial) | 47 | 1 |
| System.Events | 6 (incl. 1 partial, 1 ruled) | 8 + 6 + 5 + 8 + 1 = 28 | 1 |
| Others | 1 | 0 | 1 |

Total: 118 rows; **57 open**, 81 fully fixed, 7 obsolete. The open count counts each part fixed in some rows (AP1, AP6, N7, N9, N11, N16, D3b#8, E2b-4); FIXED counts every fixed row or part, so the counts add up to more than 118. The memory note is right for System.Data: only the D3b test counter remains. The early reviews (Net, AsyncPaged, Handlers) and E1 hold almost all the open work.

**Fix batches for the open items** (most are S):

1. **AsyncPaged runtime and docs:** AP2, AP6a/b, AP8, AP13\*, AP14\*, AP15, AP21, AP23, plus tests and cosmetics AP1b–d, AP10, AP11, AP12, AP18. About half a day.
2. **Generators hygiene:**
   - PagedOperator: AP9, AP16, AP19, AP20.
   - ServiceRegistration: N10 (M), N11a/b, N12, N13\*, N14b, N15.
   - Optional: NR5.
   - Handler: H1, H2, H5, HR4.
   - EventConsumer: E1-3, E1-6 (M).
   - csproj comment: HR2.

   About a day.
3. **System.Net:** N1, N2, N3\* (test now, ABA decision), N4, N5, N6, N7b, N9b/c, N16b, N17, N18, N20, NR1, NR2\*, NR3, NR4, NR6a. About half a day.
4. **System.Handlers:** H6\*, H7, HR1, HR3. One to two hours.
5. **System.Events:** E1-2 (real bug-class: a rollback failure masks the cause), E1-4, E1-5, E2b-4\* (SQL Server SNAPSHOT, M). About half a day.
6. **Owner rulings to confirm or close (no code if confirmed):** E2d-2 (delegate hash), D3b#8c (thread-static counter), N10 empty catch (ruling D3), N14a (transitive discovery), E1-8 (identifier collisions), X1 (csproj BOM convention).

\* marks an item that needs an owner decision:
- **Behavior change:** AP13 (Wrap disposal), AP14 (factory-less pagination values), H6 (behaviors idempotent), E2b-4 (how to detect a lost race under SNAPSHOT).
- **Public API or generated names:** NR2 (`Register<T>` visibility), E1-8 (generated `AddX{Assembly}…` names).
- **Design choice:** N3 (ABA), N13 (skip or suppress [Experimental]/DiagnosticId types), N14a (transitive scan).

### 3. Not classified

Nothing is left unclassified. Three items are judgement calls rather than defects:
- AP6d ("GC-based tests are best-effort") has nothing to fix; I marked it accept.
- AP1d and N9c ("test may not overlap") are test-strength notes; I marked them OPEN as low-value test hardening.
- E2b-4 is split between fixed (PostgreSQL) and open (SQL Server SNAPSHOT). I inferred that SQL Server sets no SqlState from SqlClient's behaviour; no test proves it either way.

No files were modified.
