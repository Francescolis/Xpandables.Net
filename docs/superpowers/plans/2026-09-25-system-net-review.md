# System.Net (Xpandables.Net) Review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `Xpandables.Net` fully Native AOT compliant, replace its reflection with source generation, remove dead and BCL-duplicating code, fix the confirmed bugs and remove internal duplication — released as 10.1.0.

**Architecture:** Four lots applied in order on branch `review/system-net`: correctness fixes (TDD), pruning + BCL replacements, AOT (thread-safe `ElementCollection` class, immutable `CacheTypeResolver`, MEF removed and replaced by an application-level `ServiceRegistrationGenerator` in System.Generators), then behaviour-preserving deduplication. Breakages in other repo libraries are recorded, not fixed.

**Tech Stack:** .NET 10 / C# latest, xUnit 2.9.3, Roslyn incremental generators (netstandard2.0, Microsoft.CodeAnalysis.CSharp 5.9.0), System.Text.Json source generation, System.Threading.Lock, FrozenDictionary.

**Spec:** `docs/superpowers/specs/2026-09-25-system-net-review-design.md` (read it before any task).

## Global Constraints

- Version: System.Net and System.Generators → `10.1.0` (AssemblyVersion/FileVersion `10.1.0.0`). Other projects unchanged.
- Breaking public API changes are allowed; each one gets an entry under `## 10.1.0` in `BREAKING-CHANGES.md` (existing Before/After, **Why**, **Migration** format).
- Never edit another library of the repo (AspNetCore.Net, System.Events, System.Rests, System.Handlers, AotProbe, …). Record each breakage as a row in `docs/superpowers/pending-adjustments.md`.
- "Green" after every commit: `dotnet build System.Net/System.Net.csproj -c Release` → 0 warnings, 0 errors; `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release` → all pass; from Lot 3 Task 19 on, also `dotnet build System.Generators/System.Generators.csproj -c Release` 0 warnings and `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release` all pass.
- Code style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF (`.editorconfig`); Apache header (copy of `System.Net/Disposable.cs` lines 1-16) on every new shipped `.cs` file; analyzers at `AnalysisMode=All` with warnings as errors.
- No new NuGet dependency in System.Net. Allowed package changes: remove `Microsoft.Extensions.Configuration.Json`, `Microsoft.Extensions.Configuration.EnvironmentVariables`, `Microsoft.Extensions.Caching.Abstractions`, `System.ComponentModel.Composition`; replace `Microsoft.Extensions.Configuration` by `Microsoft.Extensions.Configuration.Abstractions` 10.0.11.
- End state: no `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]` / `[RequiresAssemblyFiles]` attribute in `System.Net/**/*.cs` (check: `grep -rnE "\[(assembly: *)?(RequiresUnreferencedCode|RequiresDynamicCode|RequiresAssemblyFiles)" System.Net --include=*.cs` → empty).
- Until Task 0 is committed, pass `-p:GeneratePackageOnBuild=false` to every Release build, otherwise the build overwrites the published `C:\Users\Kamersoft\Software\Nugets\Xpandables.Net.10.0.15.nupkg`.
- No Channels / Dataflow, no benchmarks (YAGNI, per spec).
- Every commit message ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. Two threads adding keys that differ only by case (`"X-Id"` / `"x-id"`) to the same `ElementCollection` → exactly one entry, values merged, no duplicate key and no exception (Task 16).
2. A service/cache type that is nested (`Outer.Inner`) or declared `partial` across two files → registered exactly once with a correct `global::Outer.Inner` name, and the generated code compiles (Task 19, Task 21).
3. The same cache name used by a type in a referenced assembly and a type in the application → `XCT001` reported, not a silent overwrite (Task 22).
4. Exception subclasses and wrappers: a custom `class OrderNotFound : KeyNotFoundException` → 404; `TaskCanceledException` (subclass of `OperationCanceledException`) → 499; an `HttpRequestException` with `StatusCode == null` → 500 (Task 15).
5. `default(Optional<T>)`, `Optional.Empty<T>()` and `Optional.Some<string?>(null)` are all empty (`IsEmpty == true`, `Value` throws, `GetValueOrDefault(x) == x`); a `Map`/`Bind` whose delegate returns `null` yields an empty optional. Rationale: `HasValue` already carries `[MemberNotNullWhen(true, nameof(Value))]`, so a non-empty optional holding `null` would contradict the type's own nullability contract (Task 3).

---
## Lot 1 — Build packaging, tracking docs and correctness fixes

All commands run from the repository root `C:\Users\Kamersoft\Software\Xpandables.Net` in Git Bash
(`cd /c/Users/Kamersoft/Software/Xpandables.Net`). Every task below was dry-run on a scratch copy of the repo:
each "Expected: FAIL" was observed before the fix and each "Expected: PASS" after it (471 tests passing, build
0 warnings at the end of Task 8).

---

### Task 0: Build packaging and tracking docs

**Files:**
- Modify: `Directory.Build.props` (whole file)
- Modify: `AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj:33`, `AspNetCore.Net/AspNetCore.Net.csproj:33`,
  `System.AsyncPaged/System.AsyncPaged.csproj:33`, `System.Data/System.Data.csproj:33`,
  `System.EntityFramework/System.EntityFramework.csproj:33`, `System.Events/System.Events.csproj:33`,
  `System.Generators/System.Generators.csproj:40`, `System.Handlers/System.Handlers.csproj:33`,
  `System.Net/System.Net.csproj:33`, `System.Rests/System.Rests.csproj:33`,
  `System.Validations/System.Validations.csproj:33` (delete the `GeneratePackageOnBuild` line)
- Modify: `System.Net/System.Net.csproj:53-56`, `System.Generators/System.Generators.csproj:93-96` (versions)
- Create: `docs/superpowers/pending-adjustments.md`
- Modify: `BREAKING-CHANGES.md:1-3`, `CHANGELOG.md:1`

**Interfaces:**
- Consumes: none
- Produces: `## 10.1.0` section in `BREAKING-CHANGES.md`; `## v10.1.0 - Unreleased` → `### Xpandables.Net — System.Net review`
  subsection in `CHANGELOG.md`; `docs/superpowers/pending-adjustments.md` with its table header. Later tasks append to
  all three.

- [ ] **Step 1: Baseline — confirm that no 10.1.0 package exists and that the flag is in 11 projects**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
grep -rln "<GeneratePackageOnBuild>true</GeneratePackageOnBuild>" --include=*.csproj . | grep -v /obj/ | sort
ls -la --time-style=full-iso ../Nugets | grep -E "Xpandables\.(Net|Generators)\.10\.1\.0\." ; echo "grep-exit=$?"
```
Expected: the 11 project files listed under **Files** (AspNetCore.AsyncPaged, AspNetCore.Net, System.AsyncPaged,
System.Data, System.EntityFramework, System.Events, System.Generators, System.Handlers, System.Net, System.Rests,
System.Validations); then no package line and `grep-exit=1`.

- [ ] **Step 2: Bump System.Net and System.Generators to 10.1.0**

In `System.Net/System.Net.csproj` lines 53-56 and in `System.Generators/System.Generators.csproj` lines 93-96, replace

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
No other project's version changes.

- [ ] **Step 3: Remove `GeneratePackageOnBuild` from the 11 projects**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
sed -i '/^    <GeneratePackageOnBuild>true<\/GeneratePackageOnBuild>\r\?$/d' \
  AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj AspNetCore.Net/AspNetCore.Net.csproj \
  System.AsyncPaged/System.AsyncPaged.csproj System.Data/System.Data.csproj \
  System.EntityFramework/System.EntityFramework.csproj System.Events/System.Events.csproj \
  System.Generators/System.Generators.csproj System.Handlers/System.Handlers.csproj \
  System.Net/System.Net.csproj System.Rests/System.Rests.csproj System.Validations/System.Validations.csproj
grep -rn "GeneratePackageOnBuild" --include=*.csproj . | grep -v /obj/ ; echo "grep-exit=$?"
```
Expected: no output from grep, `grep-exit=1`. `git diff --stat` shows exactly 11 `.csproj` files with 1 deletion each
(plus the 2 version edits of Step 2). The files keep their CRLF endings.

- [ ] **Step 4: Set the flag once in `Directory.Build.props`**

Replace the whole content of `Directory.Build.props` with (UTF-8 without BOM, CRLF, 2-space indent as today):

```xml
<Project>

  <!--
    Repository-wide defaults.

    This file exists for one reason: IsAotCompatible was set individually in each shipped library's
    .csproj, on line 52 of ten near-identical files. Nothing enforced that. A library added without the
    property would compile with the trim and AOT analyzers silently off, ship, and be discovered only
    when a consumer's Native AOT publish failed — which is how an AOT guarantee erodes in practice.

    Setting it here inverts the default: a new library is analysed unless it deliberately opts out, and
    an opt-out has to be written down next to a reason.

    Only project-independent properties belong here. Packaging, signing, versioning and icon settings
    stay in the individual .csproj files because they resolve against paths relative to each project
    (PackageOutputPath, AssemblyOriginatorKeyFile, PackageIcon) and would silently change meaning if
    evaluated from the repository root. GeneratePackageOnBuild is the exception: it is a switch, not a
    path, so it lives here with the other defaults.
  -->

  <PropertyGroup>
    <!--
      Excluded, each for a different reason:

      *.Tests / *.UnitTests  - test projects are never published AOT, and enabling the analyzers on them
                               reports warnings about test scaffolding rather than shipped code.
      System.Generators - netstandard2.0. IsAotCompatible requires net6.0+, and a Roslyn source
                               generator runs inside the compiler, never in a published application.
      System.EntityFramework - depends on EF Core, which compiles queries at run time. See that project's
                               README; the exclusion is the honest position, not an oversight.
    -->
    <IsAotCompatible Condition="
      '$(IsAotCompatible)' == ''
      And !$(MSBuildProjectName.EndsWith('.Tests'))
      And !$(MSBuildProjectName.EndsWith('.UnitTests'))
      And '$(MSBuildProjectName)' != 'System.Generators'
      And '$(MSBuildProjectName)' != 'System.EntityFramework'">true</IsAotCompatible>

    <!--
      Pack on Release builds only. Each shipped .csproj used to set GeneratePackageOnBuild=true
      unconditionally, so every Debug build (IDE, test run) re-packed the library and overwrote the
      Release .nupkg of the same version in PackageOutputPath with a Debug one. Test projects never
      pack (and are IsPackable=false anyway); AotProbe and System.Data.Benchmarks are IsPackable=false,
      which the Pack target honours. A project or command line can still override the value.
    -->
    <GeneratePackageOnBuild Condition="
      '$(GeneratePackageOnBuild)' == ''
      And '$(Configuration)' == 'Release'
      And !$(MSBuildProjectName.EndsWith('.Tests'))
      And !$(MSBuildProjectName.EndsWith('.UnitTests'))">true</GeneratePackageOnBuild>
  </PropertyGroup>

</Project>
```
Note: `Directory.Build.props` is imported before the `.csproj` body, so a project could still set its own value;
none does after Step 3. `$(Configuration)` is empty here when no `-c` is passed (default Debug), which correctly
evaluates as "not Release".

- [ ] **Step 5: Verify Debug does not pack and Release does (System.Net and System.Generators)**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
dotnet build System.Net/System.Net.csproj -c Debug
dotnet build System.Generators/System.Generators.csproj -c Debug
ls -la --time-style=full-iso ../Nugets | grep -E "Xpandables\.(Net|Generators)\.10\.1\.0\." ; echo "grep-exit=$?"
```
Expected: both builds `0 Warning(s)`, `0 Error(s)`, no "Successfully created package" line in their output; the
`ls | grep` prints nothing and `grep-exit=1`.

```bash
dotnet build System.Net/System.Net.csproj -c Release
dotnet build System.Generators/System.Generators.csproj -c Release
ls -la --time-style=full-iso ../Nugets | grep -E "Xpandables\.(Net|Generators)\.10\.1\.0\."
unzip -l ../Nugets/Xpandables.Generators.10.1.0.nupkg | grep "analyzers/dotnet/cs"
```
Expected: both builds `0 Warning(s)`, `0 Error(s)` and print `Successfully created package`; `ls` shows, with a
timestamp from the last minute, `Xpandables.Net.10.1.0.nupkg`, `Xpandables.Net.10.1.0.snupkg`,
`Xpandables.Generators.10.1.0.nupkg`, `Xpandables.Generators.10.1.0.symbols.nupkg` (the `.symbols.nupkg` of the
generator was already produced for 10.0.15, it comes from `IncludeSource=true`); `unzip` lists
`analyzers/dotnet/cs/Xpandables.Generators.dll` and `analyzers/dotnet/cs/Xpandables.Generators.pdb` (the custom
`_PackAnalyzer` target still runs).

Then the regular gate:
```bash
dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release
```
Expected: all tests pass (System.Net.Tests: 445 passed, 1 skipped at this point).

- [ ] **Step 6: Create `docs/superpowers/pending-adjustments.md`** (UTF-8, CRLF)

```markdown
# Pending adjustments

Breakages in other libraries of the repository caused by the System.Net (Xpandables.Net) 10.1.0 review. The
review does not edit other projects: each row below is fixed during the review of the library that owns the
location, and the row is removed in that same change.

| Project | Location | API | Replacement |
|---|---|---|---|
```

- [ ] **Step 7: Open the 10.1.0 sections in `BREAKING-CHANGES.md` and `CHANGELOG.md`**

`BREAKING-CHANGES.md` currently starts with `# Breaking changes`, a blank line, then `## 10.0.15`. Insert between
the blank line and `## 10.0.15`:

```markdown
## 10.1.0

Xpandables.Net and Xpandables.Generators 10.1.0 (System.Net review). Other libraries of the repository that
depend on a changed API are listed in [docs/superpowers/pending-adjustments.md](docs/superpowers/pending-adjustments.md).

```

`CHANGELOG.md` currently starts with `## v10.0.15 - 2026-09-12`. Insert above it:

```markdown
## v10.1.0 - Unreleased

### Xpandables.Net — System.Net review

- **Changed** packaging: `GeneratePackageOnBuild` is set once in `Directory.Build.props` and only for Release
  builds of non-test projects. A Debug build no longer overwrites the published `.nupkg` of the same version.
- **Changed** the version of Xpandables.Net and Xpandables.Generators to 10.1.0.

```

- [ ] **Step 8: Commit**

```bash
git add Directory.Build.props AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj AspNetCore.Net/AspNetCore.Net.csproj \
  System.AsyncPaged/System.AsyncPaged.csproj System.Data/System.Data.csproj \
  System.EntityFramework/System.EntityFramework.csproj System.Events/System.Events.csproj \
  System.Generators/System.Generators.csproj System.Handlers/System.Handlers.csproj \
  System.Net/System.Net.csproj System.Rests/System.Rests.csproj System.Validations/System.Validations.csproj \
  docs/superpowers/pending-adjustments.md BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Pack on Release builds only and open the 10.1.0 release notes

GeneratePackageOnBuild was true in every shipped project, so a Debug build overwrote the published
nupkg. It is now set once in Directory.Build.props for Release. System.Net and System.Generators move to 10.1.0.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 1: `ResultExtensions.Try(Action)` stack overflow

**Files:**
- Modify: `System.Net/Results/ResultExtensions.cs:148-151` (`Try(this Action)`), `:189-192` (`Try<T>(this Action<T>, T)`)
- Test: `System.Net.Tests/ResultExtensionsTests.cs` (append before the class's closing brace, line 325)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: `CHANGELOG.md` subsection from Task 0
- Produces: none (signatures unchanged)

`Try(this Action action)` was `return Try(() => action());`. The lambda returns `void`, so it binds to
`Try(Action)` itself: infinite recursion, `StackOverflowException`, process crash. `Try<T>(Action<T>, T)` routes
through it and crashes the same way.

- [ ] **Step 1: Write the failing tests** — append to `ResultExtensionsTests` (file already has
`using System.Net;` and `using System.Results;`):

```csharp
	[Fact]
	public void Try_Action_Success_ReturnsSuccess()
	{
		bool executed = false;
		Action action = () => executed = true;

		Result result = action.Try();

		Assert.True(result.IsSuccess);
		Assert.True(executed);
	}

	[Fact]
	public void Try_Action_Throws_ReturnsFailure()
	{
		Action action = () => throw new InvalidOperationException("oops");

		Result result = action.Try();

		Assert.True(result.IsFailure);
		Assert.IsType<InvalidOperationException>(result.Exception);
	}

	[Fact]
	public void Try_Action_ThrowsResultException_ReturnsCarriedResult()
	{
		Action action = () => throw new ResultException(Result.Failure(HttpStatusCode.Conflict));

		Result result = action.Try();

		Assert.True(result.IsFailure);
		Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
	}

	[Fact]
	public void Try_Action_Null_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Action)null!).Try());
	}

	[Fact]
	public void Try_ActionOfT_PassesArgument_ReturnsSuccess()
	{
		int received = 0;
		Action<int> action = value => received = value;

		Result result = action.Try(7);

		Assert.True(result.IsSuccess);
		Assert.Equal(7, received);
	}

	[Fact]
	public void Try_ActionOfT_Throws_ReturnsFailure()
	{
		Action<string> action = value => throw new ArgumentException(value);

		Result result = action.Try("bad");

		Assert.True(result.IsFailure);
		Assert.IsType<ArgumentException>(result.Exception);
	}

	[Fact]
	public void Try_ActionOfT_Null_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Action<int>)null!).Try(1));
	}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ResultExtensionsTests.Try_Action"`
Expected: FAIL — `Test Run Aborted.` after a stack trace made of repeated
`at System.Results.ResultExtensions.Try(System.Action)` (stack overflow kills the test host).

- [ ] **Step 3: Implement** — in `System.Net/Results/ResultExtensions.cs` replace lines 148-151

```csharp
	public static Result Try(this Action action)
	{
		return Try(() => action());
	}
```
with
```csharp
	public static Result Try(this Action action)
	{
		ArgumentNullException.ThrowIfNull(action);

		try
		{
			action();
			return Result.Success();
		}
		catch (ResultException executionException)
		{
			return executionException.Result;
		}
		catch (Exception exception)
			when (exception is not ResultException)
		{
			return exception.ToResult();
		}
	}
```
and replace the body of `Try<T>` (originally lines 189-192)

```csharp
	public static Result Try<T>(this Action<T> action, T args)
	{
		return Try(() => action(args));
	}
```
with
```csharp
	public static Result Try<T>(this Action<T> action, T args)
	{
		ArgumentNullException.ThrowIfNull(action);
		return Try(() => action(args));
	}
```
(`() => action(args)` returns `void`, so it now binds to the fixed `Try(Action)`.)

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ResultExtensionsTests"`
then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (all `ResultExtensionsTests`, including the 7 new ones); build `0 Warning(s)`, `0 Error(s)`.

- [ ] **Step 5: Changelog** — append under `### Xpandables.Net — System.Net review` in `CHANGELOG.md`:

```markdown
- **Fixed** `ResultExtensions.Try(Action)` and `Try<T>(Action<T>, T)`: they called themselves and crashed the
  process with a stack overflow. They now run the action and return a success or failure `Result`.
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/Results/ResultExtensions.cs System.Net.Tests/ResultExtensionsTests.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Fix the infinite recursion in ResultExtensions.Try(Action)

The void lambda bound back to Try(Action) itself, so every call overflowed the stack; Try<T>(Action<T>, T)
went through it too. The body now mirrors Try<TResult>.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 2: `ElementCollection.Equals` with different counts

**Files:**
- Modify: `System.Net/Collections/ElementCollection.cs:561-565`
- Create: `System.Net.Tests/ElementCollectionEqualityTests.cs`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none

- [ ] **Step 1: Write the failing test** — create `System.Net.Tests/ElementCollectionEqualityTests.cs`
(UTF-8 with BOM, CRLF, tabs). Lot 3 rewrites `ElementCollection`; this file must keep compiling and passing then.

```csharp
using System.Collections;

namespace System.Net.Tests;

public sealed class ElementCollectionEqualityTests
{
	[Fact]
	public void Equals_DifferentCounts_ReturnsFalse()
	{
		ElementCollection one = [new ElementEntry("a", "1")];
		ElementCollection two = [new ElementEntry("a", "1"), new ElementEntry("b", "2")];

		Assert.False(one.Equals(two));
		Assert.False(two.Equals(one));
		Assert.True(one != two);
	}

	[Fact]
	public void Equals_SameEntries_ReturnsTrue()
	{
		ElementCollection one = [new ElementEntry("a", "1"), new ElementEntry("b", "2")];
		ElementCollection two = [new ElementEntry("a", "1"), new ElementEntry("b", "2")];

		Assert.True(one.Equals(two));
		Assert.True(one == two);
	}
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ElementCollectionEqualityTests"`
Expected: FAIL — `Equals_DifferentCounts_ReturnsFalse`: `Assert.False() Failure` (the count check returns `true`).
`Equals_SameEntries_ReturnsTrue` passes.

- [ ] **Step 3: Implement** — in `System.Net/Collections/ElementCollection.cs` lines 561-565 replace

```csharp
		// Different counts
		if (Count != other.Count)
		{
			return true;
		}
```
with
```csharp
		// Different counts
		if (Count != other.Count)
		{
			return false;
		}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ElementCollection"`
then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS; build `0 Warning(s)`.

- [ ] **Step 5: Changelog** — append under `### Xpandables.Net — System.Net review`:

```markdown
- **Fixed** `ElementCollection.Equals` returned `true` for two collections with different counts (`{a}` equalled
  `{a, b}`).
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/Collections/ElementCollection.cs System.Net.Tests/ElementCollectionEqualityTests.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Make ElementCollection.Equals return false for different counts

The count guard returned true, so any collection equalled a larger one containing its entries.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 3: `Optional<T>` — a null payload is empty

**Files:**
- Modify: `System.Net/Optionals/Optional.cs:41-45` (constructor), `:58-61` (`Value`), `:68-69` and `:77-81`
  (`GetValueOrDefault` ×2)
- Create: `System.Net.Tests/OptionalTests.cs`
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `## 10.1.0` section of `BREAKING-CHANGES.md` (Task 0)
- Produces: rule "`Optional<T>` constructed from `null` is empty" — relied on by Lot 4 Optional work.

Audit of every member: `Value` and both `GetValueOrDefault` tested `_value is T`, which is false for a stored
`null`, while `IsEmpty`/`IsNotEmpty` read `_hasValue`: `Optional.Some<string?>(null)` was "not empty" yet `Value`
threw and `GetValueOrDefault` returned the fallback. `OptionalSync.cs`, `OptionalAsync.cs`, `OptionalExtensions.cs`,
`OptionalComparer.cs`, `OptionalOperators.cs` and `EnumerableExtensions.cs` only go through `IsEmpty`/`IsNotEmpty`/
`Value` or through the `Optional(T?)` constructor (`Map`, `Bind`, `Empty(Func<T>)`, `MapAsync`, `BindAsync`,
`EmptyAsync`, `Some`, `FirstOrEmpty*`), so fixing the constructor and the three accessors fixes them all.
`OptionalSync.ToOptional<TU>()` keeps `Value is TU` on purpose: that is a type conversion test, and the value is
never null there after this fix. `OptionalComparer.CompareTo(object?, IComparer)` tests the *argument*
(`other is T`), not the stored value. The implicit conversion `T → Optional<T>` and the JSON converter already
mapped `null` to empty; `Some` now agrees with them.

- [ ] **Step 1: Write the failing tests** — create `System.Net.Tests/OptionalTests.cs` (UTF-8 with BOM, CRLF, tabs):

```csharp
using System.Optionals;

namespace System.Net.Tests;

public sealed class OptionalTests
{
	[Fact]
	public void Default_IsEmpty() => AssertEmpty(default(Optional<string>), "x");

	[Fact]
	public void Empty_IsEmpty() => AssertEmpty(Optional.Empty<string>(), "x");

	[Fact]
	public void Some_WithNull_IsEmpty() => AssertEmpty(Optional.Some<string?>(null), "x");

	[Fact]
	public void Map_ReturningNull_IsEmpty()
	{
		Optional<string?> mapped = Optional.Some<string?>("a").Map(static _ => (string?)null);

		AssertEmpty(mapped, "x");
	}

	[Fact]
	public void Bind_ReturningNull_IsEmpty()
	{
		Optional<string?> bound = Optional.Some("a").Bind(static _ => (string?)null);

		AssertEmpty(bound, "x");
	}

	[Fact]
	public void Some_WithValueTypeDefault_IsNotEmpty()
	{
		Optional<int> zero = Optional.Some(0);

		Assert.True(zero.IsNotEmpty);
		Assert.Equal(0, zero.Value);
		Assert.Equal(0, zero.GetValueOrDefault(5));
		Assert.Equal(0, zero.GetValueOrDefault(() => 5));
	}

	[Fact]
	public void Some_WithValue_ReturnsValue()
	{
		Optional<string> some = Optional.Some("a");

		Assert.True(some.IsNotEmpty);
		Assert.Equal("a", some.Value);
		Assert.Equal("a", some.GetValueOrDefault("x"));
		Assert.Equal("a", some.GetValueOrDefault(() => "x"));
	}

	private static void AssertEmpty<T>(Optional<T> optional, T fallback)
	{
		Assert.True(optional.IsEmpty);
		Assert.False(optional.IsNotEmpty);
		Assert.Throws<InvalidOperationException>(() => optional.Value);
		Assert.Equal(fallback, optional.GetValueOrDefault(fallback));
		Assert.Equal(fallback, optional.GetValueOrDefault(() => fallback));
		Assert.Empty(optional);
	}
}
```
(`Map(Func<T, T>)` and `Bind<TU>(Func<T, TU>)` are the overloads selected: the `(string?)` cast makes the lambda's
return type an exact match, so the `Func<T, Optional<T>>` overloads are not ambiguous.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~OptionalTests"`
Expected: FAIL — `Some_WithNull_IsEmpty`, `Map_ReturningNull_IsEmpty`, `Bind_ReturningNull_IsEmpty` fail on
`Assert.True(optional.IsEmpty)`; the other 4 pass.

- [ ] **Step 3: Implement** — in `System.Net/Optionals/Optional.cs`:

Lines 41-45, replace
```csharp
	internal Optional(T? value)
	{
		_value = value;
		_hasValue = true;
	}
```
with
```csharp
	// A null payload is "no value": HasValue guarantees a non-null Value ([MemberNotNullWhen]), so an
	// optional holding null would break that contract. Every factory path (Some, Map, Bind, Empty(Func),
	// implicit conversion, JSON) goes through this constructor.
	internal Optional(T? value)
	{
		_value = value;
		_hasValue = value is not null;
	}
```

Lines 58-61, replace
```csharp
	public readonly T Value =>
		_value is T value
			? value
			: throw new InvalidOperationException("Value is not present.");
```
with
```csharp
	public readonly T Value =>
		HasValue
			? _value
			: throw new InvalidOperationException("Value is not present.");
```

Line 69, replace `		_value is T value ? value : defaultValue;` with
```csharp
		HasValue ? _value : defaultValue;
```

Line 80, replace `		return _value is T value ? value : defaultValueFactory();` with
```csharp
		return HasValue ? _value : defaultValueFactory();
```
(`HasValue` carries `[MemberNotNullWhen(true, nameof(Value), nameof(_value))]`, so `_value` is non-null in the
true branch: no nullable warning, verified.)

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release` then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (whole suite); build `0 Warning(s)`.

- [ ] **Step 5: Document breaking change** — append at the end of the `## 10.1.0` section of `BREAKING-CHANGES.md`:

```markdown
### `Optional<T>` holding `null` is empty

| Before | After |
|---|---|
| `Optional.Some<string?>(null).IsEmpty == false`, yet its `Value` threw and `GetValueOrDefault(x)` returned `x` | `Optional.Some<string?>(null).IsEmpty == true` |
| `Map`, `Bind`, `Empty(Func<T>)` and their `Async` forms returning `null` gave a non-empty optional | they give an empty optional |
| `FirstOrEmpty()` / `FirstOrEmptyAsync()` whose first match is `null` gave a non-empty optional | an empty optional |

`Optional.Some(0)` and other value-type defaults are unchanged: not empty.

**Why.** `IsNotEmpty` is annotated `[MemberNotNullWhen(true, nameof(Value))]`: the compiler promises callers a
non-null `Value` whenever the optional is not empty. An optional holding `null` broke that promise and was
unusable in practice (`IsNotEmpty` true, `Value` throwing). The implicit conversion from `T` and the JSON
converter already turned `null` into an empty optional; every construction path now does.

**Migration.** Code that used `Some(null)` to mean "present but null" must represent that state explicitly (a
sentinel value or a dedicated type). Checks written as `IsNotEmpty && Value is not null` can drop the null test.
```

Pending adjustments: none. `grep -rn "Optional\.Some\|ToOptional" --include=*.cs . | grep -v "/obj/\|/bin/\|^./System.Net"`
finds only `AotProbe/Program.cs:385-392`, which wraps non-null value types.

Append under `### Xpandables.Net — System.Net review` in `CHANGELOG.md`:
```markdown
- **Fixed** `Optional<T>`: a `null` payload now produces an empty optional. `Optional.Some<string?>(null)` used to
  report a value while `Value` threw. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/Optionals/Optional.cs System.Net.Tests/OptionalTests.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Treat a null payload as an empty Optional

Some(null) reported a value while Value threw, contradicting the MemberNotNullWhen contract of
IsNotEmpty. The constructor now maps null to empty and the accessors test _hasValue.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 4: `ThrowInvalidOperationException` on `Task` / `Task<T>`

**Files:**
- Modify: `System.Net/ThrowExceptionExtensions.cs:55-101` (the two `Task` overloads, to end of file)
- Modify (rewrite): `System.Net.Tests/ThrowExceptionExtensionsTests.cs` (whole file)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none (signatures unchanged: `Task<T> ThrowInvalidOperationException<T>(this Task<T>)`,
  `Task ThrowInvalidOperationException(this Task)`)

Both overloads returned the task inside a `try` without awaiting it, so the `catch` could never run: a faulted
task surfaced its original exception. The fix awaits inside the `try`. Argument validation stays synchronous
(non-async wrapper + static local async function), so the existing `ArgumentNullException` tests keep throwing
synchronously. Behaviour change (not an API break): the returned task is a new task, no longer the argument
instance. Cancellation (`TaskCanceledException`) is wrapped like any other exception, consistent with the
existing `Func<T>` overload.

- [ ] **Step 1: Write the failing tests** — replace the whole content of
`System.Net.Tests/ThrowExceptionExtensionsTests.cs` with (UTF-8 with BOM, CRLF, tabs). The four `Task` tests that
asserted `Assert.Same(task, result)` are rewritten to await:

```csharp
namespace System.Tests;

public sealed class ThrowExceptionExtensionsTests
{
	[Fact]
	public void ThrowInvalidOperationException_Func_Success_ReturnsResult()
	{
		Func<int> func = () => 42;

		var result = func.ThrowInvalidOperationException();

		Assert.Equal(42, result);
	}

	[Fact]
	public void ThrowInvalidOperationException_Func_ThrowsInvalidOperationException_Rethrows()
	{
		Func<int> func = () => throw new InvalidOperationException("expected");

		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => func.ThrowInvalidOperationException());
		Assert.Equal("expected", ex.Message);
	}

	[Fact]
	public void ThrowInvalidOperationException_Func_ThrowsOtherException_WrapsInInvalidOperationException()
	{
		Func<int> func = () => throw new ArgumentException("bad arg");

		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => func.ThrowInvalidOperationException());
		Assert.IsType<ArgumentException>(ex.InnerException);
	}

	[Fact]
	public void ThrowInvalidOperationException_Func_Null_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() => ((Func<int>)null!).ThrowInvalidOperationException());
	}

	[Fact]
	public async Task ThrowInvalidOperationException_TaskOfT_Success_ReturnsResult()
	{
		Task<string> task = Task.FromResult("done");

		string result = await task.ThrowInvalidOperationException();

		Assert.Equal("done", result);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_TaskOfT_FaultedWithOther_WrapsInInvalidOperationException()
	{
		Task<string> task = Task.FromException<string>(new ArgumentException("fail"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.Equal("fail", ex.Message);
		Assert.IsType<ArgumentException>(ex.InnerException);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_TaskOfT_FaultedWithInvalidOperation_Rethrows()
	{
		Task<string> task = Task.FromException<string>(new InvalidOperationException("already-iop"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.Equal("already-iop", ex.Message);
		Assert.Null(ex.InnerException);
	}

#pragma warning disable xUnit2014
	[Fact]
	public void ThrowInvalidOperationException_TaskOfT_Null_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
		{
			((Task<string>)null!).ThrowInvalidOperationException();
		});
	}
#pragma warning restore xUnit2014

	[Fact]
	public async Task ThrowInvalidOperationException_Task_Success_Completes()
	{
		Task task = Task.CompletedTask;

		Task result = task.ThrowInvalidOperationException();
		await result;

		Assert.True(result.IsCompletedSuccessfully);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_Task_FaultedWithInvalidOperation_Rethrows()
	{
		var task = Task.FromException(new InvalidOperationException("already-iop"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.Equal("already-iop", ex.Message);
		Assert.Null(ex.InnerException);
	}

	[Fact]
	public async Task ThrowInvalidOperationException_Task_FaultedWithOther_WrapsInInvalidOperationException()
	{
		var task = Task.FromException(new ArgumentNullException("param"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
			() => task.ThrowInvalidOperationException());

		Assert.IsType<ArgumentNullException>(ex.InnerException);
	}

#pragma warning disable xUnit2014
	[Fact]
	public void ThrowInvalidOperationException_Task_Null_ThrowsArgumentNullException()
	{
		Assert.Throws<ArgumentNullException>(() =>
		{
			((Task)null!).ThrowInvalidOperationException();
		});
	}
#pragma warning restore xUnit2014
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ThrowExceptionExtensionsTests"`
Expected: FAIL — `ThrowInvalidOperationException_TaskOfT_FaultedWithOther_WrapsInInvalidOperationException` and
`ThrowInvalidOperationException_Task_FaultedWithOther_WrapsInInvalidOperationException` fail with
`Assert.Throws() Failure: Exception type was not an exact match` (actual `ArgumentException` /
`ArgumentNullException`); the other 10 pass.

- [ ] **Step 3: Implement** — in `System.Net/ThrowExceptionExtensions.cs` replace lines 55-101 (from the
`/// <summary>` of the `Task<T>` overload to the end of the file) with (this file uses 4-space indentation; keep it):

```csharp
    /// <summary>
    /// Awaits the provided Task and rethrows any exception that is not an InvalidOperationException
    /// as an InvalidOperationException wrapping it.
    /// </summary>
    /// <typeparam name="T">The type of the result produced by the Task.</typeparam>
    /// <param name="func">The Task to await.</param>
    /// <returns>A task that completes with the result of <paramref name="func"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown synchronously when <paramref name="func"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the Task 
    /// throws an exception that is not an InvalidOperationException.</exception>
    public static Task<T> ThrowInvalidOperationException<T>(this Task<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        return AwaitAsync(func);

        static async Task<T> AwaitAsync(Task<T> task)
        {
            try
            {
                return await task.ConfigureAwait(false);
            }
            catch (Exception exception)
                when (exception is not InvalidOperationException)
            {
                throw new InvalidOperationException(exception.Message, exception);
            }
        }
    }

    /// <summary>
    /// Awaits the provided Task and rethrows any exception that is not an InvalidOperationException
    /// as an InvalidOperationException wrapping it.
    /// </summary>
    /// <param name="func">The Task to await.</param>
    /// <returns>A task that completes when <paramref name="func"/> completes.</returns>
    /// <exception cref="ArgumentNullException">Thrown synchronously when <paramref name="func"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the Task 
    /// throws an exception that is not an InvalidOperationException.</exception>
    public static Task ThrowInvalidOperationException(this Task func)
    {
        ArgumentNullException.ThrowIfNull(func);
        return AwaitAsync(func);

        static async Task AwaitAsync(Task task)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (Exception exception)
                when (exception is not InvalidOperationException)
            {
                throw new InvalidOperationException(exception.Message, exception);
            }
        }
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ThrowExceptionExtensionsTests"`
then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (12 tests); build `0 Warning(s)`.

- [ ] **Step 5: Changelog** — no API change, no BREAKING-CHANGES entry. Pending adjustments: none
(`grep -rn "ThrowInvalidOperationException" --include=*.cs . | grep -v "/obj/\|/bin/\|^./System.Net"` finds nothing).
Append under `### Xpandables.Net — System.Net review`:

```markdown
- **Fixed** `ThrowInvalidOperationException(Task)` and `ThrowInvalidOperationException<T>(Task<T>)` returned the
  task unobserved, so a failure never became an `InvalidOperationException`. They now await it; the returned task
  is a new task, not the argument.
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/ThrowExceptionExtensions.cs System.Net.Tests/ThrowExceptionExtensionsTests.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Await the task in ThrowInvalidOperationException

The Task overloads returned the task from inside try without awaiting it, so the catch never ran and a
faulted task kept its original exception. Argument validation stays synchronous.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 5: `TextGenerator.cs` saved as UTF-8

**Files:**
- Modify: `System.Net/TextGenerator.cs` (re-encode only; no text change)
- Test: `System.Net.Tests/TextGeneratorTests.cs` (append before the class's closing brace, line 94)
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none

The file is Windows-1252 without BOM. Its line 34 holds the bytes `E8 5F E7 E0 E0 ... B5 A3 A8 ... A7`. Roslyn
reads a BOM-less file as UTF-8 and, when that fails, falls back to the machine's ANSI code page — which on this
machine (1252) happens to decode it as intended, so the defect is invisible here and turns every accented
character into U+FFFD on a build machine with another code page (or with `-p:CodePage=65001`). The intended tail,
restored verbatim, is `,;!(-è_çàà)=@%µ£¨//?§/.?`.

- [ ] **Step 1: Write the failing test** — append to `TextGeneratorTests` (namespace `System.Tests`; keep the
file ASCII: the test uses code points, not literals, so it does not depend on the test file's own encoding):

```csharp
	[Fact]
	public void LookupCharacters_NonAsciiTail_IsDecodedAsIntended()
	{
		// Code points, not literals, so the assertion does not depend on how this file is encoded.
		// Intended: e-grave, c-cedilla, a-grave, a-grave, micro sign, pound sign, diaeresis, section sign.
		int[] nonAscii = [.. TextGenerator.LookupCharacters.Where(static c => c > 0x7F).Select(static c => (int)c)];

		Assert.Equal([0xE8, 0xE7, 0xE0, 0xE0, 0xB5, 0xA3, 0xA8, 0xA7], nonAscii);
		Assert.EndsWith("/.?", TextGenerator.LookupCharacters, StringComparison.Ordinal);
	}
```

- [ ] **Step 2: Run test to verify it fails** (force the compiler to read sources as UTF-8, as any non-1252
machine does; `--no-incremental` because `CodePage` is not a compile input; no packing of this build):

```bash
dotnet build System.Net.Tests/System.Net.Tests.csproj -c Release -p:CodePage=65001 -p:GeneratePackageOnBuild=false --no-incremental
dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~TextGeneratorTests.LookupCharacters_NonAsciiTail_IsDecodedAsIntended"
```
Expected: FAIL — `Expected: [232, 231, 224, 224, 181, ···]`, `Actual: [65533, 65533, 65533, 65533, 65533, ···]`.
(Without `-p:CodePage=65001` the test passes on a 1252 machine — that is the bug being hidden.)

- [ ] **Step 3: Implement** — convert to UTF-8 with BOM, keeping CRLF:

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
{ printf '\xEF\xBB\xBF'; iconv -f WINDOWS-1252 -t UTF-8 System.Net/TextGenerator.cs; } > System.Net/TextGenerator.cs.utf8 \
  && mv System.Net/TextGenerator.cs.utf8 System.Net/TextGenerator.cs
file System.Net/TextGenerator.cs
sed -n 34p System.Net/TextGenerator.cs
git diff --stat System.Net/TextGenerator.cs
```
Expected: `file` prints `Unicode text, UTF-8 (with BOM) text, with CRLF line terminators`; line 34 prints
`		"IJKLMNOPQRSTUVWXYZ0123456789,;!(-è_çàà)=@%µ£¨//?§/.?";`; the diff touches line 1 (BOM) and line 34 only.

- [ ] **Step 4: Run tests to verify they pass** — same forced-UTF-8 build, then the normal build:

```bash
dotnet build System.Net.Tests/System.Net.Tests.csproj -c Release -p:CodePage=65001 -p:GeneratePackageOnBuild=false --no-incremental
dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~TextGeneratorTests"
dotnet build System.Net/System.Net.csproj -c Release --no-incremental
dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~TextGeneratorTests"
```
Expected: PASS (13 tests) in both runs; build `0 Warning(s)`.

- [ ] **Step 5: Changelog** — append under `### Xpandables.Net — System.Net review`:

```markdown
- **Fixed** `TextGenerator.cs` was saved as Windows-1252; the accented characters of `LookupCharacters` depended on
  the build machine's code page and became U+FFFD elsewhere. The file is UTF-8 now.
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/TextGenerator.cs System.Net.Tests/TextGeneratorTests.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Save TextGenerator.cs as UTF-8

The Windows-1252 source only compiled to the intended LookupCharacters on machines whose ANSI code page is
1252; elsewhere the accented tail became U+FFFD.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 6: `StateContext` runs no user code under its lock

**Files:**
- Modify: `System.Net/States/StateContext.cs:18-117` (everything after the license header and blank line 17)
- Create: `System.Net.Tests/StateContextTests.cs`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none (public/protected surface unchanged: `CurrentState`, `TransitionToState(TState)`,
  `StateTransitioning`, `StateTransitioned`, `CanTransitionTo`, `OnStateTransitioning`, `OnStateTransitioned`)

Design (decided from the current code): today everything — `CanTransitionTo`, `OnStateTransitioning`,
`StateTransitioning`, `previous.ExitStateContext`, swap, `state.EnterStateContext`, `OnStateTransitioned`,
`StateTransitioned` — runs inside `lock (_stateLock)`, and the `CurrentState` getter takes the same lock. A handler
that blocks on another thread which reads `CurrentState` or transitions the context deadlocks.

New shape, preserving the single-thread observable order *and* what each callback sees:

| Step | Where | `CurrentState` seen by user code |
|---|---|---|
| read `previous = _currentState` (volatile) | no lock | — |
| `CanTransitionTo(state)` → throw if false | no lock | previous |
| `OnStateTransitioning`, `StateTransitioning` | no lock | previous |
| `previous?.ExitStateContext(this)` | no lock | previous |
| swap: `Interlocked.CompareExchange(ref _currentState, state, previous)`; if it did not replace `previous`, throw `InvalidOperationException` | atomic | — |
| `state.EnterStateContext(this)`, `OnStateTransitioned`, `StateTransitioned` | no lock | new state |

The only shared-state operation is the swap, and a compare-and-swap is exactly "validate against the state the
transition started from, then swap" — so the `Lock` field is removed rather than kept around one assignment. An
exception before the swap (validation, a handler, `Exit`) leaves the state unchanged, as before. A transition
that loses a race (or whose own `Transitioning` handler transitioned the context) throws instead of silently
overwriting the newer state. `CurrentState` is a plain volatile read.

- [ ] **Step 1: Write the failing tests** — create `System.Net.Tests/StateContextTests.cs` (UTF-8 with BOM, CRLF, tabs):

```csharp
using System.States;

namespace System.Net.Tests;

public sealed class StateContextTests
{
	[Fact]
	public void TransitionToState_SingleThread_PreservesCallbackOrder()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var context = new TestContext(a);
		context.StateTransitioning += (_, _) => context.Log.Add($"Transitioning current={context.CurrentState.Name}");
		context.StateTransitioned += (_, _) => context.Log.Add($"Transitioned current={context.CurrentState.Name}");
		context.Log.Clear();

		context.TransitionToState(b);

		Assert.Equal(
			[
				"OnTransitioning A->B current=A",
				"Transitioning current=A",
				"Exit A",
				"Enter B",
				"OnTransitioned A->B current=B",
				"Transitioned current=B",
			],
			context.Log);
		Assert.Same(b, context.CurrentState);
	}

	[Fact]
	public async Task TransitionedHandler_WaitingOnTransitionFromAnotherThread_DoesNotDeadlock()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var c = new TestState("C");
		var context = new TestContext(a);
		context.StateTransitioned += (_, e) =>
		{
			if (ReferenceEquals(e.NewState, b))
			{
				// Blocks the transitioning thread until another thread has completed its own transition.
				// The 10 s bound only releases the threads of a failed run; the test fails after 5 s.
#pragma warning disable xUnit1031 // Do not use blocking task operations in test method
				_ = Task.Run(() => context.TransitionToState(c)).Wait(TimeSpan.FromSeconds(10));
#pragma warning restore xUnit1031
			}
		};

		Task work = Task.Run(() => context.TransitionToState(b));
		Task winner = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(5)));

		Assert.Same(work, winner);
		await work;
		Assert.Same(c, context.CurrentState);
	}

	[Fact]
	public void TransitionToState_StateChangedByTransitioningHandler_Throws()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var c = new TestState("C");
		var context = new TestContext(a);
		context.StateTransitioning += (_, e) =>
		{
			if (ReferenceEquals(e.NewState, b))
			{
				context.TransitionToState(c);
			}
		};

		Assert.Throws<InvalidOperationException>(() => context.TransitionToState(b));
		Assert.Same(c, context.CurrentState);
	}

	private sealed class TestState(string name) : State<TestContext>
	{
		public string Name { get; } = name;

		protected override void OnEnteringStateContext(TestContext context) => context.Log.Add($"Enter {Name}");

		protected override void OnExitingStateContext(TestContext context) => context.Log.Add($"Exit {Name}");
	}

	private sealed class TestContext : StateContext<TestState>
	{
		public TestContext(TestState initialState) : base(initialState) { }

		public List<string> Log { get; } = [];

		protected override void OnStateTransitioning(TestState? currentState, TestState newState) =>
			Log.Add($"OnTransitioning {currentState?.Name}->{newState.Name} current={CurrentState?.Name}");

		protected override void OnStateTransitioned(TestState? previousState, TestState currentState) =>
			Log.Add($"OnTransitioned {previousState?.Name}->{currentState.Name} current={CurrentState.Name}");
	}
}
```
(`Log` is initialised by its property initializer, which runs before the base constructor performs the initial
transition, so the overrides can log during construction.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~StateContextTests"`
Expected: FAIL after ~5 s —
`TransitionedHandler_WaitingOnTransitionFromAnotherThread_DoesNotDeadlock` (`Assert.Same() Failure`: the delay won,
the second thread is blocked on `_stateLock`) and `TransitionToState_StateChangedByTransitioningHandler_Throws`
(no exception: the re-entrant lock let the outer transition overwrite C with B).
`TransitionToState_SingleThread_PreservesCallbackOrder` passes before and after (order guard).

- [ ] **Step 3: Implement** — replace lines 18-117 of `System.Net/States/StateContext.cs` (keep lines 1-17:
license header and the blank line) with:

```csharp
namespace System.States;

/// <summary>
/// Represents the context for managing state transitions with thread-safety.
/// </summary>
/// <remarks>
/// No lock is held while user code runs: <see cref="CanTransitionTo"/>, the virtual callbacks, the events and
/// the states' enter/exit methods all run on the calling thread outside any lock, so a handler may block on
/// work that reads <see cref="CurrentState"/> or transitions this context from another thread. The state is
/// replaced with an atomic compare-and-swap against the state the transition started from; if another
/// transition replaced it in the meantime, the later one throws <see cref="InvalidOperationException"/>
/// and is not applied.
/// </remarks>
/// <typeparam name="TState">The type of the state.</typeparam>
public abstract class StateContext<TState> : IStateContext<TState>
	where TState : class, IState
{
	private volatile TState? _currentState;

	/// <inheritdoc/>
	public event EventHandler<StateTransitionEventArgs>? StateTransitioning;

	/// <inheritdoc/>
	public event EventHandler<StateTransitionEventArgs>? StateTransitioned;

	/// <summary>
	/// Gets the current state. The read is lock-free (the backing field is volatile).
	/// </summary>
	public TState CurrentState => _currentState!;

	/// <summary>
	/// Initializes a new instance of the <see cref="StateContext{TState}"/> 
	/// class with the specified initial state.
	/// </summary>
	/// <param name="initialState">The initial state.</param>
	protected StateContext(TState initialState) =>
		TransitionToState(initialState);

	/// <summary>
	/// Transitions to the specified state with thread-safety and validation.
	/// </summary>
	/// <remarks>Order: <see cref="CanTransitionTo"/>, <see cref="OnStateTransitioning"/>,
	/// <see cref="StateTransitioning"/>, exit of the previous state, swap, enter of the new state,
	/// <see cref="OnStateTransitioned"/>, <see cref="StateTransitioned"/>. An exception thrown before the swap
	/// leaves the current state unchanged.</remarks>
	/// <param name="state">The state to transition to.</param>
	/// <exception cref="ArgumentNullException">Thrown when the state is null.</exception>
	/// <exception cref="InvalidOperationException">Thrown when transition is not allowed, or when another
	/// transition replaced the current state while this one was running.</exception>
	public void TransitionToState(TState state)
	{
		ArgumentNullException.ThrowIfNull(state);

		TState? previousState = _currentState;

		if (!CanTransitionTo(state))
		{
			throw new InvalidOperationException(
				$"Invalid state transition from {previousState?.GetType().Name ?? "null"} to {state.GetType().Name}");
		}

		var transitionArgs = new StateTransitionEventArgs
		{
			PreviousState = previousState,
			NewState = state,
			TransitionTime = DateTimeOffset.UtcNow
		};

		OnStateTransitioning(previousState, state);
		StateTransitioning?.Invoke(this, transitionArgs);

		previousState?.ExitStateContext(this);

		TState? replaced = Interlocked.CompareExchange(ref _currentState, state, previousState);
		if (!ReferenceEquals(replaced, previousState))
		{
			throw new InvalidOperationException(
				$"State transition from {previousState?.GetType().Name ?? "null"} to {state.GetType().Name} was not applied: " +
				$"a concurrent transition changed the state to {replaced?.GetType().Name ?? "null"}.");
		}

		state.EnterStateContext(this);

		OnStateTransitioned(previousState, state);
		StateTransitioned?.Invoke(this, transitionArgs);
	}

	/// <summary>
	/// Determines if transition to the specified state is allowed.
	/// Override to implement custom transition validation logic.
	/// </summary>
	/// <param name="newState">The target state.</param>
	/// <returns>True if transition is allowed, false otherwise.</returns>
	protected virtual bool CanTransitionTo(TState newState) => true;

	/// <summary>
	/// Called before state transition. Override to implement pre-transition logic.
	/// </summary>
	/// <param name="currentState">The current state.</param>
	/// <param name="newState">The new state.</param>
	protected virtual void OnStateTransitioning(TState? currentState, TState newState) { }

	/// <summary>
	/// Called after successful state transition. Override to implement post-transition logic.
	/// </summary>
	/// <param name="previousState">The previous state.</param>
	/// <param name="currentState">The current state.</param>
	protected virtual void OnStateTransitioned(TState? previousState, TState currentState) { }
}
```
(Passing a `volatile` field by `ref` to `Interlocked.CompareExchange` does not raise CS0420; verified: build is
clean.)

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~StateContextTests"`
(run it 3 times: it must pass every time, in about 1 s) then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (3 tests); build `0 Warning(s)`.

- [ ] **Step 5: Changelog** — no public API change, no BREAKING-CHANGES entry. Pending adjustments: none
(`System.Events/Domain/AggregateStateContext.cs` implements `IStateContext<TState>` itself and does not derive
from `StateContext<TState>`). Append under `### Xpandables.Net — System.Net review`:

```markdown
- **Fixed** `StateContext<TState>` ran validation, callbacks and events inside its lock, and `CurrentState` took
  the same lock, so a handler waiting on another thread that used the context deadlocked. No user code runs under
  a lock any more; the state is swapped atomically and `CurrentState` is a volatile read. A transition that loses a
  race now throws `InvalidOperationException` instead of overwriting the newer state.
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/States/StateContext.cs System.Net.Tests/StateContextTests.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Run no user code under the StateContext lock

Callbacks and events ran inside the lock that CurrentState also took, so a handler waiting on another
thread that used the context deadlocked. The swap is now a compare-and-swap and the getter is lock-free.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 7: `TextCryptography` — constant-time comparison and 600 000 PBKDF2 iterations

**Files:**
- Modify: `System.Net/TextCryptography.cs:56-57` (add constant), `:87-93` (`AreEqual`), `:158` and `:226`
  (iteration count)
- Test: `System.Net.Tests/TextCryptographyTests.cs` (append before the class's closing brace, line 156)
- Modify: `BREAKING-CHANGES.md`, `CHANGELOG.md`

**Interfaces:**
- Consumes: `## 10.1.0` section of `BREAKING-CHANGES.md` (Task 0)
- Produces: none (signatures unchanged). Lot 4 (one-shot `Aes.EncryptCbc`/`DecryptCbc`) must keep the known-answer
  test below green: the cipher-text does not depend on the API used.

- [ ] **Step 1: Write the failing test** — append to `TextCryptographyTests` (namespace `System.Tests`):

```csharp
	[Fact]
	public void Encrypt_KnownKeyAndSalt_Uses600000Pbkdf2Iterations()
	{
		// Expected value computed independently: PBKDF2-HMAC-SHA256(SHA256(UTF8(key)), salt, 600000, 48 bytes),
		// bytes 0-31 as the AES-256 key, bytes 32-47 as the IV, AES-CBC with PKCS7 over UTF8("hello world").
		// With 100000 iterations the same inputs give "iIV7A2wPwPGbDnfzoEUt2A==".
		const string salt = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

		EncryptedValue encrypted = TextCryptography.Encrypt("hello world", "fixed-key", salt);

		Assert.Equal("1JNYcux8odlGEeLMp2fFFw==", encrypted.Value);
		Assert.Equal("hello world", TextCryptography.Decrypt(encrypted));
		Assert.True(TextCryptography.AreEqual(encrypted, "hello world"));
		Assert.False(TextCryptography.AreEqual(encrypted, "hello worle"));
	}
```
(The salt is bytes 0..31 in base64.)

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~TextCryptographyTests"`
Expected: FAIL — `Encrypt_KnownKeyAndSalt_Uses600000Pbkdf2Iterations`: `Expected: "1JNYcux8odlGEeLMp2fFFw=="`,
`Actual: "iIV7A2wPwPGbDnfzoEUt2A=="`. The 16 existing tests pass.

- [ ] **Step 3: Implement** — in `System.Net/TextCryptography.cs`:

Lines 56-57, replace
```csharp
public static class TextCryptography
{
```
with
```csharp
public static class TextCryptography
{
	// OWASP Password Storage Cheat Sheet recommendation for PBKDF2-HMAC-SHA256. Changing this value makes
	// every value encrypted with the previous count undecryptable.
	private const int Pbkdf2Iterations = 600_000;

```

In `AreEqual` (originally lines 87-93), replace
```csharp
		EncryptedValue comp = Encrypt(value, encrypted.Key, encrypted.Salt);
		return comp == encrypted;
```
with
```csharp
		// Key and salt are taken from 'encrypted', so only the cipher-text can differ; it is compared in
		// constant time so the comparison does not reveal how many leading characters match.
		EncryptedValue comp = Encrypt(value, encrypted.Key, encrypted.Salt);
		return CryptographicOperations.FixedTimeEquals(
			MemoryMarshal.AsBytes(comp.Value.AsSpan()),
			MemoryMarshal.AsBytes(encrypted.Value.AsSpan()));
```
(`System.Runtime.InteropServices` and `System.Security.Cryptography` are already imported.)

In `EncryptInternal` and `DecryptInternal` (originally lines 158 and 226), replace the argument line
`				100000,` with
```csharp
				Pbkdf2Iterations,
```
Check: `grep -n "100000\|Pbkdf2Iterations" System.Net/TextCryptography.cs` shows the constant and two uses, no
`100000`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~TextCryptographyTests"`
then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (17 tests; each `Encrypt` now costs ~6× the PBKDF2 time, the class still runs in a few seconds);
build `0 Warning(s)`.

- [ ] **Step 5: Document breaking change** — append at the end of the `## 10.1.0` section of `BREAKING-CHANGES.md`:

```markdown
### `TextCryptography` derives keys with 600 000 PBKDF2 iterations

| Before | After |
|---|---|
| PBKDF2-HMAC-SHA256 with 100 000 iterations | 600 000 iterations |
| `AreEqual` compared with `==`, stopping at the first difference | `AreEqual` compares the cipher-text with `CryptographicOperations.FixedTimeEquals` |

Signatures are unchanged, but a value produced by `Encrypt` in 10.0.x is **not** readable by 10.1.0: `Decrypt`
fails (typically `CryptographicException`, padding is invalid) and `AreEqual` returns `false`.

**Why.** 600 000 iterations is the OWASP recommendation for PBKDF2-HMAC-SHA256; 100 000 was a sixth of it. The
early-exit comparison in `AreEqual` leaked, through its timing, how much of a guessed value matched.

**Migration.** Before upgrading, decrypt stored values with 10.0.x (`TextCryptography.Decrypt`) and re-encrypt
them with 10.1.0; or, for values only ever checked with `AreEqual` (passwords), re-encrypt at the next successful
check made with 10.0.x. There is no compatibility switch.
```

Pending adjustments: none (`grep -rn "TextCryptography\|EncryptedValue" --include=*.cs . | grep -v "/obj/\|/bin/\|^./System.Net"`
finds nothing).

Append under `### Xpandables.Net — System.Net review` in `CHANGELOG.md`:
```markdown
- **Changed** `TextCryptography`: PBKDF2 iterations 100 000 → 600 000 and a constant-time `AreEqual`. Values
  encrypted by 10.0.x no longer decrypt. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/TextCryptography.cs System.Net.Tests/TextCryptographyTests.cs BREAKING-CHANGES.md CHANGELOG.md
git commit -m "$(cat <<'EOF'
Harden TextCryptography key derivation and comparison

PBKDF2 goes from 100 000 to the OWASP-recommended 600 000 iterations and AreEqual compares in constant
time. Breaking: values encrypted with the old count no longer decrypt.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 8: `Disposable` / `DisposableAsync` dispose once under concurrency

**Files:**
- Modify: `System.Net/Disposable.cs:28-36` (`IsDisposed`), `:55-59` (`Dispose()`), `:86`, `:104`
- Modify: `System.Net/DisposableAsync.cs:28-36` (`IsDisposed`), `:55-59` (`DisposeAsync()`), `:86`, `:104`
- Create: `System.Net.Tests/DisposableTests.cs`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: none
- Produces: none. `protected bool IsDisposed` keeps its shape for derived classes (protected getter; the setter
  was `private`, so no derived class could use it).

Design: derived classes in the repo (`System.Rests/RestResponse.cs:161` and `:234`,
`AspNetCore.Net/EventContextMiddleware.cs:89`) override `Dispose(bool)`, check `IsDisposed` first, release, then
call `base.Dispose(disposing)` which sets the flag at the end. Two concurrent `Dispose()` calls both see
`IsDisposed == false` and both release. The guard therefore goes in the non-virtual public method
(`Interlocked.Exchange` on an `int`), while `IsDisposed` keeps its meaning ("the base `Dispose(bool)` has run") so
that those overrides still see `false` during the single real disposal. Two fields, one per meaning.

- [ ] **Step 1: Write the failing tests** — create `System.Net.Tests/DisposableTests.cs` (UTF-8 with BOM, CRLF, tabs):

```csharp
namespace System.Net.Tests;

public sealed class DisposableTests
{
	[Fact]
	public async Task Dispose_CalledConcurrently_RunsDisposalOnce()
	{
		using var barrier = new Barrier(2);
		var disposable = new CountingDisposable(barrier);

		await Task.WhenAll(Task.Run(disposable.Dispose), Task.Run(disposable.Dispose));

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact]
	public void Dispose_CalledTwice_RunsDisposalOnce()
	{
		using var barrier = new Barrier(1);
		var disposable = new CountingDisposable(barrier);

		disposable.Dispose();
		disposable.Dispose();

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact]
	public async Task DisposeAsync_CalledConcurrently_RunsDisposalOnce()
	{
		using var barrier = new Barrier(2);
		var disposable = new CountingDisposableAsync(barrier);

		await Task.WhenAll(
			Task.Run(async () => await disposable.DisposeAsync()),
			Task.Run(async () => await disposable.DisposeAsync()));

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	[Fact]
	public async Task DisposeAsync_CalledTwice_RunsDisposalOnce()
	{
		using var barrier = new Barrier(1);
		var disposable = new CountingDisposableAsync(barrier);

		await disposable.DisposeAsync();
		await disposable.DisposeAsync();

		Assert.Equal(1, disposable.DisposeCount);
		Assert.True(disposable.Disposed);
	}

	// Same shape as the derived classes in the repository (System.Rests Response): check IsDisposed,
	// release, call base. The barrier holds the first caller inside the release section until a
	// second caller arrives, so an unguarded Dispose releases twice every time.
	private sealed class CountingDisposable(Barrier barrier) : Disposable
	{
		private int _disposeCount;

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public bool Disposed => IsDisposed;

		protected override void Dispose(bool disposing)
		{
			if (IsDisposed)
			{
				return;
			}

			_ = Interlocked.Increment(ref _disposeCount);
			_ = barrier.SignalAndWait(TimeSpan.FromMilliseconds(500));
			base.Dispose(disposing);
		}
	}

	private sealed class CountingDisposableAsync(Barrier barrier) : DisposableAsync
	{
		private int _disposeCount;

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public bool Disposed => IsDisposed;

		protected override async ValueTask DisposeAsync(bool disposing)
		{
			if (IsDisposed)
			{
				return;
			}

			_ = Interlocked.Increment(ref _disposeCount);
			_ = barrier.SignalAndWait(TimeSpan.FromMilliseconds(500));
			await base.DisposeAsync(disposing);
		}
	}
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~DisposableTests"`
Expected: FAIL — `Dispose_CalledConcurrently_RunsDisposalOnce` and `DisposeAsync_CalledConcurrently_RunsDisposalOnce`:
`Assert.Equal() Failure: Expected: 1, Actual: 2`. The two `CalledTwice` tests pass (regression guards).

- [ ] **Step 3: Implement**

`System.Net/Disposable.cs` — replace lines 28-36

```csharp
	/// <summary>
	/// Gets or sets a value indicating whether this instance is disposed.
	/// </summary>
	/// <value>
	///  <c>true</c> if this instance is disposed; otherwise, <c>false</c>.
	/// </value>
	/// <remarks>Default initialization for 
	/// a <see cref="bool"/> is <c>false</c>.</remarks>
	protected bool IsDisposed { get; private set; }
```
with
```csharp
	// Set by the first public Dispose call; later and concurrent calls return without running the
	// disposal. Separate from _isDisposed because derived overrides check IsDisposed before releasing
	// and must still see false while the one real disposal runs.
	private int _disposeStarted;
	private volatile bool _isDisposed;

	/// <summary>
	/// Gets a value indicating whether this instance is disposed.
	/// </summary>
	/// <value>
	///  <c>true</c> once the base <see cref="Dispose(bool)"/> has run; otherwise, <c>false</c>.
	/// </value>
	protected bool IsDisposed => _isDisposed;
```

replace the public method (originally lines 55-59; +3 after the edit above)
```csharp
	public void Dispose()
	{
		Dispose(true);
		GC.SuppressFinalize(this);
	}
```
with
```csharp
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1063:Implement IDisposable Correctly",
		Justification = "The Interlocked guard makes concurrent and repeated Dispose calls run the disposal once.")]
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
		{
			return;
		}

		Dispose(true);
		GC.SuppressFinalize(this);
	}
```
(CA1063 is an error under `AnalysisMode=All` + `TreatWarningsAsErrors` as soon as `Dispose()` does anything
besides `Dispose(true)` + `GC.SuppressFinalize(this)`; verified. The file is in `namespace System`, so the
`Diagnostics.CodeAnalysis.` prefix resolves without a using, as elsewhere in the library.)

In `Dispose(bool disposing)` replace `		if (IsDisposed)` (originally line 86) with `		if (_isDisposed)` and
`		IsDisposed = true;` (originally line 104) with `		_isDisposed = true;`.

`System.Net/DisposableAsync.cs` — replace lines 28-36 with
```csharp
	// Set by the first public DisposeAsync call; later and concurrent calls return without running the
	// disposal. Separate from _isDisposed because derived overrides check IsDisposed before releasing
	// and must still see false while the one real disposal runs.
	private int _disposeStarted;
	private volatile bool _isDisposed;

	/// <summary>
	/// Gets a value indicating whether this instance is disposed.
	/// </summary>
	/// <value>
	///  <c>true</c> once the base <see cref="DisposeAsync(bool)"/> has run; otherwise, <c>false</c>.
	/// </value>
	protected bool IsDisposed => _isDisposed;
```
replace the public method (originally lines 55-59; +3 after the edit above)
```csharp
	public async ValueTask DisposeAsync()
	{
		await DisposeAsync(true).ConfigureAwait(false);
		GC.SuppressFinalize(this);
	}
```
with
```csharp
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
		{
			return;
		}

		await DisposeAsync(true).ConfigureAwait(false);
		GC.SuppressFinalize(this);
	}
```
(no suppression needed: CA1063 does not apply to `IAsyncDisposable`), and in `DisposeAsync(bool disposing)`
replace `		if (IsDisposed)` (originally line 86) with `		if (_isDisposed)` and `		IsDisposed = true;`
(originally line 104) with `		_isDisposed = true;`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release` (whole suite) then
`dotnet build System.Net/System.Net.csproj -c Release` and
`dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release`.
Expected: PASS — System.Net.Tests `Passed: 471, Skipped: 1` (445 at HEAD + 26 added in Lot 1); build
`0 Warning(s)`; generator tests pass.

- [ ] **Step 5: Changelog** — no API change, no BREAKING-CHANGES entry. Pending adjustments: none —
`grep -rn "IsDisposed" --include=*.cs . | grep -v "/obj/\|/bin/"` shows that the derived classes of `Disposable`
(`System.Rests/RestResponse.cs:161,234`, `AspNetCore.Net/EventContextMiddleware.cs`) only read `IsDisposed`;
`System.Data` and `System.EntityFramework` hits are unrelated members of their own. Append under
`### Xpandables.Net — System.Net review`:

```markdown
- **Fixed** `Disposable.Dispose()` and `DisposableAsync.DisposeAsync()`: two concurrent calls both ran the
  disposal. The first call now wins atomically; later calls return immediately.
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/Disposable.cs System.Net/DisposableAsync.cs System.Net.Tests/DisposableTests.cs CHANGELOG.md
git commit -m "$(cat <<'EOF'
Run Disposable and DisposableAsync disposal once under concurrency

Concurrent Dispose calls both passed the IsDisposed check of the override. An Interlocked guard in the
public method now admits a single caller; IsDisposed keeps its meaning for derived classes.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Notes for the plan assembler

- **Spec deviations, resolved here.**
  - Task 3 follows the coordinator's decision (null payload = empty), not the spec's "`HasValue` and `Value`
    consistent" wording alone; it is a breaking change and is documented.
  - Task 5: the spec's "LookupCharacters contains no U+FFFD" test cannot fail on this machine — Roslyn decodes a
    BOM-less, non-UTF-8 source with the ANSI code page (1252) and the compiled constant is already right (checked
    in the shipped `bin/Release` DLL). The failing demonstration uses `-p:CodePage=65001 --no-incremental`, and the
    test asserts code points (ASCII-only test source).
  - Task 6: the spec says "validate + swap under lock". The plan removes the `Lock`: the only shared operation is
    the swap, done with `Interlocked.CompareExchange` against the state the transition started from, which is the
    lock-free form of "validate + swap". `CanTransitionTo` (a virtual) runs outside any lock, like the other
    callbacks. Pre-swap callbacks run before the swap (not "after release"), so single-thread order and the
    `CurrentState` each callback observes are unchanged. New behaviour: a transition that loses a race throws
    `InvalidOperationException`.
  - Task 8: the spec's single `int` flag is split into `_disposeStarted` (Interlocked gate in the public method)
    and `_isDisposed` (backing `IsDisposed`), because the repo's derived classes check `IsDisposed` first and would
    otherwise skip their own disposal. Requires a `CA1063` suppression on `Disposable.Dispose()`.
- **COMMON.md vs spec on MIGRATION.md:** COMMON only asks for BREAKING-CHANGES.md + pending-adjustments; Lot 1 does
  not touch MIGRATION.md. If the assembler wants the spec's MIGRATION.md entries, Tasks 3 and 7 are the two.
- **CHANGELOG:** Task 0 creates `## v10.1.0 - Unreleased` / `### Xpandables.Net — System.Net review`; every Lot 1
  task appends one bullet there. Other lots can append to the same subsection.
- **Test files created in Lot 1** (later lots must not create files with these names): `ElementCollectionEqualityTests.cs`,
  `OptionalTests.cs`, `StateContextTests.cs`, `DisposableTests.cs`. `ThrowExceptionExtensionsTests.cs` is rewritten.
  Lot 3 (`ElementCollection` rewrite) must keep `ElementCollectionEqualityTests` green (it uses `[ ... ]` collection
  expressions, `ElementEntry(string, StringValues)`, `Equals`, `==`, `!=`). Lot 4 (`Aes.EncryptCbc`) must keep
  `Encrypt_KnownKeyAndSalt_Uses600000Pbkdf2Iterations` green. Lot 4's `Optional` changes (implicit → explicit
  operator, `static class Optional`) do not affect `OptionalTests` (it uses `Optional.Some`/`Empty`, `Map`, `Bind`,
  `GetValueOrDefault`, `IsEmpty`, `IsNotEmpty`, `Value`).
- **Test counts:** System.Net.Tests at HEAD: 445 passed + 1 skipped. Lot 1 adds 26 (Task 1: 7, Task 2: 2,
  Task 3: 7, Task 4: +1 net (11 → 12), Task 5: 1, Task 6: 3, Task 7: 1, Task 8: 4) → 471 passed + 1 skipped after
  Task 8, as observed in the dry run.
- **Risk:** from Task 0 on, every `-c Release` build (including `dotnet test -c Release`) packs Xpandables.Net
  10.1.0 into `..\..\Nugets` — same as before this lot, but now under the new version. The Task 5 forced-codepage
  build passes `-p:GeneratePackageOnBuild=false` so a mis-decoded constant is never packed.
- **Public API names produced:** none new. Changed behaviour only: `Optional<T>(null)` is empty; `TextCryptography`
  iteration count (private const `Pbkdf2Iterations = 600_000`); `StateContext<TState>` lock removed (no `Lock` field).
- **Pending adjustments rows produced by Lot 1:** none (grep evidence in Tasks 3, 4, 6, 7, 8).
## Lot 2 — Pruning and BCL

All paths are relative to the repository root `C:\Users\Kamersoft\Software\Xpandables.Net`. Line numbers refer to the
files as they are on branch `review/system-net` after Lot 1 (Lot 1 does not touch any file edited here except
`System.Net/TextGenerator.cs`, which Task 14 edits by content, not by line number). When a step deletes several line
ranges of one file, apply them **bottom-up** (highest range first) so the remaining numbers stay valid.

The whole lot was dry-run on a copy of the branch: after Task 15, `System.Net` builds in Release with 0 warnings and
`System.Net.Tests` passes.

---

### Task 9: Remove `ObjectExtensions.ChangeTypeNullable`

**Files:**
- Modify: `System.Net/ObjectExtensions.cs:17-763` (everything after the license header)
- Modify: `System.Net.Tests/ObjectExtensionsTests.cs:1-4, 25-161, 277-296`
- Modify: `BREAKING-CHANGES.md` (`## 10.1.0` section)

**Interfaces:**
- Consumes: none
- Produces: none (kept: `IsNull`, `As<T>()`, `As<T>(T?)`, `AsRequired<T>()`, `When(bool, Action<T>)`, `When(bool, Func<T,T>)`)

- [ ] **Step 1: Run the existing tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ObjectExtensionsTests"`
Expected: PASS.

- [ ] **Step 2: Delete the tests of the removed API**

In `System.Net.Tests/ObjectExtensionsTests.cs`, bottom-up:
1. Delete lines 277-296 (the blank line after `When_NullFunc_ThrowsArgumentNullException`, then
   `ChangeTypeNullable_StringToEnum_ReturnsEnum` and `ChangeTypeNullable_StringToVersion_ReturnsVersion`). Line 297
   (`}` closing the class) stays and now directly follows the closing `}` of `When_NullFunc_ThrowsArgumentNullException`.
2. Delete lines 25-161 (every `ChangeTypeNullable_*` test from `ChangeTypeNullable_StringToInt_ReturnsInt` to
   `ChangeTypeNullable_IntToDouble_Converts`, plus the blank line after it). Line 162 (`[Fact]` of
   `As_ReferenceType_ReturnsCastedValue`) now follows the blank line after `IsNull_NonNullObject_ReturnsFalse`.
3. Delete lines 1-4 (`using System.Collections;`, `using System.Globalization;`, `using System.Net;`, blank line).
   The file must now start with `namespace System.Tests;` — keep the UTF-8 BOM in front of it.

- [ ] **Step 3: Implement**

Replace everything after line 16 of `System.Net/ObjectExtensions.cs` (the license header, lines 1-16, stays; all
`using` directives go) with:

```csharp
namespace System;

/// <summary>
/// Provides extension methods for performing null checks, safe casting and conditional operations on objects.
/// </summary>
/// <remarks>This static class offers a set of utility methods that simplify common object operations, such as
/// determining nullability and safely casting to reference types. The methods are designed to reduce boilerplate code
/// and improve readability.</remarks>
public static class ObjectExtensions
{
	extension(object? obj)
	{
		/// <summary>
		/// Determines whether the current object is null.
		/// </summary>
		/// <returns><c>true</c> if the current object is null; otherwise, <c>false</c>.</returns>
		public bool IsNull => obj is null;

		/// <summary>
		/// Attempts to cast the underlying object to the specified reference type, returning the result if successful.
		/// </summary>
		/// <typeparam name="T">The reference type to which to cast the object.</typeparam>
		/// <returns>An instance of type T if the object is of the specified type; otherwise, null.</returns>
		public T? As<T>() where T : class => obj is T t ? t : null;

		/// <summary>
		/// Attempts to cast the underlying object to the specified reference type, returning the result if successful;
		/// otherwise, returns null.
		/// </summary>
		/// <remarks>This method provides a type-safe way to attempt casting the underlying object to a
		/// specified reference type. If the object is not of the requested type, the method returns null rather than
		/// throwing an exception.</remarks>
		/// <typeparam name="T">The reference type to which to cast the underlying object.</typeparam>
		/// <param name="_">A dummy parameter used to infer the target type. The value is ignored.</param>
		/// <returns>The underlying object cast to type T if it is compatible; otherwise, null.</returns>
		public T? As<T>(T? _) where T : class => obj is T t ? t : null;

		/// <summary>
		/// Casts the current object to the specified reference type, throwing an exception if the object is null.
		/// </summary>
		/// <typeparam name="T">The reference type to which the object will be cast.</typeparam>
		/// <returns>The current object cast to type <typeparamref name="T"/>.</returns>
		/// <exception cref="ArgumentNullException">Thrown if the current object is null.</exception>
		/// <exception cref="InvalidCastException">Thrown if the current object cannot be cast to type <typeparamref name="T"/>.</exception>
		public T AsRequired<T>() where T : class
		{
			ArgumentNullException.ThrowIfNull(obj);
			return (T)obj;
		}
	}

	extension<T>(T obj)
	{
		/// <summary>
		/// Invokes the specified action on the object if the given condition is <see langword="true"/>, and returns the
		/// object.
		/// </summary>
		/// <remarks>This method enables conditional execution of an action within a fluent interface. The
		/// object is always returned, regardless of whether the action was executed.</remarks>
		/// <param name="condition">A value indicating whether the action should be executed. If <see langword="true"/>, the action is invoked;
		/// otherwise, it is skipped.</param>
		/// <param name="action">The action to perform on the object if the condition is <see langword="true"/>. Cannot be null.</param>
		/// <returns>The object on which the action may have been performed.</returns>
		public T When(bool condition, Action<T> action)
		{
			ArgumentNullException.ThrowIfNull(action);
			ArgumentNullException.ThrowIfNull(obj);

			if (condition)
			{
				action(obj);
			}

			return obj;
		}

		/// <summary>
		/// Applies the specified function to the current object if the given condition is <see langword="true"/>;
		/// otherwise, returns the object unchanged.
		/// </summary>
		/// <param name="condition">A value indicating whether to apply the function to the object. If <see langword="true"/>, the function is
		/// applied; otherwise, the object is returned as is.</param>
		/// <param name="func">The function to apply to the object when <paramref name="condition"/> is <see langword="true"/>. Cannot be
		/// null.</param>
		/// <returns>The result of applying <paramref name="func"/> to the object if <paramref name="condition"/> is <see
		/// langword="true"/>; otherwise, the original object.</returns>
		public T When(bool condition, Func<T, T> func)
		{
			ArgumentNullException.ThrowIfNull(func);
			ArgumentNullException.ThrowIfNull(obj);

			return condition ? func(obj) : obj;
		}
	}
}
```

Check: `grep -rn "ChangeTypeNullable\|LooksLikeJson\|TryConvert" System.Net System.Net.Tests --include=*.cs` returns
nothing. (Other projects only mention `ChangeTypeNullable` in historical doc comments —
`System.AsyncPaged/CursorTokenConverter.cs:27`, `System.Data/DataScalarConverter.cs:26` and their tests — no code
uses it, so no pending adjustment.)

- [ ] **Step 4: Run tests and build**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ObjectExtensionsTests"`
then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (12 tests); build `0 Warning(s), 0 Error(s)`.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section (immediately before the line `## 10.0.15`):

````markdown
### `ObjectExtensions.ChangeTypeNullable` removed

| Before | After |
|---|---|
| `obj.ChangeTypeNullable(typeof(T), provider)` | removed |
| `obj.ChangeTypeNullable<T>(provider)` | removed |

**Why.** The method was a general-purpose conversion engine (`TypeDescriptor`, `MakeGenericType`, reflection over
`ImmutableArray`/`ImmutableList`, reflection-based JSON) marked `RequiresUnreferencedCode` and `RequiresDynamicCode`.
It cannot be made Native AOT safe, and every caller in the solution had already moved to a typed conversion.

**Migration.** Convert with the typed API that matches the source: `int.Parse(s, CultureInfo.InvariantCulture)`,
`Guid.Parse`, `Enum.Parse<TEnum>(s, ignoreCase: true)`, `DateOnly.Parse`, `Convert.ChangeType(value, typeof(T),
provider)` for primitives, or `JsonSerializer.Deserialize(json, MyContext.Default.MyType)` for JSON payloads.
````

- [ ] **Step 6: Commit**

```bash
git add System.Net/ObjectExtensions.cs System.Net.Tests/ObjectExtensionsTests.cs BREAKING-CHANGES.md
git commit -m "$(cat <<'EOF'
Remove ObjectExtensions.ChangeTypeNullable

The reflection-based conversion engine cannot be made AOT safe and has no caller left.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 10: Remove `StaticConfiguration` and trim package references

**Files:**
- Delete: `System.Net/DependencyInjection/StaticConfiguration.cs`
- Modify: `System.Net/System.Net.csproj:76-79`
- Modify: `BREAKING-CHANGES.md` (`## 10.1.0` section)

**Interfaces:**
- Consumes: none
- Produces: `System.Net` depends on `Microsoft.Extensions.Configuration.Abstractions` 10.0.11 (not
  `Microsoft.Extensions.Configuration`).

Why the build stays green: the only concrete configuration types (`ConfigurationBuilder`, `AddJsonFile`,
`AddEnvironmentVariables`, `SetBasePath`) are used in `StaticConfiguration.cs`. The MEF code
(`Composition/AddService.cs`, `Composition/IAddService.cs`, `DependencyInjection/NetServiceCollectionExtensions.cs`)
uses only `IConfiguration`, which lives in `Microsoft.Extensions.Configuration.Abstractions` (same namespace
`Microsoft.Extensions.Configuration`). Nothing in System.Net uses `Microsoft.Extensions.Caching.*`.
`Microsoft.Extensions.Primitives` (`StringValues`, used by `ElementEntry`) still arrives transitively through
`Configuration.Abstractions`. No other project relies on these packages transitively: `System.Handlers` references
`Microsoft.Extensions.Caching.Abstractions`/`.Memory` itself, `System.Events` references `Microsoft.Extensions.Hosting`,
and `AspNetCore.Net.Tests` (the only other `ConfigurationBuilder` user) has the ASP.NET Core shared framework.

- [ ] **Step 1: Run the existing tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS.

- [ ] **Step 2: Delete the file**

```bash
git rm System.Net/DependencyInjection/StaticConfiguration.cs
```

- [ ] **Step 3: Replace the package references**

In `System.Net/System.Net.csproj`, replace lines 76-79:

```xml
    <PackageReference Include="Microsoft.Extensions.Caching.Abstractions" Version="10.0.11" />
    <PackageReference Include="Microsoft.Extensions.Configuration" Version="10.0.11" />
    <PackageReference Include="Microsoft.Extensions.Configuration.EnvironmentVariables" Version="10.0.11" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Json" Version="10.0.11" />
```

with:

```xml
    <PackageReference Include="Microsoft.Extensions.Configuration.Abstractions" Version="10.0.11" />
```

The item group is then:

```xml
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Configuration.Abstractions" Version="10.0.11" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.11" />
    <PackageReference Include="System.ComponentModel.Composition" Version="10.0.11" />
  </ItemGroup>
```

`System.ComponentModel.Composition` stays: MEF (`Composition/ExportCatalogs.cs`, `ServiceExportExtensions`) still
needs it until Lot 3 Task 18 removes MEF and that package.

- [ ] **Step 4: Run tests and build**

Run: `dotnet build System.Net/System.Net.csproj -c Release` then
`dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`.
Expected: build `0 Warning(s), 0 Error(s)`; all tests PASS.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section:

````markdown
### `StaticConfiguration` removed; configuration and caching packages no longer referenced

| Before | After |
|---|---|
| `System.DependencyInjection.StaticConfiguration.Configuration` | removed |
| Xpandables.Net depends on `Microsoft.Extensions.Configuration`, `.Configuration.Json`, `.Configuration.EnvironmentVariables`, `.Caching.Abstractions` | Xpandables.Net depends on `Microsoft.Extensions.Configuration.Abstractions` only |

**Why.** `StaticConfiguration` built a process-wide `IConfiguration` from `appsettings*.json` and environment
variables behind a static property: hidden global state, a duplicate of what the host already builds, and the only
reason the library pulled the JSON and environment-variable configuration providers. The caching package was not
used at all.

**Migration.** Inject `IConfiguration` (registered by the generic host / `WebApplication`) instead of reading
`StaticConfiguration.Configuration`. Outside a host, build it yourself:
`new ConfigurationBuilder().AddJsonFile("appsettings.json", optional: true).AddEnvironmentVariables().Build()` after
adding `Microsoft.Extensions.Configuration.Json` and `Microsoft.Extensions.Configuration.EnvironmentVariables`.
A project that used those providers or `Microsoft.Extensions.Caching.Abstractions` only through Xpandables.Net must
now reference the packages directly.
````

- [ ] **Step 6: Commit**

```bash
git add System.Net/System.Net.csproj BREAKING-CHANGES.md
git commit -m "$(cat <<'EOF'
Remove StaticConfiguration and unused configuration packages

Hidden static configuration duplicated the host; only IConfiguration is needed, so reference its abstractions.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

(The `git rm` in Step 2 already staged the deletion.)

---

### Task 11: Remove the open-generic decorator path

**Files:**
- Modify: `System.Net/DependencyInjection/IServiceDecoratorExtensions.cs:18, 33-34, 37-80, 292-349, 395-490`
- Modify: `BREAKING-CHANGES.md` (`## 10.1.0` section)

**Interfaces:**
- Consumes: none
- Produces: kept public API — `XTryDecorate<TService, TDecorator>(IServiceCollection)`,
  `XTryDecorate<TService>(IServiceCollection, Func<TService, IServiceProvider, TService>)`,
  `XTryDecorate(IServiceCollection, Type, Func<object, IServiceProvider, object>)`,
  `XTryDecorate<TService>(IServiceCollection, Func<TService, TService>)`,
  `XTryDecorate(IServiceCollection, Type, Func<object, object>)`,
  `XTryDecorate(IServiceCollection, Type, Type)`.

Nothing in the repository calls `XTryDecorate` (grep over all `.cs` files outside this file returns nothing), and
there is no test of it. The internal helpers `GetArgumentTypes`, `ArgumentTypeComparer` and `IsSameGenericType`
were used only by `DecorateOpenGenerics`, so they go too.

- [ ] **Step 1: Run the existing tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS.

- [ ] **Step 2: Delete the members (bottom-up)**

In `System.Net/DependencyInjection/IServiceDecoratorExtensions.cs`:
1. Delete lines 395-490: `DecorateOpenGenerics` (with its two attributes), `TryMakeGenericType` (with its two
   attributes), `GetGenericParameterTypeConstraints`, `GetArgumentTypes`, the nested `ArgumentTypeComparer` class,
   `IsSameGenericType`, and the blank line after it. Line 491 (`internal static IServiceCollection DecorateDescriptors(`)
   now follows the blank line after the closing `}` of `XTryDecorate(this IServiceCollection, Type, Type)`.
2. Delete lines 292-349: the doc comment, the two attributes and the body of
   `XTryDecorate(this IServiceCollection services, Type serviceType, Type decoratorType, Type markerType)`, plus the
   blank line after it.
3. Delete lines 37-80: the doc comment, the two attributes and the body of
   `XTryDecorate<TService, TDecorator, TMarker>(this IServiceCollection services)`, plus the blank line after it.
   Line 36 (`{` opening the class) is now followed by the `/// <summary>` of `XTryDecorate<TService, TDecorator>`.
4. Replace the class remarks, lines 33-34:
   ```csharp
   /// methods support both type-based and delegate-based decorators, and include overloads for open generic services with
   /// marker interfaces. All methods throw <see cref="ArgumentNullException"/> if required arguments are null.</remarks>
   ```
   with:
   ```csharp
   /// methods support both type-based and delegate-based decorators. All methods throw <see cref="ArgumentNullException"/>
   /// if required arguments are null.</remarks>
   ```
5. Delete line 18 (`using System.Reflection;` — its only use was `GetTypeInfo()` in the removed overload).

The top of the file (after the license header) is now:

```csharp
using System.Diagnostics.CodeAnalysis;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure
```

`System.Diagnostics.CodeAnalysis` stays for `[DynamicallyAccessedMembers]` on `XTryDecorate<TService, TDecorator>`,
`XTryDecorate(Type, Type)` and `DecorateDescriptor(ServiceDescriptor, Type)`. The remaining members, in order, are the
six public `XTryDecorate` overloads listed above, then `DecorateDescriptors`, the three `DecorateDescriptor`
overloads, `GetServiceDescriptors`, `WithFactory`, `GetInstance`.

Check: `grep -n "RequiresDynamicCode\|RequiresUnreferencedCode\|MakeGenericType\|markerType" System.Net/DependencyInjection/IServiceDecoratorExtensions.cs`
returns nothing.

- [ ] **Step 3: Run tests and build**

Run: `dotnet build System.Net/System.Net.csproj -c Release` then
`dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`.
Expected: build `0 Warning(s), 0 Error(s)`; all tests PASS.

- [ ] **Step 4: Document breaking change**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section:

````markdown
### Open-generic `XTryDecorate` overloads removed

| Before | After |
|---|---|
| `services.XTryDecorate<TService, TDecorator, TMarker>()` | removed |
| `services.XTryDecorate(Type serviceType, Type decoratorType, Type markerType)` | removed |

The `Type`-based and `Func`-based overloads (`XTryDecorate<TService, TDecorator>()`, `XTryDecorate(Type, Type)`,
`XTryDecorate<TService>(Func<...>)`, `XTryDecorate(Type, Func<...>)`) are unchanged.

**Why.** Decorating every closed registration of an open generic whose type arguments implement a marker interface
requires `Type.MakeGenericType` at run time, which is not Native AOT compatible, and nothing in the solution used it.

**Migration.** Decorate each closed service type explicitly, e.g.
`services.XTryDecorate<IHandler<CreateOrder>, LoggingHandler<CreateOrder>>()`, or register the decorator in the
source generator that produces the handler registrations.
````

- [ ] **Step 5: Commit**

```bash
git add System.Net/DependencyInjection/IServiceDecoratorExtensions.cs BREAKING-CHANGES.md
git commit -m "$(cat <<'EOF'
Remove the open-generic XTryDecorate overloads

They close generic types at run time (not AOT compatible) and have no caller.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 12: Named status codes, `QueryableEmpty`, `IsTooManyRequestsOfficial`, `ResultException` serialization, JSON catch

**Files:**
- Modify: `System.Net/HttpStatusCodeExtensions.cs:138, 215, 217-222, 227, 233, 239, 441-460`
- Modify: `System.Net/ExceptionExtensions.cs:157, 217-222, 279, 282`
- Modify: `System.Net/Results/ResultMethods.cs:242, 252`
- Delete: `System.Net/Collections/QueryableEmpty.cs`
- Modify: `System.Net/Composition/ExportCatalogs.cs:24-32`
- Modify: `System.Net/Results/ResultException.cs:18, 79-103`
- Modify: `System.Net/README.md:537`
- Test: `System.Net.Tests/ExceptionExtensionsTests.cs` (append after line 345)
- Modify: `BREAKING-CHANGES.md` (`## 10.1.0` section)

**Interfaces:**
- Consumes: none
- Produces: none new. `HttpStatusCodeExtensions.IsTooManyRequests` (kept) is the only 429 check.

Named members verified against the .NET 10 `System.Net.HttpStatusCode` enum: `UnprocessableContent` = 422 (alias of
`UnprocessableEntity`), `Locked` = 423, `FailedDependency` = 424, `PreconditionRequired` = 428, `TooManyRequests` =
429, `RequestHeaderFieldsTooLarge` = 431, `UnavailableForLegalReasons` = 451, `VariantAlsoNegotiates` = 506,
`InsufficientStorage` = 507, `LoopDetected` = 508, `NotExtended` = 510, `NetworkAuthenticationRequired` = 511.

- [ ] **Step 1: Write the characterization test for the JSON catch**

In `System.Net.Tests/ExceptionExtensionsTests.cs`, insert after line 345 (the closing `}` of
`GetHttpStatusCode_WebException_ReturnsBadGateway`, just before the `}` that closes the class):

```csharp

    [Fact]
    public void GetElementEntries_MalformedJsonInMessage_ReturnsEmpty()
    {
        var ex = new InvalidOperationException("{not json}");

        ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.IsEmpty);
    }
```

- [ ] **Step 2: Run the tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS (the new test passes with the bare `catch` and must keep passing with `catch (JsonException)`:
`JsonDocument.Parse` reports invalid JSON only through `JsonException`).

- [ ] **Step 3: Implement**

**3a. `System.Net/HttpStatusCodeExtensions.cs`** (bottom-up):
- Lines 441-460, replace each numeric cast by the named member (the rest of each line is unchanged):
  `(HttpStatusCode)422` → `HttpStatusCode.UnprocessableContent`, `(HttpStatusCode)423` → `HttpStatusCode.Locked`,
  `(HttpStatusCode)424` → `HttpStatusCode.FailedDependency`, `(HttpStatusCode)428` → `HttpStatusCode.PreconditionRequired`,
  `(HttpStatusCode)429` → `HttpStatusCode.TooManyRequests`, `(HttpStatusCode)431` → `HttpStatusCode.RequestHeaderFieldsTooLarge`,
  `(HttpStatusCode)451` → `HttpStatusCode.UnavailableForLegalReasons`, `(HttpStatusCode)506` → `HttpStatusCode.VariantAlsoNegotiates`,
  `(HttpStatusCode)507` → `HttpStatusCode.InsufficientStorage`, `(HttpStatusCode)508` → `HttpStatusCode.LoopDetected`,
  `(HttpStatusCode)510` → `HttpStatusCode.NotExtended`, `(HttpStatusCode)511` → `HttpStatusCode.NetworkAuthenticationRequired`.
  For example line 441 becomes
  `HttpStatusCode.UnprocessableContent => new DataException(message, innerException), // Unprocessable Entity`.
  (Task 15 rewrites this switch; this step only keeps the intermediate state cast-free.)
- Line 239: `public bool IsNetworkAuthenticationRequired => statusCode == HttpStatusCode.NetworkAuthenticationRequired;`
- Line 233: `public bool IsUnavailableForLegalReasons => statusCode == HttpStatusCode.UnavailableForLegalReasons;`
- Line 227: `public bool IsRequestHeaderFieldsTooLarge => statusCode == HttpStatusCode.RequestHeaderFieldsTooLarge;`
- Delete lines 217-222 (doc comment and `public bool IsTooManyRequestsOfficial => statusCode == (HttpStatusCode)429;`
  plus the blank line after it).
- Line 215: `public bool IsPreconditionRequired => statusCode == HttpStatusCode.PreconditionRequired;`
- Line 138: `public bool IsTooManyRequests => statusCode == HttpStatusCode.TooManyRequests;`

**3b. `System.Net/ExceptionExtensions.cs`** (bottom-up):
- Line 282: `SynchronizationLockException => HttpStatusCode.Locked, // Locked`
- Line 279: `InvalidDataException => HttpStatusCode.UnprocessableContent, // Unprocessable Entity`
- Lines 217-222 — replace

  ```csharp
  			}
  			catch
  			{
  				// Ignore JSON parse errors and move on
  			}
  #pragma warning restore CA1031 // Do not catch general exception types
  ```

  with

  ```csharp
  			}
  			catch (JsonException)
  			{
  				// The segment looked like JSON but is not: there are no entries to collect.
  			}
  ```
- Delete line 157 (`#pragma warning disable CA1031 // Do not catch general exception types`).

**3c. `System.Net/Results/ResultMethods.cs`:**
- Line 242: `public static Result UnprocessableEntity() => new() { StatusCode = HttpStatusCode.UnprocessableContent };`
- Line 252: `public static Result<TValue> UnprocessableEntity<TValue>() => new() { StatusCode = HttpStatusCode.UnprocessableContent };`

**3d. `QueryableEmpty<T>`:**

```bash
git rm System.Net/Collections/QueryableEmpty.cs
```

Its only user is `EmptyCatalog` (MEF, removed with the rest of MEF in Lot 3 Task 18). `Queryable.AsQueryable` is
annotated `RequiresUnreferencedCode`/`RequiresDynamicCode`, and an override cannot carry those attributes, so the
class gets them the same way `RecursiveDirectoryCatalog` (same file) already does; nothing in the repository
instantiates `EmptyCatalog`. In `System.Net/Composition/ExportCatalogs.cs`, replace lines 24-32:

```csharp
/// <summary>
/// Represents an empty catalog of composable parts.
/// </summary>
public sealed class EmptyCatalog : ComposablePartCatalog
{
    /// <inheritdoc/>
    public override IQueryable<ComposablePartDefinition> Parts =>
       new QueryableEmpty<ComposablePartDefinition>();
}
```

with:

```csharp
/// <summary>
/// Represents an empty catalog of composable parts.
/// </summary>
[RequiresUnreferencedCode("EmptyCatalog is part of the MEF integration, which relies on reflection.")]
[RequiresDynamicCode("EmptyCatalog is part of the MEF integration, which relies on runtime code generation.")]
public sealed class EmptyCatalog : ComposablePartCatalog
{
    /// <inheritdoc/>
    public override IQueryable<ComposablePartDefinition> Parts =>
       Array.Empty<ComposablePartDefinition>().AsQueryable();
}
```

**3e. `System.Net/Results/ResultException.cs`** (bottom-up):
- Delete lines 79-103: the private `ResultException(SerializationInfo, StreamingContext)` constructor, the
  `GetObjectData` override (with their `[Obsolete]`/`[EditorBrowsable]` attributes and doc comment) and the blank line
  after `GetObjectData`. Line 104 (`///<inheritdoc/>` of the parameterless constructor) now follows the blank line
  after the `ResultException(string message, Result result, Exception innerException)` constructor.
- Delete line 18 (`using System.Runtime.Serialization;`). `using System.ComponentModel;` stays (`[EditorBrowsable]`).

The parameterless, `(string)` and `(string, Exception)` constructors stay: CA1032 (implement standard exception
constructors) requires them. CA2229 (serialization constructor) only applies to `[Serializable]` types, which
`ResultException` is not.

**3f. `System.Net/README.md` line 537** becomes:

```markdown
| `System.Collections` | `ElementCollection`, `ElementEntry`, `ElementCollectionContext`, `ElementEntryContext` |
```

Checks:
- `grep -rnE "\(HttpStatusCode\)\s*[0-9]" System.Net --include=*.cs` returns nothing.
- `grep -rn "QueryableEmpty\|IsTooManyRequestsOfficial" System.Net --include=*.cs --include=*.md` returns nothing.
- `grep -n "GetObjectData\|CA1031" System.Net/Results/ResultException.cs System.Net/ExceptionExtensions.cs` returns nothing.

- [ ] **Step 4: Run tests and build**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ExceptionExtensionsTests|FullyQualifiedName~HttpStatusCodeExtensionsTests|FullyQualifiedName~ResultExceptionTests|FullyQualifiedName~ResultMethodsTests"`
then `dotnet build System.Net/System.Net.csproj -c Release` and
`dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`.
Expected: PASS; build `0 Warning(s), 0 Error(s)`.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section:

````markdown
### `QueryableEmpty<T>`, `IsTooManyRequestsOfficial` and `ResultException` serialization members removed

| Before | After |
|---|---|
| `new QueryableEmpty<T>()` | `Array.Empty<T>().AsQueryable()` |
| `statusCode.IsTooManyRequestsOfficial` | `statusCode.IsTooManyRequests` |
| `ResultException.GetObjectData(SerializationInfo, StreamingContext)` override and serialization constructor | removed |

**Why.** `QueryableEmpty<T>` re-implemented what `Enumerable`/`Queryable` already provide.
`IsTooManyRequestsOfficial` was an exact duplicate of `IsTooManyRequests`. The serialization members supported
`BinaryFormatter`, which is removed from .NET, and `Exception.GetObjectData` is obsolete (SYSLIB0051).

**Migration.** Use the replacements in the table. A `ResultException` is no longer round-tripped through legacy
`ISerializable` serialization; serialize its `Result` with `ResultJsonContext` instead.
````

- [ ] **Step 6: Commit**

```bash
git add System.Net/HttpStatusCodeExtensions.cs System.Net/ExceptionExtensions.cs System.Net/Results/ResultMethods.cs System.Net/Composition/ExportCatalogs.cs System.Net/Results/ResultException.cs System.Net/README.md System.Net.Tests/ExceptionExtensionsTests.cs BREAKING-CHANGES.md
git commit -m "$(cat <<'EOF'
Use named status codes and drop duplicated or obsolete members

Removes QueryableEmpty, IsTooManyRequestsOfficial and ResultException serialization, and catches only JsonException.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

(The `git rm` in Step 3d already staged the deletion.)

---

### Task 13: Remove BCL duplicates (`DateOnly`/`TimeOnly` converters, caches, `MimeTypes`, `StringFormat`, `DeserializeAnonymousType`)

**Files:**
- Delete: `System.Net/DateOnlyJsonConverter.cs` (`DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`)
- Delete: `System.Net/TimeOnlyJsonConverter.cs` (`TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter`)
- Delete: `System.Net/MemoryAwareCache.cs`, `System.Net/WeakCacheEntry.cs`, `System.Net/MimeType.cs`
- Delete: `System.Net.Tests/DateOnlyJsonConverterTests.cs`, `System.Net.Tests/TimeOnlyJsonConverterTests.cs`,
  `System.Net.Tests/MemoryAwareCacheTests.cs`, `System.Net.Tests/WeakCacheEntryTests.cs`
- Modify: `System.Net/StringExtensions.cs:18-19, 38-57, 68-300`
- Modify: `System.Net.Tests/StringExtensionsTests.cs:1-2, 7-124`
- Modify: `BREAKING-CHANGES.md` (`## 10.1.0` section), `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: none
- Produces: `StringExtensions` keeps exactly `ToElementCollection()` and `SplitTypeName()`.

`DeserializeAnonymousType<T>(T _, JsonSerializerOptions?)` calls `JsonSerializer.Deserialize<T>(string,
JsonSerializerOptions?)` and is marked `RequiresUnreferencedCode`/`RequiresDynamicCode`. It cannot be made AOT safe:
source-generated `JsonTypeInfo<T>` cannot be declared for an anonymous type, and a `JsonTypeInfo<T>` parameter would
make the sample-object parameter pointless. It has no caller in the repository, so it is removed.
`ToElementCollection()` already uses `ElementCollectionContext.Default.ElementCollection` (AOT safe) and
`SplitTypeName()` uses a `[GeneratedRegex]` (AOT safe); both stay.

No remaining System.Net code references the removed types (`DefaultJsonSerializerContext` and the other JSON
contexts do not list the converters; `System.Net/README.md` mentions none of them).

- [ ] **Step 1: Run the existing tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS.

- [ ] **Step 2: Delete the files and their tests**

```bash
git rm System.Net/DateOnlyJsonConverter.cs System.Net/TimeOnlyJsonConverter.cs System.Net/MemoryAwareCache.cs System.Net/WeakCacheEntry.cs System.Net/MimeType.cs System.Net.Tests/DateOnlyJsonConverterTests.cs System.Net.Tests/TimeOnlyJsonConverterTests.cs System.Net.Tests/MemoryAwareCacheTests.cs System.Net.Tests/WeakCacheEntryTests.cs
```

- [ ] **Step 3: Trim `StringExtensions` and its tests**

In `System.Net/StringExtensions.cs` (bottom-up):
1. Delete lines 68-300: the 12 `StringFormat` overloads (6 with `CultureInfo`, 6 invariant) with their doc comments,
   and the blank line after the last one. Line 301 (`/// <summary>` of `SplitTypeName`) now follows the blank line
   after `ToElementCollection()`.
2. Delete lines 38-57: the doc comment, the two `Requires*` attributes and the body of `DeserializeAnonymousType`,
   plus the blank line after it. Line 37 (`{` opening `extension(string value)`) is now followed by the
   `/// <summary>` of `ToElementCollection()`.
3. Delete lines 18-19 (`using System.Diagnostics.CodeAnalysis;` and `using System.Globalization;`).

Resulting file after the license header:

```csharp
using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace System;

/// <summary>
/// Provides extension methods for working with string values.
/// </summary>
/// <remarks>This class contains methods that extend the functionality of the string type, enabling additional
/// operations such as deserialization or conversion. All methods are static and are intended to be used as extension
/// methods on string instances.</remarks>
public static partial class StringExtensions
{
	/// <summary>
	/// </summary>
	/// <param name="value">The string value.</param>
	extension(string value)
	{
		/// <summary>
		/// Deserializes the current JSON string value to an instance of the ElementCollection class.
		/// </summary>
		/// <returns>An ElementCollection object representing the deserialized JSON value, or null if the value cannot be
		/// deserialized.</returns>
		/// <exception cref="JsonException">Thrown when the JSON is invalid or cannot be deserialized to an ElementCollection.</exception>
		/// <exception cref="NotSupportedException">Thrown when the type is not supported for deserialization.</exception>
		public ElementCollection ToElementCollection() =>
			JsonSerializer.Deserialize(value, ElementCollectionContext.Default.ElementCollection);

		/// <summary>
		/// Splits the type name stored in the current instance into its constituent parts based on common naming
		/// conventions, such as transitions between lowercase and uppercase letters, acronyms, and digits.
		/// </summary>
		/// <remarks>This method is useful for formatting type names for display or analysis, especially
		/// when working with names that use PascalCase, camelCase, or include acronyms and digits.</remarks>
		/// <returns>A string containing the separated parts of the type name, joined by spaces.</returns>
		/// <exception cref="InvalidOperationException">Thrown if the regular expression used to split the type name fails to produce matches.</exception>
		public string SplitTypeName()
		{
			ArgumentNullException.ThrowIfNull(value);

			// Regex to split on transitions: lowercase?uppercase, acronym?normal, letter?digit, digit?letter
			MatchCollection parts = TypeNameFormaterRegex().Matches(value)
							 ?? throw new InvalidOperationException("Regex failed");

			return string.Join(" ", parts);
		}
	}

	[GeneratedRegex(@"([A-Z]+(?=$|[A-Z][a-z0-9])|[A-Z]?[a-z0-9]+)")]
	private static partial Regex TypeNameFormaterRegex();

}
```

In `System.Net.Tests/StringExtensionsTests.cs` (bottom-up):
1. Delete lines 7-124: the 14 `StringFormat_*` tests (`StringFormat_WithCulture_OneArg_FormatsCorrectly` through
   `StringFormat_InvariantCulture_NullValue_ThrowsArgumentNullException`) and the blank line after them. Line 6 (`{`)
   is now followed by `[Fact]` of `SplitTypeName_PascalCase_SplitsIntoWords`.
2. Delete lines 1-2 (`using System.Globalization;` and the blank line). The file starts with `namespace System.Tests;`.

Checks:
- `grep -rn "OnlyJsonConverter\|MemoryAwareCache\|WeakCacheEntry\|MimeTypes\|StringFormat\|DeserializeAnonymousType" System.Net System.Net.Tests --include=*.cs --include=*.md`
  returns nothing.

- [ ] **Step 4: Run tests and build**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~StringExtensionsTests"`
then `dotnet build System.Net/System.Net.csproj -c Release` and
`dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`.
Expected: PASS (8 `SplitTypeName_*` tests); build `0 Warning(s), 0 Error(s)`.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section:

````markdown
### Types and helpers duplicating the BCL removed

| Before | After |
|---|---|
| `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter` | nothing: System.Text.Json serializes `DateOnly`/`TimeOnly` (and their nullable forms) natively as ISO 8601 |
| `MemoryAwareCache<TKey, TValue>`, `WeakCacheEntry<T>` | `IMemoryCache` (`Microsoft.Extensions.Caching.Memory`) or `HybridCache` (`Microsoft.Extensions.Caching.Hybrid`) |
| `MimeTypes.Mappings`, `MimeTypes.GetMimeType(path)` | `System.Net.Mime.MediaTypeNames` constants; ASP.NET Core `FileExtensionContentTypeProvider.TryGetContentType(path, out type)` for extension lookup |
| `"...".StringFormat(culture, args...)`, `"...".StringFormat(args...)` (12 overloads) | `string.Format(culture, format, args)`, interpolated strings, `string.Create(CultureInfo.InvariantCulture, $"...")`, or `CompositeFormat.Parse(format)` for a hot template reused many times |
| `json.DeserializeAnonymousType(sample, options)` | `JsonSerializer.Deserialize(json, MyContext.Default.MyType)` with a named type in a `JsonSerializerContext` |

**Why.** Each of these re-implements something .NET 10 ships (JSON date/time support, memory caches, media-type
constants, composite formatting). `DeserializeAnonymousType` required `RequiresUnreferencedCode` and
`RequiresDynamicCode`: an anonymous type cannot have source-generated JSON metadata, so it can never be AOT safe.

**Migration.** Remove the converter registrations (a value written by the removed converters in a non-ISO culture
format must be migrated to ISO 8601 `yyyy-MM-dd` / `HH:mm:ss.fffffff`). Replace the other members as shown in the
table.
````

Append to `docs/superpowers/pending-adjustments.md`:

```markdown
| AspNetCore.Net | AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:60-64 | `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter` (doc sample, `// Culture-aware converters`) | Delete the five lines; System.Text.Json handles `DateOnly`/`TimeOnly` natively |
| System.Rests | System.Rests/RestSettings.cs:225 | Doc remark naming a non-existent `System.MimeTypes` namespace | `System.Net.Mime.MediaTypeNames` |
| System.Rests.Tests | System.Rests.Tests/RestMimeTests.cs:1-186 | `MimeTypes.GetMimeType` (whole test class) | Delete the class; test `FileExtensionContentTypeProvider` instead if System.Rests needs extension lookup |
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/StringExtensions.cs System.Net.Tests/StringExtensionsTests.cs BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
git commit -m "$(cat <<'EOF'
Remove helpers that duplicate the BCL

DateOnly/TimeOnly converters, MemoryAwareCache, WeakCacheEntry, MimeTypes and StringFormat have BCL equivalents;
DeserializeAnonymousType cannot be AOT safe.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

(The `git rm` in Step 2 already staged the deletions.)

---

### Task 14: `TextGenerator.Generate` uses `RandomNumberGenerator.GetString`

**Files:**
- Modify: `System.Net/TextGenerator.cs` (the `using System.Text;` line and the `Generate(int, string)` member)
- Test: `System.Net.Tests/TextGeneratorTests.cs` (append at the end of the class)

**Interfaces:**
- Consumes: `TextGenerator.LookupCharacters` as fixed by Lot 1 Task 5 (do not edit the constant here).
- Produces: unchanged signatures `TextGenerator.Generate(int length)` and
  `TextGenerator.Generate(int length, string lookupCharacters)`; same validation (`ArgumentOutOfRangeException` for
  `length < 1` or `> ushort.MaxValue`, `ArgumentNullException` for null, `ArgumentException` for empty/whitespace
  lookup).

- [ ] **Step 1: Write the characterization tests**

Append to `System.Net.Tests/TextGeneratorTests.cs`, just before the `}` that closes the class:

```csharp

    [Fact]
    public void Generate_DefaultLookup_AllCharactersAreFromLookupAndLengthMatches()
    {
        string result = TextGenerator.Generate(1000);

        Assert.Equal(1000, result.Length);
        Assert.All(result, c => Assert.Contains(c, TextGenerator.LookupCharacters));
    }

    [Fact]
    public void Generate_SingleCharacterLookup_RepeatsThatCharacter()
    {
        Assert.Equal("xxxx", TextGenerator.Generate(4, "x"));
    }
```

- [ ] **Step 2: Run the tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~TextGeneratorTests"`
Expected: PASS (these pin current behaviour; the refactor must keep them green).

- [ ] **Step 3: Implement**

In `System.Net/TextGenerator.cs`, replace the block that starts at
`/// <exception cref="ArgumentException">Thrown when the lookupCharacters` (the last doc line group of
`Generate(int length, string lookupCharacters)`) and ends at that method's closing `}` — i.e. the three-line
`ArgumentException` doc, the signature and the whole body with the `StringBuilder`, `RandomNumberGenerator.Create()`,
`count`/`offset`/`max` computation and the rejection-sampling loop — with:

```csharp
	/// <exception cref="ArgumentException">Thrown when the lookupCharacters
	/// is null or whitespace.</exception>
	public static string Generate(int length, string lookupCharacters)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(length, ushort.MaxValue);
		ArgumentException.ThrowIfNullOrWhiteSpace(lookupCharacters);

		return RandomNumberGenerator.GetString(lookupCharacters, length);
	}
```

Then delete the line `using System.Text;` (line 18; `StringBuilder` is no longer used). `using
System.Security.Cryptography;` stays. `RandomNumberGenerator.GetString` samples uniformly without modulo bias, which
is what the removed loop implemented by hand; the old "too many characters for a 4-byte sample" condition could never
trigger and disappears.

- [ ] **Step 4: Run tests and build**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~TextGeneratorTests|FullyQualifiedName~TextCryptographyTests"`
then `dotnet build System.Net/System.Net.csproj -c Release`.
Expected: PASS (`TextCryptography` calls `TextGenerator.Generate(12)`); build `0 Warning(s), 0 Error(s)`.

- [ ] **Step 5: Commit**

```bash
git add System.Net/TextGenerator.cs System.Net.Tests/TextGeneratorTests.cs
git commit -m "$(cat <<'EOF'
Generate random text with RandomNumberGenerator.GetString

The BCL method does the unbiased sampling the hand-written loop reimplemented.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 15: HTTP status ⇄ exception mapping

**Files:**
- Modify: `System.Net/HttpStatusCodeExtensions.cs` (`GetException`, lines 400-459 after Task 12; usings lines 17 and 19)
- Modify: `System.Net/ExceptionExtensions.cs` (`GetHttpStatusCode`, lines 224-312 after Task 12; using line 19)
- Test: `System.Net.Tests/HttpStatusCodeExtensionsTests.cs:2, 305-400`
- Test: `System.Net.Tests/ExceptionExtensionsTests.cs:161-345`
- Modify: `BREAKING-CHANGES.md` (`## 10.1.0` section), `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: named `HttpStatusCode` members (Task 12).
- Produces: `HttpStatusCodeExtensions.GetException(this HttpStatusCode, string message, Exception? innerException = null)`
  and `ExceptionExtensions.GetHttpStatusCode(this Exception)` with the mapping below; invariant
  `code.GetException(msg).GetHttpStatusCode() == code` for every defined 4xx/5xx code. `IHttpStatusCodeExtension` /
  `HttpStatusCodeExtension.GetException` delegate to it (unchanged code).

Existing tests replaced by this task (old expectation → new):

| File | Test | Old | New |
|---|---|---|---|
| HttpStatusCodeExtensionsTests | `GetException_Unauthorized_ReturnsUnauthorizedAccessException` | `UnauthorizedAccessException` | `AuthenticationException` (theory row) |
| HttpStatusCodeExtensionsTests | `GetException_Forbidden_ReturnsSecurityException` | `SecurityException` | `UnauthorizedAccessException` (theory row) |
| HttpStatusCodeExtensionsTests | `GetException_Conflict_ReturnsIOException` | `IOException` | `HttpRequestException` with `StatusCode = 409` |
| HttpStatusCodeExtensionsTests | `GetException_BadGateway_ReturnsWebException` | `WebException` | `HttpRequestException` with `StatusCode = 502` |
| HttpStatusCodeExtensionsTests | `GetException_ProxyAuthenticationRequired_ReturnsAuthenticationException` | `AuthenticationException` | `HttpRequestException` with `StatusCode = 407` |
| HttpStatusCodeExtensionsTests | `GetException_GatewayTimeout_ReturnsTimeoutException` | `TimeoutException` | `HttpRequestException` with `StatusCode = 504` |
| HttpStatusCodeExtensionsTests | `GetException_BadRequest_…`, `_NotFound_…`, `_InternalServerError_…`, `_NotImplemented_…`, `_RequestTimeout_…`, `_MethodNotAllowed_…` | unchanged expectation | folded into the theory |
| ExceptionExtensionsTests | `GetHttpStatusCode_UnauthorizedAccessException_ReturnsUnauthorized` | 401 | 403 |
| ExceptionExtensionsTests | `GetHttpStatusCode_IOException_ReturnsConflict` | 409 | 500 |
| ExceptionExtensionsTests | `GetHttpStatusCode_TaskCanceledException_ReturnsGatewayTimeout` | 504 | 499 |
| ExceptionExtensionsTests | `GetHttpStatusCode_OperationCanceledException_ReturnsGatewayTimeout` | 504 | 499 |
| ExceptionExtensionsTests | `GetHttpStatusCode_UnknownException_ReturnsInternalServerError` (asserted `(HttpStatusCode)422` for `InvalidDataException`) | 422 | 422 as `HttpStatusCode.UnprocessableContent` |
| ExceptionExtensionsTests | `GetHttpStatusCode_WebException_ReturnsBadGateway` | 502 | 500 |
| ExceptionExtensionsTests | the other `GetHttpStatusCode_*` facts (ArgumentNull, Argument, Validation, AuthenticationException, Security, FileNotFound, KeyNotFound, NotSupported, Timeout, InvalidOperation, NotImplemented, Format) | unchanged expectation | folded into the theory; `GetHttpStatusCode_NullException_ThrowsArgumentNullException` kept as is |

- [ ] **Step 1: Write the failing tests**

**1a.** In `System.Net.Tests/HttpStatusCodeExtensionsTests.cs`, replace lines 305-401 (every `[Fact]` from
`GetException_BadRequest_ReturnsArgumentException` through `GetException_GatewayTimeout_ReturnsTimeoutException`,
including the blank line after the last one; `GetException_NullMessage_ThrowsArgumentNullException` at line 402 and
everything after it stay) with:

```csharp
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, typeof(ArgumentException))]
    [InlineData(HttpStatusCode.Unauthorized, typeof(AuthenticationException))]
    [InlineData(HttpStatusCode.Forbidden, typeof(UnauthorizedAccessException))]
    [InlineData(HttpStatusCode.NotFound, typeof(KeyNotFoundException))]
    [InlineData(HttpStatusCode.MethodNotAllowed, typeof(NotSupportedException))]
    [InlineData(HttpStatusCode.RequestTimeout, typeof(TimeoutException))]
    [InlineData(HttpStatusCode.UnprocessableContent, typeof(InvalidDataException))]
    [InlineData(HttpStatusCode.InternalServerError, typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.NotImplemented, typeof(NotImplementedException))]
    public void GetException_MappedStatus_ReturnsSpecificException(HttpStatusCode code, Type expectedType)
    {
        Exception ex = code.GetException("message");

        Assert.IsType(expectedType, ex);
        Assert.Equal("message", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.PaymentRequired)]
    [InlineData(HttpStatusCode.ProxyAuthenticationRequired)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.PreconditionFailed)]
    [InlineData(HttpStatusCode.Locked)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.InsufficientStorage)]
    [InlineData(HttpStatusCode.NetworkAuthenticationRequired)]
    public void GetException_OtherStatus_ReturnsHttpRequestExceptionCarryingTheCode(HttpStatusCode code)
    {
        var inner = new InvalidOperationException("inner");

        Exception ex = code.GetException("message", inner);

        HttpRequestException httpException = Assert.IsType<HttpRequestException>(ex);
        Assert.Equal(code, httpException.StatusCode);
        Assert.Equal("message", httpException.Message);
        Assert.Same(inner, httpException.InnerException);
    }

    public static TheoryData<HttpStatusCode> ErrorStatusCodes()
    {
        var data = new TheoryData<HttpStatusCode>();
        foreach (HttpStatusCode code in Enum.GetValues<HttpStatusCode>().Distinct())
        {
            if ((int)code is >= 400 and <= 599)
            {
                data.Add(code);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ErrorStatusCodes))]
    public void GetException_ThenGetHttpStatusCode_ReturnsTheSameCode(HttpStatusCode code)
    {
        HttpStatusCode roundTripped = code.GetException("message").GetHttpStatusCode();

        Assert.Equal(code, roundTripped);
    }

```

(`Distinct()` matters: `UnprocessableEntity` and `UnprocessableContent` are two names for 422.) Then delete line 2
(`using System.Security;` — `SecurityException` is no longer referenced in this file). `HttpRequestException` needs no
using: `System.Net.Http` is an implicit global using of the test project.

**1b.** In `System.Net.Tests/ExceptionExtensionsTests.cs`, replace lines 161-345 (from the `[Fact]` above
`GetHttpStatusCode_ArgumentNullException_ReturnsBadRequest` through the closing `}` of
`GetHttpStatusCode_WebException_ReturnsBadGateway`; the Task 12 test `GetElementEntries_MalformedJsonInMessage_ReturnsEmpty`
after it stays) with:

```csharp
    public static TheoryData<Exception, HttpStatusCode> ExceptionToStatusCode => new()
    {
        { new HttpRequestException("m", null, HttpStatusCode.Conflict), HttpStatusCode.Conflict },
        { new HttpRequestException("m", null, HttpStatusCode.BadGateway), HttpStatusCode.BadGateway },
        { new HttpRequestException("m"), HttpStatusCode.InternalServerError },
        { new ArgumentException("bad arg"), HttpStatusCode.BadRequest },
        { new ArgumentNullException("param"), HttpStatusCode.BadRequest },
        { new ArgumentOutOfRangeException("param"), HttpStatusCode.BadRequest },
        { new ValidationException("invalid"), HttpStatusCode.BadRequest },
        { new FormatException(), HttpStatusCode.BadRequest },
        { new AuthenticationException(), HttpStatusCode.Unauthorized },
        { new UnauthorizedAccessException(), HttpStatusCode.Forbidden },
        { new SecurityException(), HttpStatusCode.Forbidden },
        { new KeyNotFoundException(), HttpStatusCode.NotFound },
        { new FileNotFoundException("file missing"), HttpStatusCode.NotFound },
        { new DirectoryNotFoundException(), HttpStatusCode.NotFound },
        { new NotSupportedException(), HttpStatusCode.MethodNotAllowed },
        { new TimeoutException(), HttpStatusCode.RequestTimeout },
        { new InvalidDataException(), HttpStatusCode.UnprocessableContent },
        { new NotImplementedException(), HttpStatusCode.NotImplemented },
        { new OperationCanceledException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
        { new TaskCanceledException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
        { new OperationCanceledException(), (HttpStatusCode)499 },
        { new TaskCanceledException(), (HttpStatusCode)499 },
        { new InvalidOperationException(), HttpStatusCode.InternalServerError },
        { new IOException(), HttpStatusCode.InternalServerError },
        { new SynchronizationLockException(), HttpStatusCode.InternalServerError },
        { new InvalidProgramException(), HttpStatusCode.InternalServerError },
        { new System.Net.WebException(), HttpStatusCode.InternalServerError },
        { new System.Data.DuplicateNameException(), HttpStatusCode.InternalServerError },
        { new Exception(), HttpStatusCode.InternalServerError },
        // Review Focus 4: a domain subclass maps through its BCL base type.
        { new OrderNotFoundException(), HttpStatusCode.NotFound },
    };

    private sealed class OrderNotFoundException : KeyNotFoundException;

    [Theory]
    [MemberData(nameof(ExceptionToStatusCode))]
    public void GetHttpStatusCode_MapsExceptionToStatusCode(Exception exception, HttpStatusCode expected)
    {
        HttpStatusCode statusCode = exception.GetHttpStatusCode();

        Assert.Equal(expected, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Exception)null!).GetHttpStatusCode());
    }
```

(499 is a test-only literal: `HttpStatusCode` has no member for it. The theory data holds exception instances, which
xUnit cannot serialize; it runs them as one test case, which is fine.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~HttpStatusCodeExtensionsTests|FullyQualifiedName~ExceptionExtensionsTests"`
Expected: FAIL — e.g. `GetException_MappedStatus_ReturnsSpecificException(Unauthorized, AuthenticationException)`
gets `UnauthorizedAccessException`; every `GetException_OtherStatus_*` row gets a non-`HttpRequestException`;
round-trip fails for 402, 406, 407, 410, 411, 412, 413, 414, 415, 416, 417, 421, 424, 426, 428, 429, 431, 451, 502,
503, 504, 505, 506, 507, 508, 510, 511; `GetHttpStatusCode_MapsExceptionToStatusCode` fails on the
`HttpRequestException`, `UnauthorizedAccessException`, cancellation, `IOException`, `SynchronizationLockException`,
`InvalidProgramException`, `WebException` and `DuplicateNameException` rows.

- [ ] **Step 3: Implement**

**3a.** In `System.Net/HttpStatusCodeExtensions.cs`, replace the whole `GetException` member — from the
`/// <summary>` line directly above `/// Maps the current HTTP status code to an appropriate .NET exception instance`
down to the method's closing `}` (lines 400-459 after Task 12; the `}` closing the `extension` block and the `}`
closing the class stay) with:

```csharp
		/// <summary>
		/// Maps the current HTTP status code to a .NET exception instance with the specified message.
		/// </summary>
		/// <remarks>A specific exception type is returned only where its meaning matches the status code:
		/// 400 <see cref="ArgumentException"/>, 401 <see cref="AuthenticationException"/>, 403
		/// <see cref="UnauthorizedAccessException"/>, 404 <see cref="KeyNotFoundException"/>, 405
		/// <see cref="NotSupportedException"/>, 408 <see cref="TimeoutException"/>, 422 <see cref="InvalidDataException"/>,
		/// 500 <see cref="InvalidOperationException"/> and 501 <see cref="NotImplementedException"/>. Every other code
		/// returns an <see cref="HttpRequestException"/> whose <see cref="HttpRequestException.StatusCode"/> carries the
		/// code, so that <c>code.GetException(message).GetHttpStatusCode()</c> returns <c>code</c> for every 4xx and 5xx
		/// code.</remarks>
		/// <param name="message">The message to include in the created exception. Cannot be null.</param>
		/// <param name="innerException">An optional inner exception to include as the cause of the returned exception.</param>
		/// <returns>An exception instance corresponding to the current HTTP status code, initialized with the specified message.</returns>
		public Exception GetException(string message, Exception? innerException = null)
		{
			ArgumentNullException.ThrowIfNull(message);

			return statusCode switch
			{
				HttpStatusCode.BadRequest => new ArgumentException(message, innerException),
				HttpStatusCode.Unauthorized => new AuthenticationException(message, innerException),
				HttpStatusCode.Forbidden => new UnauthorizedAccessException(message, innerException),
				HttpStatusCode.NotFound => new KeyNotFoundException(message, innerException),
				HttpStatusCode.MethodNotAllowed => new NotSupportedException(message, innerException),
				HttpStatusCode.RequestTimeout => new TimeoutException(message, innerException),
				HttpStatusCode.UnprocessableContent => new InvalidDataException(message, innerException),
				HttpStatusCode.InternalServerError => new InvalidOperationException(message, innerException),
				HttpStatusCode.NotImplemented => new NotImplementedException(message, innerException),
				_ => new HttpRequestException(message, innerException, statusCode)
			};
		}
```

Then delete `using System.Security;` (line 19) and `using System.Data;` (line 17). The usings are now exactly:

```csharp
using System.Net;
using System.Security.Authentication;
```

(`HttpRequestException` comes from the implicit global `using System.Net.Http;`.)

**3b.** In `System.Net/ExceptionExtensions.cs`, replace lines 224-312 (from the `/// <summary>` of `GetHttpStatusCode`
through the `}` that closes the class) with:

```csharp
	// Non-standard "client closed request" (nginx). HttpStatusCode has no member for it.
	private const HttpStatusCode ClientClosedRequest = (HttpStatusCode)499;

	/// <summary>
	/// Maps the provided exception to an appropriate HTTP status code.
	/// </summary>
	/// <remarks>The first matching rule wins: an <see cref="HttpRequestException"/> carrying a status code returns
	/// that code; <see cref="ArgumentException"/> (and subclasses), <see cref="ValidationException"/> and
	/// <see cref="FormatException"/> return 400; <see cref="AuthenticationException"/> returns 401;
	/// <see cref="UnauthorizedAccessException"/> and <see cref="SecurityException"/> return 403;
	/// <see cref="KeyNotFoundException"/>, <see cref="FileNotFoundException"/> and
	/// <see cref="DirectoryNotFoundException"/> return 404; <see cref="NotSupportedException"/> returns 405;
	/// <see cref="TimeoutException"/> returns 408; <see cref="InvalidDataException"/> returns 422;
	/// <see cref="NotImplementedException"/> returns 501; an <see cref="OperationCanceledException"/> caused by a
	/// <see cref="TimeoutException"/> returns 504 and any other <see cref="OperationCanceledException"/> returns the
	/// non-standard 499 (client closed request); anything else returns 500.</remarks>
	/// <param name="exception">The exception to map to an HTTP status code.</param>
	/// <returns>The corresponding HTTP status code.</returns>
	public static HttpStatusCode GetHttpStatusCode(this Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		return exception switch
		{
			HttpRequestException { StatusCode: { } statusCode } => statusCode,
			ArgumentException or ValidationException or FormatException => HttpStatusCode.BadRequest,
			AuthenticationException => HttpStatusCode.Unauthorized,
			UnauthorizedAccessException or SecurityException => HttpStatusCode.Forbidden,
			KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException => HttpStatusCode.NotFound,
			NotSupportedException => HttpStatusCode.MethodNotAllowed,
			TimeoutException => HttpStatusCode.RequestTimeout,
			InvalidDataException => HttpStatusCode.UnprocessableContent,
			NotImplementedException => HttpStatusCode.NotImplemented,
			OperationCanceledException { InnerException: TimeoutException } => HttpStatusCode.GatewayTimeout,
			OperationCanceledException => ClientClosedRequest,
			_ => HttpStatusCode.InternalServerError
		};
	}
}
```

Then delete `using System.Data;` (line 19). The usings are now exactly:

```csharp
using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
```

The `ClientClosedRequest` constant is the only numeric `HttpStatusCode` cast left in System.Net, by necessity.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~HttpStatusCodeExtensionsTests|FullyQualifiedName~ExceptionExtensionsTests"`
then `dotnet build System.Net/System.Net.csproj -c Release` and
`dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`.
Expected: PASS (all, including `ResultExtensionsTests`/`ResultTests`, whose exception inputs —
`InvalidOperationException`, `ArgumentException` — keep their codes); build `0 Warning(s), 0 Error(s)`.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md` at the end of the `## 10.1.0` section:

````markdown
### HTTP status ⇄ exception mapping rewritten

`HttpStatusCode.GetException(message)` now returns a specific exception only where its meaning matches, and an
`HttpRequestException` carrying the code otherwise:

| Status | Before | After |
|---|---|---|
| 401 | `UnauthorizedAccessException` | `AuthenticationException` |
| 403 | `SecurityException` | `UnauthorizedAccessException` |
| 422 | `DataException` | `InvalidDataException` |
| 400, 404, 405, 408, 500, 501 | `ArgumentException`, `KeyNotFoundException`, `NotSupportedException`, `TimeoutException`, `InvalidOperationException`, `NotImplementedException` | unchanged |
| every other code (e.g. 402, 407, 409, 412, 423, 429, 502, 503, 504, 507, 511, and 1xx-3xx) | `InvalidOperationException`, `IOException`, `AuthenticationException`, `VersionNotFoundException`, `SynchronizationLockException`, `WebException`, `TimeoutException`, `InsufficientMemoryException`, ... | `HttpRequestException` with `StatusCode` set to the code |

`exception.GetHttpStatusCode()` changes for:

| Exception | Before | After |
|---|---|---|
| `HttpRequestException` with a `StatusCode` | 500 | its `StatusCode` |
| `UnauthorizedAccessException` | 401 | 403 |
| `IOException` (other than `FileNotFoundException`/`DirectoryNotFoundException`), `DuplicateNameException` | 409 | 500 |
| `VersionNotFoundException` | 412 | 500 |
| `SynchronizationLockException` | 423 | 500 |
| `WebException` | 502 | 500 |
| `InvalidProgramException` | 503 | 500 |
| `OperationCanceledException` / `TaskCanceledException` | 504 | 504 when `InnerException` is a `TimeoutException` (e.g. `HttpClient` timeout), otherwise 499 (non-standard "client closed request") |

**Why.** The old tables mapped by loose analogy (401 → "unauthorized access", 409 → I/O error, 502 → `WebException`),
so a status code did not survive a round trip. `code.GetException(msg).GetHttpStatusCode() == code` now holds for
every defined 4xx and 5xx code, and `UnauthorizedAccessException` means "authenticated but not allowed" (403) while
`AuthenticationException` means "not authenticated" (401).

**Migration.** Throw `AuthenticationException` where a 401 is intended and `UnauthorizedAccessException` for 403.
Code that caught the old exception types returned by `GetException` for unmapped codes must catch
`HttpRequestException` and read `StatusCode`. Callers that treated cancellation as 504 must handle 499.
````

Append to `docs/superpowers/pending-adjustments.md`:

```markdown
| System.Rests | System.Rests/RestClient.cs:219 | `exception.GetHttpStatusCode()` (behaviour change) | Review: caller-cancelled requests now yield 499 (was 504), `IOException` 500 (was 409), `HttpRequestException` with a `StatusCode` yields that code (was 500); adjust expectations and tests |
| System.Handlers | System.Handlers/AuthorizationBehavior.cs:75 | `UnauthorizedAccessException` for an unauthenticated user now maps to 403 (was 401) | Throw `AuthenticationException` for the unauthenticated case (401); keep `UnauthorizedAccessException` at :84 for a missing role (403); update `System.Handlers.Tests/AuthorizationBehaviorTests.cs:28-45` |
| System.Events | System.Events/Domain/Aggregate.cs:280 | `UnauthorizedAccessException` now maps to 403 (was 401) | Confirm 403 is intended (unauthorized event); no code change if so |
| AspNetCore.Net | AspNetCore.Net/Http/ResultMiddleware.cs:85, AspNetCore.Net/Http/ResultProblemDetailsService.cs:64 | `exception.ToResult()` uses the new `GetHttpStatusCode` mapping | Review status expectations (403 for `UnauthorizedAccessException`, 499 for cancellation) in middleware and its tests |
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/HttpStatusCodeExtensions.cs System.Net/ExceptionExtensions.cs System.Net.Tests/HttpStatusCodeExtensionsTests.cs System.Net.Tests/ExceptionExtensionsTests.cs BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
git commit -m "$(cat <<'EOF'
Make the HTTP status and exception mappings round-trip

Specific exceptions only where the meaning matches; otherwise HttpRequestException carries the code.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Notes for the plan assembler

**Spec ambiguities resolved**
- `QueryableEmpty` → `Array.Empty<T>().AsQueryable()` (Task 12): `Queryable.AsQueryable` carries
  `RequiresUnreferencedCode`/`RequiresDynamicCode`, and the only caller is the `EmptyCatalog.Parts` override, which
  cannot carry them. To keep the build at 0 warnings, `EmptyCatalog` gets class-level `[RequiresUnreferencedCode]` /
  `[RequiresDynamicCode]`, exactly like `RecursiveDirectoryCatalog` in the same file. Nothing instantiates
  `EmptyCatalog`. **Lot 3 Task 18 must delete `Composition/ExportCatalogs.cs` (both catalogs, with those
  attributes)** — otherwise DoD #1 (no `Requires*`) fails. Deleting `EmptyCatalog` already in Task 12 would also work.
- Task 11 also removes the internal helpers `GetArgumentTypes`, `ArgumentTypeComparer`, `IsSameGenericType`: they were
  used only by `DecorateOpenGenerics`. No test or project uses any `XTryDecorate` overload.
- `DeserializeAnonymousType` (Task 13) is removed: it needs reflection-based JSON and an anonymous type cannot get
  source-generated metadata.
- 499 has no `HttpStatusCode` member: Task 15 keeps one named `private const HttpStatusCode ClientClosedRequest =
  (HttpStatusCode)499;` in `ExceptionExtensions` — the only numeric cast left in System.Net. Not made public (YAGNI).
- Task 12 replaces the numeric casts inside the old `GetException`/`GetHttpStatusCode` switches even though Task 15
  rewrites them, so every commit is cast-free as requested.
- `HttpStatusCode.UnprocessableContent` (RFC 9110 name) is used for 422 everywhere, including
  `Result.UnprocessableEntity()` (`ResultMethods.cs:242, 252`); the `Title` switch keeps its existing
  `HttpStatusCode.UnprocessableEntity` arm (same value, one arm only).
- Only library casts are replaced. Test casts remain where no named member exists or the test is out of scope:
  `(HttpStatusCode)100/101/999` and `(HttpStatusCode)429` in `HttpStatusCodeExtensionsTests.cs:47, 53, 54, 162, 250`,
  `(HttpStatusCode)422` in `ResultMethodsTests.cs:289, 298`.
- `ResultException`: the three standard constructors that throw `NotSupportedException` are kept because CA1032
  requires them; only the `ISerializable` constructor and `GetObjectData` go.
- Task 14 needs no BREAKING-CHANGES entry: signatures and validation are unchanged.
- MIGRATION.md / CHANGELOG.md are not edited in this lot (COMMON.md asks only for BREAKING-CHANGES and
  pending-adjustments); the BREAKING-CHANGES entries carry the migration text for the docs task to reuse.

**Risks found and handled**
- Task 10: MEF code needs only `IConfiguration` → `Microsoft.Extensions.Configuration.Abstractions` suffices; no
  package must wait for Task 18 except `System.ComponentModel.Composition`, which Task 18 removes as the spec already
  says. `Microsoft.Extensions.Primitives` (`StringValues`) still comes transitively via Configuration.Abstractions.
- The whole lot (Tasks 9-15 applied together) was dry-run on a copy: `dotnet build System.Net -c Release` → 0 warnings,
  0 errors; `System.Net.Tests` → all pass.

**Public API produced / changed that later lots must use**
- `HttpStatusCodeExtensions.GetException(this HttpStatusCode, string, Exception? = null)` — new mapping (Task 15).
- `ExceptionExtensions.GetHttpStatusCode(this Exception)` — new mapping; cancellation → 499 / 504 (Task 15).
- `StringExtensions`: only `ToElementCollection()` and `SplitTypeName()` remain.
- `ObjectExtensions`: only `IsNull`, `As<T>()`, `As<T>(T?)`, `AsRequired<T>()`, `When(...)` ×2 remain.
- `IServiceDecoratorExtensions`: six `XTryDecorate` overloads remain (Type/Func based); no open-generic overloads.
- Removed types: `StaticConfiguration`, `QueryableEmpty<T>`, `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`,
  `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter`, `MemoryAwareCache<TKey,TValue>`, `WeakCacheEntry<T>`,
  `MimeTypes`. Removed members: `ChangeTypeNullable` ×2, `IsTooManyRequestsOfficial`, 12 × `StringFormat`,
  `DeserializeAnonymousType`, `ResultException.GetObjectData` + serialization ctor, 2 open-generic `XTryDecorate`.
- Package references of System.Net after Lot 2: `Microsoft.Extensions.Configuration.Abstractions`,
  `Microsoft.Extensions.DependencyInjection`, `System.ComponentModel.Composition` (the last one to be removed by
  Task 18).
## Lot 3 — AOT (part 1: ElementCollection, CacheTypeResolver, MEF removal)

Preconditions: Lot 1 (incl. the `ElementCollection.Equals` count fix) and Lot 2 (removals, HTTP mapping rewrite) are
committed. Until Lot 0 lands, every `dotnet build`/`dotnet test` of System.Net regenerates
`..\..\Nugets\Xpandables.Net.10.0.15.nupkg`; append `-p:GeneratePackageOnBuild=false` to the commands below if Lot 0
is not in yet.

### Task 16: `ElementCollection` as a thread-safe sealed class

**Files:**
- Modify: `System.Net/Collections/ElementCollection.cs:17-876` (full rewrite below the license header)
- Modify: `System.Net/Collections/ElementCollectionJsonSerialization.cs:17-95` (full rewrite below the license header)
- Delete: `System.Net/Collections/ConcurrentElementCollection.cs`
- Modify: `System.Net/Collections/ValidationResultExtensions.cs` (every `ElementCollection.Empty`)
- Modify: `System.Net/ExceptionExtensions.cs` (`GetElementEntries`: doc line ~70, return line ~143)
- Modify: `System.Net/Results/ResultExtensions.cs` (`ToErrors`, `TryParseProblemDetails`, `GetExtensions`, `GetErrors`)
- Modify: `System.Net/StringExtensions.cs` (`ToElementCollection()`)
- Modify: `System.Net.Tests/ResultTests.cs` (delete the skipped `ConcurrentMutations_ElementCollections_NotThreadSafe_ByDesign`)
- Test: `System.Net.Tests/ElementCollectionTests.cs` (create, or extend if Lot 1 created it)
- Test (unchanged, must stay green): `System.Net.Tests/ElementCollectionCaseInsensitivityTests.cs`
- Modify: `BREAKING-CHANGES.md`, `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: `ElementEntry` (`System.Collections`, sealed record, `ElementEntry(string key, StringValues values)`),
  `ElementEntryJsonConverter` (`System.Collections`, public sealed, `Read(ref Utf8JsonReader, Type, JsonSerializerOptions)`),
  `ElementEntryContext.Default`.
- Produces: `public sealed class System.Collections.ElementCollection : IReadOnlyCollection<ElementEntry>, IEquatable<ElementCollection>`
  with public parameterless ctor (collection expressions `[]`), `Add(ElementEntry)`, `Add(string, params string[])`,
  `Add(string, string)`, `AddRange` ×3, `Remove(string)`, `Merge(ElementCollection)`, `Clear()`, `Copy()`,
  `Count`, `IsEmpty`, `this[string]`, `TryGetEntry` ×2, `GetEntry`, `TryGetStringEntry`, `GetStringEntry`,
  `TryGetStringValues`, `GetStringValues`, `TryGetValue<TValue>` ×2, `GetValue<TValue>` ×2, `ContainsKey`, `Keys`,
  `Values`, `ToReadOnlyDictionary()`, `ToDictionary()`, `ToString()`, `ToDebugString()`, static `With` ×4,
  `FromDictionary`, `Subtract`, operators `+` ×2, `-` ×3, `==`, `!=`. Removed: static `Empty`, implicit
  `ReadOnlyDictionary<string, StringValues>` conversion, type `ConcurrentElementCollection`.

- [ ] **Step 1: Write the failing test**

If `System.Net.Tests/ElementCollectionTests.cs` does not exist, create it with the content below. If it exists (Lot 1
may have created it for the `Equals` count fix), keep its existing test methods, add the `using` lines below that
it lacks, and paste every method below into its existing class (if a method name already exists there, append
`_Class` to the new method's name).

```csharp
using System.Collections;
using System.Results;
using System.Text.Json;

using Microsoft.Extensions.Primitives;

namespace System.Net.Tests;

public sealed class ElementCollectionTests
{
	[Fact]
	public void ElementCollection_is_a_sealed_class()
	{
		Assert.True(typeof(ElementCollection).IsClass);
		Assert.True(typeof(ElementCollection).IsSealed);
	}

	// Review Focus 1: keys differing only by case, added concurrently, end up in one entry.
	[Fact]
	public void Concurrent_adds_of_keys_differing_only_by_case_merge_into_one_entry()
	{
		ElementCollection collection = [];

		Parallel.For(0, 200, i => collection.Add(i % 2 == 0 ? "X-Id" : "x-id", $"v{i}"));

		ElementEntry entry = Assert.Single(collection);
		Assert.Equal("X-Id", entry.Key, ignoreCase: true);
		Assert.Equal(200, collection.GetStringValues("X-ID").Count);
	}

	[Fact]
	public async Task Concurrent_adds_while_enumerating_keep_every_entry_and_never_throw()
	{
		ElementCollection collection = [];
		using CancellationTokenSource stop = new();

		Task reader = Task.Run(() =>
		{
			while (!stop.IsCancellationRequested)
			{
				foreach (ElementEntry entry in collection)
				{
					Assert.False(string.IsNullOrEmpty(entry.Key));
				}

				_ = collection.Count;
				_ = collection.ContainsKey("key-0");
				_ = collection.ToString();
			}
		});

		Parallel.For(0, 1000, i => collection.Add($"key-{i}", $"value-{i}"));
		await stop.CancelAsync();
		await reader;

		Assert.Equal(1000, collection.Count);
		for (int i = 0; i < 1000; i++)
		{
			Assert.Equal($"value-{i}", collection.GetStringEntry($"key-{i}"));
		}
	}

	[Fact]
	public void Adding_while_enumerating_the_same_instance_does_not_throw()
	{
		ElementCollection collection = ElementCollection.With("a", "1");

		foreach (ElementEntry entry in collection)
		{
			collection.Add("b", "2");
		}

		Assert.Equal(2, collection.Count);
	}

	[Fact]
	public void Writes_invalidate_the_enumeration_snapshot()
	{
		ElementCollection collection = ElementCollection.With("a", "1");
		Assert.Single(collection);

		collection.Add("b", "2");
		Assert.Equal(new[] { "a", "b" }, collection.Select(entry => entry.Key));

		collection.Clear();
		Assert.Empty(collection);
	}

	[Fact]
	public void Empty_collection_expressions_create_independent_instances()
	{
		ElementCollection first = [];
		ElementCollection second = [];

		first.Add("a", "1");

		Assert.NotSame(first, second);
		Assert.True(second.IsEmpty);
	}

	[Fact]
	public void Each_result_owns_its_collections()
	{
		var first = new Result();
		var second = new Result();

		first.Headers.Add("X-Test", "1");
		first.Errors.Add("field", "error");
		first.Extensions.Add("env", "prod");

		Assert.True(second.Headers.IsEmpty);
		Assert.True(second.Errors.IsEmpty);
		Assert.True(second.Extensions.IsEmpty);
	}

	[Fact]
	public void Copy_returns_an_independent_instance()
	{
		ElementCollection original = ElementCollection.With("a", "1");
		ElementCollection copy = original.Copy();

		copy.Add("a", "2");
		copy.Add("b", "3");

		Assert.NotSame(original, copy);
		Assert.Equal(1, original.Count);
		Assert.Equal("1", original.GetStringEntry("a"));
		Assert.Equal("1,2", copy.GetStringEntry("a"));
	}

	[Fact]
	public void Copy_of_an_empty_collection_is_a_new_writable_instance()
	{
		ElementCollection empty = [];
		ElementCollection firstCopy = empty.Copy();
		ElementCollection secondCopy = empty.Copy();

		firstCopy.Add("a", "1");

		Assert.NotSame(firstCopy, secondCopy);
		Assert.True(empty.IsEmpty);
		Assert.True(secondCopy.IsEmpty);
	}

	[Fact]
	public void Plus_entry_returns_a_new_collection_and_leaves_the_operand_unchanged()
	{
		ElementCollection left = ElementCollection.With("a", "1");

		ElementCollection result = left + new ElementEntry("b", "2");

		Assert.NotSame(left, result);
		Assert.Equal(new[] { "a" }, left.Keys);
		Assert.Equal(new[] { "a", "b" }, result.Keys);
	}

	[Fact]
	public void Plus_on_empty_operands_never_shares_state_between_results()
	{
		ElementCollection first = [];
		ElementCollection second = [];

		ElementCollection a = first + new ElementEntry("a", "1");
		ElementCollection b = second + new ElementEntry("b", "2");

		Assert.Equal(new[] { "a" }, a.Keys);
		Assert.Equal(new[] { "b" }, b.Keys);
		Assert.True(first.IsEmpty);
		Assert.True(second.IsEmpty);
	}

	[Fact]
	public void Plus_collection_merges_into_a_new_collection_and_leaves_both_operands_unchanged()
	{
		ElementCollection left = ElementCollection.With("a", "1");
		ElementCollection right = ElementCollection.With("A", "2");
		right.Add("b", "3");

		ElementCollection result = left + right;

		Assert.Equal("1,2", result.GetStringEntry("a"));
		Assert.Equal("3", result.GetStringEntry("b"));
		Assert.Equal(1, left.Count);
		Assert.Equal("1", left.GetStringEntry("a"));
		Assert.Equal(2, right.Count);
		Assert.Equal("2", right.GetStringEntry("a"));
	}

	[Fact]
	public void Minus_operators_return_new_collections_and_leave_operands_unchanged()
	{
		ElementCollection source = ElementCollection.With("a", "1");
		source.Add("b", "2");
		source.Add("c", "3");

		ElementCollection withoutA = source - "A";
		ElementCollection withoutB = source - new ElementEntry("b", "ignored");
		ElementCollection withoutAandC = source - ElementCollection.With("a", "x") - ElementCollection.With("c", "y");

		Assert.Equal(new[] { "b", "c" }, withoutA.Keys);
		Assert.Equal(new[] { "a", "c" }, withoutB.Keys);
		Assert.Equal(new[] { "b" }, withoutAandC.Keys);
		Assert.Equal(new[] { "a", "b", "c" }, source.Keys);
	}

	[Fact]
	public void Remove_keeps_lookups_consistent_for_the_following_entries()
	{
		ElementCollection collection = ElementCollection.With("a", "1");
		collection.Add("b", "2");
		collection.Add("c", "3");

		Assert.True(collection.Remove("A"));
		Assert.False(collection.Remove("a"));

		Assert.Equal("2", collection.GetStringEntry("b"));
		Assert.Equal("3", collection.GetStringEntry("c"));
		Assert.Equal(new[] { "b", "c" }, collection.Keys);
	}

	[Fact]
	public void Merge_with_itself_changes_nothing()
	{
		ElementCollection collection = ElementCollection.With("a", "1");

		collection.Merge(collection);

		Assert.Equal(1, collection.Count);
		Assert.Equal("1", collection.GetStringEntry("a"));
	}

	[Fact]
	public void Equality_ignores_entry_order_and_key_casing_and_hash_codes_agree()
	{
		ElementCollection x = [];
		x.Add("a", "1");
		x.Add("b", "2");
		ElementCollection y = [];
		y.Add("B", "2");
		y.Add("A", "1");

		Assert.True(x.Equals(y));
		Assert.True(x.Equals((object)y));
		Assert.True(x == y);
		Assert.False(x != y);
		Assert.Equal(x.GetHashCode(), y.GetHashCode());
	}

	[Fact]
	public void Equality_compares_values_and_counts()
	{
		ElementCollection x = ElementCollection.With("a", "1");
		ElementCollection larger = ElementCollection.With("a", "1");
		larger.Add("b", "2");

		Assert.False(x.Equals(ElementCollection.With("a", "2")));
		Assert.False(x.Equals(larger));
		Assert.False(larger.Equals(x));
	}

	[Fact]
	public void Equality_with_null_is_false_and_two_nulls_are_equal()
	{
		ElementCollection x = [];
		ElementCollection? none = null;

		Assert.False(x.Equals(none));
		Assert.False(x.Equals((object?)null));
		Assert.False(x == none);
		Assert.True(x != none);
		Assert.True(none == null);
	}

	[Fact]
	public void Json_round_trip_through_ElementCollectionContext_preserves_entries()
	{
		ElementCollection original = [];
		original.Add("email", "Required", "Invalid");
		original.Add("name", "Too long");

		string json = JsonSerializer.Serialize(original, ElementCollectionContext.Default.ElementCollection);
		ElementCollection? restored = JsonSerializer.Deserialize(json, ElementCollectionContext.Default.ElementCollection);

		Assert.NotNull(restored);
		Assert.NotSame(original, restored);
		Assert.True(original.Equals(restored));
		Assert.Equal(new[] { "email", "name" }, restored.Keys);
		Assert.Equal("Required,Invalid", restored.GetStringEntry("email"));
	}

	[Fact]
	public void Json_null_reads_as_an_empty_collection()
	{
		ElementCollection? fromNull = JsonSerializer.Deserialize("null", ElementCollectionContext.Default.ElementCollection);

		Assert.NotNull(fromNull);
		Assert.True(fromNull.IsEmpty);
		Assert.True("null".ToElementCollection().IsEmpty);
	}

	[Fact]
	public void Null_collection_arguments_throw_ArgumentNullException()
	{
		ElementCollection collection = ElementCollection.With("a", "1");
		ElementCollection nothing = null!;

		Assert.Throws<ArgumentNullException>(() => collection.Merge(nothing));
		Assert.Throws<ArgumentNullException>(() => ElementCollection.With((IEnumerable<ElementEntry>)null!));
		Assert.Throws<ArgumentNullException>(() => ElementCollection.Subtract(nothing, collection));
		Assert.Throws<ArgumentNullException>(() => ElementCollection.Subtract(collection, nothing));
		Assert.Throws<ArgumentNullException>(() => nothing + collection);
		Assert.Throws<ArgumentNullException>(() => collection + nothing);
		Assert.Throws<ArgumentNullException>(() => nothing - "a");
		Assert.Throws<ArgumentNullException>(() => new Result().WithHeaders(nothing));
	}

	[Fact]
	public void ToReadOnlyDictionary_and_ToDictionary_return_every_entry()
	{
		ElementCollection collection = ElementCollection.With("a", "1", "2");
		collection.Add("b", "3");

		IReadOnlyDictionary<string, StringValues> readOnly = collection.ToReadOnlyDictionary();
		Dictionary<string, StringValues> copy = collection.ToDictionary();

		Assert.Equal(2, readOnly.Count);
		Assert.Equal("1,2", readOnly["a"].ToString());
		Assert.Equal("3", copy["b"].ToString());
	}

	[Fact]
	public void FromDictionary_merges_keys_that_differ_only_in_case()
	{
		var source = new Dictionary<string, StringValues>(StringComparer.Ordinal)
		{
			["Status"] = "PENDING",
			["status"] = "ACTIVATED",
		};

		ElementCollection collection = ElementCollection.FromDictionary(source);

		Assert.Equal(1, collection.Count);
		Assert.Equal("PENDING,ACTIVATED", collection.GetStringEntry("STATUS"));
	}
}
```

In `System.Net.Tests/ResultTests.cs` delete this whole block (doc comment, attribute, method and the blank line
after it; at HEAD it is lines 855-869, locate it by the method name):

```csharp
	/// <summary>
	/// Documents that ElementCollection is NOT thread-safe for concurrent mutations.
	/// This test is marked as skipped because ElementCollection uses non-concurrent collections
	/// and will fail under concurrent access. Use ConcurrentElementCollection for thread-safe scenarios.
	/// NOTE: Concurrent mutations on ElementCollection will throw InvalidOperationException due to
	/// Dictionary corruption - this is expected and by-design.
	/// </summary>
	[Fact(Skip = "ElementCollection is not thread-safe by design. Use ConcurrentElementCollection for concurrent scenarios.")]
	public void ConcurrentMutations_ElementCollections_NotThreadSafe_ByDesign()
	{
		// This test documents the limitation that ElementCollection cannot be safely mutated
		// from multiple threads. The internal Dictionary will throw InvalidOperationException
		// when concurrent modifications are attempted.
	}

```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ElementCollectionTests"`
Expected: FAIL — the test project does not compile: `CS0037: Cannot convert null to 'ElementCollection' because it is
a non-nullable value type` (`ElementCollection nothing = null!;`), because `ElementCollection` is still a
`record struct`.

- [ ] **Step 3: Implement**

3a. `System.Net/Collections/ElementCollection.cs`: keep lines 1-16 (license header) unchanged and replace everything
from line 17 to the end of the file with:

```csharp
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Primitives;

namespace System.Collections;

/// <summary>
/// Represents a thread-safe, insertion-ordered collection of <see cref="ElementEntry"/> objects with case-insensitive
/// keys, allowing addition, removal and merging of entries.
/// </summary>
/// <remarks>
/// <para>Every read and write takes an internal lock. Enumeration runs over an immutable snapshot of the entries that
/// is cached until the next write, so enumerating while other threads write never throws and repeated reads do not
/// copy the entries again.</para>
/// <para><see cref="Add(ElementEntry)"/> merges the values of an entry whose key is already present (compared with
/// <see cref="StringComparer.OrdinalIgnoreCase"/>) instead of adding a second entry.</para>
/// <para>Equality is content-based and ignores entry order; the hash code combines the case-insensitive keys. The
/// collection is mutable: do not use it as a dictionary key or a set element, since its hash code changes with its
/// keys.</para>
/// </remarks>
[JsonConverter(typeof(ElementCollectionJsonConverterFactory))]
public sealed class ElementCollection : IReadOnlyCollection<ElementEntry>, IEquatable<ElementCollection>
{
	private readonly Lock _lock = new();
	private readonly List<ElementEntry> _entries;

	// OrdinalIgnoreCase, not Ordinal: the collection's primary cargo is HTTP header entries,
	// whose names are case-insensitive by RFC 9110. The distinction is invisible against
	// Kestrel, which echoes the casing the server wrote - and fatal behind any Go-based
	// reverse proxy (Caddy, Traefik), which canonicalises "ReturnToken" to "Returntoken" on
	// HTTP/1.1 and to "returntoken" on HTTP/2. An Ordinal index made every such lookup miss,
	// so a client behind the proxy read null headers from responses that carried them.
	// Add() merges through this index, so a collection can never hold two keys differing
	// only in case - which keeps ToDictionary conversions collision-free.
	private readonly Dictionary<string, int> _index;

	// Invalidated by every write; rebuilt by the next read that needs it.
	private ElementEntry[]? _snapshot;

	/// <summary>
	/// Initializes a new, empty instance of the <see cref="ElementCollection"/> class.
	/// </summary>
	public ElementCollection() : this(0)
	{
	}

	private ElementCollection(int capacity)
	{
		_entries = new List<ElementEntry>(capacity);
		_index = new Dictionary<string, int>(capacity, StringComparer.OrdinalIgnoreCase);
	}

	internal ElementCollection(ElementEntry entry) : this(1)
	{
		Add(entry);
	}

	internal ElementCollection(string key, params string[] values)
		: this(new ElementEntry(key, values))
	{
	}

	[JsonConstructor]
	internal ElementCollection(IEnumerable<ElementEntry> entries) : this(0)
	{
		if (entries is not null)
		{
			foreach (ElementEntry entry in entries)
			{
				Add(entry);
			}
		}
	}

	/// <summary>
	/// Gets the number of entries in the collection.
	/// </summary>
	public int Count
	{
		get
		{
			lock (_lock)
			{
				return _entries.Count;
			}
		}
	}

	/// <summary>
	/// Gets a value indicating whether this collection is empty.
	/// </summary>
	[JsonIgnore]
	public bool IsEmpty => Count == 0;

	/// <summary>
	/// Gets all keys in the collection, in insertion order.
	/// </summary>
	public IEnumerable<string> Keys => Snapshot().Select(static entry => entry.Key);

	/// <summary>
	/// Gets all values in the collection, in insertion order.
	/// </summary>
	public IEnumerable<StringValues> Values => Snapshot().Select(static entry => entry.Values);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified key and values.
	/// </summary>
	/// <param name="key">The key of the element to add.</param>
	/// <param name="values">The values of the element to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified key and values.</returns>
	public static ElementCollection With(string key, params string[] values) => new(key, values);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified key and value.
	/// </summary>
	/// <param name="key">The key of the element to add.</param>
	/// <param name="value">The value of the element to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified key and value.</returns>
	public static ElementCollection With(string key, string value) => new(key, value);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified <see cref="ElementEntry"/>.
	/// </summary>
	/// <param name="entry">The <see cref="ElementEntry"/> to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified <see cref="ElementEntry"/>.</returns>
	public static ElementCollection With(ElementEntry entry) => new(entry);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified entries, merging duplicate keys.
	/// </summary>
	/// <param name="entries">The entries to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entries.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entries"/> is <see langword="null"/>.</exception>
	public static ElementCollection With(IEnumerable<ElementEntry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);
		return new(entries);
	}

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> from a dictionary of key-value pairs.
	/// </summary>
	/// <remarks>Entries go through <see cref="Add(ElementEntry)"/>: keys differing only in case are merged, and a null
	/// or empty key throws.</remarks>
	/// <param name="dictionary">The dictionary to convert to an ElementCollection.</param>
	/// <returns>A new <see cref="ElementCollection"/> containing the dictionary entries.</returns>
	public static ElementCollection FromDictionary(IReadOnlyDictionary<string, StringValues> dictionary)
	{
		ArgumentNullException.ThrowIfNull(dictionary);

		ElementCollection collection = new(dictionary.Count);
		foreach (KeyValuePair<string, StringValues> pair in dictionary)
		{
			collection.Add(new ElementEntry(pair.Key, pair.Value));
		}

		return collection;
	}

	/// <summary>
	/// Gets the <see cref="ElementEntry"/> associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element to get.</param>
	/// <returns>The <see cref="ElementEntry"/> associated with the specified key, or <c>null</c> if the key is not found.</returns>
	/// <exception cref="ArgumentException">Thrown when key is null or empty.</exception>
	public ElementEntry? this[string key]
	{
		get
		{
			ArgumentException.ThrowIfNullOrEmpty(key);
			return TryGetEntry(key, out ElementEntry? entry) ? entry : null;
		}
	}

	/// <summary>
	/// Tries to get the <see cref="ElementEntry"/> associated with the specified key.
	/// </summary>
	/// <param name="key">The key to locate.</param>
	/// <param name="entry">When this method returns, contains the entry associated with the specified key, if the key is found; otherwise, <see langword="null"/>.</param>
	/// <returns><c>true</c> if the collection contains an entry with the specified key; otherwise, <c>false</c>.</returns>
	public bool TryGetEntry(string key, [NotNullWhen(true)] out ElementEntry? entry)
	{
		lock (_lock)
		{
			if (_index.TryGetValue(key, out int index))
			{
				entry = _entries[index];
				return true;
			}
		}

		entry = null;
		return false;
	}

	/// <summary>
	/// Attempts to get the element entry associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element entry to get.</param>
	/// <returns>The element entry if found; otherwise, <see langword="null"/>.</returns>
	public ElementEntry? TryGetEntry(string key) =>
		TryGetEntry(key, out ElementEntry? entry) ? entry : null;

	/// <summary>
	/// Gets the element entry associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the entry to retrieve.</param>
	/// <returns>The element entry associated with the specified key.</returns>
	/// <exception cref="KeyNotFoundException">The specified key was not found in the collection.</exception>
	public ElementEntry GetEntry(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (TryGetEntry(key, out ElementEntry? entry))
		{
			return entry;
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Attempts to retrieve the string value associated with the specified key.
	/// </summary>
	/// <param name="key">The key to look up.</param>
	/// <returns>The string value if found and available; otherwise, <see langword="null"/>.</returns>
	public string? TryGetStringEntry(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return TryGetEntry(key, out ElementEntry? entry) && entry.Values.Count > 0 ? entry.Values.ToString() : null;
	}

	/// <summary>
	/// Gets the string values associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the values to get.</param>
	/// <returns>The string values associated with the key, or <see cref="StringValues.Empty"/> if the key is not found.</returns>
	public StringValues TryGetStringValues(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return TryGetEntry(key, out ElementEntry? entry) ? entry.Values : StringValues.Empty;
	}

	/// <summary>
	/// Gets the string values associated with the specified key.
	/// </summary>
	/// <param name="key">The key to retrieve values for.</param>
	/// <returns>The string values associated with the key.</returns>
	/// <exception cref="KeyNotFoundException">The specified key was not found in the collection.</exception>
	public StringValues GetStringValues(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (TryGetEntry(key, out ElementEntry? entry))
		{
			return entry.Values;
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Gets the string representation of the values associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the entry to retrieve.</param>
	/// <returns>The string representation of the values associated with the key.</returns>
	/// <exception cref="KeyNotFoundException">The key was not found in the collection.</exception>
	public string GetStringEntry(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (TryGetEntry(key, out ElementEntry? entry) && entry.Values.Count > 0)
		{
			return entry.Values.ToString();
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Attempts to retrieve the value associated with the specified key and converts it to the specified type.
	/// </summary>
	/// <typeparam name="TValue">The type to convert the value to.</typeparam>
	/// <param name="key">The key of the value to retrieve.</param>
	/// <param name="converter">The function used to convert the string value to <typeparamref name="TValue"/>.</param>
	/// <returns>The converted value if the key exists; otherwise, the default value of <typeparamref name="TValue"/>.</returns>
	[return: MaybeNull]
	public TValue TryGetValue<TValue>(string key, Converter<string, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		if (TryGetStringEntry(key) is string value)
		{
			return converter(value);
		}

		return default;
	}

	/// <summary>
	/// Gets the value associated with the specified key and converts it using the provided converter.
	/// </summary>
	/// <typeparam name="TValue">The type to convert the value to.</typeparam>
	/// <param name="key">The key of the value to retrieve.</param>
	/// <param name="converter">The converter function to transform the string value.</param>
	/// <returns>The converted value of type <typeparamref name="TValue"/>.</returns>
	/// <exception cref="KeyNotFoundException">The key was not found in the collection.</exception>
	public TValue GetValue<TValue>(string key, Converter<string, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		if (TryGetStringEntry(key) is string value)
		{
			return converter(value);
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Attempts to retrieve the value associated with the specified key and convert it using the provided converter.
	/// </summary>
	/// <typeparam name="TValue">The type of the value to convert to.</typeparam>
	/// <param name="key">The key to retrieve the value for.</param>
	/// <param name="converter">The function to convert the string values to the target type.</param>
	/// <returns>The converted value if the key exists and has values; otherwise, the default value of <typeparamref
	/// name="TValue"/>.</returns>
	[return: MaybeNull]
	public TValue TryGetValue<TValue>(string key, Converter<StringValues, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		StringValues values = TryGetStringValues(key);
		if (values.Count > 0)
		{
			return converter(values);
		}

		return default;
	}

	/// <summary>
	/// Retrieves the value associated with the specified key and converts it using the provided converter.
	/// </summary>
	/// <typeparam name="TValue">The type of the value to return.</typeparam>
	/// <param name="key">The key of the value to retrieve.</param>
	/// <param name="converter">The function used to convert the string values to the desired type.</param>
	/// <returns>The converted value associated with the specified key.</returns>
	/// <exception cref="KeyNotFoundException">The key was not found in the collection.</exception>
	public TValue GetValue<TValue>(string key, Converter<StringValues, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		StringValues values = TryGetStringValues(key);
		if (values.Count > 0)
		{
			return converter(values);
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Determines whether the collection contains an entry with the specified key.
	/// </summary>
	/// <param name="key">The key to locate.</param>
	/// <returns><c>true</c> if the collection contains an entry with the specified key; otherwise, <c>false</c>.</returns>
	public bool ContainsKey(string key)
	{
		lock (_lock)
		{
			return _index.ContainsKey(key);
		}
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection.
	/// If an entry with the same key already exists,
	/// it merges the values of the existing entry with the new entry only if they are not already present.
	/// </summary>
	/// <param name="entry">The <see cref="ElementEntry"/> to add.</param>
	/// <exception cref="ArgumentException">Thrown when the entry key is null or empty.</exception>
	public void Add(ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		ArgumentException.ThrowIfNullOrEmpty(entry.Key);

		lock (_lock)
		{
			AddCore(entry);
		}
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection with the specified key and values.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="key">The key of the element to add.</param>
	/// <param name="values">The values of the element to add.</param>
	public void Add(string key, params string[] values) => Add(new ElementEntry(key, values));

	/// <summary>
	/// Adds a single value to an existing key or creates a new entry if the key doesn't exist.
	/// </summary>
	/// <param name="key">The key of the element.</param>
	/// <param name="value">The single value to add.</param>
	public void Add(string key, string value) => Add(new ElementEntry(key, value));

	/// <summary>
	/// Adds a range of key-value pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="values">The dictionary of key-value pairs to add.</param>
	public void AddRange(IReadOnlyDictionary<string, string> values)
	{
		ArgumentNullException.ThrowIfNull(values);

		foreach (KeyValuePair<string, string> pair in values)
		{
			Add(pair.Key, pair.Value);
		}
	}

	/// <summary>
	/// Adds a range of key-StringValues pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="values">The dictionary of key-StringValues pairs to add.</param>
	public void AddRange(IReadOnlyDictionary<string, StringValues> values)
	{
		ArgumentNullException.ThrowIfNull(values);

		foreach (KeyValuePair<string, StringValues> pair in values)
		{
			Add(new ElementEntry(pair.Key, pair.Value));
		}
	}

	/// <summary>
	/// Adds a range of ElementEntry objects to the collection.
	/// If an entry with the same key already exists, it merges the values.
	/// </summary>
	/// <param name="entries">The entries to add.</param>
	public void AddRange(IEnumerable<ElementEntry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);

		foreach (ElementEntry entry in entries)
		{
			Add(entry);
		}
	}

	/// <summary>
	/// Removes the <see cref="ElementEntry"/> with the specified key from the collection.
	/// </summary>
	/// <param name="key">The key of the element to remove.</param>
	/// <returns><c>true</c> if the element was successfully removed; otherwise, <c>false</c>.</returns>
	public bool Remove(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		lock (_lock)
		{
			if (!_index.Remove(key, out int index))
			{
				return false;
			}

			_entries.RemoveAt(index);
			for (int i = index; i < _entries.Count; i++)
			{
				_index[_entries[i].Key] = i;
			}

			_snapshot = null;
			return true;
		}
	}

	/// <summary>
	/// Merges the specified <see cref="ElementCollection"/> into the current collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new entry.
	/// </summary>
	/// <remarks>The source is read from a snapshot taken before this instance is locked, so two collections merged
	/// into each other concurrently cannot deadlock.</remarks>
	/// <param name="collection">The <see cref="ElementCollection"/> to merge with the current collection.</param>
	/// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
	public void Merge(ElementCollection collection)
	{
		ArgumentNullException.ThrowIfNull(collection);

		ElementEntry[] entries = collection.Snapshot();

		lock (_lock)
		{
			foreach (ElementEntry entry in entries)
			{
				AddCore(entry);
			}
		}
	}

	/// <summary>
	/// Clears all the entries from the collection.
	/// </summary>
	public void Clear()
	{
		lock (_lock)
		{
			_entries.Clear();
			_index.Clear();
			_snapshot = null;
		}
	}

	/// <summary>
	/// Creates a shallow copy of the current collection.
	/// </summary>
	/// <returns>A new <see cref="ElementCollection"/>, never shared, that is a copy of the current collection.</returns>
	public ElementCollection Copy()
	{
		ElementEntry[] entries = Snapshot();

		ElementCollection copy = new(entries.Length);
		foreach (ElementEntry entry in entries)
		{
			// The copy is not published yet: no other thread can observe it, so its lock is not needed.
			copy.AddCore(entry);
		}

		return copy;
	}

	/// <inheritdoc/>
	public IEnumerator<ElementEntry> GetEnumerator() => ((IEnumerable<ElementEntry>)Snapshot()).GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	/// <summary>
	/// Determines whether the specified collection holds the same entries as the current collection, in any order.
	/// Keys are compared case-insensitively, values ordinally and in order.
	/// </summary>
	/// <param name="other">The collection to compare with.</param>
	/// <returns><see langword="true"/> if both collections hold the same entries; otherwise, <see langword="false"/>.</returns>
	public bool Equals(ElementCollection? other)
	{
		if (other is null)
		{
			return false;
		}

		if (ReferenceEquals(this, other))
		{
			return true;
		}

		ElementEntry[] entries = Snapshot();
		if (entries.Length != other.Count)
		{
			return false;
		}

		foreach (ElementEntry entry in entries)
		{
			if (!other.TryGetEntry(entry.Key, out ElementEntry? otherEntry)
				|| !entry.Values.SequenceEqual(otherEntry.Values))
			{
				return false;
			}
		}

		return true;
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is ElementCollection other && Equals(other);

	/// <summary>
	/// Returns a hash code combining the case-insensitive keys, independent of entry order.
	/// </summary>
	/// <returns>The hash code of this collection.</returns>
	public override int GetHashCode()
	{
		int hash = 0;
		foreach (ElementEntry entry in Snapshot())
		{
			hash ^= StringComparer.OrdinalIgnoreCase.GetHashCode(entry.Key);
		}

		return hash;
	}

	/// <summary>
	/// Determines whether two collections hold the same entries.
	/// </summary>
	/// <param name="left">The first collection.</param>
	/// <param name="right">The second collection.</param>
	/// <returns><see langword="true"/> if both are <see langword="null"/> or hold the same entries.</returns>
	public static bool operator ==(ElementCollection? left, ElementCollection? right) =>
		left is null ? right is null : left.Equals(right);

	/// <summary>
	/// Determines whether two collections hold different entries.
	/// </summary>
	/// <param name="left">The first collection.</param>
	/// <param name="right">The second collection.</param>
	/// <returns><see langword="true"/> if the collections are not equal.</returns>
	public static bool operator !=(ElementCollection? left, ElementCollection? right) => !(left == right);

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> holding the entries of <paramref name="collection"/> plus
	/// <paramref name="entry"/>. The operand is not modified.
	/// </summary>
	/// <param name="collection">The source collection.</param>
	/// <param name="entry">The entry to add to the result.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry added.</returns>
	public static ElementCollection operator +(ElementCollection collection, ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(collection);

		ElementCollection result = collection.Copy();
		result.Add(entry);
		return result;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> merging both collections. The operands are not modified.
	/// </summary>
	/// <param name="left">The first collection to merge.</param>
	/// <param name="right">The second collection to merge.</param>
	/// <returns>A new <see cref="ElementCollection"/> that contains the entries from both collections.</returns>
	public static ElementCollection operator +(ElementCollection left, ElementCollection right)
	{
		ArgumentNullException.ThrowIfNull(left);
		ArgumentNullException.ThrowIfNull(right);

		ElementCollection result = left.Copy();
		result.Merge(right);
		return result;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> without the entry of the specified key. The operand is not modified.
	/// </summary>
	/// <param name="collection">The source collection.</param>
	/// <param name="key">The key of the entry to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry removed.</returns>
	public static ElementCollection operator -(ElementCollection collection, string key)
	{
		ArgumentNullException.ThrowIfNull(collection);

		ElementCollection result = collection.Copy();
		result.Remove(key);
		return result;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> without the entry whose key matches <paramref name="entry"/>.
	/// The operand is not modified.
	/// </summary>
	/// <param name="collection">The source collection.</param>
	/// <param name="entry">The entry whose key is removed.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry removed.</returns>
	public static ElementCollection operator -(ElementCollection collection, ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(collection);
		ArgumentNullException.ThrowIfNull(entry);

		return collection - entry.Key;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> without the keys present in <paramref name="right"/>.
	/// The operands are not modified.
	/// </summary>
	/// <param name="left">The source collection.</param>
	/// <param name="right">The collection containing the keys to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entries removed.</returns>
	public static ElementCollection operator -(ElementCollection left, ElementCollection right) =>
		Subtract(left, right);

	/// <summary>
	/// Returns a new collection holding the entries of <paramref name="left"/> whose keys are not present in
	/// <paramref name="right"/>. The operands are not modified.
	/// </summary>
	/// <param name="left">The source collection.</param>
	/// <param name="right">The collection containing the keys to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/>.</returns>
	public static ElementCollection Subtract(ElementCollection left, ElementCollection right)
	{
		ArgumentNullException.ThrowIfNull(left);
		ArgumentNullException.ThrowIfNull(right);

		ElementCollection result = left.Copy();
		foreach (ElementEntry entry in right.Snapshot())
		{
			result.Remove(entry.Key);
		}

		return result;
	}

	/// <summary>
	/// Converts the collection into a read-only dictionary with string keys and StringValues.
	/// </summary>
	/// <returns>Returns a new ReadOnlyDictionary containing the entries.</returns>
	public ReadOnlyDictionary<string, StringValues> ToReadOnlyDictionary() => new(ToDictionary());

	/// <summary>
	/// Converts the collection to a regular Dictionary.
	/// </summary>
	/// <returns>A new Dictionary containing the entries.</returns>
	public Dictionary<string, StringValues> ToDictionary()
	{
		ElementEntry[] entries = Snapshot();

		var dictionary = new Dictionary<string, StringValues>(entries.Length, StringComparer.Ordinal);
		foreach (ElementEntry entry in entries)
		{
			dictionary[entry.Key] = entry.Values;
		}

		return dictionary;
	}

	/// <summary>
	/// Returns a string representation of the collection, where entries are formatted as "key=value1,value2"
	/// and separated by new lines.
	/// </summary>
	/// <returns>A string representation of the collection. Returns an empty string if the collection is empty.</returns>
	public override string ToString()
	{
		ElementEntry[] entries = Snapshot();
		if (entries.Length == 0)
		{
			return string.Empty;
		}

		var builder = new StringBuilder(entries.Length * 32);
		bool first = true;

		foreach (ElementEntry entry in entries)
		{
			if (!first)
			{
				builder.Append(Environment.NewLine);
			}

			first = false;

			builder.Append(entry.Key);
			builder.Append('=');

			if (entry.Values.Count > 0)
			{
				builder.Append(entry.Values.StringJoin(","));
			}
		}

		return builder.ToString();
	}

	/// <summary>
	/// Returns a detailed string representation useful for debugging.
	/// </summary>
	/// <returns>A detailed string representation of the collection.</returns>
	public string ToDebugString()
	{
		ElementEntry[] entries = Snapshot();
		if (entries.Length == 0)
		{
			return "ElementCollection { Empty }";
		}

		var builder = new StringBuilder(entries.Length * 32);
		builder.Append(CultureInfo.InvariantCulture, $"ElementCollection {{ Count = {entries.Length}, Entries = [ ");

		bool first = true;
		foreach (ElementEntry entry in entries)
		{
			if (!first)
			{
				builder.Append(Environment.NewLine);
			}

			first = false;
			builder.Append(CultureInfo.InvariantCulture, $"{{ Key = \"{entry.Key}\", Values = [{entry.Values.StringJoin(", ")}] }}");
		}

		builder.Append(" ] }");
		return builder.ToString();
	}

	private ElementEntry[] Snapshot()
	{
		lock (_lock)
		{
			return _snapshot ??= [.. _entries];
		}
	}

	// Caller holds _lock, or owns the instance exclusively (Copy).
	private void AddCore(ElementEntry entry)
	{
		if (_index.TryGetValue(entry.Key, out int existingIndex))
		{
			ElementEntry existing = _entries[existingIndex];

			// Merge only if the new values are not already present in the existing entry, to avoid duplicates.
			if (entry.Values.Count > 0 && !existing.Values.SequenceEqual(entry.Values))
			{
				_entries[existingIndex] = existing with { Values = StringValues.Concat(existing.Values, entry.Values) };
				_snapshot = null;
			}

			return;
		}

		_index[entry.Key] = _entries.Count;
		_entries.Add(entry);
		_snapshot = null;
	}
}

/// <summary>
/// Provides a source generation context for serializing and deserializing ElementCollection objects using System.Text.Json.
/// </summary>
/// <remarks>This context enables efficient, compile-time generation of serialization logic for the ElementCollection
/// type and its associated ElementEntry and StringValues types. Use this context with System.Text.Json serialization APIs
/// to improve performance and reduce runtime reflection when working with ElementCollection instances. This approach is
/// preferred over custom JsonConverter implementations for better AOT compatibility and performance in .NET 10.</remarks>
[JsonSourceGenerationOptions(
	WriteIndented = true,
	PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
	DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
	PropertyNameCaseInsensitive = true,
	UseStringEnumConverter = true)]
[JsonSerializable(typeof(ElementCollection))]
[JsonSerializable(typeof(ElementCollection[]))]
[JsonSerializable(typeof(List<ElementCollection>))]
[JsonSerializable(typeof(IEnumerable<ElementCollection>))]
[JsonSerializable(typeof(Dictionary<string, ElementCollection>))]
[JsonSerializable(typeof(ElementEntry))]
[JsonSerializable(typeof(ElementEntry[]))]
[JsonSerializable(typeof(List<ElementEntry>))]
[JsonSerializable(typeof(IEnumerable<ElementEntry>))]
[JsonSerializable(typeof(StringValues))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(ReadOnlyDictionary<string, StringValues>))]
[JsonSerializable(typeof(Dictionary<string, StringValues>))]
public partial class ElementCollectionContext : JsonSerializerContext { }
```

Design decisions (keep, do not "improve"):
- Collection expressions: no `[CollectionBuilder]`. A class with a public parameterless constructor, `IEnumerable<ElementEntry>`
  and `Add(ElementEntry)` already supports `[]`, `[e1, e2]` and `[.. entries]` (compiled as `new()` + `Add`), and every
  `[]` is a new instance. A builder would add a public `Create(ReadOnlySpan<ElementEntry>)` for no gain.
- `==` / `!=` are kept with content semantics: the record struct synthesized them, and callers comparing with `==`
  would otherwise silently switch to reference equality.
- `Merge`, `Equals`, `Subtract` and the operators read the other collection through `Snapshot()` (lock taken and
  released) before locking `this`: two locks are never held at once, so no lock-ordering deadlock.

3b. `System.Net/Collections/ElementCollectionJsonSerialization.cs`: keep lines 1-16 (license header) and replace
everything from line 17 to the end with:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Collections;

/// <summary>
/// JSON converter factory for <see cref="ElementCollection"/>, providing AOT-compatible serialization.
/// </summary>
public sealed class ElementCollectionJsonConverterFactory : JsonConverterFactory
{
	/// <inheritdoc/>
	public override bool CanConvert(Type typeToConvert)
	{
		ArgumentNullException.ThrowIfNull(typeToConvert);

		return typeToConvert == typeof(ElementCollection);
	}

	/// <inheritdoc/>
	public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(typeToConvert);
		ArgumentNullException.ThrowIfNull(options);

		return new ElementCollectionJsonConverter();
	}
}

/// <summary>
/// JSON converter for <see cref="ElementCollection"/> that serializes it as an array of <see cref="ElementEntry"/> objects.
/// </summary>
/// <remarks>A JSON <c>null</c> reads as a new empty collection, so a payload never leaves an
/// <see cref="ElementCollection"/> property such as <c>Result.Errors</c> null.</remarks>
public sealed class ElementCollectionJsonConverter : JsonConverter<ElementCollection>
{
	// Entries are read with the hand-written converter: the source-generated ElementEntryContext cannot
	// instantiate the read-only StringValues and throws NotSupportedException on every read.
	private static readonly ElementEntryJsonConverter s_entryConverter = new();

	/// <inheritdoc/>
	public override bool HandleNull => true;

	/// <inheritdoc/>
	public override ElementCollection Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.Null)
		{
			return [];
		}

		if (reader.TokenType != JsonTokenType.StartArray)
		{
			throw new JsonException("ElementCollection must be serialized as a JSON array.");
		}

		var entries = new List<ElementEntry>();

		while (reader.Read())
		{
			if (reader.TokenType == JsonTokenType.EndArray)
			{
				break;
			}

			if (reader.TokenType == JsonTokenType.StartObject)
			{
				entries.Add(s_entryConverter.Read(ref reader, typeof(ElementEntry), options));
			}
		}

		return ElementCollection.With(entries);
	}

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, ElementCollection? value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);

		if (value is null)
		{
			writer.WriteNullValue();
			return;
		}

		writer.WriteStartArray();

		foreach (ElementEntry entry in value)
		{
			JsonSerializer.Serialize(writer, entry, typeof(ElementEntry), ElementEntryContext.Default);
		}

		writer.WriteEndArray();
	}
}
```

(The write path is unchanged, so the wire format — `values` always an array — is unchanged. The read fix was verified
on the current code: reading through `ElementEntryContext` throws `NotSupportedException: The collection type
'Microsoft.Extensions.Primitives.StringValues' is abstract, an interface, or is read only`, reading through
`ElementEntryJsonConverter` round-trips.)

3c. Delete `ConcurrentElementCollection`:

```bash
git rm System.Net/Collections/ConcurrentElementCollection.cs
```

3d. Replace `ElementCollection.Empty` in the three remaining files (doc crefs first, then code; every code site
becomes `[]`, which is valid in `return`, `out` assignments and conditional operands):

```bash
sed -i \
  -e 's/<see cref="ElementCollection\.Empty"\/>/an empty collection/g' \
  -e 's/ElementCollection\.Empty/[]/g' \
  System.Net/Collections/ValidationResultExtensions.cs \
  System.Net/ExceptionExtensions.cs \
  System.Net/Results/ResultExtensions.cs
```

Resulting lines (check them):
- `ValidationResultExtensions.cs`: `Returns an empty collection if there are no member names ...`, `return [];`,
  `? []` (twice, in the two `entries.Length == 0` ternaries), `Returns an empty collection if the source is empty ...`.
- `ExceptionExtensions.cs`: `/// Returns an empty collection if no entries are found.</returns>` and
  `return buffer.Count == 0 ? [] : ElementCollection.With(buffer);`.
- `ResultExtensions.cs`: `<returns>The extracted <see cref="ElementCollection"/> or an empty collection when unavailable.</returns>`,
  `: [];` (in `ToErrors`), `errors = [];`, `extensions = [];`, `return entries.Count == 0 ? [] : ElementCollection.With(entries);`
  (twice), `return [];` (in `GetErrors`).

3e. `System.Net/StringExtensions.cs`, member `ToElementCollection()` of the `extension(string value)` block. Replace

```csharp
		/// <summary>
		/// Deserializes the current JSON string value to an instance of the ElementCollection class.
		/// </summary>
		/// <returns>An ElementCollection object representing the deserialized JSON value, or null if the value cannot be
		/// deserialized.</returns>
		/// <exception cref="JsonException">Thrown when the JSON is invalid or cannot be deserialized to an ElementCollection.</exception>
		/// <exception cref="NotSupportedException">Thrown when the type is not supported for deserialization.</exception>
		public ElementCollection ToElementCollection() =>
			JsonSerializer.Deserialize(value, ElementCollectionContext.Default.ElementCollection);
```

with

```csharp
		/// <summary>
		/// Deserializes the current JSON string value to an instance of the ElementCollection class.
		/// </summary>
		/// <returns>An ElementCollection representing the deserialized JSON value; a new empty collection when the JSON
		/// is <c>null</c>.</returns>
		/// <exception cref="JsonException">Thrown when the JSON is invalid or cannot be deserialized to an ElementCollection.</exception>
		/// <exception cref="NotSupportedException">Thrown when the type is not supported for deserialization.</exception>
		public ElementCollection ToElementCollection() =>
			JsonSerializer.Deserialize(value, ElementCollectionContext.Default.ElementCollection) ?? [];
```

(Required: with a class, `Deserialize` returns `ElementCollection?`, and CS8603 is an error under `TreatWarningsAsErrors`.)

3f. No other System.Net file needs a change: `Result.cs` (`Errors`/`Headers`/`Extensions` `= []`, `MergeCollection`,
`Equals`, `ToResult<TValue>` sharing the instances as before), `HttpHeadersExtensions`, `ElementCollectionExtensions`,
`ResultJsonContext` compile unchanged. Verify nothing references the removed members:

Run: `grep -rn "ElementCollection\.Empty\|ConcurrentElementCollection" System.Net System.Net.Tests --include=*.cs`
Expected: no output.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ElementCollection"`
Expected: PASS (ElementCollectionTests and the 6 ElementCollectionCaseInsensitivityTests).

Run: `dotnet build System.Net/System.Net.csproj -c Release`
Expected: 0 Warning(s), 0 Error(s).

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS, no failures.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md`, at the end of the `## 10.1.0` section:

```markdown
### `ElementCollection` is a thread-safe sealed class; `ConcurrentElementCollection` removed

| Before | After |
|---|---|
| `public readonly record struct ElementCollection` | `public sealed class ElementCollection : IReadOnlyCollection<ElementEntry>, IEquatable<ElementCollection>` |
| `ElementCollection.Empty` | `[]` (a new instance each time) |
| `default(ElementCollection)` / an unassigned field behaved as an empty collection | `null`; initialise with `[]` |
| `ElementCollection?` was `Nullable<ElementCollection>` (`.HasValue`, `.Value`) | nullable reference (`is not null`) |
| `ReadOnlyDictionary<string, StringValues> d = collection;` (implicit conversion) | `collection.ToReadOnlyDictionary()` |
| `collection with { }` | `collection.Copy()` |
| `ConcurrentElementCollection` | `ElementCollection` |
| `ConcurrentElementCollection.TryGetValue(key, out entry)` / `TryGetValue(key)` | `ElementCollection.TryGetEntry(key, out entry)` / `TryGetEntry(key)` |
| `ConcurrentElementCollection.ToElementCollection()` | `ElementCollection.Copy()` |
| `GetHashCode()` depended on entry order | XOR of the case-insensitive key hashes (agrees with the order-independent `Equals`) |
| `FromDictionary` appended keys without validation or merging | goes through `Add`: keys differing only in case are merged, a null/empty key throws `ArgumentException` |
| `Merge(default)`, operators on `default` operands: no-op | `Merge(null)`, `Subtract(null, …)`, operators with a `null` collection operand throw `ArgumentNullException` |

**Why.** A struct wrapping a `List` and a `Dictionary` had reference semantics disguised as value semantics: copies
shared state, `Empty` was one shared mutable instance (`Empty.Add(...)`, or `[] + entry` through `Copy()`, leaked
into every later use of `Empty`), `default(ElementCollection).Add` threw `NullReferenceException`, and concurrent
writes corrupted the index, so a second, divergent `ConcurrentElementCollection` existed. The class locks every read
and write and enumerates over an immutable snapshot, so enumerating during a write never throws "collection was
modified". JSON reading also works again: entries were read through the source-generated `ElementEntryContext`,
which cannot instantiate `StringValues`, so every deserialization threw `NotSupportedException`.

**Migration.** Replace `ElementCollection.Empty` and `default(ElementCollection)` with `[]`, the implicit dictionary
conversion with `ToReadOnlyDictionary()`, `with { }` with `Copy()`, and `ConcurrentElementCollection` with
`ElementCollection` (renamed members above). `==` and `!=` still compare content. Do not use an `ElementCollection` as
a dictionary key or a `HashSet` element: it is mutable and its hash changes with its keys. A JSON `null` still reads
as an empty collection; the JSON format is unchanged.
```

Append to `docs/superpowers/pending-adjustments.md`:

```markdown
| System.Rests | System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs:103 | `ElementCollection.Empty` (removed) | `[]` — `_resolvedHeaders ?? _state.Headers ?? []` |
```

(Other projects only use `ElementCollection.With`, `new ElementCollection()`, `[]`, `ToElementCollection()` and
`ElementCollection?` fields — `System.Rests/RequestBuilders/RestBuilderState.cs:29`,
`RestRequestDefinitionTypes.cs:30` — which compile unchanged as nullable references.)

- [ ] **Step 6: Commit**

```bash
git add System.Net/Collections/ElementCollection.cs System.Net/Collections/ElementCollectionJsonSerialization.cs \
  System.Net/Collections/ValidationResultExtensions.cs System.Net/ExceptionExtensions.cs \
  System.Net/Results/ResultExtensions.cs System.Net/StringExtensions.cs \
  System.Net.Tests/ElementCollectionTests.cs System.Net.Tests/ResultTests.cs \
  BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
# ConcurrentElementCollection.cs deletion is already staged by the git rm of step 3c
git commit -m "$(cat <<'EOF'
Make ElementCollection a thread-safe sealed class

The struct shared its list across copies, exposed a shared mutable Empty and was not
thread-safe; ConcurrentElementCollection is removed and JSON reading is fixed.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Task 17: Instance-based `CacheTypeResolver` and `CacheTypeAttribute`

**Files:**
- Modify: `System.Net/CacheTypeResolver.cs:17-158` (full rewrite below the license header)
- Create: `System.Net/CacheTypeAttribute.cs`
- Modify: `System.Net/DependencyInjection/NetServiceCollectionExtensions.cs:99-107` (doc of `AddXCacheTypeResolver<T>`)
  and `:131-184` (delete three overloads)
- Test: `System.Net.Tests/CacheTypeResolverTests.cs` (create)
- Modify: `BREAKING-CHANGES.md`, `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: `System.ICacheTypeResolver` (unchanged: `Type Resolve(string typeName)`, `Type? TryResolve(string typeName)`).
- Produces (consumed verbatim by the generator lot):
  - `public sealed class global::System.CacheTypeResolver : global::System.ICacheTypeResolver` with
    `public CacheTypeResolver(global::System.Collections.Generic.IReadOnlyDictionary<string, global::System.Type> types)`.
  - `[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
    public sealed class global::System.CacheTypeAttribute(string? name = null) : Attribute` with `public string? Name { get; }`.
  - Kept: `AddXCacheTypeResolver<TCacheTypeResolver>(this IServiceCollection)`, `AddXCacheTypeResolver(this IServiceCollection, Type)`.
  - Removed: `CacheTypeResolver()` (parameterless), `CacheTypeResolver.RegisterAssemblies` ×3,
    `AddXCacheTypeResolver(this IServiceCollection)`, `AddXCacheTypeResolver(this IServiceCollection, params IEnumerable<Assembly>)`,
    `AddXCacheTypeResolver(this IServiceCollection, Predicate<Type>, params IEnumerable<Assembly>)`.

- [ ] **Step 1: Write the failing test**

Create `System.Net.Tests/CacheTypeResolverTests.cs`:

```csharp
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

namespace System.Net.Tests;

public sealed class CacheTypeResolverTests
{
	private static CacheTypeResolver CreateResolver() =>
		new(new Dictionary<string, Type>
		{
			["Order"] = typeof(OrderPlaced),
			["Ordering.OrderShipped.v1"] = typeof(OrderShipped),
		});

	[Fact]
	public void Resolve_returns_the_type_registered_under_the_name()
	{
		CacheTypeResolver resolver = CreateResolver();

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Equal(typeof(OrderShipped), resolver.Resolve("Ordering.OrderShipped.v1"));
	}

	[Fact]
	public void TryResolve_returns_null_for_an_unknown_name()
	{
		Assert.Null(CreateResolver().TryResolve("Unknown"));
	}

	[Fact]
	public void Resolve_throws_InvalidOperationException_naming_the_unknown_type()
	{
		InvalidOperationException exception =
			Assert.Throws<InvalidOperationException>(() => CreateResolver().Resolve("Unknown"));

		Assert.Contains("'Unknown'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Lookup_is_ordinal_and_case_sensitive()
	{
		Assert.Null(CreateResolver().TryResolve("order"));
	}

	[Fact]
	public void Lookup_stays_ordinal_when_the_source_map_ignores_case()
	{
		var source = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase) { ["Order"] = typeof(OrderPlaced) };

		var resolver = new CacheTypeResolver(source);

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Null(resolver.TryResolve("ORDER"));
	}

	[Fact]
	public void Later_changes_to_the_source_map_are_not_observed()
	{
		var source = new Dictionary<string, Type> { ["Order"] = typeof(OrderPlaced) };
		var resolver = new CacheTypeResolver(source);

		source["Order"] = typeof(OrderShipped);
		source["Late"] = typeof(OrderShipped);

		Assert.Equal(typeof(OrderPlaced), resolver.Resolve("Order"));
		Assert.Null(resolver.TryResolve("Late"));
	}

	[Fact]
	public void Instances_do_not_share_state()
	{
		var first = new CacheTypeResolver(new Dictionary<string, Type> { ["Order"] = typeof(OrderPlaced) });
		var second = new CacheTypeResolver(new Dictionary<string, Type>());

		Assert.Equal(typeof(OrderPlaced), first.TryResolve("Order"));
		Assert.Null(second.TryResolve("Order"));
	}

	[Fact]
	public void Null_arguments_throw_ArgumentNullException()
	{
		CacheTypeResolver resolver = CreateResolver();

		Assert.Throws<ArgumentNullException>(() => new CacheTypeResolver(null!));
		Assert.Throws<ArgumentNullException>(() => resolver.TryResolve(null!));
		Assert.Throws<ArgumentNullException>(() => resolver.Resolve(null!));
	}

	[Fact]
	public void CacheTypeAttribute_name_defaults_to_null()
	{
		Assert.Null(new CacheTypeAttribute().Name);
	}

	[Fact]
	public void CacheTypeAttribute_keeps_the_given_name()
	{
		Assert.Equal("Ordering.OrderPlaced.v1", new CacheTypeAttribute("Ordering.OrderPlaced.v1").Name);
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	public void CacheTypeAttribute_rejects_an_empty_or_whitespace_name(string name)
	{
		ArgumentException exception = Assert.Throws<ArgumentException>(() => new CacheTypeAttribute(name));

		Assert.Equal("name", exception.ParamName);
	}

	[Fact]
	public void CacheTypeAttribute_targets_classes_and_structs_once_and_is_not_inherited()
	{
		AttributeUsageAttribute usage = typeof(CacheTypeAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;

		Assert.Equal(AttributeTargets.Class | AttributeTargets.Struct, usage.ValidOn);
		Assert.False(usage.Inherited);
		Assert.False(usage.AllowMultiple);
	}

	[Fact]
	public void AddXCacheTypeResolver_generic_registers_a_custom_resolver_as_a_singleton()
	{
		ServiceCollection services = new();
		services.AddXCacheTypeResolver<FixedCacheTypeResolver>();

		using ServiceProvider provider = services.BuildServiceProvider();
		ICacheTypeResolver first = provider.GetRequiredService<ICacheTypeResolver>();

		Assert.IsType<FixedCacheTypeResolver>(first);
		Assert.Same(first, provider.GetRequiredService<ICacheTypeResolver>());
	}

	[Fact]
	public void AddXCacheTypeResolver_type_registers_a_custom_resolver_as_a_singleton()
	{
		ServiceCollection services = new();
		services.AddXCacheTypeResolver(typeof(FixedCacheTypeResolver));

		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.IsType<FixedCacheTypeResolver>(provider.GetRequiredService<ICacheTypeResolver>());
	}

	private sealed class OrderPlaced;

	private sealed class OrderShipped;
}

internal sealed class FixedCacheTypeResolver : ICacheTypeResolver
{
	public Type Resolve(string typeName) => typeof(string);

	public Type? TryResolve(string typeName) => typeof(string);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~CacheTypeResolverTests"`
Expected: FAIL — compile errors `CS1729: 'CacheTypeResolver' does not contain a constructor that takes 1 arguments`
and `CS0246: The type or namespace name 'CacheTypeAttribute' could not be found`.

- [ ] **Step 3: Implement**

3a. `System.Net/CacheTypeResolver.cs`: keep lines 1-16 (license header) unchanged and replace everything from line 17
to the end with:

```csharp
using System.Collections.Frozen;

namespace System;

/// <summary>
/// Resolves .NET types from the names they were registered under, using an immutable name → type map.
/// </summary>
/// <remarks>
/// <para>The map is copied at construction into a <see cref="FrozenDictionary{TKey, TValue}"/> compared with
/// <see cref="StringComparer.Ordinal"/>; later changes to the source dictionary are not observed. There is no static
/// state: two instances built from different maps are independent.</para>
/// <para>Applications normally let the <c>Xpandables.Generators</c> package build the map at compile time from the
/// types marked with <see cref="CacheTypeAttribute"/> (and from <c>System.Events.IEvent</c> implementations) and
/// register the resolver with the generated <c>AddXCacheTypesGenerated()</c>. No reflection is involved, so the
/// resolver is trimming- and Native AOT-safe.</para>
/// </remarks>
public sealed class CacheTypeResolver : ICacheTypeResolver
{
	private readonly FrozenDictionary<string, Type> _types;

	/// <summary>
	/// Initializes a new instance of the <see cref="CacheTypeResolver"/> class with the specified map.
	/// </summary>
	/// <param name="types">The registration names and the types they resolve to.</param>
	/// <exception cref="ArgumentNullException"><paramref name="types"/> is <see langword="null"/>.</exception>
	public CacheTypeResolver(IReadOnlyDictionary<string, Type> types)
	{
		ArgumentNullException.ThrowIfNull(types);

		_types = types.ToFrozenDictionary(StringComparer.Ordinal);
	}

	/// <inheritdoc/>
	public Type Resolve(string typeName) =>
		TryResolve(typeName)
			?? throw new InvalidOperationException($"The type '{typeName}' could not be resolved.");

	/// <inheritdoc/>
	public Type? TryResolve(string typeName)
	{
		ArgumentNullException.ThrowIfNull(typeName);

		return _types.TryGetValue(typeName, out Type? type) ? type : null;
	}
}
```

3b. Create `System.Net/CacheTypeAttribute.cs` (UTF-8 with BOM, CRLF, tabs):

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
namespace System;

/// <summary>
/// Registers the decorated type, under a name, in the <see cref="ICacheTypeResolver"/> built by the generated
/// <c>AddXCacheTypesGenerated()</c> (package <c>Xpandables.Generators</c>).
/// </summary>
/// <remarks>
/// <para>The name is what gets persisted in place of the type, so it is a wire contract: once values have been
/// stored under it, it must not change even if the type is renamed or moved. When no name is given, the type's simple
/// name (<see cref="Reflection.MemberInfo.Name"/>) is used.</para>
/// <para>Two types sharing a name, or an empty name, are reported by the generator as build errors.</para>
/// </remarks>
/// <example>
/// <code>
/// [CacheType("Ordering.OrderSnapshot.v1")]
/// public sealed record OrderSnapshot(Guid Id, decimal Total);
/// </code>
/// </example>
/// <param name="name">The stable registration name, or <see langword="null"/> to use the type's simple name. Must not
/// be empty or whitespace when supplied.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class CacheTypeAttribute(string? name = null) : Attribute
{
	/// <summary>
	/// Gets the registration name, or <see langword="null"/> when the type's simple name is used.
	/// </summary>
	public string? Name { get; } = name is not null && string.IsNullOrWhiteSpace(name)
		? throw new ArgumentException("A cache type name must not be empty or whitespace.", nameof(name))
		: name;
}
```

3c. `System.Net/DependencyInjection/NetServiceCollectionExtensions.cs`:

- Delete lines 131-184: from the `/// <summary>` line directly above
  `public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services)` through the closing `}`
  (and the blank line after it) of
  `public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services, Predicate<Type> predicate, params IEnumerable<Assembly> assemblies)`.
  These are the three overloads `AddXCacheTypeResolver()`, `AddXCacheTypeResolver(params IEnumerable<Assembly>)`,
  `AddXCacheTypeResolver(Predicate<Type>, params IEnumerable<Assembly>)`. After the deletion,
  `AddXCacheTypeResolver(this IServiceCollection services, [DynamicallyAccessedMembers(...)] Type cacheTypeResolver)`
  is directly followed by the `/// <summary>` of `AddXServiceExports(this IServiceCollection services, IConfiguration configuration)`.
- Replace the doc comment of `AddXCacheTypeResolver<TCacheTypeResolver>` (lines 99-107) with:

```csharp
	/// <summary>
	/// Registers a custom <see cref="ICacheTypeResolver"/> implementation as a singleton.
	/// </summary>
	/// <remarks>Does not overwrite an existing <see cref="ICacheTypeResolver"/> registration. The container constructs
	/// the implementation, so its constructor dependencies must be registered. The default
	/// <see cref="CacheTypeResolver"/> needs its name → type map: register it with the generated
	/// <c>AddXCacheTypesGenerated()</c> (package Xpandables.Generators), or as
	/// <c>services.AddSingleton&lt;ICacheTypeResolver&gt;(new CacheTypeResolver(map))</c>.</remarks>
	/// <typeparam name="TCacheTypeResolver">The cache type resolver to register. Must implement
	/// <see cref="ICacheTypeResolver"/> and have a public constructor.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The IServiceCollection instance with the cache type resolver registered.</returns>
```

Verify:

Run: `grep -rn "RegisterAssemblies\|AddXCacheTypeResolver()\|new CacheTypeResolver()" System.Net System.Net.Tests --include=*.cs`
Expected: no output.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~CacheTypeResolverTests"`
Expected: PASS (15 tests).

Run: `dotnet build System.Net/System.Net.csproj -c Release`
Expected: 0 Warning(s), 0 Error(s).

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md`, at the end of the `## 10.1.0` section:

```markdown
### `CacheTypeResolver` takes its name → type map; assembly scanning removed

| Before | After |
|---|---|
| `new CacheTypeResolver()` reading a process-wide static registry | `new CacheTypeResolver(IReadOnlyDictionary<string, Type> types)` — immutable, per instance, `StringComparer.Ordinal` |
| `CacheTypeResolver.RegisterAssemblies(assemblies)` | `[CacheType]` on each type + `services.AddXCacheTypesGenerated()` (Xpandables.Generators) |
| `CacheTypeResolver.RegisterAssemblies(predicate, assemblies)` | same |
| `CacheTypeResolver.RegisterAssemblies(predicate, nameSelector, assemblies)` | `[CacheType("name")]` + `services.AddXCacheTypesGenerated()` |
| `services.AddXCacheTypeResolver()` | `services.AddXCacheTypesGenerated()`, or `services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(map))` |
| `services.AddXCacheTypeResolver(assemblies)` / `AddXCacheTypeResolver(predicate, assemblies)` | same as above |
| — | new `CacheTypeAttribute(string? name = null)` (classes and structs, not inherited) |

`AddXCacheTypeResolver<TCacheTypeResolver>()` and `AddXCacheTypeResolver(Type)`, which register a custom resolver,
are unchanged.

**Why.** Scanning assemblies with `Assembly.GetTypes()` requires unreferenced code and cannot work under trimming or
Native AOT, and a static registry shared by every instance made resolution depend on registration order and on
whatever another component had registered. The generator builds the map at compile time and reports two types
sharing a name (`XCT001`) or an empty name (`XCT002`) as build errors instead of startup exceptions.

**Migration.** Reference `Xpandables.Generators` (`PrivateAssets="all"`), mark each type resolved by name with
`[CacheType]` (registered under `Type.Name`, as `RegisterAssemblies` did) or `[CacheType("stable-name")]`, and replace
the `RegisterAssemblies` / `AddXCacheTypeResolver()` calls with `services.AddXCacheTypesGenerated()`. Concrete
`System.Events.IEvent` implementations are picked up without the attribute (name from `[EventName]`, else
`Type.Name`). Without the generator, register the map yourself:
`services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type> { ["Order"] = typeof(Order) }))`.
`services.AddXCacheTypeResolver<CacheTypeResolver>()` does not work: the container cannot supply the map.
```

Append to `docs/superpowers/pending-adjustments.md`:

```markdown
| System.Events | System.Events/DependencyInjection/IEventExtensions.cs:96-112 | `AddXEventTypes(params IEnumerable<Assembly>)` calls removed `CacheTypeResolver.RegisterAssemblies(predicate, nameSelector, assemblies)` (:106) and removed `AddXCacheTypeResolver()` (:111) | Remove `AddXEventTypes`; consumers call `services.AddXCacheTypesGenerated()` (Xpandables.Generators discovers concrete `IEvent` types, name = `[EventName]` else `Type.Name`) |
| System.Events | System.Events/DependencyInjection/IEventExtensions.cs:86 | doc `<see cref="CacheTypeResolver.RegisterAssemblies(Predicate{Type}, IEnumerable{Assembly})"/>` (unresolvable cref, CS1574) | Drop the sentence or refer to `AddXCacheTypesGenerated()` |
| System.Events | System.Events/EventNameAttribute.cs:29-31 | doc "the type registry keeps whichever was registered first" | Two types sharing a name are now build error `XCT001` from the generator |
| System.Events.Tests | System.Events.Tests/EventNameTests.cs:74,88 | `CacheTypeResolver.RegisterAssemblies(...)` (duplicate-name and re-registration tests) | Delete; duplicate names are covered by the generator's `XCT001` tests |
| System.Events.Tests | System.Events.Tests/EventNameTests.cs:96 | `new CacheTypeResolver()` | `new CacheTypeResolver(new Dictionary<string, Type> { [nameof(PlainEvent)] = typeof(PlainEvent) })` |
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/CacheTypeResolver.cs System.Net/CacheTypeAttribute.cs \
  System.Net/DependencyInjection/NetServiceCollectionExtensions.cs System.Net.Tests/CacheTypeResolverTests.cs \
  BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
git commit -m "$(cat <<'EOF'
Make CacheTypeResolver an immutable map and add CacheTypeAttribute

Assembly scanning needed unreferenced code and a static registry; the name-to-type
map is now supplied at construction, built at compile time by the generator.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Task 18: Remove MEF service exports and reflection-based `AddXServices`

**Files:**
- Delete: `System.Net/Composition/IAddServiceExport.cs`
- Delete: `System.Net/Composition/AddServiceExport.cs`
- Delete: `System.Net/Composition/ExportCatalogs.cs`
- Delete: `System.Net/Composition/ExportOptions.cs`
- Modify: `System.Net/DependencyInjection/NetServiceCollectionExtensions.cs` (full rewrite below the license header:
  removes `AddXServiceExports` ×2, `AddXServices`, class `ServiceExportExtensions`)
- Modify: `System.Net/System.Net.csproj` (remove `System.ComponentModel.Composition` PackageReference)
- Keep untouched: `System.Net/Composition/IAddService.cs`, `System.Net/Composition/AddService.cs`, `System.Net/LazyResolved.cs`
- Modify: `BREAKING-CHANGES.md`, `docs/superpowers/pending-adjustments.md`

**Interfaces:**
- Consumes: Task 17's `NetServiceCollectionExtensions` (the three reflection `AddXCacheTypeResolver` overloads already gone).
- Produces: `System.Composition.IAddService` / `System.Composition.AddService` unchanged — the generator lot emits
  `AddXServicesGenerated(this IServiceCollection services, IConfiguration configuration)` (calls
  `new T().AddServices(services, configuration)`) and `AddXServicesGenerated(this IServiceCollection services)`
  (calls `new T().AddServices(services)`), package `Xpandables.Generators`.
  Removed: `IAddServiceExport`, `AddServiceExport`, `EmptyCatalog`, `RecursiveDirectoryCatalog`, `ExportOptions`,
  `ServiceExportExtensions` (`ApplyServiceExports<T>`, `ApplyServiceExportsAsync<T>`),
  `AddXServiceExports(IConfiguration)`, `AddXServiceExports(IConfiguration, Action<ExportOptions>)`,
  `AddXServices(IConfiguration, params IEnumerable<Assembly>)`.

- [ ] **Step 1: Run the existing tests to confirm the baseline**

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS.

Run: `grep -rln "IAddServiceExport\|AddServiceExport\|ExportOptions\|ServiceExportExtensions\|AddXServiceExports\|AddXServices\|EmptyCatalog\|RecursiveDirectoryCatalog" System.Net.Tests --include=*.cs`
Expected: no output (no test exercises the removed APIs, nothing to delete).

Run: `grep -n "public static" System.Net/DependencyInjection/NetServiceCollectionExtensions.cs`
Expected: exactly 13 lines, in this order (if Lot 2 or another task changed this file differently, merge those
changes into the content of Step 2b instead of overwriting them):
1. `public static class NetServiceCollectionExtensions`
2. `AddXJsonSerializerContext<[DynamicallyAccessedMembers(...)] TJsonSerializerContext>(this IServiceCollection services)`
3. `AddXJsonSerializerContext(this IServiceCollection services)`
4. `AddXHttpStatusCodeExtension<[DynamicallyAccessedMembers(...)] THttpStatusCodeExtension>(this IServiceCollection services)`
5. `AddXHttpStatusCodeExtension(this IServiceCollection services)`
6. `AddXCacheTypeResolver<[DynamicallyAccessedMembers(...)] TCacheTypeResolver>(this IServiceCollection services)`
7. `AddXCacheTypeResolver(this IServiceCollection services, [DynamicallyAccessedMembers(...)] Type cacheTypeResolver)`
8. `AddXServiceExports(this IServiceCollection services, IConfiguration configuration)`
9. `AddXServiceExports(this IServiceCollection services, IConfiguration configuration, Action<ExportOptions> configureOptions)`
10. `AddXServices(this IServiceCollection services, IConfiguration configuration, params IEnumerable<Assembly> assemblies)`
11. `public static class ServiceExportExtensions`
12. `ApplyServiceExportsAsync<TServiceExport>(`
13. `ApplyServiceExports<TServiceExport>(`

Lines 1-7 are kept by Step 2b; 8-13 are removed.

- [ ] **Step 2: Remove the MEF code**

2a. Delete the MEF-only files:

```bash
git rm System.Net/Composition/IAddServiceExport.cs System.Net/Composition/AddServiceExport.cs \
  System.Net/Composition/ExportCatalogs.cs System.Net/Composition/ExportOptions.cs
```

2b. `System.Net/DependencyInjection/NetServiceCollectionExtensions.cs`: keep lines 1-16 (license header) and replace
everything from line 17 to the end with:

```csharp
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides extension methods for registering the core Xpandables services with an <see cref="IServiceCollection"/>.
/// </summary>
/// <remarks>Services contributed by <see cref="System.Composition.IAddService"/> implementations are registered by
/// the source-generated <c>AddXServicesGenerated()</c> (package Xpandables.Generators), without reflection.</remarks>
public static class NetServiceCollectionExtensions
{
	/// <summary>
	/// Adds a singleton implementation of IJsonSerializerContext to the service collection using the specified
	/// context type.
	/// </summary>
	/// <remarks>If an IJsonSerializerContext service is already registered, this method does not
	/// overwrite the existing registration. This method is typically used during application startup to configure
	/// JSON serialization services for dependency injection.</remarks>
	/// <typeparam name="TJsonSerializerContext">The type that implements IJsonSerializerContext to be registered as a singleton. Must have a public
	/// constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the IJsonSerializerContext service registered.</returns>
	public static IServiceCollection AddXJsonSerializerContext<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TJsonSerializerContext>(this IServiceCollection services)
		where TJsonSerializerContext : class, IJsonSerializerContext
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IJsonSerializerContext, TJsonSerializerContext>();
		return services;
	}

	/// <summary>
	/// Adds the default implementation of the JSON serializer context to the service collection.
	/// </summary>
	/// <remarks>This method registers <see cref="IJsonSerializerContext"/> as a singleton service if
	/// it has not already been registered. Call this method during application startup to enable JSON serialization
	/// features.</remarks>
	/// <returns>The current <see cref="IServiceCollection"/> instance for method chaining.</returns>
	public static IServiceCollection AddXJsonSerializerContext(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddXJsonSerializerContext<DefaultJsonSerializerContext>();
		return services;
	}

	/// <summary>
	/// Adds a singleton implementation of the specified HTTP status code extension to the service collection.
	/// </summary>
	/// <remarks>This method registers the specified HTTP status code extension as a singleton service for dependency
	/// injection. Subsequent requests for IHttpStatusCodeExtension will resolve to the registered implementation.</remarks>
	/// <typeparam name="THttpStatusCodeExtension">The type of the HTTP status code extension to register. Must implement the IHttpStatusCodeExtension interface and have a
	/// public constructor.</typeparam>
	/// <returns>The IServiceCollection instance with the HTTP status code extension registered.</returns>
	public static IServiceCollection AddXHttpStatusCodeExtension<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THttpStatusCodeExtension>(this IServiceCollection services)
		where THttpStatusCodeExtension : class, IHttpStatusCodeExtension
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<IHttpStatusCodeExtension, THttpStatusCodeExtension>();
		return services;
	}

	/// <summary>
	/// Adds the default HTTP status code extension to the service collection for dependency injection.
	/// </summary>
	/// <remarks>This method registers the default implementation of the HTTP status code extension. Call this method
	/// during application startup to enable HTTP status code extension services.</remarks>
	/// <returns>The same IServiceCollection instance so that additional calls can be chained.</returns>
	public static IServiceCollection AddXHttpStatusCodeExtension(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		return services.AddXHttpStatusCodeExtension<HttpStatusCodeExtension>();
	}

	/// <summary>
	/// Registers a custom <see cref="ICacheTypeResolver"/> implementation as a singleton.
	/// </summary>
	/// <remarks>Does not overwrite an existing <see cref="ICacheTypeResolver"/> registration. The container constructs
	/// the implementation, so its constructor dependencies must be registered. The default
	/// <see cref="CacheTypeResolver"/> needs its name → type map: register it with the generated
	/// <c>AddXCacheTypesGenerated()</c> (package Xpandables.Generators), or as
	/// <c>services.AddSingleton&lt;ICacheTypeResolver&gt;(new CacheTypeResolver(map))</c>.</remarks>
	/// <typeparam name="TCacheTypeResolver">The cache type resolver to register. Must implement
	/// <see cref="ICacheTypeResolver"/> and have a public constructor.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The IServiceCollection instance with the cache type resolver registered.</returns>
	public static IServiceCollection AddXCacheTypeResolver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TCacheTypeResolver>(this IServiceCollection services)
		where TCacheTypeResolver : class, ICacheTypeResolver
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton<ICacheTypeResolver, TCacheTypeResolver>();
		return services;
	}

	/// <summary>
	/// Adds the specified cache type resolver implementation to the service collection as a singleton.
	/// </summary>
	/// <remarks>If an ICacheTypeResolver service is already registered, this method does not
	/// overwrite the existing registration.</remarks>
	/// <param name="services">The IServiceCollection instance to which the cache type resolver will be added.</param>
	/// <param name="cacheTypeResolver">The type that implements the ICacheTypeResolver interface. Must have a public constructor.</param>
	/// <returns>The IServiceCollection instance for chaining additional configuration calls.</returns>
	public static IServiceCollection AddXCacheTypeResolver(this IServiceCollection services, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type cacheTypeResolver)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddSingleton(typeof(ICacheTypeResolver), cacheTypeResolver);
		return services;
	}
}
```

2c. `System.Net/System.Net.csproj`: delete the line

```xml
    <PackageReference Include="System.ComponentModel.Composition" Version="10.0.11" />
```

Keep `Microsoft.Extensions.Configuration.Abstractions` (Lot 2) — `IAddService.AddServices(IServiceCollection,
IConfiguration)` needs `IConfiguration` — and `Microsoft.Extensions.DependencyInjection`. If Lot 2 left any other
`PackageReference` with a comment saying it is kept only for MEF / removed by Task 18, delete it too. The resulting
package list is exactly:

```xml
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Configuration.Abstractions" Version="10.0.11" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.11" />
  </ItemGroup>
```

(If Lot 2 pinned a different version for `Configuration.Abstractions`, keep Lot 2's version.)

- [ ] **Step 3: Verify nothing references the removed code**

Run: `grep -rn "System.ComponentModel.Composition\|IAddServiceExport\|AddServiceExport\|ExportOptions\|ServiceExportExtensions\|AddXServiceExports\|EmptyCatalog\|RecursiveDirectoryCatalog\|AddXServices(" System.Net System.Net.Tests --include=*.cs --include=*.csproj`
Expected: no output.

Run: `ls System.Net/Composition`
Expected: `AddService.cs  IAddService.cs`.

- [ ] **Step 4: Build, test and verify AOT cleanliness**

Run: `dotnet build System.Net/System.Net.csproj -c Release`
Expected: 0 Warning(s), 0 Error(s).

Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
Expected: PASS.

Run: `grep -rnE "\[(RequiresUnreferencedCode|RequiresDynamicCode|RequiresAssemblyFiles)" System.Net --include=*.cs`
Expected: no output (no Requires* attribute left in System.Net).

Run: `grep -rn "RequiresUnreferencedCode\|RequiresDynamicCode\|RequiresAssemblyFiles" System.Net --include=*.cs`
Expected: exactly one line, which is text inside a suppression justification, not an attribute:
`System.Net/Optionals/OptionalJsonConverterFactory.cs:116:    [UnconditionalSuppressMessage("AOT", "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling.",`
Any other line is a failure: `System.Net/StringExtensions.cs` (`DeserializeAnonymousType`) means Lot 2 kept that
member; `ObjectExtensions.cs`, `IServiceDecoratorExtensions.cs` or `QueryableEmpty.cs` mean a Lot 2 removal is
missing — stop and report to the plan owner rather than patching here.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md`, at the end of the `## 10.1.0` section:

```markdown
### MEF service exports and reflection-based `AddXServices` removed

| Before | After |
|---|---|
| `IAddServiceExport` / `AddServiceExport` + `[Export(typeof(IAddServiceExport))]` | `IAddService` / `AddService` (namespace `System.Composition`, no attribute) |
| `services.AddXServiceExports(configuration)` | `services.AddXServicesGenerated(configuration)` |
| `services.AddXServiceExports(configuration, options => ...)` | `services.AddXServicesGenerated(configuration)` |
| `services.AddXServices(configuration, assemblies)` | `services.AddXServicesGenerated(configuration)` or `services.AddXServicesGenerated()` |
| `ExportOptions`, `ServiceExportExtensions.ApplyServiceExports<T>` / `ApplyServiceExportsAsync<T>`, `EmptyCatalog`, `RecursiveDirectoryCatalog` | — |
| package dependency `System.ComponentModel.Composition` | — |

**Why.** MEF loads assemblies from a directory at run time and composes them by reflection
(`RequiresUnreferencedCode`, `RequiresDynamicCode`, `RequiresAssemblyFiles`); `AddXServices` scanned assemblies with
`GetTypes()` and `Activator.CreateInstance`. Neither can run under trimming or Native AOT. The
`Xpandables.Generators` source generator finds the concrete `IAddService` implementations of the application and of
its references at compile time and emits direct `new T().AddServices(...)` calls.

**Migration.** Reference `Xpandables.Generators` (`PrivateAssets="all"`). Change `IAddServiceExport` /
`AddServiceExport` implementations to `IAddService` / `AddService` and remove `[Export]`; the class must be concrete,
non-generic and have an accessible parameterless constructor (otherwise the generator reports warning `XSR001` and
skips it). Replace the calls with `services.AddXServicesGenerated(configuration)`, which calls
`AddServices(services, configuration)` on each implementation, or `services.AddXServicesGenerated()`, which calls
`AddServices(services)`. Plugins dropped into a folder at run time are no longer discovered: reference them at build
time.
```

Append to `docs/superpowers/pending-adjustments.md`:

```markdown
| AspNetCore.Net | AspNetCore.Net/Builder/IUseServiceExport.cs:17-32 | `IUseServiceExport : IUseService` (MEF contract, `[Export]`) | Delete; implement `IUseService`, run by generated `UseXServicesGenerated(this WebApplication)` |
| AspNetCore.Net | AspNetCore.Net/Builder/UseServiceExport.cs:25 | `UseServiceExport : UseService, IUseServiceExport` | Delete; derive from `UseService` |
| AspNetCore.Net | AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:304-407 | `UseXServiceExports()`, `UseXServiceExports(Action<ExportOptions>)`, `UseXServiceExportsAsync(CancellationToken)`, `UseXServiceExportsAsync(Action<ExportOptions>, CancellationToken)` — use removed `ExportOptions` and `ServiceExportExtensions.ApplyServiceExports` / `ApplyServiceExportsAsync` | `UseXServicesGenerated(this WebApplication)` / `UseXServicesGeneratedAsync(this WebApplication, CancellationToken)` (Xpandables.Generators) |
| AspNetCore.Net | AspNetCore.Net/README.md:214,234,257,271 | `IUseServiceExport`, `UseServiceExport`, `UseXServiceExports()` | `IUseService`, `UseService`, `UseXServicesGenerated()` |
```

- [ ] **Step 6: Commit**

```bash
git add System.Net/DependencyInjection/NetServiceCollectionExtensions.cs System.Net/System.Net.csproj \
  BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
git commit -m "$(cat <<'EOF'
Remove MEF service exports and reflection-based AddXServices

MEF composition and assembly scanning cannot run under Native AOT; IAddService
implementations are registered by the generated AddXServicesGenerated instead.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

(The four `git rm` of Step 2a are already staged and go into this commit.)

### Notes for the plan assembler

Ambiguities resolved:
- `ElementCollection` collection expressions: plain collection-initializer support (public parameterless ctor +
  `Add(ElementEntry)` + `IEnumerable<ElementEntry>`), no `[CollectionBuilder]` — no extra public API, every `[]` is a
  new instance.
- `==` / `!=` kept with content equality (the record struct synthesized them; dropping them would silently turn
  `a == b` into reference equality). `Equals(object)` overridden (CA1067).
- JSON null: `ElementCollectionJsonConverter.HandleNull => true`, `null` reads as `[]`, `Write(null)` writes `null`.
  `ElementCollectionJsonConverterFactory.CanConvert` drops `typeof(ElementCollection?)` (CS8639 on a reference type).
- Operators/`Merge`/`Subtract` with a `null` collection throw `ArgumentNullException` (previously `default` was an
  empty no-op). `Result.WithHeaders/WithExtensions(null)` therefore throw too (their docs already say "Cannot be null").
- `FromDictionary` now goes through `Add` (validates keys, merges case-insensitive duplicates); it previously bypassed
  both and could leave the index pointing at the wrong entry. Documented in BREAKING-CHANGES.
- `CacheTypeResolver` keeps its original license header (2024 Kamersoft); the new `CacheTypeAttribute.cs`
  uses the Disposable.cs header. `CacheTypeAttribute` validation mirrors `System.Events.EventNameAttribute`.
- Task 18 keeps `Microsoft.Extensions.Configuration.Abstractions` (needed by `IAddService`); only
  `System.ComponentModel.Composition` is MEF-only.

Risks found:
- Pre-existing bug fixed in Task 16: `ElementCollection` JSON deserialization always threw `NotSupportedException`
  (the converter read entries through `ElementEntryContext`, which cannot instantiate `StringValues`). Reproduced with
  a scratch console on the current code; the fix (read entries with `ElementEntryJsonConverter`) was verified to
  round-trip. This also affected `Result` deserialization through `ResultJsonContext` (its `Errors`/`Headers`/`Extensions`).
- Definition-of-done grep #1 (`grep -rn "RequiresUnreferencedCode\|RequiresDynamicCode" System.Net --include=*.cs`)
  cannot return nothing while `System.Net/Optionals/OptionalJsonConverterFactory.cs:116` contains the text
  `'RequiresDynamicCodeAttribute'` inside an `UnconditionalSuppressMessage` justification. Either the final
  verification uses the attribute-precise regex `\[(RequiresUnreferencedCode|RequiresDynamicCode|RequiresAssemblyFiles)`
  (as Task 18 does), or Lot 4 (Optionals) rewords that message string.
- If Lot 2 keeps `StringExtensions.DeserializeAnonymousType` (`[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`,
  `StringExtensions.cs:53-54`), Task 18's attribute grep is not empty; it cannot be made AOT-safe (generic `T` without
  `JsonTypeInfo`), so Lot 2 must remove it.
- `GeneratePackageOnBuild` is unconditional until Lot 0: every Release build in this lot rewrites
  `..\..\Nugets\Xpandables.Net.10.0.15.nupkg`.
- Docs still describing removed APIs (for the docs task; not pending rows since they are this library's own docs or
  repo-root docs): `System.Net/README.md:25` ("immutable-by-design"), `:50`, `:58` (`AddXCacheTypeResolver()` /
  assemblies), `:61` (`AddXServices`, `AddXServiceExports`), `:327-355` (`ConcurrentElementCollection`, "not
  thread-safe"); `ARCHITECTURE.md:202, 550-566`; `MIGRATION.md:19, 360-366`; `RESULT_PATTERN.md:706-707`
  (`ConcurrentElementCollection`).

Public API names produced for later lots:
- `global::System.Collections.ElementCollection` — sealed class; `new ElementCollection()` / `[]`; no `Empty`.
- `global::System.CacheTypeResolver(global::System.Collections.Generic.IReadOnlyDictionary<string, global::System.Type> types)`
  implementing `global::System.ICacheTypeResolver` (`Resolve(string)`, `TryResolve(string)`).
- `global::System.CacheTypeAttribute(string? name = null)`, property `Name` (`string?`); targets class/struct,
  `Inherited = false`, `AllowMultiple = false`; ctor throws `ArgumentException` (paramName `name`) for empty/whitespace.
  The generator reads the constructor argument (null/absent → `Type.Name`).
- Kept DI: `AddXCacheTypeResolver<TCacheTypeResolver>(this IServiceCollection)`, `AddXCacheTypeResolver(this IServiceCollection, Type)`.
  The generated `AddXCacheTypesGenerated(this IServiceCollection)` must register an instance
  (e.g. `services.TryAddSingleton<global::System.ICacheTypeResolver>(new global::System.CacheTypeResolver(map))`);
  `AddXCacheTypeResolver<CacheTypeResolver>()` cannot build it (no map in the container).
- Generator lot must emit, package `Xpandables.Generators`:
  `AddXServicesGenerated(this IServiceCollection services, IConfiguration configuration)` and
  `AddXServicesGenerated(this IServiceCollection services)`, over concrete implementations of
  `global::System.Composition.IAddService` (`AddServices(IServiceCollection)`, `AddServices(IServiceCollection, IConfiguration)`).
## Lot 3 — AOT (part 2: ServiceRegistrationGenerator)

Tasks 19–22 build `System.Composition.ServiceRegistrationGenerator` in `System.Generators` (netstandard2.0,
Microsoft.CodeAnalysis.CSharp 5.9.0). The generator never references System.Net: every contract is matched by metadata
name, and the tests declare those contracts as source stubs. The tasks do not depend on Tasks 17/18 at build or test
time. Each task was verified in sequence against a copy of the repository: generator build 0 warnings, all
`System.Generators.Tests` green (17 existing tests, then 22, 25, 29, 31).

New files use UTF-8 with BOM, CRLF, tabs. The generator emits code indented with 4 spaces, like the existing
generators. The raw string literals in the generator start at column 0 on purpose, so do not re-indent them.

### Task 19: ServiceRegistrationGenerator — IAddService registration

**Files:**
- Create: `System.Generators/ServiceRegistrationGenerator.cs`
- Modify: `System.Generators/AnalyzerReleases.Unshipped.md` (append one row after line 10, `XDQ003 ...`)
- Test: `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs` (new)

**Interfaces:**
- Consumes: `System.Composition.IAddService` { `void AddServices(IServiceCollection services)`; `void AddServices(IServiceCollection services, IConfiguration configuration)` }, by metadata name only (it is produced by Task 17/18; the tests use a source stub).
- Produces:
  - `[Generator] public sealed class System.Composition.ServiceRegistrationGenerator : IIncrementalGenerator` (assembly Xpandables.Generators).
  - Generated hint `Services.Registration.g.cs`: `namespace Microsoft.Extensions.DependencyInjection; internal static class GeneratedServiceRegistrationExtensions` with `public static IServiceCollection AddXServicesGenerated(this IServiceCollection services, IConfiguration configuration)` and `public static IServiceCollection AddXServicesGenerated(this IServiceCollection services)`. The class is emitted only when `System.Composition.IAddService` resolves in the compilation.
  - Diagnostic `XSR001` (Warning, Usage).
  - Private generator internals extended by Tasks 20–22: `Classify`, `Execute`, `KnownTypes` (with `Services` list), `ServiceKind`, `ServiceTypeInfo(string FullyQualifiedName, string Name, ServiceKind Kind)`, `Discovery`.
  - Test helpers extended by Tasks 20–22: `ServiceStubs`, `RegistrationHint`, `Run(params string[])`, `Run(Compilation)`, `CreateCompilation(string, string[], params MetadataReference[])`, `GetSource`, `AssertCompiles(GeneratorDriverRunResult, Compilation)`, `CountOccurrences`.

- [ ] **Step 1: Write the failing test**

Create `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`. `IServiceCollection` and `IConfiguration` come
from the real `Microsoft.Extensions.DependencyInjection.Abstractions` and `Microsoft.Extensions.Configuration.Abstractions`
assemblies. The test project already compiles against them transitively (System.Handlers → System.Net → Microsoft.Extensions.*),
so `typeof(...)` resolves them. `IAddService` is a source stub.
```csharp
namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Composition;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class ServiceRegistrationGeneratorTests
{
	/// <summary>
	/// The System.Composition surface the generated registration binds to, declared in source so the test does not
	/// depend on the Xpandables.Net assembly. IServiceCollection and IConfiguration come from the real
	/// Microsoft.Extensions assemblies (see <see cref="GetReferences"/>).
	/// </summary>
	private const string ServiceStubs = """
		namespace System.Composition
		{
			public interface IAddService
			{
				void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
				void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration);
			}
		}
		""";

	private const string RegistrationHint = "Services.Registration.g.cs";

	[Fact]
	public void Concrete_Implementer_Should_Be_Instantiated_In_Both_Overloads()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class OrderModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			internal sealed class AuditModule : IAddService
			{
				void IAddService.AddServices(IServiceCollection services) { }
				void IAddService.AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Contains("internal static class GeneratedServiceRegistrationExtensions", generated, StringComparison.Ordinal);
		Assert.Contains("((global::System.Composition.IAddService)new global::App.OrderModule()).AddServices(services, configuration);", generated, StringComparison.Ordinal);
		Assert.Contains("((global::System.Composition.IAddService)new global::App.OrderModule()).AddServices(services);", generated, StringComparison.Ordinal);
		Assert.Contains("((global::System.Composition.IAddService)new global::App.AuditModule()).AddServices(services);", generated, StringComparison.Ordinal);
		Assert.True(
			generated.IndexOf("global::App.AuditModule", StringComparison.Ordinal) < generated.IndexOf("global::App.OrderModule", StringComparison.Ordinal),
			"Types are emitted in ordinal order of their fully qualified names.");
		AssertCompiles(result, output);
	}

	[Fact]
	public void Abstract_Generic_And_Private_Nested_Types_Should_Be_Skipped()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public abstract class BaseModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			public sealed class GenericModule<T> : BaseModule { }

			public sealed class Host
			{
				private sealed class HiddenModule : BaseModule { }
			}

			public sealed class RealModule : BaseModule { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Contains("new global::App.RealModule()", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("BaseModule", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("GenericModule", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("HiddenModule", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Partial_Type_Should_Be_Registered_Once()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed partial class SplitModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
			}

			[System.Serializable]
			public sealed partial class SplitModule
			{
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Equal(1, CountOccurrences(generated, "new global::App.SplitModule()).AddServices(services);"));
		AssertCompiles(result, output);
	}

	// Review Focus 2: a public nested implementer is registered under its containing type's name.
	[Fact]
	public void Public_Nested_Type_Should_Be_Registered_With_Its_Containing_Type()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public static class Outer
			{
				public sealed class InnerModule : IAddService
				{
					public void AddServices(IServiceCollection services) { }
					public void AddServices(IServiceCollection services, IConfiguration configuration) { }
				}
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);
		string generated = GetSource(result, RegistrationHint);

		Assert.Equal(1, CountOccurrences(generated, "new global::App.Outer.InnerModule()).AddServices(services);"));
		AssertCompiles(result, output);
	}

	[Fact]
	public void Constructor_With_Parameters_Should_Report_XSR001_And_Skip()
	{
		const string source = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class NeedsName(string name) : IAddService
			{
				public string Name { get; } = name;
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("global::App.NeedsName", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.True(diagnostic.Location.IsInSource);
		Assert.DoesNotContain("NeedsName", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void No_Output_When_IAddService_Is_Absent()
	{
		const string source = """
			namespace App;

			public sealed class Plain : System.IDisposable
			{
				public void Dispose() { }
			}
			""";

		(GeneratorDriverRunResult result, _) = Run(source);

		Assert.Empty(result.GeneratedTrees);
		Assert.Empty(result.Diagnostics);
	}

	private static int CountOccurrences(string text, string value)
	{
		int count = 0;
		for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(params string[] sources) =>
		Run(CreateCompilation("test", sources));

	private static (GeneratorDriverRunResult Result, Compilation Output) Run(Compilation compilation)
	{
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		return (driver.GetRunResult(), output);
	}

	private static CSharpCompilation CreateCompilation(string assemblyName, string[] sources, params MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			sources.Select(static s => CSharpSyntaxTree.ParseText(s)),
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	private static string GetSource(GeneratorDriverRunResult result, string hintName) =>
		result.Results
			.SelectMany(r => r.GeneratedSources)
			.Single(s => s.HintName == hintName)
			.SourceText
			.ToString();

	/// <summary>
	/// The output compilation has no errors anywhere and the generated files raise no warnings, so the generated
	/// code survives a consumer built with nullable enabled and warnings as errors.
	/// </summary>
	private static void AssertCompiles(GeneratorDriverRunResult result, Compilation output)
	{
		List<Diagnostic> problems = [.. output.GetDiagnostics().Where(d =>
			d.Severity == DiagnosticSeverity.Error
			|| (d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree is { } tree && result.GeneratedTrees.Contains(tree)))];

		Assert.Empty(problems);
	}

	private static MetadataReference[] GetReferences()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var refs = new List<MetadataReference>();

		void Add(string? path)
		{
			if (!string.IsNullOrEmpty(path) && paths.Add(path))
			{
				refs.Add(MetadataReference.CreateFromFile(path));
			}
		}

		Add(typeof(object).Assembly.Location);
		Add(typeof(Enumerable).Assembly.Location);
		Add(typeof(IServiceCollection).Assembly.Location);
		Add(typeof(IConfiguration).Assembly.Location);
		foreach (string name in new[] { "netstandard", "System.Runtime", "System.ComponentModel", "System.ComponentModel.Primitives" })
		{
			try
			{
				Add(Assembly.Load(name).Location);
			}
			catch
			{
			}
		}

		return [.. refs];
	}
}
```

- [ ] **Step 2: Run test to verify it fails**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"`
Expected: FAIL (build error CS0246: the type `ServiceRegistrationGenerator` could not be found).

- [ ] **Step 3: Implement**

Create `System.Generators/ServiceRegistrationGenerator.cs`:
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
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Composition;

/// <summary>
/// Incremental source generator that replaces the reflection-based discovery of Xpandables.Net with compile-time
/// registration code. Contracts are matched by metadata name, so the generator never references Xpandables.Net;
/// each contract family present in the compilation gets its own generated extension class.
/// </summary>
[Generator]
public sealed class ServiceRegistrationGenerator : IIncrementalGenerator
{
	private const string AddServiceMetadataName = "System.Composition.IAddService";

	private static readonly DiagnosticDescriptor _noParameterlessConstructor = new(
		"XSR001",
		"Service type has no accessible parameterless constructor",
		"'{0}' implements {1} but has no accessible parameterless constructor; it is not registered",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<Discovery> declared = context.SyntaxProvider.CreateSyntaxProvider(
			static (node, _) => IsCandidate(node),
			static (ctx, cancellationToken) => DiscoverDeclared(ctx, cancellationToken));

		// Combined with the whole Compilation, as HandlerSourceGenerator does: the output step needs it to look up
		// the contract types, so it re-runs on every compilation change; the per-declaration transform above stays
		// cached and the emitted text only changes when the discovered model does.
		IncrementalValueProvider<(Compilation Left, ImmutableArray<Discovery> Right)> combined =
			context.CompilationProvider.Combine(declared.Collect());

		context.RegisterSourceOutput(combined, static (spc, source) => Execute(source.Left, source.Right, spc));
	}

	private static bool IsCandidate(SyntaxNode node) =>
		node is TypeDeclarationSyntax declaration
		&& declaration is ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax
		&& (declaration.BaseList is not null || declaration.AttributeLists.Count > 0);

	private static Discovery DiscoverDeclared(GeneratorSyntaxContext ctx, CancellationToken cancellationToken)
	{
		if (ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, cancellationToken) is not INamedTypeSymbol type)
		{
			return Discovery.Empty;
		}

		Compilation compilation = ctx.SemanticModel.Compilation;
		var types = new List<ServiceTypeInfo>();
		var diagnostics = new List<Diagnostic>();

		// The first source location, not this node's: every part of a partial type then yields the same
		// diagnostic, and Execute collapses them with Distinct.
		Location location = type.Locations.FirstOrDefault(static l => l.IsInSource) ?? Location.None;
		Classify(type, new KnownTypes(compilation), compilation, location, types, diagnostics);

		return types.Count == 0 && diagnostics.Count == 0
			? Discovery.Empty
			: new Discovery([.. types], [.. diagnostics]);
	}

	private static void Classify(
		INamedTypeSymbol type,
		KnownTypes known,
		Compilation compilation,
		Location location,
		List<ServiceTypeInfo> types,
		List<Diagnostic> diagnostics)
	{
		if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)
			|| type.IsAbstract
			|| type.IsStatic
			|| HasTypeParameters(type)
			|| !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
		{
			return;
		}

		string fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

		foreach ((INamedTypeSymbol? contract, ServiceKind kind) in known.Services)
		{
			if (contract is null || !Implements(type, contract))
			{
				continue;
			}

			if (HasAccessibleParameterlessConstructor(type, compilation))
			{
				types.Add(new ServiceTypeInfo(fullName, type.Name, kind));
			}
			else
			{
				diagnostics.Add(Diagnostic.Create(_noParameterlessConstructor, location, fullName, contract.Name));
			}
		}
	}

	private static bool HasTypeParameters(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.TypeParameters.Length > 0)
			{
				return true;
			}
		}

		return false;
	}

	private static bool Implements(INamedTypeSymbol type, INamedTypeSymbol contract) =>
		type.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default);

	private static bool HasAccessibleParameterlessConstructor(INamedTypeSymbol type, Compilation compilation) =>
		type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && compilation.IsSymbolAccessibleWithin(c, compilation.Assembly))
		// A struct without a declared parameterless constructor is always default-constructible.
		|| (type.IsValueType && type.InstanceConstructors.All(static c => c.Parameters.Length > 0));

	private static void Execute(Compilation compilation, ImmutableArray<Discovery> declared, SourceProductionContext context)
	{
		var known = new KnownTypes(compilation);
		var types = new List<ServiceTypeInfo>();
		var diagnostics = new List<Diagnostic>();

		foreach (Discovery discovery in declared)
		{
			types.AddRange(discovery.Types);
			diagnostics.AddRange(discovery.Diagnostics);
		}

		foreach (Diagnostic diagnostic in diagnostics.Distinct())
		{
			context.ReportDiagnostic(diagnostic);
		}

		// Distinct collapses the parts of a partial type; the ordinal sort makes the output deterministic.
		ServiceTypeInfo[] all = [.. types.Distinct().OrderBy(static t => t.FullyQualifiedName, StringComparer.Ordinal)];

		if (known.AddService is not null)
		{
			context.AddSource("Services.Registration.g.cs", EmitRegistration(all));
		}
	}

	private static string EmitRegistration(ServiceTypeInfo[] all)
	{
		ServiceTypeInfo[] services = [.. all.Where(static t => t.Kind == ServiceKind.AddService)];
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the <c>IAddService</c> implementations discovered at compile time.</summary>
internal static class GeneratedServiceRegistrationExtensions
{
    /// <summary>Calls <c>AddServices(services, configuration)</c> on a new instance of every discovered <c>IAddService</c>.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXServicesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services, global::Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);
        global::System.ArgumentNullException.ThrowIfNull(configuration);


""");
		foreach (ServiceTypeInfo service in services)
		{
			sb.Append("        ((global::System.Composition.IAddService)new ").Append(service.FullyQualifiedName).AppendLine("()).AddServices(services, configuration);");
		}

		sb.Append("""
        return services;
    }

    /// <summary>Calls <c>AddServices(services)</c> on a new instance of every discovered <c>IAddService</c>.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXServicesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);


""");
		foreach (ServiceTypeInfo service in services)
		{
			sb.Append("        ((global::System.Composition.IAddService)new ").Append(service.FullyQualifiedName).AppendLine("()).AddServices(services);");
		}

		sb.Append("""
        return services;
    }
}

""");
		return sb.ToString();
	}

	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
	private sealed class KnownTypes
	{
		public KnownTypes(Compilation compilation)
		{
			AddService = compilation.GetTypeByMetadataName(AddServiceMetadataName);
			Services = [(AddService, ServiceKind.AddService)];
		}

		public INamedTypeSymbol? AddService { get; }

		/// <summary>The contracts whose implementations are instantiated with their parameterless constructor.</summary>
		public ImmutableArray<(INamedTypeSymbol? Contract, ServiceKind Kind)> Services { get; }
	}

	private enum ServiceKind
	{
		AddService
	}

	/// <summary>One discovered type. Strings only, so the model compares by value and holds no symbol alive.</summary>
	private sealed record ServiceTypeInfo(string FullyQualifiedName, string Name, ServiceKind Kind);

	private sealed record Discovery(ImmutableArray<ServiceTypeInfo> Types, ImmutableArray<Diagnostic> Diagnostics)
	{
		public static Discovery Empty { get; } = new([], []);
	}
}
```

Append this row to `System.Generators/AnalyzerReleases.Unshipped.md`, after the `XDQ003` row. Without it, RS2000 fails the build:
```markdown
XSR001 | Usage | Warning | Service type has no accessible parameterless constructor
```

- [ ] **Step 4: Run tests to verify they pass**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"` then `dotnet build System.Generators/System.Generators.csproj -c Release` then `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release`.
Expected: the 5 new tests PASS; generator build `0 Warning(s)`, `0 Error(s)`; all generator tests pass.

- [ ] **Step 5: Commit**
```bash
git add System.Generators/ServiceRegistrationGenerator.cs System.Generators/AnalyzerReleases.Unshipped.md System.Generators.Tests/ServiceRegistrationGeneratorTests.cs
git commit -m "$(cat <<'EOF'
Add ServiceRegistrationGenerator for IAddService registration

Replaces the reflection-based AddXServices scan with a compile-time AddXServicesGenerated,
so service modules register under trimming and Native AOT.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Task 20: ServiceRegistrationGenerator — IUseService pipeline

**Files:**
- Modify: `System.Generators/ServiceRegistrationGenerator.cs` (5 edits below)
- Test: `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs` (2 edits below)

**Interfaces:**
- Consumes: Task 19 generator and test file; `Microsoft.AspNetCore.Builder.IUseService` { `int Order { get; }`; `void UseServices(WebApplication application)`; `Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default)` } and `Microsoft.AspNetCore.Builder.WebApplication`, by metadata name only.
- Produces: generated hint `Services.Pipeline.g.cs`: `namespace Microsoft.AspNetCore.Builder; internal static class GeneratedApplicationServiceExtensions` with `public static WebApplication UseXServicesGenerated(this WebApplication application)` and `public static async Task<WebApplication> UseXServicesGeneratedAsync(this WebApplication application, CancellationToken cancellationToken = default)`. The class is emitted only when `IUseService` resolves. Test helpers `PipelineStubs` and `PipelineHint`.

- [ ] **Step 1: Write the failing test**

Apply these find/replace edits to the test file. Each "Find" text occurs exactly once.

20.6 — `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`: Add the ASP.NET Core stubs and the pipeline hint name (replace the `RegistrationHint` constant line).

Find:
```csharp
	private const string RegistrationHint = "Services.Registration.g.cs";
```

Replace with:
```csharp
	/// <summary>
	/// The ASP.NET Core surface the generated pipeline binds to. The test project does not reference ASP.NET Core,
	/// and the generator only needs the names to match.
	/// </summary>
	private const string PipelineStubs = """
		namespace Microsoft.AspNetCore.Builder
		{
			public sealed class WebApplication { }

			public interface IUseService
			{
				int Order { get; }
				void UseServices(WebApplication application);
				System.Threading.Tasks.Task UseServicesAsync(WebApplication application, System.Threading.CancellationToken cancellationToken = default);
			}
		}
		""";

	private const string RegistrationHint = "Services.Registration.g.cs";
	private const string PipelineHint = "Services.Pipeline.g.cs";
```

20.7 — `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`: Insert the three tests immediately before the `CountOccurrences` helper.

Find:
```csharp
	private static int CountOccurrences(
```

Replace with:
```csharp
	[Fact]
	public void Pipeline_Should_Instantiate_Every_IUseService_And_Sort_By_Order_At_Run_Time()
	{
		const string source = """
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class Zeta : IUseService
			{
				public int Order => 1;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public sealed class Alpha : IUseService
			{
				public int Order => 2;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PipelineStubs, source);
		string generated = GetSource(result, PipelineHint);

		Assert.Contains("internal static class GeneratedApplicationServiceExtensions", generated, StringComparison.Ordinal);
		Assert.Contains("UseXServicesGenerated(this global::Microsoft.AspNetCore.Builder.WebApplication application)", generated, StringComparison.Ordinal);
		Assert.Contains("UseXServicesGeneratedAsync(this global::Microsoft.AspNetCore.Builder.WebApplication application, global::System.Threading.CancellationToken cancellationToken = default)", generated, StringComparison.Ordinal);
		Assert.Contains("service.UseServices(application);", generated, StringComparison.Ordinal);
		Assert.Contains("await service.UseServicesAsync(application, cancellationToken).ConfigureAwait(false);", generated, StringComparison.Ordinal);
		// Instances are listed by name; the Order property decides the sequence at run time, with a stable sort.
		Assert.True(
			generated.IndexOf("new global::App.Alpha(),", StringComparison.Ordinal) < generated.IndexOf("new global::App.Zeta(),", StringComparison.Ordinal),
			"Instances are listed in ordinal order of their fully qualified names.");
		Assert.Contains("global::System.Linq.Enumerable.OrderBy(services, static service => service.Order)", generated, StringComparison.Ordinal);
		Assert.DoesNotContain(result.Results.SelectMany(r => r.GeneratedSources), s => s.HintName == RegistrationHint);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Type_Implementing_Both_Contracts_Should_Appear_In_Both_Files()
	{
		const string source = """
			using System.Composition;
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class Module : IAddService, IUseService
			{
				public int Order => 0;
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(ServiceStubs, PipelineStubs, source);

		Assert.Contains("new global::App.Module()).AddServices(services);", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		Assert.Contains("new global::App.Module(),", GetSource(result, PipelineHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void IUseService_Without_Parameterless_Constructor_Should_Report_XSR001()
	{
		const string source = """
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.AspNetCore.Builder;

			namespace App;

			public sealed class Ordered(int order) : IUseService
			{
				public int Order => order;
				public void UseServices(WebApplication application) { }
				public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(PipelineStubs, source);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("IUseService", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("Ordered", GetSource(result, PipelineHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	private static int CountOccurrences(
```


- [ ] **Step 2: Run test to verify it fails**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"`
Expected: FAIL. The three new tests fail: `Sequence contains no matching element` from `GetSource(result, PipelineHint)`, and `Assert.Single` finds no XSR001 for `Ordered`. The 5 Task 19 tests still pass.

- [ ] **Step 3: Implement**

Apply these find/replace edits to the generator. Each "Find" text occurs exactly once.

20.1 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the contract name constant under `AddServiceMetadataName`.

Find:
```csharp
	private const string AddServiceMetadataName = "System.Composition.IAddService";
```

Replace with:
```csharp
	private const string AddServiceMetadataName = "System.Composition.IAddService";
	private const string UseServiceMetadataName = "Microsoft.AspNetCore.Builder.IUseService";
```

20.2 — `System.Generators/ServiceRegistrationGenerator.cs`: In `Execute`, emit the pipeline file after the registration file.

Find:
```csharp
			context.AddSource("Services.Registration.g.cs", EmitRegistration(all));
		}
```

Replace with:
```csharp
			context.AddSource("Services.Registration.g.cs", EmitRegistration(all));
		}

		if (known.UseService is not null)
		{
			context.AddSource("Services.Pipeline.g.cs", EmitPipeline(all));
		}
```

20.3 — `System.Generators/ServiceRegistrationGenerator.cs`: Insert `EmitPipeline` between `EmitRegistration` and the `KnownTypes` class (anchor: the `KnownTypes` summary line).

Find:
```csharp
	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
```

Replace with:
```csharp
	private static string EmitPipeline(ServiceTypeInfo[] all)
	{
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.AspNetCore.Builder;

/// <summary>Applies the <c>IUseService</c> implementations discovered at compile time, in ascending <c>Order</c>.</summary>
internal static class GeneratedApplicationServiceExtensions
{
    /// <summary>Calls <c>UseServices(application)</c> on a new instance of every discovered <c>IUseService</c>, in ascending <c>Order</c>.</summary>
    public static global::Microsoft.AspNetCore.Builder.WebApplication UseXServicesGenerated(this global::Microsoft.AspNetCore.Builder.WebApplication application)
    {
        global::System.ArgumentNullException.ThrowIfNull(application);

        foreach (global::Microsoft.AspNetCore.Builder.IUseService service in CreateServices())
        {
            service.UseServices(application);
        }

        return application;
    }

    /// <summary>Awaits <c>UseServicesAsync(application, cancellationToken)</c> on a new instance of every discovered <c>IUseService</c>, in ascending <c>Order</c>.</summary>
    public static async global::System.Threading.Tasks.Task<global::Microsoft.AspNetCore.Builder.WebApplication> UseXServicesGeneratedAsync(this global::Microsoft.AspNetCore.Builder.WebApplication application, global::System.Threading.CancellationToken cancellationToken = default)
    {
        global::System.ArgumentNullException.ThrowIfNull(application);

        foreach (global::Microsoft.AspNetCore.Builder.IUseService service in CreateServices())
        {
            await service.UseServicesAsync(application, cancellationToken).ConfigureAwait(false);
        }

        return application;
    }

    // Enumerable.OrderBy is a stable sort: services with the same Order keep the fully-qualified-name order below.
    private static global::System.Collections.Generic.IEnumerable<global::Microsoft.AspNetCore.Builder.IUseService> CreateServices()
    {
        global::Microsoft.AspNetCore.Builder.IUseService[] services = new global::Microsoft.AspNetCore.Builder.IUseService[]
        {

""");
		foreach (ServiceTypeInfo service in all.Where(static t => t.Kind == ServiceKind.UseService))
		{
			sb.Append("            new ").Append(service.FullyQualifiedName).AppendLine("(),");
		}

		sb.Append("""
        };

        return global::System.Linq.Enumerable.OrderBy(services, static service => service.Order);
    }
}

""");
		return sb.ToString();
	}

	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
```

20.4 — `System.Generators/ServiceRegistrationGenerator.cs`: In `KnownTypes`, resolve `IUseService` and add it to `Services`.

Find:
```csharp
			AddService = compilation.GetTypeByMetadataName(AddServiceMetadataName);
			Services = [(AddService, ServiceKind.AddService)];
		}

		public INamedTypeSymbol? AddService { get; }
```

Replace with:
```csharp
			AddService = compilation.GetTypeByMetadataName(AddServiceMetadataName);
			UseService = compilation.GetTypeByMetadataName(UseServiceMetadataName);
			Services = [(AddService, ServiceKind.AddService), (UseService, ServiceKind.UseService)];
		}

		public INamedTypeSymbol? AddService { get; }

		public INamedTypeSymbol? UseService { get; }
```

20.5 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the enum member.

Find:
```csharp
	private enum ServiceKind
	{
		AddService
	}
```

Replace with:
```csharp
	private enum ServiceKind
	{
		AddService,
		UseService
	}
```

- [ ] **Step 4: Run tests to verify they pass**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"` then `dotnet build System.Generators/System.Generators.csproj -c Release` then `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release`.
Expected: 8 `ServiceRegistrationGeneratorTests` PASS; build `0 Warning(s)`; all generator tests pass.

- [ ] **Step 5: Commit**
```bash
git add System.Generators/ServiceRegistrationGenerator.cs System.Generators.Tests/ServiceRegistrationGeneratorTests.cs
git commit -m "$(cat <<'EOF'
Generate the IUseService pipeline extensions

UseXServicesGenerated and UseXServicesGeneratedAsync replace the MEF-based UseXServiceExports:
instances are created at compile time and ordered by Order at run time with a stable sort.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Task 21: ServiceRegistrationGenerator — cache types, XCT001, XCT002

**Files:**
- Modify: `System.Generators/ServiceRegistrationGenerator.cs` (10 edits below)
- Modify: `System.Generators/AnalyzerReleases.Unshipped.md` (append two rows after the `XSR001` row)
- Test: `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs` (2 edits below)

**Interfaces:**
- Consumes: Task 20 generator and test file. By metadata name only: `System.CacheTypeAttribute(string? name = null)` (property `Name`), `System.ICacheTypeResolver`, `System.CacheTypeResolver(IReadOnlyDictionary<string, Type> types)`, `System.Events.IEvent`, `System.Events.EventNameAttribute(string name)`.
- Produces: generated hint `Services.CacheTypes.g.cs`: `namespace Microsoft.Extensions.DependencyInjection; internal static class GeneratedCacheTypeExtensions` with `public static IServiceCollection AddXCacheTypesGenerated(this IServiceCollection services)`, which registers `services.AddSingleton<global::System.ICacheTypeResolver>(new global::System.CacheTypeResolver(types))` over a `Dictionary<string, Type>(StringComparer.Ordinal)`. The class is emitted only when `System.CacheTypeAttribute` resolves. Diagnostics `XCT001` and `XCT002` (Error, Usage). Test helpers `CacheStubs`, `EventStubs` and `CacheTypesHint`.
- Name rule, applied to concrete `[CacheType]` types and concrete `IEvent` implementers: the non-null `[CacheType("n")]` argument, else the `[EventName("n")]` argument, else `type.Name`. A type with both `[CacheType("a")]` and `[EventName("b")]` gets `a`. A type with `[CacheType]` (or `[CacheType(null)]`) and `[EventName("b")]` gets `b`. An explicit empty or whitespace name reports XCT002 and the type is skipped.

- [ ] **Step 1: Write the failing test**

Apply these find/replace edits to the test file. Each "Find" text occurs exactly once.

21.11 — `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`: Add the cache and event stubs and the cache hint name (replace the two hint constant lines).

Find:
```csharp
	private const string RegistrationHint = "Services.Registration.g.cs";
	private const string PipelineHint = "Services.Pipeline.g.cs";
```

Replace with:
```csharp
	/// <summary>The System.Net cache-type surface the generated resolver registration binds to.</summary>
	private const string CacheStubs = """
		namespace System
		{
			[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
			public sealed class CacheTypeAttribute(string? name = null) : Attribute
			{
				public string? Name { get; } = name;
			}

			public interface ICacheTypeResolver { }

			public sealed class CacheTypeResolver(System.Collections.Generic.IReadOnlyDictionary<string, Type> types) : ICacheTypeResolver
			{
				public int Count => types.Count;
			}
		}
		""";

	/// <summary>The System.Events surface: events are cache types too.</summary>
	private const string EventStubs = """
		namespace System.Events
		{
			public interface IEvent { }

			[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
			public sealed class EventNameAttribute(string name) : Attribute
			{
				public string Name { get; } = name;
			}
		}
		""";

	private const string RegistrationHint = "Services.Registration.g.cs";
	private const string PipelineHint = "Services.Pipeline.g.cs";
	private const string CacheTypesHint = "Services.CacheTypes.g.cs";
```

21.12 — `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`: Insert the four tests immediately before the `CountOccurrences` helper.

Find:
```csharp
	private static int CountOccurrences(
```

Replace with:
```csharp
	[Fact]
	public void Cache_Names_Should_Follow_CacheType_Then_EventName_Then_Type_Name()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			[CacheType("orders.placed")]
			public sealed record OrderPlaced { }

			[CacheType]
			public sealed class Customer { }

			[CacheType]
			public readonly struct Money { }

			public sealed record Shipped : IEvent { }

			[EventName("billing.invoiced.v1")]
			public sealed record Invoiced : IEvent { }

			[CacheType("audit.both"), EventName("ignored")]
			public sealed record Both : IEvent { }

			[CacheType, EventName("from.event")]
			public sealed record EventNamed : IEvent { }

			public abstract record AbstractEvent : IEvent { }

			public sealed class NotCached { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);
		string generated = GetSource(result, CacheTypesHint);

		Assert.Contains("internal static class GeneratedCacheTypeExtensions", generated, StringComparison.Ordinal);
		Assert.Contains("[\"orders.placed\"] = typeof(global::App.OrderPlaced),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"Customer\"] = typeof(global::App.Customer),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"Money\"] = typeof(global::App.Money),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"Shipped\"] = typeof(global::App.Shipped),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"billing.invoiced.v1\"] = typeof(global::App.Invoiced),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"audit.both\"] = typeof(global::App.Both),", generated, StringComparison.Ordinal);
		Assert.Contains("[\"from.event\"] = typeof(global::App.EventNamed),", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("AbstractEvent", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("NotCached", generated, StringComparison.Ordinal);
		Assert.Contains("services.AddSingleton<global::System.ICacheTypeResolver>(new global::System.CacheTypeResolver(types));", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Duplicate_Cache_Name_Should_Report_XCT001_Once_Per_Pair()
	{
		const string source = """
			using System;

			namespace One
			{
				[CacheType]
				public sealed class Order { }
			}

			namespace Two
			{
				[CacheType]
				public sealed class Order { }

				[CacheType("Order")]
				public sealed class Renamed { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, source);

		List<Diagnostic> duplicates = [.. result.Diagnostics.Where(d => d.Id == "XCT001")];
		Assert.Equal(3, duplicates.Count);
		Assert.All(duplicates, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::One.Order' and 'global::Two.Order' share the cache type name 'Order'", StringComparison.Ordinal));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::One.Order' and 'global::Two.Renamed'", StringComparison.Ordinal));
		Assert.Contains(duplicates, d => d.GetMessage().Contains("'global::Two.Order' and 'global::Two.Renamed'", StringComparison.Ordinal));

		// The first full name wins in the emitted map, which stays valid C#.
		string generated = GetSource(result, CacheTypesHint);
		Assert.Equal(1, CountOccurrences(generated, "[\"Order\"] = typeof("));
		Assert.Contains("[\"Order\"] = typeof(global::One.Order),", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void Empty_Cache_Name_Should_Report_XCT002_And_Skip()
	{
		const string source = """
			using System;
			using System.Events;

			namespace App;

			[CacheType("  ")]
			public sealed class Blank { }

			[EventName("")]
			public sealed record Unnamed : IEvent { }
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(CacheStubs, EventStubs, source);

		List<Diagnostic> empty = [.. result.Diagnostics.Where(d => d.Id == "XCT002")];
		Assert.Equal(2, empty.Count);
		Assert.All(empty, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
		Assert.Contains(empty, d => d.GetMessage().Contains("global::App.Blank", StringComparison.Ordinal));
		Assert.Contains(empty, d => d.GetMessage().Contains("global::App.Unnamed", StringComparison.Ordinal));

		string generated = GetSource(result, CacheTypesHint);
		Assert.DoesNotContain("Blank", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("Unnamed", generated, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void No_Cache_File_When_CacheTypeAttribute_Is_Absent()
	{
		const string source = """
			namespace App;

			public sealed record Shipped : System.Events.IEvent { }
			""";

		(GeneratorDriverRunResult result, _) = Run(EventStubs, source);

		Assert.Empty(result.GeneratedTrees);
	}

	private static int CountOccurrences(
```


- [ ] **Step 2: Run test to verify it fails**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"`
Expected: FAIL. `Cache_Names_...`, `Duplicate_Cache_Name_...` and `Empty_Cache_Name_...` fail (no `Services.CacheTypes.g.cs`, no XCT diagnostics). `No_Cache_File_When_CacheTypeAttribute_Is_Absent` already passes.

- [ ] **Step 3: Implement**

Apply these find/replace edits to the generator. Each "Find" text occurs exactly once.

21.1 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the `Microsoft.CodeAnalysis.CSharp` using (needed for `SymbolDisplay.FormatLiteral`).

Find:
```csharp
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
```

Replace with:
```csharp
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
```

21.2 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the three metadata-name constants under `UseServiceMetadataName`.

Find:
```csharp
	private const string UseServiceMetadataName = "Microsoft.AspNetCore.Builder.IUseService";
```

Replace with:
```csharp
	private const string UseServiceMetadataName = "Microsoft.AspNetCore.Builder.IUseService";
	private const string CacheTypeAttributeMetadataName = "System.CacheTypeAttribute";
	private const string EventMetadataName = "System.Events.IEvent";
	private const string EventNameAttributeMetadataName = "System.Events.EventNameAttribute";
```

21.3 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the XCT001 and XCT002 descriptors after the XSR001 descriptor (anchor: the end of `_noParameterlessConstructor`).

Find:
```csharp
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);
```

Replace with:
```csharp
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _duplicateCacheName = new(
		"XCT001",
		"Duplicate cache type name",
		"'{1}' and '{2}' share the cache type name '{0}'; give one of them a distinct [CacheType] or [EventName] name",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _emptyCacheName = new(
		"XCT002",
		"Cache type name is empty",
		"'{0}' declares an empty or whitespace cache type name",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);
```

21.4 — `System.Generators/ServiceRegistrationGenerator.cs`: At the end of `Classify`, append the cache-type classification after the service loop; add the two attribute helpers right after `Classify`.

Find:
```csharp
				diagnostics.Add(Diagnostic.Create(_noParameterlessConstructor, location, fullName, contract.Name));
			}
		}
	}
```

Replace with:
```csharp
				diagnostics.Add(Diagnostic.Create(_noParameterlessConstructor, location, fullName, contract.Name));
			}
		}

		if (known.CacheTypeAttribute is null)
		{
			return;
		}

		AttributeData? cacheType = FindAttribute(type, known.CacheTypeAttribute);
		if (cacheType is null && (known.Event is null || !Implements(type, known.Event)))
		{
			return;
		}

		// [CacheType("name")] wins, then [EventName("name")], then the simple type name.
		string name = FirstStringArgument(cacheType)
			?? FirstStringArgument(FindAttribute(type, known.EventNameAttribute))
			?? type.Name;

		if (string.IsNullOrWhiteSpace(name))
		{
			diagnostics.Add(Diagnostic.Create(_emptyCacheName, location, fullName));
			return;
		}

		types.Add(new ServiceTypeInfo(fullName, name, ServiceKind.CacheType));
	}

	private static AttributeData? FindAttribute(INamedTypeSymbol type, INamedTypeSymbol? attributeClass) =>
		attributeClass is null
			? null
			: type.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attributeClass));

	private static string? FirstStringArgument(AttributeData? attribute) =>
		attribute is { ConstructorArguments.Length: > 0 } ? attribute.ConstructorArguments[0].Value as string : null;
```

21.5 — `System.Generators/ServiceRegistrationGenerator.cs`: In `Execute`, emit the cache-type file after the pipeline file.

Find:
```csharp
			context.AddSource("Services.Pipeline.g.cs", EmitPipeline(all));
		}
```

Replace with:
```csharp
			context.AddSource("Services.Pipeline.g.cs", EmitPipeline(all));
		}

		if (known.CacheTypeAttribute is not null)
		{
			context.AddSource("Services.CacheTypes.g.cs", EmitCacheTypes(SelectCacheTypes(all, context)));
		}
```

21.6 — `System.Generators/ServiceRegistrationGenerator.cs`: Insert `SelectCacheTypes` and `EmitCacheTypes` before the `KnownTypes` class (anchor: the `KnownTypes` summary line, which follows `EmitPipeline`).

Find:
```csharp
	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
```

Replace with:
```csharp
	/// <summary>
	/// Keeps the first type of each cache name (ordinal order of full names) and reports XCT001 once for every pair
	/// sharing a name. The error fails the build; the map is still emitted so the log shows XCT001, not CS1061.
	/// </summary>
	private static List<ServiceTypeInfo> SelectCacheTypes(ServiceTypeInfo[] all, SourceProductionContext context)
	{
		var selected = new List<ServiceTypeInfo>();

		foreach (IGrouping<string, ServiceTypeInfo> group in all
			.Where(static t => t.Kind == ServiceKind.CacheType)
			.GroupBy(static t => t.Name, StringComparer.Ordinal))
		{
			ServiceTypeInfo[] members = [.. group];
			selected.Add(members[0]);

			for (int i = 0; i < members.Length; i++)
			{
				for (int j = i + 1; j < members.Length; j++)
				{
					context.ReportDiagnostic(Diagnostic.Create(
						_duplicateCacheName,
						Location.None,
						group.Key,
						members[i].FullyQualifiedName,
						members[j].FullyQualifiedName));
				}
			}
		}

		return selected;
	}

	private static string EmitCacheTypes(List<ServiceTypeInfo> cacheTypes)
	{
		var sb = new StringBuilder();

		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the cache types discovered at compile time.</summary>
internal static class GeneratedCacheTypeExtensions
{
    /// <summary>Registers a singleton <c>ICacheTypeResolver</c> mapping every discovered cache type name to its type.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXCacheTypesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);

        var types = new global::System.Collections.Generic.Dictionary<string, global::System.Type>(global::System.StringComparer.Ordinal)
        {

""");
		foreach (ServiceTypeInfo cacheType in cacheTypes)
		{
			sb.Append("            [")
				.Append(SymbolDisplay.FormatLiteral(cacheType.Name, quote: true))
				.Append("] = typeof(")
				.Append(cacheType.FullyQualifiedName)
				.AppendLine("),");
		}

		sb.Append("""
        };

        services.AddSingleton<global::System.ICacheTypeResolver>(new global::System.CacheTypeResolver(types));
        return services;
    }
}

""");
		return sb.ToString();
	}

	/// <summary>The contract types of the compilation; null when the defining assembly is not referenced.</summary>
```

21.7 — `System.Generators/ServiceRegistrationGenerator.cs`: In the `KnownTypes` constructor, resolve the three cache contracts.

Find:
```csharp
			UseService = compilation.GetTypeByMetadataName(UseServiceMetadataName);
```

Replace with:
```csharp
			UseService = compilation.GetTypeByMetadataName(UseServiceMetadataName);
			CacheTypeAttribute = compilation.GetTypeByMetadataName(CacheTypeAttributeMetadataName);
			Event = compilation.GetTypeByMetadataName(EventMetadataName);
			EventNameAttribute = compilation.GetTypeByMetadataName(EventNameAttributeMetadataName);
```

21.8 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the three `KnownTypes` properties after `UseService`.

Find:
```csharp
		public INamedTypeSymbol? UseService { get; }
```

Replace with:
```csharp
		public INamedTypeSymbol? UseService { get; }

		public INamedTypeSymbol? CacheTypeAttribute { get; }

		public INamedTypeSymbol? Event { get; }

		public INamedTypeSymbol? EventNameAttribute { get; }
```

21.9 — `System.Generators/ServiceRegistrationGenerator.cs`: Add the enum member.

Find:
```csharp
		AddService,
		UseService
	}
```

Replace with:
```csharp
		AddService,
		UseService,
		CacheType
	}
```

21.10 — `System.Generators/ServiceRegistrationGenerator.cs`: Replace the `ServiceTypeInfo` summary so it documents what `Name` holds.

Find:
```csharp
	/// <summary>One discovered type. Strings only, so the model compares by value and holds no symbol alive.</summary>
```

Replace with:
```csharp
	/// <summary>
	/// One discovered type. <see cref="Name"/> is the cache name for <see cref="ServiceKind.CacheType"/>, the simple
	/// type name otherwise. Strings only, so the model compares by value and holds no symbol alive.
	/// </summary>
```

Append these rows to `System.Generators/AnalyzerReleases.Unshipped.md` after the `XSR001` row. The table then ends with XDQ001–XDQ003, XSR001, XCT001 and XCT002:
```markdown
XCT001 | Usage | Error | Duplicate cache type name
XCT002 | Usage | Error | Cache type name is empty
```

- [ ] **Step 4: Run tests to verify they pass**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"` then `dotnet build System.Generators/System.Generators.csproj -c Release` then `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release`.
Expected: 12 `ServiceRegistrationGeneratorTests` PASS; build `0 Warning(s)`; all generator tests pass.

- [ ] **Step 5: Commit**
```bash
git add System.Generators/ServiceRegistrationGenerator.cs System.Generators/AnalyzerReleases.Unshipped.md System.Generators.Tests/ServiceRegistrationGeneratorTests.cs
git commit -m "$(cat <<'EOF'
Generate the cache type resolver registration

AddXCacheTypesGenerated builds the CacheTypeResolver name map from [CacheType] types and
IEvent implementations at compile time, replacing CacheTypeResolver.RegisterAssemblies.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Task 22: ServiceRegistrationGenerator — referenced assemblies and README

**Files:**
- Modify: `System.Generators/ServiceRegistrationGenerator.cs` (3 edits below)
- Modify: `System.Generators/README.md:19,73,77`
- Modify: `System.Generators/System.Generators.csproj:24,28`
- Test: `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs` (1 edit below)

**Interfaces:**
- Consumes: Task 21 generator and test file.
- Produces: discovery also covers every referenced assembly whose name starts with `Xpandables.` or whose modules reference such an assembly. Only types accessible from the consuming compilation are kept (`Compilation.IsSymbolAccessibleWithin`). XSR001 for a referenced type uses `Location.None`. README section "Service Registration (Xpandables.Net)".

- [ ] **Step 1: Write the failing test**

Apply these find/replace edits to the test file. Each "Find" text occurs exactly once.

22.4 — `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`: Insert the two tests immediately before the `CountOccurrences` helper.

Find:
```csharp
	private static int CountOccurrences(
```

Replace with:
```csharp
	[Fact]
	public void Public_Types_Of_Xpandables_Dependent_References_Should_Be_Discovered()
	{
		// The contracts live in an assembly named like the real one; the plugin qualifies by referencing it.
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [ServiceStubs, CacheStubs]);

		const string pluginSource = """
			using System;
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace Plugin;

			public sealed class PublicModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			internal sealed class InternalModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			public sealed class NeedsArgument(int value) : IAddService
			{
				public int Value => value;
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			[CacheType("plugin.order")]
			public sealed class PluginOrder { }

			[CacheType]
			internal sealed class HiddenOrder { }
			""";

		// The plugin runs the generator as well. Its generated classes are internal, so they neither clash with the
		// application's (CS0436) nor make the application's extension calls ambiguous (CS0121).
		(_, Compilation plugin) = Run(CreateCompilation("Plugin", [pluginSource], contracts.ToMetadataReference()));

		const string appSource = """
			using System.Composition;
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class AppModule : IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}

			public static class Startup
			{
				public static IServiceCollection Configure(IServiceCollection services) =>
					services.AddXServicesGenerated().AddXCacheTypesGenerated();
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", [appSource], contracts.ToMetadataReference(), plugin.ToMetadataReference()));

		string registration = GetSource(result, RegistrationHint);
		Assert.Contains("new global::App.AppModule()).AddServices(services);", registration, StringComparison.Ordinal);
		Assert.Contains("new global::Plugin.PublicModule()).AddServices(services);", registration, StringComparison.Ordinal);
		Assert.DoesNotContain("InternalModule", registration, StringComparison.Ordinal);
		Assert.DoesNotContain("NeedsArgument", registration, StringComparison.Ordinal);

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XSR001");
		Assert.Contains("global::Plugin.NeedsArgument", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Equal(Location.None, diagnostic.Location);

		string cacheTypes = GetSource(result, CacheTypesHint);
		Assert.Contains("[\"plugin.order\"] = typeof(global::Plugin.PluginOrder),", cacheTypes, StringComparison.Ordinal);
		Assert.DoesNotContain("HiddenOrder", cacheTypes, StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	[Fact]
	public void References_Unrelated_To_Xpandables_Should_Not_Be_Walked()
	{
		// Same contracts, but neither assembly name nor references carry the "Xpandables." prefix.
		CSharpCompilation contracts = CreateCompilation("Contracts", [ServiceStubs]);

		const string otherSource = """
			using Microsoft.Extensions.Configuration;
			using Microsoft.Extensions.DependencyInjection;

			namespace Other;

			public sealed class OtherModule : System.Composition.IAddService
			{
				public void AddServices(IServiceCollection services) { }
				public void AddServices(IServiceCollection services, IConfiguration configuration) { }
			}
			""";

		CSharpCompilation other = CreateCompilation("Other", [otherSource], contracts.ToMetadataReference());

		(GeneratorDriverRunResult result, Compilation output) = Run(
			CreateCompilation("App", ["namespace App;"], contracts.ToMetadataReference(), other.ToMetadataReference()));

		Assert.DoesNotContain("OtherModule", GetSource(result, RegistrationHint), StringComparison.Ordinal);
		AssertCompiles(result, output);
	}

	// Review Focus 3: a cache name reused across the plugin and the application is XCT001, not a silent overwrite.
	[Fact]
	public void Cache_Name_Shared_Between_Reference_And_Application_Should_Report_XCT001()
	{
		CSharpCompilation contracts = CreateCompilation("Xpandables.Net", [ServiceStubs, CacheStubs]);

		const string pluginSource = """
			using System;

			namespace Plugin;

			[CacheType("order")]
			public sealed class PluginOrder { }
			""";

		(_, Compilation plugin) = Run(CreateCompilation("Plugin", [pluginSource], contracts.ToMetadataReference()));

		const string appSource = """
			using System;

			namespace App;

			[CacheType("order")]
			public sealed class AppOrder { }
			""";

		(GeneratorDriverRunResult result, _) = Run(
			CreateCompilation("App", [appSource], contracts.ToMetadataReference(), plugin.ToMetadataReference()));

		Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "XCT001");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		string message = diagnostic.GetMessage();
		Assert.Contains("global::App.AppOrder", message, StringComparison.Ordinal);
		Assert.Contains("global::Plugin.PluginOrder", message, StringComparison.Ordinal);
		Assert.Contains("order", message, StringComparison.Ordinal);
	}

	private static int CountOccurrences(
```
 The test builds three compilations: `Xpandables.Net` holds the stubs;
`Plugin` references it, has public and internal implementers and runs the generator itself; `App` references both.

- [ ] **Step 2: Run test to verify it fails**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"`
Expected: FAIL. `Public_Types_Of_Xpandables_Dependent_References_Should_Be_Discovered` fails on `Assert.Contains("new global::Plugin.PublicModule()...")`. `References_Unrelated_To_Xpandables_Should_Not_Be_Walked` already passes.

- [ ] **Step 3: Implement**

Apply these find/replace edits to the generator. Each "Find" text occurs exactly once.

22.1 — `System.Generators/ServiceRegistrationGenerator.cs`: In `Initialize`, update the incrementality comment (the output step now also walks references).

Find:
```csharp
		// Combined with the whole Compilation, as HandlerSourceGenerator does: the output step needs it to look up
		// the contract types, so it re-runs on every compilation change; the per-declaration transform above stays
		// cached and the emitted text only changes when the discovered model does.
```

Replace with:
```csharp
		// Combined with the whole Compilation, as HandlerSourceGenerator does: the output step needs it to look up
		// the contract types and to walk the referenced assemblies, so it re-runs on every compilation change; the
		// per-declaration transform above stays cached and the emitted text only changes when the model does.
```

22.2 — `System.Generators/ServiceRegistrationGenerator.cs`: In `Execute`, walk the referenced assemblies right after collecting the declared types.

Find:
```csharp
			diagnostics.AddRange(discovery.Diagnostics);
		}
```

Replace with:
```csharp
			diagnostics.AddRange(discovery.Diagnostics);
		}

		DiscoverReferenced(compilation, known, types, diagnostics, context.CancellationToken);
```

22.3 — `System.Generators/ServiceRegistrationGenerator.cs`: Insert the discovery methods immediately before `EmitRegistration`.

Find:
```csharp
	private static string EmitRegistration(ServiceTypeInfo[] all)
```

Replace with:
```csharp
	/// <summary>
	/// Walks the referenced assemblies that are, or reference, an Xpandables assembly: no other reference can
	/// implement the contracts. Only types accessible from the compilation are kept; the others could not be
	/// instantiated by the generated code. Their XSR001 warnings have no source location.
	/// </summary>
	private static void DiscoverReferenced(
		Compilation compilation,
		KnownTypes known,
		List<ServiceTypeInfo> types,
		List<Diagnostic> diagnostics,
		CancellationToken cancellationToken)
	{
		foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (IsXpandables(assembly.Name)
				|| assembly.Modules.Any(static m => m.ReferencedAssemblies.Any(static r => IsXpandables(r.Name))))
			{
				DiscoverNamespace(assembly.GlobalNamespace, compilation, known, types, diagnostics);
			}
		}
	}

	private static bool IsXpandables(string assemblyName) =>
		assemblyName.StartsWith("Xpandables.", StringComparison.Ordinal);

	private static void DiscoverNamespace(
		INamespaceSymbol ns,
		Compilation compilation,
		KnownTypes known,
		List<ServiceTypeInfo> types,
		List<Diagnostic> diagnostics)
	{
		foreach (INamespaceSymbol child in ns.GetNamespaceMembers())
		{
			DiscoverNamespace(child, compilation, known, types, diagnostics);
		}

		foreach (INamedTypeSymbol type in ns.GetTypeMembers())
		{
			DiscoverType(type, compilation, known, types, diagnostics);
		}
	}

	private static void DiscoverType(
		INamedTypeSymbol type,
		Compilation compilation,
		KnownTypes known,
		List<ServiceTypeInfo> types,
		List<Diagnostic> diagnostics)
	{
		// An inaccessible type hides its nested types too: prune the whole branch.
		if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
		{
			return;
		}

		Classify(type, known, compilation, Location.None, types, diagnostics);

		foreach (INamedTypeSymbol nested in type.GetTypeMembers())
		{
			DiscoverType(nested, compilation, known, types, diagnostics);
		}
	}

	private static string EmitRegistration(ServiceTypeInfo[] all)
```

Documentation and package metadata:

- `System.Generators/README.md`: Add an overview bullet after the `DataQueryArgsGenerator` bullet (line 19).

Find:
```markdown
it never reflects on one.
```

Replace with:
```markdown
it never reflects on one.
- **ServiceRegistrationGenerator** replaces the reflection-based discovery of Xpandables.Net and Xpandables.AspNetCore.Net: from the `IAddService`, `IUseService`, `[CacheType]` and `IEvent` types it finds, it emits `AddXServicesGenerated()`, `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` and `AddXCacheTypesGenerated()`.
```

- `System.Generators/README.md`: Insert the new section above `## 📦 Package Contents` (line 73), followed by a separator.

Find:
```markdown
## 📦 Package Contents
```

Replace with:
````markdown
## 🧩 Service Registration (Xpandables.Net)

`ServiceRegistrationGenerator` replaces the reflection-based discovery of Xpandables.Net and Xpandables.AspNetCore.Net with code generated at compile time, so service modules and cache types register under trimming and Native AOT. The generator is not embedded in the Xpandables.Net package: add it to the project that calls the generated methods.

```xml
<ItemGroup>
  <PackageReference Include="Xpandables.Generators" Version="10.1.0" PrivateAssets="all" />
</ItemGroup>
```

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services
    .AddXServicesGenerated(builder.Configuration)
    .AddXCacheTypesGenerated();

var app = builder.Build();
await app.UseXServicesGeneratedAsync();
```

### Generated methods

A file is emitted only when its contract type is referenced by the project. The generated classes are `internal`: every assembly running the generator gets its own copy, and the copies of referenced assemblies never collide with it.

| Method | Class (namespace) | Emitted when | Behaviour |
|--------|-------------------|--------------|-----------|
| `AddXServicesGenerated(this IServiceCollection, IConfiguration)` and `AddXServicesGenerated(this IServiceCollection)` | `GeneratedServiceRegistrationExtensions` (`Microsoft.Extensions.DependencyInjection`) | `System.Composition.IAddService` is referenced | Calls `AddServices(services, configuration)` / `AddServices(services)` on a new instance of every discovered `IAddService` |
| `UseXServicesGenerated(this WebApplication)` and `UseXServicesGeneratedAsync(this WebApplication, CancellationToken)` | `GeneratedApplicationServiceExtensions` (`Microsoft.AspNetCore.Builder`) | `Microsoft.AspNetCore.Builder.IUseService` (Xpandables.AspNetCore.Net) is referenced | Calls `UseServices` / awaits `UseServicesAsync` on a new instance of every discovered `IUseService`, in ascending `Order`; equal orders keep the full-name order |
| `AddXCacheTypesGenerated(this IServiceCollection)` | `GeneratedCacheTypeExtensions` (`Microsoft.Extensions.DependencyInjection`) | `System.CacheTypeAttribute` is referenced | Registers a singleton `ICacheTypeResolver` built with `new CacheTypeResolver(map)`, mapping every cache name to its type |

### What is discovered

- Types declared in the project, and the public types of referenced assemblies that are named `Xpandables.*` or reference an `Xpandables.*` assembly (plugins).
- Only concrete, non-generic types the project can access: abstract, static and open generic types, private nested types and the `internal` types of other assemblies are ignored.
- `IAddService` and `IUseService` implementations need an accessible parameterless constructor.
- Cache types are the `[CacheType]` types and the concrete `System.Events.IEvent` implementations. The name is the `[CacheType("name")]` argument, else the `[EventName("name")]` argument, else the simple type name.

```csharp
[CacheType("orders.summary")]
public sealed record OrderSummary(string Id, decimal Total);          // "orders.summary"

[CacheType]
public sealed record CustomerView(string Id);                          // "CustomerView"

[EventName("Ordering.OrderPlaced.v1")]
public sealed record OrderPlaced : EventBase;                          // "Ordering.OrderPlaced.v1"
```

### Diagnostics

| ID | Severity | Meaning |
|----|----------|---------|
| `XSR001` | Warning | An `IAddService` or `IUseService` implementation has no accessible parameterless constructor; it is not registered. For a type of a referenced assembly the warning has no source location. |
| `XCT001` | Error | Two cache types share a name. The message names both types and the name; it is reported once per pair. |
| `XCT002` | Error | A `[CacheType]` or `[EventName]` name is empty or whitespace. |

---

## 📦 Package Contents
````

- `System.Generators/README.md`: Add the generator to the package contents table, after the `HandlerSourceGenerator` row (line 77).

Find:
```markdown
| `System.Handlers` | `HandlerSourceGenerator` (IIncrementalGenerator) |
```

Replace with:
```markdown
| `System.Handlers` | `HandlerSourceGenerator` (IIncrementalGenerator) |
| `System.Composition` | `ServiceRegistrationGenerator` (IIncrementalGenerator) |
```

- `System.Generators/System.Generators.csproj`: Mention the new generator in the package description (line 24).

Find:
```xml
AOT-safe handler registration and mediator dispatch for Xpandables.Handlers, and compiled-query argument types for Xpandables.Data.</Description>
```

Replace with:
```xml
AOT-safe handler registration and mediator dispatch for Xpandables.Handlers, compiled-query argument types for Xpandables.Data, and service and cache-type registration for Xpandables.Net.</Description>
```

- `System.Generators/System.Generators.csproj`: Add package tags (line 28).

Find:
```xml
IPipelineBehavior, DataQuery</PackageTags>
```

Replace with:
```xml
IPipelineBehavior, DataQuery, IAddService, IUseService, CacheType</PackageTags>
```

- [ ] **Step 4: Run tests to verify they pass**
Run: `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release --filter "FullyQualifiedName~ServiceRegistrationGeneratorTests"` then `dotnet build System.Generators/System.Generators.csproj -c Release` then `dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release`.
Expected: 14 `ServiceRegistrationGeneratorTests` PASS; build `0 Warning(s)`; all generator tests pass.

- [ ] **Step 5: Commit**
```bash
git add System.Generators/ServiceRegistrationGenerator.cs System.Generators/README.md System.Generators/System.Generators.csproj System.Generators.Tests/ServiceRegistrationGeneratorTests.cs
git commit -m "$(cat <<'EOF'
Discover services and cache types in referenced assemblies

Plugins that reference an Xpandables assembly contribute their public IAddService,
IUseService and cache types to the generated registration, as the old assembly scan did.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Notes for the plan assembler

- **Deliberate deviation: the generated classes are `internal static`, not `public static`.** Consider a plugin
  library that also runs Xpandables.Generators, for example for handlers or its own cache types. With public classes it
  gets a public `Microsoft.Extensions.DependencyInjection.GeneratedServiceRegistrationExtensions`, and an application
  referencing it fails to compile. This was verified: with public classes, the Task 22 test fails with CS0121 "The call
  is ambiguous between ... [App] and ... [Plugin]". Internal classes keep every caller in the same assembly working
  (application code, the DoD AOT probe). The method names and signatures are unchanged.
- **Registration body:** `((global::System.Composition.IAddService)new global::X()).AddServices(services, configuration);` instead of `new global::X().AddServices(...)`, so explicit interface implementations compile (covered by `AuditModule` in the Task 19 test).
- **Cache map:** built in a local `var types = new Dictionary<string, Type>(StringComparer.Ordinal) { [...] = typeof(...), }` and then passed to `new global::System.CacheTypeResolver(types)`. The names are escaped with `SymbolDisplay.FormatLiteral`.
- **Name precedence:** the `[CacheType]` name wins if given, else `[EventName]`, else `type.Name`. `[CacheType(null)]` counts as "not given". XCT002 covers an explicit empty or whitespace name from either attribute.
- **XCT001:** reported once per pair (3 types sharing a name give 3 diagnostics), with `Location.None`. The model is string-only and the duplicate check runs on the aggregate; the message names both fully-qualified types and the name. The map keeps the first type by ordinal full name, so the output stays valid C# and the build log shows XCT001 instead of CS1061.
- **Incrementality:** `CreateSyntaxProvider` (class/record/struct with a base list or attributes) → string-only `ServiceTypeInfo` records plus `Diagnostic`s, as DataQueryArgsGenerator stores them, then `Combine(CompilationProvider)` like HandlerSourceGenerator. The comment in `Initialize` states the trade-off: the output step re-runs on every compilation change, because walking references needs the compilation. `Discovery` holds `ImmutableArray`s, which compare by reference. That is acceptable because the Combine already defeats output caching. If generator cost ever matters, add an EquatableArray.
- **Reference filter:** uses `IModuleSymbol.ReferencedAssemblies` (identity names) instead of `ReferencedAssemblySymbols`. It carries the same information and needs no symbol binding. Built-in implementers in Xpandables assemblies today are only abstract (`AddService`, `UseService`, `AddServiceExport`, `UseServiceExport`), so none are registered. Any concrete public `IEvent` or `[CacheType]` type shipped in an Xpandables assembly is registered automatically, which matches the old `RegisterAssemblies` scan.
- **Structs:** accepted for all three families (TypeKind Class or Struct). A struct without a declared parameterless constructor counts as constructible.
- **XSR001 on referenced types:** a public plugin type without a parameterless constructor produces a location-less warning. A consumer with TreatWarningsAsErrors fails on it; that is the intended spec behaviour, and it can be suppressed with `<NoWarn>XSR001</NoWarn>`.
- **Test references risk:** the tests reference `typeof(IServiceCollection).Assembly` and `typeof(IConfiguration).Assembly`, which today reach the test project transitively through System.Handlers → System.Net (`Microsoft.Extensions.Configuration`, `Microsoft.Extensions.DependencyInjection`). `IAddService` needs `IConfiguration`, so System.Net keeps them. If a later lot drops `Microsoft.Extensions.Configuration` from System.Net and CS0246 appears on `IConfiguration` in the tests, add `<PackageReference Include="Microsoft.Extensions.Configuration.Abstractions" Version="10.0.11" />` to `System.Generators.Tests/System.Generators.Tests.csproj`.
- **Not in this lot:** the System.Net README install note (spec 3.1 "Distribution"), the version bump of System.Generators to 10.1.0 (DoD 5), and the CHANGELOG/MIGRATION entries for the generator. The README snippet here already says `Version="10.1.0"`. The pending-adjustments rows for AspNetCore.Net (`UseXServiceExports*` → `UseXServicesGenerated*`) and System.Events (`AddXEventTypes` → `AddXCacheTypesGenerated`) belong to the lots that remove those APIs.
- **Names later lots must use:**
  - Generator: `System.Composition.ServiceRegistrationGenerator` (Xpandables.Generators).
  - `Microsoft.Extensions.DependencyInjection.GeneratedServiceRegistrationExtensions.AddXServicesGenerated(this IServiceCollection, IConfiguration)` and `.AddXServicesGenerated(this IServiceCollection)`.
  - `Microsoft.AspNetCore.Builder.GeneratedApplicationServiceExtensions.UseXServicesGenerated(this WebApplication)` and `.UseXServicesGeneratedAsync(this WebApplication, CancellationToken cancellationToken = default)`.
  - `Microsoft.Extensions.DependencyInjection.GeneratedCacheTypeExtensions.AddXCacheTypesGenerated(this IServiceCollection)`.
  - Hints: `Services.Registration.g.cs`, `Services.Pipeline.g.cs`, `Services.CacheTypes.g.cs`.
  - Diagnostics: XSR001 (Warning), XCT001 (Error), XCT002 (Error), category Usage.
  - Metadata names consumed: `System.Composition.IAddService`, `Microsoft.AspNetCore.Builder.IUseService`, `System.CacheTypeAttribute`, `System.ICacheTypeResolver`, `System.CacheTypeResolver`, `System.Events.IEvent`, `System.Events.EventNameAttribute`. If Task 17/18 changes any of them, the constants at the top of the generator must change too.
## Lot 4 — Deduplication and performance

Behaviour-preserving unless a step says otherwise. Every task assumes Lots 1-3 are applied. Line numbers quoted
below are those of the file on `review/system-net` at commit `f691edd1`; earlier lots shift them by a few
lines, so every edit is also anchored on the member name / exact text to find.

---

### Task 23: Results — deduplicate Merge, equality, typed With* and problem-details parsing

**Files:**
- Modify: `System.Net/Results/Result.cs:165-200` (`Merge(Result other)`), `:285-295` (`Equals(object?)`),
  `:406-421` (`Result<TValue>.GetHashCode`), `:648-712` (typed `WithError`/`WithErrors`/`WithException`),
  `:714` and `:796` (`#pragma warning disable/restore CS8604`)
- Modify: `System.Net/Results/ResultExtensions.cs:28-29` (class opening), `:98-139` (`ToResult(this Exception, ...)`),
  `:393-449` (`GetExtensions`), `:481-536` (`GetErrors`)
- Test: `System.Net.Tests/ResultTests.cs`, `System.Net.Tests/ResultExtensionsTests.cs`

**Interfaces:**
- Consumes: `ElementCollection` (post-Lot-3 sealed class) members `Add(ElementEntry)`, `TryGetEntry(string, out ElementEntry?)`,
  `ContainsKey(string)`, `Count`, collection expression `[]`; `MergeStrategy.Concat`.
- Produces: none (no public signature changes).

- [ ] **Step 1: Add guard tests (they pin behaviour the refactor must keep)**

Append inside `public sealed class ResultTests` in `System.Net.Tests/ResultTests.cs` (tabs), just before the class's
closing `}`:
```csharp
	[Fact]
	public void Merge_WithoutStrategy_MatchesConcatStrategy()
	{
		Result left = Result.Failure()
			.WithError("shared", "e1").WithError("left", "l1")
			.WithHeader("h", "v1").WithExtension("x", "a");
		Result right = Result.Failure(HttpStatusCode.Conflict)
			.WithTitle("t").WithError("shared", "e2")
			.WithHeader("h", "v2").WithExtension("x", "b").WithExtension("y", "c");

		Result merged = left.Merge(right);

		Assert.Equal(left.Merge(right, MergeStrategy.Concat), merged);
		Assert.True(merged.Errors.TryGetEntry("shared", out ElementEntry? shared));
		Assert.Equal(new[] { "e1", "e2" }, shared.Values.ToArray());
		Assert.True(merged.Headers.TryGetEntry("h", out ElementEntry? header));
		Assert.Equal(new[] { "v1", "v2" }, header.Values.ToArray());
		Assert.Equal(2, merged.Extensions.Count);
		Assert.Equal("t", merged.Title);
		Assert.Equal(HttpStatusCode.BadRequest, merged.StatusCode);
	}

	[Fact]
	public void GetHashCode_EqualTypedResults_ReturnSameHash()
	{
		Result<string> first = Result.Success("value").WithError("k", "v");
		Result<string> second = Result.Success("value").WithError("k", "v");

		Assert.Equal(first, second);
		Assert.Equal(first.GetHashCode(), second.GetHashCode());
	}
```

Append inside `public sealed class ResultExtensionsTests` in `System.Net.Tests/ResultExtensionsTests.cs` (4 spaces),
just before the class's closing `}`:
```csharp
    [Fact]
    public void ToResult_String_ProblemDetails_ParsesErrorsAndExtensionsOfEveryKind()
    {
        const string json = """
            {"title":"T","status":409,"detail":"D","traceId":"abc","count":3,"flag":true,"nested":{"a":1},
             "tags":["x",2,""],"blank":" ","nothing":null,
             "errors":{"name":["required","",5],"age":"too young","bad":7,"  ":"ignored"}}
            """;

        Result result = json.ToResult();

        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal(5, result.Extensions.Count);
        Assert.Equal("abc", ValuesOf(result.Extensions, "traceId"));
        Assert.Equal("3", ValuesOf(result.Extensions, "count"));
        Assert.Equal("true", ValuesOf(result.Extensions, "flag"));
        Assert.Equal("""{"a":1}""", ValuesOf(result.Extensions, "nested"));
        Assert.Equal("x|2", ValuesOf(result.Extensions, "tags"));
        Assert.Equal(2, result.Errors.Count);
        Assert.Equal("required", ValuesOf(result.Errors, "name"));
        Assert.Equal("too young", ValuesOf(result.Errors, "age"));
    }

    private static string ValuesOf(ElementCollection collection, string key) =>
        collection.TryGetEntry(key, out ElementEntry? entry)
            ? string.Join("|", entry.Values.ToArray())
            : "<missing>";
```

- [ ] **Step 2: Run the tests on the current code (baseline)**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ResultTests|FullyQualifiedName~ResultExtensionsTests|FullyQualifiedName~ResultMethodsTests"`
Expected: PASS (all, including the 3 new tests — they describe today's behaviour).

- [ ] **Step 3: Refactor**

3a. `System.Net/Results/Result.cs` — `Merge(Result other)` (lines 173-200). Semantics verified identical: the old body
called `WithErrors`/`WithHeaders`/`WithExtensions`, which all end in `ElementCollection.Add(entry)` per entry; the
`Concat` branch of `MergeCollection` also calls `Add(entry)` for every entry (duplicate or not). Title/Detail/Location/
Value/Exception handling is textually identical in both overloads. Keep the XML doc comment above it and replace the
method (signature line through its closing `}`) with:
```csharp
	public Result Merge(Result other) => Merge(other, MergeStrategy.Concat);
```

3b. Same file — `public override bool Equals(object? obj)` (lines 286-295). Replace the whole expression-bodied member with:
```csharp
	public override bool Equals(object? obj) => Equals(obj as Result);
```

3c. Same file — `Result<TValue>.GetHashCode()` (lines 407-421, the `unchecked { ... * 397 ... }` body). Keep the
`/// <summary>Serves as the default hash function.</summary>` line and replace the method with (8 arguments = the
`HashCode.Combine` maximum; it must stay an override because it hashes the typed `Value`, which is what
`Equals(Result<TValue>)` compares):
```csharp
	public override int GetHashCode() =>
		HashCode.Combine(StatusCode, Title, Detail, Location, Errors, Headers, Extensions, Value);
```

3d. Same file — the four typed overloads in `ResultExtensions` (lines 648-712). Keep each `/// <summary>` block and
replace the four method bodies so the file reads:
```csharp
	/// <summary>
	/// Adds an error entry with the specified key and error message to the failure result and returns a typed result.
	/// </summary>
	public static Result<TValue> WithError<TValue>(this Result<TValue> @this, string key, string error)
	{
		WithError((Result)@this, key, error);
		return @this;
	}

	/// <summary>
	/// Adds an error to the failure result and returns a typed result.
	/// </summary>
	public static Result<TValue> WithError<TValue>(this Result<TValue> @this, ElementEntry error)
	{
		WithError((Result)@this, error);
		return @this;
	}

	/// <summary>
	/// Adds the specified collection of errors to the current failure result and returns a typed result.
	/// </summary>
	public static Result<TValue> WithErrors<TValue>(this Result<TValue> @this, ElementCollection errors)
	{
		WithErrors((Result)@this, errors);
		return @this;
	}

	/// <summary>
	/// Creates a Result instance with the specified exception attached and returns a typed result.
	/// </summary>
	public static Result<TValue> WithException<TValue>(this Result<TValue> @this, Exception exception)
	{
		WithException((Result)@this, exception);
		return @this;
	}
```
The `(Result)` cast is required: without it overload resolution picks the generic overload again (infinite recursion).
Null checks are unchanged: the untyped overloads throw `ArgumentNullException` with the same parameter names.

3e. Same file — delete line 714 `#pragma warning disable CS8604 // Result<TValue>.Value may be null by design (AllowNull)`
and line 796 `#pragma warning restore CS8604`. No `!` is needed anywhere: `[MemberNotNullWhen(true, nameof(Value))]`
on `Result<TValue>.IsSuccess` covers all six call sites (`Match`, `Switch`, `Map`, `Bind`, and both uses in
`SelectMany`, including the one inside the lambda). Verified: the Release build reports 0 warnings without the pragma.

3f. `System.Net/Results/ResultExtensions.cs` — right after the class opening (line 28
`public static partial class ResultExtensions` / line 29 `{`), insert:
```csharp
	private static readonly bool s_isDevelopment =
		(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
			?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
			?? "Development") == "Development";

	private static readonly HashSet<string> s_problemDetailsFields = new(StringComparer.OrdinalIgnoreCase)
	{
		"type", "title", "status", "detail", "instance", "errors"
	};

```

3g. Same file — `ToResult(this Exception exception, HttpStatusCode? statusCode = null, string? reason = default)`:
delete the local (lines 105-107, including the blank line after it):
```csharp
		bool isDevelopment = (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
			?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development") == "Development";
```
and in the final `return` of the same method change `.WithTitle(isDevelopment ? reason ?? exception.Message : statusCode.Value.Title)`
to `.WithTitle(s_isDevelopment ? reason ?? exception.Message : statusCode.Value.Title)`. The environment is now read
once per process (documented intent; nothing in the repo changes the variable at run time).

3h. Same file — replace the whole `private static ElementCollection GetExtensions(JsonElement root)` method (lines
393-449, whatever Lot 3 changed inside it) with:
```csharp
	private static ElementCollection GetExtensions(JsonElement root) =>
		ReadEntries(root, s_problemDetailsFields, includeNonStringValues: true);
```

3i. Same file — replace the whole `private static ElementCollection GetErrors(JsonElement root)` method (lines 481-536,
whatever Lot 3 changed inside it) with the method below plus the new shared helper:
```csharp
	private static ElementCollection GetErrors(JsonElement root) =>
		JsonPayloadParser.TryGetPropertyIgnoreCase(root, "errors", out JsonElement errorsElement)
			&& errorsElement.ValueKind == JsonValueKind.Object
			? ReadEntries(errorsElement, excludedNames: null, includeNonStringValues: false)
			: [];

	/// <summary>
	/// Reads the properties of a JSON object into an <see cref="ElementCollection"/>. String values and arrays are
	/// kept; blank names and blank values are skipped. When <paramref name="includeNonStringValues"/> is
	/// <see langword="true"/>, numbers, booleans and objects (and non-string array items) are kept as raw JSON text;
	/// otherwise they are skipped.
	/// </summary>
	private static ElementCollection ReadEntries(
		JsonElement element,
		HashSet<string>? excludedNames,
		bool includeNonStringValues)
	{
		ElementCollection entries = [];
		foreach (JsonProperty property in element.EnumerateObject())
		{
			if (string.IsNullOrWhiteSpace(property.Name) || excludedNames?.Contains(property.Name) == true)
			{
				continue;
			}

			JsonElement value = property.Value;
			switch (value.ValueKind)
			{
				case JsonValueKind.String:
				{
					string? text = value.GetString();
					if (!string.IsNullOrWhiteSpace(text))
					{
						entries.Add(new ElementEntry(property.Name, text));
					}

					break;
				}
				case JsonValueKind.Array:
				{
					List<string> values = [];
					foreach (JsonElement item in value.EnumerateArray())
					{
						string? itemText = item.ValueKind == JsonValueKind.String
							? item.GetString()
							: includeNonStringValues ? item.GetRawText() : null;
						if (!string.IsNullOrWhiteSpace(itemText))
						{
							values.Add(itemText);
						}
					}

					if (values.Count > 0)
					{
						entries.Add(new ElementEntry(property.Name, values.ToArray()));
					}

					break;
				}
				case JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Object
					when includeNonStringValues:
					entries.Add(new ElementEntry(property.Name, value.GetRawText()));
					break;
			}
		}

		return entries;
	}
```
Equivalence: extensions keep strings, raw numbers/booleans/objects and arrays (string items as text, other items raw,
blanks dropped); errors keep strings and string-only array items; both skip blank names and blank values, as before.
Building the `ElementCollection` directly replaces `List<ElementEntry>` + `ElementCollection.With(entries)`, which added
each entry through `Add` anyway.

- [ ] **Step 4: Run tests and build**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ResultTests|FullyQualifiedName~ResultExtensionsTests|FullyQualifiedName~ResultMethodsTests"`
then `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
then `dotnet build System.Net/System.Net.csproj -c Release`
Expected: PASS; build `0 Warning(s)`, `0 Error(s)`.

- [ ] **Step 5: Document breaking change** — not applicable (no public API change).

- [ ] **Step 6: Commit**
```bash
git add System.Net/Results/Result.cs System.Net/Results/ResultExtensions.cs System.Net.Tests/ResultTests.cs System.Net.Tests/ResultExtensionsTests.cs
git commit -m "$(cat <<'EOF'
Deduplicate Result merge, equality and problem-details parsing

Merge(other) and the typed With* overloads delegate to their untyped twins, the CS8604
pragma goes (MemberNotNullWhen covers it), and errors/extensions share one JSON reader.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 24: Optionals — enumerator, JSON type-info cache, comparer contract, explicit unwrap, static factory

**Files:**
- Rename: `System.Net/Optionals/OptionalComparer.cs` → `System.Net/Optionals/Optional.Comparison.cs` (`git mv`)
- Modify: `System.Net/Optionals/Optional.Comparison.cs:46-51` (`CompareTo(object?, IComparer)`)
- Modify: `System.Net/Optionals/Optional.cs:95-99` (`GetEnumerator`)
- Modify: `System.Net/Optionals/OptionalJsonSerialization.cs:29-69` (`OptionalJsonConverter<T>`)
- Modify: `System.Net/Optionals/OptionalOperators.cs:33-41, 51-59, 69-77, 87-95, 115`
- Modify: `System.Net/Optionals/OptionalFactory.cs:27`
- Modify: `BREAKING-CHANGES.md`
- Test: `System.Net.Tests/OptionalTests.cs`

**Interfaces:**
- Consumes: `Optional.Some<T>(T)`, `Optional.Empty<T>()`, Lot 1's `Optional<T>` (`Value` / `GetValueOrDefault` test
  `_hasValue`, and `Optional.Some<string?>(null)` is EMPTY — a null payload means empty, Task 3).
- Produces: `public static class Optional` (was `readonly record struct`); `public static explicit operator T(Optional<T>)`
  (was implicit); operators `<, <=, >, >=` taking `(Optional<T>, T)` removed; `IStructuralComparable.CompareTo(object?, IComparer)`
  throws `ArgumentNullException` for a null comparer.

- [ ] **Step 1: Write the tests**

Create `System.Net.Tests/OptionalTests.cs` (UTF-8 with BOM, CRLF, tabs). If Lot 1 already created this file, keep its
content: add the missing `using` lines below to its top and paste the nine test methods into its existing
`OptionalTests` class.
```csharp
using System.Collections;
using System.Optionals;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace System.Net.Tests;

public sealed class OptionalTests
{
	[Fact]
	public void GetEnumerator_Some_YieldsTheValueOnce()
	{
		Assert.Equal(new[] { 42 }, Optional.Some(42).ToArray());
	}

	[Fact]
	public void GetEnumerator_SomeNull_YieldsNothing()
	{
		Assert.Empty(Optional.Some<string?>(null));
	}

	[Fact]
	public void GetEnumerator_Empty_YieldsNothing()
	{
		Assert.Empty(Optional.Empty<int>());
	}

	[Fact]
	public void StructuralCompareTo_UsesTheSuppliedComparer()
	{
		IStructuralComparable one = Optional.Some(1);
		IComparer descending = Comparer<int>.Create(static (x, y) => y.CompareTo(x));

		Assert.True(one.CompareTo(Optional.Some(2), descending) > 0);
		Assert.True(one.CompareTo(2, descending) > 0);
		Assert.Equal(-1, ((IStructuralComparable)Optional.Empty<int>()).CompareTo(Optional.Some(2), descending));
		Assert.Equal(1, one.CompareTo(Optional.Empty<int>(), descending));
		Assert.Equal(0, ((IStructuralComparable)Optional.Empty<int>()).CompareTo(Optional.Empty<int>(), descending));
	}

	[Fact]
	public void StructuralCompareTo_NullComparer_Throws()
	{
		IStructuralComparable one = Optional.Some(1);

		Assert.Throws<ArgumentNullException>(() => one.CompareTo(Optional.Some(2), null!));
	}

	[Fact]
	public void ExplicitConversion_Some_ReturnsTheValue()
	{
		Optional<int> optional = Optional.Some(5);

		Assert.Equal(5, (int)optional);
	}

	[Fact]
	public void Comparison_WithRawValue_StillCompilesThroughOptionalConversion()
	{
		Optional<int> optional = Optional.Some(5);

		Assert.True(optional < 6);
		Assert.True(optional >= 5);
		Assert.False(Optional.Empty<int>() > 0);
	}

	[Fact]
	public void Json_RoundTripsTwiceWithTheSameOptions()
	{
		JsonSerializerOptions options = new()
		{
			Converters = { new OptionalJsonConverterFactory() },
			TypeInfoResolver = OptionalJsonContext.Default
		};

		for (int i = 0; i < 2; i++)
		{
			Assert.Equal("42", JsonSerializer.Serialize(Optional.Some(42), options));
			Assert.Equal(42, JsonSerializer.Deserialize<Optional<int>>("42", options).Value);
			Assert.True(JsonSerializer.Deserialize<Optional<int>>("null", options).IsEmpty);
		}
	}

	[Fact]
	public void Json_SharedConverterInstance_UsesTheOptionsOfEachCall()
	{
		OptionalJsonConverter<int> converter = new();
		JsonSerializerOptions plain = new()
		{
			Converters = { converter },
			TypeInfoResolver = new DefaultJsonTypeInfoResolver()
		};
		JsonSerializerOptions quoted = new()
		{
			Converters = { converter },
			TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
			NumberHandling = JsonNumberHandling.WriteAsString
		};

		Assert.Equal("5", JsonSerializer.Serialize(Optional.Some(5), plain));
		Assert.Equal("\"5\"", JsonSerializer.Serialize(Optional.Some(5), quoted));
	}
}
```

- [ ] **Step 2: Run tests to verify the contract tests fail**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~System.Net.Tests.OptionalTests"`
Expected: FAIL — exactly `StructuralCompareTo_UsesTheSuppliedComparer` (the comparer is ignored, `Comparer<int>.Default`
is used) and `StructuralCompareTo_NullComparer_Throws` (no exception). All other `OptionalTests` pass (Task 3 created this file; counts depend on the merge) (the JSON tests pin behaviour the
cache must keep; `Comparison_WithRawValue_...` proves removing the `(Optional<T>, T)` operators stays source compatible).

- [ ] **Step 3: Implement**

3a. Rename the comparison file:
```bash
git mv System.Net/Optionals/OptionalComparer.cs System.Net/Optionals/Optional.Comparison.cs
```

3b. `System.Net/Optionals/Optional.Comparison.cs` (4-space indentation) — replace the member at lines 45-51:
```csharp
    /// <inheritdoc/>
    public readonly int CompareTo(object? other, IComparer comparer) =>
        other is Optional<T> optional
            ? CompareTo(optional)
            : other is T value
                ? CompareTo(value)
                : -1;
```
with (empty-ordering rules unchanged; the supplied comparer now compares the two values):
```csharp
    /// <inheritdoc/>
    public readonly int CompareTo(object? other, IComparer comparer)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        return other switch
        {
            Optional<T> optional => IsEmpty && optional.IsEmpty
                ? 0
                : IsEmpty
                    ? -1
                    : optional.IsEmpty
                        ? 1
                        : comparer.Compare(Value, optional.Value),
            T value => IsNotEmpty ? comparer.Compare(Value, value) : -1,
            _ => -1
        };
    }
```

3c. `System.Net/Optionals/Optional.cs` — replace `GetEnumerator` (lines 95-99):
```csharp
	/// <inheritdoc/>
	public readonly IEnumerator<T> GetEnumerator() =>
		HasValue
			? new List<T> { Value }.GetEnumerator()
			: Enumerable.Empty<T>().GetEnumerator();
```
with (no `List<T>`, no boxed `List<T>.Enumerator`; reads the fields directly; `Some(null)` is empty since Task 3, so it yields nothing):
```csharp
	/// <inheritdoc/>
	public readonly IEnumerator<T> GetEnumerator()
	{
		if (_hasValue)
		{
			yield return _value!;
		}
	}
```
Leave `readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();` unchanged.

3d. `System.Net/Optionals/OptionalJsonSerialization.cs` (4-space indentation) — replace the whole
`OptionalJsonConverter<T>` class (lines 29-69, from `public sealed class OptionalJsonConverter<T>` to its closing `}`)
with the code below. Converter instances created by `OptionalJsonConverterFactory.CreateConverter` are cached by
System.Text.Json per options instance, but a hand-made `OptionalJsonConverter<T>` can be added to several options,
so the cache is re-resolved when the options differ (`JsonTypeInfo.Options`). The race on `_typeInfo` is benign
(reference writes are atomic, both writers store an equivalent value).
```csharp
public sealed class OptionalJsonConverter<T> : JsonConverter<Optional<T>>
{
    private JsonTypeInfo<T>? _typeInfo;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override Optional<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        ArgumentNullException.ThrowIfNull(options);

        if (reader.TokenType == JsonTokenType.Null)
        {
            return Optional.Empty<T>();
        }

        T? valueT = JsonSerializer.Deserialize(ref reader, GetTypeInfo(options));

        return valueT is not null ? Optional.Some(valueT) : Optional.Empty<T>();
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(options);

        if (value.IsEmpty)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Value, GetTypeInfo(options));
    }

    // The JsonTypeInfo belongs to one options instance. A converter created by the factory is cached per
    // options, but a converter instance added to Converters by hand can be shared, so the cache is keyed
    // on the options it came from.
    private JsonTypeInfo<T> GetTypeInfo(JsonSerializerOptions options)
    {
        JsonTypeInfo<T>? typeInfo = _typeInfo;
        if (typeInfo is null || !ReferenceEquals(typeInfo.Options, options))
        {
            typeInfo = (JsonTypeInfo<T>?)options.GetTypeInfo(typeof(T))
                ?? throw new JsonException($"No type info found for type {typeof(T)}.");
            _typeInfo = typeInfo;
        }

        return typeInfo;
    }
}
```
Keep the XML doc comment above the class and everything after it (`OptionalJsonContext`) unchanged.

3e. `System.Net/Optionals/OptionalOperators.cs` (4-space indentation):
- Delete the four `(Optional<T> left, T right)` operators together with their `/// <summary>...</returns>` doc blocks and
  the blank line that follows each: lines 33-41 (`operator <`), 51-59 (`operator <=`), 69-77 (`operator >`),
  87-95 (`operator >=`). The four `(Optional<T> left, Optional<T> right)` operators stay.
- Replace the last member (line 115)
  ```csharp
      public static implicit operator T(Optional<T> optional) => optional.Value;
  ```
  with
  ```csharp
      public static explicit operator T(Optional<T> optional) => optional.Value;
  ```
  and change its doc `/// Converts an optional to its value.` to
  `/// Converts an optional to its value. Throws <see cref="InvalidOperationException"/> when the optional is empty.`
  The class-level `[SuppressMessage("Usage", "CA2225:...")]` already covers the named-alternate rule.

3f. `System.Net/Optionals/OptionalFactory.cs` — line 27:
```csharp
public readonly record struct Optional
```
becomes
```csharp
public static class Optional
```
(nothing in the repository instantiates, defaults or compares `Optional`; the two members are already `static`).

- [ ] **Step 4: Run tests and build**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~System.Net.Tests.OptionalTests"`
then `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
then `dotnet build System.Net/System.Net.csproj -c Release`
Expected: PASS (all `OptionalTests`, including Task 3's); build `0 Warning(s)`, `0 Error(s)`. No System.Net code relied on the implicit
unwrap, the `(Optional<T>, T)` operators or on `Optional` being a struct (verified while writing this plan).

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md`, at the end of the `## 10.1.0` section (immediately before the line `## 10.0.15`):
````markdown
### `Optional<T>` no longer converts implicitly to `T`

| Before | After |
|---|---|
| `int value = optional;` | `int value = (int)optional;` or `optional.Value` |

**Why.** The conversion reads `Value`, which throws `InvalidOperationException` when the optional is empty. An implicit
conversion must not throw: hidden in an assignment or an argument, it turned an empty optional into an exception with
no visible call site.

**Migration.** Add an explicit cast where the value is known to be present, or use `Value`, `GetValueOrDefault(...)` or
an `IsNotEmpty` check.

### `Optional` is a static class

| Before | After |
|---|---|
| `public readonly record struct Optional` | `public static class Optional` |

**Why.** The type only carries the factories `Optional.Some<T>(value)` and `Optional.Empty<T>()`. As a record struct it
could be instantiated (`new Optional()`, `default(Optional)`) and compared, which meant nothing.

**Migration.** Calls to `Optional.Some(...)` and `Optional.Empty<T>()` are unchanged. Remove any `new Optional()`,
`default(Optional)` or variable typed `Optional`.

### Comparison operators between `Optional<T>` and `T` removed

| Before | After |
|---|---|
| `operator <(Optional<T>, T)`, `<=`, `>`, `>=` | removed; the `(Optional<T>, Optional<T>)` operators, `IComparable<Optional<T>>` and `IComparable<T>` remain |

**Why.** They duplicated the `(Optional<T>, Optional<T>)` operators: through the implicit `T` → `Optional<T>`
conversion, `optional < 5` binds to those with the same result (`CompareTo(T)` and `CompareTo(Optional<T>)` agree for
every value, `null` included).

**Migration.** Recompile; source code is unaffected. Only binaries compiled against the removed operators must be
rebuilt. `optional.CompareTo(value)` is still available.

### `Optional<T>` honours the comparer passed to `IStructuralComparable.CompareTo`

| Before | After |
|---|---|
| `comparer` ignored, values compared with `Comparer<T>.Default`; `null` comparer accepted | values compared with `comparer`; `null` comparer throws `ArgumentNullException` |

**Why.** `IStructuralComparable.CompareTo(object, IComparer)` exists to let the caller choose the comparison; ignoring
the argument broke that contract. Empty-ordering is unchanged (empty sorts before any value).

**Migration.** Pass the comparer you mean; `Comparer<T>.Default` reproduces the previous ordering.
````
`docs/superpowers/pending-adjustments.md`: no row. The only other project using `System.Optionals` is AotProbe
(`AotProbe/Program.cs:377-405`), which uses `Optional.Some`, `Optional.Empty<int>()` and `.Value` only; a Release build of
`Xpandables.Net.slnx` and `AotProbe` against this change compiled with 0 errors.

- [ ] **Step 6: Commit**
```bash
git add System.Net/Optionals/Optional.Comparison.cs System.Net/Optionals/Optional.cs System.Net/Optionals/OptionalJsonSerialization.cs System.Net/Optionals/OptionalOperators.cs System.Net/Optionals/OptionalFactory.cs System.Net.Tests/OptionalTests.cs BREAKING-CHANGES.md
git commit -m "$(cat <<'EOF'
Tighten Optional conversions, comparisons and JSON converter

Unwrapping becomes explicit, Optional is a static factory, the duplicate T operators go,
structural comparison honours its comparer, and the converter caches its JsonTypeInfo.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```
(`git mv` already staged the rename; `git add` of the new path records the edit.)

---

### Task 25: Collections/JSON — ElementEntry reader, single-enumeration dictionaries, no implicit string

**Files:**
- Modify: `System.Net/Collections/ElementEntryJsonSerialization.cs:79-107` (`ElementEntryJsonConverter.Read` loop body)
- Modify: `System.Net/Collections/ElementCollectionExtensions.cs:55-66, 77-88` (`ToDictionaryObject`, `ToDictionaryString`)
- Modify: `System.Net/Collections/ElementEntry.cs:66-75` (`implicit operator string`)
- Modify: `BREAKING-CHANGES.md`
- Test: `System.Net.Tests/ElementEntryJsonConverterTests.cs` (new), `System.Net.Tests/ElementCollectionExtensionsTests.cs` (new)

Lot 3 rewrote `ElementCollection` and `ElementCollectionJsonSerialization.cs`; this task touches neither. The three
files above are not changed by Lots 1-3.

**Interfaces:**
- Consumes: `ElementEntry(string key, StringValues values)`, `ElementEntryJsonConverterFactory`, `ElementEntryContext.Default`,
  extension members `ToDictionaryObject()` / `ToDictionaryString()` on `IEnumerable<ElementEntry>`.
- Produces: `ElementEntry` without `implicit operator string` (use `ToString()`).

- [ ] **Step 1: Write the tests**

Create `System.Net.Tests/ElementEntryJsonConverterTests.cs` (UTF-8 with BOM, CRLF, tabs):
```csharp
using System.Collections;
using System.Text.Json;

namespace System.Net.Tests;

public sealed class ElementEntryJsonConverterTests
{
	private static readonly JsonSerializerOptions Options = new()
	{
		Converters = { new ElementEntryJsonConverterFactory() },
		TypeInfoResolver = ElementEntryContext.Default
	};

	[Theory]
	[InlineData("""{"key":"k","values":["a","b"]}""")]
	[InlineData("""{"Key":"k","Values":["a","b"]}""")]
	[InlineData("""{"KEY":"k","VALUES":["a","b"]}""")]
	[InlineData("""{"kEy":"k","vAlUeS":["a","b"]}""")]
	public void Read_MatchesPropertyNamesWhateverTheCasing(string json)
	{
		ElementEntry entry = JsonSerializer.Deserialize<ElementEntry>(json, Options)!;

		Assert.Equal("k", entry.Key);
		Assert.Equal(new[] { "a", "b" }, entry.Values.ToArray());
	}

	[Theory]
	[InlineData("""{"Values":"v","KEY":"k"}""")]
	[InlineData("""{"values":"v","key":"k"}""")]
	public void Read_SingleStringValue_WhateverTheCasingAndOrder(string json)
	{
		ElementEntry entry = JsonSerializer.Deserialize<ElementEntry>(json, Options)!;

		Assert.Equal("k", entry.Key);
		Assert.Equal("v", entry.Values.ToString());
	}

	[Fact]
	public void Read_SkipsUnknownPropertiesWithNestedValues()
	{
		const string json = """{"meta":{"key":"wrong","values":"wrong"},"key":"k","values":["v",["x"]]}""";

		ElementEntry entry = JsonSerializer.Deserialize<ElementEntry>(json, Options)!;

		Assert.Equal("k", entry.Key);
		Assert.Equal(new[] { "v" }, entry.Values.ToArray());
	}
}
```

Create `System.Net.Tests/ElementCollectionExtensionsTests.cs` (UTF-8 with BOM, CRLF, tabs):
```csharp
using System.Collections;

namespace System.Net.Tests;

public sealed class ElementCollectionExtensionsTests
{
	[Fact]
	public void ToDictionaryString_EnumeratesTheSourceOnce()
	{
		CountingEntries source = new(new ElementEntry("a", new[] { "1", "2" }), new ElementEntry("b", "3"));

		IDictionary<string, string> dictionary = source.ToDictionaryString();

		Assert.Equal(1, source.Enumerations);
		Assert.Equal("1 2", dictionary["a"]);
		Assert.Equal("3", dictionary["b"]);
	}

	[Fact]
	public void ToDictionaryObject_EnumeratesTheSourceOnce()
	{
		CountingEntries source = new(new ElementEntry("a", new[] { "1", "2" }));

		IDictionary<string, object?> dictionary = source.ToDictionaryObject();

		Assert.Equal(1, source.Enumerations);
		Assert.Equal("1 2", dictionary["a"]);
	}

	[Fact]
	public void ToDictionary_EmptySource_ReturnsEmptyDictionaries()
	{
		Assert.Empty(new CountingEntries().ToDictionaryString());
		Assert.Empty(new CountingEntries().ToDictionaryObject());
	}

	private sealed class CountingEntries(params ElementEntry[] entries) : IEnumerable<ElementEntry>
	{
		public int Enumerations { get; private set; }

		public IEnumerator<ElementEntry> GetEnumerator()
		{
			Enumerations++;
			return ((IEnumerable<ElementEntry>)entries).GetEnumerator();
		}

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
```

- [ ] **Step 2: Run tests to verify they fail**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ElementEntryJsonConverterTests|FullyQualifiedName~ElementCollectionExtensionsTests"`
Expected: FAIL — exactly 3: `ToDictionaryString_EnumeratesTheSourceOnce` and `ToDictionaryObject_EnumeratesTheSourceOnce`
(`Enumerations` is 2: `Any()` then `ToDictionary`), and `Read_SkipsUnknownPropertiesWithNestedValues` (the reader walks
into `"meta"`, takes its `key`, stops at its `}` and System.Text.Json throws "read too much or not enough"). The 7 casing
tests pass already (they pin behaviour).

- [ ] **Step 3: Implement**

3a. `System.Net/Collections/ElementEntryJsonSerialization.cs` — in `ElementEntryJsonConverter.Read`, replace the
`switch (propertyName?.ToUpperInvariant()) { ... }` statement (lines 79-107, from the `switch` line to its closing `}`)
with the block below. The two lines above it (`string? propertyName = reader.GetString();` and `reader.Read();`) stay.
Besides dropping the upper-case string allocation, unknown properties and unexpected value shapes are now stepped over
with `reader.Skip()`, so nested objects/arrays can no longer be mistaken for the entry's own tokens.
```csharp
				if (string.Equals(propertyName, "key", StringComparison.OrdinalIgnoreCase))
				{
					key = reader.GetString();
				}
				else if (string.Equals(propertyName, "values", StringComparison.OrdinalIgnoreCase)
					&& reader.TokenType == JsonTokenType.StartArray)
				{
					var valuesList = new List<string>();
					while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
					{
						if (reader.TokenType == JsonTokenType.String)
						{
							string? value = reader.GetString();
							if (value is not null)
							{
								valuesList.Add(value);
							}
						}
						else
						{
							reader.Skip();
						}
					}
					values = new StringValues([.. valuesList]);
				}
				else if (string.Equals(propertyName, "values", StringComparison.OrdinalIgnoreCase)
					&& reader.TokenType == JsonTokenType.String)
				{
					string? singleValue = reader.GetString();
					values = singleValue is not null ? new StringValues(singleValue) : StringValues.Empty;
				}
				else
				{
					// Unknown property, or a value of an unexpected shape: step over it whole so that a
					// nested object or array cannot be mistaken for this entry's own tokens.
					reader.Skip();
				}
```
The resulting `Read` method is:
```csharp
	/// <inheritdoc/>
	public override ElementEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			throw new JsonException("ElementEntry must be a JSON object.");
		}

		string? key = null;
		StringValues values = default;

		while (reader.Read())
		{
			if (reader.TokenType == JsonTokenType.EndObject)
			{
				break;
			}

			if (reader.TokenType == JsonTokenType.PropertyName)
			{
				string? propertyName = reader.GetString();
				reader.Read();

				if (string.Equals(propertyName, "key", StringComparison.OrdinalIgnoreCase))
				{
					key = reader.GetString();
				}
				else if (string.Equals(propertyName, "values", StringComparison.OrdinalIgnoreCase)
					&& reader.TokenType == JsonTokenType.StartArray)
				{
					var valuesList = new List<string>();
					while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
					{
						if (reader.TokenType == JsonTokenType.String)
						{
							string? value = reader.GetString();
							if (value is not null)
							{
								valuesList.Add(value);
							}
						}
						else
						{
							reader.Skip();
						}
					}
					values = new StringValues([.. valuesList]);
				}
				else if (string.Equals(propertyName, "values", StringComparison.OrdinalIgnoreCase)
					&& reader.TokenType == JsonTokenType.String)
				{
					string? singleValue = reader.GetString();
					values = singleValue is not null ? new StringValues(singleValue) : StringValues.Empty;
				}
				else
				{
					// Unknown property, or a value of an unexpected shape: step over it whole so that a
					// nested object or array cannot be mistaken for this entry's own tokens.
					reader.Skip();
				}
			}
		}

		if (string.IsNullOrEmpty(key))
		{
			throw new JsonException("ElementEntry requires a non-null key.");
		}

		return new ElementEntry(key, values);
	}
```

3b. `System.Net/Collections/ElementCollectionExtensions.cs` (4-space indentation) — keep both XML doc blocks; replace
`ToDictionaryObject` (lines 55-66) with:
```csharp
        public IDictionary<string, object?> ToDictionaryObject() =>
            source.ToDictionary(
                static entry => entry.Key,
                static entry => (object?)entry.Values.StringJoin(" "));
```
and `ToDictionaryString` (lines 77-88) with:
```csharp
        public IDictionary<string, string> ToDictionaryString() =>
            source.ToDictionary(
                static entry => entry.Key,
                static entry => entry.Values.StringJoin(" "));
```
`Enumerable.ToDictionary` on an empty source returns an empty `Dictionary<,>`, so the `Any()` pre-check was redundant; a
`null` source still throws `ArgumentNullException` (from `ToDictionary` instead of `Any`).

3c. `System.Net/Collections/ElementEntry.cs` — delete lines 66-75 (the doc block and the operator, plus the blank line
before it), i.e.:
```csharp

	/// <summary>
	/// Implicitly converts an <see cref="ElementEntry"/> to a <see cref="string"/>.
	/// </summary>
	/// <param name="entry">The ElementEntry to convert.</param>
	public static implicit operator string(ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		return entry.ToString();
	}
```
so the record ends with `public override string ToString() => $"{Key}: {Values}";` followed by `}`. No System.Net or
System.Net.Tests code used the conversion (verified: both build with it removed).

- [ ] **Step 4: Run tests and build**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~ElementEntryJsonConverterTests|FullyQualifiedName~ElementCollectionExtensionsTests"`
then `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
then `dotnet build System.Net/System.Net.csproj -c Release`
Expected: PASS (10/10 for the two new classes); build `0 Warning(s)`, `0 Error(s)`.

- [ ] **Step 5: Document breaking change**

Append to `BREAKING-CHANGES.md`, at the end of the `## 10.1.0` section (immediately before the line `## 10.0.15`):
````markdown
### `ElementEntry` no longer converts implicitly to `string`

| Before | After |
|---|---|
| `string text = entry;` | `string text = entry.ToString();` (or `$"{entry}"`) |
| `string value = collection["X"]!;` (silently produced `"X: value"`) | `string? value = collection["X"]?.Values;` |

**Why.** The conversion returned the display text `"key: v1,v2"`, not the value. An assignment that looks like reading
a value compiled into formatting the whole entry; a lossy, surprising conversion has to be spelled out.

**Migration.** Call `ToString()` where the `"key: values"` text was wanted; read `entry.Values` (a `StringValues`,
convertible to `string`) where the value was wanted.
````
`docs/superpowers/pending-adjustments.md`: no row. `ElementEntry` is used outside System.Net only in
`AspNetCore.Net/Http/ResultExtensions.cs:172`, `AspNetCore.Net/Http/ResultHeaderWriter.cs:61`,
`System.Rests/RequestBuilders/RestHeaderComposer.cs:69` and `AspNetCore.Net.Tests/ResultExtensionsTests.cs:70`, all
through `.Key` / `.Values`; a Release build of `Xpandables.Net.slnx` against this change compiled with 0 errors.

- [ ] **Step 6: Commit**
```bash
git add System.Net/Collections/ElementEntryJsonSerialization.cs System.Net/Collections/ElementCollectionExtensions.cs System.Net/Collections/ElementEntry.cs System.Net.Tests/ElementEntryJsonConverterTests.cs System.Net.Tests/ElementCollectionExtensionsTests.cs BREAKING-CHANGES.md
git commit -m "$(cat <<'EOF'
Streamline ElementEntry JSON reading and dictionary conversions

Property names match case-insensitively without upper-casing, unknown members are skipped
whole, ToDictionary* enumerate once, and the lossy implicit string conversion is removed.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 26: Context and crypto — one AsyncLocal restore scope, no StructLayout, one-shot AES

**Files:**
- Create: `System.Net/AsyncLocalScope.cs`
- Modify: `System.Net/RequestScopeAccessor.cs:56-76`
- Modify: `System.Net/CorrelationContextScopeExtensions.cs:50-89`
- Modify: `System.Net/AsyncLocalCorrelationContextAccessor.cs:36-37, 47-64`
- Modify: `System.Net/CorrelationContext.cs:17-18, 29`
- Modify: `System.Net/TextCryptography.cs:133-256` (`EncryptInternal`, `DecryptInternal`)
- Test: `System.Net.Tests/AsyncLocalScopeTests.cs` (new), `System.Net.Tests/TextCryptographyTests.cs`

**Interfaces:**
- Consumes: Lot 1's `TextCryptography` (PBKDF2 iterations 600 000, `AreEqual` with `CryptographicOperations.FixedTimeEquals`).
- Produces: `internal sealed class AsyncLocalScope<T>(AsyncLocal<T> slot, T previous) : IDisposable` with
  `internal static AsyncLocalScope<T> Begin(AsyncLocal<T> slot, T value)`;
  `internal static IDisposable AsyncLocalCorrelationContextAccessor.EnterScope(CorrelationContext context)`.
  Removed (internal only): `AsyncLocalCorrelationContextAccessor.SetCurrent`, `.ClearCurrent`, both private `RestoreScope` classes.

- [ ] **Step 1: Write the guard tests and capture the cipher text**

1a. Create `System.Net.Tests/AsyncLocalScopeTests.cs` (UTF-8 with BOM, CRLF, tabs):
```csharp
namespace System.Net.Tests;

public sealed class AsyncLocalScopeTests
{
	[Fact]
	public void RequestScopeAccessor_NestedScopes_RestoreThePreviousProvider()
	{
		StubServiceProvider outer = new();
		StubServiceProvider inner = new();

		using (RequestScopeAccessor.BeginScope(outer))
		{
			using (RequestScopeAccessor.BeginScope(inner))
			{
				Assert.Same(inner, RequestScopeAccessor.Current);
			}

			Assert.Same(outer, RequestScopeAccessor.Current);
		}

		Assert.Null(RequestScopeAccessor.Current);
	}

	[Fact]
	public void RequestScopeAccessor_SecondDispose_DoesNotClobberALaterScope()
	{
		StubServiceProvider first = new();
		StubServiceProvider later = new();

		IDisposable scope = RequestScopeAccessor.BeginScope(first);
		scope.Dispose();
		using (RequestScopeAccessor.BeginScope(later))
		{
			scope.Dispose();

			Assert.Same(later, RequestScopeAccessor.Current);
		}
	}

	[Fact]
	public void CorrelationScope_NestedScopes_RestoreThePreviousContextThenDefault()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		CorrelationContext outer = new() { CorrelationId = "outer" };
		CorrelationContext inner = new() { CorrelationId = "inner", CausationId = "outer" };

		using (accessor.BeginScope(outer))
		{
			using (accessor.BeginScope(inner))
			{
				Assert.Equal(inner, accessor.Current);
			}

			Assert.Equal(outer, accessor.Current);
		}

		Assert.Equal(default, accessor.Current);
	}

	[Fact]
	public void CorrelationScope_SecondDispose_DoesNotClobberALaterScope()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		CorrelationContext later = new() { CorrelationId = "later" };

		IDisposable scope = accessor.BeginScope(new CorrelationContext { CorrelationId = "first" });
		scope.Dispose();
		using (accessor.BeginScope(later))
		{
			scope.Dispose();

			Assert.Equal(later, accessor.Current);
		}
	}

	[Fact]
	public void CorrelationScope_OtherAccessor_Throws()
	{
		ICorrelationContextAccessor accessor = new StubCorrelationContextAccessor();

		Assert.Throws<InvalidOperationException>(() => accessor.BeginScope(default));
	}

	private sealed class StubServiceProvider : IServiceProvider
	{
		public object? GetService(Type serviceType) => null;
	}

	private sealed class StubCorrelationContextAccessor : ICorrelationContextAccessor
	{
		public CorrelationContext Current => default;
	}
}
```

1b. Append inside `public sealed class TextCryptographyTests` in `System.Net.Tests/TextCryptographyTests.cs`
(namespace `System.Tests`, 4-space indentation), just before the class's closing `}`. The placeholders `CAPTURE` and
the `Assert.Fail` line are temporary (see 1c):
```csharp
    [Theory]
    [InlineData("", "CAPTURE")]
    [InlineData("0123456789abcdef", "CAPTURE")]
    [InlineData("The quick brown fox jumps over the lazy dog é€", "CAPTURE")]
    public void Encrypt_FixedKeyAndSalt_ProducesTheKnownCipherText(string plainText, string expectedCipherText)
    {
        // 32 bytes 0x00..0x1F, base64-encoded: a fixed salt makes the output deterministic.
        const string salt = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

        EncryptedValue encrypted = TextCryptography.Encrypt(plainText, "fixed-key", salt);

        Assert.Fail(encrypted.Value);
        Assert.Equal(expectedCipherText, encrypted.Value);
        Assert.Equal(plainText, TextCryptography.Decrypt(encrypted));
    }
```
The three inputs cover an empty plaintext (one full padding block), an exact 16-byte block (an extra padding block) and a
multi-block UTF-8 string with non-ASCII characters.

1c. Capture the current (Lot-1, `CryptoStream`) output — do this BEFORE touching `TextCryptography.cs`:
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~Encrypt_FixedKeyAndSalt_ProducesTheKnownCipherText"`
Expected: 3 failures. For each one the console prints
```
  Failed System.Tests.TextCryptographyTests.Encrypt_FixedKeyAndSalt_ProducesTheKnownCipherText(plainText: "<input>", expectedCipherText: "CAPTURE") [...]
  Error Message:
   <base64 cipher text>
```
`Assert.Fail` prints the value in full (do not capture from an `Assert.Equal` failure: xUnit truncates long strings
with `···`). Replace each `"CAPTURE"` with the base64 printed under the failure whose `plainText:` matches that
`InlineData` row, then delete the line `        Assert.Fail(encrypted.Value);`.
Cross-check: with Lot 1 having changed only the iteration count to 600 000, the three values are
`""` → `AKtzOZEKFLTcR7W2EOVpPw==`, `"0123456789abcdef"` → `yymPV3jtgJwzKvBWg4DsB7LCs01igxT0lQZRL3lm6KM=`,
the fox sentence → `fZDxEEI8FaRAoEqKrovvGgZw5FL7y+gkMe5kXZJXoOwS6KW9xO/IGxJxEnBOAm/1KaMCqtqHLbZ6yBuOpPLkTw==`.
If your captured values differ, keep YOUR captured values (they are the reference) and mention the difference in the
commit body.

- [ ] **Step 2: Run the guard tests on the current code**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~AsyncLocalScopeTests|FullyQualifiedName~System.Tests.TextCryptographyTests"`
Expected: PASS (all; they describe today's behaviour, including double-dispose being a no-op).

- [ ] **Step 3: Implement**

3a. Create `System.Net/AsyncLocalScope.cs` (UTF-8 with BOM, CRLF, tabs). Its first 16 lines are the license header
copied verbatim from `System.Net/Disposable.cs` lines 1-16, then:
```csharp
namespace System;

/// <summary>
/// Restores an <see cref="AsyncLocal{T}"/> slot to the value it held before a scope began.
/// </summary>
/// <remarks>Disposing more than once has no further effect, so a late second dispose cannot clobber a value set
/// by a later scope.</remarks>
/// <typeparam name="T">The type of the value held by the slot.</typeparam>
/// <param name="slot">The async-local slot to restore.</param>
/// <param name="previous">The value to put back into <paramref name="slot"/> on dispose.</param>
internal sealed class AsyncLocalScope<T>(AsyncLocal<T> slot, T previous) : IDisposable
{
	private bool _disposed;

	/// <summary>
	/// Sets <paramref name="slot"/> to <paramref name="value"/> and returns a scope that restores the value the slot
	/// held before.
	/// </summary>
	/// <param name="slot">The async-local slot to set.</param>
	/// <param name="value">The value to hold for the duration of the scope.</param>
	/// <returns>The scope to dispose when the value no longer applies.</returns>
	internal static AsyncLocalScope<T> Begin(AsyncLocal<T> slot, T value)
	{
		AsyncLocalScope<T> scope = new(slot, slot.Value!);
		slot.Value = value;
		return scope;
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		slot.Value = previous;
	}
}
```
(`slot.Value!`: `AsyncLocal<T>.Value` is `[MaybeNull]`; both call sites instantiate `T` with a nullable type. Without
the `!` the build fails with CS8604. The plain `bool` flag keeps the existing, non-interlocked double-dispose semantics.)

3b. `System.Net/RequestScopeAccessor.cs` — replace lines 56-76 (from `IServiceProvider? prior = s_provider.Value;` to
the end of the file, which removes the private `RestoreScope` class) so `BeginScope` and the file end read:
```csharp
	public static IDisposable BeginScope(IServiceProvider provider)
	{
		ArgumentNullException.ThrowIfNull(provider);

		return AsyncLocalScope<IServiceProvider?>.Begin(s_provider, provider);
	}
}
```

3c. `System.Net/AsyncLocalCorrelationContextAccessor.cs`:
- delete doc lines 36-37:
  ```csharp
  /// <para>For non-scoped cleanup (e.g., at the end of a background service iteration), call
  /// <see cref="ClearCurrent"/>.</para>
  ```
  (`ClearCurrent` is internal, so no consumer could ever follow that advice; it is removed below.)
- replace `SetCurrent` and `ClearCurrent` with their doc blocks and attributes (lines 47-64) by:
  ```csharp
  	/// <summary>
  	/// Sets the current correlation context for the logical execution flow and returns a scope that restores the
  	/// previous one (or no context at all) when disposed.
  	/// </summary>
  	/// <param name="context">The correlation context to associate with the current flow.</param>
  	/// <returns>The scope to dispose when the context no longer applies.</returns>
  	internal static IDisposable EnterScope(CorrelationContext context) =>
  		AsyncLocalScope<CorrelationContext?>.Begin(s_current, context);
  ```
  The class now ends: `s_current` field, `Current` property, `EnterScope`, `}`.

3d. `System.Net/CorrelationContextScopeExtensions.cs` — replace lines 50-89 (from
`if (accessor is not AsyncLocalCorrelationContextAccessor asyncLocalAccessor)` to the end of the file, which removes the
private `RestoreScope` class) with:
```csharp
			if (accessor is not AsyncLocalCorrelationContextAccessor)
			{
				throw new InvalidOperationException(
					$"'{nameof(accessor)}' must be an '{nameof(AsyncLocalCorrelationContextAccessor)}' to use '{nameof(BeginScope)}'.");
			}

			return AsyncLocalCorrelationContextAccessor.EnterScope(context);
		}
	}
}
```
Restore semantics: the old scope captured `Current` (`s_current.Value ?? default`) and restored "default" by writing
`null`; the new scope captures and restores the raw slot value, which is `null` whenever no context was set. The only
difference is a slot explicitly holding `default(CorrelationContext)` being restored as such instead of as `null`; `Current`
returns `default` in both cases, so nothing observable changes.

3e. `System.Net/CorrelationContext.cs` — delete line 17 `using System.Runtime.InteropServices;` and the blank line 18
after it, and delete line 29 `[StructLayout(LayoutKind.Sequential)]` (sequential is already the C# default for structs;
not a public API change).

3f. `System.Net/TextCryptography.cs` — first check the two `Rfc2898DeriveBytes.Pbkdf2(` calls: the iteration argument
must use the `Pbkdf2Iterations` constant (600 000) introduced by Task 7; `DeriveKeyAndIV` below uses it too — keep its declaration. Then replace everything from the line
`internal static EncryptedValue EncryptInternal(string value, string? key, string? salt)` (line 133) through the closing
`}` of `DecryptInternal` (line 256) — keep the XML doc block above `EncryptInternal` (lines 126-132) and the class's final
`}` — with:
```csharp
	internal static EncryptedValue EncryptInternal(string value, string? key, string? salt)
	{
		key ??= TextGenerator.Generate(12);
		salt ??= GenerateSalt();

		try
		{
			byte[] derivedBytes = DeriveKeyAndIV(key, salt);
			using var aes = Aes.Create();
			aes.Key = derivedBytes[..AesKeyLength];

			byte[] cipherBytes = aes.EncryptCbc(
				Encoding.UTF8.GetBytes(value),
				derivedBytes[AesKeyLength..],
				PaddingMode.PKCS7);

			return new EncryptedValue
			{
				Key = key,
				Value = Convert.ToBase64String(cipherBytes),
				Salt = salt
			};
		}
		catch (Exception exception)
			when (exception is EncoderFallbackException
							or FormatException
							or ObjectDisposedException
							or ArgumentException
							or ArgumentOutOfRangeException
							or NotSupportedException
							or TargetInvocationException)
		{
			throw new InvalidOperationException(
				"Cryptography failed. See inner exception.",
				exception);
		}
	}

	/// <summary>
	/// Decrypts the specified cipher-text value using the provided key and salt.
	/// </summary>
	/// <param name="value">The Base64-encoded cipher-text to decrypt.</param>
	/// <param name="key">The key used during encryption.</param>
	/// <param name="salt">The salt used during encryption.</param>
	/// <returns>The decrypted plain-text string.</returns>
	internal static string DecryptInternal(string value, string key, string salt)
	{
		try
		{
			byte[] cipherBytes = Convert.FromBase64String(value);
			byte[] derivedBytes = DeriveKeyAndIV(key, salt);
			using var aes = Aes.Create();
			aes.Key = derivedBytes[..AesKeyLength];

			byte[] plainBytes = aes.DecryptCbc(
				cipherBytes,
				derivedBytes[AesKeyLength..],
				PaddingMode.PKCS7);

			return Encoding.UTF8.GetString(plainBytes);
		}
		catch (Exception exception)
			when (exception is EncoderFallbackException
							or FormatException
							or ObjectDisposedException
							or ArgumentException
							or ArgumentOutOfRangeException
							or NotSupportedException
							or TargetInvocationException)
		{
			throw new InvalidOperationException(
				"Cryptography failed. See inner exception.",
				exception);
		}
	}

	private const int AesKeyLength = 32; // AES-256
	private const int AesIVLength = 16; // AES block size

	// PBKDF2-SHA256 over SHA256(key) and the salt yields the AES key followed by the CBC IV.
	private static byte[] DeriveKeyAndIV(string key, string salt) =>
		Rfc2898DeriveBytes.Pbkdf2(
			SHA256.HashData(Encoding.UTF8.GetBytes(key)),
			Convert.FromBase64String(salt),
			Pbkdf2Iterations,
			HashAlgorithmName.SHA256,
			AesKeyLength + AesIVLength);
```
Same key derivation (PBKDF2-SHA256 over `SHA256(UTF8(key))`, base64-decoded salt, 48 bytes: 32 key + 16 IV), same CBC
mode and PKCS7 padding, so the output is byte-identical (the Step 1 test proves it). `#pragma warning disable CA5401`
disappears with `CreateEncryptor`. A wrong key still surfaces as `CryptographicException` (padding check), as before.
The `using` directives stay (`System.Reflection` for `TargetInvocationException`, `System.Runtime.InteropServices` for
`EncryptedValue`'s `[StructLayout]`).

- [ ] **Step 4: Run tests and build**
Run: `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release --filter "FullyQualifiedName~AsyncLocalScopeTests|FullyQualifiedName~System.Tests.TextCryptographyTests"`
then `dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release`
then `dotnet build System.Net/System.Net.csproj -c Release`
Expected: PASS (the three `Encrypt_FixedKeyAndSalt_ProducesTheKnownCipherText` cases match the captured values); build
`0 Warning(s)`, `0 Error(s)`.

- [ ] **Step 5: Document breaking change** — not applicable (only internal members change; `BeginScope` signatures and
behaviour are unchanged). `docs/superpowers/pending-adjustments.md`: no row (callers in System.Handlers, System.Events and
AspNetCore.Net use the unchanged public `BeginScope` methods).

- [ ] **Step 6: Commit**
```bash
git add System.Net/AsyncLocalScope.cs System.Net/RequestScopeAccessor.cs System.Net/CorrelationContextScopeExtensions.cs System.Net/AsyncLocalCorrelationContextAccessor.cs System.Net/CorrelationContext.cs System.Net/TextCryptography.cs System.Net.Tests/AsyncLocalScopeTests.cs System.Net.Tests/TextCryptographyTests.cs
git commit -m "$(cat <<'EOF'
Share one AsyncLocal restore scope and use one-shot AES APIs

AsyncLocalScope<T> replaces the two RestoreScope copies; TextCryptography uses
EncryptCbc/DecryptCbc with byte-identical output, pinned by a known-answer test.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

---

### Notes for the plan assembler

Verification done while writing: every code block above was applied to a scratch copy of System.Net +
System.Net.Tests (pre-Lot-1..3 state) and built in Release with 0 warnings; the full System.Net.Tests suite passed
(474 passed, 1 pre-existing skip). The "expected FAIL" lists in each Step 2 were confirmed against the unmodified code.
The Optional and ElementEntry changes were also built against the whole `Xpandables.Net.slnx` plus `AotProbe`: 0 errors,
so Tasks 24-25 produce no pending-adjustment rows.

Spec ambiguities resolved:
- CS8604 pragma: the spec says "targeted `!`". None is needed: `[MemberNotNullWhen(true, nameof(Value))]` on
  `Result<TValue>.IsSuccess` already covers all six call sites, lambda included (removing the pragma builds clean;
  replacing `@this.IsSuccess ? ok(@this.Value) : ...` by `ok(@this.Value)` produces CS8604, which proves the attribute is doing the work).
- `Merge(other)` vs `Merge(other, Concat)`: semantics identical (both end in `ElementCollection.Add` per entry), so it
  delegates; a guard test pins the equivalence.
- `Result<T>.GetHashCode` must stay an override (it hashes the typed `Value`, which `Equals(Result<T>)` compares; the base
  hashes the untyped `_value`, which can differ after `WithValue(object)`). Exactly 8 fields, so `HashCode.Combine` fits.
- `OptionalJsonConverter<T>` cache is keyed on `JsonTypeInfo.Options`, because a public `OptionalJsonConverter<T>` instance
  can be shared by several options objects (a plain per-instance field would serve one options' metadata to another; a test covers it).
- `IStructuralComparable.CompareTo` now throws on a `null` comparer (consistent with `Equals(object, IEqualityComparer)`);
  listed in BREAKING-CHANGES.
- Removing the `(Optional<T>, T)` operators is source compatible (the implicit `T → Optional<T>` conversion routes to the
  `(Optional<T>, Optional<T>)` operators with identical results); documented as binary-only break.
- `AsyncLocalScope<T>` gets an `internal static Begin(slot, value)` factory next to the prescribed primary constructor, so
  the "capture previous, set new" pair is not duplicated in the two callers. `AsyncLocalCorrelationContextAccessor.SetCurrent`
  and `ClearCurrent` (internal, used only by the removed `RestoreScope`) are deleted, together with the remarks paragraph
  that told consumers to call the inaccessible `ClearCurrent`. The new accessor member is named `EnterScope`, not
  `BeginScope`, to avoid shadowing the public extension member inside the assembly.

Beyond the spec (small, flagged): Task 25 makes `ElementEntryJsonConverter.Read` `Skip()` unknown properties and
unexpected value shapes. Previously a nested object under an unknown property was walked token by token: its `key` was
taken and its `}` ended the entry early, making System.Text.Json throw. It is covered by a failing-first test. Drop 3a's
`else { reader.Skip(); }` branches and that test if the assembler wants Lot 4 strictly behaviour-preserving.

Dependencies on earlier lots:
- Task 23 overwrites `GetExtensions`/`GetErrors` whole, so whatever Lot 3 wrote there for `ElementCollection.Empty` is
  replaced; it relies on Lot 3 keeping `TryGetEntry(string, out ElementEntry?)`, `ContainsKey`, `Count`, `Add(ElementEntry)` and `[]`.
- Task 24's `GetEnumerator_SomeNull_YieldsNothing` relies on Lot 1 fix #3 (null payload = empty). Task 24 may find `System.Net.Tests/OptionalTests.cs`
  already created by Lot 1; the step says to merge into it.
- Task 26 relies on Lot 1 having set PBKDF2 iterations to 600 000. If it did not, the known-answer test (captured before the
  refactor) fails after it, which is the intended alarm.

Not covered here (for the docs task): `MIGRATION.md` entries matching the four Task 24 and one Task 25 BREAKING-CHANGES
entries; `CHANGELOG.md` lines for the ElementEntry reader fix and the one-time environment read in `ToResult(Exception)`.
`ResultExtensions.TryParseProblemDetails` still has a bare `catch` with `#pragma warning disable CA1031` (lines 337-367).
The spec's Lot 2 bare-catch item names only `ExceptionExtensions`, so it is left alone here.

Public API produced/changed by Lot 4 (names later lots must use):
- `System.Optionals.Optional` — `public static class` (members `Empty<T>()`, `Some<T>(T)` unchanged).
- `System.Optionals.Optional<T>`: `public static explicit operator T(Optional<T>)`. The `<, <=, >, >=` `(Optional<T>, T)`
  operators are gone.
- File `System.Net/Optionals/Optional.Comparison.cs` (was `OptionalComparer.cs`).
- `System.Collections.ElementEntry`: no `implicit operator string`; use `ToString()` / `Values`.
- Internal: `System.AsyncLocalScope<T>` (`Begin(AsyncLocal<T>, T)`), `AsyncLocalCorrelationContextAccessor.EnterScope(CorrelationContext)`.
## Lot 5 — Documentation and verification

### Task 27: Consolidate documentation

**Files:**
- Modify: `System.Net/README.md`
- Modify: `MIGRATION.md`
- Modify: `CHANGELOG.md` (section `## v10.1.0 - Unreleased` created by Task 0)
- Modify: `BREAKING-CHANGES.md` (section `## 10.1.0`, entries appended by earlier tasks)
- Modify: `docs/superpowers/pending-adjustments.md`
- Modify: `ARCHITECTURE.md`, `RESULT_PATTERN.md`

**Interfaces:**
- Consumes: every public name produced by Tasks 16-22 (`ElementCollection` class, `CacheTypeResolver(IReadOnlyDictionary<string, Type>)`, `CacheTypeAttribute`, `AddXServicesGenerated`, `UseXServicesGenerated`, `AddXCacheTypesGenerated`).
- Produces: none.

- [ ] **Step 1: List what the README still documents but no longer exists**

Run:
```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
for s in ChangeTypeNullable StaticConfiguration MemoryAwareCache WeakCacheEntry MimeTypes StringFormat DateOnlyJsonConverter TimeOnlyJsonConverter QueryableEmpty ConcurrentElementCollection RegisterAssemblies AddXServiceExports IAddServiceExport ExportOptions "ElementCollection.Empty" IsTooManyRequestsOfficial; do grep -n "$s" System.Net/README.md | sed "s/^/$s: /"; done
```
Expected: a list of README lines to rewrite (may be empty for some names).

- [ ] **Step 2: Rewrite those README passages**

For each line found in Step 1, delete the passage or replace it with the new API. The following sections change:
- `## 🔧 Dependency Injection`: replace any `AddXServiceExports` / `AddXServices` sample with the generated registration:

````markdown
### Service discovery (source-generated)

Add the generator package next to Xpandables.Net:

```xml
<PackageReference Include="Xpandables.Generators" Version="10.1.0" PrivateAssets="all" />
```

Every concrete `IAddService` implementation in the application and in referenced assemblies that depend on
an `Xpandables.*` package is discovered at compile time:

```csharp
public sealed class OrderingServices : AddService
{
    public override void AddServices(IServiceCollection services) =>
        services.AddScoped<IOrderRepository, OrderRepository>();
}

// Program.cs
builder.Services.AddXServicesGenerated(builder.Configuration);
```

No reflection, no assembly scanning: the call list is emitted by the compiler and is Native AOT safe.
````

- `### ElementCollection`: state that it is a thread-safe `sealed class` (insertion order kept, case-insensitive keys, `[]` to create an empty one, no static `Empty`), and remove any implicit `ReadOnlyDictionary` conversion sample in favour of `ToReadOnlyDictionary()`.
- `### Thread-safe metadata collections`: replace any `ConcurrentElementCollection` mention with `ElementCollection`.
- Add, after `## ⚠️ Exception Extensions`, a subsection:

````markdown
### Status code ⇄ exception mapping

`HttpStatusCode.GetException(message)` and `Exception.GetHttpStatusCode()` are inverse functions: for every
4xx and 5xx code, `code.GetException(m).GetHttpStatusCode() == code`. Codes without a matching .NET exception
produce an `HttpRequestException` that carries the status code.
````

- Add a `## 🧭 Type resolution by name` section:

````markdown
## 🧭 Type resolution by name

`ICacheTypeResolver` maps a persisted name back to a CLR type. Mark the types with `[CacheType]`
(or implement `System.Events.IEvent`, named by `[EventName]`) and register the generated map:

```csharp
[CacheType("order-placed")]
public sealed record OrderPlaced(Guid OrderId);

builder.Services.AddXCacheTypesGenerated();
```

Two types sharing a name is a compile-time error (`XCT001`).
````

- `## 🚀 AOT Compatibility`: replace its content with: the package contains no `RequiresUnreferencedCode` / `RequiresDynamicCode` API; discovery that used reflection (MEF exports, assembly scanning, `ChangeTypeNullable`) was removed or moved to the `Xpandables.Generators` source generator.
- `## 📦 Package Contents`: remove deleted types, add `CacheTypeAttribute`.

- [ ] **Step 3: Add the MIGRATION.md section**

Insert at the top of `MIGRATION.md`, right after the title line, a section written in the file's existing style:

````markdown
## Migrating to Xpandables.Net 10.1.0

| Removed / changed | Use instead |
|---|---|
| `AddXServiceExports`, `IAddServiceExport`, `AddServiceExport`, `ExportOptions`, `RecursiveDirectoryCatalog` (MEF) | Implement `IAddService` (or derive `AddService`), add `Xpandables.Generators`, call `services.AddXServicesGenerated(configuration)` |
| `AddXServices(assemblies)` (reflection) | `services.AddXServicesGenerated(configuration)` |
| `CacheTypeResolver.RegisterAssemblies(...)`, `AddXCacheTypeResolver()` | `[CacheType("name")]` on the types + `services.AddXCacheTypesGenerated()`; or register `new CacheTypeResolver(map)` yourself |
| `ElementCollection` struct, `ElementCollection.Empty`, implicit conversion to `ReadOnlyDictionary` | `ElementCollection` is a class: create with `[]`, convert with `ToReadOnlyDictionary()`; it can now be `null` |
| `ConcurrentElementCollection` | `ElementCollection` (thread-safe) |
| `ChangeTypeNullable` | `T.Parse` / `T.TryParse` through `IParsable<T>` / `ISpanParsable<T>`, or `JsonSerializer` with a `JsonTypeInfo<T>` |
| `StaticConfiguration` | Build `IConfiguration` in the host (`WebApplication.CreateBuilder`, `Host.CreateApplicationBuilder`) |
| `MemoryAwareCache`, `WeakCacheEntry` | `IMemoryCache` / `HybridCache` (Microsoft.Extensions.Caching.*) |
| `MimeTypes` | `System.Net.Mime.MediaTypeNames` (constants); `FileExtensionContentTypeProvider` (ASP.NET Core) for extension lookup |
| `StringFormat(...)` | `string.Format`, interpolated strings, `string.Create(culture, $"...")`, `CompositeFormat` for reused templates |
| `DateOnlyJsonConverter`, `TimeOnlyJsonConverter` (+ nullable variants) | Nothing: System.Text.Json handles `DateOnly` / `TimeOnly` natively (ISO 8601) |
| Open-generic `XTryDecorate<TService, TDecorator, TMarker>` / `XTryDecorate(Type, Type, Type)` | Closed-type `XTryDecorate<TService, TDecorator>` per service |
| `GetException` / `GetHttpStatusCode` mappings | See BREAKING-CHANGES.md 10.1.0: unmatched codes now use `HttpRequestException(message, inner, statusCode)` |
| `TextCryptography` values encrypted before 10.1.0 | Re-encrypt: key derivation now uses 600 000 PBKDF2 iterations |
````

Then append rows for every other entry recorded under `## 10.1.0` in `BREAKING-CHANGES.md` that the table above does not cover (Optional operators, `Optional` factory type, `ElementEntry` implicit string conversion, `ResultException` serialization constructor, `IsTooManyRequestsOfficial`, `DeserializeAnonymousType` if removed): run `grep -n "^### " BREAKING-CHANGES.md | head -40` to list them and add one row each, with the replacement taken from that entry's **Migration** paragraph.

- [ ] **Step 3b: Clean the repository-level docs**

Run the Step 1 loop against `ARCHITECTURE.md` and `RESULT_PATTERN.md` (replace `System.Net/README.md` by each file name). For every hit, delete the sentence or code sample, or replace it with the new API from the MIGRATION table above. Do not rewrite unrelated parts of these files.

- [ ] **Step 4: Complete CHANGELOG.md**

Lot 1 tasks already added their own bullets under `## v10.1.0 - Unreleased`. Compare them with the branch history and add one bullet for every commit (Tasks 9-26) not yet represented, grouped under "Fixed", "Removed", "Changed" in the file's existing style:
```bash
git log --reverse --format="- %s" master..HEAD
```

- [ ] **Step 5: Check pending adjustments are complete**

Run:
```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
dotnet build Xpandables.Net.slnx -c Release 2>&1 | grep -E "error (CS|IL)" | sed -E 's/^.*\\([A-Za-z.]+)\\([^\\]+\.cs)\(([0-9]+).*error ([A-Z0-9]+): (.*) \[.*$/\1 | \2:\3 | \4 \5/' | sort -u
```
Then also build the AOT gate, which is not part of the solution file:
```bash
dotnet build AotProbe/AotProbe.csproj -c Release 2>&1 | grep -E "error (CS|IL)" | sort -u
```
Expected: every project/file listed by both commands also appears in `docs/superpowers/pending-adjustments.md` (AotProbe included; if it builds cleanly, add a row `| AotProbe | — | none | builds against 10.1.0 |`). Add a row for any line that is missing, in the table format `| Project | Location | API | Replacement |`.

- [ ] **Step 6: Commit**

```bash
git add System.Net/README.md ARCHITECTURE.md RESULT_PATTERN.md MIGRATION.md CHANGELOG.md BREAKING-CHANGES.md docs/superpowers/pending-adjustments.md
git commit -m "$(cat <<'EOF'
Document the Xpandables.Net 10.1.0 review

README, migration guide, changelog and the list of adjustments the other libraries need.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
EOF
)"
```

### Task 28: Verify Native AOT end to end

**Files:**
- Create (scratchpad, not committed): `$SCRATCH/AotNetProbe/AotNetProbe.csproj`, `$SCRATCH/AotNetProbe/Program.cs`, where `$SCRATCH` is the session scratchpad directory.

**Interfaces:**
- Consumes: `Result`, `Result<T>`, `ResultJsonContext`, `ElementCollection`, `ElementCollectionContext`, `Optional`, `OptionalJsonContext`, `IAddService`/`AddService`, `CacheTypeAttribute`, `ICacheTypeResolver`, generated `AddXServicesGenerated(IServiceCollection)` and `AddXCacheTypesGenerated(IServiceCollection)`.
- Produces: none (verification only).

- [ ] **Step 1: No Requires* attribute left**

Run:
```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
grep -rnE "\[(assembly: *)?(RequiresUnreferencedCode|RequiresDynamicCode|RequiresAssemblyFiles)" System.Net --include=*.cs
```
Expected: no output. (The pattern matches attribute usages only; the text `RequiresDynamicCodeAttribute` inside a suppression message in `OptionalJsonConverterFactory.cs` is not an attribute and is intentionally not matched.) Anything listed is a defect in an earlier task: fix it there, not here.

- [ ] **Step 2: Create the probe project**

`$SCRATCH/AotNetProbe/AotNetProbe.csproj`:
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
    <ProjectReference Include="C:\Users\Kamersoft\Software\Xpandables.Net\System.Net\System.Net.csproj" />
    <ProjectReference Include="C:\Users\Kamersoft\Software\Xpandables.Net\System.Generators\System.Generators.csproj"
                      OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  </ItemGroup>
</Project>
```

`$SCRATCH/AotNetProbe/Program.cs`:
```csharp
using System.Collections;
using System.Composition;
using System.Net;
using System.Optionals;
using System.Results;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

ServiceCollection services = new();
services.AddXServicesGenerated();
services.AddXCacheTypesGenerated();
using ServiceProvider provider = services.BuildServiceProvider();

Require(provider.GetService<ProbeMarker>() is not null, "AddXServicesGenerated did not run ProbeServices");

ICacheTypeResolver resolver = provider.GetRequiredService<ICacheTypeResolver>();
Require(resolver.Resolve("probe-dto") == typeof(ProbeDto), "cache type 'probe-dto' not resolved");
Require(resolver.TryResolve("unknown") is null, "unknown name resolved");

ElementCollection headers = [];
headers.Add("X-Id", "1");
headers.Add("x-id", "2");
Require(headers.Count == 1 && headers.GetStringValues("X-ID").Count == 2, "case-insensitive merge failed");
string headersJson = JsonSerializer.Serialize(headers, ElementCollectionContext.Default.ElementCollection);
ElementCollection? headersBack = JsonSerializer.Deserialize(headersJson, ElementCollectionContext.Default.ElementCollection);
Require(headersBack is not null && headersBack.Equals(headers), "ElementCollection JSON round-trip failed");

Result<int> result = Result.Success(42);
result.WithHeader("X-Probe", "yes");
string resultJson = JsonSerializer.Serialize(result, ResultJsonContext.Default.ResultInt32);
Require(resultJson.Contains("42", StringComparison.Ordinal), "Result<int> JSON did not contain the value");

Result tried = ResultExtensions.Try(() => { });
Require(tried.IsSuccess, "Try(Action) failed");

Optional<int> some = Optional.Some(7);
string optionalJson = JsonSerializer.Serialize(some, OptionalJsonContext.Default.OptionalInt32);
Optional<int> optionalBack = JsonSerializer.Deserialize(optionalJson, OptionalJsonContext.Default.OptionalInt32);
Require(optionalBack.IsNotEmpty && optionalBack.Value == 7, "Optional<int> JSON round-trip failed");

Require(HttpStatusCode.Conflict.GetException("x").GetHttpStatusCode() == HttpStatusCode.Conflict, "status round-trip failed");

Console.WriteLine("AotNetProbe OK");
return 0;

static void Require(bool condition, string message)
{
	if (!condition)
	{
		Console.Error.WriteLine("FAIL: " + message);
		Environment.Exit(1);
	}
}

public sealed class ProbeMarker;

public sealed class ProbeServices : AddService
{
	public override void AddServices(IServiceCollection services) => services.AddSingleton<ProbeMarker>();
}

[CacheType("probe-dto")]
public sealed record ProbeDto(int Id);
```

Before publishing, check the names used above against the code as it stands after Task 26:
```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
grep -n "WithHeader\b\|public static Result Try(" System.Net/Results/*.cs | head
grep -n "OptionalInt32\|JsonSerializable(typeof(Optional<int>))" System.Net/Optionals/*.cs | head -3
grep -n "ResultInt32\|JsonSerializable(typeof(Result<int>))" System.Net/Results/ResultJsonContext.cs
grep -n "GetStringValues" System.Net/Collections/ElementCollection.cs | head -2
```
If a name differs (for example the fluent header method is `WithHeaders`), adjust `Program.cs` to the real name; the probe exercises the API and never changes it.

- [ ] **Step 3: Publish and check for IL warnings**

Run (PowerShell or bash, from `$SCRATCH/AotNetProbe`):
```bash
dotnet publish -r win-x64 -c Release 2>&1 | tee publish.log
grep -E "warning IL(2026|3050|2055|2067|2075|2072|2070|2104)" publish.log
echo "publish exit code: ${PIPESTATUS[0]}"
```
Expected: publish exit code 0 and no IL warning line. If the native toolchain is missing, follow the workaround in `AotProbe/README.md` (a failed publish emits no analysis and reads as a clean result, so the exit code matters). Any IL warning that points into `Xpandables.Net` is a defect: fix it in the owning task's file and re-run.

- [ ] **Step 4: Run the native binary**

Run: `./bin/Release/net10.0/win-x64/publish/AotNetProbe.exe; echo "exit: $?"`
Expected: `AotNetProbe OK` and `exit: 0`.

- [ ] **Step 5: Full green check**

Run:
```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
dotnet build System.Net/System.Net.csproj -c Release
dotnet build System.Generators/System.Generators.csproj -c Release
dotnet test System.Net.Tests/System.Net.Tests.csproj -c Release
dotnet test System.Generators.Tests/System.Generators.Tests.csproj -c Release
```
Expected: 0 warnings, 0 errors, all tests pass.

- [ ] **Step 6: Final whole-branch review**

Invoke `superpowers:requesting-code-review` over `git diff master...HEAD`, then run `code-simplifier` on the files changed by Lot 4. Apply accepted findings as separate commits (each with build + tests green). Nothing from this task is committed except those fixes; the probe stays in the scratchpad.
