# System.AsyncPaged (Xpandables.AsyncPaged) re-review — generators — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's standing choice: inline execution by
> the plan author, one final whole-branch review on the most capable model). Steps use checkbox (`- [ ]`) syntax.

**Goal:** The paged LINQ operators are generated when System.AsyncPaged builds (no checked-in output, no drift test), and
the factory-based enumerable's `WithStrategy` views share one factory call and apply their own strategy.

**Architecture:** Branch `review/system-asyncpaged-generators`. Task 1 registers the gated generator and removes the
committed output; Task 2 fixes `AsyncPagedFactoryEnumerable<T>`; Task 3 documentation; Task 4 verification and review.

**Tech Stack:** .NET 10 / C# latest, Roslyn incremental generators (netstandard2.0), xUnit 2.9.3, PublicApiGenerator;
tests run in the `mcr.microsoft.com/dotnet/sdk:10.0` container.

**Spec:** `docs/superpowers/specs/2026-09-29-system-asyncpaged-generators-rereview-design.md` (decisions A1–A2).

## Global Constraints

- Version stays `10.1.0`; changes documented in BREAKING-CHANGES `## 10.1.0` and CHANGELOG
  (`### Xpandables.AsyncPaged — generators re-review`).
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`.
- System.AsyncPaged references System.Generators build-time only:
  `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" PrivateAssets="all" />`.
- The System.AsyncPaged public-API snapshot (`System.AsyncPaged.Tests/PublicApi`) must not change in Task 1.
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF (workspace `crlf.py`), Apache header on shipped files; commit
  trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Green after every commit: `green.sh` (System.Generators and System.AsyncPaged build with 0 warnings;
  System.Generators.Tests and System.AsyncPaged.Tests pass).

## Review Focus

1. **A compilation that references System.AsyncPaged** (Xpandables.Data, Handlers, AspNetCore.AsyncPaged, any app) gets
   no paged operator and no XPG diagnostic from the now-registered generator. Tested by Task 1
   `ConsumerOfAsyncPaged_GetsNothing`.
2. **A compilation without System.AsyncPaged at all** gets no XPG003 ("required type not found"). Tested by Task 1
   `UnrelatedCompilation_GetsNothing`.
3. **The root enumerable's behavior is unchanged**: `ReadFromJsonAsAsyncPagedEnumerable(..., strategy)` still enumerates
   with the strategy given to the reader (the root must not impose its own default). Tested by Task 2
   `Root_KeepsTheInnerStrategy`.
4. **Concurrent first use from two views** runs the factory once. Tested by Task 2 `ConcurrentFirstUse_OneFactoryCall`.
5. **Disposing one view, then using another** throws `ObjectDisposedException` instead of reading a disposed inner.
   Tested by Task 2 `DisposedView_OtherViewThrows`.

---

### Task 0: Workspace

- [ ] Run `sdd-workspace` for this plan. The ledger's first line is
  `# SDD ledger — plan: docs/superpowers/plans/2026-09-29-system-asyncpaged-generators-rereview.md`.
- [ ] Copy `green.sh` and `crlf.py` from `.superpowers/sdd/2026-09-29-system-net-generators-rereview/`. Set `W` to the new
  workspace, `LIBS` to `System.Generators/System.Generators.csproj System.AsyncPaged/System.AsyncPaged.csproj`, and `TESTS` to
  `System.Generators.Tests/System.Generators.Tests.csproj System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj`.
- [ ] Run `green.sh` and record the baseline in the ledger. No commit.

### Task 1: Operators generated at build time

**Files:** modify `System.Generators/PagedOperatorGenerator.cs` (`[Generator]`, gated pipeline),
`System.Generators/PagedOperatorGenerator.Parser.cs` (an empty `GenerationPlan`),
`System.AsyncPaged/System.AsyncPaged.csproj` (build-time reference), and `System.Generators.Tests/PagedOperatorGeneratorTests.cs`
(replace the drift test; add the gating tests); delete `System.AsyncPaged/System.Linq/Generated/*.PagedOperators.g.cs` (10 files);
modify `System.Generators.Tests/System.Generators.Tests.csproj` (keep `AsyncPagedSourceDir`, used by the new test).

**Pipeline:**

```csharp
[Generator]
public sealed partial class PagedOperatorGenerator : IIncrementalGenerator
{
	internal const string OwnersStep = "PagedOperatorOwners";

	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		// Gated on the owner attribute in this compilation's own source: only System.AsyncPaged declares it (internal,
		// [Conditional]), so a compilation that merely references System.AsyncPaged — or none at all — generates nothing.
		IncrementalValueProvider<ImmutableArray<bool>> owners = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				"System.Linq.OwnsPagedOperatorsAttribute",
				static (node, _) => node is ClassDeclarationSyntax,
				static (_, _) => true)
			.WithTrackingName(OwnersStep)
			.Collect();

		IncrementalValueProvider<GenerationPlan> plan = owners
			.Combine(context.CompilationProvider)
			.Select(static (input, cancellationToken) => input.Left.IsEmpty
				? GenerationPlan.Empty
				: Parser.Parse(input.Right, cancellationToken));

		context.RegisterSourceOutput(plan, static (spc, generationPlan) => Emitter.Emit(spc, generationPlan));
	}
}
```

`GenerationPlan.Empty` is `new(new([]), new([]))`, a static property on the record.

- [ ] **RED tests** (`PagedOperatorGeneratorTests`):
  - `IsRegistered`: `typeof(PagedOperatorGenerator)` carries `Microsoft.CodeAnalysis.GeneratorAttribute`.
  - `UnrelatedCompilation_GetsNothing`: a compilation with a plain class and corlib only. Running the generator gives no
    source and no diagnostic. Today it reports XPG003.
  - `ConsumerOfAsyncPaged_GetsNothing`: a compilation that references the System.AsyncPaged assembly
    (`typeof(System.Collections.Generic.IAsyncPagedEnumerable<>).Assembly.Location`) and the BCL, with a class using
    `IAsyncPagedEnumerable<int>`. Running the generator gives no source and no diagnostic. Today it emits
    `PagedOperatorExtensions` for every operator.
  - Run: `green.sh "FullyQualifiedName~PagedOperatorGeneratorTests"`. Expected: those three fail. Other existing tests
    that build compilations without an owner (XPG003 cases) may now change: ledger each one and adapt it by adding an
    owner-annotated class, so it still exercises its diagnostic.
- [ ] **GREEN:** apply the pipeline above. Replace `GeneratedPagedOperators_MatchTheCommittedFiles` with
  `GeneratedPagedOperators_CompileWithTheSources`. It keeps the input creation (`CreateInput(sourceDir, generatedDir, ...)`,
  where `generatedDir` no longer exists and the exclusion is harmless), `RunSystemTextJsonGenerator`, the "no generator
  diagnostic" assert, the "no error and no warning in generated trees" assert and the "emitted more than 0" guard. It
  drops the committed-file comparison, `RegenerateVariable` and the rewriting code.
- [ ] Delete the 10 committed files. Add the build-time `ProjectReference` to `System.AsyncPaged.csproj` (Global Constraints).
- [ ] Run `green.sh`. Expected:
  - 0 warnings: no duplicate definitions, because the committed files are gone.
  - The public-API snapshot test passes unchanged. If it fails, the generated surface differs from the committed one:
    fix the generator input (preprocessor symbols, JSON generator order), not the snapshot.
- [ ] Commit "Generate the paged LINQ operators when System.AsyncPaged builds (System.AsyncPaged re-review)".

### Task 2: `AsyncPagedFactoryEnumerable<T>` views share one factory call

**Files:** modify `System.AsyncPaged/AsyncPagedEnumerable.cs` (`AsyncPagedFactoryEnumerable<T>`) and
`System.AsyncPaged/AsyncPagedEnumerableFactory.cs` (the `Create(factory)` remark); test
`System.AsyncPaged.Tests/FactoryViewTests.cs` (new).

**Design:**
- A private nested `sealed class Source`: holds the factory, a `SemaphoreSlim`, the inner `IAsyncPagedEnumerable<T>?`,
  `volatile bool` initialized and `int` disposed. It exposes:
  - `ValueTask<IAsyncPagedEnumerable<T>> GetInnerAsync(CancellationToken)`: runs the factory once under the lock, throws
    `ObjectDisposedException` once disposed.
  - `void Dispose()`, `ValueTask DisposeAsync()`: dispose the inner and the lock, once.
- `AsyncPagedFactoryEnumerable<T>` holds `Source _source`, `PaginationStrategy _strategy` (reported before the inner
  exists), and `PaginationStrategy? _override`:
  - `null` for the root created by `Create(factory, strategy)`: it enumerates the inner as is, which is today's root
    behavior;
  - the requested strategy for a view.
  - The internal constructor `(factory, strategy)` creates a new `Source`. A private constructor `(Source, strategy, override)`
    serves views.
- `WithStrategy(strategy)` returns `this` when `_override == strategy`, else `new(_source, strategy, strategy)`.
- `GetPaginationAsync`: `inner = await _source.GetInnerAsync(ct)`, then `(_override is { } s ? inner.WithStrategy(s) : inner).GetPaginationAsync(ct)`.
- `Enumerator.MoveNextAsync`: `_inner ??= (_override is { } s ? inner.WithStrategy(s) : inner).GetAsyncEnumerator(token)`.
  `Strategy` reports `_inner?.Strategy ?? _override ?? _parent._strategy`.
- `Dispose`/`DisposeAsync` dispose the `Source`, shared by every view.
- Remarks on the class and on `Create(factory)`: "The factory is invoked once, on first use by any view, and shared by
  all views returned by `WithStrategy`; disposing any view disposes the shared sequence."

- [ ] **RED tests** (`FactoryViewTests`). A counting factory returns `AsyncPagedEnumerable.Create(items.ToAsyncEnumerable(),
  ct => ValueTask.FromResult(Pagination.Create(pageSize: 3, currentPage: 1, totalCount: 3)))` over `[1, 2, 3]`, with its
  default strategy (`Create<T>(IAsyncEnumerable<T> source, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, ...)`;
  `PaginationStrategy` members are `Manual`, `PageAware`, `ItemAware`, with aliases `None`, `PerPage` and `PerItem`). Tests:
  - `TwoViews_OneFactoryCall`: `root = AsyncPagedEnumerable.Create(countingFactory)`,
    `view = root.WithStrategy(PaginationStrategy.PerItem)`. `await root.GetPaginationAsync()`, then enumerate `view`.
    The factory count is 1.
  - `View_AppliesItsStrategy`: an enumerator of `view` reports `Strategy == PaginationStrategy.PerItem`.
  - `Root_KeepsTheInnerStrategy`: the factory returns an inner created with a non-default strategy. The root's
    enumerator reports the inner's strategy.
  - `ConcurrentFirstUse_OneFactoryCall`: 10 views, each run `GetPaginationAsync` concurrently with `Task.WhenAll`. The
    factory count is 1.
  - `DisposedView_OtherViewThrows`: dispose `view` asynchronously. `root.GetPaginationAsync()` throws
    `ObjectDisposedException`, and the inner reports that it was disposed (use a tracking inner; see
    `TrackingPagedSource.cs`).
  - `HttpContent_TwoViews_ReadOnce`: a `StreamContent` over a non-seekable stream holding a paged JSON body, in the
    format `JsonExtensionsTests` uses. `content.ReadFromJsonAsAsyncPagedEnumerable(typeInfo)` plus
    `.WithStrategy(...)`: pagination from one view and items from the other both succeed.
  - Run: `green.sh "FullyQualifiedName~FactoryViewTests"`. Expected: `TwoViews_OneFactoryCall`, `View_AppliesItsStrategy`,
    `ConcurrentFirstUse_OneFactoryCall`, `DisposedView_OtherViewThrows` and `HttpContent_TwoViews_ReadOnce` fail;
    `Root_KeepsTheInnerStrategy` passes (it pins today's root behavior).
- [ ] **GREEN** as designed. Run `green.sh` → PASS. Update the public-API snapshot only if the public surface changed;
  it should not.
- [ ] Mark the `pending-adjustments.md` System.AsyncPaged row resolved: its "Proposed fix" column gets "Fixed in the
  System.AsyncPaged generators re-review (2026-09-29)". The System.Handlers workaround stays until its own re-review.
- [ ] Commit "Share one factory call across AsyncPagedFactoryEnumerable views (System.AsyncPaged re-review)".

### Task 3: Documentation

- [ ] `System.AsyncPaged/README.md`: fix the JSON sample (`JsonSerializer.DeserializeAsyncPagedEnumerable(stream, typeInfo)`
  returns the enumerable synchronously; `httpContent.ReadFromJsonAsAsyncPagedEnumerable(typeInfo)`). Add an AOT section:
  JSON APIs take `JsonTypeInfo`/`JsonSerializerContext`; the paged operators are generated when the library builds; an
  `IQueryable` source runs through the caller's provider (an in-memory `AsQueryable()` inherits that provider's
  trimming and AOT behavior).
- [ ] `System.Generators/README.md`, paged operators section:
  - the generator is registered and runs when System.AsyncPaged builds, gated on `[OwnsPagedOperators]`;
  - remove "System.AsyncPaged does not reference System.Generators" and the `XPANDABLES_REGENERATE` instructions.
- [ ] BREAKING-CHANGES `## 10.1.0`: "`AsyncPagedFactoryEnumerable<T>` views share one factory call and apply their
  strategy (Xpandables.AsyncPaged)", with Before/After, **Why** and **Migration**. The migration: a caller that relied on
  each view re-running the factory creates a new enumerable per read.
- [ ] CHANGELOG: `### Xpandables.AsyncPaged — generators re-review`, and an `### Xpandables.Generators` line for the
  registered generator.
- [ ] Commit "Document the System.AsyncPaged generators re-review".

### Task 4: Final verification and review

- [ ] Run `green.sh`. Then build System.Data, System.Handlers and AspNetCore.AsyncPaged with
  `LIBS="System.Data/System.Data.csproj System.Handlers/System.Handlers.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj" TESTS= green.sh`.
  Expected: Data and Handlers have 0 warnings; AspNetCore.AsyncPaged fails only on its already-recorded rows. Also run
  `TESTS=System.Data.Tests/System.Data.Tests.csproj LIBS= green.sh`: the paged operators resolve for Data's paged tests.
- [ ] `git ls-files System.AsyncPaged/System.Linq/Generated` prints nothing.
- [ ] Final review on the most capable model: spec, plan, Review Focus, ledger rulings, read-only rules. Then the fix
  pass, the ledger, the memory update, and finishing-a-development-branch.
