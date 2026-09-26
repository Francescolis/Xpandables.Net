# System.AsyncPaged (Xpandables.AsyncPaged) review — design

Date: 2026-09-25 · Branch: `review/system-asyncpaged` · Target version: **10.1.0** (System.AsyncPaged, same release
as Xpandables.Net; System.Generators is already 10.1.0)

## Goal

Second library of the library-by-library modernization program. Make the paged LINQ surface of
`Xpandables.AsyncPaged` (public NuGet, net10.0) match `System.Linq.AsyncEnumerable` (.NET 10) in signature and
behaviour, produce every pure pass-through overload with a source generator run from a test (never by a consumer's
compiler), close the four missing ordering overloads, make derived sequences forward disposal, and fix the
correctness bugs found in the core type, the JSON reader/writer and the windowing operators. Nothing public is
deleted: improvements are preferred to removal.

This document is self-contained. It embeds the verified analysis (Roslyn probe of the 10.0.10 and 10.0.12 ref packs,
differential harness of 165 cases, ilspy decompilation of the BCL) that was produced in a temporary scratchpad.

## Ground rules (agreed)

- Breaking changes are allowed. Every one is documented in `BREAKING-CHANGES.md` `## 10.1.0` (Before/After,
  **Why**, **Migration**) and in `MIGRATION.md`. Binary compatibility of existing members is kept: no member is
  removed, no declaring type or return type of an existing member changes.
- Public NuGet: "no consumer in the repo" is never a reason to remove or neglect an API.
- A change is not held back because it breaks another library of the repo (System.Data, System.Handlers,
  System.Rests, AspNetCore.AsyncPaged, AotProbe). The breakage is recorded in
  `docs/superpowers/pending-adjustments.md` and fixed during that library's own review, never here.
- **Hard rule:** `System.Generators` is never referenced by a library of the solution; only by developers and test
  projects. The paged-operator generator is therefore not registered with `[Generator]` and does not run in any
  build; a test runs it (Lot 4).
- "Green" means: `System.AsyncPaged`, `System.AsyncPaged.Tests`, `System.Generators`, `System.Generators.Tests`
  build in Release with zero warnings and all their tests pass. The solution-wide CI may stay red until the pending
  adjustments are done.
- Order of work: (1) commit the public-API snapshot of the current code as the baseline (Testing); (2) Lot 1;
  (3) Lot 2; (4) Lot 4 infrastructure with the `Wrap` helper; (5) Lot 3, operator family by operator family, each
  with its pinning tests; (6) Lot 5; (7) Lot 6. Green after every commit.
- Skills used during execution: dotnet-skills `csharp-api-design` (Lots 3, 5), `csharp-concurrency-patterns`
  (Lot 1), `csharp-type-design-performance` (Lots 1, 5), `serialization` (Lot 2), the
  `roslyn-incremental-generator-specialist` agent (Lot 4); the dotnet-claude-kit `code-reviewer` agent per lot;
  `code-simplifier` and `ponytail-review` on the final diff.

## Definition of done

1. `dotnet build System.AsyncPaged -c Release` and `dotnet build System.Generators -c Release`: 0 warnings.
2. `dotnet test System.AsyncPaged.Tests -c Release` and `dotnet test System.Generators.Tests -c Release`: all pass,
   with `XPANDABLES_REGENERATE` unset (the drift test compares, it does not rewrite).
3. `System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt` is committed; its git diff against the
   baseline commit contains exactly the lines listed in "Expected public-API diff" (Lot 4) and nothing else.
4. `grep -rn "RequiresUnreferencedCode\|RequiresDynamicCode" System.AsyncPaged --include=*.cs` returns nothing
   (generated files included).
5. `grep -rln "System.Generators" --include=*.csproj .` lists only test, benchmark and probe projects;
   `grep -n "\[Generator" System.Generators/PagedOperator*.cs` returns nothing.
6. The class `AsyncPagedEnumerable<T>` contains no `SemaphoreSlim`; `WindowingExtensions.cs` contains no
   `LinkedList`.
7. `System.AsyncPaged/System.Linq/Generated/` holds one `*.PagedOperators.g.cs` per owning class, 89 methods in
   total, and no hand-written file declares an overload whose key is generated.
8. Version of System.AsyncPaged set to 10.1.0 (`Version`, `AssemblyVersion`, `FileVersion`, `PackageVersion`).
9. `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `System.AsyncPaged/README.md`,
   `System.Generators/README.md`, `System.Generators/AnalyzerReleases.Unshipped.md`,
   `docs/superpowers/pending-adjustments.md` updated (Lot 6).

## Lot 1 — Core fixes (`AsyncPagedEnumerable<T>`, TDD: failing test first)

### 1.1 One lazily published state instead of two locks

Today (`AsyncPagedEnumerable.cs:33-39`): `_materializedItems` + `_materializationLock`, `_paginationTask` +
`_paginationLock` + a mutable `Pagination _pagination`. `GetAsyncEnumerator` reads `_pagination` and
`_materializedItems` without synchronization (torn read of a multi-field struct; items and pagination from two
different moments).

After:

```csharp
private sealed record State(Pagination Pagination, List<T>? Items);   // Items: only for the IAsyncEnumerable path
private Task<State>? _state;                                        // published once
```

- First caller creates a `TaskCompletionSource<State>(RunContinuationsAsynchronously)` and publishes its task with
  `Interlocked.CompareExchange(ref _state, tcs.Task, null)`. Only the winner runs the computation, so a single-pass
  source is consumed once; losers await the published task. No lock, no torn read.
- The computation runs under the instance lifetime token (`_lifetimeCts.Token`), never under a caller's token;
  each caller observes its own token through `task.WaitAsync(cancellationToken)` (today's semantics).
- A faulted computation is replaced on the next call by a new attempt, published with `CompareExchange` using the
  faulted task as comparand (today's retry behaviour, kept).
- `GetAsyncEnumerator` reads `_state` once. Completed with `Items` → enumerate the items; pending → the enumerator
  awaits it on its first `MoveNextAsync`, then enumerates the items (the source is not enumerated a second time);
  absent → enumerate the source directly. Documented limit (unchanged): requesting pagination after an enumeration
  of a factory-less `IAsyncEnumerable` source has started enumerates the source again.
- `WithStrategy` returns a view sharing the same state holder (source, factory, state, lifetime, owner); only the
  strategy differs. **Bug fixed:** today the view is a fresh instance whose `_paginationFactory` closure fills the
  *original* instance's `_materializedItems`, so `Create(singlePass).WithStrategy(x)` then pagination then
  enumeration consumes the source twice. Disposing any view disposes the shared state once.
- `AsyncPagedFactoryEnumerable<T>` (same file) is not changed by this review (noted, out of scope).

### 1.2 Dispose cancels, then waits, then releases

- `DisposeAsync`: set the disposed flag (`Interlocked.Exchange`), `CancelAsync` the lifetime source, await the
  in-flight state task (its exception or cancellation is observed and dropped), then dispose the source, then the
  owner (Lot 3.5), then the lifetime source.
- `Dispose`: cancel, then run the same release as a continuation of the in-flight task
  (`ExecuteSynchronously`, `TaskScheduler.Default`), or immediately when nothing is in flight.
- Removes today's race: the source (and the semaphores) were released while the pagination or materialization
  computation still used them.

### 1.3 Async count delegate (additive)

```csharp
public static IAsyncPagedEnumerable<T> Create<T>(
    IQueryable<T> query,
    Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync,
    CursorOptions<T>? cursorOptions = null,
    PaginationStrategy strategy = PaginationStrategy.Manual);
```

- The delegate receives the normalized query (Skip/Take removed by `QueryPaginationNormalizer.Normalize`), e.g.
  `(q, ct) => new ValueTask<long>(q.LongCountAsync(ct))` with EF Core.
- The sync path (`normalizedQuery.LongCount()`, `AsyncPagedEnumerable.cs:232`) stays; its docs state it blocks the
  calling thread on a database provider and point to this overload. One private helper turns
  `(count, skip, take, cursorOptions)` into the `Pagination` for both paths (clamping to `int.MaxValue` as today).
- Source-only ambiguity: a call passing a literal `null` second argument (`Create(query, null)`,
  `Create(query, null, null)`) becomes CS0121. No such call exists in the repo. BREAKING-CHANGES entry with the
  fix (`cursorOptions: null`, or drop the argument).

| # | Regression test |
|---|---|
| 1.1 | 32 concurrent `GetPaginationAsync` over a counting single-pass source: one enumeration, one value |
| 1.1 | `GetPaginationAsync` then enumerate; enumerate while pagination is pending: source enumerated once |
| 1.1 | `WithStrategy` view over a single-pass source: pagination then enumeration consumes it once |
| 1.1 | Faulting factory: first call throws, second call recomputes and succeeds |
| 1.2 | Factory blocked on a gate; `DisposeAsync` cancels its token, completes after it, source disposed after it ends, no `ObjectDisposedException` escapes; same through sync `Dispose` |
| 1.3 | Count delegate called once, with the Skip/Take-free query; `Pagination` equals the sync path's for the same query |

## Lot 2 — JSON (`System.Text.Json/*`)

| # | Location | Fix | Regression test |
|---|---|---|---|
| 1 | `JsonDeserializerExtensions.cs` items iterator (~297-311) and pagination factory (~441-460) | When the `pagination` value is split across a read boundary, `TryDeserializeValue` fails after the property name was consumed; the committed `sharedState` then resumes inside the object, the property is never seen again and the items that follow are lost. One shared helper replaces both blocks: snapshot `(JsonReaderState, BytesConsumed)` before the property name; on an incomplete value commit only up to the snapshot (`sharedState = snapshot.State`, `AdvanceTo(buffer.GetPosition(snapshot.BytesConsumed), buffer.End)`) and read more | Payload fed through a `Pipe` split at **every byte** of the pagination object (and ±1 around it); for each split, both orders (pagination requested first / items enumerated first) yield the full pagination and every item |
| 2 | `JsonSerializerExtensions.cs:151-255` `SerializeAsyncPaged(Stream, …)` | The owned `PipeWriter` is completed only on success: a throw from `GetPaginationAsync`, `MoveNextAsync` or serialization leaks it. The Stream overload creates the writer and wraps the core in `try/finally` completing it (with the exception when one escaped). The core is typed on `PipeWriter` only; the `object output` switch and its `ArgumentException` go. The PipeWriter overload still never completes the caller's writer | Faulting source over a tracking stream: writer completed, stream not closed (`leaveOpen: true` kept) |
| 3 | `JsonDeserializerExtensions.cs:160-180` `DeserializeAsyncPagedEnumerable(Stream, …)` | The `PipeReader` (which owns the stream, `leaveOpen: false`) is completed only by the items iterator: a sequence whose items are never enumerated leaks the stream. Wrap the root in `OwningAsyncPagedEnumerable<TValue?>(inner, reader)` as `HttpContentExtensions` does; the iterator's own completion stays (fully enumerated, undisposed sequences still release the stream); completion is idempotent | Only `GetPaginationAsync` then `DisposeAsync`: stream disposed; full enumeration then dispose: no exception |
| 4 | `HttpContentExtensions.cs:70`, `JsonSerializerExtensions.cs:110,139` | One internal helper resolves `JsonTypeInfo<T>` from a `JsonSerializerContext` (same exception and message) | Existing context-overload tests |
| 5 | `JsonSerializerExtensions.cs:243-244` | Double flush (`Utf8JsonWriter.FlushAsync` then `PipeWriter.FlushAsync`): verify on .NET 10 whether the first already flushes the pipe; drop the second only if it is redundant | Existing round-trip tests |

`FlushStrategy` (batch sizes 200/100/50/25 by `TotalCount`, 32 KB pending threshold) is kept unchanged: the flush
cadence is observable by streaming clients.

## Lot 3 — LINQ alignment with `System.Linq.AsyncEnumerable`

### 3.0 Evidence

- Surface: the Roslyn probe gave identical results for the 10.0.10 and 10.0.12 ref packs. BCL filter: public static
  members of `AsyncEnumerable` whose parameter 0 is `IAsyncEnumerable<>` or `IOrderedAsyncEnumerable<>` and whose
  return type is one of those two: **93 overloads, 41 names**. The paged surface has **128** public extension
  methods with a paged receiver (122 in `System.Linq/*.cs`, 6 `With*`). 89 match a BCL overload by CLR shape
  (32 identical "G", 47 signature mismatches "SIG", 10 semantic mismatches "SEM"), 39 are EXTRA, and **4 BCL
  overloads have no paged counterpart** (MISS).
- Behaviour: a differential harness ran 165 cases, each as P (today's paged overload), W
  (`AsyncPagedEnumerable.Create(AsyncEnumerable.X(…), …)`, i.e. what a generated overload does) and B (raw BCL), in
  five modes (`build`, `full`, `first`, `cancel`, `mid`), recording call-time exceptions and `ParamName`, output,
  enumeration exceptions, and a trace of source start/MoveNext/end/dispose and selector calls. **114 identical,
  51 differ**, all listed below. Cancellation never differs between P and W.
- Two overloads first classified "G" are not identical: SelectMany with a selector returning null, and `Take(Range)`
  laziness (B19, B20).

### 3.1 The 47 signature-mismatch overloads — aligned to the BCL signature

Compatibility codes (none is a binary break: parameter names, defaults, type-parameter names and nullable/`notnull`
annotations are metadata callers' IL does not bind to):

| Code | Change | Binary | Source | Runtime-observable |
|---|---|---|---|---|
| R | parameter rename | safe | breaks callers using a named argument with the old name | `ArgumentNullException.ParamName` |
| Rr | receiver rename (`source`→`first`/`outer`) | safe | breaks static-call syntax naming the receiver | `ParamName` |
| D | add `= null` default | safe | safe; one-argument EXTRA overloads still win resolution | none |
| T | type-parameter rename | safe | safe | reflection only |
| N | remove `where TKey : notnull` | safe (nullable attribute, not a CLR constraint) | fewer warnings | none by itself |
| A | nullable annotation change (`TSource?`→`TSource`) | safe (same CLR type) | warnings may shift | none |

Abbreviations: P = `IAsyncPagedEnumerable`, AE = `IAsyncEnumerable`, F = `Func`, VT = `ValueTask`,
CT = `CancellationToken`, IEC = `IEqualityComparer`. File codes: Agg = Aggregation, Grp = Grouping, Join,
OJ = OuterJoin, Set, SetBy, Trans = Transformation, Proj = Projection, Pag = Pagination, Ord = Ordering
(`<code>Extensions.cs`, line numbers at the baseline commit). "YES*" = identical except `ParamName` or
argument-validation order.

| # | Overload (file:line) | Current → BCL (differences only) | Compat | Same? What differs |
|---|---|---|---|---|
| 1 | AggregateBy(keySel, seed, func, comparer=null) Agg:120 | `comparer`→`keyComparer` | R | **NO**: null key throws `InvalidOperationException` (BCL `ArgumentNullException(key)`); keySelector validated before source |
| 2 | AggregateBy(keySel, seedSel, func, comparer=null) Agg:146 | `comparer`→`keyComparer` | R | **NO**: as #1 |
| 3 | AggregateBy(async keySel, seed, async func) Agg:280 | `comparer`→`keyComparer` | R | YES* (null key `ArgumentNullException(key)` in both); keySelector validated first |
| 4 | AggregateBy(async keySel, async seedSel, async func) Agg:306 | `comparer`→`keyComparer` | R | YES |
| 5 | Concat(other) Set:202 | receiver `source`→`first`, `other`→`second` | Rr, R | YES* |
| 6 | CountBy(keySel, comparer=null) Agg:50 | `comparer`→`keyComparer` | R | YES* (validation order) |
| 7 | CountBy(async keySel) Agg:71 | `comparer`→`keyComparer` | R | YES |
| 8 | DefaultIfEmpty(`TSource?` defaultValue) → P<`TSource?`> Set:361 | `TSource defaultValue`, returns P<`TSource`> | A | YES |
| 9 | Distinct(IEC<T>? comparer) Set:430 | gains `= null` | D | YES |
| 10 | DistinctBy(F<T,K>, IEC<K>? comparer) Set:499 | gains `= null` | D | YES |
| 11 | Except(other, comparer) Set:159 | `source`→`first`, `other`→`second`, gains `= null` | Rr, R, D | **NO**: P enumerates `second` fully before `first`; BCL pulls the first element of `first` first, so an empty `first` never enumerates `second`. Output identical |
| 12 | Intersect(other, comparer) Set:107 | as #11 | Rr, R, D | YES* (both enumerate `second` first) |
| 13 | Union(other, comparer) Set:52 | as #11 | Rr, R, D | YES* |
| 14 | ExceptBy(other, F<T,K>, comparer=null) SetBy:53 | `source`→`first`, `other`→`second` | Rr, R | **NO**: order as #11; keySelector validated before source |
| 15 | ExceptBy(other, async keySel) SetBy:75 | as #14 | Rr, R | **NO**: order as #11 |
| 16 | IntersectBy(other, F<T,K>) SetBy:126 | as #14 | Rr, R | YES* (validation order) |
| 17 | IntersectBy(other, async keySel) SetBy:148 | as #14 | Rr, R | YES* |
| 18 | UnionBy(other, F<T,K>) SetBy:199 | as #14 | Rr, R | YES* (validation order) |
| 19 | UnionBy(other, async keySel) SetBy:221 | as #14 | Rr, R | YES* |
| 20 | GroupBy(F<T,K>, IEC? comparer) Grp:56 | gains `= null`; drop `TKey : notnull` | D, N | **NO**: null key throws `InvalidOperationException` (BCL groups it); groupings are a private `record` over a `List<T>` (BCL: read-only `Grouping`, reference equality) |
| 21 | GroupBy(k, elem, comparer) Grp:125 | as #20 | D, N | **NO**: as #20 |
| 22 | GroupBy(k, result, comparer) Grp:199 | as #20 | D, N | **NO**: as #20; resultSelector receives a mutable `List<TSource>` |
| 23 | GroupBy(k, elem, result, comparer=null) Grp:259 | drop `notnull` | N | **NO**: null key throws `ArgumentNullException(key)` (async adapter) |
| 24 | GroupBy(async k) Grp:287 | drop `notnull` | N | **NO**: null key throws `ArgumentNullException(key)` |
| 25 | GroupBy(async k, async e) Grp:312 | drop `notnull` | N | **NO**: as #24 |
| 26 | GroupBy(async k, async r) Grp:352 | drop `notnull` | N | **NO**: as #24 |
| 27 | GroupBy(async k, e, r) Grp:382 | drop `notnull` | N | **NO**: as #24 |
| 28 | GroupJoin(inner, ok, ik, r, IEC? comparer) Join:168 | `source`→`outer`, `TSource`→`TOuter`, gains `= null`, drop `notnull` | Rr, T, D, N | **NO**: `inner` enumerated before `outer` (BCL pulls the first outer element first; empty `outer` never touches `inner`); null keys throw (BCL: never match); resultSelector gets `List<TInner>` instead of `IGrouping` |
| 29 | GroupJoin(async…) Join:302 | `source`→`outer`, `TOuter`, drop `notnull` | Rr, T, N | **NO**: as #28 (null key `ArgumentNullException(key)`) |
| 30 | Join(inner, ok, ik, r, IEC? comparer) Join:70 | as #28 | Rr, T, D, N | **NO**: enumeration order and null keys as #28 |
| 31 | Join(async…) Join:236 | as #29 | Rr, T, N | **NO**: as #30 |
| 32 | LeftJoin(…, comparer=null) OJ:54 | `source`→`outer`, `TOuter`, drop `notnull` | Rr, T, N | **NO**: order as #28; null outer key throws (BCL yields `(outer, default)`) |
| 33 | LeftJoin(async…) OJ:221 | as #32 | Rr, T, N | **NO**: as #32 |
| 34 | RightJoin(…, comparer=null) OJ:125 | as #32 | Rr, T, N | **NO**: P builds the outer lookup before pulling `inner` (BCL pulls the first inner element first; empty `inner` skips `outer`); null inner key throws (BCL yields `(default, inner)`) |
| 35 | RightJoin(async…) OJ:282 | as #32 | Rr, T, N | **NO**: as #34 |
| 36 | Select(F<T,CT,VT<R>> selectorAsync) Proj:88 | `selectorAsync`→`selector` | R | YES* |
| 37 | SelectMany(F<T,IEnumerable<C>> collectionSelector) Trans:38 | →`selector`, `TCollection`→`TResult` | R, T | **NO**: selector returning null throws `InvalidOperationException` (BCL `NullReferenceException`) |
| 38 | SelectMany(F<T,AE<C>> asyncCollectionSelector) Trans:110 | →`selector`, T | R, T | **NO**: as #37 (guard Trans:122) |
| 39 | SelectMany(F<T,CT,VT<IEnumerable<C>>>) Trans:183 | →`selector`, T | R, T | **NO**: as #37 (Trans:196) |
| 40 | SelectMany(F<T,int,IEnumerable<C>>) Trans:220 | →`selector`, T | R, T | **NO**: as #37 (Trans:234) |
| 41 | SelectMany(F<T,int,AE<C>>) Trans:260 | →`selector`, T | R, T | **NO**: as #37 (Trans:274) |
| 42 | SelectMany(F<T,int,CT,VT<IEnumerable<C>>>) Trans:299 | →`selector`, T | R, T | **NO**: as #37 (Trans:313) |
| 43 | SelectMany(asyncCollectionSelector, resultSelector) Trans:144 | `asyncCollectionSelector`→`collectionSelector` | R | **NO**: as #37 (Trans:158) |
| 44 | Zip(other) → `(First, Second)` Set:335 | `source`→`first`, `other`→`second`, `TSource,TOther`→`TFirst,TSecond` | Rr, R, T | YES* |
| 45 | Zip(other, F<T,O,R>) Set:299 | as #44 | Rr, R, T | YES* |
| 46 | Zip(other, async result) Set:658 | as #44 | Rr, R, T | YES* |
| 47 | Zip(second, third) Set:697 | `source`→`first`, `TSource`→`TFirst` | Rr, T | YES* |

22 are identical (YES/YES*), 25 are not. All 47 are aligned; their behaviour changes are B-rows below. Named
arguments with the old names (`other:`, `comparer:` on AggregateBy/CountBy, `selectorAsync:`,
`collectionSelector:`/`asyncCollectionSelector:`) stop compiling: one BREAKING-CHANGES entry per rename group with
an old → new table. No such call exists in the repo.

### 3.2 Every behaviour difference — aligned with the BCL

Each row is pinned by a test named `Aligned_<Operator>_<Case>` in `System.AsyncPaged.Tests` and gets a
BREAKING-CHANGES entry (B5, B23, B24: no change, test only).

| # | Operator(s) | Paged today | BCL / after | Test to pin | Breaking-change note |
|---|---|---|---|---|---|
| B1 | Take(int) Pag:39 | `count < 0` throws `ArgumentOutOfRangeException(count)` at call time | empty; source not enumerated | `Take(-1)` → `[]`, source never started | the exception becomes a silent empty sequence |
| B2 | Skip(int) Pag:84 | `count < 0` throws | no-op; the paged `source` itself is returned (`Wrap` identity rule) | `ReferenceEquals(p.Skip(-1), p)` | as B1, a no-op |
| B3 | TakeLast(int) Pag:269 | `count < 0` throws | empty | `TakeLast(-1)` → `[]`, not enumerated | as B1 |
| B4 | SkipLast(int) Pag:319 | `count < 0` throws | no-op; identity kept | `ReferenceEquals(p.SkipLast(-1), p)` | as B2 |
| B5 | Skip(0), SkipLast(0) | return `source` (identity, strategy, disposal) | unchanged through the identity rule | `ReferenceEquals(p.Skip(0), p)`; strategy survives | none |
| B6 | Order Ord:116 | element compared per comparison | key cached once per element (rebased ordered type) | comparer/key sees each element once | side-effecting comparers see fewer calls, in element order |
| B7 | OrderDescending Ord:137 | as B6 | as B6 | as B6 | as B6 |
| B8 | OrderBy Ord:52 | keySelector ≈ 2·n·log n calls (18 for 6 elements) | once per element | keySelector call count = n | fewer calls; call order changes |
| B9 | OrderByDescending Ord:84 | as B8 | as B8 | as B8 | as B8 |
| B10 | ThenBy Ord:166 | secondary key evaluated **only to break ties** | evaluated **for every element** | `k2` call count = n | **a secondary key that throws on elements that never tie now throws** |
| B11 | ThenByDescending Ord:196 | as B10 | as B10 | as B10 | as B10 |
| B12 | Except #11, ExceptBy #14/#15 | enumerates `second` first, always | pulls `first` once, then `second`; empty `first` skips `second` | trace `S.start,S.next,O.start…`; empty `first` never starts `O` | side-effect order; fewer queries |
| B13 | Join #30/31, GroupJoin #28/29, LeftJoin #32/33 | enumerates `inner` fully before `outer` | pulls the first outer element first; empty `outer` never enumerates `inner` | trace; `Join(empty, inner)` never starts `inner` | as B12 |
| B14 | RightJoin #34/35 | enumerates `outer` (the paged source) fully before `inner` | pulls the first inner element first; empty `inner` skips `outer` | trace | as B12 |
| B15 | GroupBy ×8 (+3 EXTRA through forwarding) | null key: `InvalidOperationException` (sync) or `ArgumentNullException(key)` (async) | the null key forms its own group | `GroupBy(s => s)` over `["a", null]` has a `null:[null]` group | code catching these exceptions changes; stricter becomes permissive |
| B16 | Join, GroupJoin, LeftJoin, RightJoin ×8 (+2 EXTRA) | null key throws | null keys never match: GroupJoin empty group, LeftJoin `(o, default)`, RightJoin `(default, i)` | harness "null keys" cases | as B15 |
| B17 | AggregateBy sync #1/#2 | null key: `InvalidOperationException` | `ArgumentNullException(key)` | exception type | exception type changes |
| B18 | GroupBy results, GroupBy/GroupJoin resultSelector input | private `record Grouping`, mutable `List<T>` handed to the selector | BCL `Grouping`: reference equality, read-only `IList<T>` throwing on mutation | `g.Equals` is reference equality; `((IList<int>)g).Add` throws `NotSupportedException` | code mutating the list or relying on record equality changes |
| B19 | SelectMany ×13 (#37–43 and 6 former "G") | null collection throws `InvalidOperationException("Collection selector returned null.")` | `NullReferenceException` (owner confirmed) | exception type | exception type less descriptive |
| B20 | Take(Range) Pag:815 | (a) `1..3` pulls one element past the end; (b) any from-end index buffers the whole source before the first yield; (c) statically empty from-end ranges (`^0..^0`, `^1..^3`) enumerate the whole source | (a) stops exactly; (b) bounded look-ahead, streams; (c) empty without enumerating | traces for `1..3`, `..^1`, `^0..^0` | fewer pulls, less memory |
| B21 | all R/Rr overloads | `ParamName` = `source`, `other`, `selectorAsync`, `collectionSelector`, … | `first`, `second`, `outer`, `selector`, … | null-argument tests assert `ParamName` | only code inspecting `ParamName` |
| B22 | sync ExceptBy, IntersectBy, UnionBy, CountBy, AggregateBy, GroupBy | keySelector validated before source | source validated first | both-null test | `ParamName` only |
| B23 | cancellation, all operators | iterator checks `ct` at start and in buffered yield loops | **no change** (P = W in `cancel` and `mid` for all 165 cases) | existing cancellation tests | none |
| B24 | strategy of results | `Manual`, except the ordered type and Skip/SkipLast(0) which keep the source strategy | **no change** (`Wrap` uses Manual; identity rule; ordered type keeps its strategy through ThenBy) | strategy test | none |

Verified identical (P = W), no change: Append, Prepend, Cast (valid, invalid, null elements), OfType, Chunk
(0, −1, 2, 9), Concat, Distinct/DistinctBy (case-insensitive comparer, null selector), DefaultIfEmpty, Index,
Intersect(By), Union(By), CountBy (null keys), async AggregateBy, Reverse, Select ×4, TakeWhile/SkipWhile/Where ×4
each, Take/Skip/TakeLast/SkipLast with 0, 2, 9, Zip ×4 (move and dispose order), Order/OrderDescending output,
stable ordering output.

### 3.3 The 39 EXTRA overloads — additive only

No EXTRA overload is removed (binary break). "Hide" = `[EditorBrowsable(EditorBrowsableState.Never)]`: the overload
still binds. Every EXTRA returning a derived sequence switches to `PagedOperators.Wrap` (disposal, 3.5).

| Current signature (file:line) | Proposed | Rationale | Compat |
|---|---|---|---|
| Distinct(source) Set:407; DistinctBy(source, keySel) Set:473 | body `=> source.Distinct(comparer: null)` (forward to the aligned overload); hide | `p.Distinct()` still binds this one ("no default substituted" tie-break), so it must forward or keep the old behaviour | none |
| Union/Intersect/Except(source, other) Set:38/94/146 | forward; hide; names `source`, `other` kept | as above; B12 applies through forwarding | none |
| GroupBy(source, keySel) Grp:40; (k, elem) Grp:105; (k, result) Grp:179 | forward; drop `where TKey : notnull`; hide | otherwise `p.GroupBy(k)` keeps throwing on null keys (B15) | N |
| Join(source, inner, ok, ik, r) Join:45; GroupJoin(…) Join:143 | forward; drop `notnull`; hide | B13, B16 | N |
| Order Ord:105; OrderDescending Ord:126; OrderBy(k) Ord:39; OrderByDescending(k) Ord:71; ThenBy(k) Ord:153; ThenByDescending(k) Ord:183 | forward; hide | equivalent to `comparer: null` | none |
| Where / TakeWhile / SkipWhile(source, `Func<T, ValueTask<bool>>`) Pag:482/547/613 | forward to the CT-aware overload with `(x, _) => predicate(x)`; hide; doc "prefer `(x, ct)`" | not cancellation-aware; duplicates the BCL shape | none |
| Window(source, int windowSize) Win:43 | keep | sliding window (n−w+1 items), not Chunk | — |
| WindowedSum (int/long/double selector), WindowedAverage Win:82/128/174/220 | add `Func<TSource, CancellationToken, ValueTask<…>>` overloads (Lot 5); doc: int/long overflow throws `OverflowException` (checked build, like BCL `Sum`), the double sliding sum accumulates rounding drift | CT-aware async selectors | additive |
| WindowedMin/WindowedMax(source, w, `Func<T,V>`) `where V : IComparable<V>` Win:271/334 | add `(…, IComparer<V>? comparer = null)` without the constraint, plus async-selector forms (Lot 5); the constrained overload forwards with `comparer: null` | BCL `Min`/`Max` use `Comparer<T>.Default` or an explicit comparer; today a null `V` throws `NullReferenceException` in `CompareTo` | additive; null values no longer throw |
| Pairwise(source) Win:393; Pairwise(source, selector) Win:430 | add an async selector overload (Lot 5) | CT-aware | additive |
| Scan(source, seed, func) Win:473 | keep; document that it emits the seed first (n+1 items, forwarded TotalCount off by one) | surprising next to Rx `Scan` | none |
| Scan(source, func) Win:505 | add an async `func` overload (Lot 5) | CT-aware | additive |
| PrecomputePaginationAsync(ct) Mat:44 | keep | fine | — |
| MaterializeAsync(ct) Mat:74 | `Pagination.FromTotalCount(n)` like `ToMaterializedAsyncPagedEnumerableAsync(IAsyncEnumerable)` | today `Create(pageSize: n, currentPage: 1, totalCount: n)`: an empty source gets `PageSize 0` with `CurrentPage 1`; the two materializers disagree | behaviour: `PageSize`/`CurrentPage` become 0 for every source (BREAKING entry) |
| MaterializeAsync(pageSize, currentPage=1, ct) Mat:110 | keep | fine | — |
| WithManualPagination / WithPageAwarePagination / WithItemAwarePagination(`enumerable`) Strat:35/47/59 | rename receiver `enumerable`→`source` | library/BCL naming | Rr |
| WithNoStrategy / WithPerPageStrategy / WithPerItemStrategy Strat:108/75/92 | hide (not removed, not obsoleted) | strictly equivalent aliases | none |

Also docs only (kept public API): `ArgumentType` (`IAsyncPagedEnumerableExtensions.cs:31`) — state what it is for
(the runtime element type for non-generic consumers such as serializers and endpoint filters);
`QueryPaginationNormalizer.ExtractSkipTake` / `RemoveSkipTake` — state which Skip/Take nodes they see and their
relation to `Normalize`.

### 3.4 The four gaps — ordered type rebased on the BCL

Gaps: `OrderBy(async key)`, `OrderByDescending(async key)` (today `paged.OrderBy(async (x, ct) => …)` silently binds
the BCL and returns `IOrderedAsyncEnumerable`), `ThenBy(async key)`, `ThenByDescending(async key)` (compile error
today: the ordered paged interface is not an `IOrderedAsyncEnumerable`).

`OrderedAsyncPagedEnumerable<T>` (internal) becomes
`(IAsyncPagedEnumerable<T> source, IOrderedAsyncEnumerable<T> ordered, PaginationStrategy strategy)` and implements
both `IOrderedAsyncPagedEnumerable<T>` and `IOrderedAsyncEnumerable<T>`:

- `CreateOrderedEnumerable(syncKey, comparer, desc)` and both `IOrderedAsyncEnumerable<T>.CreateOrderedAsyncEnumerable`
  members (sync and async key) return `new(source, ordered.CreateOrderedAsyncEnumerable(…), strategy)`: root source
  and strategy are kept along the chain.
- Enumeration: `AsyncPagedEnumerator.Create(ordered.GetAsyncEnumerator(ct), …, strategy, ct)` with the source's
  pagination. `GetPaginationAsync` and `WithStrategy` unchanged. `DisposeAsync` forwards to the root source.
- The `Comparison<T>[]` index-sort engine is deleted (B6–B11).

| Overload | How | Body |
|---|---|---|
| Order, OrderDescending, OrderBy, OrderByDescending (sync, aligned) | generated (WrapOrdered) | `WrapOrdered(source, AsyncEnumerable.OrderBy<…>(source, keySelector, comparer))` |
| OrderBy(async key), OrderByDescending(async key) (**new**) | generated (WrapOrdered) | same |
| ThenBy, ThenByDescending (sync, aligned `comparer = null`) | hand-written | `source.CreateOrderedEnumerable(keySelector, comparer, desc)` — still works for third-party implementations of the public interface |
| ThenBy(async key), ThenByDescending(async key) (**new**) | hand-written | if `source is IOrderedAsyncEnumerable<T> o`: `r = AsyncEnumerable.ThenBy(o, keySelector, comparer)`, return `r` when it is already an `IOrderedAsyncPagedEnumerable<T>` (the BCL delegates to `o.CreateOrderedAsyncEnumerable`, so for the internal type root source and strategy are kept, like sync ThenBy), else `WrapOrdered(source, r)`; otherwise `throw new NotSupportedException(…)`, reachable only for third-party implementations. Verify the BCL delegation with ilspy; the strategy test pins it |

Closing the OrderBy(async) gap changes the static return type of existing source (`IOrderedAsyncPagedEnumerable<T>`
instead of `IOrderedAsyncEnumerable<T>`): binary-safe (compiled callers still call the BCL), source-breaking only
for code assigning the result to an explicit `IOrderedAsyncEnumerable<T>`. The public interface does not gain that
base (it would break implementers). BREAKING-CHANGES entry.

### 3.5 Disposal forwarding

Bug: operator results dispose only their own iterator, never the paged source they wrap, contradicting the contract
comment on `IAsyncPagedEnumerable` ("must forward disposal"). One internal helper used by every derived sequence,
generated or hand-written:

```csharp
internal static class PagedOperators
{
    internal static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
        IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TResult> result)
    {
        if (ReferenceEquals(result, source)) return (IAsyncPagedEnumerable<TResult>)(object)source; // Skip(0), Skip(-1), SkipLast(<=0)
        return new AsyncPagedEnumerable<TResult>(result, ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)),
                                                 PaginationStrategy.Manual, owner: source);          // new internal ctor parameter
    }

    internal static IOrderedAsyncPagedEnumerable<T> WrapOrdered<T>(
        IAsyncPagedEnumerable<T> source, IOrderedAsyncEnumerable<T> ordered) =>
        new OrderedAsyncPagedEnumerable<T>(source, ordered, PaginationStrategy.Manual);
}
```

- `owner` is disposed after `_source` (Lot 1.2), idempotently (own guard + owner's guard). Sync `Dispose()` releases
  the source and the owner as `DisposeAsync()` does (`IAsyncDisposable` first, else `IDisposable`), starting each
  disposal without blocking; when one does not complete synchronously, the rest of the release and the completion of
  the shared disposal run as its continuation, so the order (source, then owner, down a chain of wrappers) and the
  join hold. `Dispose()` throws a release failure only when the whole release completes synchronously; otherwise the
  failure is recorded on the shared disposal and surfaced to `DisposeAsync()` joiners. `WithStrategy` views share the owner (Lot 1.1).
- Extra sequence arguments (`second`, `inner`, `third`) are **not** owned, as in the BCL, which never disposes
  inputs.
- The 39 EXTRA and the 4 ThenBy overloads use `Wrap`/`WrapOrdered`:
  `Create(Iterator(), ct => …source.GetPaginationAsync(ct))` becomes `PagedOperators.Wrap(source, Iterator())`.
- BREAKING entry (fan-out): with `var a = p.Where(…); var b = p.Select(…); await a.DisposeAsync();`, `b` is broken.
  That is the interface contract.

### 3.6 Pagination: forwarded unchanged (confirmed)

Confirmed from the code for all 128 methods: no operator recomputes pagination. Each forwards
`source.GetPaginationAsync` unchanged (through `Create(…, ct => source.GetPaginationAsync(ct))`, by returning
`source` itself, or through the ordered type). Exceptions: `MaterializeAsync` ×2 and
`ToMaterializedAsyncPagedEnumerableAsync` recompute from the materialized count; `PrecomputePaginationAsync`
pre-warms only; `With*` change the strategy, not the values. Strategy is lost: results use `Manual` except the
ordered type and the identity cases, so `p.WithItemAwarePagination().Where(…)` no longer updates per item (B24,
documented, unchanged).

`TotalCount`, `PageSize`, `CurrentPage` always describe the **source query**:

| Family | Operators | Result count vs forwarded TotalCount |
|---|---|---|
| Count-preserving (1:1) | Select ×4, Cast (unless it throws), Index, Reverse, Order/OrderBy/ThenBy family, Shuffle, Scan(func), GroupJoin (one result per outer) | consistent |
| Filtering (≤) | Where ×5, OfType, TakeWhile/SkipWhile ×5 each, Take, Skip, TakeLast, SkipLast, Take(Range), Distinct/DistinctBy, Except(By), Intersect(By) | **misleading**: overstates |
| Shortened by construction | Zip ×4 (min length), Pairwise ×2 (n−1), Window/WindowedSum/Average/Min/Max (n−w+1) | **misleading** |
| Growing (≥) | Concat, Union(By), Prepend, Append, SelectMany ×13, Scan(seed) (n+1), DefaultIfEmpty (1 when empty) | **misleading**: understates |
| Re-shaped | Chunk (⌈n/size⌉), GroupBy ×11, CountBy ×2, AggregateBy ×4, Join ×3, LeftJoin ×2 (≥ outer) | **misleading**: counts source items, not groups or rows |
| Driven by another sequence | RightJoin ×2 (one or more rows per `inner` element) | **unrelated** |
| Multi-source | Concat, Union(By), Zip, Join family | only the **receiver's** pagination is used, even when the other sequence is paged |

Standard sentence, identical in every operator's `<remarks>` (generated and hand-written): *"The returned sequence
exposes the source's pagination unchanged. It describes the source query, not the items this operator yields."*

### 3.7 Totals

| Group | Overloads | After |
|---|---|---|
| G | 32 | generated (B19, B20 apply to 7 of them) |
| SIG | 47 | generated, aligned signatures |
| SEM: Take, Skip, TakeLast, SkipLast | 4 | generated (B1–B5) |
| SEM: Order, OrderDescending, OrderBy, OrderByDescending | 4 | generated as WrapOrdered (B6–B9) |
| SEM: ThenBy, ThenByDescending | 2 | hand-written, aligned `comparer = null` |
| MISS: OrderBy/OrderByDescending(async) | 2 | generated (new) |
| MISS: ThenBy/ThenByDescending(async) | 2 | hand-written (new) |
| **BCL-mirroring** | **93** | **89 generated + 4 hand-written** |
| EXTRA | 39 | hand-written: 19 forwarders + 20 implementations, plus the Lot 5 additions |

Paged extension methods: 128 → 132 + 10 (Lot 5) = 142; plus one `AsyncPagedEnumerable.Create` overload (Lot 1.3).
Replacing a hand-written body by a generated method with the same (or aligned) signature and the same declaring
type is not a removal.

## Lot 4 — Paged-operator generator

### 4.1 Hosting (hard rule)

- `System.Generators/PagedOperatorGenerator*.cs` (`.cs`, `.Parser.cs`, `.Emitter.cs`, `.Diagnostics.cs`):
  `public sealed class PagedOperatorGenerator : IIncrementalGenerator` **without `[Generator]`**. The
  Xpandables.Generators package therefore ships it inertly: no consumer compiler ever instantiates it. XML doc says
  so.
- System.AsyncPaged references nothing new; it builds only from the committed
  `System.AsyncPaged/System.Linq/Generated/*.g.cs`.
- `System.Generators.Tests` runs it (drift test, 4.6). It reads System.AsyncPaged's sources from disk; a
  `ProjectReference` to System.AsyncPaged is allowed but not needed (the library has no package dependencies).
- XPG001–XPG004 are added to `System.Generators/AnalyzerReleases.Unshipped.md` (release tracking, RS2008); they
  never reach a consumer.

### 4.2 Routing: owner attribute

```csharp
[Conditional("XPANDABLES_PAGED_OPERATORS")]   // never emitted to metadata
[AttributeUsage(AttributeTargets.Class)]
internal sealed class OwnsPagedOperatorsAttribute(params string[] names) : Attribute;
```

Applied to each owning class (all become `public static partial class`, a source-only change). The declaring type is
part of binary identity, so the routing is today's placement, frozen:

| Class | Owned names |
|---|---|
| AggregationExtensions | AggregateBy, CountBy, Index, Shuffle |
| GroupingExtensions | GroupBy |
| JoinExtensions | GroupJoin, Join |
| OuterJoinExtensions | LeftJoin, RightJoin |
| OrderingExtensions | Order, OrderDescending, OrderBy, OrderByDescending, ThenBy, ThenByDescending, Reverse |
| PaginationExtensions | Chunk, Skip, SkipLast, SkipWhile, Take, TakeLast, TakeWhile, Where |
| ProjectionExtensions | Select |
| SetByExtensions | ExceptBy, IntersectBy, UnionBy |
| SetExtensions | Append, Cast, Concat, DefaultIfEmpty, Distinct, DistinctBy, Except, Intersect, OfType, Prepend, Union, Zip |
| TransformationExtensions | SelectMany |

A BCL name no class owns (a future .NET operator) goes to a fallback `public static partial class
System.Linq.PagedOperatorExtensions` (no file today); the developer may add the name to an owner before the first
release that contains it.

### 4.3 Pipeline and model

```csharp
var plan = context.CompilationProvider.Select(static (c, ct) => Parser.Parse(c, ct));
context.RegisterSourceOutput(plan, static (spc, p) => Emitter.Emit(spc, p));
```

`Parser.Parse`: resolve `System.Linq.AsyncEnumerable`, `IAsyncPagedEnumerable`1`, `IOrderedAsyncPagedEnumerable`1`
and `OwnsPagedOperatorsAttribute` (XPG003 if missing); read the BCL surface with the 3.0 filter; read the declared
set (every public static extension method of `compilation.Assembly` with a paged receiver); read the owner
attributes (XPG004 on a duplicate name, XPG002 on a non-partial owner); diff. The input compilation never contains
`Generated/` (4.6), so hand-written overloads are the only declared ones.

- **Matching key** (BCL and declared): name, method arity, receiver kind (Paged / OrderedPaged) and receiver type
  argument, RefKind and type of every later parameter; method type parameters written `!!ordinal`; names and
  nullable annotations ignored. This is CLR-signature identity (two methods with one key collide: CS0111/CS0121).
  **A declared key is never generated: hand-written wins.**
- **Model**: records of strings and enums only, no `ISymbol`, `SyntaxNode` or `Location` (cheap, testable):
  `OperatorSpec(Name, Key, TypeParams, Constraints, ReturnType, ReceiverName, ReceiverType, Params, Cref, Shape,
  Reason, TargetClass)`, sorted ordinally by `(Name, Key)`. No incrementality tuning or tests: it never runs in an
  IDE.
- **Shapes**: S→S is `Wrap`, S→O is `WrapOrdered`; an O receiver (ThenBy family), a ref kind, pointer, `scoped`,
  function pointer or unknown parameter attribute is NotGeneratable with a Reason (XPG001 unless hand-written).

### 4.4 Emission

- One file per target class: `System.Linq/Generated/{Class}.PagedOperators.g.cs`; `// <auto-generated/>`,
  `#nullable enable`, `namespace System.Linq;`, `public static partial class {Class}`, methods ordered by
  `(Name, Key)`, CRLF, UTF-8.
- Types: `FullyQualifiedFormat` + `IncludeNullableReferenceTypeModifier` + `UseSpecialTypes` (keeps `object?`,
  `TInner?`, tuple element names). Constraints rebuilt from the symbol flags (`notnull`, `class?`, `struct`,
  `unmanaged`, types, `new()`, `allows ref struct`). Defaults from `ExplicitDefaultValue` (`null`, `default`, or
  `SymbolDisplay.FormatPrimitive` with an enum cast). **All names come from the BCL**, receiver included
  (`first`, `outer`).
- Docs: `/// <inheritdoc cref="global::System.Linq.AsyncEnumerable.X{…}(…)"/>` plus the 3.6 `<remarks>` sentence.
  A wrong cref fails the library build (CS1574 under `TreatWarningsAsErrors`).
- Body (explicit type arguments, static call, no recursion; the BCL validates arguments under the same names):

```csharp
public static global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> Where<TSource>(
    this global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,
    global::System.Func<TSource, bool> predicate) =>
    global::System.Linq.PagedOperators.Wrap(source,
        global::System.Linq.AsyncEnumerable.Where<TSource>(source, predicate));
```

### 4.5 Diagnostics (category "Usage", severity Error)

| ID | Title | Message |
|---|---|---|
| XPG001 | Paged counterpart missing | `AsyncEnumerable.{0}{1} returns a sequence but has no paged overload and cannot be generated: {2}. Declare it by hand in System.AsyncPaged/System.Linq.` |
| XPG002 | Owning class must be partial | `'{1}' owns '{0}' but is not partial; mark it partial` |
| XPG003 | Required type not found | `'{0}' was not found in the compilation; paged operators cannot be generated` |
| XPG004 | Operator claimed twice | `'{0}' is claimed by both '{1}' and '{2}'` |

Reported at the owner attribute when there is one, else `Location.None`. Any error means nothing is emitted. In the
drift test they surface as a failure whose message lists every diagnostic's ID and text.

### 4.6 Drift test and regeneration workflow

`System.Generators.Tests/PagedOperatorGeneratorTests.cs`:

1. Locate `System.AsyncPaged/` through an `AssemblyMetadata("AsyncPagedSourceDir", "$(MSBuildThisFileDirectory)..\System.AsyncPaged\")`
   item in the test csproj (robust to `PathMap`/deterministic builds, unlike `CallerFilePath`).
2. Input compilation: every `*.cs` under it except `bin/`, `obj/` and `System.Linq/Generated/`; plus a tree with the
   SDK implicit usings (`System`, `System.Collections.Generic`, `System.IO`, `System.Linq`, `System.Net.Http`,
   `System.Threading`, `System.Threading.Tasks`); `LanguageVersion.Latest`, nullable enabled, TFM preprocessor
   symbols (`NET`, `NET10_0`, `NET10_0_OR_GREATER`); references = the test process's
   `TRUSTED_PLATFORM_ASSEMBLIES` (the real `System.Linq.AsyncEnumerable`; its public surface equals the 10.0.10 and
   10.0.12 ref packs). The input may have errors (hand-written forwarders call generated overloads); they are not
   asserted.
3. `CSharpGeneratorDriver.Create(new PagedOperatorGenerator().AsSourceGenerator())
   .RunGeneratorsAndUpdateCompilation(…)`; assert no generator diagnostics (message lists them).
4. Assert the **output** compilation has no error: proves the generated code and the hand-written code compile
   together, exactly as the library does.
5. Compare generated sources with the checked-in files, newline-normalized (`.gitattributes` is `text=auto`): same
   file set (an extra or missing file fails), same content.
6. `XPANDABLES_REGENERATE=1`: write every generated file (CRLF, UTF-8), delete stale ones, and pass. Developer loop:
   change a hand-written overload or the SDK → run the test with the variable → review and commit the `.g.cs`
   diff → the library build and the public-API snapshot confirm it.

Other generator tests (stub compilations, same style as `ServiceRegistrationGeneratorTests`): XPG001 when a ThenBy
overload is missing; XPG002 non-partial owner; XPG003 missing `AsyncEnumerable`; XPG004 duplicate owner; a
hand-written overload with the same key and different parameter names suppresses exactly that overload; each
emitted signature equals the BCL display string after receiver/return substitution (parameters, defaults,
nullability, constraints, tuple names); crefs resolve with `DocumentationMode.Diagnose`.

### 4.7 Why the paged overload always wins

- **One candidate set.** The paged classes live in `System.Linq`, like `AsyncEnumerable`; extension lookup stops at
  the first scope with an applicable candidate (ECMA-334 §12.8.10.3), and one `using System.Linq;` imports both.
- **Better function member (§12.6.4.3).** A generated overload is the BCL signature with receiver and return
  substituted; inference yields the same type arguments, so non-receiver parameters tie. Interface receiver: identity
  beats the reference conversion to `IAsyncEnumerable<T>` (§12.6.4.4). Class receiver: `IAsyncPagedEnumerable<T>`
  converts to `IAsyncEnumerable<T>` but not back, so it is the better target (§12.6.4.5). Strictly better, no cast,
  no tie-breaker; the ordered pair likewise.
- **One-argument EXTRA overloads** beside `(…, comparer = null)`: the "no default substituted" tie-breaker picks the
  EXTRA, which forwards: no ambiguity.
- **Named arguments now bind the paged overload**: aligned overloads carry the BCL names (the pre-alignment
  degrade of `paged.Concat(second: x)` to the BCL is gone); the hidden EXTRA forwarders keep `other`.
- **Outside the guarantee:** static call syntax `AsyncEnumerable.Where(paged, p)`; a receiver whose static type is
  `IAsyncEnumerable<T>`; closer-scope extensions (caller namespace, nearer using, `using static`). Ix
  `System.Linq.Async` sits in the same scope and loses. Method groups and lambdas are separated by delegate arity
  (`(x)`, `(x,i)`, `(x,ct)`, `(x,i,ct)`); query syntax lowers to the same calls.

### 4.8 Coverage and public-API snapshot (System.AsyncPaged.Tests)

- **Overload-level coverage** replaces the name-level `BclOperatorCoverageTests`: reflection over
  `AsyncEnumerable` (3.0 filter) and the compiled paged classes, same key as 4.3 (reimplemented in ~30 lines of
  test code); asserts all 93 BCL overloads have a paged counterpart and names the missing ones. It would have caught
  the 4 MISS overloads and catches an unregenerated file.
- **Snapshot**: `PublicApiGenerator` (test-only package) → normalized → compared with
  `PublicApi/Xpandables.AsyncPaged.approved.txt`; on mismatch writes `.received.txt` and fails. Baseline committed
  first, from the untouched code. C# 14 extension blocks (`ArgumentType`) are rendered in whatever stable form the
  tool produces.

**Expected public-API diff** (every line maps to 3.1, 3.3, 3.4, Lot 1.3 or Lot 5; no declaring type or return type
of an existing member changes; nothing removed):
- the 47 SIG signature lines (names, defaults, `notnull`, `?`);
- the 6 ordered signatures (`comparer = null`; `T` for Order/OrderDescending);
- +4 async ordering overloads (OrderBy/OrderByDescending/ThenBy/ThenByDescending);
- `[EditorBrowsable(Never)]` on 19 EXTRA forwarders and 3 aliases; `notnull` removed on 5 EXTRA overloads;
- receiver rename on the 3 `With*Pagination` methods;
- +10 Lot 5 overloads; +1 `AsyncPagedEnumerable.Create(IQueryable, totalCountAsync, …)`;
- `partial` does not appear in metadata; the owner attribute is `[Conditional]` and absent.

## Lot 5 — Windowing and EXTRA additions (`WindowingExtensions.cs`)

- **WindowedMin/Max** (Win:283, Win:346): replace `LinkedList<(int Index, TValue Value)>` (one node allocated per
  element) by a monotonic deque in a ring buffer of `windowSize` slots (head/count indices, array allocated once
  per enumeration). Comparison through `IComparer<TValue>` (`comparer ?? Comparer<TValue>.Default`); the constrained
  overloads forward with `comparer: null`, so null values stop throwing.
- **Additive overloads** (all Wrap-based, CT flowed to the selector, arity-distinct from the sync lambdas so no
  ambiguity):

| Overload | Selector / func |
|---|---|
| WindowedSum ×3 | `Func<TSource, CancellationToken, ValueTask<int>>`, `…<long>`, `…<double>` |
| WindowedAverage | `Func<TSource, CancellationToken, ValueTask<double>>` |
| WindowedMin, WindowedMax | `(source, windowSize, Func<TSource, TValue> selector, IComparer<TValue>? comparer = null)`, no constraint |
| WindowedMin, WindowedMax | `(source, windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue>? comparer = null)` |
| Pairwise | `Func<TSource, TSource, CancellationToken, ValueTask<TResult>>` |
| Scan | `(source, Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func)` |

- Docs from 3.3: overflow and rounding drift of the sums, `Scan(seed)` emits the seed first.
- Tests: each Windowed* overload equals a naive O(n·w) oracle over random inputs, window sizes 1..n+1; null values
  with the default comparer; custom comparer; async forms receive the enumeration token.

## Lot 6 — Documentation

- `BREAKING-CHANGES.md` `## 10.1.0`, a section "Xpandables.AsyncPaged 10.1.0" with one entry each (Before/After,
  Why, Migration): named-argument renames (3.1, one table old → new); ParamName/validation order (B21–B22); negative
  counts (B1–B4); ordering key evaluation incl. ThenBy (B6–B11); enumeration order (B12–B14); null keys
  (B15–B16); AggregateBy exception type (B17); Grouping type (B18); SelectMany null (B19); Take(Range) streaming
  (B20); `OrderBy(async)` return type (3.4); disposal forwarding and fan-out (3.5); `MaterializeAsync` pagination
  values (3.3); `WindowedMin/Max` null values (Lot 5); literal-`null` ambiguity of `Create` (1.3).
- `MIGRATION.md`: a "Migrating to Xpandables.AsyncPaged 10.1.0" table (changed → do instead).
- `CHANGELOG.md` v10.1.0: Fixed (Lots 1, 2, 3.5, Lot 5 allocation), Changed (alignment, ordered rebase, hidden
  overloads, version), Added (4 async ordering overloads, Lot 5 overloads, async count `Create`).
- `System.AsyncPaged/README.md`: BCL alignment statement, the 3.6 pagination table and sentence, disposal
  semantics, async count example, the 4.7 guarantee in short.
- `System.Generators/README.md`: `PagedOperatorGenerator` is a repo tool, not registered, run by the drift test;
  the regeneration workflow (4.6).
- `docs/superpowers/pending-adjustments.md`: rows below.

## Testing

| Lot | Tests |
|---|---|
| baseline | public-API snapshot of the untouched code committed first |
| 1 | strict TDD (table in Lot 1); existing `AsyncPagedDisposalTests` stay green |
| 2 | byte-by-byte split test; leak tests for Stream serialize/deserialize; existing JSON tests green |
| 3 | one `Aligned_<Operator>_<Case>` test per B-row (traces via a counting/tracking source); disposal: `p.Where(…)` disposes `p`, idempotent, chained `Where().Select()` disposes to the root, `Zip` does not dispose `second`, `Skip(0)` returns the same instance, an ordered chain disposes its source; ordering: `OrderBy(async).ThenBy(async).ThenByDescending(sync)` keeps pagination and returns `IOrderedAsyncPagedEnumerable`, strategy kept through async ThenBy, stub third-party ordered implementation → `NotSupportedException`, mixed sync/async keys stay stable; `BclParityExtensionsTests`, `OrderingExtensionsTests` green |
| 4 | drift test, generator diagnostic/fidelity tests (4.6), overload-level coverage and snapshot (4.8) |
| 5 | oracle tests (Lot 5) |

Every commit: `dotnet build System.AsyncPaged -c Release` (0 warnings), `dotnet build System.Generators -c Release`
(0 warnings), `dotnet test System.AsyncPaged.Tests -c Release`, `dotnet test System.Generators.Tests -c Release`.
End: DoD greps, dotnet-claude-kit `code-reviewer` on the full diff, `code-simplifier`, `ponytail-review`.

Out of scope (noted): `AsyncPagedFactoryEnumerable<T>` locking and mutable `_pagination`; keeping the source
strategy through operators (B24); an analyzer flagging `AsyncEnumerable.X(paged, …)`; generating the ThenBy family.

## Pending adjustments in other libraries (recorded, not done here)

Repo scan (`grep` of every project referencing System.AsyncPaged): no caller uses the renamed parameter names as
named arguments, `GroupBy`/`Join`/`Take`/`Skip` on a paged receiver, the hidden aliases or `MaterializeAsync`
outside System.AsyncPaged. Rows:

| Project | Location | API | Replacement |
|---|---|---|---|
| AspNetCore.AsyncPaged | AspNetCore.AsyncPaged/DependencyInjection/ServiceCollectionExtensions.cs:44 | doc "Adds asynchronous paged result support with Pagination headers" — no header is ever written (the pagination is in the JSON body, `AsyncPagedResult`) | Fix the doc (or implement the headers) during the AspNetCore.AsyncPaged review |
| AotProbe | AotProbe/Program.cs:164-169 | `paged.Where(…).OrderByDescending(…).ThenBy(…).Select(…)` now binds generated overloads and the rebased ordered type; ThenBy's key runs for every element (B10), output unchanged | No code change expected; re-publish the AOT probe and check zero IL warnings |
| System.Handlers | System.Handlers/ExceptionBehavior.cs:272 | `AsyncPagedEnumerable.Create(Impl(), PaginationAsync)` wraps `source` without forwarding its disposal, while the library now enforces the "wrappers forward disposal" contract (3.5) | Dispose `source` when the wrapper is disposed (e.g. own wrapper type, as `ScopedAsyncPagedEnumerable` does) |
