# System.AsyncPaged (Xpandables.AsyncPaged) Review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the correctness bugs of Xpandables.AsyncPaged (state races, JSON boundary loss, leaks, disposal forwarding), align every BCL-mirroring paged LINQ operator with .NET 10 `System.Linq.AsyncEnumerable` (signatures and behaviour), generate those overloads from the BCL surface through a test-driven generator, and improve the EXTRA operators — released as 10.1.0.

**Architecture:** Lots applied in order on branch `review/system-asyncpaged`: setup + core fixes + JSON (Tasks 0-7); internal `PagedOperators.Wrap/WrapOrdered`, ordered type rebased on the BCL, `[OwnsPagedOperators]`, `PagedOperatorGenerator` (System.Generators, not registered) + drift test (8-14); per-family alignment with pinning tests, deletion of hand-written counterparts and regeneration of `System.Linq/Generated/*.PagedOperators.g.cs` (15-24); EXTRA forwarders, windowing, coverage + public-API snapshot, docs, final verification (25-32).

**Tech Stack:** .NET 10 / C# latest, xUnit 2.9.3, Roslyn (netstandard2.0, Microsoft.CodeAnalysis.CSharp 5.9.0, CSharpGeneratorDriver), System.Text.Json source generation, System.IO.Pipelines, PublicApiGenerator 11.5.4 (tests only).

**Spec:** `docs/superpowers/specs/2026-09-25-system-asyncpaged-review-design.md` (read it before any task).

## Global Constraints

- Version: System.AsyncPaged → `10.1.0` (AssemblyVersion/FileVersion `10.1.0.0`). Other projects unchanged.
- HARD RULE: no library project references System.Generators. Only System.Generators.Tests runs `PagedOperatorGenerator`; System.AsyncPaged builds from the committed `System.Linq/Generated/*.PagedOperators.g.cs`. `PagedOperatorGenerator` has no `[Generator]` attribute.
- Public NuGet: no public API is deleted; every signature/behaviour change is listed in BREAKING-CHANGES.md `## 10.1.0` (Before/After, **Why**, **Migration**) and MIGRATION.md.
- Never edit another library of the repo; record breakages in `docs/superpowers/pending-adjustments.md`.
- "Green" after every commit: `dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false` → 0 warnings, 0 errors; `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false` → all pass; from Task 11 on also `dotnet build System.Generators/System.Generators.csproj -c Release -p:GeneratePackageOnBuild=false` 0 warnings and `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false` all pass with `XPANDABLES_REGENERATE` unset.
- Regeneration command (only when a task says so): `XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"`.
- Code style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF, final newline; Apache header on new shipped .cs files; AnalysisMode=All with warnings as errors.
- Every commit ends with `Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>`; after committing, `git status --porcelain` shows only `?? .claude/`.
- FORBIDDEN git commands for every agent: stash, reset --hard, checkout/switch of another branch, clean, rebase, push.

## Review Focus

1. A single-pass source (e.g. a network stream) read by a paged sequence whose pagination and items are requested concurrently, or through a `WithStrategy` view → enumerated exactly once, both callers see the same data (Task 1).
2. A JSON response whose `pagination` object is split at any byte across reads → all items and the pagination are read (Task 3).
3. Disposing a derived sequence (`paged.Where(...).Select(...)`) disposes the source exactly once, but never the `second`/`inner` inputs; `Skip(0)` keeps identity (Task 8, Task 15).
4. `paged.OrderBy(async key).ThenBy(async key)` and every other BCL operator chained on a paged sequence compile without casts and return a paged sequence (Tasks 10, 13, 14, 29).
5. Negative counts on Take/Skip/TakeLast/SkipLast behave exactly like the BCL (empty / no-op) instead of throwing (Task 15).

---
## Lot 0/1/2 — Setup, core fixes, JSON

All commands run from the repository root `C:\Users\Kamersoft\Software\Xpandables.Net` in Git Bash
(`cd /c/Users/Kamersoft/Software/Xpandables.Net`). Every task below was dry-run on a scratch copy of the
repository (`git archive HEAD` of `d2a41fd6`): each "Expected: FAIL" was observed before the change and each
"Expected: PASS" after it. Baseline: `System.AsyncPaged.Tests` 626 tests passing; after Task 7: 1319 passing
(counts below are deltas, because other lots may add tests before or between these tasks).

"Full green check" (run at the end of every task, before committing):

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet build System.Generators/System.Generators.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: both builds `0 Warning(s)`, `0 Error(s)`; both test runs `Failed: 0`.

File conventions for edits: shipped `.cs` files are tabs, UTF-8 with BOM, CRLF — except
`System.AsyncPaged/AsyncPagedEnumerableFactory.cs`, which is indented with 4 spaces: keep its style.
`System.AsyncPaged.Tests/JsonExtensionsTests.cs`, `JsonPagedChunkedReadTests.cs` and
`PagedJsonRoundTripTests.cs` are indented with 4 spaces; `AsyncPagedEnumerableTests.cs` with tabs. Keep each
file's existing style. Commit trailers use the implementer's own model name.

Where docs are appended:
- CHANGELOG bullets: last lines of the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of
  `CHANGELOG.md` (created by Task 0), i.e. just above the empty line that precedes `## v10.0.15 - 2026-09-12`.
- BREAKING-CHANGES entries: end of the `## 10.1.0` section of `BREAKING-CHANGES.md`, i.e. just above the empty
  line that precedes `## 10.0.15`, as `### <title>` entries (the section's existing entry level).
- Pending adjustments: new row at the end of the table in `docs/superpowers/pending-adjustments.md`.

---

### Task 0: Version 10.1.0 and documentation anchors

**Files:**
- Modify: `System.AsyncPaged/System.AsyncPaged.csproj:52-55`
- Modify: `CHANGELOG.md` (insert before `## v10.0.15 - 2026-09-12`, line ~116)
- Modify: `BREAKING-CHANGES.md:5-6` (intro paragraph of `## 10.1.0`)
- Modify: `docs/superpowers/pending-adjustments.md:3-5` (intro paragraph)

**Interfaces:**
- Consumes: none
- Produces: Xpandables.AsyncPaged version 10.1.0; CHANGELOG subsection
  `### Xpandables.AsyncPaged — System.AsyncPaged review`; BREAKING-CHANGES `## 10.1.0` intro naming
  Xpandables.AsyncPaged (entries for this library are appended as `###` entries at the end of `## 10.1.0`);
  pending-adjustments intro covering both reviews. Every later task of the review appends to these.

No code change. No test.

- [ ] **Step 1: Baseline**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
grep -n "10.0.15" System.AsyncPaged/System.AsyncPaged.csproj
grep -n "Xpandables.AsyncPaged — System.AsyncPaged review" CHANGELOG.md ; echo "grep-exit=$?"
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: lines 52-55 (`Version`, `AssemblyVersion`, `FileVersion`, `PackageVersion`) show 10.0.15;
`grep-exit=1`; tests `Failed: 0` (626 passed at the baseline commit).

- [ ] **Step 2: Bump the version**

In `System.AsyncPaged/System.AsyncPaged.csproj` replace

```xml
    <Version>10.0.15</Version>
    <AssemblyVersion>10.0.15.0</AssemblyVersion>
    <FileVersion>10.0.15.0</FileVersion>
    <PackageVersion>10.0.15</PackageVersion>
```
with
```xml
    <Version>10.1.0</Version>
    <AssemblyVersion>10.1.0.0</AssemblyVersion>
    <FileVersion>10.1.0.0</FileVersion>
    <PackageVersion>10.1.0</PackageVersion>
```
Leave `PackageValidationBaselineVersion` (10.0.10) and every other project unchanged.

- [ ] **Step 3: CHANGELOG subsection**

In `CHANGELOG.md`, insert directly above the line `## v10.0.15 - 2026-09-12` (keep one empty line between the
end of the `### Xpandables.Net — System.Net review` bullets and the new heading, and one empty line after the new
bullet):

```markdown
### Xpandables.AsyncPaged — System.AsyncPaged review

- **Changed** the version of Xpandables.AsyncPaged to 10.1.0.

```

- [ ] **Step 4: BREAKING-CHANGES intro**

In `BREAKING-CHANGES.md`, under `## 10.1.0`, replace the paragraph

```markdown
Xpandables.Net and Xpandables.Generators 10.1.0 (System.Net review). Other libraries of the repository that
depend on a changed API are listed in [docs/superpowers/pending-adjustments.md](docs/superpowers/pending-adjustments.md).
```
with
```markdown
Xpandables.Net and Xpandables.Generators 10.1.0 (System.Net review), then Xpandables.AsyncPaged 10.1.0
(System.AsyncPaged review): the Xpandables.AsyncPaged entries follow the System.Net ones and their titles name
an Xpandables.AsyncPaged API. Other libraries of the repository that depend on a changed API are listed in
[docs/superpowers/pending-adjustments.md](docs/superpowers/pending-adjustments.md).
```
(The section's entries are `###` headings directly under `## 10.1.0`; a `### Xpandables.AsyncPaged` heading
would sit at the entry level, so the library is named in the intro instead.)

- [ ] **Step 5: Pending-adjustments intro**

In `docs/superpowers/pending-adjustments.md` replace

```markdown
Breakages in other libraries of the repository caused by the System.Net (Xpandables.Net) 10.1.0 review. The
review does not edit other projects: each row below is fixed during the review of the library that owns the
location, and the row is removed in that same change.
```
with
```markdown
Breakages in other libraries of the repository caused by the 10.1.0 reviews of System.Net (Xpandables.Net) and
System.AsyncPaged (Xpandables.AsyncPaged). A review does not edit other projects: each row below is fixed during
the review of the library that owns the location, and the row is removed in that same change.
```

- [ ] **Step 6: Full green check** (see the lot header). Expected: as stated there. Optional check:
`powershell -NoProfile -Command "[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path 'System.AsyncPaged/bin/Release/net10.0/Xpandables.AsyncPaged.dll')).Version.ToString()"` → `10.1.0.0`.

- [ ] **Step 7: Commit**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
git add System.AsyncPaged/System.AsyncPaged.csproj CHANGELOG.md BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
git commit -F - <<'EOF'
Set Xpandables.AsyncPaged to 10.1.0 and open its review docs

Adds the System.AsyncPaged review subsection to CHANGELOG and names the library
in the 10.1.0 intros of BREAKING-CHANGES and pending-adjustments.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: `git status --porcelain` prints only `?? .claude/`.

---

### Task 1: One lazily published pagination state; dispose cancels, waits, releases (Lot 1.1 + 1.2)

**Files:**
- Create (test): `System.AsyncPaged.Tests/AsyncPagedStateTests.cs`
- Modify: `System.AsyncPaged/AsyncPagedEnumerable.cs:18-285` (the whole `AsyncPagedEnumerable<T>` class;
  `AsyncPagedFactoryEnumerable<T>` below it is not touched)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none (internal constructors keep their current parameters and order)
- Produces:
  - `internal AsyncPagedEnumerable(IAsyncEnumerable<T> source, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, PaginationStrategy strategy = PaginationStrategy.None, IAsyncDisposable? owner = null)`
    — new trailing `owner` parameter: disposed (async) after `source` by `DisposeAsync`; by `Dispose` only when it
    implements `IDisposable`. This is the parameter `PagedOperators.Wrap` (Lot 3.5 / Lot 4) passes as
    `owner: source`. It is not exercised by a test in this task (no caller yet).
  - private nested `sealed record State(Pagination Pagination, List<T>? Items)` and
    `sealed class Core : IAsyncDisposable, IDisposable` (shared by `WithStrategy` views).
  - private constructor `AsyncPagedEnumerable(Core core, PaginationStrategy strategy)` used by `WithStrategy`.
  - Behaviour: `AsyncPagedEnumerable<T>` contains no `SemaphoreSlim`; `WithStrategy` views share source,
    pagination, lifetime and owner; disposing any view disposes them once.

- [ ] **Step 1: Write the failing tests**

Create `System.AsyncPaged.Tests/AsyncPagedStateTests.cs` (tabs, UTF-8 BOM, CRLF):

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the shared pagination state of <see cref="AsyncPagedEnumerable{T}"/>: computed once, shared by the views
/// of <see cref="IAsyncPagedEnumerable{T}.WithStrategy"/>, and released only after the computation has ended.
/// </summary>
/// <remarks>
/// Every test is ordered by <see cref="TaskCompletionSource"/> gates, never by delays.
/// </remarks>
public sealed class AsyncPagedStateTests
{
	[Fact]
	public async Task GetPagination_ConcurrentCallers_EnumerateTheSourceOnce()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new GatedSource([1, 2, 3], gate.Task);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

		Task<Pagination>[] callers = [.. Enumerable.Range(0, 32).Select(_ => Task.Run(() => sut.GetPaginationAsync()))];
		await source.Started;
		gate.SetResult();

		Pagination[] results = await Task.WhenAll(callers);

		Assert.All(results, result => Assert.Equal(3, result.TotalCount));
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task GetPagination_ThenEnumerate_EnumeratesTheSourceOnce()
	{
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

		Pagination pagination = await sut.GetPaginationAsync();
		List<int> items = await ReadAllAsync(sut);

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task Enumerate_WhilePaginationIsPending_EnumeratesTheSourceOnce()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new GatedSource([1, 2, 3], gate.Task);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(source);

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await source.Started;

		// The materialization holds the source's first MoveNextAsync: the enumeration starts while it is pending.
		Task<List<int>> items = ReadAllAsync(sut);
		gate.SetResult();

		Assert.Equal([1, 2, 3], await items);
		Assert.Equal(3, (await pagination).TotalCount);
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task WithStrategy_View_SharesTheMaterializedItems()
	{
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> view = AsyncPagedEnumerable.Create(source).WithStrategy(PaginationStrategy.ItemAware);

		Pagination pagination = await view.GetPaginationAsync();
		List<int> items = await ReadAllAsync(view);

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal([1, 2, 3], items);
		Assert.Equal(1, source.Enumerations);
	}

	[Fact]
	public async Task WithStrategy_DisposingTheViewAndTheOriginal_DisposesTheSourceOnce()
	{
		var source = new GatedSource([1]);
		IAsyncPagedEnumerable<int> original = AsyncPagedEnumerable.Create(source);
		IAsyncPagedEnumerable<int> view = original.WithStrategy(PaginationStrategy.PageAware);

		await view.DisposeAsync();
		await original.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => original.GetPaginationAsync());
	}

	[Fact]
	public async Task GetPagination_AfterAFaultedAttempt_Recomputes()
	{
		int calls = 0;
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			AsyncEnumerable.Range(0, 3),
			_ =>
			{
				if (++calls == 1)
				{
					throw new InvalidOperationException("first attempt");
				}

				return ValueTask.FromResult(Pagination.FromTotalCount(3));
			});

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetPaginationAsync());
		Pagination second = await sut.GetPaginationAsync();

		Assert.Equal(3, second.TotalCount);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task DisposeAsync_CancelsThenWaitsForTheInFlightComputation()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CancellationToken factoryToken = default;
		var source = new GatedSource([1, 2, 3]);
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			source,
			async token =>
			{
				factoryToken = token;
				started.SetResult();

				// Ignores the token on purpose: the computation outlives the cancellation request.
				await gate.Task;
				return Pagination.FromTotalCount(3);
			});

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await started.Task;

		ValueTask disposal = sut.DisposeAsync();

		Assert.True(factoryToken.IsCancellationRequested);
		Assert.False(disposal.IsCompleted);
		Assert.Equal(0, source.DisposeCount);

		gate.SetResult();
		await disposal;

		Assert.Equal(1, source.DisposeCount);
		Assert.Null(await Record.ExceptionAsync(() => pagination));
	}

	[Fact]
	public async Task Dispose_ReleasesTheSourceAfterTheInFlightComputation()
	{
		TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CancellationToken factoryToken = default;
		var source = new GatedSource([1, 2, 3]);
		var sut = (AsyncPagedEnumerable<int>)AsyncPagedEnumerable.Create(
			source,
			async token =>
			{
				factoryToken = token;
				started.SetResult();
				await gate.Task;
				return Pagination.FromTotalCount(3);
			});

		Task<Pagination> pagination = sut.GetPaginationAsync();
		await started.Task;

		sut.Dispose();

		Assert.True(factoryToken.IsCancellationRequested);
		Assert.Equal(0, source.DisposeCount);

		gate.SetResult();
		await source.Disposed.WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(1, source.DisposeCount);
		Assert.Null(await Record.ExceptionAsync(() => pagination));
	}

	private static async Task<List<int>> ReadAllAsync(IAsyncPagedEnumerable<int> source)
	{
		List<int> items = [];
		await foreach (int item in source)
		{
			items.Add(item);
		}

		return items;
	}

	/// <summary>
	/// Counts its enumerations and disposals; when given a gate, every enumeration waits on it (ignoring the
	/// token) before yielding its first item.
	/// </summary>
	private sealed class GatedSource(int[] items, Task? gate = null) : IAsyncEnumerable<int>, IAsyncDisposable, IDisposable
	{
		private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private int _enumerations;
		private int _disposeCount;

		public int Enumerations => Volatile.Read(ref _enumerations);

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public Task Started => _started.Task;

		public Task Disposed => _disposed.Task;

		public async IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _enumerations);
			_started.TrySetResult();

			if (gate is not null)
			{
				await gate;
			}

			foreach (int item in items)
			{
				yield return item;
			}
		}

		public ValueTask DisposeAsync()
		{
			Dispose();
			return default;
		}

		public void Dispose()
		{
			_ = Interlocked.Increment(ref _disposeCount);
			_disposed.TrySetResult();
		}
	}
}
```

- [ ] **Step 2: Run them — expected FAIL (5 of 8)**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AsyncPagedStateTests"
```
Expected: `Failed: 5, Passed: 3`:
- `Enumerate_WhilePaginationIsPending_EnumeratesTheSourceOnce` — `Assert.Equal() Failure` (Enumerations 2):
  `GetAsyncEnumerator` saw no materialized items yet and enumerated the source a second time.
- `WithStrategy_View_SharesTheMaterializedItems` — `Assert.Equal() Failure` (Enumerations 2): the view's
  pagination factory filled the *original* instance's `_materializedItems`.
- `WithStrategy_DisposingTheViewAndTheOriginal_DisposesTheSourceOnce` — `Assert.Equal() Failure` (DisposeCount 2).
- `DisposeAsync_CancelsThenWaitsForTheInFlightComputation` — `Assert.False() Failure`: disposal completed
  synchronously while the factory was still running.
- `Dispose_ReleasesTheSourceAfterTheInFlightComputation` — `Assert.Equal() Failure` (DisposeCount 1): the source
  was released while the computation was running.

The 3 passing tests (`ConcurrentCallers`, `ThenEnumerate`, `AfterAFaultedAttempt`) are regression guards for
behaviour the rewrite must keep (spec table 1.1 rows 1, 2a and 4).

- [ ] **Step 3: Rewrite `AsyncPagedEnumerable<T>`**

In `System.AsyncPaged/AsyncPagedEnumerable.cs` keep lines 1-17 (license header and the empty line after it).
Replace everything from line 18 `namespace System.Collections.Generic;` down to and including the `}` that closes
`public sealed class AsyncPagedEnumerable<T>` (line ~285, the last `}` before the `/// <summary>` whose text is
"Provides an asynchronously paged enumerable that uses a factory function to lazily initialize the underlying")
with the code below. Leave one empty line between it and that `/// <summary>`; `AsyncPagedFactoryEnumerable<T>`
stays byte-for-byte unchanged (out of scope per the spec).

```csharp
using System.Runtime.CompilerServices;

namespace System.Collections.Generic;

/// <summary>
/// Represents an asynchronous, paged enumerable over a sequence with lazy pagination metadata computation.
/// </summary>
/// <remarks>
/// The pagination is computed once, by the first caller, under the lifetime of the instance, and shared by every
/// caller and by every view returned by <see cref="WithStrategy"/>. For a source created without a pagination
/// factory the computation materializes the source; an enumeration that starts while it is in flight waits for it
/// and yields the materialized items, so the source is enumerated once. Requesting the pagination after an
/// enumeration of such a source has started enumerates the source again.
/// </remarks>
/// <typeparam name="T">The type of elements in the sequence.</typeparam>
public sealed class AsyncPagedEnumerable<T> : IAsyncPagedEnumerable<T>, IAsyncDisposable, IDisposable
{
	private readonly Core _core;
	private readonly PaginationStrategy _strategy;

	/// <summary>
	/// Initializes a new instance of the <see cref="AsyncPagedEnumerable{T}"/> class with an async enumerable source.
	/// </summary>
	/// <remarks>
	/// This constructor is designed for scenarios where pagination metadata can be provided via a factory function.
	/// The pagination state is computed lazily when <see cref="GetPaginationAsync"/> is called.
	/// </remarks>
	/// <param name="source">The asynchronous enumerable representing the data source. Cannot be <see langword="null"/>.</param>
	/// <param name="paginationFactory">A factory function that creates <see cref="Pagination"/> metadata.
	/// If null, the source is materialized and its count becomes the pagination.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <param name="owner">An optional sequence this instance owns: disposed after <paramref name="source"/>.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IAsyncEnumerable<T> source,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None,
		IAsyncDisposable? owner = null)
	{
		ArgumentNullException.ThrowIfNull(source);

		_core = paginationFactory is null
			? new Core(source, null, async token => Materialized(await source.ToListAsync(token).ConfigureAwait(false)), true, owner)
			: new Core(source, null, async token => new State(await paginationFactory(token).ConfigureAwait(false), null), false, owner);
		_strategy = strategy;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="AsyncPagedEnumerable{T}"/> class with a queryable source.
	/// </summary>
	/// <remarks>
	/// This constructor is designed for IQueryable sources where pagination metadata can be extracted from
	/// the query expression or via a custom factory.
	/// </remarks>
	/// <param name="query">The queryable data source. Cannot be <see langword="null"/>.</param>
	/// <param name="cursorOptions">Optional cursor metadata used to drive continuation token formatting.</param>
	/// <param name="paginationFactory">A factory function that creates <see cref="Pagination"/> metadata.
	/// If null, pagination will be inferred from the query.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IQueryable<T> query,
		CursorOptions<T>? cursorOptions = null,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None)
	{
		ArgumentNullException.ThrowIfNull(query);

		Func<CancellationToken, ValueTask<Pagination>> factory =
			paginationFactory ?? QueryablePaginationFactory(query, cursorOptions);
		_core = new Core(null, query, async token => new State(await factory(token).ConfigureAwait(false), null), false, null);
		_strategy = strategy;
	}

	private AsyncPagedEnumerable(Core core, PaginationStrategy strategy)
	{
		_core = core;
		_strategy = strategy;
	}

	/// <inheritdoc/>
	/// <remarks>The returned view shares the source, the computed pagination and the lifetime of this instance:
	/// disposing any of them disposes the shared state once.</remarks>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		_strategy == strategy ? this : new AsyncPagedEnumerable<T>(_core, strategy);

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		// One read: the items and the pagination handed to the enumerator come from the same moment.
		Task<State>? state = _core.PublishedState;
		Pagination initial = state is { IsCompletedSuccessfully: true } ? state.Result.Pagination : Pagination.Empty;

		IAsyncEnumerator<T> enumerator = _core switch
		{
			{ Queryable: { } query } => query.ToAsyncEnumerable().GetAsyncEnumerator(cancellationToken),
			{ Materializes: true } when state is { IsFaulted: false, IsCanceled: false } =>
				EnumerateMaterializedAsync(state, cancellationToken).GetAsyncEnumerator(cancellationToken),
			_ => _core.Source!.GetAsyncEnumerator(cancellationToken)
		};

		return AsyncPagedEnumerator.Create(enumerator, initial, _strategy, cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(_core.IsDisposed, this);

		// The shared computation runs under the instance lifetime; each caller observes only its own token.
		State state = await _core.GetStateAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
		return state.Pagination;
	}

	/// <inheritdoc/>
	/// <remarks>Cancels the in-flight pagination computation and releases the source once that computation has
	/// ended.</remarks>
	public void Dispose() => _core.Dispose();

	/// <inheritdoc/>
	/// <remarks>Cancels the in-flight pagination computation, waits for it to end, then releases the source.</remarks>
	public ValueTask DisposeAsync() => _core.DisposeAsync();

	private static State Materialized(List<T> items) =>
		new(Pagination.Create(pageSize: items.Count, currentPage: items.Count > 0 ? 1 : 0, totalCount: items.Count), items);

	private static async IAsyncEnumerable<T> EnumerateMaterializedAsync(
		Task<State> state,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		State completed = await state.WaitAsync(cancellationToken).ConfigureAwait(false);
		foreach (T item in completed.Items!)
		{
			yield return item;
		}
	}

	private static Func<CancellationToken, ValueTask<Pagination>> QueryablePaginationFactory(
		IQueryable<T> queryable,
		CursorOptions<T>? cursorOptions)
	{
		(IQueryable<T>? normalizedQuery, int? skip, int? take) = QueryPaginationNormalizer.Normalize(queryable);
		return async cancellationToken =>
		{
			cancellationToken.ThrowIfCancellationRequested();
			long totalCountLong = normalizedQuery.LongCount();
			int? totalCount = totalCountLong switch
			{
				< 0 => null,
				> int.MaxValue => int.MaxValue,
				_ => (int)totalCountLong
			};

			int pageSize = take ?? 0;
			string? cursorToken = cursorOptions?.FormatAppliedToken();
			string? continuationToken = !string.IsNullOrWhiteSpace(cursorToken)
				? $"cursor:{cursorToken}"
				: (skip, take) switch
				{
					(not null and > 0, not null and > 0) => $"offset:{skip.Value + take.Value}",
					_ => null
				};

			int currentPage = (take, skip) switch
			{
				(not null and > 0, not null and >= 0) => (skip.Value / take.Value) + 1,
				_ => pageSize > 0 ? 1 : 0
			};

			return Pagination.Create(pageSize, currentPage, continuationToken: continuationToken, totalCount);
		};
	}

	// Items is set only when the source was materialized to count it.
	private sealed record State(Pagination Pagination, List<T>? Items);

	/// <summary>
	/// The state shared by an instance and the views returned by <see cref="WithStrategy"/>.
	/// </summary>
	private sealed class Core(
		IAsyncEnumerable<T>? source,
		IQueryable<T>? queryable,
		Func<CancellationToken, ValueTask<State>> compute,
		bool materializes,
		IAsyncDisposable? owner) : IAsyncDisposable, IDisposable
	{
		private readonly CancellationTokenSource _lifetime = new();
		private Task<State>? _state;
		private int _disposed;

		public IAsyncEnumerable<T>? Source => source;

		public IQueryable<T>? Queryable => queryable;

		public bool Materializes => materializes;

		public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

		public Task<State>? PublishedState => Volatile.Read(ref _state);

		public Task<State> GetStateAsync()
		{
			Task<State>? current = Volatile.Read(ref _state);
			if (current is { IsFaulted: false, IsCanceled: false })
			{
				return current;
			}

			// Publish before computing: only the caller that wins the exchange runs the computation, so a
			// single-pass source is consumed once. A faulted or cancelled attempt is the comparand, so the
			// next call replaces it with a new attempt.
			TaskCompletionSource<State> published = new(TaskCreationOptions.RunContinuationsAsynchronously);
			Task<State>? winner = Interlocked.CompareExchange(ref _state, published.Task, current);
			if (!ReferenceEquals(winner, current))
			{
				return winner!;
			}

			_ = ComputeAsync().ContinueWith(
				static (computed, target) => ((TaskCompletionSource<State>)target!).TrySetFromTask(computed),
				published,
				CancellationToken.None,
				TaskContinuationOptions.ExecuteSynchronously,
				TaskScheduler.Default);

			return published.Task;
		}

		public async ValueTask DisposeAsync()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			await _lifetime.CancelAsync().ConfigureAwait(false);

			// The computation may still be enumerating the source: release nothing before it has ended. Its
			// outcome belongs to its callers.
			if (Volatile.Read(ref _state) is Task inFlight)
			{
				await inFlight.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
			}

			switch (source)
			{
				case IAsyncDisposable asyncDisposable:
					await asyncDisposable.DisposeAsync().ConfigureAwait(false);
					break;
				case IDisposable disposable:
					disposable.Dispose();
					break;
				default:
					break;
			}

			if (owner is not null)
			{
				await owner.DisposeAsync().ConfigureAwait(false);
			}

			_lifetime.Dispose();
		}

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			_lifetime.Cancel();

			if (Volatile.Read(ref _state) is { IsCompleted: false } inFlight)
			{
				_ = inFlight.ContinueWith(
					static (_, target) => ((Core)target!).Release(),
					this,
					CancellationToken.None,
					TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
			}
			else
			{
				Release();
			}
		}

		// Runs synchronously until the first incomplete await, and turns a synchronous throw into a faulted task.
		private async Task<State> ComputeAsync() => await compute(_lifetime.Token).ConfigureAwait(false);

		private void Release()
		{
			(source as IDisposable)?.Dispose();
			(owner as IDisposable)?.Dispose();
			_lifetime.Dispose();
		}
	}
}
```

Notes for the implementer (why it is shaped this way, do not add code for them):
- `TaskCompletionSource<T>.TrySetFromTask` exists on .NET 10 (verified); it carries a fault or a cancellation over
  unchanged.
- `await inFlight.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing)` is called on a variable typed `Task`
  (not `Task<State>`), which is what makes `SuppressThrowing` legal.
- A pending state is published before the computation starts, so the "enumerate while pending" path finds it.

- [ ] **Step 4: Run the new tests — expected PASS**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AsyncPagedStateTests|FullyQualifiedName~AsyncPagedDisposalTests|FullyQualifiedName~AsyncPagedEnumerableTests"
```
Expected: `Failed: 0, Passed: 35` (8 new + the existing disposal and enumerable tests, including
`GetPaginationAsync_FirstCallerCancelling_DoesNotPoisonLaterCallers` and
`GetPaginationAsync_ConcurrentCallers_AllObserveTheComputedValue`). In the dry run this filter was run 15 times in
a row with no failure.

- [ ] **Step 5: DoD check — no SemaphoreSlim in the class**

```bash
sed -n '/^public sealed class AsyncPagedEnumerable<T>/,/^public sealed class AsyncPagedFactoryEnumerable<T>/p' System.AsyncPaged/AsyncPagedEnumerable.cs | grep -c SemaphoreSlim
```
Expected: `0` (the remaining `SemaphoreSlim` of `AsyncPagedFactoryEnumerable<T>` is out of scope).

- [ ] **Step 6: Full green check.** Expected: 0 warnings; `System.AsyncPaged.Tests` +8 tests, `Failed: 0`.

- [ ] **Step 7: CHANGELOG** — append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection:

```markdown
- **Fixed** `AsyncPagedEnumerable<T>`: the pagination is computed once and published atomically (no more
  `SemaphoreSlim` pair); `GetAsyncEnumerator` no longer reads the pagination and the materialized items without
  synchronization. An enumeration that starts while the pagination of a factory-less `IAsyncEnumerable` source is
  being computed now waits for it instead of enumerating the source a second time.
- **Fixed** `AsyncPagedEnumerable<T>.WithStrategy` returned a view whose pagination materialized the source into
  the *original* instance, so `Create(singlePass).WithStrategy(x)` followed by the pagination and an enumeration
  consumed the source twice. Views now share the source, the pagination and the lifetime; disposing any of them
  disposes the source once.
- **Fixed** `AsyncPagedEnumerable<T>.DisposeAsync`/`Dispose` released the source while the pagination computation
  could still be enumerating it. Disposal now cancels the computation, waits for it to end (`Dispose` releases as
  its continuation), then disposes the source.
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged/AsyncPagedEnumerable.cs System.AsyncPaged.Tests/AsyncPagedStateTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Publish AsyncPagedEnumerable pagination once and dispose after it ends

One lazily published state replaces the two semaphores; WithStrategy views share it,
so a single-pass source is consumed once. Dispose cancels, waits, then releases.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 2: Asynchronous total count for `IQueryable` sources (Lot 1.3)

**Files:**
- Test: `System.AsyncPaged.Tests/AsyncPagedEnumerableTests.cs` (append two tests)
- Modify: `System.AsyncPaged/AsyncPagedEnumerable.cs` (queryable constructor, `QueryablePaginationFactory`)
- Modify: `System.AsyncPaged/AsyncPagedEnumerableFactory.cs` (new `Create` overload, doc of the existing one)
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: Task 1's `AsyncPagedEnumerable<T>` (queryable constructor and `QueryablePaginationFactory`).
- Produces:
  - `public static IAsyncPagedEnumerable<T> AsyncPagedEnumerable.Create<T>(IQueryable<T> query, Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync, CursorOptions<T>? cursorOptions = null, PaginationStrategy strategy = PaginationStrategy.Manual)`
    (the "+1 `AsyncPagedEnumerable.Create`" line of the expected public-API diff).
  - `internal AsyncPagedEnumerable(IQueryable<T> query, CursorOptions<T>? cursorOptions = null, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, PaginationStrategy strategy = PaginationStrategy.None, Func<IQueryable<T>, CancellationToken, ValueTask<long>>? totalCountAsync = null)`.
  - BREAKING-CHANGES entry for the literal-`null` CS0121 (Lot 6 must not add it again).

- [ ] **Step 1: Write the failing tests**

Append inside `public sealed class AsyncPagedEnumerableTests` (after the last test,
`EnumerationWithCancellationToken_Cancelled_ThrowsOperationCanceled`), tab-indented:

```csharp
	[Fact]
	public async Task Create_FromQueryable_WithAsyncCount_CountsTheNormalizedQueryOnce()
	{
		IQueryable<int> query = Enumerable.Range(1, 10).AsQueryable().Skip(2).Take(3);
		int calls = 0;
		IQueryable<int>? counted = null;

		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			query,
			(normalized, _) =>
			{
				calls++;
				counted = normalized;
				return new ValueTask<long>(normalized.LongCount());
			});

		Pagination first = await sut.GetPaginationAsync();
		Pagination second = await sut.GetPaginationAsync();
		Pagination synchronous = await AsyncPagedEnumerable.Create(query).GetPaginationAsync();

		Assert.Equal(1, calls);
		Assert.Equal(10, counted!.Count());
		Assert.Equal(synchronous, first);
		Assert.Equal(first, second);
		Assert.Equal([3, 4, 5], await sut.ToListAsync());
	}

	[Fact]
	public void Create_FromQueryable_WithNullAsyncCount_ThrowsArgumentNull()
	{
		Func<IQueryable<int>, CancellationToken, ValueTask<long>> totalCountAsync = null!;

		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
			() => AsyncPagedEnumerable.Create(new[] { 1 }.AsQueryable(), totalCountAsync));

		Assert.Equal("totalCountAsync", exception.ParamName);
	}
```

- [ ] **Step 2: Run — expected FAIL (compile error)**

```bash
dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: `error CS1660: Cannot convert lambda expression to type 'CursorOptions<int>'` and
`error CS1503: Argument 2: cannot convert from 'Func<IQueryable<int>, CancellationToken, ValueTask<long>>' to
'CursorOptions<int>?'` — the overload does not exist yet.

- [ ] **Step 3: Implement**

(a) In `System.AsyncPaged/AsyncPagedEnumerable.cs`, queryable constructor: replace

```csharp
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IQueryable<T> query,
		CursorOptions<T>? cursorOptions = null,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None)
	{
		ArgumentNullException.ThrowIfNull(query);

		Func<CancellationToken, ValueTask<Pagination>> factory =
			paginationFactory ?? QueryablePaginationFactory(query, cursorOptions);
```
with
```csharp
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <param name="totalCountAsync">Counts the query with <c>Skip</c>/<c>Take</c> removed when
	/// <paramref name="paginationFactory"/> is null. If null, the count is the synchronous <c>LongCount()</c>.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IQueryable<T> query,
		CursorOptions<T>? cursorOptions = null,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.None,
		Func<IQueryable<T>, CancellationToken, ValueTask<long>>? totalCountAsync = null)
	{
		ArgumentNullException.ThrowIfNull(query);

		Func<CancellationToken, ValueTask<Pagination>> factory =
			paginationFactory ?? QueryablePaginationFactory(query, cursorOptions, totalCountAsync);
```

(b) Same file, `QueryablePaginationFactory`: replace

```csharp
		IQueryable<T> queryable,
		CursorOptions<T>? cursorOptions)
	{
		(IQueryable<T>? normalizedQuery, int? skip, int? take) = QueryPaginationNormalizer.Normalize(queryable);
		return async cancellationToken =>
		{
			cancellationToken.ThrowIfCancellationRequested();
			long totalCountLong = normalizedQuery.LongCount();
```
with
```csharp
		IQueryable<T> queryable,
		CursorOptions<T>? cursorOptions,
		Func<IQueryable<T>, CancellationToken, ValueTask<long>>? totalCountAsync)
	{
		(IQueryable<T>? normalizedQuery, int? skip, int? take) = QueryPaginationNormalizer.Normalize(queryable);
		return async cancellationToken =>
		{
			cancellationToken.ThrowIfCancellationRequested();

			// The synchronous count blocks the calling thread on a database provider; totalCountAsync does not.
			long totalCountLong = totalCountAsync is null
				? normalizedQuery.LongCount()
				: await totalCountAsync(normalizedQuery, cancellationToken).ConfigureAwait(false);
```
The rest of the lambda (clamping to `int.MaxValue`, page size, continuation token, current page) is unchanged: it
is the one helper that turns `(count, skip, take, cursorOptions)` into the `Pagination` for both paths.

(c) In `System.AsyncPaged/AsyncPagedEnumerableFactory.cs` (4-space indentation), in the doc of the existing
`Create<T>(IQueryable<T> query, CursorOptions<T>? cursorOptions = null, …)`, replace

```csharp
    /// <remarks>The returned enumerable supports asynchronous iteration and paging, allowing efficient
    /// retrieval of large result sets. If a custom pagination factory is provided, it will be invoked for each
    /// enumeration to determine pagination behavior. This method does not execute the query until enumeration
    /// begins.</remarks>
```
with
```csharp
    /// <remarks>The returned enumerable supports asynchronous iteration and paging, allowing efficient
    /// retrieval of large result sets. If a custom pagination factory is provided, it will be invoked for each
    /// enumeration to determine pagination behavior. This method does not execute the query until enumeration
    /// begins.
    /// <para>Without a pagination factory, the total count is the synchronous <c>LongCount()</c> of the query with
    /// <c>Skip</c>/<c>Take</c> removed, which blocks the calling thread on a database provider. Use
    /// <see cref="Create{T}(IQueryable{T}, Func{IQueryable{T}, CancellationToken, ValueTask{long}}, CursorOptions{T}?, PaginationStrategy)"/>
    /// to count asynchronously.</para></remarks>
```

(d) Same file, directly after that method (after the line
`        new AsyncPagedEnumerable<T>(query, cursorOptions, paginationFactory, strategy);` and its empty line), insert:

```csharp
    /// <summary>
    /// Creates an asynchronous paged enumerable over the specified query whose total count is computed
    /// asynchronously.
    /// </summary>
    /// <remarks><paramref name="totalCountAsync"/> receives the query with its <c>Skip</c>/<c>Take</c> removed, as
    /// the synchronous path counts it, for example <c>(q, ct) =&gt; new ValueTask&lt;long&gt;(q.LongCountAsync(ct))</c>
    /// with Entity Framework Core. It is called once, when the pagination is first requested, with a token that is
    /// cancelled when the returned sequence is disposed. The page size, current page and continuation token are
    /// derived from the query as in
    /// <see cref="Create{T}(IQueryable{T}, CursorOptions{T}?, Func{CancellationToken, ValueTask{Pagination}}?, PaginationStrategy)"/>.
    /// </remarks>
    /// <typeparam name="T">The type of elements contained in the query and returned by the paged enumerable.</typeparam>
    /// <param name="query">The source query to enumerate asynchronously in pages. Cannot be null.</param>
    /// <param name="totalCountAsync">Counts the elements of the query without its <c>Skip</c>/<c>Take</c>. Cannot be null.</param>
    /// <param name="cursorOptions">Optional cursor pagination configuration applied when deriving continuation tokens.</param>
    /// <param name="strategy">The pagination strategy to apply.</param>
    /// <returns>An asynchronous paged enumerable that yields the elements of the query.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> or
    /// <paramref name="totalCountAsync"/> is null.</exception>
    public static IAsyncPagedEnumerable<T> Create<T>(
        IQueryable<T> query,
        Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync,
        CursorOptions<T>? cursorOptions = null,
        PaginationStrategy strategy = PaginationStrategy.Manual)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(totalCountAsync);

        return new AsyncPagedEnumerable<T>(query, cursorOptions, paginationFactory: null, strategy, totalCountAsync);
    }

```

- [ ] **Step 4: Run — expected PASS**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AsyncPagedEnumerableTests"
```
Expected: `Failed: 0` (the 2 new tests pass; the `cref`s resolve — a wrong one is CS1574 in the library build).

- [ ] **Step 5 (optional, verified in the dry run): the source-only ambiguity**

A throwaway file `System.AsyncPaged.Tests/Probe.cs` containing, inside a method taking `IQueryable<int> q`,
`AsyncPagedEnumerable.Create(q)`, `Create(q, cursorOptions: null)`, `Create(q, paginationFactory: _ => default)`,
`Create(q, (x, ct) => default)`, `Create(q, null)`, `Create(q, null, null)` builds with exactly two errors,
CS0121, on the two literal-`null` calls. Delete the file afterwards. `grep` of the repository finds no such call.

- [ ] **Step 6: Full green check.** Expected: 0 warnings; +2 tests, `Failed: 0`.

- [ ] **Step 7: BREAKING-CHANGES entry** (end of `## 10.1.0`):

```markdown
### `AsyncPagedEnumerable.Create(query, null)` is ambiguous

| Before | After |
|---|---|
| `AsyncPagedEnumerable.Create(query, null)` and `Create(query, null, null)` bound `Create(IQueryable<T>, CursorOptions<T>?, Func<CancellationToken, ValueTask<Pagination>>?, PaginationStrategy)` | error CS0121: ambiguous with the new `Create(IQueryable<T>, Func<IQueryable<T>, CancellationToken, ValueTask<long>>, CursorOptions<T>?, PaginationStrategy)` |

Calls without a literal `null` second argument — `Create(query)`, `Create(query, cursorOptions)`,
`Create(query, cursorOptions: null)`, `Create(query, paginationFactory: f)` — bind as before. Compiled binaries
are not affected.

**Why.** Without a pagination factory the total count is the synchronous `LongCount()` of the query, which blocks
the calling thread on a database provider. The new overload takes an asynchronous count delegate (for example EF
Core's `LongCountAsync`). A literal `null` converts to both `CursorOptions<T>?` and that delegate, so the compiler
cannot choose.

**Migration.** Drop the argument (`Create(query)`) or name it (`Create(query, cursorOptions: null)`).
```

- [ ] **Step 8: CHANGELOG** (append to the AsyncPaged subsection):

```markdown
- **Added** `AsyncPagedEnumerable.Create(IQueryable<T>, Func<IQueryable<T>, CancellationToken, ValueTask<long>>
  totalCountAsync, CursorOptions<T>? = null, PaginationStrategy = Manual)`: counts the `Skip`/`Take`-free query
  asynchronously instead of the blocking `LongCount()`. A literal `null` second argument to `Create(query, …)` is
  now ambiguous (CS0121). See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 9: Commit**

```bash
git add System.AsyncPaged/AsyncPagedEnumerable.cs System.AsyncPaged/AsyncPagedEnumerableFactory.cs System.AsyncPaged.Tests/AsyncPagedEnumerableTests.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -F - <<'EOF'
Add an asynchronous total-count overload of AsyncPagedEnumerable.Create

The delegate counts the Skip/Take-free query, so EF Core callers no longer block on
LongCount(). Both paths share one Pagination builder.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 3: JSON — pagination split across a read boundary (Lot 2 #1)

**Files:**
- Test: `System.AsyncPaged.Tests/JsonPagedChunkedReadTests.cs` (append a theory, its data and a `SplitStream`)
- Modify: `System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs` (items iterator ~293-311,
  pagination factory ~444-462, new helper before `TryReadArrayItems`)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: `TryDeserializeValue<TValue>` (existing, unchanged), `PaginationJsonContext.Default.Pagination`.
- Produces: `private static bool TryReadPagination(ref Utf8JsonReader reader, ReadOnlySequence<byte> buffer, Utf8JsonReader beforeName, out Pagination pagination)`
  in `JsonDeserializerExtensions`; test helper `SplitStream` (private nested class of `JsonPagedChunkedReadTests`).

- [ ] **Step 1: Write the failing test**

In `System.AsyncPaged.Tests/JsonPagedChunkedReadTests.cs` (4-space indentation), append inside the class, after
the method `Items_survive_a_split_anywhere_in_the_body`:

```csharp
    public static TheoryData<int, bool> EverySplitPointBothOrders
    {
        get
        {
            TheoryData<int, bool> data = [];

            for (int split = 1; split < Encoding.UTF8.GetByteCount(Payload); split++)
            {
                data.Add(split, true);
                data.Add(split, false);
            }

            return data;
        }
    }

    /// <summary>
    /// A split inside the pagination object used to lose it: the property name was committed before its value
    /// was complete, so the next read resumed inside the object and never saw the name again. Requested first,
    /// the pagination scan then walked over the whole items array as well.
    /// </summary>
    [Theory]
    [MemberData(nameof(EverySplitPointBothOrders))]
    public async Task Pagination_and_items_survive_a_split_anywhere_in_the_body(int firstReadLength, bool paginationFirst)
    {
        // The stream hands out exactly firstReadLength bytes on its first read, so the reader observes the
        // boundary at that offset whatever the scheduling.
        PipeReader reader = PipeReader.Create(new SplitStream(Encoding.UTF8.GetBytes(Payload), firstReadLength));
        IAsyncPagedEnumerable<JsonExtensionsTests.TestItem?> sut =
            JsonSerializer.DeserializeAsyncPagedEnumerable(reader, s_typeInfo);

        Pagination pagination = paginationFirst ? await sut.GetPaginationAsync() : default;

        var items = new List<JsonExtensionsTests.TestItem?>();
        await foreach (JsonExtensionsTests.TestItem? item in sut)
        {
            items.Add(item);
        }

        if (!paginationFirst)
        {
            pagination = await sut.GetPaginationAsync();
        }

        Assert.Equal(3, pagination.TotalCount);
        Assert.Equal(3, pagination.PageSize);
        Assert.Equal([1, 2, 3], items.ConvertAll(item => item!.Id));
    }

    /// <summary>Returns the first <c>firstReadLength</c> bytes on its first read and the rest afterwards.</summary>
    private sealed class SplitStream(byte[] data, int firstReadLength) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int end = _position < firstReadLength ? firstReadLength : data.Length;
            int length = Math.Min(buffer.Length, end - _position);
            data.AsSpan(_position, length).CopyTo(buffer);
            _position += length;
            return length;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
```
The theory covers every byte offset of the 340-byte payload (a superset of "every byte of the pagination object
±1"), in both orders: 678 cases. The deterministic `SplitStream` (instead of a `Pipe` fed from another task)
guarantees the reader sees the boundary exactly at the offset.

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~JsonPagedChunkedReadTests"
```
Expected: `Failed: 490` — every split from offset 14 (right after `{"pagination":`) to offset 258 (end of the
pagination object), in both orders: pagination-first yields no items and `TotalCount` null (the scan resumed inside
the object and walked the items); items-first yields the items but `TotalCount` null. The existing
`Items_survive_a_split_anywhere_in_the_body` cases pass.

- [ ] **Step 3: Implement**

In `System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs`:

(a) Items iterator: replace

```csharp
						while (!needMoreData && reader.Read())
						{
							if (reader.TokenType == JsonTokenType.PropertyName)
							{
								if (reader.ValueTextEquals(PaginationPropertyNameUtf8))
								{
									if (!reader.Read())
									{
										needMoreData = true;
										break;
									}

									if (!TryDeserializeValue(ref reader, buffer,
											PaginationJsonContext.Default.Pagination, out Pagination paginationValue))
									{
										needMoreData = true;
										break;
									}

									paginationCache = paginationValue;
								}
```
with
```csharp
						while (!needMoreData)
						{
							Utf8JsonReader beforeToken = reader;
							if (!reader.Read())
							{
								break;
							}

							if (reader.TokenType == JsonTokenType.PropertyName)
							{
								if (reader.ValueTextEquals(PaginationPropertyNameUtf8))
								{
									if (!TryReadPagination(ref reader, buffer, beforeToken, out Pagination paginationValue))
									{
										needMoreData = true;
										break;
									}

									paginationCache = paginationValue;
								}
```
(the rest of the loop body — `items` handling, `TrySkip`, top-level arrays, the trailing `if (needMoreData)` — is
unchanged; the commit code after the loop, `sharedState = reader.CurrentState;` and
`utf8Json.AdvanceTo(buffer.GetPosition(reader.BytesConsumed), buffer.End)`, now commits the rewound position).

(b) Pagination factory (`async ValueTask<Pagination> PaginationFactory`): replace

```csharp
					while (reader.Read())
					{
						if (reader.TokenType == JsonTokenType.PropertyName
							&& reader.ValueTextEquals(PaginationPropertyNameUtf8))
						{
							if (!reader.Read())
							{
								break;
							}

							if (TryDeserializeValue(ref reader, buffer,
									PaginationJsonContext.Default.Pagination, out Pagination paginationValue))
							{
								found = paginationValue;
								break;
							}

							break;
						}
					}
```
with
```csharp
					while (true)
					{
						Utf8JsonReader beforeToken = reader;
						if (!reader.Read())
						{
							break;
						}

						if (reader.TokenType == JsonTokenType.PropertyName
							&& reader.ValueTextEquals(PaginationPropertyNameUtf8))
						{
							if (TryReadPagination(ref reader, buffer, beforeToken, out Pagination paginationValue))
							{
								found = paginationValue;
							}

							break;
						}
					}
```

(c) Insert directly above `	private static bool TryReadArrayItems<TValue>(`:

```csharp
	/// <summary>
	/// Reads the value of the <c>pagination</c> property whose name the reader has just read.
	/// </summary>
	/// <remarks>
	/// When the value is not complete in <paramref name="buffer"/>, the reader is rewound to
	/// <paramref name="beforeName"/>, the copy taken before the property name was read, and <see langword="false"/>
	/// is returned. The caller then commits only up to the name, so the next read sees the name again together
	/// with the rest of the value. Committing past the name resumed inside the object, where the name never
	/// appears: the pagination was lost and, requested first, its scan walked over the items as well.
	/// </remarks>
	private static bool TryReadPagination(
		ref Utf8JsonReader reader,
		ReadOnlySequence<byte> buffer,
		Utf8JsonReader beforeName,
		out Pagination pagination)
	{
		if (reader.Read()
			&& TryDeserializeValue(ref reader, buffer, PaginationJsonContext.Default.Pagination, out pagination))
		{
			return true;
		}

		reader = beforeName;
		pagination = default;
		return false;
	}

```
The snapshot is a copy of the `Utf8JsonReader` struct — it holds exactly the spec's `(JsonReaderState,
BytesConsumed)` pair, and the existing commit code then uses it unchanged (same technique as `TryReadArrayItems`'
`elementStart`).

- [ ] **Step 4: Run — expected PASS**

Same command as Step 2. Expected: `Failed: 0` (1017 cases in the class).

- [ ] **Step 5: Full green check.** Expected: 0 warnings; +678 tests, `Failed: 0`.

- [ ] **Step 6: CHANGELOG** (append):

```markdown
- **Fixed** paged JSON deserialization lost the pagination when a read boundary fell inside the `pagination`
  object; requested before the items, the pagination scan also consumed every item, so the sequence came back
  empty with an empty pagination. The reader now rewinds to the property name and waits for the whole value.
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs System.AsyncPaged.Tests/JsonPagedChunkedReadTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Keep the paged JSON pagination when a read splits it

An incomplete pagination value now rewinds to its property name, so the next read
sees the name again. Both the items iterator and the pagination scan use one helper.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 4: JSON — `SerializeAsyncPaged(Stream, …)` completes its writer on every path (Lot 2 #2)

**Files:**
- Test: `System.AsyncPaged.Tests/JsonExtensionsTests.cs` (one test + `file sealed class TrackingStream`)
- Modify: `System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs:74-147` (two `Stream` overloads),
  `:150-255` (core)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none.
- Produces: `private static async Task SerializeAsyncPagedToStreamAsync<T>(Stream stream, IAsyncPagedEnumerable<T> paged, JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken)`;
  the core becomes `SerializeAsyncPagedCoreGenericAsync<T>(PipeWriter pipeWriter, IAsyncPagedEnumerable<T> paged, JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken)`
  (the `object output` switch and its `ArgumentException` are gone). Test helper
  `file sealed class TrackingStream : MemoryStream` (ctors `()` and `(byte[] buffer)`, property `bool Disposed`),
  file-scoped to `JsonExtensionsTests.cs`, reused by Task 5.

- [ ] **Step 1: Write the test**

In `System.AsyncPaged.Tests/JsonExtensionsTests.cs` (4-space indentation), append inside
`public sealed class JsonExtensionsTests`, after `DeserializeAsyncPagedEnumerable_EmptyArray_ReturnsNoItems`:

```csharp
    [Fact]
    public async Task SerializeAsyncPaged_ToStream_WhenTheSourceFaults_LeavesTheStreamOpen()
    {
        IAsyncPagedEnumerable<TestItem> paged = AsyncPagedEnumerable.Create(
            new FaultingAsyncEnumerable<TestItem>(),
            _ => ValueTask.FromResult(Pagination.Create(10, 1, totalCount: 3)));
        using var stream = new TrackingStream();

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            JsonSerializer.SerializeAsyncPaged(stream, paged, s_jsonTypeInfo));

        Assert.Equal("Fault on first item", ex.Message);
        Assert.False(stream.Disposed);
        Assert.Equal(0, stream.Length);
    }
```
and at the end of the file (after `file sealed class FaultingAsyncEnumerator<T>`):

```csharp

file sealed class TrackingStream : MemoryStream
{
    public TrackingStream()
    {
    }

    public TrackingStream(byte[] buffer)
        : base(buffer)
    {
    }

    public bool Disposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}
```

- [ ] **Step 2: Run — expected PASS (guard)**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~LeavesTheStreamOpen"
```
Expected: `Passed: 1` on the unfixed code as well. The leak is of the `StreamPipeWriter`'s pooled buffers: with
`leaveOpen: true`, `CompleteAsync(exception)` neither writes nor closes the stream, so completion is not
observable through the public API (verified in the dry run). The test pins the contract the fix must keep: the
exception escapes unchanged, the caller's stream is neither closed nor written to.

- [ ] **Step 3: Implement**

In `System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs`:

(a) In the two `Stream` overloads — `SerializeAsyncPaged<TValue>(Stream utf8Json, IAsyncPagedEnumerable<TValue>
pagedEnumerable, JsonTypeInfo<TValue> jsonTypeInfo, …)` and `SerializeAsyncPaged<TValue>(Stream utf8Json,
IAsyncPagedEnumerable<TValue> pagedEnumerable, JsonSerializerContext context, …)` — change
`return SerializeAsyncPagedCoreGenericAsync(` to `return SerializeAsyncPagedToStreamAsync(` (arguments unchanged).
The two `PipeWriter` overloads keep calling `SerializeAsyncPagedCoreGenericAsync`.

(b) Replace

```csharp
	private static async Task SerializeAsyncPagedCoreGenericAsync<T>(
		object output,
		IAsyncPagedEnumerable<T> paged,
```
with
```csharp
	private static async Task SerializeAsyncPagedToStreamAsync<T>(
		Stream stream,
		IAsyncPagedEnumerable<T> paged,
		JsonTypeInfo<T> jsonTypeInfo,
		CancellationToken cancellationToken)
	{
		// The writer belongs to this call: complete it on every path, or its pooled buffers leak whenever the
		// pagination, the enumeration or the serialization throws. The caller's stream stays open.
		PipeWriter pipeWriter = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));

		try
		{
			await SerializeAsyncPagedCoreGenericAsync(pipeWriter, paged, jsonTypeInfo, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			await pipeWriter.CompleteAsync(exception).ConfigureAwait(false);
			throw;
		}

		await pipeWriter.CompleteAsync().ConfigureAwait(false);
	}

	private static async Task SerializeAsyncPagedCoreGenericAsync<T>(
		PipeWriter pipeWriter,
		IAsyncPagedEnumerable<T> paged,
```

(c) In the core, delete this block (and the empty line after it):

```csharp
		PipeWriter pipeWriter;
		bool ownsPipeWriter = false;

		switch (output)
		{
			case PipeWriter providedPipe:
				pipeWriter = providedPipe;
				break;
			case Stream stream:
				pipeWriter = PipeWriter.Create(
					stream,
					new StreamPipeWriterOptions(leaveOpen: true));
				ownsPipeWriter = true;
				break;
			default:
				throw new ArgumentException("Output must be PipeWriter or Stream", nameof(output));
		}

```

(d) At the end of the core, replace

```csharp
		finally
		{
			await enumerator.DisposeAsync().ConfigureAwait(false);
		}

		if (ownsPipeWriter)
		{
			await pipeWriter.CompleteAsync().ConfigureAwait(false);
		}
	}
```
with
```csharp
		finally
		{
			await enumerator.DisposeAsync().ConfigureAwait(false);
		}
	}
```
The `PipeWriter` overloads still never complete the caller's writer.

- [ ] **Step 4: Run** — `--filter "FullyQualifiedName~JsonExtensionsTests|FullyQualifiedName~PagedJsonRoundTripTests"`.
Expected: `Failed: 0` (`SerializeAsyncPaged_ToStream_WritesJson`, `…_ToStream_WithJsonSerializerContext` prove
the success path still writes and completes).

- [ ] **Step 5: Full green check.** Expected: 0 warnings; +1 test, `Failed: 0`.

- [ ] **Step 6: CHANGELOG** (append):

```markdown
- **Fixed** `JsonSerializer.SerializeAsyncPaged(Stream, …)` completed its internal `PipeWriter` only on success;
  a throw from the pagination, the enumeration or the serialization leaked its pooled buffers. The writer is now
  completed on every path (with the exception when one escapes); the stream stays open.
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs System.AsyncPaged.Tests/JsonExtensionsTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Complete the Stream serializer's PipeWriter when serialization throws

The Stream overloads own their writer and complete it on every path; the core is
typed on PipeWriter and loses its object switch.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 5: JSON — a Stream-deserialized sequence releases its stream when disposed (Lot 2 #3)

**Files:**
- Test: `System.AsyncPaged.Tests/JsonExtensionsTests.cs` (two tests + one helper method)
- Modify: `System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs:71-76` (doc), `:161-182`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: `OwningAsyncPagedEnumerable<T>(IAsyncPagedEnumerable<T> inner, PipeReader reader)` (existing,
  internal); `TrackingStream` (Task 4).
- Produces: `private static OwningAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(Stream utf8Json, JsonTypeInfo<TValue> jsonTypeInfo, bool topLevelValues, PaginationStrategy strategy, CancellationToken cancellationToken)`
  (return type narrowed; CA1859 requires it). The public `Stream` overloads now return an
  `OwningAsyncPagedEnumerable<TValue?>` (static type unchanged: `IAsyncPagedEnumerable<TValue?>`).

- [ ] **Step 1: Write the failing tests**

Append inside `JsonExtensionsTests`, after the Task 4 test:

```csharp
    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_PaginationOnlyThenDispose_ClosesTheStream()
    {
        using var stream = new TrackingStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        Pagination pagination = await sut.GetPaginationAsync();
        await sut.DisposeAsync();

        Assert.Equal(3, pagination.TotalCount);
        Assert.True(stream.Disposed);
    }

    [Fact]
    public async Task DeserializeAsyncPagedEnumerable_FromStream_EnumeratedThenDisposed_DoesNotThrow()
    {
        using var stream = new TrackingStream(await SerializeTestPayloadAsync());
        IAsyncPagedEnumerable<TestItem?> sut = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, s_jsonTypeInfo);

        var items = new List<TestItem?>();
        await foreach (TestItem? item in sut)
        {
            items.Add(item);
        }

        // Enumerating to the end already released the stream; disposing afterwards completes the reader again.
        Assert.True(stream.Disposed);
        Assert.Null(await Record.ExceptionAsync(() => sut.DisposeAsync().AsTask()));
        Assert.Equal(3, items.Count);
    }

    private static async Task<byte[]> SerializeTestPayloadAsync()
    {
        using var buffer = new MemoryStream();
        await JsonSerializer.SerializeAsyncPaged(buffer, CreateTestPagedEnumerable(), s_jsonTypeInfo);
        return buffer.ToArray();
    }
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~DeserializeAsyncPagedEnumerable_FromStream"
```
Expected: `Failed: 1` — `…PaginationOnlyThenDispose_ClosesTheStream`, `Assert.True() Failure`: only the items
iterator completes the reader, and an iterator never enumerated has nothing to complete. The
`…EnumeratedThenDisposed…` test passes already (guard: the iterator's own completion must stay).

- [ ] **Step 3: Implement**

In `System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs`:

(a) Replace the Stream core

```csharp
	private static IAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(
		Stream utf8Json,
```
with
```csharp
	private static OwningAsyncPagedEnumerable<TValue?> DeserializeAsyncPagedEnumerableCore<TValue>(
		Stream utf8Json,
```
and, in the same method, replace

```csharp
		// Create PipeReader that will be disposed when enumeration completes
		var reader = PipeReader.Create(
			utf8Json,
			new StreamPipeReaderOptions(
				bufferSize: 32 * 1024,
				minimumReadSize: 4 * 1024,
				useZeroByteReads: true,
				leaveOpen: false));

		return DeserializeAsyncPagedEnumerableCore(reader, jsonTypeInfo, topLevelValues, strategy, cancellationToken,
			ownsPipeReader: true);
	}
```
with
```csharp
		// The reader owns the stream. The items iterator completes it once the items have been enumerated to the
		// end; the wrapper completes it when the sequence is disposed, so a sequence whose items are never
		// enumerated no longer keeps the stream open. Completing a reader twice is a no-op.
		var reader = PipeReader.Create(
			utf8Json,
			new StreamPipeReaderOptions(
				bufferSize: 32 * 1024,
				minimumReadSize: 4 * 1024,
				useZeroByteReads: true,
				leaveOpen: false));

		IAsyncPagedEnumerable<TValue?> inner = DeserializeAsyncPagedEnumerableCore(reader, jsonTypeInfo,
			topLevelValues, strategy, cancellationToken, ownsPipeReader: true);

		return new OwningAsyncPagedEnumerable<TValue?>(inner, reader);
	}
```
(Double completion of a `StreamPipeReader` was verified to be a no-op on .NET 10.)

(b) Fix the now-wrong doc of `DeserializeAsyncPagedEnumerable<TValue>(Stream utf8Json, bool topLevelValues, …)`:
replace

```csharp
		/// <remarks>The returned enumerable reads and deserializes items from the stream as they are
		/// requested, enabling efficient processing of large or paged JSON datasets. The caller is responsible for
		/// disposing the stream when enumeration is complete.</remarks>
```
with
```csharp
		/// <remarks>The returned enumerable reads and deserializes items from the stream as they are
		/// requested, enabling efficient processing of large or paged JSON datasets. The returned enumerable owns
		/// the stream: it is closed when the items have been enumerated to the end or when the enumerable is
		/// disposed, whichever comes first.</remarks>
```

- [ ] **Step 4: Run** — same command as Step 2. Expected: `Failed: 0` (6 passed).

- [ ] **Step 5: Full green check.** Expected: 0 warnings; +2 tests, `Failed: 0`.

- [ ] **Step 6: CHANGELOG** (append):

```markdown
- **Fixed** `JsonSerializer.DeserializeAsyncPagedEnumerable(Stream, …)` closed the stream only when the items
  were enumerated to the end; a sequence disposed after reading only its pagination kept the stream open.
  Disposing the sequence now closes it.
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs System.AsyncPaged.Tests/JsonExtensionsTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Release the stream of a disposed Stream-deserialized paged sequence

The Stream overloads wrap their result in OwningAsyncPagedEnumerable, as the HttpContent
path does; the iterator still completes the reader after a full enumeration.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 6: JSON — one helper resolves `JsonTypeInfo<T>` from a context (Lot 2 #4)

**Files:**
- Test: `System.AsyncPaged.Tests/JsonExtensionsTests.cs` (one guard test, one `using`)
- Modify: `System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs:110-111, 139-140` + new helper
- Modify: `System.AsyncPaged/System.Text.Json/HttpContentExtensions.cs:70-71`

**Interfaces:**
- Consumes: none.
- Produces: `internal static JsonTypeInfo<T> JsonSerializerExtensions.GetRequiredTypeInfo<T>(JsonSerializerContext context)`
  — throws `InvalidOperationException("The type '{typeof(T)}' is not registered in the provided JsonSerializerContext.")`.

Behaviour-preserving refactor: baseline first.

- [ ] **Step 1: Add a guard for the one uncovered call site, run it on the unchanged code**

In `System.AsyncPaged.Tests/JsonExtensionsTests.cs` add `using System.Net.Http.Json;` after `using System.Linq;`,
and append inside `JsonExtensionsTests` (after the Task 5 helper method):

```csharp
    [Fact]
    public void ReadFromJsonAsAsyncPagedEnumerable_WithAContextMissingTheType_Throws()
    {
        using var content = new StringContent("{}");

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            content.ReadFromJsonAsAsyncPagedEnumerable<Guid>(new TestItemJsonContext()));

        Assert.Equal("The type 'System.Guid' is not registered in the provided JsonSerializerContext.", ex.Message);
    }
```
```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~JsonExtensionsTests"
```
Expected: `Failed: 0` (baseline: the message is the current one; the context overloads of `SerializeAsyncPaged`
are covered by `SerializeAsyncPaged_WithJsonSerializerContext` and `…_ToStream_WithJsonSerializerContext`).

- [ ] **Step 2: Implement**

(a) In `JsonSerializerExtensions.cs`, in both context overloads, replace

```csharp
			var jsonTypeInfo = (JsonTypeInfo<TValue>)(context.GetTypeInfo(typeof(TValue))
				?? throw new InvalidOperationException($"The type '{typeof(TValue)}' is not registered in the provided JsonSerializerContext."));
```
with
```csharp
			JsonTypeInfo<TValue> jsonTypeInfo = GetRequiredTypeInfo<TValue>(context);
```

(b) Same file, insert directly above `	private static async Task SerializeAsyncPagedToStreamAsync<T>(`:

```csharp
	/// <summary>
	/// Resolves the metadata of <typeparamref name="T"/> from a source-generated context.
	/// </summary>
	/// <exception cref="InvalidOperationException">The context does not register <typeparamref name="T"/>.</exception>
	internal static JsonTypeInfo<T> GetRequiredTypeInfo<T>(JsonSerializerContext context) =>
		(JsonTypeInfo<T>)(context.GetTypeInfo(typeof(T))
			?? throw new InvalidOperationException(
				$"The type '{typeof(T)}' is not registered in the provided JsonSerializerContext."));

```

(c) In `HttpContentExtensions.cs` replace

```csharp
		var jsonTypeInfo = (JsonTypeInfo<TValue>)(context.GetTypeInfo(typeof(TValue))
			?? throw new InvalidOperationException($"The type '{typeof(TValue)}' is not registered in the provided JsonSerializerContext."));
```
with
```csharp
		JsonTypeInfo<TValue> jsonTypeInfo = JsonSerializerExtensions.GetRequiredTypeInfo<TValue>(context);
```

- [ ] **Step 3: Verify**

```bash
grep -rn "not registered in the provided" System.AsyncPaged --include=*.cs
```
Expected: one line, in `JsonSerializerExtensions.cs` (the helper). Then the Step 1 test command: `Failed: 0`.

- [ ] **Step 4: Full green check.** Expected: 0 warnings; +1 test, `Failed: 0`. No CHANGELOG entry (internal).

- [ ] **Step 5: Commit**

```bash
git add System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs System.AsyncPaged/System.Text.Json/HttpContentExtensions.cs System.AsyncPaged.Tests/JsonExtensionsTests.cs
git commit -F - <<'EOF'
Resolve JsonTypeInfo from a JsonSerializerContext in one place

The three context overloads share one internal helper with the same exception and
message; a test pins the message on the HttpContent path.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 7: JSON — flush verification: every flush point flushes the pipe (Lot 2 #5)

> **OWNER DECISION (2026-09-25): ACCEPTED.** Execute every step of this task: the per-batch flushes must reach the pipe (true streaming), with its BREAKING-CHANGES entry and the AspNetCore.AsyncPaged pending-adjustments row.
> If rejected, keep only the comment on the final flush (Steps 1-4 and 6 skipped): instead of Step 3, insert
> directly above the final `await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);` of the core
> method the two lines
> `			// Utf8JsonWriter.FlushAsync over a PipeWriter only advances the pipe (verified on .NET 10): this` /
> `			// PipeWriter.FlushAsync makes the bytes readable, so it is not redundant.`;
> run Step 5 (+0 tests); in Step 7 commit only `System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs`
> with the subject `Document why the paged JSON serializer flushes the pipe at the end`.

**Verification result (dry run, .NET 10.0 SDK of this repo):** `Utf8JsonWriter.FlushAsync` over a `PipeWriter`
only calls `Advance`: after it, `new Pipe()`'s reader `TryRead` returns `false`, and a `StreamPipeWriter` over a
`MemoryStream` has written 0 bytes. Therefore the final `pipeWriter.FlushAsync` is **not** redundant and is kept.
It also means the batch flushes inside the loop (`writer.FlushAsync` only) never reach the stream or the HTTP
response: the whole payload is buffered until the last item, and the `FlushStrategy` cadence the spec keeps
"because it is observable by streaming clients" is not observable today. This task keeps `FlushStrategy`
unchanged and makes each of its flush points flush the pipe. (This goes one step beyond the spec's literal text —
see the owner-decision box above.)

**Files:**
- Test: `System.AsyncPaged.Tests/PagedJsonRoundTripTests.cs` (one test)
- Modify: `System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs` (core item loop, new helper)
- Modify: `CHANGELOG.md`, `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: Task 4's `SerializeAsyncPagedCoreGenericAsync<T>(PipeWriter pipeWriter, …)`.
- Produces: `private static async ValueTask FlushToPipeAsync(Utf8JsonWriter writer, PipeWriter pipeWriter, CancellationToken cancellationToken)`.
  `FlushStrategy` unchanged.

- [ ] **Step 1: Write the failing test**

In `System.AsyncPaged.Tests/PagedJsonRoundTripTests.cs` (4-space indentation), append inside
`public sealed class PagedJsonRoundTripTests`, after `SerializeThenDeserialize_RoundTrips`:

```csharp
    /// <summary>
    /// <see cref="Utf8JsonWriter.FlushAsync"/> over a <see cref="PipeWriter"/> only advances the pipe; data becomes
    /// readable (and reaches the network or the stream) on <see cref="PipeWriter.FlushAsync"/>. A batch flush that
    /// stops at the JSON writer buffers the whole response until the end.
    /// </summary>
    [Fact]
    public async Task SerializeAsyncPaged_FlushesEachBatchToThePipe()
    {
        var pipe = new Pipe();
        bool firstBatchReadable = false;

        IEnumerable<int> Items()
        {
            for (int i = 0; i < 201; i++)
            {
                if (i == 200)
                {
                    // 201 items make batches of 200 (FlushStrategy): the first batch was flushed before
                    // item 201 is requested.
                    firstBatchReadable = pipe.Reader.TryRead(out ReadResult read);
                    if (firstBatchReadable)
                    {
                        pipe.Reader.AdvanceTo(read.Buffer.Start);
                    }
                }

                yield return i;
            }
        }

        IAsyncPagedEnumerable<int> source = AsyncPagedEnumerable.Create(
            Items().ToAsyncEnumerable(),
            _ => ValueTask.FromResult(Pagination.FromTotalCount(201)));

        await JsonSerializer.SerializeAsyncPaged(pipe.Writer, source, PagedIntContext.Default.Int32);

        Assert.True(firstBatchReadable);
    }
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedJsonRoundTripTests"
```
Expected: `Failed: 1` — `SerializeAsyncPaged_FlushesEachBatchToThePipe`, `Assert.True() Failure`: nothing is
readable after the 200-item batch flush.

- [ ] **Step 3: Implement**

In `System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs`, core method, replace

```csharp
			if (hasItem)
			{
				cancellationToken.ThrowIfCancellationRequested();

				JsonSerializer.Serialize(writer, enumerator.Current, jsonTypeInfo);
				itemCount++;

				if (flushStrategy.ShouldFlush(itemCount, writer.BytesPending))
				{
					await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
				}

				while (await enumerator.MoveNextAsync().ConfigureAwait(false))
				{
					cancellationToken.ThrowIfCancellationRequested();

					JsonSerializer.Serialize(writer, enumerator.Current, jsonTypeInfo);
					itemCount++;

					if (flushStrategy.ShouldFlush(itemCount, writer.BytesPending))
					{
						await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
					}
				}
			}

			writer.WriteEndArray();
			writer.WriteEndObject();
			await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
			await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
		}
```
with
```csharp
			if (hasItem)
			{
				do
				{
					cancellationToken.ThrowIfCancellationRequested();

					JsonSerializer.Serialize(writer, enumerator.Current, jsonTypeInfo);
					itemCount++;

					if (flushStrategy.ShouldFlush(itemCount, writer.BytesPending))
					{
						await FlushToPipeAsync(writer, pipeWriter, cancellationToken).ConfigureAwait(false);
					}
				}
				while (await enumerator.MoveNextAsync().ConfigureAwait(false));
			}

			writer.WriteEndArray();
			writer.WriteEndObject();
			await FlushToPipeAsync(writer, pipeWriter, cancellationToken).ConfigureAwait(false);
		}
```
(the first `MoveNextAsync` still runs before anything is written, so a source failing on its first item still
leaves the writer untouched — `SerializeAsyncPaged_WhenFirstItemThrows_DoesNotWriteToPipeWriter` pins it), and
insert directly above `	/// <summary>` / `	/// Provides adaptive flushing strategy based on dataset size and memory pressure.`:

```csharp
	// Utf8JsonWriter.FlushAsync over a PipeWriter only advances the pipe (verified on .NET 10): the bytes become
	// readable - and reach the stream or the network - on PipeWriter.FlushAsync. Every flush point needs both,
	// or a batch flush buffers the whole response until the end.
	private static async ValueTask FlushToPipeAsync(
		Utf8JsonWriter writer,
		PipeWriter pipeWriter,
		CancellationToken cancellationToken)
	{
		await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
		await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
	}

```
`FlushStrategy` (200/100/50/25 by `TotalCount`, 32 KB pending threshold) is not modified.

- [ ] **Step 4: Run** — same command as Step 2, then the JSON classes:
`--filter "FullyQualifiedName~Json"`. Expected: `Failed: 0`.

- [ ] **Step 5: Full green check.** Expected: 0 warnings; +1 test, `Failed: 0` (1319 in total when this lot runs
  alone on the baseline).

- [ ] **Step 6: Docs**

CHANGELOG (append):

```markdown
- **Fixed** `JsonSerializer.SerializeAsyncPaged`: the batch flushes of `FlushStrategy` only advanced the
  `PipeWriter` (`Utf8JsonWriter.FlushAsync` does not flush the pipe), so nothing reached the stream or the HTTP
  response before the last item and the whole payload was buffered in memory. Each batch now flushes the pipe;
  the cadence (`FlushStrategy`) is unchanged.
```

`docs/superpowers/pending-adjustments.md`, new row at the end of the table:

```markdown
| AspNetCore.AsyncPaged | AspNetCore.AsyncPaged/Http/AsyncPagedResult.cs:64-80 | `JsonSerializer.SerializeAsyncPaged(Response.BodyWriter, …)` now flushes after each `FlushStrategy` batch (200/100/50/25 items or 32 KB), so the response starts after the first batch; an exception thrown later finds `Response.HasStarted == true` and the client receives a truncated body instead of the cleared error response | Review the `catch` block, its comment ("Only reachable before the first flush") and `AsyncPagedResultTests` against streaming; no code change if a truncated body on a late failure is accepted |
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged/System.Text.Json/JsonSerializerExtensions.cs System.AsyncPaged.Tests/PagedJsonRoundTripTests.cs CHANGELOG.md docs/superpowers/pending-adjustments.md
git commit -F - <<'EOF'
Flush the pipe at every paged JSON flush point

Utf8JsonWriter.FlushAsync only advances a PipeWriter, so batch flushes never reached
the client. The final pipe flush is kept; FlushStrategy is unchanged.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Notes for the plan assembler

**Ordering constraint (not in this section).** The spec's order of work commits the public-API snapshot of the
*untouched* code first. Task 2 adds a public `Create` overload that must appear as "+1" in the snapshot diff, and
Task 1 changes nothing public. The baseline-snapshot task (Lot 4.8 owner) must therefore run before Task 2 at the
latest — safest before Task 1. Task 0 is docs/version only and can precede it.

**Ambiguities resolved.**
- BREAKING-CHANGES layout: `## 10.1.0` holds an intro paragraph then `###` entries; a `### Xpandables.AsyncPaged`
  heading would collide with the entry level. Task 0 names the library in the intro instead; every AsyncPaged
  entry is a `###` appended at the end of `## 10.1.0` (above the empty line before `## 10.0.15`), its title naming
  an AsyncPaged API. Lot 6 should follow this (not create a `### Xpandables.AsyncPaged 10.1.0` section).
- Task 0 also rewords the intro of `docs/superpowers/pending-adjustments.md` to cover both reviews.
- Lot 1.1 and 1.2 are one task (Task 1): the class is rewritten once; both test groups go RED first.
- The 1.3 BREAKING entry (literal-`null` CS0121) is written by Task 2; Lot 6 must not duplicate it (MIGRATION.md
  row for it stays Lot 6's job).
- Spec's snapshot "(JsonReaderState, BytesConsumed)" is implemented as a copy of the `Utf8JsonReader` struct
  (contains exactly that pair; the existing commit code then works unchanged).
- Lot 2 #2: the leak is invisible through the public API (`StreamPipeWriter.CompleteAsync(ex)` with
  `leaveOpen: true` neither writes nor closes). Its test is a guard that passes before and after; stated in Task 4.
- Lot 2 #4 test: spec says "existing context-overload tests"; Task 6 adds one guard for the uncovered
  `HttpContent` context overload (pins the message).

**Spec deviation to confirm with the owner (Task 7).** Verification showed the final pipe flush is required
(kept, as the spec anticipated if not redundant) but also that the batch flushes never flushed the pipe. Task 7
fixes that (FlushStrategy unchanged) and records a pending-adjustments row for AspNetCore.AsyncPaged (response
now starts after the first batch). If rejected: drop Task 7 Steps 1-4 and 6, keep a code comment on the final
flush saying why it stays.

**Risks.**
- `DisposeAsync` now waits for the in-flight pagination computation; a user pagination factory that ignores its
  token makes `DisposeAsync` wait for it (spec-intended). Sync `Dispose` returns before the source is released
  when a computation is in flight (release is a thread-pool continuation).
- `GetAsyncEnumerator` with a pending state hands the enumerator `Pagination.Empty` as initial pagination (same as
  before: the old `_pagination` field was also Empty until computed).
- Pre-existing, out of scope, not fixed: the JSON pagination scan (`PaginationFactory`) walks every token, so a
  payload without `pagination`, or with it after `items`, consumes the items when pagination is requested first.
- `AsyncPagedFactoryEnumerable<T>` keeps its `SemaphoreSlim` and mutable `_pagination` (spec: out of scope; DoD #6
  concerns `AsyncPagedEnumerable<T>` only — Task 1 Step 5 checks that class alone).
- The existing `AsyncPagedDisposalTests.GetPaginationAsync_FirstCallerCancelling_DoesNotPoisonLaterCallers` still
  uses `Task.Delay(50)`; untouched, passes with the rewrite.
- AspNetCore.AsyncPaged.Tests / System.Rests.Tests could not be run in the scratch copy: they already fail to build
  because of System.Net review breakages recorded in pending-adjustments (System.Events, System.Rests). No
  AsyncPaged-induced breakage was found by grep: no literal-`null` `Create` call, no cast to
  `AsyncPagedEnumerable<T>` outside System.AsyncPaged.Tests, external JSON callers (AotProbe, AsyncPagedResult)
  use the `PipeWriter`/`PipeReader` overloads.

**Dry run (scratch copy of `d2a41fd6`, one commit per task).** Baseline 626 tests. Observed: Task 1 — 5 RED / 3
guards, then 634 green, core test classes 15 consecutive green runs; Task 2 — CS1660/CS1503 then 636 green; CS0121
probe exactly on the two literal-`null` calls; Task 3 — 490 RED (offsets 14-258, both orders) then 1314 green;
Task 4 — guard green before/after, 1315; Task 5 — 1 RED then 1317; Task 6 — green before/after, 1318; Task 7 — 1
RED then 1319. After every task: `System.AsyncPaged` Release build 0 warnings (also `--no-incremental` at the
end); `System.Generators` build 0 warnings and `System.Generators.Tests` 48 passed. Version bump checked:
assembly version 10.1.0.0. Experiments: `TaskCompletionSource<T>.TrySetFromTask` exists; double
`PipeReader.CompleteAsync` is a no-op; `Utf8JsonWriter.FlushAsync` does not flush a `PipeWriter`.

**Names produced (consumed by later sections).**
- `System.AsyncPaged/AsyncPagedEnumerable.cs`:
  `internal AsyncPagedEnumerable(IAsyncEnumerable<T> source, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, PaginationStrategy strategy = PaginationStrategy.None, IAsyncDisposable? owner = null)`
  — `owner` is what `PagedOperators.Wrap` passes (`owner: source`); disposal order source → owner → lifetime;
  sync `Dispose` forwards only to an `IDisposable` owner; `WithStrategy` views share the owner. Not tested in this
  lot (no caller): the Wrap/disposal-forwarding section writes the observable tests (`p.Where(…)` disposes `p`).
- `internal AsyncPagedEnumerable(IQueryable<T> query, CursorOptions<T>? cursorOptions = null, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, PaginationStrategy strategy = PaginationStrategy.None, Func<IQueryable<T>, CancellationToken, ValueTask<long>>? totalCountAsync = null)`.
- Private nested: `State` (record), `Core` (class), private ctor `AsyncPagedEnumerable(Core, PaginationStrategy)`.
- Public: `AsyncPagedEnumerable.Create<T>(IQueryable<T> query, Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync, CursorOptions<T>? cursorOptions = null, PaginationStrategy strategy = PaginationStrategy.Manual)`.
- JSON (all private unless noted): `JsonDeserializerExtensions.TryReadPagination(ref Utf8JsonReader, ReadOnlySequence<byte>, Utf8JsonReader beforeName, out Pagination)`;
  `JsonDeserializerExtensions.DeserializeAsyncPagedEnumerableCore<TValue>(Stream, …)` now returns
  `OwningAsyncPagedEnumerable<TValue?>`; `JsonSerializerExtensions.SerializeAsyncPagedToStreamAsync<T>(Stream, …)`;
  `JsonSerializerExtensions.SerializeAsyncPagedCoreGenericAsync<T>(PipeWriter pipeWriter, …)`;
  `internal static JsonTypeInfo<T> JsonSerializerExtensions.GetRequiredTypeInfo<T>(JsonSerializerContext context)`;
  `JsonSerializerExtensions.FlushToPipeAsync(Utf8JsonWriter, PipeWriter, CancellationToken)`.
- Tests: new file `System.AsyncPaged.Tests/AsyncPagedStateTests.cs` (class `AsyncPagedStateTests`, private helper
  `GatedSource`); `JsonExtensionsTests.cs` gains `file sealed class TrackingStream : MemoryStream`
  (file-scoped, not reusable elsewhere) and `SerializeTestPayloadAsync()`; `JsonPagedChunkedReadTests` gains
  `EverySplitPointBothOrders` and private `SplitStream`.
- Docs anchors: CHANGELOG `### Xpandables.AsyncPaged — System.AsyncPaged review` (under `## v10.1.0 - Unreleased`);
  BREAKING-CHANGES entries appended at the end of `## 10.1.0`.
## Lot 3a/4 — Wrap helper, disposal forwarding, ordered type rebase, paged-operator generator and drift test

Seven tasks (8–14). They build the infrastructure every later operator task uses: the `PagedOperators.Wrap` /
`WrapOrdered` helpers (spec 3.5), the ordered paged type rebased on the BCL `IOrderedAsyncEnumerable<T>` with the
two hand-written async `ThenBy` overloads (spec 3.4, B6–B11), the source-only `[OwnsPagedOperators]` routing
(spec 4.2), the `PagedOperatorGenerator` (spec 4.1, 4.3–4.5) and its drift test with the first regeneration
(spec 4.6). No hand-written BCL-mirroring overload is deleted here (Tasks 15+ do that); only the bodies of
`OrderBy`/`OrderByDescending(keySelector, comparer)` change, because the ordered type's constructor changes.

**State assumed at the start of Task 8** (Tasks 0–7 done):
- `System.AsyncPaged/AsyncPagedEnumerable.cs` has the Lot 1 constructor
  `internal AsyncPagedEnumerable(IAsyncEnumerable<T> source, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, PaginationStrategy strategy = PaginationStrategy.None, IAsyncDisposable? owner = null)`;
  the owner is disposed after the source by `DisposeAsync` and (when it implements `IDisposable`) by `Dispose`, and
  the views returned by `WithStrategy` share it (spec 1.1, 1.2).
- The public-API snapshot test does **not** exist yet: Task 30 creates it, with its baseline built from the
  pre-review merge-base, and its expected diff covers the public additions of Tasks 10 and 14. The rendered lines
  quoted in Tasks 10 and 14 are reference only; no task of this section touches `System.AsyncPaged.Tests/PublicApi/`.
- `BREAKING-CHANGES.md` has the `## 10.1.0` section; `CHANGELOG.md` has the `### Xpandables.AsyncPaged —
  System.AsyncPaged review` subsection under `## v10.1.0 - Unreleased` (Task 0).

**Conventions (every task of this section):**
- Commands run from the repository root in Git Bash (`cd /c/Users/Kamersoft/Software/Xpandables.Net`).
- **Green check**, in this order:
  ```bash
  dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
  dotnet build System.Generators/System.Generators.csproj -c Release -p:GeneratePackageOnBuild=false
  dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
  dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
  ```
  Expected: both builds `0 Warning(s)` and `0 Error(s)`; both test runs `Passed!` with `Failed: 0`
  (`XPANDABLES_REGENERATE` unset).
- New library files: tabs, file-scoped namespace, UTF-8 with BOM, CRLF, the Apache header of
  `System.AsyncPaged/AsyncPagedEnumerable.cs` lines 1-16. New test files in `System.AsyncPaged.Tests`: same header,
  4-space indentation like the existing test files, namespace `System.AsyncPaged.Tests` (the project has
  `ImplicitUsings` and a global `using Xunit;`). `System.Generators.Tests` files follow the existing
  `DataQueryArgsGeneratorTests.cs` style (tabs, `namespace` first, explicit `using`s, no header).
- Docs: BREAKING-CHANGES entries go at the end of the `## 10.1.0` section, i.e. immediately above the line
  `## 10.0.15`. CHANGELOG bullets are appended at the end of the `### Xpandables.AsyncPaged — System.AsyncPaged
  review` subsection. Pending-adjustment rows are appended after the last row of the table in
  `docs/superpowers/pending-adjustments.md`.
- Commit with a bash heredoc; after the commit `git status --porcelain` must print only `?? .claude/` (and a
  gitignored `.superpowers/` if present).

**Dry run.** The whole section was applied task by task, with every RED and GREEN step, on a scratch copy of the
Lot 1–2 end state (Tasks 1–7 as dry-run by the Lot 1–2 writer) and separately on the baseline commit: every
"Expected: FAIL" below was observed before the change and every "Expected: PASS" after it; both builds had
0 warnings after every task; the public-API lines quoted in Tasks 10 and 14 were rendered by the snapshot test.

---

### Task 8: `PagedOperators.Wrap` — derived sequences forward pagination and disposal (spec 3.5)

**Files:**
- Create: `System.AsyncPaged/System.Linq/PagedOperators.cs`
- Create: `System.AsyncPaged.Tests/TrackingPagedSource.cs`
- Test: `System.AsyncPaged.Tests/PagedOperatorsTests.cs` (create)

**Interfaces:**
- Consumes: the `owner` parameter of the internal `AsyncPagedEnumerable<T>(IAsyncEnumerable<T>, …)` constructor
  (Lot 1).
- Produces: `internal static class System.Linq.PagedOperators` with
  `internal static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TResult> result)`
  (identity rule: returns `source` when `ReferenceEquals(result, source)`; otherwise a `Manual`-strategy paged
  sequence forwarding `source.GetPaginationAsync` and owning `source`). Test helper
  `internal sealed class TrackingPagedSource<T>(T[] items) : IAsyncPagedEnumerable<T>, IDisposable` (namespace
  `System.AsyncPaged.Tests`) with `int DisposeCount` (async disposals) and `int SyncDisposeCount`; its
  `WithStrategy` returns a view sharing both counters; `GetPaginationAsync` returns
  `Pagination.FromTotalCount(items.Length)`.

- [ ] **Step 1: Baseline — the owner parameter from Lot 1 exists**

```bash
grep -n "IAsyncDisposable? owner = null" System.AsyncPaged/AsyncPagedEnumerable.cs
```
Expected: exactly one line, inside the `internal AsyncPagedEnumerable(IAsyncEnumerable<T> source, …)` constructor.
If there is none, stop: Lot 1 (spec 1.1/1.2) is not applied.

- [ ] **Step 2: Create the tracking source** `System.AsyncPaged.Tests/TrackingPagedSource.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Runtime.CompilerServices;

namespace System.AsyncPaged.Tests;

/// <summary>
/// A paged test source over an array that counts its asynchronous and synchronous disposals.
/// <see cref="WithStrategy"/> returns a view sharing the counters, like the library's own views.
/// </summary>
internal sealed class TrackingPagedSource<T>(T[] items) : IAsyncPagedEnumerable<T>, IDisposable
{
    private readonly PaginationStrategy _strategy = PaginationStrategy.Manual;
    private readonly TrackingPagedSource<T>? _root;

    private TrackingPagedSource(TrackingPagedSource<T> root, PaginationStrategy strategy)
        : this(root.Items)
    {
        _root = root;
        _strategy = strategy;
    }

    private T[] Items { get; } = items;

    public int DisposeCount { get; private set; }

    public int SyncDisposeCount { get; private set; }

    public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        AsyncPagedEnumerator.Create(
            Enumerate(cancellationToken).GetAsyncEnumerator(cancellationToken),
            Pagination.FromTotalCount(Items.Length),
            _strategy,
            cancellationToken);

    public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Pagination.FromTotalCount(Items.Length));

    public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
        new TrackingPagedSource<T>(_root ?? this, strategy);

    public ValueTask DisposeAsync()
    {
        (_root ?? this).DisposeCount++;
        return default;
    }

    public void Dispose() => (_root ?? this).SyncDisposeCount++;

    private async IAsyncEnumerable<T> Enumerate([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (T item in Items)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }
    }
}
```

- [ ] **Step 3: Write the failing tests** — create `System.AsyncPaged.Tests/PagedOperatorsTests.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Covers <c>System.Linq.PagedOperators.Wrap</c>, the helper every derived paged sequence is built with: it
/// forwards the source's pagination unchanged, owns (disposes) the source, and returns the source itself when the
/// operator did (<c>Skip(0)</c>).
/// </summary>
/// <remarks>
/// The helper is internal and the library is strong-name signed, so it is reached through reflection.
/// </remarks>
public sealed class PagedOperatorsTests
{
    private static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
        IAsyncPagedEnumerable<TSource> source,
        IAsyncEnumerable<TResult> result)
    {
        MethodInfo wrap = typeof(AsyncPagedEnumerable).Assembly
            .GetType("System.Linq.PagedOperators", throwOnError: true)!
            .GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(TSource), typeof(TResult));

        return (IAsyncPagedEnumerable<TResult>)wrap.Invoke(null, [source, result])!;
    }

    [Fact]
    public async Task Wrap_Disposal_DisposesTheSource()
    {
        var source = new TrackingPagedSource<int>([1, 2, 3]);
        IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x > 1));

        Assert.Equal([2, 3], await wrapped.ToListAsync());
        Assert.Equal(0, source.DisposeCount);

        await wrapped.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task Wrap_DisposedTwice_DisposesTheSourceOnce()
    {
        var source = new TrackingPagedSource<int>([1]);
        IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

        await wrapped.DisposeAsync();
        await wrapped.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task Wrap_Chained_DisposesDownToTheRoot()
    {
        var root = new TrackingPagedSource<int>([1, 2]);
        IAsyncPagedEnumerable<int> first = Wrap(root, AsyncEnumerable.Where(root, x => x > 0));
        IAsyncPagedEnumerable<string> second = Wrap(first, AsyncEnumerable.Select(first, x => x.ToString()));

        await second.DisposeAsync();

        Assert.Equal(1, root.DisposeCount);
    }

    [Fact]
    public async Task Wrap_DoesNotOwnTheOtherSequenceArguments()
    {
        var source = new TrackingPagedSource<int>([1, 2]);
        var second = new TrackingPagedSource<string>(["a", "b"]);
        IAsyncPagedEnumerable<(int First, string Second)> wrapped = Wrap(source, AsyncEnumerable.Zip(source, second));

        Assert.Equal([(1, "a"), (2, "b")], await wrapped.ToListAsync());
        await wrapped.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
        Assert.Equal(0, second.DisposeCount);
    }

    [Fact]
    public void Wrap_SyncDispose_ForwardsToADisposableSource()
    {
        var source = new TrackingPagedSource<int>([1]);
        IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

        ((IDisposable)wrapped).Dispose();

        Assert.Equal(1, source.SyncDisposeCount);
    }

    [Fact]
    public async Task Wrap_WithStrategyView_StillDisposesTheSource()
    {
        var source = new TrackingPagedSource<int>([1]);
        IAsyncPagedEnumerable<int> view = Wrap(source, AsyncEnumerable.Select(source, x => x))
            .WithStrategy(PaginationStrategy.ItemAware);

        await view.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public void Wrap_ResultIsTheSource_ReturnsTheSourceItself()
    {
        IAsyncPagedEnumerable<int> source = new TrackingPagedSource<int>([1, 2])
            .WithStrategy(PaginationStrategy.ItemAware);

        IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Skip(source, 0));

        Assert.Same(source, wrapped);
    }

    [Fact]
    public async Task Wrap_ForwardsTheSourcePaginationUnchanged()
    {
        var source = new TrackingPagedSource<int>([1, 2, 3]);
        IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x == 2));

        Pagination pagination = await wrapped.GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
    }

    [Fact]
    public async Task Wrap_UsesTheManualStrategy()
    {
        IAsyncPagedEnumerable<int> source = new TrackingPagedSource<int>([1])
            .WithStrategy(PaginationStrategy.ItemAware);

        await using IAsyncPagedEnumerator<int> enumerator =
            Wrap(source, AsyncEnumerable.Where(source, x => x > 0)).GetAsyncEnumerator();

        Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
    }

}
```

- [ ] **Step 4: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorsTests"
```
Expected: `Failed: 9` — every test throws `System.TypeLoadException : Could not resolve type
'System.Linq.PagedOperators' in assembly 'Xpandables.AsyncPaged, …'`.

- [ ] **Step 5: Implement** — create `System.AsyncPaged/System.Linq/PagedOperators.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Turns the result of an <see cref="AsyncEnumerable"/> operator applied to a paged source back into a paged
/// sequence. Every derived sequence, generated or hand-written, is built here.
/// </summary>
/// <remarks>
/// The returned sequence exposes the source's pagination unchanged and owns the source: disposing it disposes the
/// source, as the <see cref="IAsyncPagedEnumerable{T}"/> contract requires of a wrapper. Other sequence arguments
/// of the operator (<c>second</c>, <c>inner</c>, <c>third</c>) are not owned, as in the BCL.
/// </remarks>
internal static class PagedOperators
{
	/// <summary>
	/// Wraps <paramref name="result"/> as a paged sequence that forwards the pagination and the disposal of
	/// <paramref name="source"/>.
	/// </summary>
	/// <remarks>
	/// When the operator returned its source unchanged (<c>Skip(0)</c>, <c>Skip(-1)</c>, <c>SkipLast(0)</c>), the
	/// source itself is returned, so its identity and its pagination strategy survive.
	/// </remarks>
	internal static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TResult> result)
	{
		if (ReferenceEquals(result, source))
		{
			return (IAsyncPagedEnumerable<TResult>)(object)source;
		}

		return new AsyncPagedEnumerable<TResult>(
			result,
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)),
			PaginationStrategy.Manual,
			owner: source);
	}

}
```

- [ ] **Step 6: Run — expected PASS**, then the green check

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorsTests"
```
Expected: `Passed: 9`. Then run the four green-check commands. No operator uses the helper yet, so there is no
behaviour change and no documentation step.

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged/System.Linq/PagedOperators.cs System.AsyncPaged.Tests/TrackingPagedSource.cs System.AsyncPaged.Tests/PagedOperatorsTests.cs
git commit -F - <<'EOF'
Add PagedOperators.Wrap for derived paged sequences

Forwards the source pagination unchanged, owns and disposes the source, and returns the
source itself when the BCL operator did (Skip(0)).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Task 9: Rebase the ordered paged type on `IOrderedAsyncEnumerable<T>` (spec 3.4, B6–B11)

**Files:**
- Modify: `System.AsyncPaged/System.Linq/PagedOperators.cs` (add `WrapOrdered`)
- Modify: `System.AsyncPaged/OrderedAsyncPagedEnumerable.cs` (whole file replaced)
- Modify: `System.AsyncPaged/System.Linq/OrderingExtensions.cs` (bodies of `OrderBy`/`OrderByDescending(keySelector, comparer)`, ~lines 52-60 and 84-92)
- Test: `System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs` (create)
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`, `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: `PagedOperators` (Task 8), `TrackingPagedSource<T>` (Task 8).
- Produces: `internal static IOrderedAsyncPagedEnumerable<T> PagedOperators.WrapOrdered<T>(IAsyncPagedEnumerable<T> source, IOrderedAsyncEnumerable<T> ordered)`
  (strategy `Manual`); `internal sealed class OrderedAsyncPagedEnumerable<TElement> : IOrderedAsyncPagedEnumerable<TElement>, IOrderedAsyncEnumerable<TElement>`
  with the single constructor `(IAsyncPagedEnumerable<TElement> source, IOrderedAsyncEnumerable<TElement> ordered, PaginationStrategy strategy)`;
  its `CreateOrderedEnumerable` and both `IOrderedAsyncEnumerable<T>.CreateOrderedAsyncEnumerable` members return a
  new instance with the same root `source` and `strategy`. `OrderedAsyncPagedEnumerable<T>.CreateKeyComparison` and
  the `Comparison<T>[]` index-sort engine are deleted.

- [ ] **Step 1: Write the failing tests** — create `System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the ordered paged type rebased on the BCL <see cref="IOrderedAsyncEnumerable{TElement}"/> (B6–B11): keys
/// are computed once per element, subordinate keys for every element, comparer calls match the BCL, and the
/// ordered chain keeps its root source (pagination, disposal) and its strategy.
/// </summary>
public sealed class OrderedAsyncPagedEnumerableTests
{
    private static readonly int[] Items = [5, 3, 9, 1, 7, 4];

    // Past the 16-element threshold where Array.Sort switches from insertion sort to introsort.
    private static readonly int[] ManyItems = [.. Enumerable.Range(0, 40).Select(i => i * 37 % 41)];

    private static IAsyncPagedEnumerable<int> Paged(params int[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    [Fact]
    public async Task Aligned_Order_ComparerCallsMatchTheBcl()
    {
        var paged = new CountingComparer();
        var bcl = new CountingComparer();

        List<int> actual = await Paged(ManyItems).Order(paged).ToListAsync();
        List<int> expected = await AsyncEnumerable.Order(ManyItems.ToAsyncEnumerable(), bcl).ToListAsync();

        Assert.Equal(expected, actual);
        Assert.Equal(bcl.Calls, paged.Calls);
    }

    [Fact]
    public async Task Aligned_OrderDescending_ComparerCallsMatchTheBcl()
    {
        var paged = new CountingComparer();
        var bcl = new CountingComparer();

        List<int> actual = await Paged(ManyItems).OrderDescending(paged).ToListAsync();
        List<int> expected = await AsyncEnumerable.OrderDescending(ManyItems.ToAsyncEnumerable(), bcl).ToListAsync();

        Assert.Equal(expected, actual);
        Assert.Equal(bcl.Calls, paged.Calls);
    }

    [Fact]
    public async Task Aligned_OrderBy_KeySelectorCalledOncePerElement()
    {
        int calls = 0;

        List<int> items = await Paged(Items).OrderBy(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([1, 3, 4, 5, 7, 9], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public async Task Aligned_OrderByDescending_KeySelectorCalledOncePerElement()
    {
        int calls = 0;

        List<int> items = await Paged(Items).OrderByDescending(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([9, 7, 5, 4, 3, 1], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public async Task Aligned_ThenBy_KeyEvaluatedForEveryElement()
    {
        int calls = 0;

        // The primary keys are all distinct: no tie ever needs the secondary key, yet the BCL computes it.
        List<int> items = await Paged(Items).OrderBy(x => x).ThenBy(x => { calls++; return -x; }).ToListAsync();

        Assert.Equal([1, 3, 4, 5, 7, 9], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public async Task Aligned_ThenByDescending_KeyEvaluatedForEveryElement()
    {
        int calls = 0;

        List<int> items = await Paged(Items).OrderBy(x => x).ThenByDescending(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([1, 3, 4, 5, 7, 9], items);
        Assert.Equal(Items.Length, calls);
    }

    [Fact]
    public void OrderBy_ReturnsASequenceThatIsAlsoABclOrderedSequence()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = Paged(Items).OrderBy(x => x);

        Assert.IsAssignableFrom<IOrderedAsyncEnumerable<int>>(ordered);
    }

    [Fact]
    public async Task OrderedChain_Disposal_DisposesTheRootSourceOnce()
    {
        var source = new TrackingPagedSource<int>([2, 1]);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy(x => x).ThenByDescending(x => x);
        Assert.Equal([1, 2], await ordered.ToListAsync());

        await ordered.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task OrderedChain_ForwardsTheRootPagination()
    {
        var source = new TrackingPagedSource<int>([2, 1, 3]);

        Pagination pagination = await source.OrderBy(x => x).ThenBy(x => x).GetPaginationAsync();

        Assert.Equal(3, pagination.TotalCount);
    }

    [Fact]
    public async Task OrderedChain_StrategyIsKeptThroughThenBy()
    {
        var ordered = (IOrderedAsyncPagedEnumerable<int>)Paged(Items).OrderBy(x => x)
            .WithStrategy(PaginationStrategy.ItemAware);

        await using IAsyncPagedEnumerator<int> enumerator = ordered.ThenBy(x => x).GetAsyncEnumerator();

        Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
    }

    private sealed class CountingComparer : IComparer<int>
    {
        public List<(int X, int Y)> Calls { get; } = [];

        public int Compare(int x, int y)
        {
            Calls.Add((x, y));
            return x.CompareTo(y);
        }
    }
}
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~OrderedAsyncPagedEnumerableTests"
```
Expected: `Failed: 6, Passed: 4`. Failing, with the reason:
- `Aligned_OrderBy_KeySelectorCalledOncePerElement`, `Aligned_OrderByDescending_KeySelectorCalledOncePerElement`:
  `Expected: 6`, `Actual: 22` (the key selector runs on every comparison);
- `Aligned_ThenBy_KeyEvaluatedForEveryElement`, `Aligned_ThenByDescending_KeyEvaluatedForEveryElement`:
  `Expected: 6`, `Actual: 0` (the secondary key only breaks ties, and there are none);
- `Aligned_OrderDescending_ComparerCallsMatchTheBcl`: collections differ, `(0, 6)` expected, `(6, 0)` actual (the
  old engine swaps the operands of a descending comparison, the BCL negates the result);
- `OrderBy_ReturnsASequenceThatIsAlsoABclOrderedSequence`: `OrderedAsyncPagedEnumerable<int>` is not an
  `IOrderedAsyncEnumerable<int>`.

Passing already (they pin invariants the rebase must keep): `Aligned_Order_ComparerCallsMatchTheBcl` (with an
identity key both engines run the same introsort over the same comparer, so B6 has no observable change for `Order`
beyond `OrderDescending`'s operand order), `OrderedChain_Disposal_DisposesTheRootSourceOnce`,
`OrderedChain_ForwardsTheRootPagination`, `OrderedChain_StrategyIsKeptThroughThenBy`.

- [ ] **Step 3: Add `WrapOrdered`** — in `System.AsyncPaged/System.Linq/PagedOperators.cs`, insert before the
final closing `}` of the class (after the closing `}` of `Wrap`, separated by one blank line):

```csharp
	/// <summary>
	/// Wraps an ordered <see cref="AsyncEnumerable"/> result as an ordered paged sequence rooted at
	/// <paramref name="source"/>.
	/// </summary>
	internal static IOrderedAsyncPagedEnumerable<T> WrapOrdered<T>(
		IAsyncPagedEnumerable<T> source,
		IOrderedAsyncEnumerable<T> ordered) =>
		new OrderedAsyncPagedEnumerable<T>(source, ordered, PaginationStrategy.Manual);
```

- [ ] **Step 4: Replace `System.AsyncPaged/OrderedAsyncPagedEnumerable.cs`** with (whole file):

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/

namespace System.Collections.Generic;

/// <summary>
/// An ordered paged sequence: a BCL <see cref="IOrderedAsyncEnumerable{TElement}"/> over a paged source, carrying
/// that source's pagination and forwarding its disposal.
/// </summary>
/// <remarks>
/// Sorting is delegated to <see cref="AsyncEnumerable"/>: each key is computed once per element, the sort is
/// stable, and every subordinate key is evaluated for every element, exactly as in the BCL. Subordinate keys, sync
/// or async, keep the root source and the strategy along the chain.
/// </remarks>
/// <typeparam name="TElement">The element type of the sequence.</typeparam>
internal sealed class OrderedAsyncPagedEnumerable<TElement> : IOrderedAsyncPagedEnumerable<TElement>, IOrderedAsyncEnumerable<TElement>
{
	private readonly IAsyncPagedEnumerable<TElement> _source;
	private readonly IOrderedAsyncEnumerable<TElement> _ordered;
	private readonly PaginationStrategy _strategy;

	internal OrderedAsyncPagedEnumerable(
		IAsyncPagedEnumerable<TElement> source,
		IOrderedAsyncEnumerable<TElement> ordered,
		PaginationStrategy strategy)
	{
		_source = source;
		_ordered = ordered;
		_strategy = strategy;
	}

	/// <inheritdoc/>
	public IOrderedAsyncPagedEnumerable<TElement> CreateOrderedEnumerable<TKey>(
		Func<TElement, TKey> keySelector,
		IComparer<TKey>? comparer,
		bool descending) =>
		ThenBy(keySelector, comparer, descending);

	/// <inheritdoc/>
	IOrderedAsyncEnumerable<TElement> IOrderedAsyncEnumerable<TElement>.CreateOrderedAsyncEnumerable<TKey>(
		Func<TElement, TKey> keySelector,
		IComparer<TKey>? comparer,
		bool descending) =>
		ThenBy(keySelector, comparer, descending);

	/// <inheritdoc/>
	IOrderedAsyncEnumerable<TElement> IOrderedAsyncEnumerable<TElement>.CreateOrderedAsyncEnumerable<TKey>(
		Func<TElement, CancellationToken, ValueTask<TKey>> keySelector,
		IComparer<TKey>? comparer,
		bool descending)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return new OrderedAsyncPagedEnumerable<TElement>(
			_source,
			_ordered.CreateOrderedAsyncEnumerable(keySelector, comparer, descending),
			_strategy);
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<TElement> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerator.Create(_ordered.GetAsyncEnumerator(cancellationToken), Pagination.Empty, _strategy, cancellationToken);

	/// <inheritdoc/>
	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		_source.GetPaginationAsync(cancellationToken);

	/// <inheritdoc/>
	public IAsyncPagedEnumerable<TElement> WithStrategy(PaginationStrategy strategy) =>
		strategy == _strategy ? this : new OrderedAsyncPagedEnumerable<TElement>(_source, _ordered, strategy);

	/// <inheritdoc/>
	public ValueTask DisposeAsync() => _source.DisposeAsync();

	private OrderedAsyncPagedEnumerable<TElement> ThenBy<TKey>(
		Func<TElement, TKey> keySelector,
		IComparer<TKey>? comparer,
		bool descending)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return new OrderedAsyncPagedEnumerable<TElement>(
			_source,
			_ordered.CreateOrderedAsyncEnumerable(keySelector, comparer, descending),
			_strategy);
	}
}
```

- [ ] **Step 5: Route `OrderBy`/`OrderByDescending` through `WrapOrdered`** — in
`System.Linq/OrderingExtensions.cs` replace

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		return new OrderedAsyncPagedEnumerable<TSource>(
			source,
			OrderedAsyncPagedEnumerable<TSource>.CreateKeyComparison(keySelector, comparer, descending: false));
	}
```
with
```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer) =>
		PagedOperators.WrapOrdered(source, AsyncEnumerable.OrderBy(source, keySelector, comparer));
```
and replace
```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		return new OrderedAsyncPagedEnumerable<TSource>(
			source,
			OrderedAsyncPagedEnumerable<TSource>.CreateKeyComparison(keySelector, comparer, descending: true));
	}
```
with
```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer) =>
		PagedOperators.WrapOrdered(source, AsyncEnumerable.OrderByDescending(source, keySelector, comparer));
```
Keep the XML docs above both methods. The BCL validates `source` and `keySelector` with the same parameter names,
so the existing `OrderBy_NullSource_ThrowsArgumentNull` / `OrderBy_NullKeySelector_ThrowsArgumentNull` tests stay
green. `Order`, `OrderDescending`, `ThenBy` and `ThenByDescending` are unchanged (they delegate to these two or to
`CreateOrderedEnumerable`).

- [ ] **Step 6: Run — expected PASS**, then the green check

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~OrderedAsyncPagedEnumerableTests|FullyQualifiedName~OrderingExtensionsTests"
```
Expected: `Failed: 0`. Then the four green-check commands (no public signature changes here: only internal types
and method bodies changed).

- [ ] **Step 7: Docs** — append to `BREAKING-CHANGES.md`, immediately above `## 10.0.15`:

```markdown
### Paged ordering evaluates keys like `System.Linq.AsyncEnumerable` (`Order`, `OrderBy`, `ThenBy` and their descending forms)

| Before | After |
|---|---|
| `OrderBy`/`OrderByDescending` called the key selector on every comparison (22 calls for 6 elements) | once per element, in element order, before sorting |
| `ThenBy`/`ThenByDescending` evaluated the subordinate key only to break ties of the keys before it | for every element, like `AsyncEnumerable.ThenBy` |
| `OrderDescending` and descending keys called the comparer with swapped operands (`Compare(y, x)`) | `Compare(x, y)`, the result negated, in the BCL's call order |
| a private index sort over `Comparison<T>` delegates | the ordered paged sequence wraps the BCL `IOrderedAsyncEnumerable<T>` (and implements it) |

Output order is unchanged: both sorts are stable and use the same comparers.

**Why.** The paged ordering operators are aligned with `System.Linq.AsyncEnumerable` (spec B6–B11). Delegating to
the BCL removes a second sort engine and makes the ordered paged sequence an `IOrderedAsyncEnumerable<T>`, which
the asynchronous-key `ThenBy` overloads need.

**Migration.** A subordinate key selector can now be called on any element, including elements whose preceding
keys never tie: make it total (valid for every element). Code that counts key-selector or comparer calls, or depends on the operand order a comparer
receives, must expect the BCL pattern (each key computed once per element; comparisons on the cached keys).
```

Append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of `CHANGELOG.md`:

```markdown
- **Changed** paged `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending`, `ThenBy` and `ThenByDescending`:
  the ordered paged sequence wraps the BCL `IOrderedAsyncEnumerable<T>`. Keys are computed once per element and a
  `ThenBy` key is evaluated for every element; the output order is unchanged. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

Append to the table of `docs/superpowers/pending-adjustments.md` (the spec's row verbatim; this is the only task
that adds it — Tasks 15–24 and 31 only check it is present):

```markdown
| AotProbe | AotProbe/Program.cs:164-169 | `paged.Where(…).OrderByDescending(…).ThenBy(…).Select(…)` now binds generated overloads and the rebased ordered type; ThenBy's key runs for every element (B10), output unchanged | No code change expected; re-publish the AOT probe and check zero IL warnings |
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged/System.Linq/PagedOperators.cs System.AsyncPaged/OrderedAsyncPagedEnumerable.cs System.AsyncPaged/System.Linq/OrderingExtensions.cs System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs BREAKING-CHANGES.md CHANGELOG.md docs/superpowers/pending-adjustments.md
git commit -F - <<'EOF'
Rebase the ordered paged sequence on the BCL IOrderedAsyncEnumerable

Keys are computed once per element and ThenBy keys for every element, as in
System.Linq.AsyncEnumerable; the private index-sort engine is gone.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Task 10: `ThenBy` / `ThenByDescending` with an asynchronous key (spec 3.4, two MISS overloads)

**Files:**
- Modify: `System.AsyncPaged/System.Linq/OrderingExtensions.cs` (insert after the last `ThenByDescending`, inside `#region ThenBy / ThenByDescending`)
- Test: `System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs` (insert tests)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: `OrderedAsyncPagedEnumerable<T>` implementing `IOrderedAsyncEnumerable<T>`, `PagedOperators.WrapOrdered` (Task 9).
- Produces (public, hand-written, never generated — spec 4.3: an ordered receiver is not generatable):
  `public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null)`
  and the same signature for `ThenByDescending`; private helper `OrderingExtensions.ThenByAsyncKey`.

- [ ] **Step 1: Write the failing tests** — in `System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs`,
insert the following block immediately before the line `    private sealed class CountingComparer : IComparer<int>`:

```csharp
    [Fact]
    public async Task ThenBy_AsyncKey_RefinesThePrimaryKeyAndStaysPaged()
    {
        var source = new TrackingPagedSource<(string Last, string First)>(
            [("B", "c"), ("A", "b"), ("B", "a"), ("A", "a")]);

        IOrderedAsyncPagedEnumerable<(string Last, string First)> ordered = source
            .OrderBy(p => p.Last, StringComparer.Ordinal)
            .ThenBy((p, ct) => ValueTask.FromResult(p.First), StringComparer.Ordinal);

        Assert.Equal([("A", "a"), ("A", "b"), ("B", "a"), ("B", "c")], await ordered.ToListAsync());
        Assert.Equal(4, (await ordered.GetPaginationAsync()).TotalCount);
    }

    [Fact]
    public async Task ThenByDescending_AsyncKey_RefinesThePrimaryKey()
    {
        var source = new TrackingPagedSource<(string Last, string First)>(
            [("B", "c"), ("A", "b"), ("B", "a"), ("A", "a")]);

        IOrderedAsyncPagedEnumerable<(string Last, string First)> ordered = source
            .OrderBy(p => p.Last, StringComparer.Ordinal)
            .ThenByDescending((p, ct) => ValueTask.FromResult(p.First), StringComparer.Ordinal);

        Assert.Equal([("A", "b"), ("A", "a"), ("B", "c"), ("B", "a")], await ordered.ToListAsync());
    }

    [Fact]
    public async Task ThenBy_MixedSyncAndAsyncKeys_StayStable()
    {
        (int Group, int Rank, string Name)[] items =
            [(2, 1, "d"), (1, 2, "b"), (1, 1, "a2"), (2, 1, "c"), (1, 1, "a1")];

        List<string> names = await new TrackingPagedSource<(int Group, int Rank, string Name)>(items)
            .OrderBy(x => x.Group)
            .ThenBy((x, ct) => ValueTask.FromResult(x.Rank))
            .ThenByDescending(x => x.Rank)
            .Select(x => x.Name)
            .ToListAsync();

        // Equal (Group, Rank) pairs keep their source order: "a2" before "a1", "d" before "c".
        Assert.Equal(["a2", "a1", "b", "d", "c"], names);
    }

    [Fact]
    public async Task ThenBy_AsyncKey_KeepsTheStrategy()
    {
        var ordered = (IOrderedAsyncPagedEnumerable<int>)Paged(Items).OrderBy(x => x)
            .WithStrategy(PaginationStrategy.ItemAware);

        await using IAsyncPagedEnumerator<int> enumerator = ordered
            .ThenBy((x, ct) => ValueTask.FromResult(x))
            .GetAsyncEnumerator();

        Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
    }

    [Fact]
    public async Task ThenBy_AsyncKey_ReceivesTheEnumerationToken()
    {
        using var cts = new CancellationTokenSource();
        var seen = new List<CancellationToken>();

        await foreach (int _ in Paged(Items).OrderBy(x => x)
            .ThenBy((x, ct) => { seen.Add(ct); return ValueTask.FromResult(x); })
            .WithCancellation(cts.Token))
        {
        }

        Assert.Equal(Items.Length, seen.Count);
        Assert.All(seen, ct => Assert.Equal(cts.Token, ct));
    }

    [Fact]
    public async Task ThenBy_AsyncKey_DisposalReachesTheRootSource()
    {
        var source = new TrackingPagedSource<int>([2, 1]);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy(x => x).ThenBy((x, ct) => ValueTask.FromResult(-x));
        await ordered.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public void ThenBy_AsyncKey_NullKeySelector_ThrowsArgumentNull()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = Paged(Items).OrderBy(x => x);
        Func<int, CancellationToken, ValueTask<int>> keySelector = null!;

        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => ordered.ThenBy(keySelector));

        Assert.Equal("keySelector", exception.ParamName);
    }

    [Fact]
    public void ThenBy_AsyncKey_ThirdPartyOrderedSequence_ThrowsNotSupported()
    {
        IOrderedAsyncPagedEnumerable<int> thirdParty = new ThirdPartyOrdered();

        Assert.Throws<NotSupportedException>(() => thirdParty.ThenBy((x, ct) => ValueTask.FromResult(x)));
        Assert.Throws<NotSupportedException>(() => thirdParty.ThenByDescending((x, ct) => ValueTask.FromResult(x)));
    }

    /// <summary>An implementation of the public ordered interface that is not a BCL ordered sequence.</summary>
    private sealed class ThirdPartyOrdered : IOrderedAsyncPagedEnumerable<int>
    {
        public IOrderedAsyncPagedEnumerable<int> CreateOrderedEnumerable<TKey>(
            Func<int, TKey> keySelector,
            IComparer<TKey>? comparer,
            bool descending) => this;

        public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            AsyncPagedEnumerator.Empty<int>();

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Pagination.Empty);

        public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => this;

        public ValueTask DisposeAsync() => default;
    }
```

- [ ] **Step 2: Run — expected FAIL (compilation)**

```bash
dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: build FAILS in `OrderedAsyncPagedEnumerableTests.cs` with `CS1593` (delegate `Func<…, string>` does not
take 2 arguments), `CS0411` (type arguments of `OrderingExtensions.ThenBy<TSource, TKey>(IOrderedAsyncPagedEnumerable<TSource>, Func<TSource, TKey>)`
cannot be inferred) and `CS1929` (`IOrderedAsyncPagedEnumerable<int>` has no `ThenBy`; the BCL overload needs an
`IOrderedAsyncEnumerable<int>` receiver).

- [ ] **Step 3: Implement** — in `System.AsyncPaged/System.Linq/OrderingExtensions.cs`, find the end of the
`ThenByDescending(…, IComparer<TKey>? comparer)` method:

```csharp
		return source.CreateOrderedEnumerable(keySelector, comparer, descending: true);
	}
```
and insert after it (one blank line, before `	#endregion`):

```csharp
	/// <summary>
	/// Performs a subsequent ascending ordering of the elements of an already ordered paged sequence according to
	/// a key computed asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">An asynchronous function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <exception cref="NotSupportedException">Thrown when <paramref name="source"/> does not also implement
	/// <see cref="IOrderedAsyncEnumerable{TElement}"/> (a third-party implementation); every sequence returned by
	/// this library does.</exception>
	/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not
	/// the items this operator yields.</remarks>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) =>
		ThenByAsyncKey(source, keySelector, comparer, descending: false);

	/// <summary>
	/// Performs a subsequent descending ordering of the elements of an already ordered paged sequence according to
	/// a key computed asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">An ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">An asynchronous function to extract a key from an element.</param>
	/// <param name="comparer">A comparer to compare keys, or <see langword="null"/> for <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> sorted by the additional key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <exception cref="NotSupportedException">Thrown when <paramref name="source"/> does not also implement
	/// <see cref="IOrderedAsyncEnumerable{TElement}"/> (a third-party implementation); every sequence returned by
	/// this library does.</exception>
	/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not
	/// the items this operator yields.</remarks>
	public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) =>
		ThenByAsyncKey(source, keySelector, comparer, descending: true);

	private static IOrderedAsyncPagedEnumerable<TSource> ThenByAsyncKey<TSource, TKey>(
		IOrderedAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IComparer<TKey>? comparer,
		bool descending)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		if (source is not IOrderedAsyncEnumerable<TSource> ordered)
		{
			throw new NotSupportedException(
				$"'{source.GetType()}' does not implement IOrderedAsyncEnumerable<T>, which an asynchronous ThenBy key requires.");
		}

		// The BCL delegates to ordered.CreateOrderedAsyncEnumerable, so for this library's ordered type the result
		// is already paged and keeps the root source and the strategy, like the synchronous ThenBy.
		IOrderedAsyncEnumerable<TSource> result = descending
			? AsyncEnumerable.ThenByDescending(ordered, keySelector, comparer)
			: AsyncEnumerable.ThenBy(ordered, keySelector, comparer);

		return result as IOrderedAsyncPagedEnumerable<TSource> ?? PagedOperators.WrapOrdered(source, result);
	}
```

- [ ] **Step 4: Run — expected PASS**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~OrderedAsyncPagedEnumerableTests"
```
Expected: `Failed: 0` (18 tests).

- [ ] **Step 5: Green check** — run the green check (Conventions). No public-API snapshot test exists yet (Task 30
creates it; its expected diff counts these two methods under `members added`, `OrderingExtensions` ThenBy and
ThenByDescending +1 each). For reference only, PublicApiGenerator renders them as these two lines of
`public static class OrderingExtensions`:

```text
        public static System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> source, System.Func<TSource, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<TKey>> keySelector, System.Collections.Generic.IComparer<TKey>? comparer = null) { }
        public static System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> source, System.Func<TSource, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<TKey>> keySelector, System.Collections.Generic.IComparer<TKey>? comparer = null) { }
```

- [ ] **Step 6: Docs** — append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of
`CHANGELOG.md` (additive, no BREAKING entry):

```markdown
- **Added** `ThenBy` and `ThenByDescending` with an asynchronous key
  (`Func<TSource, CancellationToken, ValueTask<TKey>>`, optional `IComparer<TKey>`) on
  `IOrderedAsyncPagedEnumerable<T>`. They keep the source's pagination and strategy; before, such a call did not
  compile.
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged/System.Linq/OrderingExtensions.cs System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Add ThenBy and ThenByDescending with an asynchronous key

Delegate to AsyncEnumerable.ThenBy on the ordered paged sequence, which keeps the root
source and the strategy; a third-party ordered implementation gets NotSupportedException.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Task 11: `[OwnsPagedOperators]` and partial owning classes (spec 4.2)

**Files:**
- Create: `System.AsyncPaged/System.Linq/OwnsPagedOperatorsAttribute.cs`
- Modify: the class declaration line of the ten owning classes in `System.AsyncPaged/System.Linq/`:
  `AggregationExtensions.cs:36`, `GroupingExtensions.cs:27`, `JoinExtensions.cs:27`, `OuterJoinExtensions.cs:35`,
  `OrderingExtensions.cs:26`, `PaginationExtensions.cs:26`, `ProjectionExtensions.cs:27`, `SetByExtensions.cs:38`,
  `SetExtensions.cs:26`, `TransformationExtensions.cs:26`
- Test: `System.AsyncPaged.Tests/PagedOperatorsTests.cs` (append one test)

**Interfaces:**
- Consumes: nothing.
- Produces: `[Conditional("XPANDABLES_PAGED_OPERATORS")] [AttributeUsage(AttributeTargets.Class)] internal sealed class System.Linq.OwnsPagedOperatorsAttribute(params string[] names) : Attribute`
  with `public IReadOnlyList<string> Names { get; }`; metadata name `System.Linq.OwnsPagedOperatorsAttribute` (read
  by the generator, Task 12). The ten classes become `public static partial class` (source-only change).
  `MaterializationExtensions` and `WindowingExtensions` own no BCL name and are not touched.

- [ ] **Step 1: Write the failing test** — in `System.AsyncPaged.Tests/PagedOperatorsTests.cs`, insert before the
final closing `}` of the class (after the last test, one blank line):

```csharp
    [Fact]
    public void OwnerAttribute_ExistsButIsNeverEmittedOnTheOwningClasses()
    {
        Type? attribute = typeof(AsyncPagedEnumerable).Assembly.GetType("System.Linq.OwnsPagedOperatorsAttribute");
        Type[] owners =
        [
            typeof(AggregationExtensions), typeof(GroupingExtensions), typeof(JoinExtensions), typeof(OuterJoinExtensions),
            typeof(OrderingExtensions), typeof(PaginationExtensions), typeof(ProjectionExtensions), typeof(SetByExtensions),
            typeof(SetExtensions), typeof(TransformationExtensions),
        ];

        Assert.NotNull(attribute);
        Assert.All(owners, owner => Assert.DoesNotContain(owner.GetCustomAttributesData(), a => a.AttributeType == attribute));
    }
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~OwnerAttribute_ExistsButIsNeverEmittedOnTheOwningClasses"
```
Expected: `Failed: 1` — `Assert.NotNull() Failure: Value is null` (the attribute type does not exist yet).

- [ ] **Step 3: Create** `System.AsyncPaged/System.Linq/OwnsPagedOperatorsAttribute.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Diagnostics;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Names the <see cref="AsyncEnumerable"/> operators whose paged overloads the marked class declares. The
/// paged-operator generator (System.Generators, run by the drift test) writes the generated overloads of those
/// names into <c>System.Linq/Generated/{Class}.PagedOperators.g.cs</c>, as a part of the marked class.
/// </summary>
/// <remarks>
/// The declaring type is part of a method's binary identity, so this routing freezes where each operator lives.
/// The attribute is source-only (<see cref="ConditionalAttribute"/> on a symbol nobody defines): it never reaches
/// the compiled assembly.
/// </remarks>
/// <param name="names">The operator names the marked class owns.</param>
[Conditional("XPANDABLES_PAGED_OPERATORS")]
[AttributeUsage(AttributeTargets.Class)]
internal sealed class OwnsPagedOperatorsAttribute(params string[] names) : Attribute
{
	/// <summary>Gets the operator names the marked class owns.</summary>
	public IReadOnlyList<string> Names { get; } = names;
}
```

- [ ] **Step 4: Annotate the owners** — in each file, replace the class declaration line (left) by the two lines
(right). The XML doc comment above each declaration stays where it is.

| File | Replace | With |
|---|---|---|
| `System.Linq/AggregationExtensions.cs` | `public static class AggregationExtensions` | `[OwnsPagedOperators("AggregateBy", "CountBy", "Index", "Shuffle")]`<br>`public static partial class AggregationExtensions` |
| `System.Linq/GroupingExtensions.cs` | `public static class GroupingExtensions` | `[OwnsPagedOperators("GroupBy")]`<br>`public static partial class GroupingExtensions` |
| `System.Linq/JoinExtensions.cs` | `public static class JoinExtensions` | `[OwnsPagedOperators("GroupJoin", "Join")]`<br>`public static partial class JoinExtensions` |
| `System.Linq/OuterJoinExtensions.cs` | `public static class OuterJoinExtensions` | `[OwnsPagedOperators("LeftJoin", "RightJoin")]`<br>`public static partial class OuterJoinExtensions` |
| `System.Linq/OrderingExtensions.cs` | `public static class OrderingExtensions` | `[OwnsPagedOperators("Order", "OrderDescending", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Reverse")]`<br>`public static partial class OrderingExtensions` |
| `System.Linq/PaginationExtensions.cs` | `public static class PaginationExtensions` | `[OwnsPagedOperators("Chunk", "Skip", "SkipLast", "SkipWhile", "Take", "TakeLast", "TakeWhile", "Where")]`<br>`public static partial class PaginationExtensions` |
| `System.Linq/ProjectionExtensions.cs` | `public static class ProjectionExtensions` | `[OwnsPagedOperators("Select")]`<br>`public static partial class ProjectionExtensions` |
| `System.Linq/SetByExtensions.cs` | `public static class SetByExtensions` | `[OwnsPagedOperators("ExceptBy", "IntersectBy", "UnionBy")]`<br>`public static partial class SetByExtensions` |
| `System.Linq/SetExtensions.cs` | `public static class SetExtensions` | `[OwnsPagedOperators("Append", "Cast", "Concat", "DefaultIfEmpty", "Distinct", "DistinctBy", "Except", "Intersect", "OfType", "Prepend", "Union", "Zip")]`<br>`public static partial class SetExtensions` |
| `System.Linq/TransformationExtensions.cs` | `public static class TransformationExtensions` | `[OwnsPagedOperators("SelectMany")]`<br>`public static partial class TransformationExtensions` |

- [ ] **Step 5: Run — expected PASS**, then the green check

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorsTests"
grep -c "^\[OwnsPagedOperators(" System.AsyncPaged/System.Linq/*.cs | grep -v ":0"
```
Expected: `Failed: 0`; the grep lists exactly the ten files above, each with `:1`. Then the green check: the
public API is unchanged (`partial` is not metadata, and the `[Conditional]` attribute is never emitted —
which the new test also proves).

- [ ] **Step 6: Commit**

```bash
git add System.AsyncPaged/System.Linq/OwnsPagedOperatorsAttribute.cs System.AsyncPaged/System.Linq/*Extensions.cs System.AsyncPaged.Tests/PagedOperatorsTests.cs
git commit -F - <<'EOF'
Route paged operator names to their owning classes

The source-only OwnsPagedOperators attribute freezes today's placement for the generator;
the ten owning classes become partial.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Task 12: `PagedOperatorGenerator` — model, parser and diagnostics XPG001–XPG004 (spec 4.1, 4.3, 4.5)

**Files:**
- Create: `System.Generators/PagedOperatorGenerator.cs`, `System.Generators/PagedOperatorGenerator.Diagnostics.cs`,
  `System.Generators/PagedOperatorGenerator.Parser.cs`, `System.Generators/PagedOperatorGenerator.Emitter.cs`
  (diagnostics only in this task; Task 13 adds the source emission)
- Modify: `System.Generators/AnalyzerReleases.Unshipped.md`
- Test: `System.Generators.Tests/PagedOperatorGeneratorTests.cs` (create)

**Interfaces:**
- Consumes: the metadata names `System.Linq.AsyncEnumerable`, `System.Collections.Generic.IAsyncEnumerable`1`,
  `System.Linq.IOrderedAsyncEnumerable`1`, `System.Collections.Generic.IAsyncPagedEnumerable`1`,
  `System.Collections.Generic.IOrderedAsyncPagedEnumerable`1`, `System.Linq.OwnsPagedOperatorsAttribute`.
- Produces: `public sealed partial class System.Linq.PagedOperatorGenerator : IIncrementalGenerator` — **no
  `[Generator]` attribute** — with private nested `Parser.Parse(Compilation, CancellationToken) → GenerationPlan`,
  `Emitter.Emit(SourceProductionContext, GenerationPlan)`, the symbol-free, value-equatable model
  (`OperatorSpec(Name, Key, TypeParams, Constraints, ReturnType, ReceiverName, ReceiverType, Params, Cref, Shape,
  Reason, TargetClass)`, `ParameterSpec`, `LocationSpec`, `DiagnosticSpec`, `GenerationPlan`, `EquatableArray<T>`,
  `OperatorShape { Wrap, WrapOrdered, NotGeneratable }`), fallback class name `PagedOperatorExtensions`, and the
  diagnostics XPG001–XPG004 (category `Usage`, severity `Error`). Matching key (spec 4.3):
  `{Name}`{arity}({P|O}<{receiver element}>|{refkind }{type}|…)`, method type parameters `!!ordinal`, types by
  metadata name, names and nullable annotations ignored.

- [ ] **Step 1: Write the failing tests** — create `System.Generators.Tests/PagedOperatorGeneratorTests.cs`:

```csharp
namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

/// <summary>
/// Covers <see cref="PagedOperatorGenerator"/> over stub compilations: a small <c>AsyncEnumerable</c> stands in for
/// the BCL, so each test controls exactly which operators exist and which are written by hand.
/// </summary>
public sealed class PagedOperatorGeneratorTests
{
	/// <summary>The paged surface and the helpers generated code binds to (System.AsyncPaged in production).</summary>
	private const string PagedStubs = """
		#nullable enable
		namespace System.Collections.Generic
		{
			public interface IAsyncPagedEnumerable<out T> : IAsyncEnumerable<T> { }
			public interface IOrderedAsyncPagedEnumerable<out T> : IAsyncPagedEnumerable<T> { }
		}

		namespace System.Linq
		{
			[System.AttributeUsage(System.AttributeTargets.Class)]
			internal sealed class OwnsPagedOperatorsAttribute(params string[] names) : System.Attribute
			{
				public string[] Names { get; } = names;
			}

			internal static class PagedOperators
			{
				internal static System.Collections.Generic.IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
					System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,
					System.Collections.Generic.IAsyncEnumerable<TResult> result) => throw null!;

				internal static System.Collections.Generic.IOrderedAsyncPagedEnumerable<T> WrapOrdered<T>(
					System.Collections.Generic.IAsyncPagedEnumerable<T> source,
					IOrderedAsyncEnumerable<T> ordered) => throw null!;
			}
		}
		""";

	/// <summary>A BCL stand-in covering every shape the emitter must reproduce.</summary>
	private const string BclStubs = """
		#nullable enable
		using System.Collections.Generic;
		using System.Threading;
		using System.Threading.Tasks;

		namespace System.Linq
		{
			public interface IOrderedAsyncEnumerable<out TElement> : IAsyncEnumerable<TElement>
			{
				IOrderedAsyncEnumerable<TElement> CreateOrderedAsyncEnumerable<TKey>(Func<TElement, TKey> keySelector, IComparer<TKey>? comparer, bool descending);
			}

			public static class AsyncEnumerable
			{
				public static IAsyncEnumerable<TSource> Where<TSource>(this IAsyncEnumerable<TSource> source, Func<TSource, bool> predicate) => throw null!;
				public static IAsyncEnumerable<TSource> Take<TSource>(this IAsyncEnumerable<TSource> source, int count) => throw null!;
				public static IAsyncEnumerable<TResult> Cast<TResult>(this IAsyncEnumerable<object?> source) => throw null!;
				public static IAsyncEnumerable<TSource?> DefaultIfEmpty<TSource>(this IAsyncEnumerable<TSource> source) => throw null!;
				public static IAsyncEnumerable<(TFirst First, TSecond Second)> Zip<TFirst, TSecond>(this IAsyncEnumerable<TFirst> first, IAsyncEnumerable<TSecond> second) => throw null!;
				public static IAsyncEnumerable<TSource> Pad<TSource>(this IAsyncEnumerable<TSource> source, int count = 3, string label = "x", StringComparison mode = StringComparison.Ordinal, params TSource[] values) => throw null!;
				public static IAsyncEnumerable<KeyValuePair<TKey, int>> CountBy<TSource, TKey>(this IAsyncEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IEqualityComparer<TKey>? keyComparer = null) where TKey : notnull => throw null!;
				public static IOrderedAsyncEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
				public static IOrderedAsyncEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
				public static IAsyncEnumerable<TSource> Shuffle<TSource>(this IAsyncEnumerable<TSource> source) => throw null!;
				public static ValueTask<int> CountAsync<TSource>(this IAsyncEnumerable<TSource> source, CancellationToken cancellationToken = default) => throw null!;
			}
		}
		""";

	/// <summary>The owning classes; ThenBy (an ordered receiver, never generatable) is written by hand.</summary>
	private const string Owners = """
		#nullable enable
		using System.Collections.Generic;

		namespace System.Linq
		{
			[OwnsPagedOperators("Where", "Take", "Cast", "DefaultIfEmpty", "Zip", "Pad", "CountBy")]
			public static partial class SetExtensions
			{
			}

			[OwnsPagedOperators("OrderBy", "ThenBy")]
			public static partial class OrderingExtensions
			{
				public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer) => throw null!;
			}
		}
		""";

	private const string OwnersWithoutThenBy = """
		namespace System.Linq
		{
			[OwnsPagedOperators("Where", "Take", "Cast", "DefaultIfEmpty", "Zip", "Pad", "CountBy")]
			public static partial class SetExtensions
			{
			}

			[OwnsPagedOperators("OrderBy", "ThenBy")]
			public static partial class OrderingExtensions
			{
			}
		}
		""";

	[Fact]
	public void CompleteSurface_ReportsNoDiagnostic()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		Assert.Empty(result.Diagnostics);
	}

	[Fact]
	public void OrderedReceiverWithoutHandWrittenOverload_ReportsXPG001AtTheOwner()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, OwnersWithoutThenBy);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG001", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Equal(
			"AsyncEnumerable.ThenBy<TSource, TKey>(IOrderedAsyncEnumerable<TSource>, Func<TSource, TKey>, IComparer<TKey>?) returns a sequence but has no paged overload and cannot be generated: its receiver is IOrderedAsyncEnumerable<T>, which IOrderedAsyncPagedEnumerable<T> does not implement. Declare it by hand in System.AsyncPaged/System.Linq.",
			diagnostic.GetMessage(CultureInfo.InvariantCulture));
		Assert.Equal("Owners.cs", diagnostic.Location.GetLineSpan().Path);
		Assert.Equal(7, diagnostic.Location.GetLineSpan().StartLinePosition.Line);
	}

	[Fact]
	public void NonPartialOwner_ReportsXPG002()
	{
		string owners = Owners.Replace("public static partial class SetExtensions", "public static class SetExtensions", StringComparison.Ordinal);

		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, owners);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG002", diagnostic.Id);
		Assert.Equal(
			"'SetExtensions' owns 'Where, Take, Cast, DefaultIfEmpty, Zip, Pad, CountBy' but is not partial; mark it partial",
			diagnostic.GetMessage(CultureInfo.InvariantCulture));
		Assert.Equal("Owners.cs", diagnostic.Location.GetLineSpan().Path);
	}

	[Fact]
	public void MissingAsyncEnumerable_ReportsXPG003()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, Owners);

		Assert.Contains(result.Diagnostics, static d =>
			d.Id == "XPG003"
			&& d.GetMessage(CultureInfo.InvariantCulture) == "'System.Linq.AsyncEnumerable' was not found in the compilation; paged operators cannot be generated"
			&& d.Location == Location.None);
	}

	[Fact]
	public void MissingOwnerAttribute_ReportsXPG003()
	{
		string paged = PagedStubs.Replace("OwnsPagedOperatorsAttribute", "SomethingElseAttribute", StringComparison.Ordinal);

		(GeneratorDriverRunResult result, _) = Run(paged, BclStubs);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG003", diagnostic.Id);
		Assert.Contains("'System.Linq.OwnsPagedOperatorsAttribute' was not found", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
	}

	[Fact]
	public void NameClaimedByTwoClasses_ReportsXPG004()
	{
		const string second = """
			namespace System.Linq
			{
				[OwnsPagedOperators("Where")]
				public static partial class PaginationExtensions
				{
				}
			}
			""";

		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners, second);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal("XPG004", diagnostic.Id);
		Assert.Equal("'Where' is claimed by both 'PaginationExtensions' and 'SetExtensions'", diagnostic.GetMessage(CultureInfo.InvariantCulture));
	}

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(params string[] sources)
	{
		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose);

		var compilation = CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			sources.Select((s, i) => CSharpSyntaxTree.ParseText(s, parseOptions, path: s.Contains("class SetExtensions", StringComparison.Ordinal) ? "Owners.cs" : $"Source{i}.cs")),
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return (driver.GetRunResult(), output);
	}

	/// <summary>
	/// The core library only: <c>IAsyncEnumerable&lt;T&gt;</c> and the delegate, comparer and tuple types live there,
	/// while the real <c>System.Linq.AsyncEnumerable</c> assembly is left out so the stub is the only BCL surface.
	/// </summary>
	private static MetadataReference[] GetReferences()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeof(object).Assembly.Location };
		foreach (string name in new[] { "netstandard", "System.Runtime" })
		{
			paths.Add(Assembly.Load(name).Location);
		}

		return [.. paths.Select(static p => MetadataReference.CreateFromFile(p))];
	}
}
```

- [ ] **Step 2: Run — expected FAIL (compilation)**

```bash
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests"
```
Expected: build FAILS with `CS0246: The type or namespace name 'PagedOperatorGenerator' could not be found`.

- [ ] **Step 3: Create** `System.Generators/PagedOperatorGenerator.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using Microsoft.CodeAnalysis;

namespace System.Linq;

/// <summary>
/// Writes the paged counterpart of every <c>System.Linq.AsyncEnumerable</c> operator that has no hand-written
/// overload in Xpandables.AsyncPaged: the BCL signature with <c>IAsyncPagedEnumerable&lt;T&gt;</c> (or
/// <c>IOrderedAsyncPagedEnumerable&lt;T&gt;</c>) as receiver and return type, forwarding to the BCL through
/// <c>System.Linq.PagedOperators.Wrap</c> / <c>WrapOrdered</c>.
/// </summary>
/// <remarks>
/// A repository tool, deliberately <b>not</b> registered with <see cref="GeneratorAttribute"/>: it ships inertly
/// in the Xpandables.Generators package and no consumer's compiler ever runs it. The drift test of
/// System.Generators.Tests (<c>PagedOperatorGeneratorTests</c>) runs it over the System.AsyncPaged sources and
/// compares its output with the committed <c>System.AsyncPaged/System.Linq/Generated/*.PagedOperators.g.cs</c>;
/// with <c>XPANDABLES_REGENERATE=1</c> it rewrites them. Operators are routed to the class that names them in an
/// <c>[OwnsPagedOperators]</c> attribute; a hand-written overload with the same CLR signature always wins.
/// </remarks>
public sealed partial class PagedOperatorGenerator : IIncrementalGenerator
{
	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValueProvider<GenerationPlan> plan =
			context.CompilationProvider.Select(static (compilation, cancellationToken) => Parser.Parse(compilation, cancellationToken));

		context.RegisterSourceOutput(plan, static (spc, generationPlan) => Emitter.Emit(spc, generationPlan));
	}
}
```

- [ ] **Step 4: Create** `System.Generators/PagedOperatorGenerator.Diagnostics.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using Microsoft.CodeAnalysis;

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private static readonly DiagnosticDescriptor _missingCounterpart = new(
		"XPG001",
		"Paged counterpart missing",
		"AsyncEnumerable.{0}{1} returns a sequence but has no paged overload and cannot be generated: {2}. Declare it by hand in System.AsyncPaged/System.Linq.",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _ownerNotPartial = new(
		"XPG002",
		"Owning class must be partial",
		"'{1}' owns '{0}' but is not partial; mark it partial",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _requiredTypeMissing = new(
		"XPG003",
		"Required type not found",
		"'{0}' was not found in the compilation; paged operators cannot be generated",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _claimedTwice = new(
		"XPG004",
		"Operator claimed twice",
		"'{0}' is claimed by both '{1}' and '{2}'",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static DiagnosticDescriptor Descriptor(string id) => id switch
	{
		"XPG001" => _missingCounterpart,
		"XPG002" => _ownerNotPartial,
		"XPG003" => _requiredTypeMissing,
		_ => _claimedTwice,
	};
}
```

- [ ] **Step 5: Create** `System.Generators/PagedOperatorGenerator.Parser.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private enum OperatorShape
	{
		Wrap,
		WrapOrdered,
		NotGeneratable,
	}

	/// <summary>An immutable array compared by content, so that the model records compare by value.</summary>
	private readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>
		where T : IEquatable<T>
	{
		public ImmutableArray<T> Items { get; } = items.IsDefault ? [] : items;

		public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

		public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);

		public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

		public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

		public override int GetHashCode()
		{
			int hash = 17;
			foreach (T item in Items)
			{
				hash = unchecked((hash * 31) + (item?.GetHashCode() ?? 0));
			}

			return hash;
		}
	}

	private sealed record ParameterSpec(string Name, string Type, string? DefaultValue, bool IsParams);

	/// <summary>One BCL overload without a hand-written paged counterpart: everything the emitter writes.</summary>
	private sealed record OperatorSpec(
		string Name,
		string Key,
		EquatableArray<string> TypeParams,
		EquatableArray<string> Constraints,
		string ReturnType,
		string ReceiverName,
		string ReceiverType,
		EquatableArray<ParameterSpec> Params,
		string Cref,
		OperatorShape Shape,
		string? Reason,
		string TargetClass);

	private sealed record LocationSpec(
		string Path,
		int Start,
		int Length,
		int StartLine,
		int StartCharacter,
		int EndLine,
		int EndCharacter)
	{
		public static LocationSpec? From(Location? location)
		{
			if (location is null || !location.IsInSource)
			{
				return null;
			}

			FileLinePositionSpan span = location.GetLineSpan();
			return new LocationSpec(
				span.Path,
				location.SourceSpan.Start,
				location.SourceSpan.Length,
				span.StartLinePosition.Line,
				span.StartLinePosition.Character,
				span.EndLinePosition.Line,
				span.EndLinePosition.Character);
		}

		public Location ToLocation() =>
			Location.Create(
				Path,
				new TextSpan(Start, Length),
				new LinePositionSpan(new LinePosition(StartLine, StartCharacter), new LinePosition(EndLine, EndCharacter)));
	}

	private sealed record DiagnosticSpec(string Id, EquatableArray<string> Arguments, LocationSpec? Location);

	private sealed record GenerationPlan(EquatableArray<OperatorSpec> Operators, EquatableArray<DiagnosticSpec> Diagnostics);

	private static class Parser
	{
		internal const string FallbackClass = "PagedOperatorExtensions";

		private const string AsyncEnumerableName = "System.Linq.AsyncEnumerable";
		private const string SequenceName = "System.Collections.Generic.IAsyncEnumerable`1";
		private const string OrderedSequenceName = "System.Linq.IOrderedAsyncEnumerable`1";
		private const string PagedName = "System.Collections.Generic.IAsyncPagedEnumerable`1";
		private const string OrderedPagedName = "System.Collections.Generic.IOrderedAsyncPagedEnumerable`1";
		private const string OwnerAttributeName = "System.Linq.OwnsPagedOperatorsAttribute";

		private static readonly SymbolDisplayFormat _typeFormat =
			SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

		private static readonly SymbolDisplayFormat _messageFormat = new(
			genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
			memberOptions: SymbolDisplayMemberOptions.IncludeParameters,
			parameterOptions: SymbolDisplayParameterOptions.IncludeType,
			miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

		// Attributes the compiler writes for nullability and tuple names; any other parameter attribute may carry
		// meaning a forwarding overload would drop.
		private static readonly ImmutableHashSet<string> _neutralAttributes = ImmutableHashSet.Create(
			StringComparer.Ordinal,
			"System.Runtime.CompilerServices.NullableAttribute",
			"System.Runtime.CompilerServices.NullableContextAttribute",
			"System.Runtime.CompilerServices.TupleElementNamesAttribute");

		internal static GenerationPlan Parse(Compilation compilation, CancellationToken cancellationToken)
		{
			var diagnostics = new List<DiagnosticSpec>();

			INamedTypeSymbol? bcl = Resolve(compilation, AsyncEnumerableName, diagnostics);
			INamedTypeSymbol? sequence = Resolve(compilation, SequenceName, diagnostics);
			INamedTypeSymbol? orderedSequence = Resolve(compilation, OrderedSequenceName, diagnostics);
			INamedTypeSymbol? paged = Resolve(compilation, PagedName, diagnostics);
			INamedTypeSymbol? orderedPaged = Resolve(compilation, OrderedPagedName, diagnostics);
			INamedTypeSymbol? ownerAttribute = Resolve(compilation, OwnerAttributeName, diagnostics);

			if (bcl is null || sequence is null || orderedSequence is null || paged is null || orderedPaged is null || ownerAttribute is null)
			{
				return new GenerationPlan(new([]), new([.. diagnostics]));
			}

			INamedTypeSymbol[] types = [.. AllTypes(compilation.Assembly.GlobalNamespace)
				.OrderBy(static t => t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), StringComparer.Ordinal)];

			Dictionary<string, (string Class, LocationSpec? Location)> owners = ReadOwners(types, ownerAttribute, diagnostics, cancellationToken);
			HashSet<string> declared = ReadDeclared(types, paged, orderedPaged);

			var operators = new List<OperatorSpec>();
			foreach (IMethodSymbol method in bcl.GetMembers().OfType<IMethodSymbol>())
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (!IsOperator(method, sequence, orderedSequence))
				{
					continue;
				}

				bool orderedReceiver = SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, orderedSequence);
				string key = Key(method, orderedReceiver);
				if (declared.Contains(key))
				{
					continue; // Hand-written wins.
				}

				(string targetClass, LocationSpec? ownerLocation) = owners.TryGetValue(method.Name, out (string Class, LocationSpec? Location) owner)
					? owner
					: (FallbackClass, null);

				OperatorSpec spec = Describe(method, key, orderedReceiver, orderedSequence, targetClass);
				if (spec.Shape == OperatorShape.NotGeneratable)
				{
					string display = method.ToDisplayString(_messageFormat);
					diagnostics.Add(new DiagnosticSpec(
						"XPG001",
						new([method.Name, display.Substring(method.Name.Length), spec.Reason ?? string.Empty]),
						ownerLocation));
				}

				operators.Add(spec);
			}

			return new GenerationPlan(
				new([.. operators.OrderBy(static o => o.Name, StringComparer.Ordinal).ThenBy(static o => o.Key, StringComparer.Ordinal)]),
				new([.. diagnostics]));
		}

		private static INamedTypeSymbol? Resolve(Compilation compilation, string metadataName, List<DiagnosticSpec> diagnostics)
		{
			INamedTypeSymbol? type = compilation.GetTypeByMetadataName(metadataName);
			if (type is null)
			{
				diagnostics.Add(new DiagnosticSpec("XPG003", new([metadataName]), null));
			}

			return type;
		}

		private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
		{
			foreach (INamedTypeSymbol type in ns.GetTypeMembers())
			{
				yield return type;
			}

			foreach (INamespaceSymbol child in ns.GetNamespaceMembers())
			{
				foreach (INamedTypeSymbol type in AllTypes(child))
				{
					yield return type;
				}
			}
		}

		private static Dictionary<string, (string Class, LocationSpec? Location)> ReadOwners(
			INamedTypeSymbol[] types,
			INamedTypeSymbol ownerAttribute,
			List<DiagnosticSpec> diagnostics,
			CancellationToken cancellationToken)
		{
			var owners = new Dictionary<string, (string Class, LocationSpec? Location)>(StringComparer.Ordinal);

			foreach (INamedTypeSymbol type in types)
			{
				foreach (AttributeData attribute in type.GetAttributes())
				{
					if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, ownerAttribute))
					{
						continue;
					}

					LocationSpec? location = LocationSpec.From(attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation());
					string[] names = attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array
						? [.. attribute.ConstructorArguments[0].Values.Select(static v => v.Value as string).OfType<string>()]
						: [];

					if (!IsPartial(type, cancellationToken))
					{
						diagnostics.Add(new DiagnosticSpec("XPG002", new([string.Join(", ", names), type.Name]), location));
					}

					foreach (string name in names)
					{
						if (owners.TryGetValue(name, out (string Class, LocationSpec? Location) existing))
						{
							diagnostics.Add(new DiagnosticSpec("XPG004", new([name, existing.Class, type.Name]), location));
						}
						else
						{
							owners[name] = (type.Name, location);
						}
					}
				}
			}

			return owners;
		}

		private static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellationToken) =>
			type.DeclaringSyntaxReferences.Any(reference =>
				reference.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration
				&& declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

		private static HashSet<string> ReadDeclared(INamedTypeSymbol[] types, INamedTypeSymbol paged, INamedTypeSymbol orderedPaged)
		{
			var declared = new HashSet<string>(StringComparer.Ordinal);

			foreach (INamedTypeSymbol type in types.Where(static t => t.IsStatic && t.DeclaredAccessibility == Accessibility.Public))
			{
				foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>())
				{
					if (!method.IsExtensionMethod || method.DeclaredAccessibility != Accessibility.Public)
					{
						continue;
					}

					ITypeSymbol receiver = method.Parameters[0].Type.OriginalDefinition;
					if (SymbolEqualityComparer.Default.Equals(receiver, paged))
					{
						declared.Add(Key(method, orderedReceiver: false));
					}
					else if (SymbolEqualityComparer.Default.Equals(receiver, orderedPaged))
					{
						declared.Add(Key(method, orderedReceiver: true));
					}
				}
			}

			return declared;
		}

		private static bool IsOperator(IMethodSymbol method, INamedTypeSymbol sequence, INamedTypeSymbol orderedSequence)
		{
			bool IsSequence(ITypeSymbol type) =>
				type is INamedTypeSymbol named
				&& (SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, sequence)
					|| SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, orderedSequence));

			return method.DeclaredAccessibility == Accessibility.Public
				&& method.IsStatic
				&& method.Parameters.Length > 0
				&& IsSequence(method.Parameters[0].Type)
				&& IsSequence(method.ReturnType);
		}

		/// <summary>
		/// The CLR-signature identity of an overload: name, arity, receiver kind and element type, then the ref kind
		/// and type of every later parameter, with method type parameters written <c>!!ordinal</c>. Parameter
		/// names and nullable annotations are not part of it; two methods with one key cannot coexist.
		/// </summary>
		private static string Key(IMethodSymbol method, bool orderedReceiver)
		{
			ITypeSymbol element = ((INamedTypeSymbol)method.Parameters[0].Type).TypeArguments[0];
			IEnumerable<string> tail = method.Parameters.Skip(1).Select(static p => (p.RefKind == RefKind.None ? string.Empty : p.RefKind + " ") + Normalize(p.Type));

			return method.Name + "`" + method.TypeParameters.Length
				+ "(" + (orderedReceiver ? "O<" : "P<") + Normalize(element) + ">"
				+ string.Concat(tail.Select(static t => "|" + t)) + ")";
		}

		private static string Normalize(ITypeSymbol type) => type switch
		{
			ITypeParameterSymbol parameter => (parameter.TypeParameterKind == TypeParameterKind.Method ? "!!" : "!") + parameter.Ordinal,
			IArrayTypeSymbol array => Normalize(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
			IPointerTypeSymbol pointer => Normalize(pointer.PointedAtType) + "*",
			INamedTypeSymbol named => MetadataName(named.OriginalDefinition)
				+ (named.TypeArguments.Length == 0 ? string.Empty : "<" + string.Join(",", named.TypeArguments.Select(Normalize)) + ">"),
			_ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
		};

		private static string MetadataName(INamedTypeSymbol type) =>
			type.ContainingType is { } containing
				? MetadataName(containing) + "+" + type.MetadataName
				: (type.ContainingNamespace is null || type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString() + ".") + type.MetadataName;

		private static OperatorSpec Describe(
			IMethodSymbol method,
			string key,
			bool orderedReceiver,
			INamedTypeSymbol orderedSequence,
			string targetClass)
		{
			var receiverType = (INamedTypeSymbol)method.Parameters[0].Type;
			var returnType = (INamedTypeSymbol)method.ReturnType;
			bool orderedResult = SymbolEqualityComparer.Default.Equals(returnType.OriginalDefinition, orderedSequence);

			string? reason = NotGeneratableReason(method, orderedReceiver, orderedResult, receiverType, returnType);
			OperatorShape shape = reason is not null ? OperatorShape.NotGeneratable
				: orderedResult ? OperatorShape.WrapOrdered
				: OperatorShape.Wrap;

			string pagedReturn = orderedResult
				? "global::System.Collections.Generic.IOrderedAsyncPagedEnumerable<"
				: "global::System.Collections.Generic.IAsyncPagedEnumerable<";

			return new OperatorSpec(
				method.Name,
				key,
				new([.. method.TypeParameters.Select(static t => Escape(t.Name))]),
				new([.. method.TypeParameters.Select(Constraint).OfType<string>()]),
				pagedReturn + returnType.TypeArguments[0].ToDisplayString(_typeFormat) + ">",
				Escape(method.Parameters[0].Name),
				"global::System.Collections.Generic.IAsyncPagedEnumerable<" + receiverType.TypeArguments[0].ToDisplayString(_typeFormat) + ">",
				new([.. method.Parameters.Skip(1).Select(static p => new ParameterSpec(Escape(p.Name), p.Type.ToDisplayString(_typeFormat), DefaultValue(p), p.IsParams))]),
				Cref(method),
				shape,
				reason,
				targetClass);
		}

		private static string? NotGeneratableReason(
			IMethodSymbol method,
			bool orderedReceiver,
			bool orderedResult,
			INamedTypeSymbol receiverType,
			INamedTypeSymbol returnType)
		{
			if (orderedReceiver)
			{
				return "its receiver is IOrderedAsyncEnumerable<T>, which IOrderedAsyncPagedEnumerable<T> does not implement";
			}

			if (orderedResult && !SymbolEqualityComparer.Default.Equals(receiverType.TypeArguments[0], returnType.TypeArguments[0]))
			{
				return "it returns an ordered sequence of another element type";
			}

			foreach (IParameterSymbol parameter in method.Parameters)
			{
				if (parameter.RefKind != RefKind.None)
				{
					return $"parameter '{parameter.Name}' is passed by reference";
				}

				if (parameter.ScopedKind != ScopedKind.None)
				{
					return $"parameter '{parameter.Name}' is scoped";
				}

				if (parameter.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
				{
					return $"parameter '{parameter.Name}' has a pointer type";
				}

				AttributeData? attribute = parameter.GetAttributes().FirstOrDefault(static a =>
					!_neutralAttributes.Contains(a.AttributeClass?.ToDisplayString() ?? string.Empty));
				if (attribute is not null)
				{
					return $"parameter '{parameter.Name}' carries [{attribute.AttributeClass?.Name}]";
				}
			}

			return null;
		}

		private static string? Constraint(ITypeParameterSymbol parameter)
		{
			var parts = new List<string>();

			if (parameter.HasReferenceTypeConstraint)
			{
				parts.Add(parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
			}
			else if (parameter.HasUnmanagedTypeConstraint)
			{
				parts.Add("unmanaged");
			}
			else if (parameter.HasValueTypeConstraint)
			{
				parts.Add("struct");
			}
			else if (parameter.HasNotNullConstraint)
			{
				parts.Add("notnull");
			}

			parts.AddRange(parameter.ConstraintTypes.Select(static t => t.ToDisplayString(_typeFormat)));

			if (parameter.HasConstructorConstraint)
			{
				parts.Add("new()");
			}

			if (parameter.AllowsRefLikeType)
			{
				parts.Add("allows ref struct");
			}

			return parts.Count == 0 ? null : "where " + Escape(parameter.Name) + " : " + string.Join(", ", parts);
		}

		private static string? DefaultValue(IParameterSymbol parameter)
		{
			if (!parameter.HasExplicitDefaultValue)
			{
				return null;
			}

			object? value = parameter.ExplicitDefaultValue;
			if (value is null)
			{
				return parameter.Type.IsReferenceType || parameter.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
					? "null"
					: "default";
			}

			string literal = SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false) ?? "default";
			return parameter.Type.TypeKind == TypeKind.Enum
				? "(" + parameter.Type.ToDisplayString(_typeFormat) + ")(" + literal + ")"
				: literal;
		}

		private static string Cref(IMethodSymbol method) =>
			method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + method.Name
			+ (method.TypeParameters.Length == 0 ? string.Empty : "{" + string.Join(", ", method.TypeParameters.Select(static t => t.Name)) + "}")
			+ "(" + string.Join(", ", method.Parameters.Select(static p => CrefType(p.Type))) + ")";

		private static string CrefType(ITypeSymbol type) => type switch
		{
			ITypeParameterSymbol parameter => parameter.Name,
			IArrayTypeSymbol array => CrefType(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
			INamedTypeSymbol { IsGenericType: true } named =>
				(named.ContainingType is { } containing
					? CrefType(containing) + "."
					: "global::" + (named.ContainingNamespace.IsGlobalNamespace ? string.Empty : named.ContainingNamespace.ToDisplayString() + "."))
				+ named.Name + "{" + string.Join(", ", named.TypeArguments.Select(CrefType)) + "}",
			_ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
		};

		private static string Escape(string name) =>
			SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
	}
}
```

- [ ] **Step 6: Create** `System.Generators/PagedOperatorGenerator.Emitter.cs` (reports the diagnostics; emission
comes in Task 13):

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using Microsoft.CodeAnalysis;

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private static class Emitter
	{
		internal static void Emit(SourceProductionContext context, GenerationPlan plan)
		{
			foreach (DiagnosticSpec diagnostic in plan.Diagnostics.Items)
			{
				context.ReportDiagnostic(Diagnostic.Create(
					Descriptor(diagnostic.Id),
					diagnostic.Location?.ToLocation() ?? Location.None,
					[.. diagnostic.Arguments.Items]));
			}
		}
	}
}
```

- [ ] **Step 7: Release tracking** — append to `System.Generators/AnalyzerReleases.Unshipped.md`, after the line
`XCT002 | Usage | Error | Cache type name is empty` (without these rows the generator build fails with RS2000):

```text
XPG001 | Usage | Error | Paged counterpart missing
XPG002 | Usage | Error | Owning class must be partial
XPG003 | Usage | Error | Required type not found
XPG004 | Usage | Error | Operator claimed twice
```

- [ ] **Step 8: Run — expected PASS**, then the green check

```bash
dotnet build System.Generators/System.Generators.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests"
grep -n "\[Generator" System.Generators/PagedOperator*.cs; echo "grep-exit=$?"
```
Expected: `0 Warning(s)`, `0 Error(s)`; `Passed: 6`; no grep match and `grep-exit=1` (DoD 5). Then the green check.

- [ ] **Step 9: Commit**

```bash
git add System.Generators/PagedOperatorGenerator.cs System.Generators/PagedOperatorGenerator.Diagnostics.cs System.Generators/PagedOperatorGenerator.Parser.cs System.Generators/PagedOperatorGenerator.Emitter.cs System.Generators/AnalyzerReleases.Unshipped.md System.Generators.Tests/PagedOperatorGeneratorTests.cs
git commit -F - <<'EOF'
Add the PagedOperatorGenerator parser and diagnostics

Matches BCL AsyncEnumerable overloads to hand-written paged ones by CLR signature and
reports XPG001-XPG004. Not registered with [Generator]: a repository tool run by tests.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Task 13: `PagedOperatorGenerator` — emission with exact BCL signatures (spec 4.4)

**Files:**
- Modify: `System.Generators/PagedOperatorGenerator.Emitter.cs` (whole file replaced)
- Test: `System.Generators.Tests/PagedOperatorGeneratorTests.cs` (insert tests and helpers)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: the Task 12 model and parser.
- Produces: one source per target class, hint name `{Class}.PagedOperators.g.cs`, text:
  `// <auto-generated/>`, `#nullable enable`, blank line, `namespace System.Linq;`, blank line,
  `public static partial class {Class}` (the fallback class `PagedOperatorExtensions` also gets a `/// <summary>`),
  methods ordered by `(Name, Key)` and separated by one blank line, each with
  `/// <inheritdoc cref="global::System.Linq.AsyncEnumerable.X{…}(…)"/>` and the spec 3.6 `<remarks>` sentence,
  one parameter per line, `where` clauses on their own lines, body
  `global::System.Linq.PagedOperators.Wrap|WrapOrdered({receiver},` / `global::System.Linq.AsyncEnumerable.X<…>(…));`;
  tabs, CRLF, trailing newline. Test helpers `TrustedPlatformReferences()`, `AssertCompiles(...)`, `GetSource(...)`,
  `SignatureFormat`, `SubstituteReceiverAndReturn(...)` (used by Task 14).

- [ ] **Step 1: Write the failing tests** — in `System.Generators.Tests/PagedOperatorGeneratorTests.cs`:

(a) insert the following block immediately before the line
`	private static (GeneratorDriverRunResult Result, Compilation Output) Run(params string[] sources)`:

```csharp
	[Fact]
	public void AnyError_EmitsNothing()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, OwnersWithoutThenBy);

		Assert.NotEmpty(result.Diagnostics);
		Assert.Empty(result.GeneratedTrees);
	}

	[Fact]
	public void Operators_AreRoutedToTheirOwnerFile_AndUnownedOnesToTheFallbackClass()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		Assert.Equal(
			["OrderingExtensions.PagedOperators.g.cs", "PagedOperatorExtensions.PagedOperators.g.cs", "SetExtensions.PagedOperators.g.cs"],
			result.Results.Single().GeneratedSources.Select(static s => s.HintName).OrderBy(static h => h, StringComparer.Ordinal));

		string fallback = GetSource(result, "PagedOperatorExtensions.PagedOperators.g.cs");
		Assert.Contains("/// <summary>Paged overloads of <see cref=\"global::System.Linq.AsyncEnumerable\"/> operators that no class owns yet.</summary>\r\npublic static partial class PagedOperatorExtensions\r\n", fallback, StringComparison.Ordinal);
		Assert.Contains(" Shuffle<TSource>(", fallback, StringComparison.Ordinal);
	}

	[Fact]
	public void GeneratedFile_HasTheHeaderAndCrlfLineEndings()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		string text = GetSource(result, "SetExtensions.PagedOperators.g.cs");

		Assert.StartsWith("// <auto-generated/>\r\n#nullable enable\r\n\r\nnamespace System.Linq;\r\n\r\npublic static partial class SetExtensions\r\n{\r\n", text, StringComparison.Ordinal);
		Assert.EndsWith("}\r\n", text, StringComparison.Ordinal);
		Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public void Methods_AreOrderedByNameThenKey_AndForwardThroughWrap()
	{
		(GeneratorDriverRunResult result, _) = Run(PagedStubs, BclStubs, Owners);

		string set = GetSource(result, "SetExtensions.PagedOperators.g.cs");
		string[] names = ["Cast<", "CountBy<", "DefaultIfEmpty<", "Pad<", "Take<", "Where<", "Zip<"];
		int[] positions = [.. names.Select(n => set.IndexOf(" " + n, StringComparison.Ordinal))];
		Assert.All(positions, static p => Assert.True(p > 0));
		Assert.Equal(positions.OrderBy(static p => p), positions);

		Assert.Contains(
			"\t/// <inheritdoc cref=\"global::System.Linq.AsyncEnumerable.Where{TSource}(global::System.Collections.Generic.IAsyncEnumerable{TSource}, global::System.Func{TSource, bool})\"/>\r\n"
			+ "\t/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</remarks>\r\n"
			+ "\tpublic static global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> Where<TSource>(\r\n"
			+ "\t\tthis global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,\r\n"
			+ "\t\tglobal::System.Func<TSource, bool> predicate) =>\r\n"
			+ "\t\tglobal::System.Linq.PagedOperators.Wrap(source,\r\n"
			+ "\t\t\tglobal::System.Linq.AsyncEnumerable.Where<TSource>(source, predicate));\r\n",
			set,
			StringComparison.Ordinal);

		Assert.Contains(
			"\t\tglobal::System.Collections.Generic.IEqualityComparer<TKey>? keyComparer = null)\r\n"
			+ "\t\twhere TKey : notnull =>\r\n",
			set,
			StringComparison.Ordinal);

		string ordering = GetSource(result, "OrderingExtensions.PagedOperators.g.cs");
		Assert.Contains(
			"\t\tglobal::System.Linq.PagedOperators.WrapOrdered(source,\r\n"
			+ "\t\t\tglobal::System.Linq.AsyncEnumerable.OrderBy<TSource, TKey>(source, keySelector, comparer));\r\n",
			ordering,
			StringComparison.Ordinal);
	}

	[Fact]
	public void HandWrittenOverload_WithOtherParameterNames_SuppressesExactlyThatOverload()
	{
		const string handWritten = """
			namespace System.Linq
			{
				public static partial class SetExtensions
				{
					public static System.Collections.Generic.IAsyncPagedEnumerable<T> Take<T>(this System.Collections.Generic.IAsyncPagedEnumerable<T> items, int n) => throw null!;
				}
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PagedStubs, BclStubs, Owners, handWritten);

		string set = GetSource(result, "SetExtensions.PagedOperators.g.cs");
		Assert.DoesNotContain(" Take<", set, StringComparison.Ordinal);
		Assert.Contains(" Where<TSource>(", set, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void EmittedSignatures_EqualTheBclSignatures()
	{
		(GeneratorDriverRunResult result, Compilation output) = Run(PagedStubs, BclStubs, Owners);

		INamedTypeSymbol bcl = output.GetTypeByMetadataName("System.Linq.AsyncEnumerable")!;
		string[] expected = [.. bcl.GetMembers().OfType<IMethodSymbol>()
			.Where(static m => m.Name is not ("ThenBy" or "CountAsync"))
			.Select(static m => SubstituteReceiverAndReturn(m.ToDisplayString(SignatureFormat)))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		string[] actual = [.. result.GeneratedTrees
			.SelectMany(static tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
			.Select(declaration => output.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration)!.ToDisplayString(SignatureFormat))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		Assert.Equal(expected, actual);
	}

	[Fact]
	public void GeneratedCode_Compiles_AndItsCrefsResolve()
	{
		(GeneratorDriverRunResult result, Compilation output) = Run(PagedStubs, BclStubs, Owners);

		// The trees are parsed with DocumentationMode.Diagnose: an unresolvable cref is warning CS1574.
		AssertCompiles(result, output);
	}

	[Fact]
	public void RealBclSurface_GeneratesEveryOverloadButTheThenByFamily_AndItCompiles()
	{
		const string owners = """
			#nullable enable
			using System.Collections.Generic;
			using System.Threading;
			using System.Threading.Tasks;

			namespace System.Linq
			{
				[OwnsPagedOperators("AggregateBy", "CountBy", "Index", "Shuffle")] public static partial class AggregationExtensions { }
				[OwnsPagedOperators("GroupBy")] public static partial class GroupingExtensions { }
				[OwnsPagedOperators("GroupJoin", "Join")] public static partial class JoinExtensions { }
				[OwnsPagedOperators("LeftJoin", "RightJoin")] public static partial class OuterJoinExtensions { }
				[OwnsPagedOperators("Chunk", "Skip", "SkipLast", "SkipWhile", "Take", "TakeLast", "TakeWhile", "Where")] public static partial class PaginationExtensions { }
				[OwnsPagedOperators("Select")] public static partial class ProjectionExtensions { }
				[OwnsPagedOperators("ExceptBy", "IntersectBy", "UnionBy")] public static partial class SetByExtensions { }
				[OwnsPagedOperators("Append", "Cast", "Concat", "DefaultIfEmpty", "Distinct", "DistinctBy", "Except", "Intersect", "OfType", "Prepend", "Union", "Zip")] public static partial class SetExtensions { }
				[OwnsPagedOperators("SelectMany")] public static partial class TransformationExtensions { }

				[OwnsPagedOperators("Order", "OrderDescending", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Reverse")]
				public static partial class OrderingExtensions
				{
					public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
					public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) => throw null!;
					public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null) => throw null!;
					public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null) => throw null!;
				}
			}
			""";

		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose);
		var compilation = CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			[CSharpSyntaxTree.ParseText(PagedStubs, parseOptions), CSharpSyntaxTree.ParseText(owners, parseOptions)],
			TrustedPlatformReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		GeneratorDriverRunResult result = driver.GetRunResult();

		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);

		INamedTypeSymbol bcl = output.GetTypeByMetadataName("System.Linq.AsyncEnumerable")!;
		string[] expected = [.. bcl.GetMembers().OfType<IMethodSymbol>()
			.Where(static m => m.DeclaredAccessibility == Accessibility.Public && m.Parameters.Length > 0
				&& m.Name is not ("ThenBy" or "ThenByDescending")
				&& m.Parameters[0].Type.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IAsyncEnumerable<T>"
				&& m.ReturnType.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IAsyncEnumerable<T>" or "System.Linq.IOrderedAsyncEnumerable<TElement>")
			.Select(static m => SubstituteReceiverAndReturn(m.ToDisplayString(SignatureFormat)))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		string[] actual = [.. result.GeneratedTrees
			.SelectMany(static tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
			.Select(declaration => output.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration)!.ToDisplayString(SignatureFormat))
			.OrderBy(static s => s, StringComparer.Ordinal)];

		Assert.Equal(89, actual.Length);
		Assert.Equal(expected, actual);
	}

	private static readonly SymbolDisplayFormat SignatureFormat = SymbolDisplayFormat.FullyQualifiedFormat
		.WithMemberOptions(SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeParameters)
		.WithParameterOptions(
			SymbolDisplayParameterOptions.IncludeExtensionThis
			| SymbolDisplayParameterOptions.IncludeParamsRefOut
			| SymbolDisplayParameterOptions.IncludeType
			| SymbolDisplayParameterOptions.IncludeName
			| SymbolDisplayParameterOptions.IncludeDefaultValue)
		.WithGenericsOptions(SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints)
		.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

	/// <summary>Turns a BCL signature into the expected paged one: only the return type and the receiver change.</summary>
	private static string SubstituteReceiverAndReturn(string signature)
	{
		const string Sequence = "global::System.Collections.Generic.IAsyncEnumerable<";
		const string Ordered = "global::System.Linq.IOrderedAsyncEnumerable<";
		const string Paged = "global::System.Collections.Generic.IAsyncPagedEnumerable<";
		const string OrderedPaged = "global::System.Collections.Generic.IOrderedAsyncPagedEnumerable<";

		string text = signature.StartsWith(Sequence, StringComparison.Ordinal) ? Paged + signature[Sequence.Length..]
			: signature.StartsWith(Ordered, StringComparison.Ordinal) ? OrderedPaged + signature[Ordered.Length..]
			: signature;

		return text.Replace("(this " + Sequence, "(this " + Paged, StringComparison.Ordinal);
	}

	private static string GetSource(GeneratorDriverRunResult result, string hintName) =>
		result.Results.Single().GeneratedSources.Single(s => s.HintName == hintName).SourceText.ToString();

	/// <summary>No error anywhere, and no warning in the generated files (including CS1574 for a bad cref).</summary>
	private static void AssertCompiles(GeneratorDriverRunResult result, Compilation output)
	{
		Diagnostic[] problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && result.GeneratedTrees.Contains(tree)))];

		Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems.Select(static p => p.ToString())));
	}
```

(b) insert the following block immediately before the two lines
`	/// <summary>` / `	/// The core library only: <c>IAsyncEnumerable&lt;T&gt;</c> and the delegate, comparer and tuple types live there,`:

```csharp
	/// <summary>
	/// The test process's own framework assemblies — the real <c>System.Linq.AsyncEnumerable</c> included — minus
	/// the Xpandables assemblies: the test references Xpandables.AsyncPaged (through System.Handlers), whose types
	/// must not collide with the sources or stubs compiled here.
	/// </summary>
	private static IEnumerable<MetadataReference> TrustedPlatformReferences() =>
		((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
			.Split(Path.PathSeparator)
			.Where(static p => !Path.GetFileName(p).StartsWith("Xpandables.", StringComparison.OrdinalIgnoreCase))
			.Select(static p => MetadataReference.CreateFromFile(p));
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests"
```
Expected: `Failed: 6, Passed: 8`. Failing (nothing is emitted yet): `Operators_AreRoutedToTheirOwnerFile_AndUnownedOnesToTheFallbackClass`,
`GeneratedFile_HasTheHeaderAndCrlfLineEndings`, `Methods_AreOrderedByNameThenKey_AndForwardThroughWrap`,
`HandWrittenOverload_WithOtherParameterNames_SuppressesExactlyThatOverload`, `EmittedSignatures_EqualTheBclSignatures`,
`RealBclSurface_GeneratesEveryOverloadButTheThenByFamily_AndItCompiles`. `AnyError_EmitsNothing` and
`GeneratedCode_Compiles_AndItsCrefsResolve` already pass (they stay as guards).

- [ ] **Step 3: Implement** — replace `System.Generators/PagedOperatorGenerator.Emitter.cs` with (whole file):

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private static class Emitter
	{
		private const string NewLine = "\r\n";

		private const string PaginationRemarks =
			"/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</remarks>";

		internal static void Emit(SourceProductionContext context, GenerationPlan plan)
		{
			foreach (DiagnosticSpec diagnostic in plan.Diagnostics.Items)
			{
				context.ReportDiagnostic(Diagnostic.Create(
					Descriptor(diagnostic.Id),
					diagnostic.Location?.ToLocation() ?? Location.None,
					[.. diagnostic.Arguments.Items]));
			}

			if (!plan.Diagnostics.Items.IsEmpty)
			{
				return;
			}

			foreach (IGrouping<string, OperatorSpec> target in plan.Operators.Items
				.GroupBy(static o => o.TargetClass, StringComparer.Ordinal)
				.OrderBy(static g => g.Key, StringComparer.Ordinal))
			{
				context.AddSource(
					target.Key + ".PagedOperators.g.cs",
					SourceText.From(Render(target.Key, target), Encoding.UTF8));
			}
		}

		private static string Render(string className, IEnumerable<OperatorSpec> operators)
		{
			var sb = new StringBuilder();
			Line(sb, "// <auto-generated/>");
			Line(sb, "#nullable enable");
			Line(sb, string.Empty);
			Line(sb, "namespace System.Linq;");
			Line(sb, string.Empty);

			if (className == Parser.FallbackClass)
			{
				Line(sb, "/// <summary>Paged overloads of <see cref=\"global::System.Linq.AsyncEnumerable\"/> operators that no class owns yet.</summary>");
			}

			Line(sb, "public static partial class " + className);
			Line(sb, "{");

			bool first = true;
			foreach (OperatorSpec spec in operators)
			{
				if (!first)
				{
					Line(sb, string.Empty);
				}

				first = false;
				Method(sb, spec);
			}

			Line(sb, "}");
			return sb.ToString();
		}

		private static void Method(StringBuilder sb, OperatorSpec spec)
		{
			string typeParams = spec.TypeParams.Items.IsEmpty ? string.Empty : "<" + string.Join(", ", spec.TypeParams.Items) + ">";

			Line(sb, "\t/// <inheritdoc cref=\"" + spec.Cref + "\"/>");
			Line(sb, "\t" + PaginationRemarks);
			Line(sb, "\tpublic static " + spec.ReturnType + " " + spec.Name + typeParams + "(");

			var parameters = new List<string> { "this " + spec.ReceiverType + " " + spec.ReceiverName };
			parameters.AddRange(spec.Params.Items.Select(static p =>
				(p.IsParams ? "params " : string.Empty) + p.Type + " " + p.Name + (p.DefaultValue is null ? string.Empty : " = " + p.DefaultValue)));

			for (int i = 0; i < parameters.Count; i++)
			{
				sb.Append("\t\t").Append(parameters[i]).Append(i == parameters.Count - 1 ? ")" : ",");
				if (i < parameters.Count - 1 || spec.Constraints.Items.Length > 0)
				{
					sb.Append(NewLine);
				}
			}

			for (int i = 0; i < spec.Constraints.Items.Length; i++)
			{
				sb.Append("\t\t").Append(spec.Constraints.Items[i]);
				if (i < spec.Constraints.Items.Length - 1)
				{
					sb.Append(NewLine);
				}
			}

			Line(sb, " =>");

			string wrap = spec.Shape == OperatorShape.WrapOrdered ? "WrapOrdered" : "Wrap";
			string arguments = string.Join(", ", new[] { spec.ReceiverName }.Concat(spec.Params.Items.Select(static p => p.Name)));

			Line(sb, "\t\tglobal::System.Linq.PagedOperators." + wrap + "(" + spec.ReceiverName + ",");
			Line(sb, "\t\t\tglobal::System.Linq.AsyncEnumerable." + spec.Name + typeParams + "(" + arguments + "));");
		}

		private static void Line(StringBuilder sb, string text) => sb.Append(text).Append(NewLine);
	}
}
```

- [ ] **Step 4: Run — expected PASS**, then the green check

```bash
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests"
```
Expected: `Passed: 14`. `RealBclSurface_…` proves, against the real `System.Linq.AsyncEnumerable` of the test
process, that with only the four `ThenBy`/`ThenByDescending` overloads written by hand the generator emits exactly
**89** overloads, each equal to its BCL signature after receiver/return substitution (names, defaults, nullability,
`notnull`, tuple element names), and that they compile with every `cref` resolved (`DocumentationMode.Diagnose`,
CS1574). Then the green check.

- [ ] **Step 5: Docs** — append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of
`CHANGELOG.md`:

```markdown
- **Added** `PagedOperatorGenerator` to Xpandables.Generators: a repository tool that writes the paged overload of
  every `System.Linq.AsyncEnumerable` operator not written by hand into
  `System.AsyncPaged/System.Linq/Generated/`. It is not registered with `[Generator]`: it never runs in a
  consumer's build, only in the System.Generators.Tests drift test. Diagnostics XPG001–XPG004.
```

- [ ] **Step 6: Commit**

```bash
git add System.Generators/PagedOperatorGenerator.Emitter.cs System.Generators.Tests/PagedOperatorGeneratorTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Emit paged operators with the exact BCL signatures

One file per owning class, inheritdoc crefs to AsyncEnumerable, bodies forwarding
through PagedOperators.Wrap and WrapOrdered.

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Task 14: Drift test, regeneration workflow and first regeneration (spec 4.6; OrderBy/OrderByDescending async MISS)

**Files:**
- Modify: `System.Generators.Tests/System.Generators.Tests.csproj` (`AssemblyMetadata` items and a target)
- Modify: `System.Generators.Tests/PagedOperatorGeneratorTests.cs` (append the drift test)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs`
- Test: `System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs` (insert tests)
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `PagedOperatorGenerator` (Tasks 12–13), `TrustedPlatformReferences()` (Task 13), the owners (Task 11),
  the hand-written async `ThenBy`/`ThenByDescending` (Task 10: without them the generator reports XPG001 twice).
- Produces: the drift test `PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles`; the
  assembly metadata keys `AsyncPagedSourceDir` and `SystemTextJsonGeneratorPath`; the regeneration command (below);
  the generated public methods
  `OrderingExtensions.OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null)`
  and the same for `OrderByDescending`, both returning `IOrderedAsyncPagedEnumerable<TSource>`.

**What the first run emits, and why only that.** The drift test compiles the System.AsyncPaged sources without
`System.Linq/Generated/`; every BCL overload whose key (spec 4.3) a hand-written overload already has is skipped
(hand-written wins). After Tasks 8–13, 91 of the 93 BCL overloads have a hand-written counterpart (the 89 of spec
3.0 plus the two async `ThenBy` of Task 10). The two left are `OrderBy` and `OrderByDescending` with a
`Func<TSource, CancellationToken, ValueTask<TKey>>` key (spec 3.4 MISS), both owned by `OrderingExtensions`, both
S→O shapes (`WrapOrdered`). So the first run creates exactly one file,
`System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs`, with exactly these two methods.
Tasks 15+ delete hand-written overloads family by family and regenerate; `Generated/` ends with 89 methods.

**Regeneration command** (Git Bash, repository root; used here and by every later task):

```bash
XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
```
`-p:BuildProjectReferences=false` is required whenever System.AsyncPaged does not compile (a hand-written overload
deleted, its generated replacement not yet written): System.Generators.Tests references System.AsyncPaged
transitively through System.Handlers, so a plain `dotnet test` would stop at the library's build error. With the
flag the test project reuses the referenced assemblies of its last successful build (any earlier green check); the
drift test reads the System.AsyncPaged sources from disk and excludes every `Xpandables.*` assembly from its
references, so a stale Xpandables.AsyncPaged.dll is irrelevant. (Dry-run: deleting the hand-written
`Order(source, comparer)` breaks the library build with CS0266; the command above then writes the generated
`Order`, and the library builds again with 0 warnings.)

- [ ] **Step 1: Write the failing paged tests** — in `System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs`,
insert immediately before the line
`    /// <summary>An implementation of the public ordered interface that is not a BCL ordered sequence.</summary>`:

```csharp
    [Fact]
    public async Task OrderBy_AsyncKey_ReturnsAnOrderedPagedSequence()
    {
        var source = new TrackingPagedSource<int>(Items);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy((x, ct) => ValueTask.FromResult(x));

        Assert.Equal([1, 3, 4, 5, 7, 9], await ordered.ToListAsync());
        Assert.Equal(Items.Length, (await ordered.GetPaginationAsync()).TotalCount);
    }

    [Fact]
    public async Task OrderByDescending_AsyncKey_ReturnsAnOrderedPagedSequence()
    {
        IOrderedAsyncPagedEnumerable<int> ordered = Paged(Items).OrderByDescending((x, ct) => ValueTask.FromResult(x));

        Assert.Equal([9, 7, 5, 4, 3, 1], await ordered.ToListAsync());
    }

    [Fact]
    public async Task OrderBy_AsyncKey_ThenByAsyncAndSync_KeepsPaginationAndOrdering()
    {
        (int Group, int Rank, string Name)[] items =
            [(2, 1, "d"), (1, 2, "b"), (1, 1, "a2"), (2, 1, "c"), (1, 1, "a1")];
        var source = new TrackingPagedSource<(int Group, int Rank, string Name)>(items);

        IOrderedAsyncPagedEnumerable<(int Group, int Rank, string Name)> ordered = source
            .OrderBy((x, ct) => ValueTask.FromResult(x.Group))
            .ThenBy((x, ct) => ValueTask.FromResult(x.Rank))
            .ThenByDescending(x => x.Name, StringComparer.Ordinal);

        Assert.Equal(["a2", "a1", "b", "d", "c"], await ordered.Select(x => x.Name).ToListAsync());
        Assert.Equal(items.Length, (await ordered.GetPaginationAsync()).TotalCount);

        await ordered.DisposeAsync();
        Assert.Equal(1, source.DisposeCount);
    }
```

- [ ] **Step 2: Run — expected FAIL (compilation)**

```bash
dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: build FAILS with three `CS0266: Cannot implicitly convert type 'System.Linq.IOrderedAsyncEnumerable<…>'
to 'System.Collections.Generic.IOrderedAsyncPagedEnumerable<…>'` — today `paged.OrderBy((x, ct) => …)` binds the
BCL overload.

- [ ] **Step 3: Wire the test project** — in `System.Generators.Tests/System.Generators.Tests.csproj`, insert after

```xml
  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>
```
the following (before `</Project>`):

```xml

  <!--
    The paged-operator drift test (PagedOperatorGeneratorTests) reads the System.AsyncPaged sources from disk. The
    directory is baked into the test assembly rather than derived from CallerFilePath, which PathMap and
    deterministic builds rewrite.
  -->
  <ItemGroup>
    <AssemblyMetadata Include="AsyncPagedSourceDir" Value="$(MSBuildThisFileDirectory)..\System.AsyncPaged\" />
  </ItemGroup>

  <!--
    System.AsyncPaged declares a JsonSerializerContext, so the drift test also runs the System.Text.Json source
    generator. Its path is only known once the targeting pack is resolved.
  -->
  <Target Name="AddSystemTextJsonGeneratorPath" BeforeTargets="GetAssemblyAttributes" DependsOnTargets="ResolveTargetingPackAssets">
    <ItemGroup>
      <_SystemTextJsonGenerator Include="@(Analyzer)" Condition="'%(Filename)' == 'System.Text.Json.SourceGeneration'" />
      <AssemblyMetadata Include="SystemTextJsonGeneratorPath" Value="%(_SystemTextJsonGenerator.FullPath)" />
    </ItemGroup>
  </Target>
```

- [ ] **Step 4: Write the drift test** — in `System.Generators.Tests/PagedOperatorGeneratorTests.cs`, insert the
following block before the final closing `}` of the class (after `GetReferences()`, one blank line):

```csharp
	// ---- Drift test (spec 4.6) ------------------------------------------------------------------------------
	// Regeneration (Git Bash, repository root):
	//   XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release 	//     -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false 	//     --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
	// BuildProjectReferences=false: this project references System.AsyncPaged through System.Handlers, and the
	// library does not compile while a hand-written overload is deleted and not yet regenerated. It reuses the
	// referenced assemblies of the last build; the test reads the System.AsyncPaged sources from disk.

	private const string RegenerateVariable = "XPANDABLES_REGENERATE";

	private static readonly string[] ImplicitUsings =
		["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

	/// <summary>
	/// Runs the generator over the System.AsyncPaged sources, without the committed <c>System.Linq/Generated</c>
	/// folder, and compares its output with the committed files (newline-normalized, same file set). With
	/// <c>XPANDABLES_REGENERATE=1</c> it rewrites them (CRLF, UTF-8 with BOM), deletes stale ones, and passes.
	/// </summary>
	[Fact]
	public void GeneratedPagedOperators_MatchTheCommittedFiles()
	{
		string sourceDir = Path.GetFullPath(Metadata("AsyncPagedSourceDir"));
		string generatedDir = Path.Combine(sourceDir, "System.Linq", "Generated");

		CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Diagnose)
			.WithPreprocessorSymbols("NET", "NET10_0", "NET10_0_OR_GREATER");

		Compilation input = RunSystemTextJsonGenerator(CreateInput(sourceDir, generatedDir, parseOptions), parseOptions);

		GeneratorDriver driver = CSharpGeneratorDriver
			.Create([new PagedOperatorGenerator().AsSourceGenerator()], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(input, out Compilation output, out ImmutableArray<Diagnostic> generatorDiagnostics);

		Assert.True(generatorDiagnostics.IsEmpty, "PagedOperatorGenerator reported:" + Environment.NewLine + Describe(generatorDiagnostics));

		GeneratorRunResult run = driver.GetRunResult().Results.Single();
		ImmutableArray<Diagnostic> problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && run.GeneratedSources.Any(s => s.SyntaxTree == tree)))];
		Assert.True(problems.IsEmpty, "The generated operators do not compile with the hand-written sources:" + Environment.NewLine + Describe(problems));

		Dictionary<string, string> expected = run.GeneratedSources.ToDictionary(
			static s => s.HintName,
			static s => Normalize(s.SourceText.ToString()),
			StringComparer.Ordinal);

		if (Environment.GetEnvironmentVariable(RegenerateVariable) == "1")
		{
			Regenerate(generatedDir, expected);
			return;
		}

		string[] committed = Directory.Exists(generatedDir)
			? [.. Directory.GetFiles(generatedDir, "*.g.cs").Select(static p => Path.GetFileName(p))]
			: [];

		Assert.True(
			expected.Keys.OrderBy(static k => k, StringComparer.Ordinal).SequenceEqual(committed.OrderBy(static k => k, StringComparer.Ordinal)),
			$"Generated files [{string.Join(", ", expected.Keys.OrderBy(static k => k, StringComparer.Ordinal))}] differ from committed files [{string.Join(", ", committed.OrderBy(static k => k, StringComparer.Ordinal))}]. Run the test with {RegenerateVariable}=1 and commit the result.");

		foreach ((string hintName, string text) in expected)
		{
			string actual = Normalize(File.ReadAllText(Path.Combine(generatedDir, hintName)));
			Assert.True(text == actual, $"{hintName} is out of date. Run the test with {RegenerateVariable}=1 and commit the result.");
		}
	}

	private static string Metadata(string key) =>
		typeof(PagedOperatorGeneratorTests).Assembly
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(a => a.Key == key)
			.Value!;

	private static CSharpCompilation CreateInput(string sourceDir, string generatedDir, CSharpParseOptions parseOptions)
	{
		string[] excluded =
		[
			Path.Combine(sourceDir, "bin") + Path.DirectorySeparatorChar,
			Path.Combine(sourceDir, "obj") + Path.DirectorySeparatorChar,
			generatedDir + Path.DirectorySeparatorChar,
		];

		IEnumerable<SyntaxTree> sources = Directory.EnumerateFiles(sourceDir, "*.cs", SearchOption.AllDirectories)
			.Where(p => !excluded.Any(e => p.StartsWith(e, StringComparison.OrdinalIgnoreCase)))
			.OrderBy(static p => p, StringComparer.Ordinal)
			.Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), parseOptions, path: p, encoding: Encoding.UTF8));

		SyntaxTree globalUsings = CSharpSyntaxTree.ParseText(
			string.Concat(ImplicitUsings.Select(static u => $"global using global::{u};{Environment.NewLine}")),
			parseOptions,
			path: "GlobalUsings.g.cs");

		return CSharpCompilation.Create(
			"Xpandables.AsyncPaged",
			[.. sources, globalUsings],
			TrustedPlatformReferences(),
			new CSharpCompilationOptions(
				OutputKind.DynamicallyLinkedLibrary,
				nullableContextOptions: NullableContextOptions.Enable,
				checkOverflow: true));
	}

	/// <summary>
	/// System.AsyncPaged declares a <c>JsonSerializerContext</c>; without the System.Text.Json source generator its
	/// generated half is missing and the compilation cannot be error-free. The generator's path comes from the
	/// test project (MSBuild resolves it from the targeting pack).
	/// </summary>
	private static Compilation RunSystemTextJsonGenerator(Compilation compilation, CSharpParseOptions parseOptions)
	{
		var reference = new AnalyzerFileReference(Metadata("SystemTextJsonGeneratorPath"), new LoadFromAssemblyLoader());

		CSharpGeneratorDriver
			.Create([.. reference.GetGenerators(LanguageNames.CSharp)], parseOptions: parseOptions)
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return output;
	}

	private static void Regenerate(string generatedDir, Dictionary<string, string> expected)
	{
		Directory.CreateDirectory(generatedDir);

		foreach (string stale in Directory.GetFiles(generatedDir, "*.g.cs").Where(p => !expected.ContainsKey(Path.GetFileName(p))))
		{
			File.Delete(stale);
		}

		foreach ((string hintName, string text) in expected)
		{
			File.WriteAllText(Path.Combine(generatedDir, hintName), text.Replace("\n", "\r\n"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		}
	}

	private static string Normalize(string text) => text.Replace("\r\n", "\n");

	private static string Describe(IEnumerable<Diagnostic> diagnostics) =>
		string.Join(Environment.NewLine, diagnostics.Select(static d => $"{d.Id} {d.Location.GetLineSpan()}: {d.GetMessage(CultureInfo.InvariantCulture)}"));

	private sealed class LoadFromAssemblyLoader : IAnalyzerAssemblyLoader
	{
		public void AddDependencyLocation(string fullPath)
		{
		}

		public Assembly LoadFromPath(string fullPath) => Assembly.LoadFrom(fullPath);
	}
```

- [ ] **Step 5: Run the drift test — expected FAIL**

```bash
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
```
Expected: `Failed: 1` with `Generated files [OrderingExtensions.PagedOperators.g.cs] differ from committed files [].
Run the test with XPANDABLES_REGENERATE=1 and commit the result.` (no generator diagnostic, no compilation error:
those assertions run first).

- [ ] **Step 6: First regeneration** — run the regeneration command above. Expected: `Passed: 1`, and the new file
`System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs` (UTF-8 with BOM, CRLF) with
exactly this content:

```csharp
// <auto-generated/>
#nullable enable

namespace System.Linq;

public static partial class OrderingExtensions
{
	/// <inheritdoc cref="global::System.Linq.AsyncEnumerable.OrderBy{TSource, TKey}(global::System.Collections.Generic.IAsyncEnumerable{TSource}, global::System.Func{TSource, global::System.Threading.CancellationToken, global::System.Threading.Tasks.ValueTask{TKey}}, global::System.Collections.Generic.IComparer{TKey})"/>
	/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</remarks>
	public static global::System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(
		this global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,
		global::System.Func<TSource, global::System.Threading.CancellationToken, global::System.Threading.Tasks.ValueTask<TKey>> keySelector,
		global::System.Collections.Generic.IComparer<TKey>? comparer = null) =>
		global::System.Linq.PagedOperators.WrapOrdered(source,
			global::System.Linq.AsyncEnumerable.OrderBy<TSource, TKey>(source, keySelector, comparer));

	/// <inheritdoc cref="global::System.Linq.AsyncEnumerable.OrderByDescending{TSource, TKey}(global::System.Collections.Generic.IAsyncEnumerable{TSource}, global::System.Func{TSource, global::System.Threading.CancellationToken, global::System.Threading.Tasks.ValueTask{TKey}}, global::System.Collections.Generic.IComparer{TKey})"/>
	/// <remarks>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</remarks>
	public static global::System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(
		this global::System.Collections.Generic.IAsyncPagedEnumerable<TSource> source,
		global::System.Func<TSource, global::System.Threading.CancellationToken, global::System.Threading.Tasks.ValueTask<TKey>> keySelector,
		global::System.Collections.Generic.IComparer<TKey>? comparer = null) =>
		global::System.Linq.PagedOperators.WrapOrdered(source,
			global::System.Linq.AsyncEnumerable.OrderByDescending<TSource, TKey>(source, keySelector, comparer));
}
```

Check: `grep -c $'^\tpublic static ' System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs`
prints `2`, and `ls System.AsyncPaged/System.Linq/Generated/` lists only that file.

- [ ] **Step 7: Run — expected PASS**

```bash
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~OrderedAsyncPagedEnumerableTests"
```
Expected: the generator tests `Failed: 0` (the drift test now compares and finds no drift); the ordered tests
`Failed: 0` (21 tests).

- [ ] **Step 8: Green check** — run the green check (Conventions); its first command rebuilds System.AsyncPaged,
which the regeneration command skipped. No public-API snapshot test exists yet (Task 30 creates it; its expected
diff counts these two methods under `members added`, `OrderingExtensions` OrderBy and OrderByDescending +1 each).
For reference only, PublicApiGenerator renders them as these two lines of `public static class OrderingExtensions`:

```text
        public static System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this System.Collections.Generic.IAsyncPagedEnumerable<TSource> source, System.Func<TSource, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<TKey>> keySelector, System.Collections.Generic.IComparer<TKey>? comparer = null) { }
        public static System.Collections.Generic.IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this System.Collections.Generic.IAsyncPagedEnumerable<TSource> source, System.Func<TSource, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<TKey>> keySelector, System.Collections.Generic.IComparer<TKey>? comparer = null) { }
```

- [ ] **Step 9: Repo scan** — no other project calls an async-key `OrderBy`/`OrderByDescending` on a paged receiver:

```bash
grep -rnE "(OrderBy|OrderByDescending)\(\s*(async|\([a-z_]+,\s*[a-z_]+\))" --include=*.cs . | grep -v "/obj/\|/bin/\|System.AsyncPaged.Tests/"
```
Expected: no output (no pending-adjustment row).

- [ ] **Step 10: Docs** — append to `BREAKING-CHANGES.md`, immediately above `## 10.0.15`:

```markdown
### `OrderBy` / `OrderByDescending` with an asynchronous key stay paged

| Before | After |
|---|---|
| `paged.OrderBy((x, ct) => …)` bound `AsyncEnumerable.OrderBy` and returned `IOrderedAsyncEnumerable<T>`: the pagination was lost | it binds the new paged overload and returns `IOrderedAsyncPagedEnumerable<T>`, with the source's pagination |
| `paged.OrderByDescending((x, ct) => …)`: same | same |

Binary compatible: code compiled against 10.0.x keeps calling the BCL method until it is recompiled.

**Why.** The four asynchronous-key ordering overloads of `System.Linq.AsyncEnumerable` had no paged counterpart
(spec 3.4); without them a paged chain silently degraded to a plain `IAsyncEnumerable<T>`.

**Migration.** Source that assigns the result to an explicit `IOrderedAsyncEnumerable<T>` no longer compiles (the
paged ordered interface does not derive from it): use `var` or `IOrderedAsyncPagedEnumerable<T>`, or call
`AsyncEnumerable.OrderBy(paged, …)` explicitly to keep the BCL type.
```

Append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of `CHANGELOG.md`:

```markdown
- **Added** `OrderBy` and `OrderByDescending` with an asynchronous key on `IAsyncPagedEnumerable<T>`, generated by
  `PagedOperatorGenerator` into `System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs`:
  `paged.OrderBy((x, ct) => …)` now stays paged instead of binding the BCL. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** the paged-operator drift test (System.Generators.Tests): it fails when
  `System.AsyncPaged/System.Linq/Generated/` is out of date; `XPANDABLES_REGENERATE=1` rewrites it.
```

- [ ] **Step 11: Commit**

```bash
git add System.Generators.Tests/System.Generators.Tests.csproj System.Generators.Tests/PagedOperatorGeneratorTests.cs System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs System.AsyncPaged.Tests/OrderedAsyncPagedEnumerableTests.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -F - <<'EOF'
Add the paged-operator drift test and generate the async OrderBy overloads

The test runs PagedOperatorGenerator over the System.AsyncPaged sources and compares the
committed Generated folder; the first run emits OrderBy and OrderByDescending(async key).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
git status --porcelain
```

---

### Notes for the plan assembler

**Names produced here (exact spelling), consumed by Tasks 15+ and Lot 6:**
- `System.AsyncPaged/System.Linq/PagedOperators.cs`: `internal static class System.Linq.PagedOperators` with
  `Wrap<TSource, TResult>(IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TResult> result)` and
  `WrapOrdered<T>(IAsyncPagedEnumerable<T> source, IOrderedAsyncEnumerable<T> ordered)`. Hand-written EXTRA
  operators migrate with `Create(Iterator(), ct => …source.GetPaginationAsync(ct))` →
  `PagedOperators.Wrap(source, Iterator())`.
- `System.AsyncPaged/OrderedAsyncPagedEnumerable.cs`: `internal sealed class OrderedAsyncPagedEnumerable<TElement>`,
  single constructor `(IAsyncPagedEnumerable<TElement> source, IOrderedAsyncEnumerable<TElement> ordered, PaginationStrategy strategy)`.
  `CreateKeyComparison` no longer exists.
- `OrderingExtensions.ThenBy`/`ThenByDescending(this IOrderedAsyncPagedEnumerable<TSource>, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IComparer<TKey>? comparer = null)`
  and the private helper `OrderingExtensions.ThenByAsyncKey`. The sync `ThenBy`/`ThenByDescending(…, IComparer<TKey>? comparer)`
  are untouched here: the ordering-family task adds `= null` and hides the one-argument forwarders.
- `System.AsyncPaged/System.Linq/OwnsPagedOperatorsAttribute.cs`: `internal sealed class System.Linq.OwnsPagedOperatorsAttribute(params string[] names)`,
  `[Conditional("XPANDABLES_PAGED_OPERATORS")]`, property `Names`. The ten owners are `public static partial class`.
- `System.Generators/PagedOperatorGenerator.cs`, `.Diagnostics.cs`, `.Parser.cs`, `.Emitter.cs`:
  `public sealed partial class System.Linq.PagedOperatorGenerator : IIncrementalGenerator` (no `[Generator]`);
  fallback class `PagedOperatorExtensions`; hint names `{Class}.PagedOperators.g.cs`; diagnostics XPG001–XPG004
  (rows in `System.Generators/AnalyzerReleases.Unshipped.md`).
- Test helpers: `System.AsyncPaged.Tests/TrackingPagedSource.cs` → `internal sealed class TrackingPagedSource<T>(T[] items) : IAsyncPagedEnumerable<T>, IDisposable`
  (`DisposeCount`, `SyncDisposeCount`, views share counters). Test classes `PagedOperatorsTests`,
  `OrderedAsyncPagedEnumerableTests` (System.AsyncPaged.Tests), `PagedOperatorGeneratorTests` (System.Generators.Tests)
  with the drift test `GeneratedPagedOperators_MatchTheCommittedFiles` and helpers `TrustedPlatformReferences()`,
  `AssertCompiles`, `GetSource`, `SignatureFormat`, `SubstituteReceiverAndReturn`.
- Assembly metadata keys in System.Generators.Tests: `AsyncPagedSourceDir`, `SystemTextJsonGeneratorPath`.
- Environment variable `XPANDABLES_REGENERATE=1`. **Regeneration command** (the one Tasks 15+ must use):
  `XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"`.
- Generated file layout (for anyone predicting generated text): header `// <auto-generated/>`, `#nullable enable`,
  blank line, `namespace System.Linq;`, blank line, class line, `{`; per method: `\t/// <inheritdoc cref="…"/>`,
  `\t/// <remarks>…</remarks>`, `\tpublic static {Return} {Name}<…>(`, one `\t\t` line per parameter (the last one
  ends `)`), optional `\t\twhere …` lines, ` =>` appended to the last of those lines, then
  `\t\tglobal::System.Linq.PagedOperators.Wrap(…,` and `\t\t\tglobal::System.Linq.AsyncEnumerable.X<…>(…));`;
  methods separated by a blank line; CRLF; BOM (written by the drift test). Count methods with
  `grep -c $'^\tpublic static ' <file>`.

**Resolved ambiguities / deviations to review:**
- **Regeneration vs. the library build (affects Tasks 15+).** System.Generators.Tests references
  System.AsyncPaged transitively (through System.Handlers, needed by `HandlerSourceGeneratorTests`). Between
  "delete hand-written overloads" and "regenerate" the library does not compile, so a plain
  `XPANDABLES_REGENERATE=1 dotnet test …` fails at build. The Lot 3b draft (C.part1.md) uses the plain command and
  says to stop if the test build fails: it must use the command above with `-p:BuildProjectReferences=false`
  (dry-run verified, see Task 14). Its `--filter "FullyQualifiedName~PagedOperatorGeneratorTests"` also works
  (runs all 15 generator tests; only the drift test writes).
- **System.Text.Json generator in the drift test.** Spec 4.6 step 4 requires the output compilation to be error
  free, but System.AsyncPaged declares `PaginationJsonContext : JsonSerializerContext`, whose generated half only
  exists when the STJ source generator runs. The test project therefore resolves the generator's path from the
  targeting pack (`@(Analyzer)` item `System.Text.Json.SourceGeneration`, target `AddSystemTextJsonGeneratorPath`)
  into the `SystemTextJsonGeneratorPath` assembly metadata, and the drift test runs it before the paged generator.
- **References.** The drift test and the real-BCL test drop every `Xpandables.*` assembly from
  `TRUSTED_PLATFORM_ASSEMBLIES` (Xpandables.AsyncPaged.dll is in the test's TPA and would collide with its own
  sources).
- **One file per owner, only when it has methods.** A class with no generated method gets no file (the first run
  creates only the Ordering file); DoD 7's "one file per owning class" holds at the end, when every owner has
  generated methods.
- **XPG002 `{0}`** is the comma-separated list of the names the non-partial class owns. **XPG001 `{1}`** is the
  BCL parameter list with type parameters, e.g. `<TSource, TKey>(IOrderedAsyncEnumerable<TSource>, Func<TSource, TKey>, IComparer<TKey>?)`.
  Diagnostics carry their location in the model as file path + span (`LocationSpec`), recreated with
  `Location.Create`; `Location.None` for XPG003 and for XPG001 of an unowned name.
- **Ordered enumerator's initial pagination** is `Pagination.Empty`, exactly as before (the old `Build()` created a
  fresh `AsyncPagedEnumerable` per enumeration, whose enumerator also started from `Pagination.Empty`).
  `GetPaginationAsync` forwards the root source's pagination.
- **B6 for `Order`** has no observable change: with an identity key the old engine and the BCL run the same
  introsort with the same comparer calls, so `Aligned_Order_ComparerCallsMatchTheBcl` passes before and after (it
  pins the alignment); `OrderDescending` differs in operand order (pinned RED). The spec's "fewer calls" note of B6
  applies to key selectors, not to the comparer of `Order`.
- **Async `ThenBy` validation.** The BCL `ThenBy` does not validate `keySelector`; the paged overload does
  (`ArgumentNullException`, `ParamName` `keySelector`), like the existing sync paged `ThenBy`.
- **AotProbe pending-adjustment row** is added once, in Task 9 (first change that affects that chain). Lot 3b must
  not add it again.
- **CHANGELOG/BREAKING for the fan-out disposal change (spec 3.5)** is not written here: no public operator uses
  `Wrap` yet. It belongs to the first Lot 3b task that switches a public operator to `Wrap`/generated code.
- `System.Generators/README.md` (the generator is a repo tool; regeneration workflow) is left to Lot 6 as the spec
  says; the regeneration command is also documented in a comment above the drift test.

**Risks:**
- The drift test uses the test process's runtime `System.Linq.AsyncEnumerable` (spec 4.6): a machine with a newer
  .NET 10 patch that adds an operator would make the drift test fail (new overload, or XPG001) — intended.
- `-p:BuildProjectReferences=false` needs one earlier successful build of System.Generators.Tests in the working
  copy (the previous task's green check provides it). After a change to System.Generators itself, run a normal
  build first.
- If the Lot 1 constructor signature differs from the one assumed (4th parameter `IAsyncDisposable? owner = null`),
  `PagedOperators.Wrap`'s `owner: source` argument must follow it (Task 8 Step 1 checks it).
## Lot 3b — Align the BCL-mirroring overloads: pin B1–B24, delete the hand-written counterparts, regenerate

Ten tasks, one per operator family. Each task follows the same loop: (1) pinning tests for the family's
behaviour differences (spec 3.2) and signature alignment (spec 3.1), run RED; (2) delete the hand-written overloads
whose matching key (spec 4.3) the generator now produces; (3) regenerate `System.AsyncPaged/System.Linq/Generated/`
with the drift test; (4) build and run both test projects; (5) BREAKING-CHANGES / CHANGELOG / pending-adjustments;
(6) commit.

Counting (spec 3.7): 89 paged overloads match a BCL key today. 87 of them are deleted here (the two sync
`ThenBy`/`ThenByDescending(keySelector, comparer)` stay hand-written and only gain `= null`). Together with the two
`OrderBy`/`OrderByDescending(async key)` overloads that Lot 3a already generates, `Generated/` ends with **89**
methods: Aggregation 8, Grouping 8, Join 4, OuterJoin 4, Ordering 7, Pagination 18, Projection 4, SetBy 6, Set 17,
Transformation 13.

**State assumed at the start of Task 15** (Tasks 0–14): the ten owning classes are `public static partial class`
carrying `[OwnsPagedOperators(...)]`; `internal static class PagedOperators` (`Wrap`, `WrapOrdered`) exists in
`System.Linq`; `OrderedAsyncPagedEnumerable<T>` is rebased on `IOrderedAsyncEnumerable<T>` (spec 3.4), so the
hand-written `OrderBy`/`OrderByDescending(keySelector, comparer)` already delegate to the BCL; the hand-written
`ThenBy`/`ThenByDescending(async key)` exist; `System.Generators.Tests/PagedOperatorGeneratorTests.cs` holds the
drift test; `System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs` exists with the two
async `OrderBy`/`OrderByDescending` methods and is the only generated file.

Conventions used in every task:

- **Deleting an overload** means deleting the whole member: its `///` XML doc block, the signature, any
  `where` clauses and the body up to and including its closing `}` (or the `;` of an expression body), plus one
  following blank line. Members are located by the quoted signature line; line numbers are those of the spec
  baseline commit (`d2a41fd6`) and only indicative (Lot 3a shifted them by a few lines).
- After the deletions, delete every `#region X` / `#endregion` pair that no longer encloses a member, and delete a
  `using` directive only when the check given in the task finds no remaining use.
- **Regenerate** (Git Bash, repository root; the command of Task 14):
  ```bash
  XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
  ```
  Expected: `Passed!` with `Passed: 1` (with the variable set the drift test writes the files and passes). It must
  run *after* the deletions: a hand-written key is never generated (spec 4.3). Between the deletion and the
  regeneration the library itself does not compile (the remaining EXTRA forwarders bind the BCL); that is expected.
  System.Generators.Tests reaches System.AsyncPaged transitively (through System.Handlers), which is why
  `-p:BuildProjectReferences=false` is required: the test project reuses the assemblies of the previous task's green
  check, and the drift test reads the sources from disk (spec 4.6). The flag also skips building the library, so the
  green check that follows starts by building System.AsyncPaged again — never skip it or reorder it.
- **Count generated methods** (generated layout of Task 13: one `\tpublic static …` line per method, the class line
  starts at column 0): `grep -c $'^\tpublic static ' System.AsyncPaged/System.Linq/Generated/<File>`.
- **Green check** (every task, in this order):
  ```bash
  dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
  dotnet build System.Generators/System.Generators.csproj -c Release -p:GeneratePackageOnBuild=false
  dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
  dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
  ```
  Expected: both builds `0 Warning(s)`, `0 Error(s)`; both test runs `Passed!` with `XPANDABLES_REGENERATE` unset
  (the drift test now compares and must find no drift). The first command is also the library rebuild the
  regeneration command skipped.
- **Docs**: BREAKING-CHANGES entries go at the end of the `## 10.1.0` section, i.e. immediately above the line
  `## 10.0.15`. CHANGELOG bullets are appended at the end of the `### Xpandables.AsyncPaged — System.AsyncPaged
  review` subsection of `## v10.1.0 - Unreleased` (created by Task 0). Pending-adjustment rows are appended after
  the last row of the table in `docs/superpowers/pending-adjustments.md`.
- **Repo scan for other projects** (used in step "Docs" of every task; `<OPS>` is given per task):
  ```bash
  grep -rlE "IAsyncPagedEnumerable|ToAsyncPagedEnumerable" --include=*.cs System.Data System.Handlers System.Rests AspNetCore.AsyncPaged AotProbe | grep -v "/obj/\|/bin/" | xargs grep -nE "\.(<OPS>)\("
  ```
  Only `AotProbe/Program.cs:165-169` (`IAsyncPagedEnumerable<string> projected = paged.Where(…)
  .OrderByDescending(…).ThenBy(…).Select(…)`) has a paged receiver. `AotProbe/Program.cs:309-356` and
  `System.Data/DataRepository.cs:460` are `DataQuery` builders, not paged sequences. The test projects of the other
  libraries call no paged operator (verified).
- New test files: `System.AsyncPaged.Tests/`, UTF-8 with BOM, CRLF, 4-space indentation like the existing test
  files, namespace `System.AsyncPaged.Tests` (the project has `ImplicitUsings` and a global `using Xunit;`).
- Commit: after `git commit`, `git status --porcelain` must print only `?? .claude/` (and a gitignored
  `.superpowers/` if present).

---

### Task 15: Take / Skip / TakeLast / SkipLast / Take(Range) / Chunk (B1–B5, B20)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedOperatorTestKit.cs`, `System.AsyncPaged.Tests/AlignedPaginationOperatorTests.cs`
- Modify: `System.AsyncPaged.Tests/PaginationExtensionsTests.cs` (delete 4 tests asserting the old behaviour)
- Modify: `System.AsyncPaged/System.Linq/PaginationExtensions.cs` (delete 6 overloads and 1 private helper)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/PaginationExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `PagedOperators.Wrap` identity rule (`ReferenceEquals(result, source)` → `source`) and disposal
  forwarding, `TrackingPagedSource<T>` (Task 8), the drift test
  `PagedOperatorGeneratorTests` with `XPANDABLES_REGENERATE`, `[OwnsPagedOperators(...)]` on `PaginationExtensions`
  (Lot 3a).
- Produces: `internal static class AlignedOperatorTestKit` (namespace `System.AsyncPaged.Tests`) with
  `IAsyncEnumerable<T> Traced<T>(List<string> log, string name, IEnumerable<T> items, CancellationToken cancellationToken = default)`,
  `IAsyncPagedEnumerable<T> TracedPaged<T>(List<string> log, string name, params T[] items)`,
  `IAsyncPagedEnumerable<T> Paged<T>(params T[] items)`, `int Occurrences(this List<string> log, string entry)` —
  used by Tasks 16–24. Generated `PaginationExtensions.Take(int)`, `Skip`, `TakeLast`, `SkipLast`, `Chunk`,
  `Take(Range)`.

- [ ] **Step 1: Write the test kit** — create `System.AsyncPaged.Tests/AlignedOperatorTestKit.cs`:

```csharp
/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Runtime.CompilerServices;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Sources that record how an operator drives them, for the <c>Aligned_*</c> tests that pin the
/// BCL-aligned behaviour of the paged LINQ operators.
/// </summary>
internal static class AlignedOperatorTestKit
{
    /// <summary>
    /// Returns a sequence over <paramref name="items"/> that appends <c>"{name}.start"</c> to
    /// <paramref name="log"/> on its first <c>MoveNextAsync</c>, <c>"{name}.next"</c> before each element,
    /// <c>"{name}.end"</c> after the last one and <c>"{name}.dispose"</c> when its enumerator is disposed.
    /// </summary>
    internal static async IAsyncEnumerable<T> Traced<T>(
        List<string> log,
        string name,
        IEnumerable<T> items,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        log.Add(name + ".start");
        try
        {
            foreach (T item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                log.Add(name + ".next");
                yield return item;
            }

            log.Add(name + ".end");
        }
        finally
        {
            log.Add(name + ".dispose");
        }
    }

    /// <summary>A traced sequence exposed as a paged sequence (<see cref="PaginationStrategy.None"/>).</summary>
    internal static IAsyncPagedEnumerable<T> TracedPaged<T>(List<string> log, string name, params T[] items) =>
        Traced(log, name, items).ToAsyncPagedEnumerable();

    /// <summary>An untraced paged sequence over <paramref name="items"/>.</summary>
    internal static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    /// <summary>Counts the entries of <paramref name="log"/> equal to <paramref name="entry"/>.</summary>
    internal static int Occurrences(this List<string> log, string entry) =>
        log.Count(e => e == entry);
}
```

- [ ] **Step 2: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedPaginationOperatorTests.cs`
(same Apache header as Step 1, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour of Take, Skip, TakeLast, SkipLast, Take(Range) and Chunk on a paged
/// sequence (B1–B5, B20 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedPaginationOperatorTests
{
    [Fact]
    public async Task Aligned_Take_NegativeCount_IsEmptyAndNeverStartsTheSource()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 1, 2, 3);

        IAsyncPagedEnumerable<int> result = source.Take(-1);

        Assert.Empty(await result.ToListAsync());
        Assert.Empty(log);
    }

    [Fact]
    public void Aligned_Skip_NegativeCount_ReturnsTheSourceItself()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        Assert.Same(source, source.Skip(-1));
    }

    [Fact]
    public async Task Aligned_TakeLast_NegativeCount_IsEmptyAndNeverStartsTheSource()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 1, 2, 3);

        IAsyncPagedEnumerable<int> result = source.TakeLast(-1);

        Assert.Empty(await result.ToListAsync());
        Assert.Empty(log);
    }

    [Fact]
    public void Aligned_SkipLast_NegativeCount_ReturnsTheSourceItself()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        Assert.Same(source, source.SkipLast(-1));
    }

    [Fact]
    public async Task Aligned_Skip_Zero_ReturnsTheSourceAndKeepsItsStrategy()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3).WithStrategy(PaginationStrategy.ItemAware);

        IAsyncPagedEnumerable<int> skipped = source.Skip(0);
        IAsyncPagedEnumerable<int> skippedLast = source.SkipLast(0);

        Assert.Same(source, skipped);
        Assert.Same(source, skippedLast);
        await using IAsyncPagedEnumerator<int> enumerator = skipped.GetAsyncEnumerator();
        Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
    }

    [Fact]
    public async Task Aligned_DerivedChain_DisposesTheRootSourceOnce()
    {
        // Spec 3.5: a generated operator result owns its paged receiver; disposing the end of a chain reaches the
        // root exactly once, however often it is disposed.
        var source = new TrackingPagedSource<int>([1, 2, 3, 4]);
        IAsyncPagedEnumerable<int> result = source.Skip(1).Take(2);

        Assert.Equal([2, 3], await result.ToListAsync());
        Assert.Equal(0, source.DisposeCount);

        await result.DisposeAsync();
        await result.DisposeAsync();

        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task Aligned_TakeRange_FromStart_StopsAtTheEndIndex()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);

        Assert.Equal([1, 2], await source.Take(1..3).ToListAsync());
        Assert.Equal(3, log.Occurrences("S.next"));
    }

    [Fact]
    public async Task Aligned_TakeRange_EndFromEnd_StreamsWithBoundedLookAhead()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);

        await using IAsyncEnumerator<int> enumerator = source.Take(..^1).GetAsyncEnumerator();

        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(0, enumerator.Current);
        Assert.Equal(2, log.Occurrences("S.next"));
    }

    [Fact]
    public async Task Aligned_TakeRange_StaticallyEmptyFromEnd_NeverStartsTheSource()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 0, 1, 2, 3, 4);

        Assert.Empty(await source.Take(^0..^0).ToListAsync());
        Assert.Empty(await source.Take(^1..^3).ToListAsync());
        Assert.Empty(log);
    }

    [Fact]
    public void Aligned_PaginationOperators_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        IAsyncPagedEnumerable<int> take = source.Take(count: 2);
        IAsyncPagedEnumerable<int> skip = source.Skip(count: 1);
        IAsyncPagedEnumerable<int> takeLast = source.TakeLast(count: 1);
        IAsyncPagedEnumerable<int> skipLast = source.SkipLast(count: 1);
        IAsyncPagedEnumerable<int> range = source.Take(range: 1..2);
        IAsyncPagedEnumerable<int[]> chunk = source.Chunk(size: 2);

        Assert.All(new object[] { take, skip, takeLast, skipLast, range, chunk }, Assert.NotNull);
    }

    [Fact]
    public void Aligned_PaginationOperators_NullSource_ReportsParamNameSource()
    {
        IAsyncPagedEnumerable<int> source = null!;

        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Take(1)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Skip(1)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.TakeLast(1)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.SkipLast(1)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Take(1..2)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Chunk(2)).ParamName);
    }
}
```

- [ ] **Step 3: Run the new tests to verify they fail**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedPaginationOperatorTests"`
Expected: `Failed: 8, Passed: 3`. Failing: the four `…NegativeCount…` tests (`ArgumentOutOfRangeException`
"Actual value was -1." thrown at the call), `Aligned_TakeRange_FromStart_StopsAtTheEndIndex` (Expected 3,
Actual 4), `Aligned_TakeRange_EndFromEnd_StreamsWithBoundedLookAhead` (Expected 2, Actual 10),
`Aligned_TakeRange_StaticallyEmptyFromEnd_NeverStartsTheSource` (log not empty),
`Aligned_DerivedChain_DisposesTheRootSourceOnce` (Expected 1, Actual 0: the hand-written results dispose only their
own iterator; this test was not part of the section dry run). Passing (already aligned,
pinned): `Aligned_Skip_Zero_…`, `…BindWithBclParameterNames`, `…ReportsParamNameSource`.

- [ ] **Step 4: Delete the tests that assert the old behaviour** — in
`System.AsyncPaged.Tests/PaginationExtensionsTests.cs` delete these four `[Fact]` methods (attribute, signature,
body and the following blank line); B1–B4 above replace them:
  - `public void Take_NegativeCount_ThrowsArgumentOutOfRange()` (~:26-31)
  - `public void Skip_NegativeCount_ThrowsArgumentOutOfRange()` (~:70-75)
  - `public void TakeLast_NegativeCount_ThrowsArgumentOutOfRange()` (~:160-165)
  - `public void SkipLast_NegativeCount_ThrowsArgumentOutOfRange()` (~:187-192)

  Check: `grep -c "NegativeCount" System.AsyncPaged.Tests/PaginationExtensionsTests.cs` → `0`.

- [ ] **Step 5: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/PaginationExtensions.cs`
delete (see Conventions):
  - `public static IAsyncPagedEnumerable<TSource> Take<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)` (Pag:39)
  - `public static IAsyncPagedEnumerable<TSource> Skip<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)` (Pag:84)
  - `public static IAsyncPagedEnumerable<TSource> TakeLast<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)` (Pag:269)
  - `public static IAsyncPagedEnumerable<TSource> SkipLast<TSource>(this IAsyncPagedEnumerable<TSource> source, int count)` (Pag:319)
  - `public static IAsyncPagedEnumerable<TSource[]> Chunk<TSource>(this IAsyncPagedEnumerable<TSource> source, int size)` (Pag:364)
  - `public static IAsyncPagedEnumerable<TSource> Take<TSource>(this IAsyncPagedEnumerable<TSource> source, Range range)` (Pag:815)
  - the helper `private static int InitialBufferCapacity(int count) => Math.Min(count, 1024);` with its
    `/// <summary>Chooses a starting capacity …` doc block (Pag:681-690); its only callers were TakeLast/SkipLast.

  Regions: rename `#region Take / Skip` to `#region TakeWhile / SkipWhile` (it now opens on the first `TakeWhile`);
  delete the `#region Chunk / Batch` … `#endregion` pair (now empty); rename
  `#region BCL parity: indexed asynchronous predicates and Take(Range)` to
  `#region BCL parity: indexed asynchronous predicates`. Keep `using System.Runtime.CompilerServices;` (the
  remaining iterators use `[EnumeratorCancellation]`).
  Check: `grep -nE "InitialBufferCapacity| Take<| Skip<| TakeLast<| SkipLast<| Chunk<" System.AsyncPaged/System.Linq/PaginationExtensions.cs` → no output.

- [ ] **Step 6: Regenerate** — run the Regenerate command (Conventions). Expected: `Passed!`, and
`git status --porcelain System.AsyncPaged/System.Linq/Generated` prints
`?? System.AsyncPaged/System.Linq/Generated/PaginationExtensions.PagedOperators.g.cs`. The file holds 6 methods
(count check → `6`): `Chunk<TSource>(… source, int size)`, `Skip<TSource>(… source, int count)`,
`SkipLast<TSource>(… source, int count)`, `Take<TSource>(… source, global::System.Range range)`,
`Take<TSource>(… source, int count)`, `TakeLast<TSource>(… source, int count)`, in the layout of Task 14's
`OrderingExtensions.PagedOperators.g.cs` (one parameter per line, the last ending ` =>`, then
`global::System.Linq.PagedOperators.Wrap(source,` and `global::System.Linq.AsyncEnumerable.X<TSource>(source, …));`
on the next two lines).

- [ ] **Step 7: Green check** (Conventions). Expected: the 11 `AlignedPaginationOperatorTests` pass; every other
test passes.

- [ ] **Step 8: Docs** — repo scan with `<OPS>` = `Take|Skip|TakeLast|SkipLast|Chunk`: only
`AotProbe/Program.cs:313-314` and `:338,356`, all on `DataQuery` builders → no pending-adjustment row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `Take`, `Skip`, `TakeLast`, `SkipLast` accept negative counts; `Take(Range)` streams

| Before | After |
|---|---|
| `paged.Take(-1)` and `paged.TakeLast(-1)` threw `ArgumentOutOfRangeException` (`count`) at the call | an empty sequence; the source is never enumerated |
| `paged.Skip(-1)` and `paged.SkipLast(-1)` threw `ArgumentOutOfRangeException` | `paged` itself is returned (same instance, strategy and disposal), as for `Skip(0)` |
| `paged.Take(1..3)` pulled one element past index 3 before stopping | stops after the third element |
| `paged.Take(..^1)` (any range with an index from the end) buffered the whole source before the first element | streams, holding at most `n` elements for `^n` |
| `paged.Take(^0..^0)`, `paged.Take(^1..^3)` enumerated the whole source to yield nothing | empty without enumerating the source |

**Why.** These operators are now produced from `System.Linq.AsyncEnumerable` (generated overloads, see the
System.AsyncPaged README). The BCL treats a negative count as zero, and the same call must behave the same on a
paged and on a plain `IAsyncEnumerable<T>`. The range changes remove extra pulls (one more database row) and
unbounded buffering.

**Migration.** Code that relied on the exception must validate the count itself
(`ArgumentOutOfRangeException.ThrowIfNegative(count)`) before calling the operator.
```

This is the first task whose public operators are built with `PagedOperators.Wrap`, so it also records the
disposal change of spec 3.5 (once; later tasks and Task 31 only check it). Append to `BREAKING-CHANGES.md`
(above `## 10.0.15`):

```markdown
### Paged operator results dispose their source (disposal forwarding and fan-out)

| Before | After |
|---|---|
| disposing the result of a paged operator (`paged.Take(…)`, `paged.Where(…)`, …) disposed only its own iterator; the paged source stayed undisposed | disposing the result disposes its paged source, exactly once however often it is disposed; a chain disposes down to the root |
| sequences passed as `second`, `inner` or `third` were not disposed | unchanged: they are never disposed, as in the BCL |
| `var a = p.Where(…); var b = p.Select(…); await a.DisposeAsync();` left `p`, and so `b`, usable | disposing `a` disposes `p`, so `b` is broken (fan-out) |

`Skip(0)`, `SkipLast(0)` and negative `Skip`/`SkipLast` counts return the source itself, so disposing their result
disposes the source directly.

**Why.** The contract of `IAsyncPagedEnumerable<T>` says wrappers must forward disposal; operator results broke it
and leaked the root (an HTTP response, a `PipeReader`, a database reader). Every derived paged sequence is now built
with one internal helper that owns its source (spec 3.5).

**Migration.** When several results share one paged source, do not dispose each branch: dispose the source once,
after every branch is done, or give each branch its own source.
```

Append to `CHANGELOG.md` (end of the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection):

```markdown
- **Changed** paged `Take`, `Skip`, `TakeLast`, `SkipLast`, `Take(Range)` and `Chunk` are generated from
  `System.Linq.AsyncEnumerable`: a negative count gives an empty sequence (`Take`, `TakeLast`) or the source itself
  (`Skip`, `SkipLast`) instead of throwing, and `Take(Range)` stops exactly at the end index and streams ranges
  counted from the end. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** paged operator results now forward disposal: disposing a result disposes the paged source it wraps,
  once (sequences passed as `second`/`inner` are not disposed). Two results built on one source share it. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 9: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedOperatorTestKit.cs System.AsyncPaged.Tests/AlignedPaginationOperatorTests.cs System.AsyncPaged.Tests/PaginationExtensionsTests.cs System.AsyncPaged/System.Linq/PaginationExtensions.cs System.AsyncPaged/System.Linq/Generated/PaginationExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged Take, Skip, TakeLast, SkipLast, Take(Range) and Chunk

Negative counts now follow the BCL (empty or identity) and Take(Range) stops at the end index and
streams from-end ranges; the generated results forward disposal to their source. Pinned by
AlignedPaginationOperatorTests (B1-B5, B20, spec 3.5).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 16: Where / TakeWhile / SkipWhile / Select (3.1 #36, B21, B24)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedFilterProjectionOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/PaginationExtensions.cs` (delete 12 overloads),
  `System.AsyncPaged/System.Linq/ProjectionExtensions.cs` (delete 4 overloads)
- Modify (generated): `System.AsyncPaged/System.Linq/Generated/PaginationExtensions.PagedOperators.g.cs`;
  Create (generated): `System.AsyncPaged/System.Linq/Generated/ProjectionExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit.Paged` (Task 15).
- Produces: generated `Where` ×4, `TakeWhile` ×4, `SkipWhile` ×4, `Select` ×4; `Select(Func<TSource,
  CancellationToken, ValueTask<TResult>> selector)` (renamed from `selectorAsync`). The three EXTRA
  `Where`/`TakeWhile`/`SkipWhile(Func<TSource, ValueTask<bool>>)` stay hand-written (their forwarding is a later
  section).

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedFilterProjectionOperatorTests.cs`
(Apache header as in Task 15, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned signatures of Where, TakeWhile, SkipWhile and Select on a paged sequence
/// (3.1 #36, B21 and B24 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedFilterProjectionOperatorTests
{
    [Fact]
    public void Aligned_Select_AsyncSelector_NullReportsParamNameSelector()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);
        Func<int, CancellationToken, ValueTask<int>> selector = null!;

        Assert.Equal("selector", Assert.Throws<ArgumentNullException>(() => source.Select(selector)).ParamName);
    }

    [Fact]
    public async Task Aligned_Where_ResultUsesTheManualStrategy()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3).WithStrategy(PaginationStrategy.ItemAware);

        await using IAsyncPagedEnumerator<int> enumerator = source.Where(x => x > 1).GetAsyncEnumerator();

        Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
    }

    [Fact]
    public void Aligned_FilterAndProjection_NullSource_ReportsParamNameSource()
    {
        IAsyncPagedEnumerable<int> source = null!;

        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Where(x => x > 0)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.TakeWhile((x, i) => i < 1)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.SkipWhile((int x, CancellationToken _) => ValueTask.FromResult(true))).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Select(x => x)).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedFilterProjectionOperatorTests"`
Expected: `Failed: 1, Passed: 2` — `Aligned_Select_AsyncSelector_NullReportsParamNameSelector` (Expected
`"selector"`, Actual `"selectorAsync"`). The strategy test (B24, no change) and the null-source test pass.

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_FilterAndProjection_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3, 4);

        IAsyncPagedEnumerable<int> where = source.Where(predicate: (int x, int i, CancellationToken _) => ValueTask.FromResult(i > 0));
        IAsyncPagedEnumerable<int> takeWhile = source.TakeWhile(predicate: (int x, CancellationToken _) => ValueTask.FromResult(x < 3));
        IAsyncPagedEnumerable<int> skipWhile = source.SkipWhile(predicate: (int x, int i) => i < 2);
        IAsyncPagedEnumerable<string> select = source.Select(selector: (int x, CancellationToken _) => ValueTask.FromResult(x.ToString()));
        IAsyncPagedEnumerable<int> selectIndexed = source.Select(selector: (int x, int i, CancellationToken _) => ValueTask.FromResult(x + i));

        Assert.Equal([2, 3, 4], await where.ToListAsync());
        Assert.Equal([1, 2], await takeWhile.ToListAsync());
        Assert.Equal([3, 4], await skipWhile.ToListAsync());
        Assert.Equal(["1", "2", "3", "4"], await select.ToListAsync());
        Assert.Equal([1, 3, 5, 7], await selectIndexed.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL, one error `CS0266: Cannot implicitly convert type 'System.Collections.Generic.IAsyncEnumerable<string>'
to 'System.Collections.Generic.IAsyncPagedEnumerable<string>'` on the `select` line (`selector:` does not exist on
the paged overload, so the call degrades to the BCL).

- [ ] **Step 4: Delete the hand-written overloads**

In `System.AsyncPaged/System.Linq/PaginationExtensions.cs` delete these 12 (each `public static
IAsyncPagedEnumerable<TSource> X<TSource>(this IAsyncPagedEnumerable<TSource> source, <parameter>)`):
  - `TakeWhile(…, Func<TSource, bool> predicate)` (Pag:123)
  - `TakeWhile(…, Func<TSource, int, bool> predicate)` (Pag:156)
  - `SkipWhile(…, Func<TSource, bool> predicate)` (Pag:191)
  - `SkipWhile(…, Func<TSource, int, bool> predicate)` (Pag:228)
  - `Where(…, Func<TSource, bool> predicate)` (Pag:414)
  - `Where(…, Func<TSource, int, bool> predicate)` (Pag:445)
  - `Where(…, Func<TSource, CancellationToken, ValueTask<bool>> predicate)` (Pag:516)
  - `TakeWhile(…, Func<TSource, CancellationToken, ValueTask<bool>> predicate)` (Pag:580)
  - `SkipWhile(…, Func<TSource, CancellationToken, ValueTask<bool>> predicate)` (Pag:650)
  - `Where(…, Func<TSource, int, CancellationToken, ValueTask<bool>> predicate)` (Pag:702)
  - `TakeWhile(…, Func<TSource, int, CancellationToken, ValueTask<bool>> predicate)` (Pag:736)
  - `SkipWhile(…, Func<TSource, int, CancellationToken, ValueTask<bool>> predicate)` (Pag:771)

  Keep the three EXTRA overloads taking `Func<TSource, ValueTask<bool>> predicate`: `Where` (Pag:482), `TakeWhile`
  (Pag:547), `SkipWhile` (Pag:613). Delete every remaining `#region`/`#endregion` line of the file (the three kept
  methods need no region). Keep `using System.Runtime.CompilerServices;` (they use `[EnumeratorCancellation]`).
  Check: `grep -c "public static" System.AsyncPaged/System.Linq/PaginationExtensions.cs` → `4` (class + 3).

In `System.AsyncPaged/System.Linq/ProjectionExtensions.cs` delete all four `Select` overloads (Proj:38 `selector`,
Proj:59 `Func<TSource, int, TResult> selector`, Proj:88 `selectorAsync`, Proj:121
`Func<TSource, int, CancellationToken, ValueTask<TResult>> selector`), the `#region`/`#endregion` lines, and
`using System.Runtime.CompilerServices;` (no `EnumeratorCancellation` left). The class keeps its XML summary, its
`[OwnsPagedOperators(...)]` attribute and an empty body `{` `}`.

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`; `git status --porcelain
System.AsyncPaged/System.Linq/Generated` shows ` M …/PaginationExtensions.PagedOperators.g.cs` (count → `18`) and
`?? …/ProjectionExtensions.PagedOperators.g.cs` (count → `4`; the async overload's parameter is `selector`).

- [ ] **Step 6: Green check** (Conventions). The named-argument test now compiles and passes.

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `Where|TakeWhile|SkipWhile|Select`: `AotProbe/Program.cs:166`
(`Where`) and `:169` (`Select`) now bind generated overloads with identical behaviour (verified "G" in spec 3.0);
`AotProbe/Program.cs:309,338,345,356` and `System.Data/DataRepository.cs:460` are `DataQuery` → no row here
(Task 9 recorded the AotProbe row that covers the whole chain).

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `Select` with an asynchronous selector: parameter `selectorAsync` renamed `selector`

| Overload | Before | After |
|---|---|---|
| `Select<TSource, TResult>(this IAsyncPagedEnumerable<TSource>, Func<TSource, CancellationToken, ValueTask<TResult>>)` | `selectorAsync` | `selector` |

`ArgumentNullException.ParamName` for a null selector changes accordingly. `Where`, `TakeWhile`, `SkipWhile` and
the other `Select` overloads keep their names; they are now generated from `System.Linq.AsyncEnumerable`.

**Why.** The paged overloads carry the BCL parameter names, so a named argument binds the paged overload instead of
silently degrading the call to `AsyncEnumerable.Select` (which returns a plain `IAsyncEnumerable<T>`).

**Migration.** Binary compatible. Source using `selectorAsync:` as a named argument: write `selector:`.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `Where`, `TakeWhile`, `SkipWhile` (sync, indexed, cancellation-aware) and `Select` are
  generated from `System.Linq.AsyncEnumerable`; the asynchronous `Select` parameter `selectorAsync` is renamed
  `selector`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedFilterProjectionOperatorTests.cs System.AsyncPaged/System.Linq/PaginationExtensions.cs System.AsyncPaged/System.Linq/ProjectionExtensions.cs System.AsyncPaged/System.Linq/Generated/PaginationExtensions.PagedOperators.g.cs System.AsyncPaged/System.Linq/Generated/ProjectionExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged Where, TakeWhile, SkipWhile and Select

The cancellation-aware Select takes the BCL parameter name selector. Pinned by
AlignedFilterProjectionOperatorTests (B21, B24).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 17: SelectMany (3.1 #37–43, B19, B21)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedSelectManyOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/TransformationExtensions.cs` (delete all 13 overloads)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/TransformationExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit.Paged` (Task 15).
- Produces: 13 generated `SelectMany`; single-selector overloads `SelectMany<TSource, TResult>(… source,
  Func<…> selector)`, two-selector overloads `(… source, Func<…> collectionSelector, Func<…> resultSelector)`.

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedSelectManyOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of SelectMany on a paged sequence (3.1 #37–43, B19 and
/// B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedSelectManyOperatorTests
{
    [Fact]
    public async Task Aligned_SelectMany_SelectorReturningNull_ThrowsNullReferenceException()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);

        _ = await Assert.ThrowsAsync<NullReferenceException>(
            async () => await source.SelectMany(x => (IEnumerable<int>)null!).ToListAsync());
        _ = await Assert.ThrowsAsync<NullReferenceException>(
            async () => await source.SelectMany(x => (IAsyncEnumerable<int>)null!).ToListAsync());
        _ = await Assert.ThrowsAsync<NullReferenceException>(
            async () => await source.SelectMany((int x, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>(null!)).ToListAsync());
        _ = await Assert.ThrowsAsync<NullReferenceException>(
            async () => await source.SelectMany((int x, int i) => (IEnumerable<int>)null!).ToListAsync());
        _ = await Assert.ThrowsAsync<NullReferenceException>(
            async () => await source.SelectMany(x => (IAsyncEnumerable<int>)null!, (x, c) => x + c).ToListAsync());
    }

    [Fact]
    public void Aligned_SelectMany_NullSelector_ReportsBclParamNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);

        Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
            () => source.SelectMany((Func<int, IEnumerable<int>>)null!)).ParamName);
        Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
            () => source.SelectMany((Func<int, IAsyncEnumerable<int>>)null!)).ParamName);
        Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
            () => source.SelectMany((Func<int, int, IEnumerable<int>>)null!)).ParamName);
        Assert.Equal("collectionSelector", Assert.Throws<ArgumentNullException>(
            () => source.SelectMany((Func<int, IAsyncEnumerable<int>>)null!, (int x, int c) => x + c)).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedSelectManyOperatorTests"`
Expected: `Failed: 2` — the null-collection test (Expected `NullReferenceException`, Actual
`InvalidOperationException` "Collection selector returned null.") and the ParamName test (Expected `"selector"`,
Actual `"collectionSelector"`).

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_SelectMany_BindsWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2);

        IAsyncPagedEnumerable<int> flat = source.SelectMany(selector: (int x) => new[] { x, x });
        IAsyncPagedEnumerable<int> flatAsync = source.SelectMany(selector: (int x) => new[] { x }.ToAsyncEnumerable());
        IAsyncPagedEnumerable<int> projected = source.SelectMany(
            collectionSelector: (int x) => new[] { x }.ToAsyncEnumerable(),
            resultSelector: (int x, int c) => x + c);

        Assert.Equal([1, 1, 2, 2], await flat.ToListAsync());
        Assert.Equal([1, 2], await flatAsync.ToListAsync());
        Assert.Equal([2, 4], await projected.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL with three `CS0266` (IAsyncEnumerable<int> → IAsyncPagedEnumerable<int>) on the `flat`, `flatAsync`
and `projected` lines.

- [ ] **Step 4: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/TransformationExtensions.cs`
delete all 13 `SelectMany` overloads (Trans:38, 74, 110, 144, 183, 220, 260, 299, 341, 381, 421, 465, 508 — every
`public static` member of the file), every `#region`/`#endregion` line and `using System.Runtime.CompilerServices;`.
The class keeps its XML summary, `[OwnsPagedOperators(...)]` and an empty body.
Check: `grep -c "public static" System.AsyncPaged/System.Linq/TransformationExtensions.cs` → `1` (the class line).

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`; `?? …/Generated/TransformationExtensions.PagedOperators.g.cs`
(count → `13`).

- [ ] **Step 6: Green check** (Conventions).

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `SelectMany`: no match in a file with a paged receiver → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `SelectMany`: BCL parameter names; a `null` inner collection throws `NullReferenceException`

| Overload (selector shape) | Before | After |
|---|---|---|
| `Func<TSource, IEnumerable<…>>`, `Func<TSource, int, IEnumerable<…>>`, `Func<TSource, CancellationToken, ValueTask<IEnumerable<…>>>`, `Func<TSource, int, CancellationToken, ValueTask<IEnumerable<…>>>`, `Func<TSource, int, IAsyncEnumerable<…>>` | `collectionSelector`, type parameter `TCollection` | `selector`, `TResult` |
| `Func<TSource, IAsyncEnumerable<…>>` | `asyncCollectionSelector`, `TCollection` | `selector`, `TResult` |
| `(Func<TSource, IAsyncEnumerable<TCollection>>, Func<TSource, TCollection, TResult>)` | `asyncCollectionSelector` | `collectionSelector` |
| any overload, selector returning `null` | `InvalidOperationException("Collection selector returned null.")` while enumerating | `NullReferenceException` while enumerating |

`ArgumentNullException.ParamName` follows the new names.

**Why.** All 13 overloads are generated from `System.Linq.AsyncEnumerable`: same names, so named arguments bind the
paged overload, and the same exception as the BCL (confirmed with the library owner).

**Migration.** Binary compatible. Rename `collectionSelector:` / `asyncCollectionSelector:` named arguments as in
the table; code catching `InvalidOperationException` from a null inner collection must catch
`NullReferenceException` (better: never return `null`, return an empty collection).
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `SelectMany` (13 overloads) is generated from `System.Linq.AsyncEnumerable`: BCL parameter
  names (`selector`, `collectionSelector`) and a `NullReferenceException` for a `null` inner collection. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedSelectManyOperatorTests.cs System.AsyncPaged/System.Linq/TransformationExtensions.cs System.AsyncPaged/System.Linq/Generated/TransformationExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged SelectMany overloads

BCL parameter names and BCL behaviour for a null inner collection. Pinned by
AlignedSelectManyOperatorTests (B19, B21).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 18: Set operators — Union / Intersect / Except / Concat / Zip / Distinct / DistinctBy / DefaultIfEmpty / Cast / OfType / Prepend / Append (3.1 #5, #8–13, #44–47, B12, B21)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedSetOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/SetExtensions.cs` (delete 17 overloads)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/SetExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit.Paged`, `TracedPaged`, `Traced` (Task 15).
- Produces: 17 generated overloads with BCL names: `Concat(first, second)`, `Union/Intersect/Except(first, second,
  comparer = null)`, `Zip<TFirst, TSecond>(first, second)`, `Zip<TFirst, TSecond, TResult>(first, second,
  resultSelector)` ×2, `Zip<TFirst, TSecond, TThird>(first, second, third)`, `Distinct(source, comparer = null)`,
  `DistinctBy(source, keySelector, comparer = null)` ×2, `DefaultIfEmpty(source)`, `DefaultIfEmpty(source,
  TSource defaultValue)`, `Cast<TResult>`, `OfType<TResult>`, `Prepend`, `Append`. The 5 EXTRA overloads
  (`Union/Intersect/Except(source, other)`, `Distinct(source)`, `DistinctBy(source, keySelector)`) stay; their
  positional forwarding calls now bind the generated overloads, so B12 reaches `paged.Except(x)` too.

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedSetOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of the set operators of <c>SetExtensions</c> on a paged
/// sequence (3.1 #5, #8–13, #44–47, B12 and B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedSetOperatorTests
{
    [Fact]
    public async Task Aligned_Except_PullsFirstBeforeEnumeratingSecond()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> first = TracedPaged(log, "F", 1, 2, 3);
        IAsyncEnumerable<int> second = Traced(log, "S", new[] { 2 });

        Assert.Equal([1, 3], await first.Except(second, EqualityComparer<int>.Default).ToListAsync());
        Assert.Equal(["F.start", "F.next", "S.start"], log.Take(3));
    }

    [Fact]
    public async Task Aligned_Except_EmptyFirst_NeverStartsSecond()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> first = TracedPaged<int>(log, "F");
        IAsyncEnumerable<int> second = Traced(log, "S", new[] { 2 });

        Assert.Empty(await first.Except(second).ToListAsync());
        Assert.DoesNotContain("S.start", log);
    }

    [Fact]
    public void Aligned_SetOperators_NullArguments_ReportBclParamNames()
    {
        IAsyncPagedEnumerable<int> nullFirst = null!;
        IAsyncPagedEnumerable<int> first = Paged(1, 2);
        IAsyncEnumerable<int> second = new[] { 2 }.ToAsyncEnumerable();

        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.Concat(second)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.Union(second, null)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.Zip(second)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Concat(null!)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Union(null!, null)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Intersect(null!, null)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Except(null!, null)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Zip((IAsyncEnumerable<int>)null!)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Zip((IAsyncEnumerable<int>)null!, (a, b) => a + b)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Zip((IAsyncEnumerable<int>)null!, second)).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedSetOperatorTests"`
Expected: `Failed: 3` — `…PullsFirstBeforeEnumeratingSecond` (Expected `["F.start", "F.next", "S.start"]`, Actual
`["S.start", "S.next", "S.end"]`), `…EmptyFirst_NeverStartsSecond` (`"S.start"` found), `…ReportBclParamNames`
(Expected `"first"`, Actual `"source"`).

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_SetOperators_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> first = Paged(1, 2, 3);
        IAsyncEnumerable<int> second = new[] { 3, 4 }.ToAsyncEnumerable();

        IAsyncPagedEnumerable<int> concat = first.Concat(second: second);
        IAsyncPagedEnumerable<int> union = first.Union(second: second, comparer: null);
        IAsyncPagedEnumerable<int> intersect = first.Intersect(second: second, comparer: null);
        IAsyncPagedEnumerable<int> except = first.Except(second: second, comparer: null);
        IAsyncPagedEnumerable<int> distinct = first.Distinct(comparer: null);
        IAsyncPagedEnumerable<int> distinctBy = first.DistinctBy(keySelector: x => x % 2, comparer: null);
        IAsyncPagedEnumerable<int> defaulted = Paged<int>().DefaultIfEmpty(defaultValue: 7);
        IAsyncPagedEnumerable<(int First, int Second)> zipped = first.Zip(second: second);
        IAsyncPagedEnumerable<int> zippedWith = first.Zip(second: second, resultSelector: (a, b) => a + b);
        IAsyncPagedEnumerable<(int First, int Second, int Third)> zipped3 = first.Zip(second: second, third: second);
        IAsyncPagedEnumerable<int> staticCall = SetExtensions.Concat(first: first, second: second);

        Assert.Equal([1, 2, 3, 3, 4], await concat.ToListAsync());
        Assert.Equal([1, 2, 3, 4], await union.ToListAsync());
        Assert.Equal([3], await intersect.ToListAsync());
        Assert.Equal([1, 2], await except.ToListAsync());
        Assert.Equal([1, 2, 3], await distinct.ToListAsync());
        Assert.Equal([1, 2], await distinctBy.ToListAsync());
        Assert.Equal([7], await defaulted.ToListAsync());
        Assert.Equal([(1, 3), (2, 4)], await zipped.ToListAsync());
        Assert.Equal([4, 6], await zippedWith.ToListAsync());
        Assert.Equal([(1, 3, 3), (2, 4, 4)], await zipped3.ToListAsync());
        Assert.Equal([1, 2, 3, 3, 4], await staticCall.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL — `CS0266` on the `concat`, `union`, `intersect`, `except`, `zipped`, `zippedWith` lines (the call
degrades to the BCL because the paged overload names the parameter `other`) and `CS1739: The best overload for
'Concat' does not have a parameter named 'first'` on `staticCall`. (`distinct`, `distinctBy`, `defaulted`,
`zipped3` already compile.)

- [ ] **Step 4: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/SetExtensions.cs` delete:
  - `Union<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other, IEqualityComparer<TSource>? comparer)` (Set:52)
  - `Intersect<TSource>(… source, IAsyncEnumerable<TSource> other, IEqualityComparer<TSource>? comparer)` (Set:107)
  - `Except<TSource>(… source, IAsyncEnumerable<TSource> other, IEqualityComparer<TSource>? comparer)` (Set:159)
  - `Concat<TSource>(… source, IAsyncEnumerable<TSource> other)` (Set:202)
  - `Prepend<TSource>(… source, TSource element)` (Set:234)
  - `Append<TSource>(… source, TSource element)` (Set:262)
  - `Zip<TSource, TOther, TResult>(… source, IAsyncEnumerable<TOther> other, Func<TSource, TOther, TResult> resultSelector)` (Set:299)
  - `Zip<TSource, TOther>(… source, IAsyncEnumerable<TOther> other)` (Set:335)
  - `DefaultIfEmpty<TSource>(this IAsyncPagedEnumerable<TSource> source)` (Set:349)
  - `DefaultIfEmpty<TSource>(… source, TSource? defaultValue)` (Set:361)
  - `Distinct<TSource>(… source, IEqualityComparer<TSource>? comparer)` (Set:430)
  - `DistinctBy<TSource, TKey>(… source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)` (Set:499)
  - `Cast<TResult>(this IAsyncPagedEnumerable<object?> source)` (Set:546)
  - `OfType<TResult>(this IAsyncPagedEnumerable<object?> source)` (Set:583)
  - `DistinctBy<TSource, TKey>(… source, Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IEqualityComparer<TKey>? comparer = null)` (Set:619)
  - `Zip<TSource, TOther, TResult>(… source, IAsyncEnumerable<TOther> other, Func<TSource, TOther, CancellationToken, ValueTask<TResult>> resultSelector)` (Set:658)
  - `Zip<TSource, TSecond, TThird>(… source, IAsyncEnumerable<TSecond> second, IAsyncEnumerable<TThird> third)` (Set:697)

  Keep the five EXTRA overloads: `Union` (Set:38), `Intersect` (Set:94), `Except` (Set:146) taking
  `(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)`, `Distinct(source)` (Set:407),
  `DistinctBy(source, keySelector)` (Set:473); their bodies are unchanged (they forward positionally, e.g.
  `source.Union(other, EqualityComparer<TSource>.Default)`, which now binds the generated overload). Keep the
  regions `Union / Intersect / Except` and `Distinct`; delete the now-empty `Concat / Prepend / Append`, `Zip`,
  `DefaultIfEmpty`, `Cast / OfType` and `BCL parity: asynchronous DistinctBy and additional Zip shapes` region pairs.
  Delete `using System.Runtime.CompilerServices;` and `using System.Diagnostics.CodeAnalysis;` when
  `grep -cE "EnumeratorCancellation|\[(DynamicallyAccessedMembers|UnconditionalSuppressMessage|SuppressMessage|NotNull|MaybeNull)" System.AsyncPaged/System.Linq/SetExtensions.cs`
  prints `0` (it does after the deletions: the five kept methods are one-line forwarders).
  Check: `grep -c "public static" System.AsyncPaged/System.Linq/SetExtensions.cs` → `6` (class + 5).

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`; `?? …/Generated/SetExtensions.PagedOperators.g.cs`
(count → `17`). The library build no longer reports `CS0266` in `SetExtensions.cs` (the EXTRA forwarders bind the
generated `Union/Intersect/Except(first, second, comparer)`).

- [ ] **Step 6: Green check** (Conventions).

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `Union|Intersect|Except|Concat|Prepend|Append|Zip|DefaultIfEmpty|Distinct|DistinctBy|Cast|OfType`:
no match in a file with a paged receiver → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `Concat`, `Union`, `Intersect`, `Except`, `Zip`: BCL parameter names; `Except` pulls `first` first

| Overload | Before | After |
|---|---|---|
| `Concat`, `Union`, `Intersect`, `Except` (with comparer) | receiver `source`, `other` | receiver `first`, `second` |
| `Union`, `Intersect`, `Except`, `Distinct`, `DistinctBy` (with comparer) | `comparer` required | `comparer = null` |
| `Zip` ×4 | receiver `source`, `other`, type parameters `TSource`, `TOther` | `first`, `second`, `TFirst`, `TSecond` |
| `DefaultIfEmpty(TSource? defaultValue)` → `IAsyncPagedEnumerable<TSource?>` | nullable annotations | `DefaultIfEmpty(TSource defaultValue)` → `IAsyncPagedEnumerable<TSource>` (same CLR signature) |
| `ArgumentNullException.ParamName` | `source`, `other` | `first`, `second` |
| `paged.Except(second)` enumeration order | `second` enumerated completely before the first element of `paged` was pulled | the first element of `paged` is pulled first; an empty `paged` never enumerates `second` |

Output is unchanged. The one-argument `Union/Intersect/Except(source, other)`, `Distinct(source)` and
`DistinctBy(source, keySelector)` overloads keep their signatures and now forward to the aligned ones.

**Why.** These overloads are generated from `System.Linq.AsyncEnumerable`: a named argument (`second:`) now binds
the paged overload instead of degrading the call to the BCL, and `Except` has the BCL's side-effect order (fewer
queries when `first` is empty).

**Migration.** Binary compatible. Replace `other:` with `second:`; static-call syntax naming the receiver
(`SetExtensions.Concat(source: …)`) becomes `first:`. Code relying on `second` being enumerated before `first` must
enumerate it explicitly.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `Concat`, `Union`, `Intersect`, `Except`, `Zip`, `Distinct`, `DistinctBy`, `DefaultIfEmpty`,
  `Cast`, `OfType`, `Prepend`, `Append` are generated from `System.Linq.AsyncEnumerable`: BCL parameter names
  (`first`, `second`), optional comparers, and `Except` enumerates `first` before `second`. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedSetOperatorTests.cs System.AsyncPaged/System.Linq/SetExtensions.cs System.AsyncPaged/System.Linq/Generated/SetExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged set operators of SetExtensions

BCL names (first, second), optional comparers and the BCL enumeration order of Except. Pinned by
AlignedSetOperatorTests (B12, B21).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 19: ExceptBy / IntersectBy / UnionBy (3.1 #14–19, B12, B21, B22)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedSetByOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/SetByExtensions.cs` (delete all 6 overloads)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/SetByExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit` (Task 15).
- Produces: 6 generated overloads `ExceptBy/IntersectBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> first,
  IAsyncEnumerable<TKey> second, …keySelector, IEqualityComparer<TKey>? comparer = null)`,
  `UnionBy<TSource, TKey>(… first, IAsyncEnumerable<TSource> second, …)`.

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedSetByOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of ExceptBy, IntersectBy and UnionBy on a paged sequence
/// (3.1 #14–19, B12, B21 and B22 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedSetByOperatorTests
{
    [Fact]
    public async Task Aligned_ExceptBy_PullsFirstBeforeEnumeratingSecond()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<string> first = TracedPaged(log, "F", "apple", "banana");
        IAsyncEnumerable<int> second = Traced(log, "S", new[] { 6 });

        Assert.Equal(["apple"], await first.ExceptBy(second, x => x.Length).ToListAsync());
        Assert.Equal(["F.start", "F.next", "S.start"], log.Take(3));
    }

    [Fact]
    public async Task Aligned_ExceptBy_EmptyFirst_NeverStartsSecond()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<string> first = TracedPaged<string>(log, "F");
        IAsyncEnumerable<int> second = Traced(log, "S", new[] { 6 });

        Assert.Empty(await first.ExceptBy(second, x => x.Length).ToListAsync());
        Assert.Empty(await first.ExceptBy(second, (string x, CancellationToken _) => ValueTask.FromResult(x.Length)).ToListAsync());
        Assert.DoesNotContain("S.start", log);
    }

    [Fact]
    public void Aligned_SetByOperators_NullArguments_ReportBclParamNames()
    {
        IAsyncPagedEnumerable<string> nullFirst = null!;
        IAsyncPagedEnumerable<string> first = Paged("a");
        IAsyncEnumerable<int> keys = new[] { 1 }.ToAsyncEnumerable();
        IAsyncEnumerable<string> strings = new[] { "b" }.ToAsyncEnumerable();
        Func<string, int> nullKey = null!;

        // Both null: the BCL validates the receiver first.
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.ExceptBy(keys, nullKey)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.IntersectBy(keys, nullKey)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.UnionBy(strings, nullKey)).ParamName);

        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.ExceptBy((IAsyncEnumerable<int>)null!, x => x.Length)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.IntersectBy((IAsyncEnumerable<int>)null!, x => x.Length)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.UnionBy(null!, x => x.Length)).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedSetByOperatorTests"`
Expected: `Failed: 3` — trace (Actual `["S.start", "S.next", "S.end"]`), empty-first (`"S.start"` found), ParamName
(Expected `"first"`, Actual `"keySelector"`: today the key selector is validated before the source, B22).

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_SetByOperators_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<string> first = Paged("apple", "banana");
        IAsyncEnumerable<int> keys = new[] { 6 }.ToAsyncEnumerable();
        IAsyncEnumerable<string> others = new[] { "cherry", "fig" }.ToAsyncEnumerable();

        IAsyncPagedEnumerable<string> except = first.ExceptBy(second: keys, keySelector: x => x.Length);
        IAsyncPagedEnumerable<string> intersect = first.IntersectBy(second: keys, keySelector: x => x.Length);
        IAsyncPagedEnumerable<string> union = first.UnionBy(second: others, keySelector: x => x.Length);
        IAsyncPagedEnumerable<string> staticCall = SetByExtensions.ExceptBy(first: first, second: keys, keySelector: x => x.Length);

        Assert.Equal(["apple"], await except.ToListAsync());
        Assert.Equal(["banana"], await intersect.ToListAsync());
        Assert.Equal(["apple", "banana", "fig"], await union.ToListAsync());
        Assert.Equal(["apple"], await staticCall.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL — `CS0266` on `except`, `intersect`, `union`; `CS1739 … 'ExceptBy' does not have a parameter named
'first'` on `staticCall`.

- [ ] **Step 4: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/SetByExtensions.cs` delete
all six (`ExceptBy` SetBy:53 and :75, `IntersectBy` SetBy:126 and :148, `UnionBy` SetBy:199 and :221 — every
`public static` member), every `#region`/`#endregion` line and `using System.Runtime.CompilerServices;`. The class
keeps its XML summary and remarks, `[OwnsPagedOperators(...)]` and an empty body.
Check: `grep -c "public static" System.AsyncPaged/System.Linq/SetByExtensions.cs` → `1`.

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`; `?? …/Generated/SetByExtensions.PagedOperators.g.cs`
(count → `6`).

- [ ] **Step 6: Green check** (Conventions).

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `ExceptBy|IntersectBy|UnionBy`: no match → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `ExceptBy`, `IntersectBy`, `UnionBy`: BCL parameter names, validation order and enumeration order

| | Before | After |
|---|---|---|
| receiver / other sequence | `source`, `other` | `first`, `second` |
| both `first` and `keySelector` null (sync overloads) | `ArgumentNullException.ParamName == "keySelector"` | `"first"` (the receiver is validated first) |
| `ExceptBy` enumeration order | `second` enumerated completely before the first element of `first` | the first element of `first` is pulled first; an empty `first` never enumerates `second` |

Output is unchanged.

**Why.** Generated from `System.Linq.AsyncEnumerable`; named arguments (`second:`) now bind the paged overload.

**Migration.** Binary compatible. Replace `other:` with `second:` and a named receiver `source:` with `first:`.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `ExceptBy`, `IntersectBy`, `UnionBy` are generated from `System.Linq.AsyncEnumerable`: BCL
  parameter names (`first`, `second`), receiver validated first, `ExceptBy` enumerates `first` before `second`.
  See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedSetByOperatorTests.cs System.AsyncPaged/System.Linq/SetByExtensions.cs System.AsyncPaged/System.Linq/Generated/SetByExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged ExceptBy, IntersectBy and UnionBy

BCL names, validation order and enumeration order. Pinned by AlignedSetByOperatorTests
(B12, B21, B22).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 20: GroupBy (3.1 #20–27, B15, B18, B22)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedGroupingOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/GroupingExtensions.cs` (delete 8 overloads, `BuildGroupsAsync`, the
  private `Grouping` record)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/GroupingExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit.Paged` (Task 15).
- Produces: 8 generated `GroupBy` without `where TKey : notnull`, `comparer = null`. The 3 EXTRA overloads
  (`GroupBy(source, keySelector)`, `(…, elementSelector)`, `(…, resultSelector)`, still `where TKey : notnull`)
  forward positionally to them, so B15/B18 reach `paged.GroupBy(k)` as well (dropping their `notnull` is the later
  forwarders section, spec 3.3).

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedGroupingOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of GroupBy on a paged sequence (3.1 #20–27, B15, B18 and
/// B22 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedGroupingOperatorTests
{
    [Fact]
    public async Task Aligned_GroupBy_NullKey_FormsItsOwnGroup()
    {
        IAsyncPagedEnumerable<string?> source = Paged<string?>("a", null, "a");

        List<IGrouping<string?, string?>> groups = await source.GroupBy(s => s, comparer: null).ToListAsync();

        Assert.Equal(2, groups.Count);
        IGrouping<string?, string?> nullGroup = Assert.Single(groups, g => g.Key is null);
        Assert.Equal([null], nullGroup);
    }

    [Fact]
    public async Task Aligned_GroupBy_AsyncNullKey_FormsItsOwnGroup()
    {
        IAsyncPagedEnumerable<string?> source = Paged<string?>("a", null);

        List<IGrouping<string?, string?>> groups = await source
            .GroupBy((string? s, CancellationToken _) => ValueTask.FromResult(s))
            .ToListAsync();

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.Key is null);
    }

    [Fact]
    public async Task Aligned_GroupBy_Groupings_AreReadOnlyLists()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        IGrouping<int, int> group = Assert.Single(await source.GroupBy(x => 0, comparer: null).ToListAsync());

        _ = Assert.Throws<NotSupportedException>(() => ((IList<int>)group).Add(4));
    }

    [Fact]
    public async Task Aligned_GroupBy_ResultSelector_ReceivesAReadOnlyList()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);
        IEnumerable<int>? received = null;

        _ = await source.GroupBy(x => 0, (key, items) => received = items, comparer: null).ToListAsync();

        _ = Assert.Throws<NotSupportedException>(() => ((ICollection<int>)received!).Add(4));
    }

    [Fact]
    public void Aligned_GroupBy_NullSourceAndKeySelector_ReportsParamNameSource()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Func<int, int> keySelector = null!;

        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.GroupBy(keySelector, x => x, (key, items) => key)).ParamName);
    }

    [Fact]
    public async Task Aligned_GroupBy_BindsWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        IAsyncPagedEnumerable<string> grouped = source.GroupBy(
            keySelector: x => x % 2,
            elementSelector: x => x * 10,
            resultSelector: (key, items) => $"{key}:{string.Join(",", items)}",
            comparer: null);

        Assert.Equal(["1:10,30", "0:20"], await grouped.ToListAsync());
    }
}
```

(The GroupBy parameter names already equal the BCL's, so the last test compiles today and pins them. The test
project reports nullable warning CS8714 on the two `string?`-key calls until this task removes `notnull`; warnings
are not errors in the test project.)

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedGroupingOperatorTests"`
Expected: `Failed: 5, Passed: 1` — `…NullKey_FormsItsOwnGroup` (`InvalidOperationException` "Key selector returned
null …"), `…AsyncNullKey_FormsItsOwnGroup` (`ArgumentNullException` from the dictionary), `…Groupings_AreReadOnlyLists`
and `…ResultSelector_ReceivesAReadOnlyList` (Actual `InvalidCastException` / no exception: the private record is
not an `IList<T>` and the selector gets a mutable `List<T>`), `…ReportsParamNameSource` (Actual `"keySelector"`).
Passing: `…BindsWithBclParameterNames`.

- [ ] **Step 3: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/GroupingExtensions.cs`
delete:
  - `GroupBy<TSource, TKey>(… source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)` (Grp:56)
  - `GroupBy<TSource, TKey, TElement>(… source, Func<TSource, TKey> keySelector, Func<TSource, TElement> elementSelector, IEqualityComparer<TKey>? comparer)` (Grp:125)
  - `GroupBy<TSource, TKey, TResult>(… source, Func<TSource, TKey> keySelector, Func<TKey, IEnumerable<TSource>, TResult> resultSelector, IEqualityComparer<TKey>? comparer)` (Grp:199)
  - `GroupBy<TSource, TKey, TElement, TResult>(… keySelector, elementSelector, resultSelector, IEqualityComparer<TKey>? comparer = null)` (Grp:259)
  - `GroupBy<TSource, TKey>(… Func<TSource, CancellationToken, ValueTask<TKey>> keySelector, IEqualityComparer<TKey>? comparer = null)` (Grp:287)
  - `GroupBy<TSource, TKey, TElement>(… async keySelector, async elementSelector, comparer = null)` (Grp:312)
  - `GroupBy<TSource, TKey, TResult>(… async keySelector, async resultSelector, comparer = null)` (Grp:352)
  - `GroupBy<TSource, TKey, TElement, TResult>(… async keySelector, async elementSelector, async resultSelector, comparer = null)` (Grp:382)
  - the private helper `BuildGroupsAsync<TSource, TKey, TElement>` with its doc (Grp:412-440)
  - the `#region BCL parity: element+result GroupBy and asynchronous selectors` / its `#endregion`
  - the `/// Represents a collection of objects that have a common key.` doc and
    `private sealed record Grouping<TKey, TElement>(TKey Key, IReadOnlyList<TElement> Elements) : IGrouping<TKey, TElement>` (Grp:444-453)
  - `using System.Collections;` and `using System.Runtime.CompilerServices;`

  Keep the three EXTRA overloads (Grp:40, :105, :179) unchanged; also delete the `#region GroupBy` / `#endregion`
  pair around them (the file then has no region).
  Check: `grep -nE "Grouping<|BuildGroupsAsync|#region" System.AsyncPaged/System.Linq/GroupingExtensions.cs` → no
  output; `grep -c "public static" …/GroupingExtensions.cs` → `4`.

- [ ] **Step 4: Regenerate** (Conventions). Expected: `Passed!`; `?? …/Generated/GroupingExtensions.PagedOperators.g.cs`
(count → `8`, no `where TKey : notnull` in the file).

- [ ] **Step 5: Green check** (Conventions).

- [ ] **Step 6: Docs** — repo scan with `<OPS>` = `GroupBy`: no match with a paged receiver → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `GroupBy`: `null` keys form a group; groupings are the BCL's read-only groupings

| | Before | After |
|---|---|---|
| key selector returning `null` (sync) | `InvalidOperationException("Key selector returned null …")` | the `null` key forms its own group |
| key selector returning `null` (async overloads) | `ArgumentNullException` (`key`) | the `null` key forms its own group |
| grouping objects | a private `record` (value equality over key and list reference), not an `IList<T>` | the BCL grouping: reference equality, implements a read-only `IList<T>` (mutation throws `NotSupportedException`) |
| `resultSelector` input | a mutable `List<TSource>` | the read-only grouping |
| both `source` and `keySelector` null (`GroupBy(keySelector, elementSelector, resultSelector)`) | `ParamName == "keySelector"` | `"source"` |
| `where TKey : notnull` on the 8 comparer/async overloads | present | removed (the three one-selector overloads keep it for now) |

**Why.** The eight overloads are generated from `System.Linq.AsyncEnumerable`; the three shorter overloads forward to
them, so every paged `GroupBy` behaves like the BCL.

**Migration.** Code catching the exceptions to detect a `null` key must test for the `null` group instead. Code
that mutated the list handed to `resultSelector`, or compared groupings by value, must copy the elements
(`items.ToList()`) first.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `GroupBy` (8 overloads) is generated from `System.Linq.AsyncEnumerable`: a `null` key forms its
  own group instead of throwing, groupings are the BCL's read-only groupings, and `where TKey : notnull` is gone.
  See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedGroupingOperatorTests.cs System.AsyncPaged/System.Linq/GroupingExtensions.cs System.AsyncPaged/System.Linq/Generated/GroupingExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged GroupBy overloads

Null keys form a group and groupings are the BCL's read-only groupings. Pinned by
AlignedGroupingOperatorTests (B15, B18, B22).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 21: Join / GroupJoin (3.1 #28–31, B13, B16, B18, B21)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedJoinOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/JoinExtensions.cs` (delete 4 overloads)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/JoinExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit` (Task 15).
- Produces: generated `Join<TOuter, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TOuter> outer, …,
  IEqualityComparer<TKey>? comparer = null)` ×2 and `GroupJoin` ×2. The two EXTRA five-argument overloads
  (Join:45, Join:143) forward positionally to them.

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedJoinOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of Join and GroupJoin on a paged sequence (3.1 #28–31,
/// B13, B16, B18 and B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedJoinOperatorTests
{
    [Fact]
    public async Task Aligned_Join_PullsOuterBeforeEnumeratingInner()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1, 2);
        IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1, 2 });

        Assert.Equal([2, 4], await outer.Join(inner, o => o, i => i, (o, i) => o + i, comparer: null).ToListAsync());
        Assert.Equal(["O.start", "O.next", "I.start"], log.Take(3));
    }

    [Fact]
    public async Task Aligned_Join_EmptyOuter_NeverStartsInner()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> outer = TracedPaged<int>(log, "O");
        IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1 });

        Assert.Empty(await outer.Join(inner, o => o, i => i, (o, i) => o + i, comparer: null).ToListAsync());
        Assert.Empty(await outer.GroupJoin(inner, o => o, i => i, (o, items) => o, comparer: null).ToListAsync());
        Assert.Empty(await outer.Join(
            inner,
            (int o, CancellationToken _) => ValueTask.FromResult(o),
            (int i, CancellationToken _) => ValueTask.FromResult(i),
            (int o, int i, CancellationToken _) => ValueTask.FromResult(o + i)).ToListAsync());
        Assert.DoesNotContain("I.start", log);
    }

    [Fact]
    public async Task Aligned_Join_NullKeys_NeverMatch()
    {
        IAsyncPagedEnumerable<string?> outer = Paged<string?>("a", null);
        IAsyncEnumerable<string?> inner = new[] { "a", null }.ToAsyncEnumerable();

        List<string> joined = await outer.Join(inner, o => o, i => i, (o, i) => $"{o}-{i}", comparer: null).ToListAsync();
        List<string> joinedAsync = await outer.Join(
            inner,
            (string? o, CancellationToken _) => ValueTask.FromResult(o),
            (string? i, CancellationToken _) => ValueTask.FromResult(i),
            (string? o, string? i, CancellationToken _) => ValueTask.FromResult($"{o}-{i}")).ToListAsync();

        Assert.Equal(["a-a"], joined);
        Assert.Equal(["a-a"], joinedAsync);
    }

    [Fact]
    public async Task Aligned_GroupJoin_NullOuterKey_GetsAnEmptyGroup()
    {
        IAsyncPagedEnumerable<string?> outer = Paged<string?>("a", null);
        IAsyncEnumerable<string?> inner = new[] { "a", null }.ToAsyncEnumerable();

        List<int> counts = await outer.GroupJoin(inner, o => o, i => i, (o, items) => items.Count(), comparer: null).ToListAsync();

        Assert.Equal([1, 0], counts);
    }

    [Fact]
    public async Task Aligned_GroupJoin_ResultSelector_ReceivesAReadOnlyCollection()
    {
        IAsyncPagedEnumerable<int> outer = Paged(1);
        IAsyncEnumerable<int> inner = new[] { 1, 1 }.ToAsyncEnumerable();
        IEnumerable<int>? received = null;

        _ = await outer.GroupJoin(inner, o => o, i => i, (o, items) => received = items, comparer: null).ToListAsync();

        Assert.Equal([1, 1], received);
        _ = Assert.Throws<NotSupportedException>(() => ((ICollection<int>)received!).Add(2));
    }

    [Fact]
    public void Aligned_Join_NullOuter_ReportsParamNameOuter()
    {
        IAsyncPagedEnumerable<int> outer = null!;
        IAsyncEnumerable<int> inner = new[] { 1 }.ToAsyncEnumerable();

        Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
            () => outer.Join(inner, o => o, i => i, (o, i) => o, comparer: null)).ParamName);
        Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
            () => outer.GroupJoin(inner, o => o, i => i, (o, items) => o, comparer: null)).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedJoinOperatorTests"`
Expected: `Failed: 6` — trace (Actual `["I.start", "I.next", "I.next"]`), empty outer (`"I.start"` found), null keys
and null outer key (`InvalidOperationException` / `ArgumentNullException` thrown), read-only collection (no
`NotSupportedException`: a `List<T>` accepts `Add`), ParamName (Actual `"source"`).

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_Join_BindsWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> outer = Paged(1, 2);
        IAsyncEnumerable<int> inner = new[] { 2 }.ToAsyncEnumerable();

        IAsyncPagedEnumerable<int> joined = JoinExtensions.Join(
            outer: outer,
            inner: inner,
            outerKeySelector: o => o,
            innerKeySelector: i => i,
            resultSelector: (o, i) => o * i,
            comparer: null);
        IAsyncPagedEnumerable<int> groupJoined = JoinExtensions.GroupJoin(
            outer: outer,
            inner: inner,
            outerKeySelector: o => o,
            innerKeySelector: i => i,
            resultSelector: (o, items) => items.Count(),
            comparer: null);

        Assert.Equal([4], await joined.ToListAsync());
        Assert.Equal([0, 1], await groupJoined.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL — `CS1739: The best overload for 'Join' does not have a parameter named 'outer'` and the same for
`'GroupJoin'`.

- [ ] **Step 4: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/JoinExtensions.cs` delete:
  - `Join<TSource, TInner, TKey, TResult>(… source, IAsyncEnumerable<TInner> inner, Func<TSource, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<TSource, TInner, TResult> resultSelector, IEqualityComparer<TKey>? comparer)` (Join:70)
  - `GroupJoin<TSource, TInner, TKey, TResult>(… same selectors …, Func<TSource, IEnumerable<TInner>, TResult> resultSelector, IEqualityComparer<TKey>? comparer)` (Join:168)
  - `Join<TSource, TInner, TKey, TResult>(… Func<TSource, CancellationToken, ValueTask<TKey>> outerKeySelector, …, IEqualityComparer<TKey>? comparer = null)` (Join:236)
  - `GroupJoin<TSource, TInner, TKey, TResult>(… async selectors …, IEqualityComparer<TKey>? comparer = null)` (Join:302)
  - the `#region BCL parity: asynchronous Join and GroupJoin` / `#endregion` pair
  - `using System.Runtime.CompilerServices;`

  Keep the EXTRA `Join` (Join:45) and `GroupJoin` (Join:143) and the `#region Join` / `#region GroupJoin` pairs
  around them.
  Check: `grep -c "public static" System.AsyncPaged/System.Linq/JoinExtensions.cs` → `3`.

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`; `?? …/Generated/JoinExtensions.PagedOperators.g.cs`
(count → `4`; receivers named `outer`, type parameter `TOuter`).

- [ ] **Step 6: Green check** (Conventions).

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `Join|GroupJoin`: no match with a paged receiver → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `Join`, `GroupJoin`: BCL names; `outer` is pulled first; `null` keys never match

| | Before | After |
|---|---|---|
| receiver / type parameter | `source`, `TSource` | `outer`, `TOuter` |
| `comparer` (sync overloads) | required | `= null` |
| `where TKey : notnull` (4 overloads) | present | removed |
| enumeration order | `inner` enumerated completely before the first `outer` element | the first `outer` element is pulled first; an empty `outer` never enumerates `inner` |
| `null` keys | `InvalidOperationException` (sync) / `ArgumentNullException` (async) | never match: `Join` skips the element, `GroupJoin` passes an empty group |
| `GroupJoin` `resultSelector` input | a mutable `List<TInner>` | the BCL grouping (read-only; `Add` throws `NotSupportedException`) |
| `ArgumentNullException.ParamName` for the receiver | `source` | `outer` |

The five-argument `Join`/`GroupJoin` overloads keep their signatures and forward to these.

**Why.** Generated from `System.Linq.AsyncEnumerable`: same results, same side-effect order and same null-key
semantics as the BCL (fewer queries when `outer` is empty).

**Migration.** Binary compatible. A named receiver `source:` becomes `outer:`. Code relying on the exception for a
`null` key must filter or test for it explicitly; code mutating the `GroupJoin` inner list must copy it.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `Join` and `GroupJoin` (4 overloads) are generated from `System.Linq.AsyncEnumerable`: receiver
  `outer`, optional comparer, `outer` enumerated first, `null` keys never match. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedJoinOperatorTests.cs System.AsyncPaged/System.Linq/JoinExtensions.cs System.AsyncPaged/System.Linq/Generated/JoinExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged Join and GroupJoin overloads

BCL names, enumeration order and null-key semantics. Pinned by AlignedJoinOperatorTests
(B13, B16, B18, B21).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 22: LeftJoin / RightJoin (3.1 #32–35, B13, B14, B16, B21)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedOuterJoinOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/OuterJoinExtensions.cs` (delete all 4 overloads and both `BuildLookupAsync`)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/OuterJoinExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit` (Task 15).
- Produces: generated `LeftJoin`/`RightJoin<TOuter, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TOuter> outer,
  IAsyncEnumerable<TInner> inner, …, IEqualityComparer<TKey>? comparer = null)` ×2 each (result selector
  `Func<TOuter, TInner?, …>` / `Func<TOuter?, TInner, …>` as in the BCL).

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedOuterJoinOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of LeftJoin and RightJoin on a paged sequence (3.1 #32–35,
/// B13, B14, B16 and B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedOuterJoinOperatorTests
{
    [Fact]
    public async Task Aligned_LeftJoin_PullsOuterBeforeEnumeratingInner()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1, 2);
        IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1 });

        Assert.Equal(["1-1", "2-0"], await outer.LeftJoin(inner, o => o, i => i, (o, i) => $"{o}-{i}").ToListAsync());
        Assert.Equal(["O.start", "O.next", "I.start"], log.Take(3));
    }

    [Fact]
    public async Task Aligned_LeftJoin_EmptyOuter_NeverStartsInner()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> outer = TracedPaged<int>(log, "O");
        IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1 });

        Assert.Empty(await outer.LeftJoin(inner, o => o, i => i, (o, i) => o).ToListAsync());
        Assert.DoesNotContain("I.start", log);
    }

    [Fact]
    public async Task Aligned_RightJoin_PullsInnerBeforeEnumeratingOuter()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1);
        IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1, 2 });

        Assert.Equal(["1-1", "0-2"], await outer.RightJoin(inner, o => o, i => i, (o, i) => $"{o}-{i}").ToListAsync());
        Assert.Equal(["I.start", "I.next", "O.start"], log.Take(3));
    }

    [Fact]
    public async Task Aligned_RightJoin_EmptyInner_NeverStartsOuter()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1);
        IAsyncEnumerable<int> inner = Traced(log, "I", Array.Empty<int>());

        Assert.Empty(await outer.RightJoin(inner, o => o, i => i, (o, i) => i).ToListAsync());
        Assert.DoesNotContain("O.start", log);
    }

    [Fact]
    public async Task Aligned_OuterJoins_NullKeys_NeverMatch()
    {
        IAsyncPagedEnumerable<string?> outer = Paged<string?>("a", null);
        IAsyncEnumerable<string?> inner = new[] { "a", null }.ToAsyncEnumerable();

        List<string> left = await outer.LeftJoin(inner, o => o, i => i, (o, i) => $"{o ?? "_"}-{i ?? "_"}").ToListAsync();
        List<string> right = await outer.RightJoin(inner, o => o, i => i, (o, i) => $"{o ?? "_"}-{i ?? "_"}").ToListAsync();

        Assert.Equal(["a-a", "_-_"], left);
        Assert.Equal(["a-a", "_-_"], right);
    }

    [Fact]
    public void Aligned_OuterJoins_NullOuter_ReportsParamNameOuter()
    {
        IAsyncPagedEnumerable<int> outer = null!;
        IAsyncEnumerable<int> inner = new[] { 1 }.ToAsyncEnumerable();

        Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
            () => outer.LeftJoin(inner, o => o, i => i, (o, i) => o)).ParamName);
        Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
            () => outer.RightJoin(inner, o => o, i => i, (o, i) => i)).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedOuterJoinOperatorTests"`
Expected: `Failed: 6` — LeftJoin trace (Actual `["I.start", "I.next", "I.end"]`), RightJoin trace (Actual
`["O.start", "O.next", "O.end"]`), both "never starts" tests, null keys (exception thrown), ParamName (Actual
`"source"`).

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_OuterJoins_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> outer = Paged(1, 2);
        IAsyncEnumerable<int> inner = new[] { 2 }.ToAsyncEnumerable();

        IAsyncPagedEnumerable<int> left = OuterJoinExtensions.LeftJoin(
            outer: outer,
            inner: inner,
            outerKeySelector: o => o,
            innerKeySelector: i => i,
            resultSelector: (o, i) => o * i,
            comparer: null);
        IAsyncPagedEnumerable<int> right = OuterJoinExtensions.RightJoin(
            outer: outer,
            inner: inner,
            outerKeySelector: o => o,
            innerKeySelector: i => i,
            resultSelector: (o, i) => o * i,
            comparer: null);

        Assert.Equal([0, 4], await left.ToListAsync());
        Assert.Equal([4], await right.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL — `CS1739 … 'LeftJoin' does not have a parameter named 'outer'` and the same for `'RightJoin'`.

- [ ] **Step 4: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/OuterJoinExtensions.cs`
delete everything between the class's opening `{` and its closing `}`: `LeftJoin` (OJ:54, OJ:221), `RightJoin`
(OJ:125, OJ:282), both `private static async ValueTask<Dictionary<TKey, List<TElement>>> BuildLookupAsync<TElement, TKey>(`
helpers (OJ:178, OJ:331) with their docs, and every `#region`/`#endregion` line; delete
`using System.Runtime.CompilerServices;`. The class keeps its XML summary/remarks, `[OwnsPagedOperators(...)]` and
an empty body.
Check: `grep -c "public static\|private static" System.AsyncPaged/System.Linq/OuterJoinExtensions.cs` → `1`.

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`;
`?? …/Generated/OuterJoinExtensions.PagedOperators.g.cs` (count → `4`).

- [ ] **Step 6: Green check** (Conventions).

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `LeftJoin|RightJoin`: no match → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `LeftJoin`, `RightJoin`: BCL names, enumeration order and `null` keys

| | Before | After |
|---|---|---|
| receiver / type parameter | `source`, `TSource` | `outer`, `TOuter` |
| `where TKey : notnull` | present | removed |
| `LeftJoin` enumeration order | `inner` enumerated completely before the first `outer` element | the first `outer` element is pulled first; an empty `outer` never enumerates `inner` |
| `RightJoin` enumeration order | `outer` (the paged receiver) enumerated completely before the first `inner` element | the first `inner` element is pulled first; an empty `inner` never enumerates `outer` |
| `null` keys | throw | never match: `LeftJoin` yields `(outer, default)`, `RightJoin` yields `(default, inner)` |
| `ArgumentNullException.ParamName` for the receiver | `source` | `outer` |

**Why.** Generated from `System.Linq.AsyncEnumerable`, so a paged outer join returns the same rows, in the same
side-effect order, as the BCL.

**Migration.** Binary compatible. A named receiver `source:` becomes `outer:`. Code relying on the exception for a
`null` key must handle the unmatched row instead.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `LeftJoin` and `RightJoin` are generated from `System.Linq.AsyncEnumerable`: receiver `outer`,
  BCL enumeration order, `null` keys never match. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedOuterJoinOperatorTests.cs System.AsyncPaged/System.Linq/OuterJoinExtensions.cs System.AsyncPaged/System.Linq/Generated/OuterJoinExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged LeftJoin and RightJoin overloads

BCL names, enumeration order and null-key rows. Pinned by AlignedOuterJoinOperatorTests
(B13, B14, B16, B21).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 23: CountBy / AggregateBy / Index / Shuffle (3.1 #1–4, #6–7, B17, B21, B22)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedAggregationOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/AggregationExtensions.cs` (delete all 8 overloads)
- Create (generated): `System.AsyncPaged/System.Linq/Generated/AggregationExtensions.PagedOperators.g.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `AlignedOperatorTestKit.Paged` (Task 15).
- Produces: generated `CountBy` ×2, `AggregateBy` ×4 (parameter `keyComparer`, `where TKey : notnull` as in the
  BCL), `Index`, `Shuffle`.

- [ ] **Step 1: Write the pinning tests** — create `System.AsyncPaged.Tests/AlignedAggregationOperatorTests.cs`
(Apache header, then):

```csharp
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of CountBy, AggregateBy, Index and Shuffle on a paged
/// sequence (3.1 #1–4, #6–7, B17, B21 and B22 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedAggregationOperatorTests
{
    [Fact]
    public async Task Aligned_AggregateBy_NullKey_ThrowsArgumentNullExceptionForKey()
    {
        IAsyncPagedEnumerable<string?> source = Paged<string?>("a", null);

        ArgumentNullException withSeed = await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await source.AggregateBy(s => s, 0, (count, s) => count + 1).ToListAsync());
        ArgumentNullException withSeedSelector = await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await source.AggregateBy(s => s, key => 0, (count, s) => count + 1).ToListAsync());

        Assert.Equal("key", withSeed.ParamName);
        Assert.Equal("key", withSeedSelector.ParamName);
    }

    [Fact]
    public void Aligned_AggregationOperators_NullSourceAndKeySelector_ReportParamNameSource()
    {
        IAsyncPagedEnumerable<int> source = null!;
        Func<int, int> keySelector = null!;

        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.CountBy(keySelector)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.AggregateBy(keySelector, 0, (a, x) => a)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.AggregateBy(keySelector, k => 0, (a, x) => a)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Index()).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Shuffle()).ParamName);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedAggregationOperatorTests"`
Expected: `Failed: 2` — null key (Expected `ArgumentNullException`, Actual `InvalidOperationException`) and ParamName
(Expected `"source"`, Actual `"keySelector"`).

- [ ] **Step 3: Add the named-argument test** — insert before the final `}` of the class:

```csharp

    [Fact]
    public async Task Aligned_AggregationOperators_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        IAsyncPagedEnumerable<KeyValuePair<int, int>> counted = source.CountBy(keySelector: x => x % 2, keyComparer: null);
        IAsyncPagedEnumerable<KeyValuePair<int, int>> countedAsync = source.CountBy(
            keySelector: (int x, CancellationToken _) => ValueTask.FromResult(x % 2),
            keyComparer: null);
        IAsyncPagedEnumerable<KeyValuePair<int, int>> summed = source.AggregateBy(
            keySelector: x => x % 2,
            seed: 0,
            func: (sum, x) => sum + x,
            keyComparer: null);
        IAsyncPagedEnumerable<KeyValuePair<int, int>> summedAsync = source.AggregateBy(
            keySelector: (int x, CancellationToken _) => ValueTask.FromResult(x % 2),
            seedSelector: (int key, CancellationToken _) => ValueTask.FromResult(0),
            func: (int sum, int x, CancellationToken _) => ValueTask.FromResult(sum + x),
            keyComparer: null);

        Assert.Equal([new(1, 2), new(0, 1)], await counted.ToListAsync());
        Assert.Equal([new(1, 2), new(0, 1)], await countedAsync.ToListAsync());
        Assert.Equal([new(1, 4), new(0, 2)], await summed.ToListAsync());
        Assert.Equal([new(1, 4), new(0, 2)], await summedAsync.ToListAsync());
    }
```

Run: `dotnet build System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false`
Expected: FAIL — four `CS0266` (`IAsyncEnumerable<KeyValuePair<int, int>>` → `IAsyncPagedEnumerable<…>`) on the
`counted`, `countedAsync`, `summed`, `summedAsync` lines (`keyComparer:` exists only on the BCL overloads).

- [ ] **Step 4: Delete the hand-written overloads** — in `System.AsyncPaged/System.Linq/AggregationExtensions.cs`
delete everything between the class's opening `{` and closing `}`: `CountBy` (Agg:50, Agg:71), `AggregateBy`
(Agg:120, :146, :280, :306), `Index` (Agg:196), `Shuffle` (Agg:234) and every `#region`/`#endregion` line; delete
`using System.Runtime.CompilerServices;` and `using System.Diagnostics.CodeAnalysis;` (only the deleted members
used them). The class keeps its XML summary/remarks, `[OwnsPagedOperators(...)]` and an empty body.
Check: `grep -c "public static" System.AsyncPaged/System.Linq/AggregationExtensions.cs` → `1`.

- [ ] **Step 5: Regenerate** (Conventions). Expected: `Passed!`;
`?? …/Generated/AggregationExtensions.PagedOperators.g.cs` (count → `8`; `CountBy`/`AggregateBy` carry
`where TKey : notnull` and `keyComparer = null`, copied from the BCL).

- [ ] **Step 6: Green check** (Conventions).

- [ ] **Step 7: Docs** — repo scan with `<OPS>` = `CountBy|AggregateBy|Index|Shuffle`: no match → no row.

Append to `BREAKING-CHANGES.md` (above `## 10.0.15`):

```markdown
### Paged `CountBy`, `AggregateBy`: parameter `comparer` renamed `keyComparer`; `null` key exception type

| | Before | After |
|---|---|---|
| `CountBy` ×2, `AggregateBy` ×4 comparer parameter | `comparer` | `keyComparer` |
| sync `AggregateBy` with a key selector returning `null` | `InvalidOperationException` | `ArgumentNullException` (`ParamName == "key"`), as the async overloads already did |
| both `source` and `keySelector` null (sync `CountBy`, `AggregateBy`) | `ParamName == "keySelector"` | `"source"` |

`Index` and `Shuffle` are unchanged (now generated).

**Why.** Generated from `System.Linq.AsyncEnumerable`: `keyComparer:` binds the paged overload instead of degrading
the call to the BCL, and the exceptions match the BCL.

**Migration.** Binary compatible. Replace the named argument `comparer:` with `keyComparer:` on `CountBy` and
`AggregateBy`; catch `ArgumentNullException` instead of `InvalidOperationException` for a `null` key.
```

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `CountBy`, `AggregateBy`, `Index` and `Shuffle` are generated from
  `System.Linq.AsyncEnumerable`: the comparer parameter is `keyComparer`, a `null` key in sync `AggregateBy`
  throws `ArgumentNullException`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedAggregationOperatorTests.cs System.AsyncPaged/System.Linq/AggregationExtensions.cs System.AsyncPaged/System.Linq/Generated/AggregationExtensions.PagedOperators.g.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged CountBy, AggregateBy, Index and Shuffle

The comparer parameter takes the BCL name keyComparer and a null key throws the BCL exception.
Pinned by AlignedAggregationOperatorTests (B17, B21, B22).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Task 24: Order / OrderDescending / OrderBy / OrderByDescending / Reverse; ThenBy `comparer = null` (B6–B11, 3.4)

**Files:**
- Create: `System.AsyncPaged.Tests/AlignedOrderingOperatorTests.cs`
- Modify: `System.AsyncPaged/System.Linq/OrderingExtensions.cs` (delete 5 overloads; `= null` on 2)
- Modify (generated): `System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs`
- Modify: `CHANGELOG.md` (B6–B11 are documented in `BREAKING-CHANGES.md` by Task 9; the AotProbe
  pending-adjustment row was added by Task 9)

**Interfaces:**
- Consumes: the rebased `OrderedAsyncPagedEnumerable<T>` and `PagedOperators.WrapOrdered` (Lot 3a),
  `AlignedOperatorTestKit.Paged` (Task 15).
- Produces: generated `Order<T>(this IAsyncPagedEnumerable<T> source, IComparer<T>? comparer = null)`,
  `OrderDescending<T>(…)`, `OrderBy<TSource, TKey>(… Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null)`,
  `OrderByDescending<TSource, TKey>(…)`, `Reverse<TSource>` (plus the two async `OrderBy`/`OrderByDescending`
  already generated): 7 methods. Hand-written and kept: the 6 EXTRA (`OrderBy(k)`, `OrderByDescending(k)`,
  `Order()`, `OrderDescending()`, `ThenBy(k)`, `ThenByDescending(k)`), `ThenBy`/`ThenByDescending(keySelector,
  IComparer<TKey>? comparer = null)` and the two async `ThenBy`/`ThenByDescending` from Lot 3a.

The ordering behaviour changes B6–B11 happened when Lot 3a rebased `OrderedAsyncPagedEnumerable<T>` on the BCL
ordered sequence (the hand-written `OrderBy(keySelector, comparer)` then already called
`AsyncEnumerable.OrderBy`). This task pins them (they pass already) and RED-tests what it changes itself: the
`comparer = null` default of the sync `ThenBy`/`ThenByDescending` and the BCL type-parameter name `T` of
`Order`/`OrderDescending`.

- [ ] **Step 1: Write the tests** — create `System.AsyncPaged.Tests/AlignedOrderingOperatorTests.cs` (Apache header,
then):

```csharp
using System.Reflection;
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of Order, OrderDescending, OrderBy, OrderByDescending,
/// ThenBy, ThenByDescending and Reverse on a paged sequence (3.4, 3.7, B6–B11 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedOrderingOperatorTests
{
    [Fact]
    public async Task Aligned_OrderBy_KeySelectorRunsOncePerElement()
    {
        IAsyncPagedEnumerable<int> source = Paged(5, 3, 6, 1, 4, 2);
        int calls = 0;

        List<int> sorted = await source.OrderBy(x => { calls++; return x; }, comparer: null).ToListAsync();

        Assert.Equal([1, 2, 3, 4, 5, 6], sorted);
        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task Aligned_OrderByDescending_KeySelectorRunsOncePerElement()
    {
        IAsyncPagedEnumerable<int> source = Paged(5, 3, 6, 1, 4, 2);
        int calls = 0;

        List<int> sorted = await source.OrderByDescending(x => { calls++; return x; }, comparer: null).ToListAsync();

        Assert.Equal([6, 5, 4, 3, 2, 1], sorted);
        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task Aligned_ThenBy_SecondaryKeyRunsForEveryElement()
    {
        IAsyncPagedEnumerable<int> source = Paged(3, 1, 2);
        int ascending = 0;
        int descending = 0;

        _ = await source.OrderBy(x => x).ThenBy(x => { ascending++; return x; }, comparer: null).ToListAsync();
        _ = await source.OrderBy(x => x).ThenByDescending(x => { descending++; return x; }, comparer: null).ToListAsync();

        Assert.Equal(3, ascending);
        Assert.Equal(3, descending);
    }

    [Fact]
    public async Task Aligned_Order_SortsWithTheComparer()
    {
        IAsyncPagedEnumerable<string> source = Paged("b", "A", "c");

        Assert.Equal(["A", "b", "c"], await source.Order(StringComparer.OrdinalIgnoreCase).ToListAsync());
        Assert.Equal(["c", "b", "A"], await source.OrderDescending(StringComparer.OrdinalIgnoreCase).ToListAsync());
    }

    [Fact]
    public void Aligned_ThenBy_ComparerDefaultsToNull()
    {
        foreach (string name in new[] { nameof(OrderingExtensions.ThenBy), nameof(OrderingExtensions.ThenByDescending) })
        {
            MethodInfo method = typeof(OrderingExtensions).GetMethods().Single(m =>
                m.Name == name
                && m.GetParameters().Length == 3
                && m.GetParameters()[1].ParameterType.GetGenericTypeDefinition() == typeof(Func<,>));
            ParameterInfo comparer = method.GetParameters()[2];

            Assert.Equal("comparer", comparer.Name);
            Assert.True(comparer.HasDefaultValue);
            Assert.Null(comparer.DefaultValue);
        }
    }

    [Fact]
    public void Aligned_Order_UsesTheBclTypeParameterName()
    {
        foreach (string name in new[] { nameof(OrderingExtensions.Order), nameof(OrderingExtensions.OrderDescending) })
        {
            MethodInfo method = typeof(OrderingExtensions).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == 2);

            Assert.Equal("T", method.GetGenericArguments()[0].Name);
        }
    }

    [Fact]
    public async Task Aligned_Ordering_BindsWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(2, 3, 1);

        IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy(keySelector: x => x % 2, comparer: null);
        IOrderedAsyncPagedEnumerable<int> thenBy = ordered.ThenBy(keySelector: x => x, comparer: null);
        IOrderedAsyncPagedEnumerable<int> order = source.Order(comparer: null);
        IOrderedAsyncPagedEnumerable<int> orderDescending = source.OrderDescending(comparer: null);
        IAsyncPagedEnumerable<int> reversed = source.Reverse();

        Assert.Equal([2, 1, 3], await thenBy.ToListAsync());
        Assert.Equal([1, 2, 3], await order.ToListAsync());
        Assert.Equal([3, 2, 1], await orderDescending.ToListAsync());
        Assert.Equal([1, 3, 2], await reversed.ToListAsync());
    }
}
```

- [ ] **Step 2: Run to verify the signature tests fail**

Run: `dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~AlignedOrderingOperatorTests"`
Expected: `Failed: 2, Passed: 5` — `Aligned_ThenBy_ComparerDefaultsToNull` (`Assert.True()` on `HasDefaultValue`,
Actual `False`) and `Aligned_Order_UsesTheBclTypeParameterName` (Expected `"T"`, Actual `"TSource"`). The five
behaviour/binding tests pass: B6–B11 already hold since the Lot 3a rebase (if one of them fails, Lot 3a did not
route `OrderBy`/`CreateOrderedEnumerable` through the BCL — fix that first, it is not part of this task).

- [ ] **Step 3: Implement** — in `System.AsyncPaged/System.Linq/OrderingExtensions.cs`:

  Delete:
  - `public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)` (Ord:52)
  - `public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)` (Ord:84)
  - `public static IOrderedAsyncPagedEnumerable<TSource> Order<TSource>(this IAsyncPagedEnumerable<TSource> source, IComparer<TSource>? comparer) =>` (Ord:116)
  - `public static IOrderedAsyncPagedEnumerable<TSource> OrderDescending<TSource>(this IAsyncPagedEnumerable<TSource> source, IComparer<TSource>? comparer) =>` (Ord:137)
  - `public static IAsyncPagedEnumerable<TSource> Reverse<TSource>(this IAsyncPagedEnumerable<TSource> source)` (Ord:221)
    together with its `#region Reverse` / `#endregion` pair
  - `using System.Runtime.CompilerServices;` if `grep -c "EnumeratorCancellation" System.AsyncPaged/System.Linq/OrderingExtensions.cs` prints `0` after the deletions.

  In the two kept sync overloads (Ord:166 and Ord:196) replace the parameter list ending
  ```csharp
  Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
  ```
  with
  ```csharp
  Func<TSource, TKey> keySelector, IComparer<TKey>? comparer = null)
  ```
  (signatures `ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, …)` and
  `ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, …)`; bodies unchanged). The
  EXTRA overloads keep their bodies: `source.OrderBy(keySelector, comparer: null)`, `source.Order(comparer: null)`
  etc. bind the generated overloads, `source.ThenBy(keySelector, comparer: null)` binds the hand-written one.
  Check: `grep -c "public static" System.AsyncPaged/System.Linq/OrderingExtensions.cs` → `11` (class + 6 EXTRA + 2
  sync ThenBy + 2 async ThenBy).

- [ ] **Step 4: Regenerate** (Conventions). Expected: `Passed!`; ` M …/Generated/OrderingExtensions.PagedOperators.g.cs`
(count → `7`: `Order<T>`, `OrderBy` ×2, `OrderByDescending` ×2, `OrderDescending<T>`, `Reverse`). Total over the
folder: `grep -c $'^\tpublic static ' System.AsyncPaged/System.Linq/Generated/*.g.cs` sums to **89** (10 files).

- [ ] **Step 5: Green check** (Conventions). Also run the DoD item 7 check:
  `grep -rn "static partial class" System.AsyncPaged/System.Linq/Generated | wc -l` → `10`.

- [ ] **Step 6: Docs**

Repo scan with `<OPS>` = `Order|OrderDescending|OrderBy|OrderByDescending|ThenBy|ThenByDescending|Reverse`:
`AotProbe/Program.cs:167-168` (`OrderByDescending`, `ThenBy` on a paged receiver), part of the chain already recorded
by Task 9. Check only — do not add a row:
`grep -c "AotProbe/Program.cs:164-169" docs/superpowers/pending-adjustments.md` → `1`.

BREAKING-CHANGES: nothing to add. The key-evaluation change B6–B11 is documented once, by Task 9 (entry "Paged
ordering evaluates keys like `System.Linq.AsyncEnumerable` …"); the tests of Step 1 only re-assert it. Of B10 only
"the secondary key runs for every element" is pinned (call count = n): on .NET 10.0.x a secondary key that throws on
elements whose primary keys never tie does not reliably throw for small inputs, so no document may promise an
exception. Check: `grep -c "Paged ordering evaluates keys like" BREAKING-CHANGES.md` → `1`.

Append to `CHANGELOG.md`:

```markdown
- **Changed** paged `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending` (sync) and `Reverse` are generated
  from `System.Linq.AsyncEnumerable`; `Order`/`OrderDescending` use the BCL type-parameter name `T`, and the sync
  `ThenBy`/`ThenByDescending(keySelector, comparer)` take `comparer = null`. The paged LINQ surface now mirrors all
  93 BCL overloads: 89 generated into `System.Linq/Generated/`, the 4 `ThenBy`/`ThenByDescending` hand-written.
```

- [ ] **Step 7: Commit**

```bash
git add System.AsyncPaged.Tests/AlignedOrderingOperatorTests.cs System.AsyncPaged/System.Linq/OrderingExtensions.cs System.AsyncPaged/System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Generate the paged Order, OrderBy family and Reverse

The sync ThenBy overloads take comparer = null; the ordering keys follow the BCL. Pinned by
AlignedOrderingOperatorTests (B6-B11).

Co-Authored-By: <implementer's own model name> <noreply@anthropic.com>
EOF
)"
git status --porcelain
```

---

### Notes for the plan assembler

**Names produced (exact spelling) and consumed by later sections**
- Test helper `System.AsyncPaged.Tests/AlignedOperatorTestKit.cs`: `internal static class AlignedOperatorTestKit`
  (namespace `System.AsyncPaged.Tests`) with `Traced<T>(List<string> log, string name, IEnumerable<T> items,
  CancellationToken cancellationToken = default)`, `TracedPaged<T>(List<string> log, string name, params T[] items)`,
  `Paged<T>(params T[] items)`, extension `Occurrences(this List<string> log, string entry)`. Log entries:
  `"{name}.start"`, `"{name}.next"`, `"{name}.end"`, `"{name}.dispose"`. A later section (EXTRA forwarders, Lot 5)
  can reuse it.
- Test classes: `AlignedPaginationOperatorTests`, `AlignedFilterProjectionOperatorTests`,
  `AlignedSelectManyOperatorTests`, `AlignedSetOperatorTests`, `AlignedSetByOperatorTests`,
  `AlignedGroupingOperatorTests`, `AlignedJoinOperatorTests`, `AlignedOuterJoinOperatorTests`,
  `AlignedAggregationOperatorTests`, `AlignedOrderingOperatorTests` (one file each, same name).
- Generated files after Task 24 (count of methods): `AggregationExtensions` 8, `GroupingExtensions` 8,
  `JoinExtensions` 4, `OuterJoinExtensions` 4, `OrderingExtensions` 7, `PaginationExtensions` 18,
  `ProjectionExtensions` 4, `SetByExtensions` 6, `SetExtensions` 17, `TransformationExtensions` 13 → 89
  (`*.PagedOperators.g.cs`). Hand-written files left with an empty class body: `AggregationExtensions.cs`,
  `OuterJoinExtensions.cs`, `ProjectionExtensions.cs`, `SetByExtensions.cs`, `TransformationExtensions.cs`.
  Remaining hand-written paged overloads: 33 EXTRA in `System.Linq/*.cs` (Pagination 3, Set 5, Grouping 3, Join 2,
  Ordering 6, Materialization 3, Windowing 11) + 6 `With*` + 4 ThenBy.
- The forwarders section (spec 3.3) finds the EXTRA overloads unchanged except that their positional forwarding
  calls (`source.Union(other, EqualityComparer<TSource>.Default)`, `source.GroupBy(keySelector,
  EqualityComparer<TKey>.Default)`, `source.Join(…, EqualityComparer<TKey>.Default)`, `source.Distinct(…)`,
  `source.OrderBy(keySelector, comparer: null)`, …) now bind the generated overloads, so B12/B13/B15/B16/B18 already
  reach `paged.Except(x)`, `paged.GroupBy(k)`, `paged.Join(…)` etc. What remains for that section: `[EditorBrowsable(Never)]`,
  `comparer: null` forwarding bodies, dropping `where TKey : notnull` on the 5 EXTRA overloads, `Wrap` for the
  non-forwarding EXTRA (the `Func<TSource, ValueTask<bool>>` Where/TakeWhile/SkipWhile).

**Assumptions about Tasks 0–14 (please check against sections A/B)**
1. At Task 15 start, `Generated/` contains only `OrderingExtensions.PagedOperators.g.cs` (the 2 async OrderBy) and the
   async `ThenBy`/`ThenByDescending` are hand-written (otherwise XPG001 fails the drift test). If Lot 3a put them
   elsewhere, only the Task 24 count check (`11`) changes.
2. `System.Generators.Tests` must **not** take a `ProjectReference` to `System.AsyncPaged`: every task deletes
   hand-written overloads *before* regenerating, and in between the library does not compile (EXTRA forwarders
   bind the BCL → CS0266). A project reference would make the regeneration test unbuildable. Spec 4.1 says the
   reference is "allowed but not needed" — it must be absent.
   *[Resolved at assembly: the test project reaches System.AsyncPaged transitively through System.Handlers (needed
   by `HandlerSourceGeneratorTests`); the Regenerate convention now uses Task 14's command with
   `-p:BuildProjectReferences=false`, verified in Task 14's dry run.]*
3. The drift-test class is `PagedOperatorGeneratorTests`; regeneration uses `XPANDABLES_REGENERATE=1` with the
   drift-test filter of Task 14; the other tests in that class are unaffected by the variable.
4. B6–B11 change with the Lot 3a rebase (the `Comparison<T>[]` engine is deleted there, so the hand-written
   `OrderBy(keySelector, comparer)` must already call `AsyncEnumerable.OrderBy`). Lot 3a must write those pinning
   tests RED; Task 24 re-pins them (they pass on arrival) and adds the BREAKING entry only if Lot 3a did not.
   *[Resolved at assembly: Task 9 pins them RED and writes the BREAKING entry and the AotProbe row; Task 24 only
   re-asserts and checks. The generated-file expectations of Tasks 15–24 use Task 13's layout (count with
   `grep -c $'^\tpublic static '`).]*
5. BREAKING-CHANGES entries are inserted above `## 10.0.15` (end of the `## 10.1.0` section). If Task 0 created a
   dedicated `### Xpandables.AsyncPaged 10.1.0` intro inside `## 10.1.0`, that anchor still lands after it.

**Spec discrepancy found while dry-running (for the spec owner)**
- B10's breaking note "a secondary key that throws on elements that never tie now throws" is not reliable on .NET
  10.0.x: `new[] {3, 1, 2}.ToAsyncEnumerable().OrderBy(x => x).ThenBy(x => x == 2 ? throw … : x)` calls the key 3
  times yet completes without an exception, while a 10-element input throws. Task 24 therefore pins only "the
  secondary key runs for every element" (call count = n) and its BREAKING text says the key "can now be called on
  any element" instead of promising an exception.

**Existing tests changed**
- Deleted (Task 15, superseded by `Aligned_*` B1–B4): `PaginationExtensionsTests.Take_NegativeCount_ThrowsArgumentOutOfRange`,
  `Skip_NegativeCount_ThrowsArgumentOutOfRange`, `TakeLast_NegativeCount_ThrowsArgumentOutOfRange`,
  `SkipLast_NegativeCount_ThrowsArgumentOutOfRange`. No other existing test in `System.AsyncPaged.Tests`
  (`BclParityExtensionsTests`, `OrderingExtensionsTests`, `ProjectionExtensionsTests`, …) asserts a changed
  behaviour: all stayed green in the dry run. No test project of another library calls a paged operator.

**Dry run (what was verified)**
- On a `git archive HEAD` copy I simulated the Task 14 state (partial owning classes, `PagedOperators.Wrap` with
  the identity rule and `WrapOrdered`, a rebased `OrderedAsyncPagedEnumerable<T>` implementing
  `IOrderedAsyncEnumerable<T>`, hand-written async `ThenBy`, generated async `OrderBy`) and a Roslyn stand-in for
  the generator implementing the 4.3 key (name, arity, receiver kind/type argument, later parameter RefKind+type,
  `!!ordinal`) and the 4.4 emission (BCL names/defaults/constraints, `inheritdoc cref`, `Wrap`/`WrapOrdered`).
  Baseline: 626 tests green. Then, task by task: every RED expectation above was observed (runtime failures and
  the listed CS0266/CS1739 build errors), the listed deletions were applied, regeneration produced exactly the
  listed methods, `System.AsyncPaged` built with 0 warnings / 0 errors, and all tests passed (676 at the end).
  The stand-in found 93 BCL overloads / 41 names, 89 declared matches at baseline, and 89 generated + 4 ThenBy
  hand-written at the end, matching spec 3.0/3.7.
- Not dry-run: the real `PagedOperatorGenerator` and drift test (Lot 3a), the owner-disposal behaviour of the real
  `Wrap` (spec 3.5), and `System.Generators.Tests`.
- Pitfall seen in the dry run: only the receiver and the return type are substituted
  (`IAsyncEnumerable`→`IAsyncPagedEnumerable`); substituting the `second`/`inner`/`third` parameters too made the
  EXTRA `Union/Intersect/Except(source, other)` forwarders bind the BCL (CS0266). If the library build fails with
  CS0266 inside `SetExtensions.cs` after Task 18's regeneration, check the generator's parameter substitution.
## Lot 5/6 — EXTRA overloads, windowing, coverage + public-API snapshot, documentation, final verification

All commands run from the repository root in Git Bash (`cd /c/Users/Kamersoft/Software/Xpandables.Net`).
`$SCRATCH` is your session scratchpad directory (any folder outside the repository works); create it with
`mkdir -p "$SCRATCH"` when a step first uses it. Every Release build and test passes `-p:GeneratePackageOnBuild=false`.

Starting point (Tasks 0–24 done): `PagedOperators.Wrap`/`WrapOrdered` exist (`System.Linq`, internal); the 89
BCL-mirroring overloads live in `System.AsyncPaged/System.Linq/Generated/*.PagedOperators.g.cs` with BCL names
(`comparer = null` defaults, no `TKey : notnull`); the owner classes are `public static partial class`; the
hand-written aligned counterparts are deleted; `ThenBy`/`ThenByDescending` (sync `comparer = null`, and async)
are hand-written in `OrderingExtensions.cs`; B1–B24 are pinned.

Dry run: every code block of Tasks 25–30 and 32 was compiled and run on a `git archive` copy of the pre-review
tree (`38c7d614`) with a stand-in `PagedOperators.Wrap`; see "Notes for the plan assembler" for what that could
and could not prove.

---

### Task 25: EXTRA forwarders — hidden, forwarding to the aligned overloads, no `notnull`

**Files:**
- Modify: `System.AsyncPaged/System.Linq/SetExtensions.cs` (`Union`, `Intersect`, `Except` with `(source, other)`; `Distinct(source)`; `DistinctBy(source, keySelector)`)
- Modify: `System.AsyncPaged/System.Linq/GroupingExtensions.cs` (the three comparer-less `GroupBy`)
- Modify: `System.AsyncPaged/System.Linq/JoinExtensions.cs` (comparer-less `Join`, `GroupJoin`)
- Modify: `System.AsyncPaged/System.Linq/OrderingExtensions.cs` (comparer-less `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`)
- Modify: `System.AsyncPaged/System.Linq/PaginationExtensions.cs` (`Where`, `TakeWhile`, `SkipWhile` with `Func<TSource, ValueTask<bool>>`)
- Create/Test: `System.AsyncPaged.Tests/ExtraOverloadTests.cs`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: the aligned overloads (generated or hand-written) `Union/Intersect/Except(first, second, IEqualityComparer<T>? comparer = null)`, `Distinct(source, comparer = null)`, `DistinctBy(source, keySelector, comparer = null)`, `GroupBy(…, IEqualityComparer<TKey>? comparer = null)` ×3 shapes, `Join/GroupJoin(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer = null)`, `Order/OrderDescending(source, IComparer<T>? comparer = null)`, `OrderBy/OrderByDescending/ThenBy/ThenByDescending(source, keySelector, IComparer<TKey>? comparer = null)`, `Where/TakeWhile/SkipWhile(source, Func<TSource, CancellationToken, ValueTask<bool>>)`.
- Produces: the 19 forwarders with unchanged CLR signatures (only `where TKey : notnull` removed on the 3 `GroupBy`, `Join`, `GroupJoin`), each `[EditorBrowsable(EditorBrowsableState.Never)]`; test class `ExtraOverloadTests` with private helpers `HiddenMethods(params Type[])`, `Describe(MethodInfo)` and nested `DisposalCountingSource` (Task 26 inserts two tests before `HiddenMethods`).

- [ ] **Step 1: Baseline**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
grep -rn "EditorBrowsable" System.AsyncPaged/System.Linq --include=*.cs
```
Expected: all tests pass; the grep prints nothing (only `IAsyncPagedEnumerable.cs`, outside this folder, uses it).

- [ ] **Step 2: Write the tests** — create `System.AsyncPaged.Tests/ExtraOverloadTests.cs` (UTF-8 with BOM, CRLF):

```csharp
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Spec 3.3: the EXTRA overloads that duplicate a BCL-mirroring overload are kept (binary compatibility),
/// hidden from IntelliSense, and forward to the aligned overload, so they behave exactly like it.
/// </summary>
public sealed class ExtraOverloadTests
{
    private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    [Fact]
    public void Extra_Forwarders_AreHiddenFromIntelliSense()
    {
        List<MethodInfo> hidden = [.. HiddenMethods(
            typeof(SetExtensions), typeof(GroupingExtensions), typeof(JoinExtensions),
            typeof(OrderingExtensions), typeof(PaginationExtensions))];

        Assert.Equal(
            [
                "GroupingExtensions.GroupBy/2", "GroupingExtensions.GroupBy/3", "GroupingExtensions.GroupBy/3",
                "JoinExtensions.GroupJoin/5", "JoinExtensions.Join/5",
                "OrderingExtensions.Order/1", "OrderingExtensions.OrderBy/2", "OrderingExtensions.OrderByDescending/2",
                "OrderingExtensions.OrderDescending/1", "OrderingExtensions.ThenBy/2", "OrderingExtensions.ThenByDescending/2",
                "PaginationExtensions.SkipWhile/2", "PaginationExtensions.TakeWhile/2", "PaginationExtensions.Where/2",
                "SetExtensions.Distinct/1", "SetExtensions.DistinctBy/2", "SetExtensions.Except/2",
                "SetExtensions.Intersect/2", "SetExtensions.Union/2",
            ],
            hidden.Select(Describe).Order(StringComparer.Ordinal));

        // The hidden overloads are the comparer-less EXTRA ones, never the aligned (comparer = null) ones,
        // and the hidden Where/TakeWhile/SkipWhile are the Func<T, ValueTask<bool>> ones.
        Assert.All(hidden, method => Assert.DoesNotContain(method.GetParameters(), parameter => parameter.Name == "comparer"));
        Assert.All(
            hidden.Where(method => method.DeclaringType == typeof(PaginationExtensions)),
            method => Assert.Equal(
                typeof(Func<,>).MakeGenericType(method.GetGenericArguments()[0], typeof(ValueTask<bool>)),
                method.GetParameters()[1].ParameterType));
    }

    [Fact]
    public async Task Extra_GroupBy_NullKeyFormsItsOwnGroup()
    {
        List<IGrouping<string?, string?>> groups = await Paged<string?>("a", null, "a").GroupBy(s => s).ToListAsync();

        Assert.Equal(["a", null], groups.Select(group => group.Key));
        Assert.Equal([null], groups[1]);
    }

    [Fact]
    public async Task Extra_Join_NullKeysNeverMatch()
    {
        IAsyncEnumerable<string?> inner = new string?[] { "a", null }.ToAsyncEnumerable();

        List<string> rows = await Paged<string?>("a", null)
            .Join(inner, o => o, i => i, (o, i) => $"{o}{i}")
            .ToListAsync();

        Assert.Equal(["aa"], rows);
    }

    [Fact]
    public async Task Extra_Except_EmptyFirstNeverEnumeratesOther()
    {
        bool started = false;

        async IAsyncEnumerable<int> Other()
        {
            started = true;
            await Task.Yield();
            yield return 1;
        }

        Assert.Empty(await Paged<int>().Except(Other()).ToListAsync());
        Assert.False(started);
    }

    [Fact]
    public async Task Extra_OrderBy_EvaluatesTheKeyOncePerElement()
    {
        int calls = 0;

        List<int> ordered = await Paged(3, 1, 2, 6, 5, 4).OrderBy(x => { calls++; return x; }).ToListAsync();

        Assert.Equal([1, 2, 3, 4, 5, 6], ordered);
        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task Extra_ValueTaskPredicates_FilterLikeTheCancellationAwareOverloads()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3, 4, 1);
        Func<int, ValueTask<bool>> small = x => ValueTask.FromResult(x < 3);

        Assert.Equal([1, 2, 1], await source.Where(small).ToListAsync());
        Assert.Equal([1, 2], await source.TakeWhile(small).ToListAsync());
        Assert.Equal([3, 4, 1], await source.SkipWhile(small).ToListAsync());
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => source.Where((Func<int, ValueTask<bool>>)null!)).ParamName);
    }

    [Fact]
    public async Task Extra_ValueTaskPredicates_DisposeTheirSource()
    {
        Func<int, ValueTask<bool>> any = _ => ValueTask.FromResult(true);
        Func<IAsyncPagedEnumerable<int>, IAsyncDisposable>[] operators =
        [
            s => s.Where(any),
            s => s.TakeWhile(any),
            s => s.SkipWhile(any),
        ];

        foreach (Func<IAsyncPagedEnumerable<int>, IAsyncDisposable> apply in operators)
        {
            var source = new DisposalCountingSource(1, 2);

            await apply(source).DisposeAsync();

            Assert.Equal(1, source.DisposeCount);
        }
    }

    [Fact]
    public void Extra_SetAndJoinForwarders_KeepTheirOwnParameterNames()
    {
        IAsyncPagedEnumerable<int> source = Paged(1);
        IAsyncPagedEnumerable<int> none = null!;

        Assert.Equal("other", Assert.Throws<ArgumentNullException>(() => source.Union(null!)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.Except(source)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(
            () => none.Join(source, x => x, x => x, (x, y) => x + y)).ParamName);
    }

    private static IEnumerable<MethodInfo> HiddenMethods(params Type[] types) =>
        types.SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never });

    private static string Describe(MethodInfo method) =>
        $"{method.DeclaringType!.Name}.{method.Name}/{method.GetParameters().Length}";

    private sealed class DisposalCountingSource(params int[] items) : IAsyncPagedEnumerable<int>
    {
        private readonly IAsyncPagedEnumerable<int> _inner = items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        public int DisposeCount { get; private set; }

        public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            _inner.GetAsyncEnumerator(cancellationToken);

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            _inner.GetPaginationAsync(cancellationToken);

        public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }
}
```

- [ ] **Step 3: Run them — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~ExtraOverloadTests"
```
Expected: `Extra_Forwarders_AreHiddenFromIntelliSense` FAILS (the hidden list is empty). The others may already pass:
the EXTRA overloads already reach the aligned ones through `EqualityComparer<T>.Default`/`comparer: null`, and
Tasks 15–24 may have switched their iterators to `Wrap`. They pin the forwarded behaviour (B8, B12, B15, B16,
disposal, parameter names) for this task.

- [ ] **Step 4: Replace the 19 EXTRA methods**

In each file below, find the method by its signature (the quoted line or lines are unique in the file after
Tasks 15–24) and replace the whole method — its `///` comment block, any attribute line above it, any
`where TKey : notnull` line, and its body — by the code given. Then add `using System.ComponentModel;` to each of
the five files, in alphabetical position among its `using` lines (if the file has none, insert it followed by an
empty line directly above `#pragma warning disable IDE0130`).

1. `System.AsyncPaged/System.Linq/SetExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> Union<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
```

   becomes

```csharp
	/// <summary>
	/// Produces the set union of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">The second sequence whose distinct elements form the union.</param>
	/// <returns>An async paged enumerable that contains the elements from both input sequences, excluding duplicates.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Union(first, second, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Union<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		return source.Union(other, comparer: null);
	}
```

2. `System.AsyncPaged/System.Linq/SetExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> Intersect<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
```

   becomes

```csharp
	/// <summary>
	/// Produces the set intersection of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">A sequence whose distinct elements that also appear in the first sequence will be returned.</param>
	/// <returns>An async paged enumerable that contains the elements that form the set intersection of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Intersect(first, second, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Intersect<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		return source.Intersect(other, comparer: null);
	}
```

3. `System.AsyncPaged/System.Linq/SetExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> Except<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
```

   becomes

```csharp
	/// <summary>
	/// Produces the set difference of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">A sequence whose elements that also occur in the first sequence will cause those elements to be removed from the returned sequence.</param>
	/// <returns>An async paged enumerable that contains the set difference of the elements of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Except(first, second, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Except<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		return source.Except(other, comparer: null);
	}
```

4. `System.AsyncPaged/System.Linq/SetExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> Distinct<TSource>(this IAsyncPagedEnumerable<TSource> source)
```

   becomes

```csharp
	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Distinct(source, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Distinct<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
		source.Distinct(comparer: null);
```

5. `System.AsyncPaged/System.Linq/SetExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> DistinctBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector)
```

   becomes

```csharp
	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence according to a key selector, by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>DistinctBy(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> DistinctBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.DistinctBy(keySelector, comparer: null);
```

6. `System.AsyncPaged/System.Linq/GroupingExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector)
```

   becomes

```csharp
	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TSource}"/> object containing a sequence of objects and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupBy(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>;
	/// a <see langword="null"/> key forms its own group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.GroupBy(keySelector, comparer: null);
```

7. `System.AsyncPaged/System.Linq/GroupingExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TSource, TElement> elementSelector)
```

   becomes

```csharp
	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and projects the elements for each group by using a specified function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the elements in the <see cref="IGrouping{TKey, TElement}"/>.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="elementSelector">A function to map each source element to an element in the <see cref="IGrouping{TKey, TElement}"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TElement}"/> object containing a collection of objects of type <typeparamref name="TElement"/> and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or element selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupBy(source, keySelector, elementSelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>;
	/// a <see langword="null"/> key forms its own group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TSource, TElement> elementSelector) =>
		source.GroupBy(keySelector, elementSelector, comparer: null);
```

8. `System.AsyncPaged/System.Linq/GroupingExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TKey, IEnumerable<TSource>, TResult> resultSelector)
```

   becomes

```csharp
	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and creates a result value from each group and its key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TResult">The type of the result value returned by the result selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="resultSelector">A function to create a result value from each group.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has a type argument of <typeparamref name="TResult"/> and contains one element for each group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or result selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupBy(source, keySelector, resultSelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>;
	/// a <see langword="null"/> key forms its own group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TKey, IEnumerable<TSource>, TResult> resultSelector) =>
		source.GroupBy(keySelector, resultSelector, comparer: null);
```

9. `System.AsyncPaged/System.Linq/JoinExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TResult> Join<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, TInner, TResult> resultSelector)
```

   becomes

```csharp
	/// <summary>
	/// Correlates the elements of two sequences based on matching keys, by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from two matching elements.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has elements of type <typeparamref name="TResult"/> that are obtained by performing an inner join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Join(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null)</c>, the overload that
	/// mirrors <see cref="AsyncEnumerable"/>; <see langword="null"/> keys never match.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TResult> Join<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, TInner, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);

		return source.Join(inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null);
	}
```

10. `System.AsyncPaged/System.Linq/JoinExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TResult> GroupJoin<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, IEnumerable<TInner>, TResult> resultSelector)
```

   becomes

```csharp
	/// <summary>
	/// Correlates the elements of two sequences based on equality of keys and groups the results, by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from an element from the first sequence and a collection of matching elements from the second sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that contains elements of type <typeparamref name="TResult"/> that are obtained by performing a grouped join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupJoin(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null)</c>, the overload
	/// that mirrors <see cref="AsyncEnumerable"/>; a <see langword="null"/> key never matches, so its element gets an empty group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TResult> GroupJoin<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, IEnumerable<TInner>, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);

		return source.GroupJoin(inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null);
	}
```

11. `System.AsyncPaged/System.Linq/OrderingExtensions.cs` — the method whose signature is

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
```

   becomes

```csharp
	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in ascending order according to a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>OrderBy(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IOrderedAsyncPagedEnumerable<TSource> OrderBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.OrderBy(keySelector, comparer: null);
```

12. `System.AsyncPaged/System.Linq/OrderingExtensions.cs` — the method whose signature is

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
```

   becomes

```csharp
	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in descending order according to a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>OrderByDescending(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IOrderedAsyncPagedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.OrderByDescending(keySelector, comparer: null);
```

13. `System.AsyncPaged/System.Linq/OrderingExtensions.cs` — the method whose signature is

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> Order<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
```

   becomes

```csharp
	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in ascending order.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Order(source, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IOrderedAsyncPagedEnumerable<TSource> Order<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
		source.Order(comparer: null);
```

14. `System.AsyncPaged/System.Linq/OrderingExtensions.cs` — the method whose signature is

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> OrderDescending<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
```

   becomes

```csharp
	/// <summary>
	/// Sorts the elements of the asynchronous paged sequence in descending order.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>OrderDescending(source, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IOrderedAsyncPagedEnumerable<TSource> OrderDescending<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
		source.OrderDescending(comparer: null);
```

15. `System.AsyncPaged/System.Linq/OrderingExtensions.cs` — the method whose signature is

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
```

   becomes

```csharp
	/// <summary>
	/// Performs a subsequent ordering of the elements in ascending order according to a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>ThenBy(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IOrderedAsyncPagedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.ThenBy(keySelector, comparer: null);
```

16. `System.AsyncPaged/System.Linq/OrderingExtensions.cs` — the method whose signature is

```csharp
	public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
```

   becomes

```csharp
	/// <summary>
	/// Performs a subsequent ordering of the elements in descending order according to a key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The ordered asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract a key from an element.</param>
	/// <returns>An <see cref="IOrderedAsyncPagedEnumerable{TSource}"/> whose elements are sorted in descending order according to a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>ThenByDescending(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IOrderedAsyncPagedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.ThenByDescending(keySelector, comparer: null);
```

17. `System.AsyncPaged/System.Linq/PaginationExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
```

   becomes

```csharp
	/// <summary>
	/// Filters the elements of the asynchronous paged sequence based on an asynchronous predicate that ignores cancellation.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that satisfy the condition.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: prefer the cancellation-aware
	/// <c>Where((item, cancellationToken) =&gt; …)</c>, to which this overload forwards.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return source.Where((item, _) => predicate(item));
	}
```

18. `System.AsyncPaged/System.Linq/PaginationExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
```

   becomes

```csharp
	/// <summary>
	/// Returns elements from the asynchronous paged sequence as long as an asynchronous condition that ignores cancellation is true.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements that occur before the element at which the test no longer passes.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: prefer the cancellation-aware
	/// <c>TakeWhile((item, cancellationToken) =&gt; …)</c>, to which this overload forwards.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return source.TakeWhile((item, _) => predicate(item));
	}
```

19. `System.AsyncPaged/System.Linq/PaginationExtensions.cs` — the method whose signature is

```csharp
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
```

   becomes

```csharp
	/// <summary>
	/// Bypasses elements in the asynchronous paged sequence as long as an asynchronous condition that ignores cancellation is true, and then returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements starting at the first element that does not pass the test.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: prefer the cancellation-aware
	/// <c>SkipWhile((item, cancellationToken) =&gt; …)</c>, to which this overload forwards.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return source.SkipWhile((item, _) => predicate(item));
	}
```

- [ ] **Step 5: Build and run — expected PASS**

```bash
dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: `0 Warning(s)`, `0 Error(s)`; all tests pass, including the 8 of `ExtraOverloadTests`.

- [ ] **Step 6: Check the pagination sentence on every hand-written operator (windowing excluded: Task 27)**

```bash
python - <<'EOF'
import glob, re
bad = 0
for f in sorted(glob.glob('System.AsyncPaged/System.Linq/*.cs')):
    if f.endswith('WindowingExtensions.cs'):
        continue
    s = open(f, encoding='utf-8-sig').read()
    ops = len(re.findall(r'^\tpublic static (?:IAsyncPagedEnumerable|IOrderedAsyncPagedEnumerable)<', s, re.M))
    doc = s.count("exposes the source's pagination unchanged")
    print(f, ops, doc)
    bad += ops != doc
print('MISMATCH' if bad else 'OK')
EOF
```
Expected: `OK`. On `MISMATCH`, the file whose two numbers differ has an operator without the sentence (for
example a hand-written `ThenBy` of Tasks 15–24): add
`/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>`
as the first line inside its `<remarks>` (create `/// <remarks>` … `/// </remarks>` after `<exception>` lines if
it has none), rebuild, rerun.

- [ ] **Step 7: CHANGELOG** — append this bullet at the end of the `### Xpandables.AsyncPaged — System.AsyncPaged review`
subsection of `CHANGELOG.md` (after its last bullet, before the next `###`/`##` heading):

```markdown
- **Changed** the 19 overloads that duplicate a BCL-mirroring overload — `Distinct()`, `DistinctBy(keySelector)`,
  `Union`/`Intersect`/`Except(source, other)`, the three comparer-less `GroupBy`, `Join`, `GroupJoin`, the
  comparer-less `Order`/`OrderDescending`/`OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending` and the
  `Func<T, ValueTask<bool>>` `Where`/`TakeWhile`/`SkipWhile` — are hidden from IntelliSense
  (`[EditorBrowsable(Never)]`) and forward to the aligned overloads, so they behave exactly like them. `GroupBy`,
  `Join` and `GroupJoin` no longer constrain `TKey : notnull`. Nothing is removed.
```

No BREAKING-CHANGES entry: the behaviour these overloads now forward to is documented by the B-row entries of
Tasks 15–24; hiding and dropping `notnull` are neither binary nor source breaking.

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged/System.Linq/SetExtensions.cs System.AsyncPaged/System.Linq/GroupingExtensions.cs \
  System.AsyncPaged/System.Linq/JoinExtensions.cs System.AsyncPaged/System.Linq/OrderingExtensions.cs \
  System.AsyncPaged/System.Linq/PaginationExtensions.cs System.AsyncPaged.Tests/ExtraOverloadTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Hide the EXTRA paged overloads and forward them to the aligned ones

The comparer-less and ValueTask-predicate overloads stay for binary compatibility,
now hidden and forwarding; GroupBy, Join and GroupJoin drop TKey : notnull.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: `git status --porcelain` prints only `?? .claude/`.

---

### Task 26: `With*Pagination` receiver, hidden aliases, `MaterializeAsync` pagination, docs-only members

**Files:**
- Modify: `System.AsyncPaged/IAsyncPagedEnumerableStrategyExtensions.cs` (whole file after the header)
- Modify: `System.AsyncPaged/System.Linq/MaterializationExtensions.cs` (`MaterializeAsync(source, cancellationToken)`)
- Modify: `System.AsyncPaged/IAsyncPagedEnumerableExtensions.cs` (`ArgumentType` docs)
- Modify: `System.AsyncPaged/QueryPaginationNormalizer.cs` (`ExtractSkipTake`, `RemoveSkipTake` docs)
- Test: `System.AsyncPaged.Tests/ExtraOverloadTests.cs`, `System.AsyncPaged.Tests/MaterializationExtensionsTests.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `Pagination.FromTotalCount(int)`, `IAsyncPagedEnumerable<T>.WithStrategy(PaginationStrategy)`.
- Produces: `WithManualPagination/WithPageAwarePagination/WithItemAwarePagination<TSource>(this IAsyncPagedEnumerable<TSource> source)`;
  `WithNoStrategy/WithPerPageStrategy/WithPerItemStrategy` hidden (receiver still `enumerable`);
  `MaterializeAsync(source, ct)` → pagination `Pagination.FromTotalCount(count)`.

- [ ] **Step 1: Write the failing tests**

In `System.AsyncPaged.Tests/ExtraOverloadTests.cs`, insert directly above the line
`    private static IEnumerable<MethodInfo> HiddenMethods(params Type[] types) =>`:

```csharp
    [Fact]
    public void Extra_StrategyAliases_AreHiddenFromIntelliSense()
    {
        Assert.Equal(
            ["WithNoStrategy", "WithPerItemStrategy", "WithPerPageStrategy"],
            HiddenMethods(typeof(IAsyncPagedEnumerableStrategyExtensions)).Select(method => method.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Extra_WithPagination_NameItsReceiverSource()
    {
        IAsyncPagedEnumerable<int> none = null!;

        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithManualPagination()).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithPageAwarePagination()).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithItemAwarePagination()).ParamName);
    }
```

In `System.AsyncPaged.Tests/MaterializationExtensionsTests.cs`, in `MaterializeAsync_HasAccurateTotalCount`, replace

```csharp
        Assert.Equal(7, pagination.PageSize);
        Assert.Equal(1, pagination.CurrentPage);
```
with
```csharp
        Assert.Equal(0, pagination.PageSize);
        Assert.Equal(0, pagination.CurrentPage);
```
and insert directly above the line `    public async Task ToMaterializedAsyncPagedEnumerableAsync_EmptySource_ReturnsEmpty()`
(i.e. above its `[Fact]` line):

```csharp
    [Fact]
    public async Task MaterializeAsync_EmptySource_HasNoPage()
    {
		IAsyncPagedEnumerable<int> source = AsyncEnumerable.Empty<int>().ToAsyncPagedEnumerable();
        IAsyncPagedEnumerable<int> materialized = await source.MaterializeAsync();

        Assert.Equal(Pagination.FromTotalCount(0), await materialized.GetPaginationAsync());
    }

    [Fact]
    public async Task MaterializeAsync_AgreesWithToMaterializedAsyncPagedEnumerableAsync()
    {
		IAsyncPagedEnumerable<int> paged = await AsyncEnumerable.Range(0, 5).ToAsyncPagedEnumerable().MaterializeAsync();
		IAsyncPagedEnumerable<int> plain = await AsyncEnumerable.Range(0, 5).ToMaterializedAsyncPagedEnumerableAsync();

        Assert.Equal(await plain.GetPaginationAsync(), await paged.GetPaginationAsync());
    }

```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~ExtraOverloadTests|FullyQualifiedName~MaterializationExtensionsTests"
```
Expected: 5 failures — `Extra_StrategyAliases_AreHiddenFromIntelliSense` (empty list),
`Extra_WithPagination_NameItsReceiverSource` (`ParamName` is `enumerable`), `MaterializeAsync_HasAccurateTotalCount`
(PageSize 7), `MaterializeAsync_EmptySource_HasNoPage` (CurrentPage 1), `MaterializeAsync_AgreesWith…` (PageSize 5 ≠ 0).

- [ ] **Step 3: Strategy extensions** — in `System.AsyncPaged/IAsyncPagedEnumerableStrategyExtensions.cs` keep lines
1–16 (license header) and replace everything after them by:

```csharp
using System.ComponentModel;

namespace System.Collections.Generic;

/// <summary>
/// Provides extension methods for configuring and managing pagination strategies in asynchronous paged enumerators.
/// </summary>
/// <remarks>
/// This class contains helper methods that extend the functionality of <see cref="IAsyncPagedEnumerator{T}"/>
/// by providing fluent API methods for configuring pagination strategies. These methods simplify the process
/// of customizing the behavior of asynchronous paged enumerators to suit specific use cases or performance requirements.
/// </remarks>
public static class IAsyncPagedEnumerableStrategyExtensions
{
	/// <summary>
	/// Configures the enumerable to preserve the original pagination snapshot during enumeration.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>The configured enumerable instance to support fluent chaining.</returns>
	public static IAsyncPagedEnumerable<TSource> WithManualPagination<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);
		return source.WithStrategy(PaginationStrategy.Manual);
	}

	/// <summary>
	/// Configures the enumerable to update pagination on page boundaries.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>The configured enumerable instance to support fluent chaining.</returns>
	public static IAsyncPagedEnumerable<TSource> WithPageAwarePagination<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);
		return source.WithStrategy(PaginationStrategy.PageAware);
	}

	/// <summary>
	/// Configures the enumerable to update pagination for each item.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>The configured enumerable instance to support fluent chaining.</returns>
	public static IAsyncPagedEnumerable<TSource> WithItemAwarePagination<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);
		return source.WithStrategy(PaginationStrategy.ItemAware);
	}

	/// <summary>
	/// Configures the enumerator to update pagination based on page boundaries.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="enumerable">The source asynchronous paged sequence.</param>
	/// <returns>The configured enumerable instance to support fluent chaining.</returns>
	/// <remarks>
	/// Alias of <see cref="WithPageAwarePagination{TSource}(IAsyncPagedEnumerable{TSource})"/>, kept for binary
	/// compatibility and hidden from IntelliSense.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> WithPerPageStrategy<TSource>(this IAsyncPagedEnumerable<TSource> enumerable)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		return enumerable.WithStrategy(PaginationStrategy.PageAware);
	}

	/// <summary>
	/// Configures the enumerator to update pagination for each item enumerated.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="enumerable">The source asynchronous paged sequence.</param>
	/// <returns>The configured enumerable instance to support fluent chaining.</returns>
	/// <remarks>
	/// Alias of <see cref="WithItemAwarePagination{TSource}(IAsyncPagedEnumerable{TSource})"/>, kept for binary
	/// compatibility and hidden from IntelliSense.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> WithPerItemStrategy<TSource>(this IAsyncPagedEnumerable<TSource> enumerable)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		return enumerable.WithStrategy(PaginationStrategy.ItemAware);
	}

	/// <summary>
	/// Configures the enumerator to not automatically update pagination metadata.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="enumerable">The source asynchronous paged sequence.</param>
	/// <returns>The configured enumerable instance to support fluent chaining.</returns>
	/// <remarks>
	/// Alias of <see cref="WithManualPagination{TSource}(IAsyncPagedEnumerable{TSource})"/>, kept for binary
	/// compatibility and hidden from IntelliSense.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> WithNoStrategy<TSource>(this IAsyncPagedEnumerable<TSource> enumerable)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		return enumerable.WithStrategy(PaginationStrategy.Manual);
	}
}
```

- [ ] **Step 4: `MaterializeAsync(source, cancellationToken)`** — in `System.AsyncPaged/System.Linq/MaterializationExtensions.cs`,
inside the method `public static async ValueTask<IAsyncPagedEnumerable<TSource>> MaterializeAsync<TSource>(` whose
parameters are `this IAsyncPagedEnumerable<TSource> source,` and `CancellationToken cancellationToken = default)`
(the first `MaterializeAsync`), replace

```csharp
		// Enumerate and collect all items
		List<TSource> items = await source.ToListAsync(cancellationToken).ConfigureAwait(false);

		// Create pagination with accurate count
		var pagination = Pagination.Create(
			pageSize: items.Count,
			currentPage: 1,
			totalCount: items.Count);

		// Return new paged enumerable with materialized items
		return AsyncPagedEnumerable.Create(
			items.ToAsyncEnumerable(),
			_ => ValueTask.FromResult(pagination));
	}
```
with
```csharp
		List<TSource> items = await source.ToListAsync(cancellationToken).ConfigureAwait(false);
		Pagination pagination = Pagination.FromTotalCount(items.Count);

		return AsyncPagedEnumerable.Create(
			items.ToAsyncEnumerable(),
			_ => ValueTask.FromResult(pagination));
	}
```
and, in the `<remarks>` of the same method, replace
```csharp
	/// Avoid for large datasets that would cause memory pressure.
	/// Consider using streaming with PrecomputePaginationAsync instead.
	/// </remarks>
```
with
```csharp
	/// Avoid for large datasets that would cause memory pressure.
	/// Consider using streaming with PrecomputePaginationAsync instead.
	/// <para>
	/// The pagination is <see cref="Pagination.FromTotalCount(int)"/> of the item count: <c>TotalCount</c> is the
	/// number of items, <c>PageSize</c> and <c>CurrentPage</c> are 0 (the items are not a page), as for
	/// <see cref="ToMaterializedAsyncPagedEnumerableAsync{TSource}(IAsyncEnumerable{TSource}, CancellationToken)"/>.
	/// Use the overload taking a page size to describe a page.
	/// </para>
	/// </remarks>
```

- [ ] **Step 5: `ArgumentType` docs** — in `System.AsyncPaged/IAsyncPagedEnumerableExtensions.cs` replace
```csharp
		/// <summary>
		/// Gets the runtime type of the generic argument parameter.
		/// </summary>
		/// <returns>A <see cref="Type"/> object representing the type parameter <c>T</c>.</returns>
```
with
```csharp
		/// <summary>
		/// Gets the element type <c>T</c> of the sequence, for code that handles paged sequences without knowing
		/// <c>T</c> statically, such as serializers and endpoint filters.
		/// </summary>
		/// <remarks>
		/// The value is <c>typeof(T)</c> for the <c>T</c> of the call site. A generic caller gets its own type
		/// argument; because <see cref="IAsyncPagedEnumerable{T}"/> is covariant, a sequence of <see cref="string"/>
		/// seen through an <c>IAsyncPagedEnumerable&lt;object&gt;</c> reports <see cref="object"/>.
		/// </remarks>
		/// <returns>A <see cref="Type"/> object representing the type parameter <c>T</c>.</returns>
```

- [ ] **Step 6: `QueryPaginationNormalizer` docs** — in `System.AsyncPaged/QueryPaginationNormalizer.cs`, on `ExtractSkipTake`, replace
```csharp
	/// <remarks>This method inspects the query expression tree to determine if Skip and Take operations have
	/// been applied. It does not execute the query or modify its behavior.</remarks>
```
with
```csharp
	/// <remarks>This method inspects the query expression tree to determine if Skip and Take operations have
	/// been applied. It does not execute the query or modify its behavior.
	/// <para>It sees every <c>Queryable.Skip(int)</c> and <c>Queryable.Take(int)</c> call of the tree, including the
	/// ones inside lambdas (subqueries); <c>Take(Range)</c>, <c>SkipLast</c>, <c>TakeLast</c>, <c>SkipWhile</c> and
	/// <c>TakeWhile</c> are not recognised. A count is read only from a constant (which is what <c>Queryable.Skip</c>
	/// and <c>Queryable.Take</c> produce); a call with any other count expression is removed but contributes no value. When several
	/// calls are present, the value of the innermost one (the first applied) is reported. The values are the ones
	/// <see cref="Normalize{T}(IQueryable{T})"/> returns; call <see cref="Normalize{T}(IQueryable{T})"/> to get them
	/// together with the query without Skip and Take in one pass.</para></remarks>
```
and on `RemoveSkipTake`, replace
```csharp
	/// <remarks>Use this method to obtain the underlying query without pagination operators, which may be
	/// useful for scenarios such as counting total items or reapplying different paging logic.</remarks>
```
with
```csharp
	/// <remarks>Use this method to obtain the underlying query without pagination operators, which may be
	/// useful for scenarios such as counting total items or reapplying different paging logic.
	/// <para>It removes every <c>Queryable.Skip(int)</c> and <c>Queryable.Take(int)</c> call of the tree, including
	/// the ones inside lambdas (a subquery's <c>Take(1)</c> is removed too) and the ones whose count is not a constant;
	/// <c>Take(Range)</c>, <c>SkipLast</c>, <c>TakeLast</c>, <c>SkipWhile</c> and <c>TakeWhile</c> are kept. The result is
	/// the query <see cref="Normalize{T}(IQueryable{T})"/> returns.</para></remarks>
```
(Verified on the dry run: `q.Skip(10).Skip(5).Take(7).Take(3)` reports `(10, 7)`; `Skip(n)` with a local `n` is a
constant in the tree; a subquery's `Take(1)` inside a `Where` lambda is removed; `Take(2..5)` reports `(null, null)`.)

- [ ] **Step 7: Build and run — expected PASS**

```bash
dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
```
Expected: 0 warnings, 0 errors; all tests pass.

- [ ] **Step 8: BREAKING-CHANGES and CHANGELOG**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section (directly above the line `## 10.0.15`):

```markdown
### `MaterializeAsync()` reports `PageSize` and `CurrentPage` 0 (Xpandables.AsyncPaged)

| Before | After |
|---|---|
| `await p.MaterializeAsync()` over 7 items → `PageSize 7`, `CurrentPage 1`, `TotalCount 7` | `PageSize 0`, `CurrentPage 0`, `TotalCount 7` (`Pagination.FromTotalCount(7)`) |
| over an empty source → `PageSize 0`, `CurrentPage 1`, `TotalCount 0` | `PageSize 0`, `CurrentPage 0`, `TotalCount 0` |

`MaterializeAsync(pageSize, currentPage)` is unchanged.

**Why.** The materialized items are the whole result, not a page. The two materializers disagreed —
`ToMaterializedAsyncPagedEnumerableAsync(IAsyncEnumerable)` already used `Pagination.FromTotalCount` — and an empty
source described "page 1 of size 0".

**Migration.** Read the item count from `TotalCount`, not `PageSize`. To describe a page, call
`MaterializeAsync(pageSize, currentPage)`.

### `WithManualPagination`, `WithPageAwarePagination`, `WithItemAwarePagination` name their receiver `source` (Xpandables.AsyncPaged)

| Before | After |
|---|---|
| `WithManualPagination<TSource>(this IAsyncPagedEnumerable<TSource> enumerable)` (same for the other two) | `(this IAsyncPagedEnumerable<TSource> source)` |
| `ArgumentNullException.ParamName == "enumerable"` for a null receiver | `"source"` |

The aliases `WithNoStrategy`, `WithPerPageStrategy` and `WithPerItemStrategy` keep `enumerable` and are hidden from
IntelliSense (still callable).

**Why.** Every other paged operator, and `System.Linq.AsyncEnumerable`, names the receiver `source`.

**Migration.** Binary compatible. Only static-call syntax naming the receiver
(`IAsyncPagedEnumerableStrategyExtensions.WithManualPagination(enumerable: p)`) changes to `source: p`. Prefer the
three `With*Pagination` methods to the hidden aliases.
```

Append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of `CHANGELOG.md`:

```markdown
- **Fixed** `MaterializeAsync()` reported `PageSize` = item count and `CurrentPage` 1 (an empty source: `PageSize` 0
  with `CurrentPage` 1). It now uses `Pagination.FromTotalCount`, like `ToMaterializedAsyncPagedEnumerableAsync`. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `WithManualPagination`, `WithPageAwarePagination` and `WithItemAwarePagination` name their receiver
  `source`; their aliases `WithNoStrategy`, `WithPerPageStrategy` and `WithPerItemStrategy` are hidden from
  IntelliSense. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** the documentation of `ArgumentType` (what it is for, and that it reports the call site's `T`) and of
  `QueryPaginationNormalizer.ExtractSkipTake`/`RemoveSkipTake` (which Skip/Take calls they see, including the ones in
  subqueries).
```

- [ ] **Step 9: Commit**

```bash
git add System.AsyncPaged/IAsyncPagedEnumerableStrategyExtensions.cs System.AsyncPaged/System.Linq/MaterializationExtensions.cs \
  System.AsyncPaged/IAsyncPagedEnumerableExtensions.cs System.AsyncPaged/QueryPaginationNormalizer.cs \
  System.AsyncPaged.Tests/ExtraOverloadTests.cs System.AsyncPaged.Tests/MaterializationExtensionsTests.cs \
  BREAKING-CHANGES.md CHANGELOG.md
git commit -F - <<'EOF'
Rename the With*Pagination receiver and materialize without a page

MaterializeAsync() uses Pagination.FromTotalCount like its IAsyncEnumerable twin;
the strategy aliases are hidden; ArgumentType and the normalizer are documented.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 27: Windowing — ring-buffer `WindowedMin`/`WindowedMax`, comparer overloads, `Wrap` everywhere

**Files:**
- Modify: `System.AsyncPaged/System.Linq/WindowingExtensions.cs` (everything after the 16-line header)
- Create/Test: `System.AsyncPaged.Tests/WindowingExtensionsTests.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `PagedOperators.Wrap<TSource, TResult>(IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TResult> result)`.
- Produces (public, additive):
  `WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector, IComparer<TValue>? comparer = null)` and the same for `WindowedMax`.
  Private cores used by Task 28:
  `WindowedSumIterator<TSource, TValue>(IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, bool average, CancellationToken cancellationToken = default) where TValue : INumber<TValue>`,
  `WindowedExtremumIterator<TSource, TValue>(IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue> comparer, bool maximum, CancellationToken cancellationToken = default)`,
  `PairwiseIterator<TSource, TResult>(IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TResult>> selector, CancellationToken cancellationToken = default)`,
  `ScanIterator<TSource>(IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func, CancellationToken cancellationToken = default)`.

Algorithm (WindowedMin/Max): a monotonic deque of candidate `(index, value)` pairs kept in two arrays of
`windowSize` slots used as a ring (`head`, `count`). Per element: (1) if the front candidate's index left the window
(`indices[head] <= index - windowSize`), advance `head` — the window slides by one, so at most one leaves; (2) pop
from the back every candidate the new value dominates (`Compare(back, value) >= 0` for the minimum, `<= 0` for the
maximum, ties popped so the newest equal value wins, as before); (3) push the new value at `(head + count) % windowSize`;
(4) once `index >= windowSize - 1`, yield `values[head]`. Every live candidate lies in the current window, so
`count <= windowSize` holds without growing: O(n) time, O(windowSize) memory allocated once per enumeration.
The sums keep a `Queue<TValue>` (one allocation per enumeration) and subtract the leaving value before adding the
entering one; `CheckForOverflowUnderflow` makes the generic `INumber<TValue>` operators checked for `int`/`long`.

- [ ] **Step 1: Write the tests** — create `System.AsyncPaged.Tests/WindowingExtensionsTests.cs` (UTF-8 with BOM, CRLF):

```csharp
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Lot 5: the windowing operators against a naive O(n·w) oracle, the comparer-based
/// <c>WindowedMin</c>/<c>WindowedMax</c> (null values, custom comparer, one buffer per enumeration),
/// disposal and pagination forwarding.
/// </summary>
public sealed class WindowingExtensionsTests
{
    private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    private static int[] RandomValues(Random random, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => random.Next(-50, 50))];

    private static List<T[]> NaiveWindows<T>(T[] items, int size)
    {
        var windows = new List<T[]>();
        for (int end = size; end <= items.Length; end++)
        {
            windows.Add(items[(end - size)..end]);
        }

        return windows;
    }

    #region Oracle

    [Fact]
    public async Task SyncOverloads_MatchTheNaiveOracle()
    {
        var random = new Random(20260925);

        for (int length = 0; length <= 10; length++)
        {
            int[] values = RandomValues(random, length);

            for (int size = 1; size <= length + 1; size++)
            {
                List<int[]> windows = NaiveWindows(values, size);
                IAsyncPagedEnumerable<int> source = Paged(values);

                Assert.Equal(windows, await source.Window(size).ToListAsync());
                Assert.Equal(windows.Select(w => w.Sum()), await source.WindowedSum(size, x => x).ToListAsync());
                Assert.Equal(windows.Select(w => w.Sum(x => (long)x)), await source.WindowedSum(size, x => (long)x).ToListAsync());
                Assert.Equal(windows.Select(w => w.Sum(x => (double)x)), await source.WindowedSum(size, x => (double)x).ToListAsync());
                Assert.Equal(windows.Select(w => w.Sum(x => (double)x) / size), await source.WindowedAverage(size, x => (double)x).ToListAsync());
                Assert.Equal(windows.Select(w => w.Min()), await source.WindowedMin(size, x => x).ToListAsync());
                Assert.Equal(windows.Select(w => w.Max()), await source.WindowedMax(size, x => x).ToListAsync());
                Assert.Equal(windows.Select(w => w.Min()), await source.WindowedMin(size, x => x, Comparer<int>.Default).ToListAsync());
                Assert.Equal(windows.Select(w => w.Max()), await source.WindowedMax(size, x => x, Comparer<int>.Default).ToListAsync());
            }

            List<(int Previous, int Current)> pairs = [.. values.Zip(values.Skip(1))];
            Assert.Equal(pairs, await Paged(values).Pairwise().ToListAsync());
            Assert.Equal(pairs.Select(p => p.Current - p.Previous), await Paged(values).Pairwise((a, b) => b - a).ToListAsync());

            List<int> running = [];
            foreach (int value in values)
            {
                running.Add(running.Count == 0 ? value : running[^1] + value);
            }

            Assert.Equal(running, await Paged(values).Scan((a, b) => a + b).ToListAsync());
            Assert.Equal([100, .. running.Select(r => r + 100)], await Paged(values).Scan(100, (a, b) => a + b).ToListAsync());
        }
    }

    [Fact]
    public async Task WindowedSum_Int32Overflow_Throws()
    {
        IAsyncPagedEnumerable<int> sums = Paged(int.MaxValue, 1).WindowedSum(2, x => x);

        await Assert.ThrowsAsync<OverflowException>(() => sums.ToListAsync().AsTask());
    }

    #endregion

    #region WindowedMin / WindowedMax comparer

    [Fact]
    public async Task WindowedMinMax_NullValues_UseTheDefaultComparer()
    {
        // The constrained overload used to call CompareTo on the stored value: a null threw
        // NullReferenceException. Comparer<string>.Default orders null first.
        IAsyncPagedEnumerable<string?> source = Paged<string?>("b", null, "a");

        Assert.Equal([null, null], await source.WindowedMin(2, s => s).ToListAsync());
        Assert.Equal(["b", "a"], await source.WindowedMax(2, s => s).ToListAsync());
    }

    [Fact]
    public async Task WindowedMinMax_UseTheGivenComparer()
    {
        IComparer<int> reversed = Comparer<int>.Create((left, right) => right.CompareTo(left));
        IAsyncPagedEnumerable<int> source = Paged(5, 1, 4, 2, 8, 3);

        Assert.Equal([5, 4, 4, 8, 8], await source.WindowedMin(2, x => x, reversed).ToListAsync());
        Assert.Equal([1, 1, 2, 2, 3], await source.WindowedMax(2, x => x, reversed).ToListAsync());
    }

    [Fact]
    public async Task WindowedMinMax_AcceptValuesThatAreNotIComparable()
    {
        // Box implements no IComparable<T>: only the comparer overloads accept it.
        IComparer<Box> byValue = Comparer<Box>.Create((left, right) => left.Value.CompareTo(right.Value));
        IAsyncPagedEnumerable<int> source = Paged(3, 1, 2);

        Assert.Equal([new Box(1), new Box(1)], await source.WindowedMin(2, x => new Box(x), byValue).ToListAsync());
        Assert.Equal([new Box(3), new Box(2)], await source.WindowedMax(2, x => new Box(x), byValue).ToListAsync());
    }

    [Fact]
    public void WindowedMinMax_AllocateTheirBufferOncePerEnumeration()
    {
        // A linked-list deque allocates one node per element (about 48 bytes): 18 000 more elements
        // cost about 860 KB. The ring buffer allocates two windowSize-long arrays per enumeration.
        int[] small = RandomValues(new Random(1), 2_000);
        int[] large = RandomValues(new Random(2), 20_000);

        _ = AllocatedWhileEnumerating(Paged(small).WindowedMin(8, x => x));
        _ = AllocatedWhileEnumerating(Paged(small).WindowedMax(8, x => x));

        long minDelta = AllocatedWhileEnumerating(Paged(large).WindowedMin(8, x => x))
            - AllocatedWhileEnumerating(Paged(small).WindowedMin(8, x => x));
        long maxDelta = AllocatedWhileEnumerating(Paged(large).WindowedMax(8, x => x))
            - AllocatedWhileEnumerating(Paged(small).WindowedMax(8, x => x));

        Assert.True(minDelta < 64 * 1024, $"WindowedMin allocated {minDelta} more bytes for 18 000 more elements.");
        Assert.True(maxDelta < 64 * 1024, $"WindowedMax allocated {maxDelta} more bytes for 18 000 more elements.");
    }

    private static long AllocatedWhileEnumerating<T>(IAsyncEnumerable<T> sequence)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        IAsyncEnumerator<T> enumerator = sequence.GetAsyncEnumerator();
        try
        {
            while (true)
            {
                // Measuring per thread is only meaningful while nothing leaves the thread.
                ValueTask<bool> move = enumerator.MoveNextAsync();
                Assert.True(move.IsCompleted, "The pipeline must complete synchronously for this measurement.");
                if (!move.Result)
                {
                    break;
                }
            }
        }
        finally
        {
            ValueTask dispose = enumerator.DisposeAsync();
            Assert.True(dispose.IsCompleted, "The pipeline must complete synchronously for this measurement.");
            dispose.GetAwaiter().GetResult();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    #endregion

    #region Arguments, disposal, pagination

    [Fact]
    public void Operators_ValidateArgumentsWhenCalled()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => source.Window(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.WindowedMin(0, x => x, Comparer<int>.Default));
        Assert.Equal("selector", Assert.Throws<ArgumentNullException>(() => source.WindowedMax(2, (Func<int, int>)null!, null)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => ((IAsyncPagedEnumerable<int>)null!).Pairwise()).ParamName);
    }

    [Fact]
    public async Task Operators_DisposeTheirSource()
    {
        Func<IAsyncPagedEnumerable<int>, IAsyncDisposable>[] operators =
        [
            s => s.Window(2),
            s => s.WindowedSum(2, x => x),
            s => s.WindowedSum(2, x => (long)x),
            s => s.WindowedSum(2, x => (double)x),
            s => s.WindowedAverage(2, x => (double)x),
            s => s.WindowedMin(2, x => x),
            s => s.WindowedMax(2, x => x),
            s => s.WindowedMin(2, x => x, Comparer<int>.Default),
            s => s.WindowedMax(2, x => x, Comparer<int>.Default),
            s => s.Pairwise(),
            s => s.Pairwise((a, b) => a + b),
            s => s.Scan(0, (a, b) => a + b),
            s => s.Scan((a, b) => a + b),
        ];

        foreach (Func<IAsyncPagedEnumerable<int>, IAsyncDisposable> apply in operators)
        {
            var source = new DisposalCountingSource(1, 2, 3);

            await apply(source).DisposeAsync();

            Assert.Equal(1, source.DisposeCount);
        }
    }

    [Fact]
    public async Task Operators_ForwardTheSourcePaginationUnchanged()
    {
        IAsyncPagedEnumerable<int> sums = Paged(1, 2, 3, 4, 5).WindowedSum(2, x => x);

        Assert.Equal([3, 5, 7, 9], await sums.ToListAsync());
        Assert.Equal(5, (await sums.GetPaginationAsync()).TotalCount);
    }

    private sealed record Box(int Value);

    private sealed class DisposalCountingSource(params int[] items) : IAsyncPagedEnumerable<int>
    {
        private readonly IAsyncPagedEnumerable<int> _inner = items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        public int DisposeCount { get; private set; }

        public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            _inner.GetAsyncEnumerator(cancellationToken);

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            _inner.GetPaginationAsync(cancellationToken);

        public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }

    #endregion
}
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~WindowingExtensionsTests"
```
Expected: build error `CS1501`/`CS1503` — no `WindowedMin`/`WindowedMax` overload takes an `IComparer`. (On the dry
run, the same file without the comparer calls failed at run time on the LinkedList code with
"WindowedMin allocated 864000 more bytes for 18 000 more elements", a `NullReferenceException` for the null values,
and a source dispose count of 0.)

- [ ] **Step 3: Implement** — in `System.AsyncPaged/System.Linq/WindowingExtensions.cs` keep lines 1–16 (license
header) and replace everything after them by:

```csharp
using System.Numerics;
using System.Runtime.CompilerServices;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides windowing and analytical extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// These operators have no <see cref="AsyncEnumerable"/> equivalent. Each one validates its arguments when it is
/// called, runs when the result is enumerated, and returns a sequence that disposes the source when it is disposed.
/// </remarks>
public static class WindowingExtensions
{
	#region Window

	/// <summary>
	/// Returns a sliding window of elements from the source sequence with the specified window size.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an array representing a window of consecutive elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Only full windows are returned: a source of n elements yields n - windowSize + 1 windows, none when n is
	/// less than <paramref name="windowSize"/>. Unlike <c>Chunk</c>, consecutive windows overlap.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource[]> Window<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		async IAsyncEnumerable<TSource[]> Iterator([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();

			var window = new Queue<TSource>(windowSize);
			await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				if (window.Count == windowSize)
				{
					window.Dequeue();
				}

				window.Enqueue(item);

				if (window.Count == windowSize)
				{
					yield return [.. window];
				}
			}
		}

		return PagedOperators.Wrap(source, Iterator());
	}

	#endregion

	#region WindowedSum / WindowedAverage

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The running sum uses checked arithmetic: an overflow throws <see cref="OverflowException"/> during
	/// enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<int> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, int> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, (item, _) => new ValueTask<int>(selector(item)), average: false));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and value selector for <see cref="long"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The running sum uses checked arithmetic: an overflow throws <see cref="OverflowException"/> during
	/// enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<long> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, long> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, (item, _) => new ValueTask<long>(selector(item)), average: false));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and value selector for <see cref="double"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The sum slides: each step subtracts the leaving value and adds the entering one, so floating-point
	/// rounding errors accumulate over long sequences instead of being recomputed per window.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, double> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, (item, _) => new ValueTask<double>(selector(item)), average: false));
	}

	/// <summary>
	/// Computes a windowed average over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the average of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The average is the sliding sum divided by <paramref name="windowSize"/>; the sliding sum accumulates
	/// floating-point rounding errors over long sequences.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedAverage<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, double> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, (item, _) => new ValueTask<double>(selector(item)), average: true));
	}

	private static async IAsyncEnumerable<TValue> WindowedSumIterator<TSource, TValue>(
		IAsyncPagedEnumerable<TSource> source,
		int windowSize,
		Func<TSource, CancellationToken, ValueTask<TValue>> selector,
		bool average,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
		where TValue : INumber<TValue>
	{
		cancellationToken.ThrowIfCancellationRequested();

		var window = new Queue<TValue>(windowSize);
		TValue sum = TValue.Zero;
		TValue divisor = TValue.CreateChecked(windowSize);

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			TValue value = await selector(item, cancellationToken).ConfigureAwait(false);

			// The project compiles with CheckForOverflowUnderflow, so these generic operators bind to the
			// checked operators: int and long throw OverflowException, double is unaffected.
			if (window.Count == windowSize)
			{
				sum -= window.Dequeue();
			}

			window.Enqueue(value);
			sum += value;

			if (window.Count == windowSize)
			{
				yield return average ? sum / divisor : sum;
			}
		}
	}

	#endregion

	#region WindowedMin / WindowedMax

	/// <summary>
	/// Computes a windowed minimum over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the minimum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Same as the overload taking an <see cref="IComparer{T}"/>, called with <see langword="null"/>: values are
	/// compared with <see cref="Comparer{T}.Default"/>, which orders <see langword="null"/> before any other value.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector)
		where TValue : IComparable<TValue> =>
		source.WindowedMin(windowSize, selector, comparer: null);

	/// <summary>
	/// Computes a windowed minimum over the sequence using the specified window size, value selector and comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the minimum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer of <paramref name="windowSize"/> slots,
	/// allocated once per enumeration. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(
			source, windowSize, (item, _) => new ValueTask<TValue>(selector(item)), comparer ?? Comparer<TValue>.Default, maximum: false));
	}

	/// <summary>
	/// Computes a windowed maximum over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the maximum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Same as the overload taking an <see cref="IComparer{T}"/>, called with <see langword="null"/>: values are
	/// compared with <see cref="Comparer{T}.Default"/>, which orders <see langword="null"/> before any other value.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMax<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector)
		where TValue : IComparable<TValue> =>
		source.WindowedMax(windowSize, selector, comparer: null);

	/// <summary>
	/// Computes a windowed maximum over the sequence using the specified window size, value selector and comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the maximum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer of <paramref name="windowSize"/> slots,
	/// allocated once per enumeration. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMax<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(
			source, windowSize, (item, _) => new ValueTask<TValue>(selector(item)), comparer ?? Comparer<TValue>.Default, maximum: true));
	}

	private static async IAsyncEnumerable<TValue> WindowedExtremumIterator<TSource, TValue>(
		IAsyncPagedEnumerable<TSource> source,
		int windowSize,
		Func<TSource, CancellationToken, ValueTask<TValue>> selector,
		IComparer<TValue> comparer,
		bool maximum,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		// Monotonic deque in a ring buffer. The live slots are head, head + 1, ... (count of them, modulo
		// windowSize), oldest first; their values strictly increase (minimum) or decrease (maximum), so the
		// front holds the extremum of the current window. Every live slot belongs to the current window, so
		// there are at most windowSize of them: both arrays are allocated once and never grow.
		int[] indices = new int[windowSize];
		TValue[] values = new TValue[windowSize];
		int head = 0;
		int count = 0;
		int index = 0;

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			TValue value = await selector(item, cancellationToken).ConfigureAwait(false);

			// The window slides by one element per step, so at most one candidate leaves it.
			if (count > 0 && indices[head] <= index - windowSize)
			{
				head = (head + 1) % windowSize;
				count--;
			}

			// Drop the candidates the incoming value dominates, ties included: the newest equal value wins.
			while (count > 0)
			{
				int comparison = comparer.Compare(values[(head + count - 1) % windowSize], value);
				if (maximum ? comparison > 0 : comparison < 0)
				{
					break;
				}

				count--;
			}

			int tail = (head + count) % windowSize;
			indices[tail] = index;
			values[tail] = value;
			count++;

			if (index >= windowSize - 1)
			{
				yield return values[head];
			}

			index++;
		}
	}

	#endregion

	#region Pairwise

	/// <summary>
	/// Returns a sequence of pairs containing the previous and current elements.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is a tuple containing the previous and current elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>A source of n elements yields n - 1 pairs.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<(TSource Previous, TSource Current)> Pairwise<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		return PagedOperators.Wrap(source, PairwiseIterator(
			source, static (previous, current, _) => new ValueTask<(TSource Previous, TSource Current)>((previous, current))));
	}

	/// <summary>
	/// Applies a function to each pair of consecutive elements and returns the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="selector">A function to apply to each pair of consecutive elements (previous, current).</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> where each element is the result of applying the selector to consecutive pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>A source of n elements yields n - 1 results.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> Pairwise<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, TResult> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		return PagedOperators.Wrap(source, PairwiseIterator(
			source, (previous, current, _) => new ValueTask<TResult>(selector(previous, current))));
	}

	private static async IAsyncEnumerable<TResult> PairwiseIterator<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TSource, CancellationToken, ValueTask<TResult>> selector,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		TSource previous = default!;
		bool hasPrevious = false;

		await foreach (TSource current in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			if (hasPrevious)
			{
				yield return await selector(previous, current, cancellationToken).ConfigureAwait(false);
			}

			previous = current;
			hasPrevious = true;
		}
	}

	#endregion

	#region Scan

	/// <summary>
	/// Returns a sequence containing the seed followed by the progressive application of an accumulator function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TAccumulate">The type of the accumulator value.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="seed">The initial accumulator value.</param>
	/// <param name="func">An accumulator function to be invoked on each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TAccumulate}"/> containing the seed, then the running accumulator values.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or func is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The seed is emitted first, so a source of n elements yields n + 1 values, one more than the forwarded
	/// total count (Rx <c>Scan</c>, by contrast, does not emit the seed).</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TAccumulate> Scan<TSource, TAccumulate>(this IAsyncPagedEnumerable<TSource> source, TAccumulate seed, Func<TAccumulate, TSource, TAccumulate> func)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(func);

		async IAsyncEnumerable<TAccumulate> Iterator([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();

			TAccumulate accumulator = seed;
			yield return accumulator;

			await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				accumulator = func(accumulator, item);
				yield return accumulator;
			}
		}

		return PagedOperators.Wrap(source, Iterator());
	}

	/// <summary>
	/// Returns a sequence containing the progressive application of an accumulator function, starting with the first element.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="func">An accumulator function invoked with the running value and the next element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the running accumulator values.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or func is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The first element is emitted as is; a source of n elements yields n values.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Scan<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, TSource> func)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(func);

		return PagedOperators.Wrap(source, ScanIterator(
			source, (accumulator, item, _) => new ValueTask<TSource>(func(accumulator, item))));
	}

	private static async IAsyncEnumerable<TSource> ScanIterator<TSource>(
		IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		TSource accumulator = default!;
		bool hasAccumulator = false;

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			accumulator = hasAccumulator ? await func(accumulator, item, cancellationToken).ConfigureAwait(false) : item;
			hasAccumulator = true;
			yield return accumulator;
		}
	}

	#endregion
}
```

- [ ] **Step 4: Build and run — expected PASS**

```bash
dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
grep -n "LinkedList" System.AsyncPaged/System.Linq/WindowingExtensions.cs; echo "grep-exit=$?"
```
Expected: 0 warnings, 0 errors; all tests pass (the 8 `WindowingExtensionsTests` included); `grep-exit=1`.

- [ ] **Step 5: BREAKING-CHANGES and CHANGELOG**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section (directly above `## 10.0.15`):

```markdown
### `WindowedMin` and `WindowedMax` accept `null` values (Xpandables.AsyncPaged)

| Before | After |
|---|---|
| `Paged("b", null, "a").WindowedMin(2, s => s)` threw `NullReferenceException` | yields `[null, null]` |
| `WindowedMax(2, s => s)` on the same source threw | yields `["b", "a"]` |

The existing `where TValue : IComparable<TValue>` overloads now forward to new
`(…, IComparer<TValue>? comparer = null)` overloads without the constraint. Among values the comparer finds equal,
the most recent is returned, as before.

**Why.** The constrained overloads called `CompareTo` on the stored value, so a `null` value crashed. Comparisons
now go through `IComparer<TValue>` (`Comparer<TValue>.Default` unless one is given), as `Enumerable.Min`/`Max` do;
`Comparer<T>.Default` orders `null` before every other value.

**Migration.** Code that relied on the exception must filter the `null` values first, or pass a comparer that
orders them as needed.
```

Append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection of `CHANGELOG.md`:

```markdown
- **Fixed** `WindowedMin`/`WindowedMax` allocated one linked-list node per element and threw
  `NullReferenceException` on `null` values: the monotonic deque is a ring buffer allocated once per enumeration and
  compares through `IComparer<TValue>`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `WindowedMin`/`WindowedMax(source, windowSize, selector, IComparer<TValue>? comparer = null)`, without the
  `IComparable<TValue>` constraint.
- **Fixed** the windowing operators (`Window`, `WindowedSum`, `WindowedAverage`, `WindowedMin`, `WindowedMax`,
  `Pairwise`, `Scan`) did not dispose their source when disposed. Their documentation now states the pagination they
  forward, the checked overflow of the `int`/`long` sums, the rounding drift of the sliding `double` sum, and that
  `Scan(seed, func)` emits the seed first.
```

- [ ] **Step 6: Commit**

```bash
git add System.AsyncPaged/System.Linq/WindowingExtensions.cs System.AsyncPaged.Tests/WindowingExtensionsTests.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -F - <<'EOF'
Use a ring buffer for WindowedMin/Max and take a comparer

The monotonic deque no longer allocates a node per element; null values no longer
throw; every windowing operator wraps its source so disposal is forwarded.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 28: Windowing — cancellation-aware asynchronous overloads

**Files:**
- Modify: `System.AsyncPaged/System.Linq/WindowingExtensions.cs` (4 insertions)
- Create/Test: `System.AsyncPaged.Tests/WindowingAsyncOverloadTests.cs`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: the private cores of Task 27 (`WindowedSumIterator`, `WindowedExtremumIterator`, `PairwiseIterator`, `ScanIterator`), `PagedOperators.Wrap`.
- Produces (public, additive, 8 overloads; with Task 27's two comparer overloads these are the spec's "+10 Lot 5 overloads"):
  `WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<int>> selector)` and the `long` and `double` forms;
  `WindowedAverage<TSource>(…, Func<TSource, CancellationToken, ValueTask<double>> selector)`;
  `WindowedMin/WindowedMax<TSource, TValue>(…, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue>? comparer = null)`;
  `Pairwise<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TResult>> selector)`;
  `Scan<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func)`.

- [ ] **Step 1: Write the tests** — create `System.AsyncPaged.Tests/WindowingAsyncOverloadTests.cs` (UTF-8 with BOM, CRLF):

```csharp
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Lot 5: the cancellation-aware asynchronous overloads of the windowing operators give the same results as
/// their synchronous forms, receive the enumeration's token and dispose their source.
/// </summary>
public sealed class WindowingAsyncOverloadTests
{
    private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
        items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

    [Fact]
    public async Task AsyncOverloads_MatchTheSyncOverloads()
    {
        var random = new Random(20260926);

        for (int length = 0; length <= 10; length++)
        {
            int[] values = [.. Enumerable.Range(0, length).Select(_ => random.Next(-50, 50))];
            IAsyncPagedEnumerable<int> source = Paged(values);

            for (int size = 1; size <= length + 1; size++)
            {
                Assert.Equal(
                    await source.WindowedSum(size, x => x).ToListAsync(),
                    await source.WindowedSum(size, (x, _) => ValueTask.FromResult(x)).ToListAsync());
                Assert.Equal(
                    await source.WindowedSum(size, x => (long)x).ToListAsync(),
                    await source.WindowedSum(size, (x, _) => ValueTask.FromResult((long)x)).ToListAsync());
                Assert.Equal(
                    await source.WindowedSum(size, x => (double)x).ToListAsync(),
                    await source.WindowedSum(size, (x, _) => ValueTask.FromResult((double)x)).ToListAsync());
                Assert.Equal(
                    await source.WindowedAverage(size, x => (double)x).ToListAsync(),
                    await source.WindowedAverage(size, (x, _) => ValueTask.FromResult((double)x)).ToListAsync());
                Assert.Equal(
                    await source.WindowedMin(size, x => x).ToListAsync(),
                    await source.WindowedMin(size, (x, _) => ValueTask.FromResult(x)).ToListAsync());
                Assert.Equal(
                    await source.WindowedMax(size, x => x).ToListAsync(),
                    await source.WindowedMax(size, (x, _) => ValueTask.FromResult(x)).ToListAsync());
            }

            Assert.Equal(
                await source.Pairwise((a, b) => b - a).ToListAsync(),
                await source.Pairwise((a, b, _) => ValueTask.FromResult(b - a)).ToListAsync());
            Assert.Equal(
                await source.Scan((a, b) => a + b).ToListAsync(),
                await source.Scan((a, b, _) => ValueTask.FromResult(a + b)).ToListAsync());
        }
    }

    [Fact]
    public async Task AsyncMinMax_UseTheGivenComparer()
    {
        IComparer<int> reversed = Comparer<int>.Create((left, right) => right.CompareTo(left));
        IAsyncPagedEnumerable<int> source = Paged(5, 1, 4, 2, 8, 3);

        Assert.Equal([5, 4, 4, 8, 8], await source.WindowedMin(2, (x, _) => ValueTask.FromResult(x), reversed).ToListAsync());
        Assert.Equal([1, 1, 2, 2, 3], await source.WindowedMax(2, (x, _) => ValueTask.FromResult(x), reversed).ToListAsync());
    }

    [Fact]
    public async Task AsyncSelectors_ReceiveTheEnumerationToken()
    {
        await AssertSeesToken(probe => Paged(1, 2).WindowedSum(1, (x, ct) => probe.Touch(ct, x)));
        await AssertSeesToken(probe => Paged(1, 2).WindowedSum(1, (x, ct) => probe.Touch(ct, (long)x)));
        await AssertSeesToken(probe => Paged(1, 2).WindowedSum(1, (x, ct) => probe.Touch(ct, (double)x)));
        await AssertSeesToken(probe => Paged(1, 2).WindowedAverage(1, (x, ct) => probe.Touch(ct, (double)x)));
        await AssertSeesToken(probe => Paged(1, 2).WindowedMin(1, (x, ct) => probe.Touch(ct, x)));
        await AssertSeesToken(probe => Paged(1, 2).WindowedMax(1, (x, ct) => probe.Touch(ct, x)));
        await AssertSeesToken(probe => Paged(1, 2).Pairwise((a, b, ct) => probe.Touch(ct, a + b)));
        await AssertSeesToken(probe => Paged(1, 2).Scan((a, b, ct) => probe.Touch(ct, a + b)));
    }

    [Fact]
    public async Task AsyncOverloads_DisposeTheirSource()
    {
        Func<IAsyncPagedEnumerable<int>, IAsyncDisposable>[] operators =
        [
            s => s.WindowedSum(2, (x, _) => ValueTask.FromResult(x)),
            s => s.WindowedSum(2, (x, _) => ValueTask.FromResult((long)x)),
            s => s.WindowedSum(2, (x, _) => ValueTask.FromResult((double)x)),
            s => s.WindowedAverage(2, (x, _) => ValueTask.FromResult((double)x)),
            s => s.WindowedMin(2, (x, _) => ValueTask.FromResult(x)),
            s => s.WindowedMax(2, (x, _) => ValueTask.FromResult(x)),
            s => s.Pairwise((a, b, _) => ValueTask.FromResult(a + b)),
            s => s.Scan((a, b, _) => ValueTask.FromResult(a + b)),
        ];

        foreach (Func<IAsyncPagedEnumerable<int>, IAsyncDisposable> apply in operators)
        {
            var source = new DisposalCountingSource(1, 2, 3);

            await apply(source).DisposeAsync();

            Assert.Equal(1, source.DisposeCount);
        }
    }

    [Fact]
    public void AsyncOverloads_ValidateArgumentsWhenCalled()
    {
        IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => source.WindowedSum(0, (x, _) => ValueTask.FromResult(x)));
        Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
            () => source.WindowedMin(2, (Func<int, CancellationToken, ValueTask<int>>)null!)).ParamName);
        Assert.Equal("func", Assert.Throws<ArgumentNullException>(
            () => source.Scan((Func<int, int, CancellationToken, ValueTask<int>>)null!)).ParamName);
    }

    /// <summary>
    /// Enumerates with the probe's token; the probe cancels that token from inside the selector and records
    /// whether the token the selector received observed it (true for the token itself or a token linked to it).
    /// </summary>
    private static async Task AssertSeesToken<T>(Func<TokenProbe, IAsyncPagedEnumerable<T>> build)
    {
        using var probe = new TokenProbe();
        try
        {
            await foreach (T _ in build(probe).WithCancellation(probe.Token))
            {
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelling mid-enumeration may stop it; only what the selector saw matters here.
        }

        Assert.True(probe.Observed, "The selector did not receive the enumeration's cancellation token.");
    }

    private sealed class TokenProbe : IDisposable
    {
        private readonly CancellationTokenSource _source = new();

        public CancellationToken Token => _source.Token;

        public bool Observed { get; private set; }

        public ValueTask<TValue> Touch<TValue>(CancellationToken received, TValue value)
        {
            _source.Cancel();
            Observed |= received.IsCancellationRequested;
            return ValueTask.FromResult(value);
        }

        public void Dispose() => _source.Dispose();
    }

    private sealed class DisposalCountingSource(params int[] items) : IAsyncPagedEnumerable<int>
    {
        private readonly IAsyncPagedEnumerable<int> _inner = items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

        public int DisposeCount { get; private set; }

        public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            _inner.GetAsyncEnumerator(cancellationToken);

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            _inner.GetPaginationAsync(cancellationToken);

        public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }
}
```

- [ ] **Step 2: Run — expected FAIL**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~WindowingAsyncOverloadTests"
```
Expected: build errors such as `CS1593: Delegate 'Func<int, int>' does not take 2 arguments` and `CS0411` — the
asynchronous overloads do not exist.

- [ ] **Step 3: Insert the overloads** in `System.AsyncPaged/System.Linq/WindowingExtensions.cs` (each block goes
directly above the quoted line, followed by one empty line):

Above `	private static async IAsyncEnumerable<TValue> WindowedSumIterator<TSource, TValue>(`:

```csharp
	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and a cancellation-aware asynchronous value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The running sum uses checked arithmetic: an overflow throws <see cref="OverflowException"/> during
	/// enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<int> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<int>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, selector, average: false));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and a cancellation-aware asynchronous value selector for <see cref="long"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The running sum uses checked arithmetic: an overflow throws <see cref="OverflowException"/> during
	/// enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<long> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<long>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, selector, average: false));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and a cancellation-aware asynchronous value selector for <see cref="double"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The sum slides: each step subtracts the leaving value and adds the entering one, so floating-point
	/// rounding errors accumulate over long sequences instead of being recomputed per window.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<double>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, selector, average: false));
	}

	/// <summary>
	/// Computes a windowed average over the sequence using the specified window size and a cancellation-aware asynchronous value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the average of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The average is the sliding sum divided by <paramref name="windowSize"/>; the sliding sum accumulates
	/// floating-point rounding errors over long sequences.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedAverage<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<double>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedSumIterator(source, windowSize, selector, average: true));
	}
```

Above `	private static async IAsyncEnumerable<TValue> WindowedExtremumIterator<TSource, TValue>(`:

```csharp
	/// <summary>
	/// Computes a windowed minimum over the sequence using the specified window size, a cancellation-aware asynchronous value selector and a comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a value from each element; it receives the enumeration's cancellation token.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the minimum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer of <paramref name="windowSize"/> slots,
	/// allocated once per enumeration. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(source, windowSize, selector, comparer ?? Comparer<TValue>.Default, maximum: false));
	}

	/// <summary>
	/// Computes a windowed maximum over the sequence using the specified window size, a cancellation-aware asynchronous value selector and a comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a value from each element; it receives the enumeration's cancellation token.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the maximum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer of <paramref name="windowSize"/> slots,
	/// allocated once per enumeration. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMax<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(source, windowSize, selector, comparer ?? Comparer<TValue>.Default, maximum: true));
	}
```

Above `	private static async IAsyncEnumerable<TResult> PairwiseIterator<TSource, TResult>(`:

```csharp
	/// <summary>
	/// Applies a cancellation-aware asynchronous function to each pair of consecutive elements and returns the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="selector">An asynchronous function to apply to each pair of consecutive elements (previous, current); it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> where each element is the result of applying the selector to consecutive pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>A source of n elements yields n - 1 results.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> Pairwise<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TResult>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		return PagedOperators.Wrap(source, PairwiseIterator(source, selector));
	}
```

Above `	private static async IAsyncEnumerable<TSource> ScanIterator<TSource>(`:

```csharp
	/// <summary>
	/// Returns a sequence containing the progressive application of a cancellation-aware asynchronous accumulator function, starting with the first element.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="func">An asynchronous accumulator function invoked with the running value and the next element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the running accumulator values.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or func is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>The first element is emitted as is; a source of n elements yields n values.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Scan<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(func);

		return PagedOperators.Wrap(source, ScanIterator(source, func));
	}
```

The lambda arity keeps every call unambiguous: `x => …` binds the synchronous forms, `(x, ct) => …` the new ones
(`Pairwise`/`Scan`: 2 vs 3 parameters).

- [ ] **Step 4: Build, run, check the pagination sentence**

```bash
dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
python - <<'EOF'
import glob, re
bad = 0
for f in sorted(glob.glob('System.AsyncPaged/System.Linq/*.cs')):
    s = open(f, encoding='utf-8-sig').read()
    ops = len(re.findall(r'^\tpublic static (?:IAsyncPagedEnumerable|IOrderedAsyncPagedEnumerable)<', s, re.M))
    doc = s.count("exposes the source's pagination unchanged")
    print(f, ops, doc)
    bad += ops != doc
print('MISMATCH' if bad else 'OK')
EOF
```
Expected: 0 warnings, 0 errors; all tests pass (5 new); the script prints `OK`, with `WindowingExtensions.cs 21 21`.

- [ ] **Step 5: CHANGELOG** — append to the `### Xpandables.AsyncPaged — System.AsyncPaged review` subsection:

```markdown
- **Added** cancellation-aware asynchronous overloads of the windowing operators: `WindowedSum` (`int`, `long`,
  `double`) and `WindowedAverage` with `Func<TSource, CancellationToken, ValueTask<…>>`, `WindowedMin`/`WindowedMax`
  with `Func<TSource, CancellationToken, ValueTask<TValue>>` and an optional comparer, `Pairwise` with
  `Func<TSource, TSource, CancellationToken, ValueTask<TResult>>` and `Scan` with
  `Func<TSource, TSource, CancellationToken, ValueTask<TSource>>`. The selector receives the enumeration's token.
```

- [ ] **Step 6: Commit**

```bash
git add System.AsyncPaged/System.Linq/WindowingExtensions.cs System.AsyncPaged.Tests/WindowingAsyncOverloadTests.cs CHANGELOG.md
git commit -F - <<'EOF'
Add cancellation-aware async overloads to the windowing operators

WindowedSum, WindowedAverage, WindowedMin, WindowedMax, Pairwise and Scan take a
(item, token) => ValueTask selector that receives the enumeration token.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 29: Overload-level BCL coverage test

**Files:**
- Modify (replace content): `System.AsyncPaged.Tests/BclOperatorCoverageTests.cs`

**Interfaces:**
- Consumes: `System.Linq.AsyncEnumerable` (shared framework), every exported static class of `Xpandables.AsyncPaged`.
- Produces: `BclOperatorCoverageTests.EveryDeferredBclOverload_HasAPagedCounterpart`,
  `BclOperatorCoverageTests.DeferredOverloadDiscovery_FindsTheKnownSurface` (replacing the two name-level tests).

The key reimplements spec 4.3 over reflection: name, method arity, receiver kind (`S` for `IAsyncEnumerable<>` /
`IAsyncPagedEnumerable<>`, `O` for the ordered interfaces) with its type argument, then ref kind and type of every
later parameter; method type parameters render as `!!ordinal`; parameter names, defaults and nullable annotations
are ignored (reflection does not see them in `Type`).

- [ ] **Step 1: Replace the file content** of `System.AsyncPaged.Tests/BclOperatorCoverageTests.cs` with:

```csharp
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Guards the invariant that makes the paged LINQ operators safe: every <b>deferred</b> overload of
/// <see cref="AsyncEnumerable"/> has a paged counterpart with the same CLR shape.
/// </summary>
/// <remarks>
/// The paged overloads win overload resolution only where one exists for the exact shape used:
/// anywhere one is missing, the call silently binds the BCL and returns a plain
/// <see cref="IAsyncEnumerable{T}"/>, dropping the pagination. The key is the one of the paged-operator
/// generator (spec 4.3): name, method arity, receiver kind and type argument, then the ref kind and type
/// of every later parameter, method type parameters written <c>!!ordinal</c>; parameter names,
/// defaults and nullable annotations are ignored. A failure names each missing overload: regenerate
/// <c>System.AsyncPaged/System.Linq/Generated</c> (drift test in System.Generators.Tests with
/// <c>XPANDABLES_REGENERATE=1</c>) or declare it by hand.
/// </remarks>
public sealed class BclOperatorCoverageTests
{
    [Fact]
    public void EveryDeferredBclOverload_HasAPagedCounterpart()
    {
        HashSet<string> paged = [.. PagedOverloads().Select(Key)];

        List<string> missing = [.. DeferredBclOverloads()
            .Select(Key)
            .Where(key => !paged.Contains(key))
            .Order(StringComparer.Ordinal)];

        Assert.True(
            missing.Count == 0,
            "These AsyncEnumerable overloads have no paged counterpart, so calling them on a paged "
            + "sequence silently degrades it to IAsyncEnumerable<T>:" + Environment.NewLine
            + string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void DeferredOverloadDiscovery_FindsTheKnownSurface()
    {
        // Guards the reflection filter itself: 93 overloads over 41 names in the .NET 10 ref packs
        // (10.0.10 and 10.0.12). A new BCL operator changes these numbers on purpose: update them
        // together with the regenerated paged overloads.
        List<MethodInfo> discovered = [.. DeferredBclOverloads()];

        Assert.Equal(93, discovered.Count);
        Assert.Equal(41, discovered.Select(method => method.Name).Distinct().Count());
        Assert.Equal(93, discovered.Select(Key).Distinct().Count());
    }

    private static IEnumerable<MethodInfo> DeferredBclOverloads() =>
        typeof(AsyncEnumerable)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.GetParameters() is [var receiver, ..]
                && ReceiverKind(receiver.ParameterType, typeof(IAsyncEnumerable<>), typeof(IOrderedAsyncEnumerable<>)) is not null
                && ReceiverKind(method.ReturnType, typeof(IAsyncEnumerable<>), typeof(IOrderedAsyncEnumerable<>)) is not null);

    private static IEnumerable<MethodInfo> PagedOverloads() =>
        typeof(IAsyncPagedEnumerable<>).Assembly.GetExportedTypes()
            .Where(type => type is { IsAbstract: true, IsSealed: true })
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetParameters() is [var receiver, ..]
                && ReceiverKind(receiver.ParameterType, typeof(IAsyncPagedEnumerable<>), typeof(IOrderedAsyncPagedEnumerable<>)) is not null);

    private static string? ReceiverKind(Type type, Type plain, Type ordered)
    {
        if (!type.IsGenericType)
        {
            return null;
        }

        Type definition = type.GetGenericTypeDefinition();
        return definition == plain ? "S" : definition == ordered ? "O" : null;
    }

    /// <summary>Same key for a BCL overload and a paged overload of the same CLR shape.</summary>
    private static string Key(MethodInfo method)
    {
        ParameterInfo[] parameters = method.GetParameters();
        Type receiver = parameters[0].ParameterType;
        string kind = ReceiverKind(receiver, typeof(IAsyncEnumerable<>), typeof(IOrderedAsyncEnumerable<>))
            ?? ReceiverKind(receiver, typeof(IAsyncPagedEnumerable<>), typeof(IOrderedAsyncPagedEnumerable<>))!;

        IEnumerable<string> rest = parameters.Skip(1).Select(parameter =>
            (parameter.ParameterType.IsByRef ? parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref " : string.Empty)
            + Render(parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType));

        return $"{method.Name}`{method.GetGenericArguments().Length}({kind}<{Render(receiver.GetGenericArguments()[0])}>"
            + string.Concat(rest.Select(part => ", " + part)) + ")";
    }

    private static string Render(Type type)
    {
        if (type.IsGenericMethodParameter)
        {
            return "!!" + type.GenericParameterPosition;
        }

        if (type.IsArray)
        {
            return Render(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        if (type.IsGenericType)
        {
            string definition = type.GetGenericTypeDefinition().FullName!;
            return definition[..definition.IndexOf('`', StringComparison.Ordinal)]
                + "<" + string.Join(", ", type.GetGenericArguments().Select(Render)) + ">";
        }

        return type.FullName!;
    }
}
```

- [ ] **Step 2: Run — expected PASS**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~BclOperatorCoverageTests"
```
Expected: 2 passed. Proof it can fail (dry run on the pre-review code): the first test failed and listed exactly
the four MISS overloads —
`OrderBy`2(S<!!0>, System.Func<!!0, System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<!!1>>, System.Collections.Generic.IComparer<!!1>)`,
the same for `OrderByDescending`, and `ThenBy`/`ThenByDescending` with `O<!!0>` — while the discovery test found
93 overloads over 41 names. If Step 2 fails here, an earlier task left an overload ungenerated: regenerate with the
drift test (`XPANDABLES_REGENERATE=1`, see Task 31's Generators README text) or fix the hand-written ThenBy family.

- [ ] **Step 3: Full run and commit**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
git add System.AsyncPaged.Tests/BclOperatorCoverageTests.cs
git commit -F - <<'EOF'
Check BCL coverage per overload instead of per name

The key is the paged-operator generator's CLR-shape key, so a missing overload of an
existing name (the four async ordering gaps) now fails the test.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: all tests pass; only `?? .claude/`.

---

### Task 30: Public-API snapshot (baseline from the pre-review commit, then the reviewed API)

**Files:**
- Create: `System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt` (commit 1: baseline; commit 2: reviewed API)
- Create/Test: `System.AsyncPaged.Tests/PublicApiSnapshotTests.cs`
- Modify: `System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj` (test-only `PublicApiGenerator` 11.5.4, `AssemblyMetadata`)
- Modify: `.gitignore` (one line)
- Scratch (not committed): `$SCRATCH/PublicApiSnapshotTests.cs`, `$SCRATCH/csproj-edit.py`, `$SCRATCH/api-diff-check.py`, `$SCRATCH/api-baseline/`

**Interfaces:**
- Consumes: the assembly `Xpandables.AsyncPaged` (via `typeof(IAsyncPagedEnumerable<>)`); nuget.org package
  `PublicApiGenerator` 11.5.4 (netstandard2.0; verified with `dotnet add package` and a run on net10.0).
- Produces: test `PublicApiSnapshotTests.PublicApi_MatchesTheApprovedSnapshot`; assembly metadata key
  `AsyncPagedTestsSourceDir`; the approved file; the baseline commit (call it `BASE`, used by Task 32).

Snapshot format: PublicApiGenerator output with `IncludeAssemblyAttributes = false` (versions/build metadata are
not API) and `DenyNamespacePrefixes = []` (its default hides every `System.*` namespace, i.e. the whole library),
followed by a line `// Members hidden with [EditorBrowsable(EditorBrowsableState.Never)] (PublicApiGenerator omits the attribute):`
and one sorted line per hidden public member (`[EditorBrowsable(Never)] <type>: <member>`), because PublicApiGenerator
hard-codes `EditorBrowsableAttribute` in its skip list. Newlines are normalised; the received file is written with CRLF.
The C# 14 extension block `ArgumentType` renders as `get_ArgumentType<T>(…)` plus an `extension<T>(…)` block —
stable across builds (checked twice).

- [ ] **Step 1: Check no baseline exists yet**

```bash
git log --oneline -- System.AsyncPaged.Tests/PublicApi; echo "---"; git merge-base master HEAD
git diff --stat "$(git merge-base master HEAD)" d2a41fd6 -- System.AsyncPaged System.AsyncPaged.Tests
```
Expected: nothing before `---`; the merge-base `38c7d61406bc6ae28315590f6c813a8bb8eb074f`; an empty `--stat`
(the pre-review library is identical at the merge-base and at the spec commit `d2a41fd6`). If the log shows a
baseline commit already, skip Steps 2–5 and use that commit as `BASE`.

- [ ] **Step 2: Write the scratch tools**

`$SCRATCH/PublicApiSnapshotTests.cs` (this exact file is also committed in Step 6):

```csharp
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;

using PublicApiGenerator;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the public API of Xpandables.AsyncPaged (spec 4.8). On a mismatch the test writes
/// <c>PublicApi/Xpandables.AsyncPaged.received.txt</c> next to the approved file and fails: review the
/// difference, then copy the received file over the approved one.
/// </summary>
/// <remarks>
/// PublicApiGenerator never prints <see cref="EditorBrowsableAttribute"/>, so the members hidden with
/// <c>[EditorBrowsable(EditorBrowsableState.Never)]</c> are listed after the API, one line each.
/// Assembly attributes are left out: they carry versions and build metadata, not API.
/// </remarks>
public sealed class PublicApiSnapshotTests
{
    private const string ApprovedFileName = "Xpandables.AsyncPaged.approved.txt";
    private const string ReceivedFileName = "Xpandables.AsyncPaged.received.txt";

    [Fact]
    public void PublicApi_MatchesTheApprovedSnapshot()
    {
        string directory = Path.Combine(TestsSourceDirectory(), "PublicApi");
        string approvedPath = Path.Combine(directory, ApprovedFileName);
        string receivedPath = Path.Combine(directory, ReceivedFileName);

        string received = Snapshot(typeof(IAsyncPagedEnumerable<>).Assembly);
        string approved = File.Exists(approvedPath) ? Normalize(File.ReadAllText(approvedPath)) : string.Empty;

        if (string.Equals(received, approved, StringComparison.Ordinal))
        {
            File.Delete(receivedPath);
            return;
        }

        Directory.CreateDirectory(directory);
        File.WriteAllText(receivedPath, received.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(true));
        Assert.Fail(
            $"The public API of Xpandables.AsyncPaged differs from {approvedPath}. Review {receivedPath} "
            + "(for example with `git diff --no-index`); if every difference is intended, copy it over the approved file.");
    }

    private static string Snapshot(Assembly assembly)
    {
        string api = assembly.GeneratePublicApi(new ApiGeneratorOptions
        {
            IncludeAssemblyAttributes = false,
            DenyNamespacePrefixes = [],
        });

        IEnumerable<string> hidden = assembly.GetExportedTypes()
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(member => member.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never })
            .Select(member => $"[EditorBrowsable(Never)] {member.DeclaringType!.FullName}: {member}")
            .Order(StringComparer.Ordinal);

        return Normalize(
            api
            + "\n// Members hidden with [EditorBrowsable(EditorBrowsableState.Never)] (PublicApiGenerator omits the attribute):\n"
            + string.Join("\n", hidden));
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd() + "\n";

    private static string TestsSourceDirectory() =>
        typeof(PublicApiSnapshotTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "AsyncPagedTestsSourceDir")
            .Value!;
}
```

`$SCRATCH/csproj-edit.py` (adds the package and the metadata attribute; fails loudly if an anchor moved):

```python
import sys
p = sys.argv[1] + '/System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj'
s = open(p, encoding='utf-8-sig').read()
a = '    <PackageReference Include="xunit" Version="2.9.3" />'
assert s.count(a) == 1
s = s.replace(a, '    <PackageReference Include="PublicApiGenerator" Version="11.5.4" />\n' + a)
b = '''  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>'''
assert s.count(b) == 1
s = s.replace(b, b + '''

  <ItemGroup>
    <AssemblyAttribute Include="System.Reflection.AssemblyMetadataAttribute">
      <_Parameter1>AsyncPagedTestsSourceDir</_Parameter1>
      <_Parameter2>$(MSBuildThisFileDirectory)</_Parameter2>
    </AssemblyAttribute>
  </ItemGroup>''')
open(p, 'w', encoding='utf-8-sig').write(s)
```

`$SCRATCH/api-diff-check.py` (compares two snapshots with the spec's "Expected public-API diff"):

```python
"""Compare two Xpandables.AsyncPaged public-API snapshots against the spec's "Expected public-API diff".

Usage: python api-diff-check.py <baseline.txt> <approved.txt>
Exit code 0 and "RESULT: PASS" when the difference is exactly the expected one.
"""
import re
import sys
from collections import Counter

MODIFIERS = {'public', 'static', 'override', 'virtual', 'abstract', 'readonly', 'sealed', 'new', 'async', 'extern', 'unsafe', 'protected', 'const'}


def balanced(text):
    return text.count('<') == text.count('>') and text.count('(') == text.count(')')


def parse(path):
    members, hidden, types = [], [], set()
    namespace = current = None
    lines = open(path, encoding='utf-8-sig').read().replace('\r\n', '\n').split('\n')
    for line in lines:
        if line.startswith('[EditorBrowsable(Never)] '):
            match = re.match(r'^\[EditorBrowsable\(Never\)\] ([^:]+): \S+ (\w+)[\[(]', line)
            hidden.append((match.group(1), match.group(2)))
        elif line.startswith('namespace '):
            namespace = line[len('namespace '):].strip()
        elif line.startswith('    ') and not line.startswith('     ') and line.strip() not in ('{', '}'):
            name = re.search(r'(?:class|struct|interface|enum|record) (\w+)', line)
            current = f'{namespace}.{name.group(1)}' if name else f'{namespace}.?'
            types.add(current)
        elif line.startswith('            where ') and members:
            members[-1] = (members[-1][0], members[-1][1] + ' ' + line.strip())
        elif line.startswith('        ') and not line.startswith('         ') and line.strip() not in ('{', '}'):
            members.append((current, line.strip()))
    return members, hidden, types


def name_and_return(text):
    for match in re.finditer(r'(\w+)(<[\w, ]*>)?\(', text):
        prefix = text[:match.start()]
        if balanced(prefix):
            type_params = [p.strip() for p in (match.group(2) or '<>')[1:-1].split(',') if p.strip()]
            ret = ' '.join(word for word in prefix.split() if word not in MODIFIERS)
            for index, param in enumerate(type_params):
                ret = re.sub(rf'\b{re.escape(param)}\b', f'!!{index}', ret)
            return match.group(1), ret
    match = re.search(r'(\w+) \{', text)
    return (match.group(1) if match else text), ''


def main(baseline_path, approved_path):
    old, old_hidden, old_types = parse(baseline_path)
    new, new_hidden, new_types = parse(approved_path)
    ok = True

    def check(label, actual, expected):
        nonlocal ok
        state = 'ok' if actual == expected else 'MISMATCH'
        ok &= actual == expected
        print(f'[{state}] {label}')
        if actual != expected:
            print('    expected:', dict(sorted(expected.items())))
            print('    actual:  ', dict(sorted(actual.items())))

    check('types unchanged', Counter({t: 1 for t in new_types ^ old_types}), Counter())

    old_set, new_set = Counter(old), Counter(new)
    removed = old_set - new_set
    added = new_set - old_set
    key = lambda item: (item[0].split('.')[-1], name_and_return(item[1])[0])

    old_names = Counter(key(m) for m in old)
    new_names = Counter(key(m) for m in new)
    check('no member removed (per type and name)', old_names - new_names, Counter())
    check('members added (per type and name)', new_names - old_names, EXPECTED_ADDED)

    changed = Counter(key(m) for m in removed.elements())
    check('members whose signature line changed (per type and name)', changed, EXPECTED_CHANGED)

    old_returns = Counter((m[0], *name_and_return(m[1])) for m in old)
    new_returns = Counter((m[0], *name_and_return(m[1])) for m in new)
    lost = old_returns - new_returns
    check('no return type changed (type, name, return with type parameters as ordinals)',
          Counter({f'{t}.{n} -> {r}': c for (t, n, r), c in lost.items()}), Counter())

    check('members hidden with EditorBrowsable(Never), added',
          Counter((t.split('.')[-1], n) for t, n in new_hidden) - Counter((t.split('.')[-1], n) for t, n in old_hidden),
          EXPECTED_HIDDEN)
    check('no hidden member un-hidden',
          Counter(old_hidden) - Counter(new_hidden), Counter())

    print(f'{sum(removed.values())} signature lines removed, {sum(added.values())} added')
    print('RESULT:', 'PASS' if ok else 'FAIL')
    return 0 if ok else 1


EXPECTED_ADDED = Counter({
    ('OrderingExtensions', 'OrderBy'): 1, ('OrderingExtensions', 'OrderByDescending'): 1,
    ('OrderingExtensions', 'ThenBy'): 1, ('OrderingExtensions', 'ThenByDescending'): 1,
    ('WindowingExtensions', 'WindowedSum'): 3, ('WindowingExtensions', 'WindowedAverage'): 1,
    ('WindowingExtensions', 'WindowedMin'): 2, ('WindowingExtensions', 'WindowedMax'): 2,
    ('WindowingExtensions', 'Pairwise'): 1, ('WindowingExtensions', 'Scan'): 1,
    ('AsyncPagedEnumerable', 'Create'): 1,
})

EXPECTED_CHANGED = Counter({
    ('AggregationExtensions', 'AggregateBy'): 4, ('AggregationExtensions', 'CountBy'): 2,
    ('SetExtensions', 'Concat'): 1, ('SetExtensions', 'DefaultIfEmpty'): 1, ('SetExtensions', 'Distinct'): 1,
    ('SetExtensions', 'DistinctBy'): 1, ('SetExtensions', 'Except'): 1, ('SetExtensions', 'Intersect'): 1,
    ('SetExtensions', 'Union'): 1, ('SetExtensions', 'Zip'): 4,
    ('SetByExtensions', 'ExceptBy'): 2, ('SetByExtensions', 'IntersectBy'): 2, ('SetByExtensions', 'UnionBy'): 2,
    ('GroupingExtensions', 'GroupBy'): 11,
    ('JoinExtensions', 'GroupJoin'): 3, ('JoinExtensions', 'Join'): 3,
    ('OuterJoinExtensions', 'LeftJoin'): 2, ('OuterJoinExtensions', 'RightJoin'): 2,
    ('ProjectionExtensions', 'Select'): 1,
    ('TransformationExtensions', 'SelectMany'): 7,
    ('OrderingExtensions', 'Order'): 1, ('OrderingExtensions', 'OrderDescending'): 1,
    ('OrderingExtensions', 'OrderBy'): 1, ('OrderingExtensions', 'OrderByDescending'): 1,
    ('OrderingExtensions', 'ThenBy'): 1, ('OrderingExtensions', 'ThenByDescending'): 1,
    ('IAsyncPagedEnumerableStrategyExtensions', 'WithManualPagination'): 1,
    ('IAsyncPagedEnumerableStrategyExtensions', 'WithPageAwarePagination'): 1,
    ('IAsyncPagedEnumerableStrategyExtensions', 'WithItemAwarePagination'): 1,
})

EXPECTED_HIDDEN = Counter({
    ('SetExtensions', 'Distinct'): 1, ('SetExtensions', 'DistinctBy'): 1, ('SetExtensions', 'Union'): 1,
    ('SetExtensions', 'Intersect'): 1, ('SetExtensions', 'Except'): 1,
    ('GroupingExtensions', 'GroupBy'): 3, ('JoinExtensions', 'Join'): 1, ('JoinExtensions', 'GroupJoin'): 1,
    ('OrderingExtensions', 'Order'): 1, ('OrderingExtensions', 'OrderDescending'): 1,
    ('OrderingExtensions', 'OrderBy'): 1, ('OrderingExtensions', 'OrderByDescending'): 1,
    ('OrderingExtensions', 'ThenBy'): 1, ('OrderingExtensions', 'ThenByDescending'): 1,
    ('PaginationExtensions', 'Where'): 1, ('PaginationExtensions', 'TakeWhile'): 1, ('PaginationExtensions', 'SkipWhile'): 1,
    ('IAsyncPagedEnumerableStrategyExtensions', 'WithNoStrategy'): 1,
    ('IAsyncPagedEnumerableStrategyExtensions', 'WithPerPageStrategy'): 1,
    ('IAsyncPagedEnumerableStrategyExtensions', 'WithPerItemStrategy'): 1,
})

if __name__ == '__main__':
    sys.exit(main(sys.argv[1], sys.argv[2]))
```

- [ ] **Step 3: Produce the baseline from the pre-review code**

```bash
mkdir -p "$SCRATCH/api-baseline"
git archive "$(git merge-base master HEAD)" | tar -x -C "$SCRATCH/api-baseline"
python "$SCRATCH/csproj-edit.py" "$SCRATCH/api-baseline"
cp "$SCRATCH/PublicApiSnapshotTests.cs" "$SCRATCH/api-baseline/System.AsyncPaged.Tests/"
( cd "$SCRATCH/api-baseline" && dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release \
    -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PublicApiSnapshotTests" )
wc -l "$SCRATCH/api-baseline/System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.received.txt"
tail -1 "$SCRATCH/api-baseline/System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.received.txt"
```
Expected: the test FAILS (no approved file) and writes the received file: `423` lines, the last line being the
`// Members hidden …` header with no member after it (the pre-review library hides nothing publicly).

- [ ] **Step 4: Commit the baseline alone**

```bash
mkdir -p System.AsyncPaged.Tests/PublicApi
cp "$SCRATCH/api-baseline/System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.received.txt" \
   System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt
git add System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt
git commit -F - <<'EOF'
Add the pre-review public-API baseline of Xpandables.AsyncPaged

Generated with PublicApiGenerator from the merge-base; the snapshot test that
maintains it follows in the next commit.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git rev-parse HEAD
git status --porcelain
```
Expected: the printed hash is `BASE` (write it down; Task 32 uses it); status shows only `?? .claude/`. No test
reads the file yet, so the build stays green.

- [ ] **Step 5: Add the snapshot test to the repository**

```bash
python "$SCRATCH/csproj-edit.py" .
cp "$SCRATCH/PublicApiSnapshotTests.cs" System.AsyncPaged.Tests/PublicApiSnapshotTests.cs
printf '\r\n# Public-API snapshot output written on a mismatch (System.AsyncPaged.Tests/PublicApiSnapshotTests.cs)\r\nSystem.AsyncPaged.Tests/PublicApi/*.received.txt\r\n' >> .gitignore
git diff System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj
```
Expected diff: `+    <PackageReference Include="PublicApiGenerator" Version="11.5.4" />` above the xunit reference, and a new
`<ItemGroup>` with `AssemblyMetadataAttribute` (`AsyncPagedTestsSourceDir`, `$(MSBuildThisFileDirectory)`) after the
`<Using Include="Xunit" />` group. Save `PublicApiSnapshotTests.cs` as UTF-8 with BOM, CRLF (check with `file System.AsyncPaged.Tests/PublicApiSnapshotTests.cs`;
if it reports neither BOM nor CRLF, convert with `sed -i 's/$/\r/' System.AsyncPaged.Tests/PublicApiSnapshotTests.cs` and add the BOM with
`printf '\xef\xbb\xbf' | cat - System.AsyncPaged.Tests/PublicApiSnapshotTests.cs > "$SCRATCH/t.cs" && mv "$SCRATCH/t.cs" System.AsyncPaged.Tests/PublicApiSnapshotTests.cs`).

- [ ] **Step 6: Run — expected FAIL, then compare with the spec**

```bash
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false --filter "FullyQualifiedName~PublicApiSnapshotTests"
python "$SCRATCH/api-diff-check.py" System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt \
       System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.received.txt
git diff --no-index --stat System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.received.txt
```
Expected: the test FAILS (the API differs from the baseline); the checker prints `[ok]` on every line and
`RESULT: PASS`. What each check asserts (spec 4.8 "Expected public-API diff"):
- `types unchanged` and `no member removed` — nothing removed, no declaring type changed;
- `no return type changed` — return types compared with method type parameters as ordinals (so `TSource`→`TFirst`
  renames do not count);
- `members added` = `OrderingExtensions` OrderBy/OrderByDescending/ThenBy/ThenByDescending +1 each (3.4),
  `WindowingExtensions` WindowedSum +3, WindowedAverage +1, WindowedMin +2, WindowedMax +2, Pairwise +1, Scan +1
  (Lot 5), `AsyncPagedEnumerable.Create` +1 (1.3);
- `members whose signature line changed` = the 47 SIG rows (AggregateBy 4, CountBy 2, Concat, DefaultIfEmpty,
  Distinct, DistinctBy, Except, Intersect, Union, Zip 4, ExceptBy 2, IntersectBy 2, UnionBy 2, GroupBy 8, GroupJoin 2,
  Join 2, LeftJoin 2, RightJoin 2, Select 1, SelectMany 7) + the 6 ordered signatures + the 5 EXTRA losing `notnull`
  (GroupBy 3, Join, GroupJoin) + the 3 `With*Pagination` receivers = 61;
- `members hidden … added` = the 19 forwarders + 3 aliases (22 lines).
`partial` and the `[Conditional]` owner attribute never appear. If a check says `MISMATCH`, read its
`expected`/`actual` lines: every extra or missing item is a defect of the task owning that API (fix it there, in its
own commit) or a change the spec did not foresee (stop and report it); never edit the checker's expectations to pass.

- [ ] **Step 7: Approve and run — expected PASS**

```bash
cp System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.received.txt System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt
dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
ls System.AsyncPaged.Tests/PublicApi
```
Expected: all tests pass; the folder holds only `Xpandables.AsyncPaged.approved.txt` (the passing test deletes the
received file).

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged.Tests/PublicApiSnapshotTests.cs System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj \
  System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt .gitignore
git commit -F - <<'EOF'
Snapshot the public API of Xpandables.AsyncPaged

PublicApiGenerator (test-only) plus the members hidden with EditorBrowsable(Never);
the diff against the baseline commit is the spec's expected public-API diff.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 31: Documentation — READMEs, MIGRATION, CHANGELOG and pending-adjustments completeness

**Files:**
- Modify: `System.AsyncPaged/README.md`, `System.Generators/README.md`, `MIGRATION.md`, `BREAKING-CHANGES.md` (intro line),
  `CHANGELOG.md`, `docs/superpowers/pending-adjustments.md`
- Possibly modify: `System.AsyncPaged/System.AsyncPaged.csproj` (version, Step 1)

**Interfaces:**
- Consumes: everything above; `$SCRATCH` (solution builds).
- Produces: documentation only.

- [ ] **Step 1: Version**

```bash
grep -n "<Version>\|<AssemblyVersion>\|<FileVersion>\|<PackageVersion>" System.AsyncPaged/System.AsyncPaged.csproj
```
Expected: `10.1.0`, `10.1.0.0`, `10.1.0.0`, `10.1.0`. If it still shows `10.0.15`, replace
```xml
    <Version>10.0.15</Version>
    <AssemblyVersion>10.0.15.0</AssemblyVersion>
    <FileVersion>10.0.15.0</FileVersion>
    <PackageVersion>10.0.15</PackageVersion>
```
with
```xml
    <Version>10.1.0</Version>
    <AssemblyVersion>10.1.0.0</AssemblyVersion>
    <FileVersion>10.1.0.0</FileVersion>
    <PackageVersion>10.1.0</PackageVersion>
```
and add the CHANGELOG bullet `- **Changed** the version of Xpandables.AsyncPaged to 10.1.0.`

- [ ] **Step 2: `System.AsyncPaged/README.md`**

(a) In section `## 📄 Pagination`, replace the two lines
```csharp
// Access pagination state
var pagination = paged.Pagination;
```
with
```csharp
// Access pagination state
Pagination pagination = await paged.GetPaginationAsync();
```

(b) Replace everything from the line `## 🔗 LINQ Extensions` up to (not including) the line `## 🔄 JSON Serialization`,
together with the `---` separator line just above `## 🔄 JSON Serialization`, by:

````markdown
## 🔗 LINQ Extensions

The library provides LINQ operators in the `System.Linq` namespace for `IAsyncPagedEnumerable<T>`.

### Aligned with `System.Linq.AsyncEnumerable`

Every deferred operator of `System.Linq.AsyncEnumerable` (.NET 10) has a paged overload with **the same signature**
— names, parameter names, defaults, nullability — with the receiver and the return type made paged, and **the same
behaviour**: argument validation, `ParamName`, exceptions, enumeration order, laziness, `null` keys. 89 of them are
generated from the BCL surface (see System.Generators' README, "Paged operators"); `ThenBy`/`ThenByDescending` are
written by hand. A few older overloads that duplicate one of them (for example `Distinct()` or the comparer-less
`GroupBy`) are kept for binary compatibility, hidden from IntelliSense, and forward to it.

```csharp
using System.Linq;

IAsyncPagedEnumerable<Order> source = GetOrdersAsync();

// Still IAsyncPagedEnumerable<T> at every step — no suffix, no cast.
IAsyncPagedEnumerable<string> report = source
    .Where(o => o.Total > 100)
    .OrderByDescending(o => o.CreatedOn)
    .ThenBy(o => o.Total)
    .Select(o => $"{o.Id}: {o.Total}");

Pagination pagination = await report.GetPaginationAsync();
```

**Why the paged overload is chosen.** The paged classes live in `System.Linq`, like `AsyncEnumerable`, so one
`using System.Linq;` brings both into the same candidate set. A paged overload is the BCL signature with a more
derived receiver, so C# overload resolution prefers it — no cast, no ambiguity. It is not chosen when you call
`AsyncEnumerable.Where(paged, …)` statically, when the receiver's static type is `IAsyncEnumerable<T>`, or when a
closer extension (your own namespace, a `using static`) wins first.

| Category | Operators |
| --- | --- |
| Filtering / projection | `Where`, `Select`, `SelectMany`, `Cast`, `OfType`, `Index` |
| Partitioning | `Take` (count and `Range`), `Skip`, `TakeLast`, `SkipLast`, `TakeWhile`, `SkipWhile`, `Chunk` |
| Ordering | `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending` (sync and async keys), `Reverse`, `Shuffle` |
| Set operations | `Distinct`, `DistinctBy`, `Union`, `UnionBy`, `Intersect`, `IntersectBy`, `Except`, `ExceptBy`, `Concat`, `Append`, `Prepend`, `DefaultIfEmpty`, `Zip` |
| Joins | `Join`, `GroupJoin`, `LeftJoin`, `RightJoin` |
| Grouping / aggregation | `GroupBy`, `CountBy`, `AggregateBy` |
| Windowing (no BCL equivalent) | `Window`, `WindowedSum`, `WindowedAverage`, `WindowedMin`, `WindowedMax` (optional `IComparer<T>`), `Pairwise`, `Scan` — each with a cancellation-aware `(item, cancellationToken) => ValueTask<…>` form except `Window` and `Scan(seed, func)` |

```csharp
IAsyncPagedEnumerable<Customer> enriched = source
    .Select(async (Order o, CancellationToken ct) => await LoadCustomerAsync(o.CustomerId, ct));

IOrderedAsyncPagedEnumerable<Order> byCustomer = source
    .OrderBy(async (o, ct) => await LoadRegionAsync(o.CustomerId, ct))
    .ThenBy(o => o.CreatedOn);
```

### Ordering and `ThenBy`

`OrderBy`, `OrderByDescending`, `Order` and `OrderDescending` (sync or async keys) return
`IOrderedAsyncPagedEnumerable<T>`, which is what makes `ThenBy`/`ThenByDescending` available. Ordering is the BCL's:
stable, every key computed once per element — including `ThenBy`'s key, which runs for every element and not only
to break ties. The ordered sequence keeps the source's pagination strategy along the chain.

> **Note:** ordering, `Reverse`, `Shuffle` and `RightJoin` buffer the whole sequence before yielding; `Take(Range)`
> counted from the end keeps a bounded look-ahead.

### Pagination through operators

Operators never recompute pagination. The returned sequence exposes the source's pagination unchanged. It describes
the source query, not the items this operator yields:

| Family | Operators | Items yielded vs forwarded `TotalCount` |
| --- | --- | --- |
| Count-preserving (1:1) | `Select`, `Cast`, `Index`, `Reverse`, ordering, `Shuffle`, `Scan(func)`, `GroupJoin` | consistent |
| Filtering | `Where`, `OfType`, `TakeWhile`, `SkipWhile`, `Take`, `Skip`, `TakeLast`, `SkipLast`, `Distinct(By)`, `Except(By)`, `Intersect(By)` | fewer: `TotalCount` overstates |
| Shortened by construction | `Zip` (shorter input), `Pairwise` (n−1), `Window`/`Windowed*` (n−w+1) | fewer |
| Growing | `Concat`, `Union(By)`, `Prepend`, `Append`, `SelectMany`, `Scan(seed, func)` (n+1), `DefaultIfEmpty` | more: `TotalCount` understates |
| Re-shaped | `Chunk`, `GroupBy`, `CountBy`, `AggregateBy`, `Join`, `LeftJoin` | counts source items, not groups or rows |
| Driven by another sequence | `RightJoin` | unrelated |

With two sequences (`Concat`, `Union`, `Zip`, joins) only the receiver's pagination is used. Results use
`PaginationStrategy.Manual`, except the ordered sequence and `Skip(0)`/`SkipLast(0)` (which return the source itself).
When the count of what an operator yields matters, materialize: `await sequence.MaterializeAsync()` reports
`Pagination.FromTotalCount(itemCount)`.

### Disposal

`IAsyncPagedEnumerable<T>` is `IAsyncDisposable`. Every operator result disposes its paged receiver when it is
disposed (once, however many times you call it), so disposing the end of a chain releases the root — an HTTP
response, a `PipeReader`, a database reader. The other sequences of an operator (`second`, `inner`, …) are not
disposed, as in the BCL. Consequently, two results built from one source share it:

```csharp
var cheap = orders.Where(o => o.Total < 10);
var dear = orders.Where(o => o.Total > 1000);
await cheap.DisposeAsync();   // disposes `orders`: `dear` can no longer be enumerated
```

Dispose the source (or the last result) once you are done with every branch.

Terminal operators return a scalar, so there is no pagination to preserve and the BCL versions are
used directly:

```csharp
List<Order> list = await source.ToListAsync();
Order[] array = await source.ToArrayAsync();
var dict = await source.ToDictionaryAsync(o => o.Id);
var lookup = await source.ToLookupAsync(o => o.CustomerId);
```

---
````

(c) In section `## 🔄 JSON Serialization`, replace the code block's lines
```csharp
// Deserialize from PipeReader
IAsyncPagedEnumerable<T> result = await JsonSerializer.DeserializeAsyncPaged<T>(
    pipeReader, jsonTypeInfo);

// From HttpContent (requires Xpandables.AsyncPaged)
var items = await httpContent.ReadFromPagedJsonAsync<T>(jsonTypeInfo);
```
with
```csharp
// Deserialize from PipeReader or Stream (a Stream is owned and released when the sequence is disposed)
IAsyncPagedEnumerable<T?> result = JsonSerializer.DeserializeAsyncPagedEnumerable(pipeReader, jsonTypeInfo);

// From HttpContent
IAsyncPagedEnumerable<T?> items = httpContent.ReadFromJsonAsAsyncPagedEnumerable(jsonTypeInfo);
```

(d) Replace the section from `## 🏗️ IQueryable Integration` up to (not including) the `---` line before
`## 📦 Package Contents` by:

````markdown
## 🏗️ IQueryable Integration

`AsyncPagedEnumerable.Create(query, …)` removes `Skip`/`Take` from the query to count the total, and reads the page
from them. Pass an asynchronous count delegate so the count does not block a thread on a database provider; it
receives the query without `Skip`/`Take`:

```csharp
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

IQueryable<Order> query = dbContext.Orders
    .Where(o => o.Status == "Active")
    .OrderBy(o => o.Id)
    .Skip(40)
    .Take(20);

IAsyncPagedEnumerable<Order> page = AsyncPagedEnumerable.Create(
    query,
    (countQuery, ct) => new ValueTask<long>(countQuery.LongCountAsync(ct)));

Pagination pagination = await page.GetPaginationAsync(); // PageSize 20, CurrentPage 3, TotalCount = all active orders
```

`AsyncPagedEnumerable.Create(query)` without the delegate counts with `LongCount()`, which blocks the calling thread
on a database provider.
````

Check the names used against the code:
```bash
grep -n "totalCountAsync" System.AsyncPaged/AsyncPagedEnumerable.cs | head -3
grep -n "ReadFromJsonAsAsyncPagedEnumerable\|DeserializeAsyncPagedEnumerable<TValue>" System.AsyncPaged/System.Text.Json/*.cs | head -4
```
Expected: the `Create(IQueryable<T> query, Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync, …)`
overload of Lot 1.3 and both JSON methods exist.

- [ ] **Step 3: `System.Generators/README.md`**

(a) In `## 📋 Overview`, after the bullet starting `- **ServiceRegistrationGenerator**`, add:
```markdown
- **PagedOperatorGenerator** is a repository tool, not a shipped generator: it writes the paged LINQ overloads of Xpandables.AsyncPaged. See [Paged operators](#-paged-operators-repository-tool).
```

(b) Insert directly above the `---` line that precedes `## 📦 Package Contents`:

````markdown
## 🧭 Paged operators (repository tool)

`PagedOperatorGenerator` writes the paged LINQ overloads of **Xpandables.AsyncPaged**: for every deferred operator
of `System.Linq.AsyncEnumerable` it emits the same signature with an `IAsyncPagedEnumerable<T>` receiver and return
type, whose body calls the BCL operator and wraps the result.

**It is not a registered generator.** The class carries no `[Generator]` attribute, so although the
Xpandables.Generators package contains it, no consumer's compiler ever runs it, and no library of this repository
references System.Generators. Xpandables.AsyncPaged builds from the committed files
`System.AsyncPaged/System.Linq/Generated/{Class}.PagedOperators.g.cs`.

**Who runs it: the drift test** in `System.Generators.Tests` (`PagedOperatorGeneratorTests`). It compiles the
sources of `System.AsyncPaged/` (without `Generated/`) against the running .NET's `System.Linq.AsyncEnumerable`, runs
the generator, checks that the result compiles, and compares the generated files with the committed ones. A
hand-written overload with the same CLR shape always wins: the generator skips it. Which class receives an operator
is set by `[OwnsPagedOperators("Name", …)]` on the owning `partial` class (a `[Conditional]` attribute, absent from
the compiled assembly).

**Regenerating** — after changing a hand-written overload or moving to a newer .NET SDK:

```bash
XPANDABLES_REGENERATE=1 dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
```
```powershell
$env:XPANDABLES_REGENERATE = '1'
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false -p:BuildProjectReferences=false --filter "FullyQualifiedName~PagedOperatorGeneratorTests.GeneratedPagedOperators_MatchTheCommittedFiles"
Remove-Item Env:XPANDABLES_REGENERATE
```

`-p:BuildProjectReferences=false` lets the test run while Xpandables.AsyncPaged does not compile (a hand-written
overload removed, its generated replacement not written yet): the test project reaches the library through
System.Handlers, and the flag reuses the assemblies of the last successful build (build the test project normally
once before). The flag also skips building the library: build `System.AsyncPaged` again afterwards.

The test rewrites every generated file (CRLF, UTF-8), deletes stale ones, and passes. Review and commit the `.g.cs`
diff; the Xpandables.AsyncPaged build, its BCL coverage test and its public-API snapshot confirm the result. Without
the variable the test only compares, and fails on any difference.

| ID | Meaning (all Usage, Error; reported only inside the drift test) |
|----|---------|
| `XPG001` | A BCL operator has no paged overload and cannot be generated: declare it by hand in System.AsyncPaged/System.Linq |
| `XPG002` | A class owning paged operators is not `partial` |
| `XPG003` | A required type (`AsyncEnumerable`, the paged interfaces, the owner attribute) was not found |
| `XPG004` | An operator name is claimed by two owning classes |
````

(c) In the `## 📦 Package Contents` table add the row
`| (see the class's namespace) | PagedOperatorGenerator (IIncrementalGenerator, not registered: never runs in a consumer build) |`,
replacing `(see the class's namespace)` with the namespace printed by
`grep -h "^namespace" System.Generators/PagedOperatorGenerator.cs`.

(d) Check the facts the text states:
```bash
grep -n "\[Generator" System.Generators/PagedOperator*.cs; echo "grep-exit=$?"
grep -n "XPG00[1-4]" System.Generators/AnalyzerReleases.Unshipped.md
grep -n "XPANDABLES_REGENERATE\|AsyncPagedSourceDir" System.Generators.Tests/*.cs System.Generators.Tests/*.csproj | head
```
Expected: `grep-exit=1`; four `XPG00n | Usage | Error` rows; the drift test reads `XPANDABLES_REGENERATE` and the
csproj defines `AsyncPagedSourceDir`. If the drift test class is not named `PagedOperatorGeneratorTests`, use its real
name in the two filter commands of the inserted text.

- [ ] **Step 4: BREAKING-CHANGES completeness**

(a) The `## 10.1.0` intro paragraph currently reads "Xpandables.Net and Xpandables.Generators 10.1.0 (System.Net review)."
If it does not yet name Xpandables.AsyncPaged, replace its first sentence by
"Xpandables.Net, Xpandables.Generators (System.Net review) and Xpandables.AsyncPaged (System.AsyncPaged review) 10.1.0."
(keep the second sentence about pending adjustments).

(b) List the AsyncPaged entries:
```bash
awk '/^### `MimeTypes` matches extensions case-insensitively/{f=1;next} /^## 10.0.15/{f=0} f && /^### /' BREAKING-CHANGES.md
```
Expected: one heading for each of the spec Lot 6 subjects — named-argument renames (3.1); `ParamName`/validation
order (B21–B22); negative counts (B1–B4); ordering key evaluation incl. ThenBy (B6–B11); enumeration order (B12–B14);
null keys (B15–B16); AggregateBy exception type (B17); Grouping type (B18); SelectMany null (B19); Take(Range)
streaming (B20); `OrderBy(async)` return type (3.4); disposal forwarding and fan-out (3.5); `MaterializeAsync`
pagination values (Task 26); `WindowedMin/Max` null values (Task 27); literal-`null` ambiguity of `Create` (1.3); plus
`With*Pagination` receiver (Task 26) and any Lot 1/2 entry the earlier tasks added. A missing subject is a defect of
the task that made the change: write its entry now from the spec row, in the existing Before/After, **Why**,
**Migration** format, in a separate commit before continuing. Subjects that Tasks 15–24 document per operator family
(`ParamName`/validation order, enumeration order, null keys) count as present when a family heading names them. The
named-argument renames are the exception: the spec asks for one old → new table and Step 5's MIGRATION row points to
"the rename table", so if no single entry holds every rename, add `### Paged LINQ operators: parameter renames (named
arguments)` with one table (operator | old name | new name) collected from the Before/After tables of the Task 16–23
entries, in that separate commit.

- [ ] **Step 5: `MIGRATION.md`** — insert directly above the line `## Overview of Changes` (and below the `---` that
closes the 10.1.0 Xpandables.Net section; if there is no such `---`, insert one line `---` and an empty line first):

```markdown
## Migrating to Xpandables.AsyncPaged 10.1.0

| Changed | Do instead |
|---|---|
| Named arguments with the old parameter names no longer compile: `other:` (set operations, `*By`, `Zip`, `Concat`), `comparer:` on `AggregateBy`/`CountBy`, `selectorAsync:`, `collectionSelector:`/`asyncCollectionSelector:` on `SelectMany`, a receiver named `source:` on `Concat`/`Except`/`Intersect`/`Union`/`*By`/`Zip`/`Join`/`GroupJoin`/`LeftJoin`/`RightJoin` | Use the `System.Linq.AsyncEnumerable` names: `second:`, `keyComparer:`, `selector:`, `first:`/`outer:` (see the rename table in BREAKING-CHANGES.md) |
| `ArgumentNullException.ParamName` was `source`, `other`, `selectorAsync`, …; key selectors were validated before the source | `ParamName` is the BCL name (`first`, `second`, `outer`, `selector`, …) and the source is validated first; update code or tests that inspect it |
| `Take`/`TakeLast` with a negative count threw `ArgumentOutOfRangeException`; `Skip`/`SkipLast` threw too | `Take`/`TakeLast(-n)` yield an empty sequence, `Skip`/`SkipLast(-n)` return the source; validate the count yourself where a negative value is a bug |
| Ordering called key selectors and comparers about 2·n·log n times; `ThenBy`'s key ran only to break ties | Each key runs once per element, `ThenBy`'s for every element: make secondary keys total (no throwing on elements that never tie) and free of side effects |
| `Except`/`ExceptBy` enumerated `second` first; `Join`/`GroupJoin`/`LeftJoin` enumerated `inner` first; `RightJoin` enumerated the paged source first | The receiver (for `RightJoin`: `inner`) is pulled first, and an empty one never enumerates the other sequence: do not rely on the other sequence being enumerated |
| `GroupBy` threw on a `null` key; the join operators threw on `null` keys | A `null` key forms its own group; `null` keys never match (`GroupJoin`: empty group, `LeftJoin`: `(outer, default)`, `RightJoin`: `(default, inner)`); filter `null` keys first if you relied on the exception |
| Synchronous `AggregateBy` with a `null` key threw `InvalidOperationException` | Catch `ArgumentNullException` (`ParamName` `"key"`) |
| `GroupBy` groups were records (value equality) over a mutable `List<T>`, also passed to `resultSelector` | Groups use reference equality and are read-only (`NotSupportedException` on mutation): copy with `[.. group]` before mutating, compare keys and contents explicitly |
| A `SelectMany` selector returning `null` threw `InvalidOperationException` | It throws `NullReferenceException`: return an empty collection instead of `null` |
| `Take(Range)` with a from-end index buffered the whole source; `1..3` pulled one element too many | Streams with a bounded look-ahead; nothing to change unless you counted source pulls |
| `paged.OrderBy(async (x, ct) => …)` returned `IOrderedAsyncEnumerable<T>` (it bound the BCL) | Returns `IOrderedAsyncPagedEnumerable<T>`: type the variable `var` or `IOrderedAsyncPagedEnumerable<T>` |
| Operator results never disposed their paged source | Disposing a result disposes its source: when several results share one source, dispose the source once after every branch is done, not each branch |
| `MaterializeAsync()` reported `PageSize` = item count and `CurrentPage` 1 | Reports `Pagination.FromTotalCount(count)` (`PageSize` and `CurrentPage` 0): read `TotalCount`, or call `MaterializeAsync(pageSize, currentPage)` to describe a page |
| `WindowedMin`/`WindowedMax` threw `NullReferenceException` on `null` values | `null` is the smallest value (`Comparer<T>.Default`); filter nulls or pass an `IComparer<TValue>` |
| `AsyncPagedEnumerable.Create(query, null)` / `Create(query, null, null)` compiled | Ambiguous (CS0121) since the async-count overload exists: write `Create(query, cursorOptions: null)` or drop the argument |
| `WithManualPagination(enumerable: p)` (also `WithPageAwarePagination`, `WithItemAwarePagination`) | The receiver is named `source`; the aliases `WithNoStrategy`/`WithPerPageStrategy`/`WithPerItemStrategy` still work but are hidden — prefer the three `With*Pagination` methods |

See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md) 10.1.0 for the rationale of each row.

---
```
Then check that every heading printed in Step 4(b) has a row (search the table for its API name). A heading without
a row gets one, written the same way (what changed → what to do), before committing.

- [ ] **Step 6: CHANGELOG completeness**

```bash
git log --reverse --format='%h %s' "$(git merge-base master HEAD)"..HEAD
awk '/^### Xpandables.AsyncPaged — System.AsyncPaged review/{f=1;next} /^##/{f=0} f' CHANGELOG.md > "$SCRATCH/changelog-asyncpaged.md"
for k in "GetPaginationAsync" "Dispose" "JSON\|Json" "dispose their source\|disposes the source\|forward disposal\|disposal" \
         "ring buffer" "System.Linq.AsyncEnumerable\|BCL" "IOrderedAsyncEnumerable\|ordered" "EditorBrowsable" "10.1.0" \
         "OrderBy.*async\|asynchronous key" "cancellation-aware asynchronous overloads" "totalCountAsync\|count delegate"; do
  printf '%-60s %s\n' "$k" "$(grep -c -- "$k" "$SCRATCH/changelog-asyncpaged.md")"; done
```
Expected: every count ≥ 1, and each commit subject of the log is covered by a bullet. The spec's Lot 6 list maps to
the keywords: Fixed — Lot 1 (`GetPaginationAsync`, `Dispose`), Lot 2 (`JSON`), 3.5 (`disposal`), Lot 5 allocation
(`ring buffer`); Changed — alignment (`BCL`), ordered rebase (`ordered`), hidden overloads (`EditorBrowsable`), version
(`10.1.0`); Added — async ordering overloads (`OrderBy…async`), Lot 5 overloads (`cancellation-aware asynchronous
overloads`), async count `Create` (`totalCountAsync`). For a 0 count, add the corresponding bullet in the subsection
following the style of the others (the facts are in the spec section named above), and for a commit without a
bullet, add one describing that commit.

- [ ] **Step 7: pending-adjustments completeness**

(a) Rows required by the spec:
```bash
grep -n "AspNetCore.AsyncPaged/DependencyInjection/ServiceCollectionExtensions.cs:44\|AotProbe/Program.cs:164-169\|System.Handlers/ExceptionBehavior.cs:272" docs/superpowers/pending-adjustments.md
```
Expected: three rows. Add any missing one at the end of the table, verbatim from the spec section "Pending
adjustments in other libraries":
```markdown
| AspNetCore.AsyncPaged | AspNetCore.AsyncPaged/DependencyInjection/ServiceCollectionExtensions.cs:44 | doc "Adds asynchronous paged result support with Pagination headers" — no header is ever written (the pagination is in the JSON body, `AsyncPagedResult`) | Fix the doc (or implement the headers) during the AspNetCore.AsyncPaged review |
| AotProbe | AotProbe/Program.cs:164-169 | `paged.Where(…).OrderByDescending(…).ThenBy(…).Select(…)` now binds generated overloads and the rebased ordered type; ThenBy's key runs for every element (B10), output unchanged | No code change expected; re-publish the AOT probe and check zero IL warnings |
| System.Handlers | System.Handlers/ExceptionBehavior.cs:272 | `AsyncPagedEnumerable.Create(Impl(), PaginationAsync)` wraps `source` without forwarding its disposal, while the library now enforces the "wrappers forward disposal" contract (3.5) | Dispose `source` when the wrapper is disposed (e.g. own wrapper type, as `ScopedAsyncPagedEnumerable` does) |
```
If the file's intro still names only the System.Net review, change "caused by the System.Net (Xpandables.Net) 10.1.0
review" to "caused by the System.Net (Xpandables.Net) and System.AsyncPaged (Xpandables.AsyncPaged) 10.1.0 reviews".

(b) Errors the review causes elsewhere: build the solution and AotProbe at the merge-base and at HEAD, and diff the
error sets (other projects are not edited on this branch, so a pre-existing error keeps its file, line and code).
Write `$SCRATCH/build-errors.py`:

```python
"""Read MSBuild output on stdin; print each distinct 'Project/path/File.cs(line,col): error CODE', sorted."""
import re
import sys

SEPARATOR = r'(?:/|\x5c)'
PATTERN = re.compile(
    r'((?:AotProbe|AspNetCore\.\w+|System\.\w+(?:\.\w+)?)' + SEPARATOR + r'[^:(]*?\.cs)\((\d+),(\d+)\): error (\w+)')

errors = {
    f'{match.group(1).replace(chr(92), "/")}({match.group(2)},{match.group(3)}): error {match.group(4)}'
    for match in PATTERN.finditer(sys.stdin.read())
}
print('\n'.join(sorted(errors)))
```

```bash
mkdir -p "$SCRATCH/sol-base"
git archive "$(git merge-base master HEAD)" | tar -x -C "$SCRATCH/sol-base"
( cd "$SCRATCH/sol-base" && { dotnet build Xpandables.Net.slnx -c Release -p:GeneratePackageOnBuild=false; dotnet build AotProbe/AotProbe.csproj -c Release -p:GeneratePackageOnBuild=false; } 2>&1 ) | python "$SCRATCH/build-errors.py" > "$SCRATCH/errors-base.txt"
{ dotnet build Xpandables.Net.slnx -c Release -p:GeneratePackageOnBuild=false; dotnet build AotProbe/AotProbe.csproj -c Release -p:GeneratePackageOnBuild=false; } 2>&1 | python "$SCRATCH/build-errors.py" > "$SCRATCH/errors-head.txt"
cat "$SCRATCH/errors-base.txt"; echo "--- new at HEAD:"; comm -13 "$SCRATCH/errors-base.txt" "$SCRATCH/errors-head.txt"
```
Expected base errors (dry run, System.Net review leftovers already in pending-adjustments):
```
System.Events/DependencyInjection/IEventExtensions.cs(106,21): error CS0117
System.Events/DependencyInjection/IEventExtensions.cs(111,19): error CS0411
System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs(103,59): error CS0117
```
Every line under `--- new at HEAD:` outside System.AsyncPaged/System.AsyncPaged.Tests/System.Generators(.Tests) is
caused by this review: add one row per location (`| Project | File:line | API used | Replacement |`, replacement taken
from BREAKING-CHANGES/MIGRATION). Limit: projects depending on a failing one are not compiled — at the merge-base
AspNetCore.Net and AspNetCore.AsyncPaged (and their tests) are skipped because System.Events fails — so also run the
source scan:
```bash
grep -rnE "\.(With(Manual|PageAware|ItemAware)Pagination|WithNoStrategy|WithPer(Page|Item)Strategy|MaterializeAsync|WindowedM(in|ax)|GroupBy|GroupJoin|Join|LeftJoin|RightJoin|Take|Skip|TakeLast|SkipLast|SelectMany|AggregateBy)\(|(other|selectorAsync|collectionSelector|asyncCollectionSelector|enumerable):|AsyncPagedEnumerable\.Create\([^,]+, null" \
  --include=*.cs AspNetCore.AsyncPaged AspNetCore.Net System.Handlers System.Data System.Rests System.Events AotProbe | grep -v "/obj/"
```
Expected: only lines whose receiver is not an `IAsyncPagedEnumerable` (check each by reading its declaration), or the
AotProbe chain already recorded. Any paged call whose meaning changed (a B-row) gets a row.

- [ ] **Step 8: Commit**

```bash
git add System.AsyncPaged/README.md System.Generators/README.md MIGRATION.md BREAKING-CHANGES.md CHANGELOG.md \
  docs/superpowers/pending-adjustments.md System.AsyncPaged/System.AsyncPaged.csproj
git commit -F - <<'EOF'
Document the System.AsyncPaged review

READMEs (BCL alignment, pagination, disposal, async count, generator workflow),
the migration table, and completeness of the changelog and pending adjustments.

Co-Authored-By: <implementer model name> <noreply@anthropic.com>
EOF
git status --porcelain
```
Expected: only `?? .claude/`.

---

### Task 32: Final verification — Definition of done and a Native AOT probe

**Files:**
- Scratch only (not committed): `$SCRATCH/AotPagedProbe/AotPagedProbe.csproj`, `$SCRATCH/AotPagedProbe/Program.cs`

**Interfaces:**
- Consumes: `BASE` (Task 30 Step 4), `$SCRATCH/api-diff-check.py` (Task 30 Step 2), the whole library.
- Produces: nothing committed unless a check fails (then the fix goes, as its own commit, into the file of the task
  that owns it, with build and tests green). The whole-branch review is done by the controller, not here.

- [ ] **Step 1: DoD 1 — zero-warning builds**

```bash
dotnet build System.AsyncPaged/System.AsyncPaged.csproj -c Release -p:GeneratePackageOnBuild=false --no-incremental 2>&1 | tail -3
dotnet build System.Generators/System.Generators.csproj -c Release -p:GeneratePackageOnBuild=false --no-incremental 2>&1 | tail -3
```
Expected: each ends with `0 Warning(s)`, `0 Error(s)`.

- [ ] **Step 2: DoD 2 — all tests, drift test comparing (not rewriting)**

```bash
env -u XPANDABLES_REGENERATE dotnet test System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
env -u XPANDABLES_REGENERATE dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release -p:GeneratePackageOnBuild=false
git status --porcelain
```
Expected: `Passed!` with `Failed: 0` for both; status still only `?? .claude/` (the drift test rewrote nothing, the
snapshot test left no received file).

- [ ] **Step 3: DoD 3 — public-API diff against the baseline**

```bash
BASE=<hash from Task 30 Step 4>
git log --oneline -1 "$BASE" -- System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt
git show "$BASE":System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt > "$SCRATCH/base.txt"
git show HEAD:System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt > "$SCRATCH/head.txt"
python "$SCRATCH/api-diff-check.py" "$SCRATCH/base.txt" "$SCRATCH/head.txt"
git diff --stat "$BASE" HEAD -- System.AsyncPaged.Tests/PublicApi/
```
Expected: the log line is "Add the pre-review public-API baseline of Xpandables.AsyncPaged"; the checker ends with
`RESULT: PASS`; the stat touches only the approved file. (If `$SCRATCH/api-diff-check.py` is gone, recreate it from
Task 30 Step 2.)

- [ ] **Step 4: DoD 4–7 — greps**

```bash
grep -rn "RequiresUnreferencedCode\|RequiresDynamicCode" System.AsyncPaged --include=*.cs; echo "dod4-exit=$?"
grep -rln "System.Generators" --include=*.csproj . | sort
grep -n "\[Generator" System.Generators/PagedOperator*.cs; echo "dod5b-exit=$?"
echo "dod6a=$(sed -n '/^public sealed class AsyncPagedEnumerable<T>/,/^public sealed class AsyncPagedFactoryEnumerable<T>/p' System.AsyncPaged/AsyncPagedEnumerable.cs | grep -c SemaphoreSlim)"
grep -n "LinkedList" System.AsyncPaged/System.Linq/WindowingExtensions.cs; echo "dod6b-exit=$?"
ls System.AsyncPaged/System.Linq/Generated/
grep -c "^	public static " System.AsyncPaged/System.Linq/Generated/*.g.cs | awk -F: '{s+=$2; print} END {print "total", s}'
grep -c "exposes the source's pagination unchanged" System.AsyncPaged/System.Linq/Generated/*.g.cs | awk -F: '{s+=$2} END {print "sentences", s}'
```
Expected: `dod4-exit=1` with no line before it; the csproj list is exactly `./AotProbe/AotProbe.csproj`,
`./System.Data.Benchmarks/System.Data.Benchmarks.csproj`, `./System.Data.Tests/System.Data.Tests.csproj`,
`./System.Generators.Tests/System.Generators.Tests.csproj`, `./System.Handlers.Tests/System.Handlers.Tests.csproj`,
`./System.Handlers.UnitTests/System.Handlers.UnitTests.csproj` (no library); `dod5b-exit=1`; `dod6a=0` (DoD 6 is
about the class `AsyncPagedEnumerable<T>`; `AsyncPagedFactoryEnumerable<T>` in the same file keeps its
`SemaphoreSlim`, out of scope);
`dod6b-exit=1`; ten files `AggregationExtensions`, `GroupingExtensions`, `JoinExtensions`, `OrderingExtensions`,
`OuterJoinExtensions`, `PaginationExtensions`, `ProjectionExtensions`, `SetByExtensions`, `SetExtensions`,
`TransformationExtensions` `.PagedOperators.g.cs`; `total 89`; `sentences 89`. "No hand-written file declares an
overload whose key is generated" is proven by Step 1 (such a pair is error CS0111) and by the drift test's
output-compilation check.

- [ ] **Step 5: DoD 8–9 — version and documents**

```bash
grep -n "<Version>\|<AssemblyVersion>\|<FileVersion>\|<PackageVersion>" System.AsyncPaged/System.AsyncPaged.csproj
git diff --stat "$(git merge-base master HEAD)" HEAD -- BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md System.AsyncPaged/README.md \
  System.Generators/README.md System.Generators/AnalyzerReleases.Unshipped.md docs/superpowers/pending-adjustments.md
grep -n "Migrating to Xpandables.AsyncPaged 10.1.0" MIGRATION.md
grep -n "PagedOperatorGenerator" System.Generators/README.md | head -3
```
Expected: `10.1.0`, `10.1.0.0`, `10.1.0.0`, `10.1.0`; all seven files in the stat; one MIGRATION heading; README
mentions.

- [ ] **Step 6: Pagination sentence on every hand-written operator**

```bash
python - <<'EOF'
import glob, re
bad = 0
for f in sorted(glob.glob('System.AsyncPaged/System.Linq/*.cs')):
    s = open(f, encoding='utf-8-sig').read()
    ops = len(re.findall(r'^\tpublic static (?:IAsyncPagedEnumerable|IOrderedAsyncPagedEnumerable)<', s, re.M))
    doc = s.count("exposes the source's pagination unchanged")
    bad += ops != doc
print('MISMATCH' if bad else 'OK')
EOF
```
Expected: `OK`.

- [ ] **Step 7: Native AOT probe over System.AsyncPaged only**

The repository's AotProbe cannot be published (it references libraries still broken by the pending adjustments), so
this throwaway probe references only System.AsyncPaged.

`$SCRATCH/AotPagedProbe/AotPagedProbe.csproj`:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PublishAot>true</PublishAot>
    <TrimmerSingleWarn>false</TrimmerSingleWarn>
    <InvariantGlobalization>true</InvariantGlobalization>
    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="C:\Users\Kamersoft\Software\Xpandables.Net\System.AsyncPaged\System.AsyncPaged.csproj" />
  </ItemGroup>
</Project>
```

`$SCRATCH/AotPagedProbe/Program.cs`:
```csharp
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization;

// Throwaway Native AOT probe for Xpandables.AsyncPaged 10.1.0 (plan Task 32). Every check runs; the
// process prints each failure and exits 1 if there was any.
List<string> failures = [];

void Require(bool condition, string what)
{
	if (!condition)
	{
		failures.Add(what);
		Console.Error.WriteLine("FAIL: " + what);
	}
}

// 1. A paged operator chain stays paged, keeps the source pagination and yields the expected items.
IAsyncPagedEnumerable<int> numbers = Paged(5, 3, 8, 1, 9, 2, 7);

IAsyncPagedEnumerable<string> chain = numbers
	.Where(x => x > 1)
	.OrderBy(x => x % 2)
	.ThenBy(x => x)
	.Take(4)
	.Select(x => $"n{x}");
Require(string.Join(",", await chain.ToListAsync()) == "n2,n8,n3,n5", "Where/OrderBy/ThenBy/Take/Select");
Require((await chain.GetPaginationAsync()).TotalCount == 7, "chain forwards the source pagination");

IOrderedAsyncPagedEnumerable<int> asyncOrdered = numbers
	.OrderBy((x, ct) => ValueTask.FromResult(x % 2))
	.ThenByDescending((x, ct) => ValueTask.FromResult(x));
Require(string.Join(",", await asyncOrdered.ToListAsync()) == "8,2,9,7,5,3,1", "async OrderBy/ThenByDescending stay paged and ordered");

List<IGrouping<int, int>> groups = await numbers.GroupBy(x => x % 2).ToListAsync();
Require(groups.Count == 2 && groups.Single(g => g.Key == 1).Count() == 5, "GroupBy");

List<string> joined = await numbers
	.Join(new[] { 1, 2, 3 }.ToAsyncEnumerable(), x => x, y => y, (x, y) => $"{x}{y}")
	.ToListAsync();
Require(string.Join(",", joined) == "33,11,22", "Join");

Require(string.Join(",", await numbers.WindowedMin(3, x => x).ToListAsync()) == "3,1,1,1,2", "WindowedMin");
Require(string.Join(",", await numbers.WindowedMax(3, x => x, Comparer<int>.Default).ToListAsync()) == "8,8,9,9,9", "WindowedMax(comparer)");
Require(string.Join(",", await numbers.WindowedSum(2, (x, ct) => ValueTask.FromResult(x)).ToListAsync()) == "8,11,9,10,11,9", "WindowedSum(async)");
Require(string.Join(",", await Paged<string?>("b", null, "a").WindowedMin(2, s => s).ToListAsync()) == ",", "WindowedMin with null values");
Require(string.Join(",", await numbers.Pairwise((a, b, ct) => ValueTask.FromResult(b - a)).ToListAsync()) == "-2,5,-7,8,-7,5", "Pairwise(async)");
Require(string.Join(",", await numbers.Scan((a, b, ct) => ValueTask.FromResult(a + b)).ToListAsync()) == "5,8,16,17,26,28,35", "Scan(async)");

// 2. Disposal cascade: disposing the end of a chain disposes the root source exactly once.
var root = new CountingSource(1, 2, 3);
IAsyncPagedEnumerable<int> derived = root.Where(x => x > 1).Select(x => x * 2).WindowedSum(1, x => x);
Require(string.Join(",", await derived.ToListAsync()) == "4,6", "chain over a counting source");
await derived.DisposeAsync();
await derived.DisposeAsync();
Require(root.DisposeCount == 1, $"disposal cascade reached the root once (count {root.DisposeCount})");

// 3. Pagination JSON through the source-generated context.
Pagination pagination = Pagination.Create(pageSize: 2, currentPage: 3, totalCount: 7);
string paginationJson = JsonSerializer.Serialize(pagination, PaginationJsonContext.Default.Pagination);
Require(JsonSerializer.Deserialize(paginationJson, PaginationJsonContext.Default.Pagination) == pagination, "Pagination JSON round trip");

// 4. Paged JSON through the Stream APIs; the deserializer owns and releases the stream.
IAsyncPagedEnumerable<ProbeItem> items = AsyncPagedEnumerable.Create(
	new[] { new ProbeItem { Id = 1, Name = "first" }, new ProbeItem { Id = 2, Name = "second" } }.ToAsyncEnumerable(),
	_ => ValueTask.FromResult(Pagination.FromTotalCount(2)));

using var written = new MemoryStream();
await JsonSerializerExtensions.SerializeAsyncPaged(written, items, ProbeJsonContext.Default.ProbeItem);
byte[] payload = written.ToArray();

var fromStream = new TrackingStream(payload);
IAsyncPagedEnumerable<ProbeItem?> streamed = JsonDeserializerExtensions.DeserializeAsyncPagedEnumerable(fromStream, ProbeJsonContext.Default.ProbeItem);
Require((await streamed.GetPaginationAsync()).TotalCount == 2, "Stream: pagination read");
await streamed.DisposeAsync();
Require(fromStream.Disposed, "Stream: an unenumerated sequence releases its stream on DisposeAsync");

IAsyncPagedEnumerable<ProbeItem?> streamedAll = JsonDeserializerExtensions.DeserializeAsyncPagedEnumerable(new MemoryStream(payload), ProbeJsonContext.Default.ProbeItem);
List<ProbeItem?> readBack = await streamedAll.ToListAsync();
Require(readBack.Count == 2 && readBack[1]?.Name == "second", "Stream: items round trip");
await streamedAll.DisposeAsync();

// 5. Paged JSON through the PipeWriter / PipeReader APIs.
var pipe = new Pipe();
await JsonSerializerExtensions.SerializeAsyncPaged(pipe.Writer, items, ProbeJsonContext.Default.ProbeItem);
await pipe.Writer.CompleteAsync();
IAsyncPagedEnumerable<ProbeItem?> piped = JsonDeserializerExtensions.DeserializeAsyncPagedEnumerable(pipe.Reader, ProbeJsonContext.Default.ProbeItem);
List<ProbeItem?> pipedItems = await piped.ToListAsync();
Require(pipedItems.Count == 2 && pipedItems[0]?.Id == 1, "PipeReader: items round trip");
Require((await piped.GetPaginationAsync()).TotalCount == 2, "PipeReader: pagination read");
await piped.DisposeAsync();

await numbers.DisposeAsync();

Console.WriteLine(failures.Count == 0 ? "AotPagedProbe OK" : $"AotPagedProbe: {failures.Count} failure(s)");
return failures.Count == 0 ? 0 : 1;

static IAsyncPagedEnumerable<T> Paged<T>(params T[] values) => values.ToAsyncEnumerable().ToAsyncPagedEnumerable();

internal sealed class ProbeItem
{
	public int Id { get; set; }

	public string? Name { get; set; }
}

[JsonSerializable(typeof(ProbeItem))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;

internal sealed class TrackingStream(byte[] buffer) : MemoryStream(buffer)
{
	public bool Disposed { get; private set; }

	protected override void Dispose(bool disposing)
	{
		Disposed = true;
		base.Dispose(disposing);
	}
}

internal sealed class CountingSource(params int[] values) : IAsyncPagedEnumerable<int>
{
	private readonly IAsyncPagedEnumerable<int> _inner = values.ToAsyncEnumerable().ToAsyncPagedEnumerable();

	public int DisposeCount { get; private set; }

	public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		_inner.GetAsyncEnumerator(cancellationToken);

	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		_inner.GetPaginationAsync(cancellationToken);

	public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

	public ValueTask DisposeAsync()
	{
		DisposeCount++;
		return ValueTask.CompletedTask;
	}
}
```

It exercises: a `Where/OrderBy/ThenBy/Take/Select` chain, async `OrderBy`/`ThenByDescending`, `GroupBy`, `Join`,
`WindowedMin/Max/Sum` (sync, comparer, async, null values), async `Pairwise`/`Scan`; the disposal cascade to the root
(once, idempotent); `Pagination` through `PaginationJsonContext`; paged JSON through the Stream APIs (including the
stream released by `DisposeAsync` of an unenumerated sequence) and the `PipeWriter`/`PipeReader` APIs.

Publish (PowerShell, from `$SCRATCH/AotPagedProbe`; the environment workaround of `AotProbe/README.md` — this
machine's C++ workload lacks `vcvarsall.bat`; adjust the two version folders if they differ:
`ls "C:\Program Files\Microsoft Visual Studio\18\Enterprise\VC\Tools\MSVC"` and
`ls "C:\Program Files (x86)\Windows Kits\10\Lib"`):
```powershell
$msvc = "C:\Program Files\Microsoft Visual Studio\18\Enterprise\VC\Tools\MSVC\14.51.36231"
$sdk  = "C:\Program Files (x86)\Windows Kits\10\Lib\10.0.26100.0"
$env:PATH = "$msvc\bin\Hostx64\x64;$env:PATH"
$env:LIB  = "$msvc\lib\x64;$sdk\um\x64;$sdk\ucrt\x64"
dotnet publish -r win-x64 -c Release -p:IlcUseEnvironmentalTools=true -p:GeneratePackageOnBuild=false *> publish.log
"publish exit code: $LASTEXITCODE"
Select-String -Path publish.log -Pattern "warning IL\d{4}|error"
Select-String -Path publish.log -Pattern "Generating native code"
.\bin\Release\net10.0\win-x64\publish\AotPagedProbe.exe; "probe exit code: $LASTEXITCODE"
```
Expected: `publish exit code: 0`; no `warning IL….` and no `error` line; `Generating native code` present (a failed
publish emits no analysis, so the exit code and this line matter); the probe prints `AotPagedProbe OK` and
`probe exit code: 0`. A `FAIL:` line names the broken behaviour: fix it in the owning task's file (a separate commit,
green), republish, rerun. (Dry run on the pre-review code, async ordering lines removed: publish exit 0, zero IL
warnings, and exactly two failures — "disposal cascade reached the root once (count 0)" and "Stream: an unenumerated
sequence releases its stream on DisposeAsync" — i.e. the 3.5 and Lot 2 #3 bugs this review fixes.)

- [ ] **Step 8: Report** — list each step with its result. Nothing is committed by this task when everything passes.

---

### Notes for the plan assembler

**Names chosen here (not fixed by the spec)**
- Test classes/files: `ExtraOverloadTests` (`Extra_<Operator>_<Case>` tests; private helpers `HiddenMethods`,
  `Describe`, nested `DisposalCountingSource`), `WindowingExtensionsTests`, `WindowingAsyncOverloadTests`,
  `PublicApiSnapshotTests.PublicApi_MatchesTheApprovedSnapshot`; `BclOperatorCoverageTests` keeps its class/file name
  with new methods `EveryDeferredBclOverload_HasAPagedCounterpart` and `DeferredOverloadDiscovery_FindsTheKnownSurface`.
- Private windowing cores: `WindowedSumIterator` (generic over `INumber<TValue>`, one core for the 3 sums and the
  average), `WindowedExtremumIterator` (min/max via `bool maximum`), `PairwiseIterator`, `ScanIterator`. Synchronous
  overloads call the async cores through `(x, _) => new ValueTask<T>(selector(x))` (no allocation per element; the
  allocation test confirms: ~0 bytes per element).
- Assembly metadata key `AsyncPagedTestsSourceDir` (test csproj), mirroring the spec's `AsyncPagedSourceDir` of the
  generator tests; `.gitignore` entry `System.AsyncPaged.Tests/PublicApi/*.received.txt`.
- Package: `PublicApiGenerator` **11.5.4** (latest on nuget.org at dry-run time, netstandard2.0, ran on net10.0).
- Scratch tools: `$SCRATCH/csproj-edit.py`, `$SCRATCH/api-diff-check.py`, `$SCRATCH/build-errors.py`,
  `$SCRATCH/AotPagedProbe/`.

**Ambiguities resolved**
- PublicApiGenerator hard-codes `System.ComponentModel.EditorBrowsableAttribute` in its skip list, so the spec's
  "`[EditorBrowsable(Never)]` on 19 EXTRA forwarders and 3 aliases" would be invisible; the test appends a sorted
  section listing hidden members by reflection. Its default `DenyNamespacePrefixes` (`System`, `Microsoft`) hides the
  whole library, hence `DenyNamespacePrefixes = []`. Assembly attributes are excluded (version churn).
- Snapshot ordering: the spec wants the baseline first; this section commits it at the start of Task 30 from the
  merge-base (`38c7d614`, library identical to `d2a41fd6`), then the reviewed API in the next commit. `BASE` = that
  first commit. If the assembler moves the baseline earlier in the plan, keep Task 30 Steps 2–4 there unchanged and
  start Task 30 at Step 5.
- "Expected public-API diff" made checkable: `api-diff-check.py` counts per (class, method name) — 15 added, 61
  changed signature lines (47 SIG + 6 ordered + 5 `notnull` EXTRA + 3 `With*`), 22 hidden, nothing removed, no return
  type changed (type parameters normalised to ordinals). It proves shape, not every token; Task 30 Step 6 also shows the
  raw `git diff --no-index`.
- EXTRA forwarders: `Union/Intersect/Except(source, other)` and `Join/GroupJoin` validate their own arguments first so
  their `ParamName` stays `source`/`other` (these EXTRA overloads keep their names; the spec lists them as compat
  "none"). `Where/TakeWhile/SkipWhile(Func<T, ValueTask<bool>>)` validate `predicate` (it is captured in a closure).
- `ArgumentType` docs: the spec says "runtime element type"; it is `typeof(T)` of the call site, so a covariant view
  (`IAsyncPagedEnumerable<object>` over strings) reports `object`. The doc states exactly that.
- `QueryPaginationNormalizer` docs were verified by a probe (see Task 26 Step 6); a captured local `n` in `Skip(n)`
  is a constant in the tree, so "non-constant counts" only arise in hand-built trees.
- Windowed sums now subtract the leaving value before adding the entering one (fewer transient overflows than
  before, never more); documented as checked arithmetic like `Enumerable.Sum`. Not listed as breaking.
- The allocation test uses `GC.GetAllocatedBytesForCurrentThread` and asserts the pipeline completes synchronously
  (otherwise it would pass vacuously). If Lot 1's enumerator ever completes asynchronously for an in-memory source,
  that assertion fails loudly rather than hiding a regression.
- `MaterializeAsync(pageSize, currentPage)` and `PrecomputePaginationAsync` are unchanged, and `MaterializeAsync`
  does not wrap/own its source (it is not a derived lazy sequence; it has consumed the source).

**Risks / dependencies on earlier sections**
- Task 25 anchors assume Tasks 15–24 deleted the hand-written aligned overloads (so each quoted EXTRA signature is
  unique in its file) and kept the EXTRA methods in their original files.
- Task 25/Task 28 pagination-sentence check expects the hand-written `ThenBy` ×4 of Tasks 15–24 to carry the 3.6
  sentence; Step 6 says how to add it if not. Task 32 Step 4 expects the generator to emit the sentence once per method.
- The version bump to 10.1.0 (DoD 8) is assumed to be done by an earlier task; Task 31 Step 1 does it if not.
- XPG001–XPG004 in `AnalyzerReleases.Unshipped.md` and the drift test class name `PagedOperatorGeneratorTests` are
  assumed from Lot 4; Task 31 Step 3(d) checks both.
- Solution build at the merge-base fails in System.Events and System.Rests (3 errors, System.Net review leftovers),
  so AspNetCore.Net and AspNetCore.AsyncPaged are never compiled; Task 31 Step 7 adds a source scan for them.

**Dry-run evidence (scratch copy of `38c7d614` + stand-in `Wrap` forwarding disposal)**
- Task 25: forwarders compile with 0 warnings once the (pre-review) targets lose `notnull` (simulated with a scratch
  `#pragma`); `Extra_Forwarders_AreHiddenFromIntelliSense`, the parameter-name and filtering tests pass; the B8/B12/
  B15/B16 and disposal tests fail on pre-review targets only (they need Tasks 15–24).
- Task 26: builds 0 warnings; all its tests pass after the change.
- Tasks 27/28: RED observed (runtime: 864 000 bytes, NRE, dispose count 0; compile: CS1501/CS1593/CS0411), then 635
  and 640 tests green with 0 warnings; the pagination-sentence script reports `WindowingExtensions.cs 21 21`.
- Task 29: on pre-review code it lists exactly the four MISS overloads; discovery finds 93/41.
- Task 30: `dotnet add package PublicApiGenerator` → 11.5.4; baseline is 423 lines and deterministic across two
  builds; the scratch "after" snapshot showed the 22 hidden lines and the 10 Lot 5 additions; the checker behaves as
  described (fails on the partial scratch state, passes on identical input where applicable).
- Task 31: merge-base solution + AotProbe build errors = the 3 listed; `build-errors.py` extracts them.
- Task 32: the probe (without the async-ordering lines, absent pre-review) published with the AotProbe/README
  toolchain workaround: exit 0, "Generating native code", zero IL warnings; native run failed exactly on the disposal
  cascade and the Stream leak (the 3.5 and Lot 2 #3 bugs).
- Not dry-run: the README/MIGRATION/CHANGELOG edits (text only), Task 31 Step 7(b) at HEAD, Task 32 Steps 1–6 on the
  final tree.

**Consumed from earlier sections (exact names)**: `System.Linq.PagedOperators.Wrap<TSource, TResult>(IAsyncPagedEnumerable<TSource>, IAsyncEnumerable<TResult>)`,
`Pagination.FromTotalCount(int)`, `AsyncPagedEnumerable.Create(IQueryable<T>, Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync, CursorOptions<T>? = null, PaginationStrategy = Manual)`,
`System.AsyncPaged/System.Linq/Generated/*.PagedOperators.g.cs`, `System.Generators/PagedOperatorGenerator*.cs`,
`System.Generators.Tests/PagedOperatorGeneratorTests.cs`, env var `XPANDABLES_REGENERATE`, CHANGELOG subsection
`### Xpandables.AsyncPaged — System.AsyncPaged review`.

**Produced for later/other sections**: `BASE` commit ("Add the pre-review public-API baseline of Xpandables.AsyncPaged"),
`System.AsyncPaged.Tests/PublicApi/Xpandables.AsyncPaged.approved.txt`, `PublicApiSnapshotTests`, the overload-level
`BclOperatorCoverageTests`; nothing else consumes this section (it is last).
