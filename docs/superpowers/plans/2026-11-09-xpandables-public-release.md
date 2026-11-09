# Xpandables 10.1.x public release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make every Xpandables package correct, consistent and publishable: close the defects found by the Kamersoft migration to 10.1.1, add stored procedures to Xpandables.Data, settle every open backlog item, repair the release pipeline, and ship 10.1.2 locally for the Kamersoft validation that precedes the public release.

**Architecture:** Nine workstreams (WS1–WS9), each one branch and one pull request, merged into `master` only after its own verification. The order is by risk: the silent data-leak first (WS1), the HTTP client timeouts (WS2), the wire contract (WS3), then the features and the residuals, the pipeline, and the release. Every workstream is self-contained: a later one never depends on an unmerged earlier one, except WS9, which needs all of them.

**Tech Stack:** .NET 10 (SDK 10.0.401, `global.json`), C# latest, xUnit, Roslyn (analyzers, generators, code fixes on netstandard2.0), Polly 8 / Microsoft.Extensions.Http.Resilience, System.Text.Json (source generation), ADO.NET (SqlClient, Npgsql, MySqlConnector, ODP.NET, Microsoft.Data.Sqlite), Testcontainers, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-11-09-system-data-commands-and-procedures-design.md` (WS6). The other workstreams argue from the findings recorded in this plan's "Findings" section, which was established by reading the current code (master `4c256d5a`) and the 10.0.15 sources (`archive/10.0.16`).

## Global Constraints

- Version: `<Version>` in `Directory.Build.props` is the only version source. It is `10.1.1` until WS9, which sets `10.1.2`.
- Nothing is published, tagged or pushed to NuGet by this plan: packages are local (`C:\Users\Kamersoft\Software\Nugets`) until the owner has validated them in the Kamersoft application. The public release (WS9 Task 9.4) is run by the owner.
- Breaking changes are free (10.1.x is the first release): no compatibility shim, no `[Obsolete]` member, no "BREAKING"/"MIGRATION" document, no history in READMEs, XML comments or CHANGELOG (describe what is, never what changed).
- Native AOT by source generation in every library: no reflection fallback, no feature switch. `AotProbe` and `AotProbe.Web` must publish with zero `IL2xxx`/`IL3xxx`/`X??nnn`/`HNRnnn` warnings and run with exit code 0.
- Performance work stays inside the libraries; it never depends on a host library (AspNetCore.Net).
- Every library builds with 0 warnings (`TreatWarningsAsErrors`, `AnalysisMode All`).
- Builds and tests run in Docker (`mcr.microsoft.com/dotnet/sdk:10.0`): Smart App Control blocks locally built test DLLs. Use the scripts of Task 0.
- Indentation: tabs (`.editorconfig`), LF line endings for `.cs`, the repository license header on every new `.cs` file (copy it from any existing file).
- Every new public member has XML documentation; every new analyzer diagnostic is listed in `System.Generators/AnalyzerReleases.Unshipped.md` (RS2000).
- Commit messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; PR descriptions end with `🤖 Generated with [Claude Code](https://claude.com/claude-code)`.
- Leave `Samples/Social.Api/Properties/` (untracked, not ours) untouched.

## Review Focus

1. **XDQ004 fix on a by-value parameter** (a `void Paged(this DataQueryBuilder<T> b)` helper calling `b.Page(...)`): the code fix must not be offered — assigning the parameter compiles and still loses the filter. Test: WS1 Task 1.2 `Fix_IsNotOffered_ForAByValueParameter`.
2. **A `DateOnly` used as a dictionary key** once `DateOnlyJsonConverter` is registered: it must still round-trip (a converter without the property-name overrides throws). Test: WS4 Task 4.1 `DictionaryKey_RoundTrips`.
3. **A POST on a client with `Retry` set, slower than the derived attempt timeout but within `Timeout`**: it must succeed (it is never retried, so cutting it at `Timeout/(n+1)` only fails it). Test: WS2 Task 2.2 `NonRetriedMethod_IsNotCutByTheDerivedAttemptTimeout`.
4. **A raw query whose consumer stops early** (`break` after the first row) on a two-result-set command: no exception (the trailing-set check runs only after the last row). Test: WS6 Task 6.5 `EarlyBreak_DoesNotCheckTheTrailingSets`.
5. **`DataResultSets` disposed after a read failed**: disposal does not throw and the interceptor sees exactly one outcome (the failure). Test: WS6 Task 6.7 `ReadFailure_ThenDispose_ReportsOneFailure`.

## Findings

What the plan fixes, and what it deliberately keeps. Evidence is `path:line` in master `4c256d5a`.

| # | Finding | Decision |
|---|---|---|
| F1 | XDQ004 is a warning and only matches methods declared on `DataQueryBuilder<T>` (`System.Generators/DataQueryBuilderResultAnalyzer.cs:41,75`): an extension (`Paging.Paged`) or helper returning the builder is missed; 84 dropped calls in Kamersoft. | WS1: error, any invocation returning the builder, conditional access, code fix. The builder stays immutable (a mutable shared base builder would accumulate filters across requests). |
| F2 | Rests: with `Retry` set, POST/PATCH are not retried but still cut at `Timeout/(n+1)` (`System.Rests/DependencyInjection/IRestsExtensions.cs:131-137,172-175`). | WS2 Task 2.2: the derived attempt timeout applies to retried methods only. |
| F3 | `RestClientOptions.Timeout` rejects `InfiniteTimeSpan` (`System.Rests/RestClientOptions.cs:46-55`). | WS2 Task 2.1. |
| F4 | `services.Configure<RestClientOptions>` (default name) does not reach named clients (`IRestsExtensions.cs:92-94`). | WS2 Task 2.3: a named client's options start from the default ones. |
| F5 | A named registration also registers the non-keyed typed client, which mixes the named pipeline and the default options (`IRestsExtensions.cs:453,501`). | WS2 Task 2.4: named clients are keyed only. |
| F6 | README/XML say "always a per-attempt timeout" (`System.Rests/README.md:28,648`; `IRestsExtensions.cs:542-620`); false since `:172`. | WS2 Task 2.5. |
| F7 | Rests failure body read as UTF-16 then re-encoded (`System.Rests/ResponseBuilders/RestResponseFailureComposer.cs:50-53`, `System.Net/Results/ResultExtensions.cs:368`). | WS2 Task 2.6: `ToResult(ReadOnlySpan<byte>)`. |
| F8 | Pagination names follow the items' naming policy and members are dropped by the ignore condition (`System.AsyncPaged/System.Text.Json/PaginationJson.cs:41-75`): a 10.0.15 client (members `required`) or a 10.1 client with another policy cannot read it. | WS3: a fixed contract, four camelCase members, always written. |
| F9 | Before `9456bb59` (2026-08-28) the date converters wrote `ToString(CultureInfo.CurrentCulture)`; their removal (`b36666a8`, "duplicate the BCL") left persisted events unreadable. | WS4 Task 4.1: `DateOnlyJsonConverter`/`TimeOnlyJsonConverter` with an explicit culture. |
| F10 | `Result.IsSuccess/IsInformational/IsFailure` are serialized when an application serializes a `Result` (`System.Net/Results/Result.cs:67-77`). | WS4 Task 4.2: `[JsonIgnore]`. |
| F11 | Generated attribute messages are the framework's English ones; no localization hook (`System.Validations/GeneratedValidation.cs`). | WS5 Task 5.1: `IValidationMessageProvider`. |
| F12 | A hand-written validator and the generated attribute validator both run (`System.Validations/README.md:82-85,145`): duplicated messages. | WS5 Task 5.2: `[ReplacesAttributeValidation]`. |
| F13 | An `IRequiresValidation` type without validator fails each request with `InvalidOperationException` (500) (`System.Validations/CompositeValidator.cs`, `ValidatorMessages.Missing`). | WS5 Task 5.3: XVA004 at compile time; the run-time guard stays. |
| F14 | `ResultEndpointValidator.ValidateAsync` keeps an `async` frame when nothing is validated (`AspNetCore.Net/Http/ResultEndpointValidator.cs:36-58`). | WS5 Task 5.4. |
| F15 | No stored procedure, output parameters lost, trailing result sets dropped (`System.Data/DataRepository.cs:310-347,727-741,1360-1386`). | WS6 (spec). |
| F16 | A `CommandObservation` is allocated per command even when nothing observes (`System.Data/DataRepository.cs:1204-1211`). | WS6 Task 6.10. |
| F17 | `DataEvent.SetStatus` stamps `DeletedOn` with `DateTime.UtcNow` (`System.Events/Data/DataEvent.cs:74-80`). | WS7 Task 7.1. |
| F18 | `AsyncPagedFactoryEnumerable` enumerator's `Strategy` changes after the first `MoveNextAsync` (`System.AsyncPaged/AsyncPagedEnumerable.cs:864`), undocumented. | WS7 Task 7.2: documented and pinned. |
| F19 | `RequestPipelineCache.RunAsync` inlines the pre-behavior loop without saying why (`System.Handlers/RequestPipelineCache.cs:65-68`). | WS7 Task 7.3: comment. |
| F20 | `IDataConnectionFactory.ConnectionString` lacks the "may be normalised" remark its implementation has (`System.Data/IDataConnectionFactory.cs:41-44`). | WS7 Task 7.3. |
| F21 | 9 test files in `System.AsyncPaged.Tests` are space-indented. | WS7 Task 7.4. |
| F22 | Release workflow cannot publish: version from `git describe`, branch triggers on `main`, README prepended to CHANGELOG, no tests or AOT gate, archived actions, pack without `-p:GeneratePackageOnBuild=false`, `github.repos` API (`.github/workflows/Release.yml`). GitHub Actions is **disabled** on the repository (`gh api repos/Francescolis/Xpandables.Net/actions/permissions` → `"enabled": false`). | WS8; enabling Actions is the owner's step (Task 8.3). |
| F23 | The resolved backlog files remain in `docs/superpowers/backlog`. | WS7 Task 7.5: deleted (git keeps them). |

Kept on purpose (no task): Handlers H8 (untyped send resolves per call: the `IRequestResolver` contract) and H9 (public string cache key); Events E2d-2 (O(1) duplicate check, owner won't-fix); no `WWW-Authenticate` on a result 401 (A2 ruling: the authentication handler owns it); Data F10 (the scope's semaphore is needed by the first open, which every scope does); Data F4 closures (two delegates per query); AspNetCore F3 leftover (exception path only); Rests F8 (`CreateLinkedTokenSource` over a non-cancellable token is cheap). Events persisted names (`CacheTypeNames.cs:44`, `type.Name`) and NULL semantics (default relational) are unchanged from 10.0.15.

## File Structure

| Workstream | Files |
|---|---|
| WS1 | `System.Generators/DataQueryBuilderResultAnalyzer.cs`, `System.Generators.CodeFixes/DataQueryBuilderResultCodeFix.cs` (new), `System.Generators.Tests/DataQueryBuilderResultAnalyzerTests.cs`, `System.Generators/AnalyzerReleases.Unshipped.md`, `System.Generators/README.md`, `System.Data/README.md`, `CHANGELOG.md` |
| WS2 | `System.Rests/RestClientOptions.cs`, `System.Rests/RestClientOptionsFactory.cs` (new), `System.Rests/DependencyInjection/IRestsExtensions.cs`, `System.Rests/ResponseBuilders/RestResponseFailureComposer.cs`, `System.Net/Results/ResultExtensions.cs`, `System.Rests/README.md`, tests in `System.Rests.Tests` and `System.Net.Tests` |
| WS3 | `System.AsyncPaged/System.Text.Json/PaginationJson.cs`, its callers, `System.AsyncPaged.Tests/PaginationJsonTests.cs`, READMEs of AsyncPaged and AspNetCore.AsyncPaged |
| WS4 | `System.Net/DateOnlyJsonConverter.cs`, `System.Net/TimeOnlyJsonConverter.cs` (new), `System.Net/Results/Result.cs`, `System.Net.Tests/DateTimeJsonConverterTests.cs` (new), `System.Net/README.md` |
| WS5 | `System.Validations/IValidationMessageProvider.cs`, `System.Validations/ReplacesAttributeValidationAttribute.cs` (new), `System.Validations/GeneratedValidation.cs`, `System.Generators/ValidatorGenerator*.cs`, `AspNetCore.Net/Http/ResultEndpointValidator.cs`, tests, READMEs |
| WS6 | `System.Data/DataCommand.cs`, `DataCommandResult.cs`, `DataResultSets.cs` (new), `System.Data/IDataSqlBuilder.cs` (`SqlParameter.Configure`), `SqlParameterBinder.cs`, `IDataCommandInterceptor.cs`, `DataTelemetry.cs`, `DataLoggingCommandInterceptor.cs`, `IDataRepository.cs`, `DataRepository.cs`, tests, integration tests, `AotProbe/Program.cs`, `System.Data/README.md` |
| WS7 | `System.Events/Data/DataEvent.cs`, `IDataEvent.cs`, `DataEventInbox.cs`, `DataEventOutbox.cs`, `InboxStore.cs`, `OutboxStore.cs`; `System.AsyncPaged/AsyncPagedEnumerable.cs`; `System.Handlers/RequestPipelineCache.cs`; `System.Data/IDataConnectionFactory.cs`; 9 AsyncPaged test files; `docs/superpowers/backlog/*` |
| WS8 | `.github/workflows/Release.yml`, `.github/workflows/CI.yml` |
| WS9 | `Directory.Build.props`, `CHANGELOG.md`, `Samples/Directory.Packages.props`, `System.Generators/README.md` |

---

### Task 0: Local verification scripts

The repository's helper scripts live in the git-ignored `.superpowers/` folder. Create one folder for this plan.

**Files:**
- Create: `.superpowers/sdd/release-1012/green.sh`, `integration.sh`, `aot.sh`, `pack.sh`

- [ ] **Step 1: Create the build-and-test script**

`.superpowers/sdd/release-1012/green.sh`:

```bash
#!/bin/bash
# usage: LIBS="a.csproj b.csproj" TESTS="t.csproj" green.sh [test filter]
# Builds the libraries (0 warnings required) and runs the test projects in the .NET SDK container. Exit 0 only when green.
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/release-1012
F="${1:-}"; FILTER=""; [ -n "$F" ] && FILTER="--filter \"$F\""
MSYS_NO_PATHCONV=1 docker run --rm ${TZ:+-e TZ=$TZ} -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v xnet-nuget:/root/.nuget/packages -v xnet-artifacts:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
rc=0
for l in $LIBS; do n=\$(basename \$l .csproj); dotnet build \$l -c Release -p:GeneratePackageOnBuild=false --artifacts-path /artifacts > /src/$W/lib-\$n.log 2>&1 || rc=1
  grep -qE ' 0 Warning\(s\)' /src/$W/lib-\$n.log || rc=1; echo \"\$n: \$(grep -E ' Warning\(s\)| Error\(s\)' /src/$W/lib-\$n.log | tr -s ' ' | tr '\n' ' ')\"; grep -E 'error [A-Z]+[0-9]+|warning [A-Z]+[0-9]+' /src/$W/lib-\$n.log | sort -u | head -20; done
for t in $TESTS; do n=\$(basename \$t .csproj); dotnet test \$t -c Release -p:GeneratePackageOnBuild=false --artifacts-path /artifacts $FILTER > /src/$W/test-\$n.log 2>&1 || rc=1
  grep -E 'error [A-Z]+[0-9]+|\[FAIL\]' /src/$W/test-\$n.log | sort -u | head -30; grep -E 'Passed!|Failed!' /src/$W/test-\$n.log | tail -1; done
exit \$rc
"
```

- [ ] **Step 2: Create the integration-test script**

`.superpowers/sdd/release-1012/integration.sh`:

```bash
#!/bin/bash
# usage: P=System.Data.IntegrationTests integration.sh [test filter]
# Runs an integration test project in the SDK container with the Docker socket (Testcontainers starts the databases as
# sibling containers). Exit 0 only when green.
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/release-1012
P=${P:-System.Data.IntegrationTests}
F="${1:-}"; FILTER=""; [ -n "$F" ] && FILTER="--filter \"$F\""
MSYS_NO_PATHCONV=1 docker run --rm -v /var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal -e TESTCONTAINERS_RYUK_DISABLED=true -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v xnet-nuget:/root/.nuget/packages -v xnet-artifacts:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet test $P/$P.csproj -c Release -p:GeneratePackageOnBuild=false --artifacts-path /artifacts $FILTER > /src/$W/integration-$P.log 2>&1; rc=\$?
grep -E 'error [A-Z]+[0-9]+|\[FAIL\]' /src/$W/integration-$P.log | sort -u | head -30; grep -E 'Passed!|Failed!' /src/$W/integration-$P.log | tail -1; exit \$rc
"
```

- [ ] **Step 3: Create the AOT probe script**

`.superpowers/sdd/release-1012/aot.sh`: copy `.superpowers/sdd/compiled-update-check/aotprobe.sh` and replace the line `W=.superpowers/sdd/compiled-update-check` with `W=.superpowers/sdd/release-1012`.

```bash
cp .superpowers/sdd/compiled-update-check/aotprobe.sh .superpowers/sdd/release-1012/aot.sh
sed -i 's#^W=.superpowers/sdd/compiled-update-check#W=.superpowers/sdd/release-1012#' .superpowers/sdd/release-1012/aot.sh
```

- [ ] **Step 4: Create the pack script**

`.superpowers/sdd/release-1012/pack.sh`:

```bash
#!/bin/bash
# usage: pack.sh — packs every package of the solution with the version of Directory.Build.props into C:\Users\Kamersoft\Software\Nugets.
cd /c/Users/Kamersoft/Software/Xpandables.Net
MSYS_NO_PATHCONV=1 docker run --rm -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v "C:/Users/Kamersoft/Software/Nugets:/Nugets" -v xnet-nuget:/root/.nuget/packages -v xnet-pack-artifacts:/artifacts -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet pack Xpandables.Net.slnx -c Release -p:GeneratePackageOnBuild=false -p:PackageOutputPath=/Nugets/ --artifacts-path /artifacts 2>&1 | grep -E 'Successfully created|error' | grep -v NU190 | sort -u
"
```

- [ ] **Step 5: Smoke-test the build script**

Run: `LIBS="System.Net/System.Net.csproj" TESTS="" bash .superpowers/sdd/release-1012/green.sh`
Expected: `System.Net:  0 Warning(s) 0 Error(s)` and exit code 0.

No commit (the folder is git-ignored).

---

## WS1 — XDQ004: a dropped builder result is an error

Branch: `fix/xdq004-dropped-builder`.

### Task 1.1: The analyzer reports every dropped `DataQueryBuilder<T>`, as an error

**Files:**
- Modify: `System.Generators/DataQueryBuilderResultAnalyzer.cs`
- Modify: `System.Generators/AnalyzerReleases.Unshipped.md:11`
- Test: `System.Generators.Tests/DataQueryBuilderResultAnalyzerTests.cs`

**Interfaces:**
- Produces: diagnostic `XDQ004`, severity `Error`, message argument `{0}` = the invoked method's name. Task 1.2 fixes it.

- [ ] **Step 1: Write the failing tests**

In `DataQueryBuilderResultAnalyzerTests.cs`, change `Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);` in `DroppedResult_IsReported` to `Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);`, then add:

```csharp
	[Fact]
	public async Task DroppedExtensionResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class Paging
			{
				public static DataQueryBuilder<T> Paged<T>(this DataQueryBuilder<T> builder, int page) => builder.Take(page);
			}

			public static class App
			{
				public static object Run(DataQueryBuilder<string> query)
				{
					query.Paged(2);
					return query.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Equal("XDQ004", diagnostic.Id);
		Assert.Contains("Paged", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DroppedStaticHelperResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class Filters
			{
				public static DataQueryBuilder<string> OwnedBy(DataQueryBuilder<string> builder, string owner) => builder.Where(s => s == owner);
			}

			public static class App
			{
				public static object Run(DataQueryBuilder<string> query)
				{
					Filters.OwnedBy(query, "me");
					return query.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("OwnedBy", diagnostic.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task DroppedConditionalAccessResult_IsReported()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object? Run(DataQueryBuilder<string>? query)
				{
					query?.Where(s => s.Length > 0);
					return query?.Build();
				}
			}
			""";

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));

		Assert.Contains("Where", diagnostic.GetMessage(), StringComparison.Ordinal);
	}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `LIBS="" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~DataQueryBuilderResultAnalyzerTests"`
Expected: FAIL — `DroppedResult_IsReported` (severity Warning), `DroppedExtensionResult_IsReported`, `DroppedStaticHelperResult_IsReported`, `DroppedConditionalAccessResult_IsReported` (no diagnostic).

- [ ] **Step 3: Implement**

Replace the descriptor and `Analyze` in `DataQueryBuilderResultAnalyzer.cs`, and update the class summary:

```csharp
/// <summary>
/// Reports a dropped <c>System.Data.DataQueryBuilder&lt;TData&gt;</c> (XDQ004): a call whose result is a builder and is not
/// used. The builder is immutable, so <c>query.Where(...);</c> — or an extension or helper returning the builder,
/// <c>query.Paged(2);</c> — changes nothing, and a filter meant to apply (a tenant, an authorization rule, a page) silently
/// does not. Assigning the result (<c>query = query.Where(...)</c>) or discarding it explicitly (<c>_ = …</c>) is not
/// reported. Nothing is analyzed in a compilation that does not reference Xpandables.Data.
/// </summary>
```

```csharp
	private static readonly DiagnosticDescriptor _droppedResult = new(
		"XDQ004",
		"DataQueryBuilder result is discarded",
		"The DataQueryBuilder returned by {0} is discarded: the builder is immutable, so this call changes nothing. Assign it (query = query.{0}(...)).",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true,
		description: "DataQueryBuilder<TData> returns a new builder from every method and leaves the one it was called on unchanged: a call whose builder is dropped — a builder method, an extension or a helper returning the builder — has no effect.");
```

```csharp
	private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol builder)
	{
		if (context.Operation is not IExpressionStatementOperation statement)
		{
			return;
		}

		// query?.Where(...): the statement is the conditional access, the call is what it does when the receiver is not null.
		IOperation operation = statement.Operation is IConditionalAccessOperation conditional ? conditional.WhenNotNull : statement.Operation;
		if (operation is not IInvocationOperation invocation
			|| invocation.Type is not INamedTypeSymbol returned
			|| !SymbolEqualityComparer.Default.Equals(returned.OriginalDefinition, builder))
		{
			return;
		}

		context.ReportDiagnostic(Diagnostic.Create(_droppedResult, invocation.Syntax.GetLocation(), invocation.TargetMethod.Name));
	}
```

In `System.Generators/AnalyzerReleases.Unshipped.md`, change the XDQ004 row to:

```
XDQ004 | Usage | Error | DataQueryBuilder result is discarded
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `LIBS="System.Generators/System.Generators.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~DataQueryBuilderResultAnalyzerTests"`
Expected: PASS (all tests of the class, including `UsedResults_AreNotReported` and `WithoutXpandablesData_NothingIsReported`), `System.Generators: 0 Warning(s) 0 Error(s)`.

- [ ] **Step 5: Build every consumer of the analyzer**

A dropped builder anywhere in the repository is now a compile error. Run:
`LIBS="System.Data/System.Data.csproj System.Events/System.Events.csproj AotProbe/AotProbe.csproj AotProbe.Web/AotProbe.Web.csproj System.Data.Benchmarks/System.Data.Benchmarks.csproj System.Events.Benchmarks/System.Events.Benchmarks.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj System.Events.Tests/System.Events.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: 0 errors. For every XDQ004 reported, assign the result (`x = x.Method(...)`) at that line; a test that deliberately drops a result to test the immutability keeps it with `_ = `.

- [ ] **Step 6: Commit**

```bash
git add System.Generators/DataQueryBuilderResultAnalyzer.cs System.Generators/AnalyzerReleases.Unshipped.md System.Generators.Tests/DataQueryBuilderResultAnalyzerTests.cs
git commit -m "System.Generators: XDQ004 is an error and reports any dropped DataQueryBuilder — a builder method, an extension or a helper returning the builder, and a conditional access (query?.Where(...))"
```

(Add any file fixed at Step 5 to the same commit.)

### Task 1.2: Code fix "Assign the result"

**Files:**
- Create: `System.Generators.CodeFixes/DataQueryBuilderResultCodeFix.cs`
- Test: `System.Generators.Tests/DataQueryBuilderResultAnalyzerTests.cs`

**Interfaces:**
- Consumes: diagnostic `XDQ004` (Task 1.1), located on the invocation.
- Produces: code action titled `Assign the result`, equivalence key `Assign the result`, Fix All with `WellKnownFixAllProviders.BatchFixer`.

- [ ] **Step 1: Write the failing tests**

Add to `DataQueryBuilderResultAnalyzerTests.cs` (add `using Microsoft.CodeAnalysis.CodeActions;`, `using Microsoft.CodeAnalysis.CodeFixes;`, `using Microsoft.CodeAnalysis.Text;`, `using System.Threading;`):

```csharp
	[Fact]
	public async Task Fix_AssignsTheLocal()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static object Run(DataQueryBuilder<string> start, string tenant)
				{
					DataQueryBuilder<string> query = start;
					query.Where(s => s == tenant).Take(3);
					return query.Build();
				}
			}
			""";

		string fixedSource = await FixAsync(source);

		Assert.Contains("query = query.Where(s => s == tenant).Take(3);", fixedSource, StringComparison.Ordinal);
		Assert.Empty(await DiagnosticsAsync(fixedSource));
	}

	[Fact]
	public async Task Fix_AssignsTheField_ThroughAConditionalAccess()
	{
		const string source = """
			using System.Data;

			public sealed class App
			{
				private DataQueryBuilder<string>? _query;

				public object? Run()
				{
					_query?.Where(s => s.Length > 0);
					return _query?.Build();
				}
			}
			""";

		string fixedSource = await FixAsync(source);

		Assert.Contains("_query = _query?.Where(s => s.Length > 0);", fixedSource, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Fix_IsNotOffered_ForAByValueParameter()
	{
		// Assigning the parameter would compile and still lose the filter: the caller keeps its own builder.
		const string source = """
			using System.Data;

			public static class Paging
			{
				public static void Paged(this DataQueryBuilder<string> builder, int page)
				{
					builder.Take(page);
				}
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	[Fact]
	public async Task Fix_IsNotOffered_WithoutAnAssignableReceiver()
	{
		const string source = """
			using System.Data;

			public static class App
			{
				public static DataQueryBuilder<string> Start() => throw new System.NotSupportedException();

				public static void Run() => Start().Where(s => s.Length > 0);
			}
			""";

		Assert.Empty(await FixActionsAsync(source));
	}

	private static async Task<string> FixAsync(string source)
	{
		(Document document, List<CodeAction> actions) = await ActionsAsync(source);
		CodeAction action = Assert.Single(actions);
		Assert.Equal("Assign the result", action.Title);
		ApplyChangesOperation operation = Assert.IsType<ApplyChangesOperation>(Assert.Single(await action.GetOperationsAsync(CancellationToken.None)));
		return (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
	}

	private static async Task<List<CodeAction>> FixActionsAsync(string source) => (await ActionsAsync(source)).Actions;

	private static async Task<(Document Document, List<CodeAction> Actions)> ActionsAsync(string source)
	{
		var workspace = new AdhocWorkspace();
		Project project = workspace.AddProject("App", LanguageNames.CSharp)
			.WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
			.AddMetadataReferences(References());
		project = project.AddDocument("Stubs.cs", SourceText.From(Stubs)).Project;
		Document document = project.AddDocument("App.cs", SourceText.From(source));

		Diagnostic diagnostic = Assert.Single(await DiagnosticsAsync(source));
		SyntaxTree tree = (await document.GetSyntaxTreeAsync())!;
		Diagnostic located = Diagnostic.Create(diagnostic.Descriptor, Location.Create(tree, diagnostic.Location.SourceSpan), diagnostic.GetMessage());

		var fix = new DataQueryBuilderResultCodeFix();
		Assert.Contains("XDQ004", fix.FixableDiagnosticIds);
		var actions = new List<CodeAction>();
		await fix.RegisterCodeFixesAsync(new CodeFixContext(document, located, (action, _) => actions.Add(action), CancellationToken.None));
		return (document, actions);
	}
```

The stubs already declare `Where`, `Take` and `Build`; `Fix_IsNotOffered_WithoutAnAssignableReceiver` compiles against them.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `LIBS="" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~DataQueryBuilderResultAnalyzerTests"`
Expected: build error CS0246 `DataQueryBuilderResultCodeFix` not found.

- [ ] **Step 3: Implement the code fix**

`System.Generators.CodeFixes/DataQueryBuilderResultCodeFix.cs` (license header first):

```csharp
using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Data;

/// <summary>
/// "Assign the result" for XDQ004: <c>query.Where(...);</c> becomes <c>query = query.Where(...);</c>, the receiver at the root
/// of the chain taking the builder back. Offered only when that receiver is a local, a field, a property with a setter or a
/// <c>ref</c>/<c>out</c> parameter of the builder's type: assigning a by-value parameter would compile and still lose the
/// call, the caller keeping its own builder (return the builder instead).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DataQueryBuilderResultCodeFix))]
[Shared]
public sealed class DataQueryBuilderResultCodeFix : CodeFixProvider
{
	private const string Title = "Assign the result";

	/// <inheritdoc/>
	public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["XDQ004"];

	/// <inheritdoc/>
	public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

	/// <inheritdoc/>
	public override async Task RegisterCodeFixesAsync(CodeFixContext context)
	{
		SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
		SemanticModel? model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
		if (root is null || model is null)
		{
			return;
		}

		// The dropped expression: a statement's, or an expression-bodied member's.
		ExpressionSyntax? dropped = root.FindNode(context.Span, getInnermostNodeForTie: true).AncestorsAndSelf()
			.Select(static node => node switch
			{
				ExpressionStatementSyntax statement => statement.Expression,
				ArrowExpressionClauseSyntax arrow => arrow.Expression,
				_ => null,
			})
			.FirstOrDefault(static expression => expression is not null);

		if (dropped is null || Target(dropped) is not { } target || !IsAssignable(model, target, dropped, context.CancellationToken))
		{
			return;
		}

		context.RegisterCodeFix(
			CodeAction.Create(Title, _ => Task.FromResult(Assign(context.Document, root, dropped, target)), equivalenceKey: Title),
			context.Diagnostics);
	}

	// The receiver at the root of the call chain: query.Where(a).Take(3) → query; query?.Where(a) → query.
	private static ExpressionSyntax? Target(ExpressionSyntax expression)
	{
		ExpressionSyntax current = expression;
		while (true)
		{
			switch (current)
			{
				case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }:
					current = access.Expression;
					break;
				case ConditionalAccessExpressionSyntax conditional:
					current = conditional.Expression;
					break;
				case IdentifierNameSyntax:
				case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or IdentifierNameSyntax }:
					return current;
				default:
					return null;
			}
		}
	}

	private static bool IsAssignable(SemanticModel model, ExpressionSyntax target, ExpressionSyntax dropped, CancellationToken cancellationToken)
	{
		ITypeSymbol? targetType = model.GetSymbolInfo(target, cancellationToken).Symbol switch
		{
			ILocalSymbol { IsConst: false, IsUsing: false, IsForEach: false, RefKind: RefKind.None or RefKind.Ref } local => local.Type,
			IParameterSymbol { RefKind: RefKind.Ref or RefKind.Out } parameter => parameter.Type,
			IFieldSymbol { IsReadOnly: false, IsConst: false } field => field.Type,
			IPropertySymbol { SetMethod: { IsInitOnly: false } } property => property.Type,
			_ => null,
		};

		ITypeSymbol? resultType = model.GetTypeInfo(dropped, cancellationToken).Type;
		return targetType is not null
			&& resultType is not null
			&& SymbolEqualityComparer.Default.Equals(targetType.WithNullableAnnotation(NullableAnnotation.None), resultType.WithNullableAnnotation(NullableAnnotation.None));
	}

	private static Document Assign(Document document, SyntaxNode root, ExpressionSyntax dropped, ExpressionSyntax target)
	{
		AssignmentExpressionSyntax assignment = SyntaxFactory.AssignmentExpression(
				SyntaxKind.SimpleAssignmentExpression,
				target.WithoutTrivia(),
				SyntaxFactory.Token(SyntaxFactory.TriviaList(SyntaxFactory.Space), SyntaxKind.EqualsToken, SyntaxFactory.TriviaList(SyntaxFactory.Space)),
				dropped.WithoutLeadingTrivia())
			.WithLeadingTrivia(dropped.GetLeadingTrivia());

		return document.WithSyntaxRoot(root.ReplaceNode(dropped, assignment));
	}
}
```

If the Roslyn version referenced by `System.Generators.CodeFixes` has no `ILocalSymbol.IsForEach` or `IsUsing`, reject those locals by syntax instead: a local declared by a `ForEachStatementSyntax` or a `using` declaration (`LocalDeclarationStatementSyntax.UsingKeyword`), found through `local.DeclaringSyntaxReferences`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `LIBS="System.Generators.CodeFixes/System.Generators.CodeFixes.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~DataQueryBuilderResultAnalyzerTests"`
Expected: PASS, `System.Generators.CodeFixes: 0 Warning(s) 0 Error(s)`.

- [ ] **Step 5: Check the code fix ships**

Run: `bash .superpowers/sdd/release-1012/pack.sh` then
`unzip -l /c/Users/Kamersoft/Software/Nugets/Xpandables.Generators.10.1.1.nupkg | grep CodeFixes`
Expected: `analyzers/dotnet/cs/Xpandables.Generators.CodeFixes.dll`. Then delete the packages this step produced so WS9 starts clean: `rm /c/Users/Kamersoft/Software/Nugets/Xpandables.*.10.1.1.*`.

- [ ] **Step 6: Commit**

```bash
git add System.Generators.CodeFixes/DataQueryBuilderResultCodeFix.cs System.Generators.Tests/DataQueryBuilderResultAnalyzerTests.cs
git commit -m "System.Generators: 'Assign the result' code fix for XDQ004 (query = query.Where(...)), Fix All in document, project or solution; not offered for a by-value parameter, where the caller would keep its own builder"
```

### Task 1.3: Documentation and pull request

**Files:**
- Modify: `System.Generators/README.md` (diagnostics table, XDQ004 row), `System.Data/README.md` (the paragraph that mentions XDQ004), `CHANGELOG.md` (Xpandables.Data / Generators paragraph that mentions XDQ004)

- [ ] **Step 1: Update the three documents**

Find each mention: `grep -n "XDQ004" System.Generators/README.md System.Data/README.md CHANGELOG.md`. In each, state: XDQ004 is an **error**; it reports a dropped builder returned by any method — a builder method, an extension, a helper — including through `?.`; the "Assign the result" code fix rewrites `query.Where(...)` into `query = query.Where(...)` (Fix All available) and is not offered for a by-value parameter, where the method must return the builder instead. In the Generators diagnostics table the severity column says `Error`.

- [ ] **Step 2: Full verification of the affected projects**

Run: `LIBS="System.Generators/System.Generators.csproj System.Generators.CodeFixes/System.Generators.CodeFixes.csproj System.Data/System.Data.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: exit 0.

- [ ] **Step 3: Commit, push, pull request, merge**

```bash
git add System.Generators/README.md System.Data/README.md CHANGELOG.md
git commit -m "Docs: XDQ004 is an error, covers extensions and helpers, and has a code fix"
git push -u origin fix/xdq004-dropped-builder
gh pr create --base master --title "XDQ004: a dropped DataQueryBuilder is an error, with a code fix" --body-file - <<'EOF'
- XDQ004 is an error and reports any dropped DataQueryBuilder: builder methods, extensions, helpers, `?.`.
- "Assign the result" code fix (Fix All), not offered for a by-value parameter.
- READMEs, AnalyzerReleases, CHANGELOG.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS2 — Rests timeouts, named options, failure bodies

Branch: `fix/rests-timeouts`.

### Task 2.1: `Timeout` accepts `InfiniteTimeSpan`

**Files:**
- Modify: `System.Rests/RestClientOptions.cs` (`Timeout`, `AttemptTimeout`, their XML docs)
- Test: `System.Rests.Tests/RestClientOptionsTests.cs`

**Interfaces:**
- Produces: `RestClientOptions.Timeout` accepts `System.Threading.Timeout.InfiniteTimeSpan` (no total budget); `AttemptTimeout` is `InfiniteTimeSpan` when `Timeout` is infinite and `PerAttemptTimeout` is not set.

- [ ] **Step 1: Write the failing tests**

```csharp
	[Fact]
	public void Timeout_Infinite_IsAccepted()
	{
		var options = new RestClientOptions { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

		Assert.Equal(System.Threading.Timeout.InfiniteTimeSpan, options.Timeout);
		Assert.Equal(System.Threading.Timeout.InfiniteTimeSpan, options.AttemptTimeout);
	}

	[Fact]
	public void Timeout_Infinite_WithAnExplicitAttemptTimeout_KeepsIt()
	{
		var options = new RestClientOptions
		{
			Timeout = System.Threading.Timeout.InfiniteTimeSpan,
			PerAttemptTimeout = TimeSpan.FromMinutes(2),
			Retry = new RestRetryOptions()
		};

		Assert.Equal(TimeSpan.FromMinutes(2), options.AttemptTimeout);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(-5)]
	public void Timeout_ZeroOrNegative_Throws(int seconds) =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new RestClientOptions { Timeout = TimeSpan.FromSeconds(seconds) });
```

If `RestClientOptionsTests.cs` already has a test asserting that `InfiniteTimeSpan` throws, delete it.

- [ ] **Step 2: Run to verify they fail**

Run: `LIBS="" TESTS="System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~RestClientOptionsTests"`
Expected: FAIL — `ArgumentOutOfRangeException` for `InfiniteTimeSpan`.

- [ ] **Step 3: Implement**

```csharp
    public TimeSpan Timeout
    {
        get;
        set
        {
            // InfiniteTimeSpan: no budget of the client's own (HttpClient.Timeout still applies).
            if (value != System.Threading.Timeout.InfiniteTimeSpan)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxTimeout);
            }

            field = value;
        }
    } = TimeSpan.FromSeconds(30);
```

In `AttemptTimeout`, after the `PerAttemptTimeout` branch and before computing `attempts`:

```csharp
            // No overall budget to divide: one attempt is as long as the whole request.
            if (Timeout == System.Threading.Timeout.InfiniteTimeSpan)
            {
                return System.Threading.Timeout.InfiniteTimeSpan;
            }
```

XML doc of `Timeout`: add "`Timeout.InfiniteTimeSpan` removes the client's own budget; `HttpClient.Timeout` (100 s by default) still applies, set it as well for a long-running client." XML doc of `AttemptTimeout`: add "`InfiniteTimeSpan` when `Timeout` is infinite and `PerAttemptTimeout` is not set."

- [ ] **Step 4: Run to verify they pass**

Same command as Step 2. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add System.Rests/RestClientOptions.cs System.Rests.Tests/RestClientOptionsTests.cs
git commit -m "System.Rests: RestClientOptions.Timeout accepts InfiniteTimeSpan (no budget of the client's own); AttemptTimeout is then infinite unless PerAttemptTimeout is set"
```

### Task 2.2: The derived attempt timeout applies to retried methods only

**Files:**
- Modify: `System.Rests/DependencyInjection/IRestsExtensions.cs:165-176`
- Test: `System.Rests.Tests/RestResilienceTests.cs`

**Interfaces:**
- Consumes: `RestClientOptions.AttemptTimeout`, `RestRetryOptions.RetryableMethods`.
- Produces: per request, the resilience timeout is `AttemptTimeout` for a method in `RetryableMethods` when `Retry` is set; otherwise `PerAttemptTimeout` when set; otherwise none (`InfiniteTimeSpan`, Polly disables the strategy for that execution).

- [ ] **Step 1: Write the failing tests**

Add to `RestResilienceTests.cs`:

```csharp
	[Fact]
	public async Task NonRetriedMethod_IsNotCutByTheDerivedAttemptTimeout()
	{
		// Timeout 4 s with 3 retries: a retried method gets 1 s per attempt. A POST is never retried: it keeps the 4 s.
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			await Task.Delay(TimeSpan.FromSeconds(2), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(4);
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new UploadPingRequest());

		Assert.Equal(HttpStatusCode.OK, response.Result.StatusCode);
	}

	[Fact]
	public async Task RetriedMethod_IsCutByTheDerivedAttemptTimeout()
	{
		int calls = 0;
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			calls++;
			await Task.Delay(TimeSpan.FromSeconds(2), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(4);
			options.Retry = new RestRetryOptions { MaxRetryAttempts = 3, Delay = TimeSpan.Zero, JitterFactor = 0 };
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new PingByIdRequest());

		Assert.NotEqual(HttpStatusCode.OK, response.Result.StatusCode);
		Assert.True(calls > 1);
	}

	[Fact]
	public async Task ExplicitPerAttemptTimeout_AppliesToEveryMethod()
	{
		var handler = new RestClientBehaviourTests.StubHandler(async token =>
		{
			await Task.Delay(TimeSpan.FromSeconds(3), token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		});

		using ServiceProvider provider = ResilientClient(handler, options =>
		{
			options.Timeout = TimeSpan.FromSeconds(10);
			options.PerAttemptTimeout = TimeSpan.FromSeconds(1);
		});

		RestResponse response = await provider.GetRequiredService<IRestClient>().SendAsync(new UploadPingRequest());

		Assert.Equal(HttpStatusCode.GatewayTimeout, response.Result.StatusCode);
	}

	private static ServiceProvider ResilientClient(HttpMessageHandler handler, Action<RestClientOptions> configure)
	{
		var services = new ServiceCollection();
		services.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(
			new JsonSerializerOptions { TypeInfoResolver = RestClientTestsJsonContext.Default }));
		services.Configure(configure);
		services.AddXRestClientWithResilience((_, http) => http.BaseAddress = new Uri("http://stub/"))
			.ConfigurePrimaryHttpMessageHandler(() => handler);
		return services.BuildServiceProvider();
	}
```

And, at the end of the file (namespace `System.Rests.Tests`):

```csharp
/// <summary>A POST without body: a method that is never retried.</summary>
[RestPost("/upload")]
public sealed partial class UploadPingRequest : IRestRequest;
```

- [ ] **Step 2: Run to verify they fail**

Run: `LIBS="" TESTS="System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~RestResilienceTests"`
Expected: `NonRetriedMethod_IsNotCutByTheDerivedAttemptTimeout` FAILS (504 after 1 s); the other two pass.

- [ ] **Step 3: Implement**

Replace the per-attempt timeout block (`IRestsExtensions.cs:165-176`) with:

```csharp
				// Per-attempt timeout, shorter than the client's overall budget, which the RestClient enforces with its own
				// linked CancellationTokenSource (options.Timeout). The derived value (AttemptTimeout) shares that budget
				// between the attempts a retry may make, so it applies only to a method that is retried; a method that is
				// never retried (a POST, a PATCH) has one attempt, which keeps the whole budget unless PerAttemptTimeout sets
				// one. Without a retry and without a PerAttemptTimeout no timeout strategy is added: a second timer for the
				// client's own limit would limit nothing.
				TimeSpan? explicitAttempt = options.PerAttemptTimeout is { } perAttempt && perAttempt > TimeSpan.Zero ? perAttempt : null;
				if (options.Retry is not null || explicitAttempt is not null)
				{
					RestRetryOptions? retryOptions = options.Retry;
					TimeSpan attemptTimeout = options.AttemptTimeout;
					resilienceBuilder.AddTimeout(new HttpTimeoutStrategyOptions
					{
						TimeoutGenerator = args =>
						{
							bool retried = retryOptions is not null
								&& args.Context.GetRequestMessage() is { } message
								&& retryOptions.RetryableMethods.Contains(message.Method.Method, StringComparer.OrdinalIgnoreCase);

							// InfiniteTimeSpan: Polly applies no timeout to this execution.
							return ValueTask.FromResult(retried ? attemptTimeout : explicitAttempt ?? System.Threading.Timeout.InfiniteTimeSpan);
						}
					});
				}
```

`HttpTimeoutStrategyOptions` is in `Microsoft.Extensions.Http.Resilience` (already referenced by the file); `GetRequestMessage` is the extension the retry's `ShouldHandle` already uses.

- [ ] **Step 4: Run to verify they pass**

Same command as Step 2. Expected: PASS (all of `RestResilienceTests`).

- [ ] **Step 5: Commit**

```bash
git add System.Rests/DependencyInjection/IRestsExtensions.cs System.Rests.Tests/RestResilienceTests.cs
git commit -m "System.Rests: the derived attempt timeout applies to retried methods only — a POST or PATCH, never retried, keeps the whole budget unless PerAttemptTimeout is set"
```

### Task 2.3: A named client's options start from the shared ones

**Files:**
- Create: `System.Rests/RestClientOptionsFactory.cs`
- Modify: `System.Rests/RestClientOptions.cs` (internal `Copy()`), `System.Rests/DependencyInjection/IRestsExtensions.cs:336-337` (`AddXRestDefaults`)
- Test: `System.Rests.Tests/RestRegistrationTests.cs`

**Interfaces:**
- Produces: `IOptionsMonitor<RestClientOptions>.Get(name)` for a name other than `Options.DefaultName` = a copy of the default-named options, then the configuration of that name (and `ConfigureAll` again).

- [ ] **Step 1: Write the failing tests**

```csharp
	[Fact]
	public void NamedClient_StartsFromTheSharedOptions()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.Timeout = TimeSpan.FromSeconds(60));
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		RestClientOptions billing = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>().Get("billing");

		Assert.Equal(TimeSpan.FromSeconds(60), billing.Timeout);
	}

	[Fact]
	public void NamedConfiguration_OverridesTheSharedOne_AndStaysWithItsName()
	{
		var services = new ServiceCollection();
		services.Configure<RestClientOptions>(options => options.Timeout = TimeSpan.FromSeconds(60));
		services.ConfigureXRestClientOptions("billing", options => options.Timeout = TimeSpan.FromSeconds(5));
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		services.AddXRestClient("search", (_, http) => http.BaseAddress = new Uri("http://search/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		IOptionsMonitor<RestClientOptions> monitor = provider.GetRequiredService<IOptionsMonitor<RestClientOptions>>();

		Assert.Equal(TimeSpan.FromSeconds(5), monitor.Get("billing").Timeout);
		Assert.Equal(TimeSpan.FromSeconds(60), monitor.Get("search").Timeout);
		Assert.Equal(TimeSpan.FromSeconds(60), monitor.Get(Options.DefaultName).Timeout);
	}
```

(Add `using Microsoft.Extensions.Options;` to the test file if absent. `services.AddXRestClient("billing", …)` stands for the named registration `NamedClients_AreEachReachableByName` (line 13 of the same file) already uses: write it exactly as that test does, with its generic arguments and the composers/serializer registrations it adds. The same applies to Task 2.4's test.)

- [ ] **Step 2: Run to verify they fail**

Run: `LIBS="" TESTS="System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~RestRegistrationTests"`
Expected: FAIL — `billing.Timeout` is 30 s.

- [ ] **Step 3: Implement**

In `RestClientOptions.cs`, add inside the class:

```csharp
    /// <summary>A copy whose own members can be set without touching this instance.</summary>
    internal RestClientOptions Copy() => new()
    {
        Timeout = Timeout,
        PerAttemptTimeout = PerAttemptTimeout,
        Retry = Retry,
        CircuitBreaker = CircuitBreaker,
        EnableLogging = EnableLogging,
        LogLevel = LogLevel,
        LogRequestBody = LogRequestBody,
        LogResponseBody = LogResponseBody,
        MaxLoggedBodyLength = MaxLoggedBodyLength,
    };
```

`System.Rests/RestClientOptionsFactory.cs` (license header first):

```csharp
using Microsoft.Extensions.Options;

namespace System.Rests;

/// <summary>
/// Builds the <see cref="RestClientOptions"/> of a named client from the options every client shares: a copy of the
/// default-named options, then the configuration of its name. <c>services.Configure&lt;RestClientOptions&gt;(...)</c> thus
/// reaches every client, and <c>ConfigureXRestClientOptions(name, ...)</c> overrides it for one. A
/// <c>ConfigureAll</c> action runs for the shared options and again for the named ones: it is expected to assign values.
/// </summary>
internal sealed class RestClientOptionsFactory(
	IEnumerable<IConfigureOptions<RestClientOptions>> setups,
	IEnumerable<IPostConfigureOptions<RestClientOptions>> postConfigures,
	IEnumerable<IValidateOptions<RestClientOptions>> validations)
	: OptionsFactory<RestClientOptions>(setups, postConfigures, validations)
{
	/// <inheritdoc/>
	protected override RestClientOptions CreateInstance(string name) =>
		name == Microsoft.Extensions.Options.Options.DefaultName
			? base.CreateInstance(name)
			: Create(Microsoft.Extensions.Options.Options.DefaultName).Copy();
}
```

`AddXRestDefaults` (`IRestsExtensions.cs:336`):

```csharp
	private static IServiceCollection AddXRestDefaults(this IServiceCollection services)
	{
		services.TryAddTransient<IOptionsFactory<RestClientOptions>, RestClientOptionsFactory>();
		return services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory();
	}
```

(`TryAddTransient` is `Microsoft.Extensions.DependencyInjection.Extensions`; `IOptionsFactory<>` is `Microsoft.Extensions.Options` — use the file's existing alias style `Options.IOptionsFactory<RestClientOptions>` if the file qualifies Options types.)

- [ ] **Step 4: Run to verify they pass**

Same command as Step 2, then the whole Rests test project:
`LIBS="System.Rests/System.Rests.csproj" TESTS="System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Rests/RestClientOptions.cs System.Rests/RestClientOptionsFactory.cs System.Rests/DependencyInjection/IRestsExtensions.cs System.Rests.Tests/RestRegistrationTests.cs
git commit -m "System.Rests: a named client's options start from the options every client shares, then take the configuration of their name"
```

### Task 2.4: Named clients are keyed only

**Files:**
- Modify: `System.Rests/DependencyInjection/IRestsExtensions.cs:448-453,494-501` and their XML docs
- Test: `System.Rests.Tests/RestRegistrationTests.cs`

**Interfaces:**
- Produces: `AddXRestClient<TRestClient>(name, …)` and `AddXRestClient<TService, TRestClient>(name, …)` register a named `HttpClient` and the keyed client only; `GetService<IRestClient>()` does not return a named client.

- [ ] **Step 1: Write the failing test**

```csharp
	[Fact]
	public void NamedClient_IsNotRegisteredUnkeyed()
	{
		var services = new ServiceCollection();
		services.AddXRestClient("billing", (_, http) => http.BaseAddress = new Uri("http://billing/"));
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Null(provider.GetService<IRestClient>());
		Assert.NotNull(provider.GetRequiredKeyedService<IRestClient>("billing"));
	}
```

- [ ] **Step 2: Run to verify it fails**

Run: `LIBS="" TESTS="System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~NamedClient_IsNotRegisteredUnkeyed"`
Expected: FAIL — an unkeyed `IRestClient` is resolved.

- [ ] **Step 3: Implement**

Line 453:

```csharp
		AddNamedClient<IRestClient, TRestClient>(services.AddXRestDefaults().AddHttpClient(name, configureClient));
```

Line 501:

```csharp
		AddNamedClient<TRestClientService, TRestClient>(services.AddXRestDefaults().AddHttpClient(name, configureClient));
```

In the XML docs of both overloads, replace any wording about resolving the service type with: "The client is registered keyed by <paramref name="name"/> only: resolve it with `GetRequiredKeyedService<TService>(name)` or `[FromKeyedServices(name)]`."

- [ ] **Step 4: Run the Rests tests**

`LIBS="System.Rests/System.Rests.csproj" TESTS="System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: PASS. A test that resolved a named client unkeyed is wrong by this design: change it to `GetRequiredKeyedService`.

- [ ] **Step 5: Commit**

```bash
git add System.Rests/DependencyInjection/IRestsExtensions.cs System.Rests.Tests
git commit -m "System.Rests: a named client is registered keyed by its name only — no unkeyed typed client mixing the named pipeline with the shared options"
```

### Task 2.5: Documentation of timeouts and named clients

**Files:**
- Modify: `System.Rests/README.md` (lines 28, 640-702 region), `System.Rests/DependencyInjection/IRestsExtensions.cs` (XML at 542-620), `CHANGELOG.md` (Xpandables.Rests paragraph)

- [ ] **Step 1: Correct every statement**

- README line 28: `- Retry (idempotent methods only, Retry-After honoured), circuit breaker, and a per-attempt timeout for retried methods.`
- README line 648: replace "and always a per-attempt timeout" with "and, when a retry or `PerAttemptTimeout` is set, a per-attempt timeout: `AttemptTimeout` for a method that is retried, `PerAttemptTimeout` (when set) for the others, none otherwise".
- README options table (lines 665-666): `Timeout` row adds "`Timeout.InfiniteTimeSpan`: no budget of the client's own (set `HttpClient.Timeout` too)"; `PerAttemptTimeout` row: "Timeout of one attempt, for every method; without it a retried method gets `AttemptTimeout` and the others the whole budget".
- README, named clients section: "A named client's options start from the options every client shares (`services.Configure<RestClientOptions>` or `ConfigureXRestClientOptions(configure)`), then take `ConfigureXRestClientOptions(name, configure)`. It is registered keyed by its name only."
- Add a "Long-running requests" paragraph:

```markdown
### Long-running requests

An upload or a slow report needs a budget longer than the 30 s default. Give the client a name and its own options:

```csharp
builder.Services.ConfigureXRestClientOptions("reports", options => options.Timeout = TimeSpan.FromMinutes(10));
builder.Services.AddXRestClientWithResilience("reports", (_, http) =>
{
    http.BaseAddress = new Uri("https://reports.example.com");
    http.Timeout = TimeSpan.FromMinutes(10);
});
```

`Timeout.InfiniteTimeSpan` removes the client's own budget; `HttpClient.Timeout` (100 s by default) still applies.
```

- The four XML summaries at `IRestsExtensions.cs:542,562,583,612`: "(retry, circuit breaker, and a per-attempt timeout for retried methods)"; the remarks at 551/570/591/620: "`RestClientOptions.AttemptTimeout` per attempt of a retried method".
- CHANGELOG, Xpandables.Rests paragraph: describe the per-attempt timeout for retried methods, `InfiniteTimeSpan`, named options starting from the shared ones, keyed named clients.

- [ ] **Step 2: Check nothing else says "always"**

Run: `grep -rn "always a per-attempt\|always.*per-attempt" System.Rests README.md CHANGELOG.md`
Expected: no output.

- [ ] **Step 3: Commit**

```bash
git add System.Rests/README.md System.Rests/DependencyInjection/IRestsExtensions.cs CHANGELOG.md
git commit -m "Docs (Rests): per-attempt timeout for retried methods, InfiniteTimeSpan, long-running clients, named options and keyed named clients"
```

### Task 2.6: Failure bodies are read once, as UTF-8

**Files:**
- Modify: `System.Net/Results/ResultExtensions.cs` (split `TryParseProblemDetails`, add `ToResult(this ReadOnlySpan<byte>)`)
- Modify: `System.Rests/ResponseBuilders/RestResponseFailureComposer.cs:42-72`
- Test: `System.Net.Tests/ProblemDetailsReadTests.cs`, `System.Rests.Tests/RestClientCorrectnessTests.cs`

**Interfaces:**
- Produces: `public static Result ToResult(this ReadOnlySpan<byte> utf8Content)` in `System.Results.ResultExtensions` (same class as `ToResult(this string)`), same semantics as `ToResult(string)`; the status prefix of a text message (`"400: {...}"`) is only read by the string overload.

- [ ] **Step 1: Write the failing tests**

`System.Net.Tests/ProblemDetailsReadTests.cs`:

```csharp
	[Fact]
	public void Utf8ProblemDetails_ReadsLikeTheString()
	{
		const string json = """{"type":"https://httpstatuses.io/409","title":"Conflit","status":409,"detail":"Déjà payé","errors":{"Amount":["Montant épuisé"]},"MissingAmount":"12.50"}""";

		Result fromBytes = ((ReadOnlySpan<byte>)Text.Encoding.UTF8.GetBytes(json)).ToResult();
		Result fromString = json.ToResult();

		Assert.Equal(fromString.StatusCode, fromBytes.StatusCode);
		Assert.Equal("Conflit", fromBytes.Title);
		Assert.Equal("Déjà payé", fromBytes.Detail);
		Assert.Equal(fromString.Errors, fromBytes.Errors);
		Assert.Equal(fromString.Extensions, fromBytes.Extensions);
	}

	[Fact]
	public void Utf8PlainText_IsTheFailureMessage()
	{
		Result result = ((ReadOnlySpan<byte>)"Service indisponible"u8).ToResult();

		Assert.Equal("Service indisponible".ToResult(), result);
	}
```

`System.Rests.Tests/RestClientCorrectnessTests.cs` (it has the stub-client helpers; reuse `RestClientBehaviourTests.Client` and `StubHandler`):

```csharp
	[Fact]
	public async Task FailureBody_LongerThanTheLimit_IsTruncatedInTheMessage()
	{
		string body = new('x', 10_000);
		IRestClient client = RestClientBehaviourTests.Client(new RestClientBehaviourTests.StubHandler(_ =>
			new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent(body) }));

		RestResponse response = await client.SendAsync(new PingByIdRequest());

		Assert.Equal(HttpStatusCode.BadGateway, response.Result.StatusCode);
		string message = response.Result.Exception!.Message;
		Assert.EndsWith("…[truncated]", message, StringComparison.Ordinal);
		Assert.True(message.Length < 4096 + 200);
	}
```

If `Result.Exception` is not the member name holding the exception, use the member `RestResponseFailureComposer` sets through `WithException` (read `System.Net/Results/Result.cs`).

- [ ] **Step 2: Run to verify they fail**

Run: `LIBS="" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ProblemDetailsReadTests"`
Expected: build error — no `ToResult` on `ReadOnlySpan<byte>`.

- [ ] **Step 3: Implement in System.Net**

In `ResultExtensions.cs`:

1. Rename the body of `TryParseProblemDetails(string message, out …)` after the UTF-8 encoding into a new method `TryParseProblemDetailsUtf8(ReadOnlySpan<byte> json, string? message, out HttpStatusCode statusCode, out string title, out string detail, out ElementCollection? errors, out Uri? location, out ElementCollection? extensions)`. It contains everything from `var reader = new Utf8JsonReader(json);` to `return true;`, with the `catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) { return false; }`. Inside it, the status fallback becomes:

```csharp
			statusCode = found[StatusField] != 0 && TryGetStatusCode(json[fields[StatusField]], out HttpStatusCode parsedStatusCode)
				? parsedStatusCode
				: message is not null && TryExtractStatusCodeFromPrefix(message, out HttpStatusCode prefixStatusCode)
					? prefixStatusCode
					: HttpStatusCode.BadRequest;
```

and it initializes all `out` parameters first, as the string method does today.

2. `TryParseProblemDetails(string message, …)` keeps its payload extraction and pooled buffer, and calls `TryParseProblemDetailsUtf8(buffer.AsSpan(0, written), message, out …)` inside its `try`, clearing and returning the buffer in its `finally` as today. Its own `catch` keeps only `EncoderFallbackException` (text that is not valid UTF-16): `catch (ArgumentException) { return false; }`.

3. Add the public overload and its result construction (shared with `ToResult(string)` through a private `FromProblemDetails(...)` that builds the `Result` from the parsed values):

```csharp
	/// <summary>
	/// Creates a <see cref="Result"/> from UTF-8 content: a problem-details JSON object, read without decoding it to a
	/// string first, or any other text, which becomes the failure message.
	/// </summary>
	/// <param name="utf8Content">The content, in UTF-8.</param>
	/// <returns>A <see cref="Result"/> containing the parsed status, title, detail, errors and extensions when available.</returns>
	public static Result ToResult(this ReadOnlySpan<byte> utf8Content)
	{
		ReadOnlySpan<byte> json = utf8Content.StartsWith("\uFEFF"u8) ? utf8Content[3..] : utf8Content;
		json = json.TrimStart(" \t\r\n"u8);

		if (json.Length > 0 && json[0] == (byte)'{'
			&& TryParseProblemDetailsUtf8(json, message: null, out HttpStatusCode statusCode, out string title, out string detail,
				out ElementCollection? errors, out Uri? location, out ElementCollection? extensions))
		{
			return FromProblemDetails(statusCode, title, detail, errors, location, extensions);
		}

		return Text.Encoding.UTF8.GetString(utf8Content).ToResult();
	}
```

`ToResult(string)` returns `FromProblemDetails(...)` in place of its object initializer.

- [ ] **Step 4: Implement in System.Rests**

`RestResponseFailureComposer.ComposeAsync`:

```csharp
		RestResponses.EnsureCanCompose(this, context);
		HttpResponseMessage response = context.Message;

		// Read once, as bytes: parsed as UTF-8, and only the part the message shows is decoded.
		byte[] body = response.Content is null
			? []
			: await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

		Result result = body.Length == 0
			? Result.Failure(response.StatusCode)
			: ((ReadOnlySpan<byte>)body).ToResult().WithStatusCode(response.StatusCode);

		string prefix = $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}).";
		string exceptionMessage = body.Length == 0 ? prefix : $"{prefix} {Excerpt(body)}";

		var exception = new HttpRequestException(exceptionMessage, inner: null, statusCode: response.StatusCode);

		return RestResponses.Create(response, result.WithException(exception));
	}

	// The body as text, at most _maxBodyLength characters: at most 3 bytes per character (4 for a surrogate pair, which is
	// two characters) are decoded, so an unbounded body is never decoded whole.
	private string Excerpt(ReadOnlySpan<byte> body)
	{
		int decoded = (int)Math.Min(body.Length, ((long)_maxBodyLength + 1) * 3);
		string text = Text.Encoding.UTF8.GetString(body[..decoded]);
		return decoded == body.Length && text.Length <= _maxBodyLength
			? text
			: $"{text.AsSpan(0, Math.Min(text.Length, _maxBodyLength))}…[truncated]";
	}
```

- [ ] **Step 5: Run the tests**

`LIBS="System.Net/System.Net.csproj System.Rests/System.Rests.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: PASS, 0 warnings (every existing problem-details test still passes).

- [ ] **Step 6: Commit**

```bash
git add System.Net/Results/ResultExtensions.cs System.Net.Tests/ProblemDetailsReadTests.cs System.Rests/ResponseBuilders/RestResponseFailureComposer.cs System.Rests.Tests/RestClientCorrectnessTests.cs
git commit -m "System.Net: ToResult(ReadOnlySpan<byte>) reads problem details from UTF-8 without decoding them; System.Rests reads a failure body once, as bytes, and decodes only the excerpt of its message"
```

### Task 2.7: Verification and pull request

- [ ] **Step 1: Verify**

`LIBS="System.Net/System.Net.csproj System.Rests/System.Rests.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
then `bash .superpowers/sdd/release-1012/aot.sh`
Expected: both exit 0.

- [ ] **Step 2: Push, pull request, merge**

```bash
git push -u origin fix/rests-timeouts
gh pr create --base master --title "Rests: timeouts per method, InfiniteTimeSpan, named options and keyed named clients, UTF-8 failure bodies" --body-file - <<'EOF'
- The derived attempt timeout applies to retried methods only; POST/PATCH keep the whole budget.
- `RestClientOptions.Timeout` accepts `InfiniteTimeSpan`.
- A named client's options start from the shared ones; named clients are keyed only.
- `ToResult(ReadOnlySpan<byte>)`; failure bodies read once as bytes.
- README and XML docs corrected (no "always a per-attempt timeout").

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS3 — Pagination wire contract

Branch: `fix/pagination-contract`.

### Task 3.1: Four camelCase members, always written

**Files:**
- Modify: `System.AsyncPaged/System.Text.Json/PaginationJson.cs` (whole file), its callers (`grep -rn "PaginationJson\.\(Write\|Read\)" --include=*.cs System.AsyncPaged AspNetCore.AsyncPaged System.Rests`)
- Test: `System.AsyncPaged.Tests/PaginationJsonTests.cs`

**Interfaces:**
- Produces: `PaginationJson.Write(Utf8JsonWriter writer, in Pagination pagination)` and `PaginationJson.Read(ReadOnlySpan<byte> json)` — the `JsonSerializerOptions` parameter is removed from both. The body is always `"pagination":{"totalCount":<int|null>,"pageSize":<int>,"currentPage":<int>,"continuationToken":<string|null>}`.

- [ ] **Step 1: Rewrite the tests**

In `PaginationJsonTests.cs`, update the class summary to: "The pagination of a paged JSON body: a fixed contract — `totalCount`, `pageSize`, `currentPage`, `continuationToken`, always written, whatever the items' options — read back with any casing." Replace `TheNamingPolicyOfTheOptions_NamesTheMembers_AndReadsThemBack`, `WhenWritingNull_LeavesOutTheNulls` and `WhenWritingDefault_LeavesOutTheNullsAndTheZeros` with:

```csharp
	[Fact]
	public async Task TheMembers_AreCamelCase_WhateverTheNamingPolicy()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

		string json = await SerializeAsync(typeInfo, s_pagination);

		Assert.Equal("""{"pagination":{"totalCount":3,"pageSize":2,"currentPage":1,"continuationToken":"next"},"items":[1,2]}""", json);
		Assert.Equal(s_pagination, await ReadPaginationAsync(json, typeInfo));
	}

	[Fact]
	public async Task TheNulls_AreWritten_WhateverTheIgnoreCondition()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

		string json = await SerializeAsync(typeInfo, Pagination.Create(2, 1));

		Assert.Equal("""{"pagination":{"totalCount":null,"pageSize":2,"currentPage":1,"continuationToken":null},"items":[1,2]}""", json);
		Assert.Equal(Pagination.Create(2, 1), await ReadPaginationAsync(json, typeInfo));
	}

	[Fact]
	public async Task TheZeros_AreWritten_WhateverTheIgnoreCondition()
	{
		JsonTypeInfo<int> typeInfo = TypeInfo(new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault });

		string json = await SerializeAsync(typeInfo, Pagination.FromTotalCount(0));

		Assert.Equal("""{"pagination":{"totalCount":0,"pageSize":0,"currentPage":0,"continuationToken":null},"items":[1,2]}""", json);
		Assert.Equal(Pagination.FromTotalCount(0), await ReadPaginationAsync(json, typeInfo));
	}

	[Fact]
	public async Task OtherCasings_AreRead()
	{
		const string json = """{"pagination":{"TotalCount":3,"PAGESIZE":2,"currentpage":1,"ContinuationToken":"next"},"items":[1,2]}""";

		Assert.Equal(s_pagination, await ReadPaginationAsync(json, PagedIntContext.Default.Int32));
	}
```

Keep `WithoutANamingPolicy_TheMembersAreCamelCase` and `TheEncoderOfTheOptions_EncodesTheToken` (the token's value is still written by the writer with the options' encoder).

- [ ] **Step 2: Run to verify they fail**

Run: `LIBS="" TESTS="System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~PaginationJsonTests"`
Expected: FAIL — snake_case names, nulls and zeros left out.

- [ ] **Step 3: Implement**

`PaginationJson.cs` keeps its license header and usings (`System.Text.Encodings.Web` and `ConditionalWeakTable` go). New class:

```csharp
/// <summary>
/// The <c>pagination</c> of a paged JSON body, a contract fixed for every client and server whatever their serializer
/// options: <c>totalCount</c> (a number or null), <c>pageSize</c>, <c>currentPage</c> (numbers) and
/// <c>continuationToken</c> (a string or null), all four always written. Reading matches the names in any casing, skips
/// other members, and reads a missing member as its default (a null total, a zero page size or page).
/// </summary>
internal static class PaginationJson
{
	private static readonly JsonEncodedText TotalCount = JsonEncodedText.Encode("totalCount");
	private static readonly JsonEncodedText PageSize = JsonEncodedText.Encode("pageSize");
	private static readonly JsonEncodedText CurrentPage = JsonEncodedText.Encode("currentPage");
	private static readonly JsonEncodedText ContinuationToken = JsonEncodedText.Encode("continuationToken");

	/// <summary>Writes <paramref name="pagination"/> as a JSON object.</summary>
	internal static void Write(Utf8JsonWriter writer, in Pagination pagination)
	{
		writer.WriteStartObject();

		if (pagination.TotalCount is { } totalCount)
		{
			writer.WriteNumber(TotalCount, totalCount);
		}
		else
		{
			writer.WriteNull(TotalCount);
		}

		writer.WriteNumber(PageSize, pagination.PageSize);
		writer.WriteNumber(CurrentPage, pagination.CurrentPage);

		if (pagination.ContinuationToken is { } continuationToken)
		{
			writer.WriteString(ContinuationToken, continuationToken);
		}
		else
		{
			writer.WriteNull(ContinuationToken);
		}

		writer.WriteEndObject();
	}

	/// <summary>Reads the pagination from <paramref name="json"/>, one complete JSON value; null is
	/// <see cref="Pagination.Empty"/>.</summary>
	/// <exception cref="JsonException">The value is not an object, or a member has the wrong type.</exception>
	/// <exception cref="ArgumentOutOfRangeException">A count is negative (<see cref="Pagination.Create"/>).</exception>
	internal static Pagination Read(ReadOnlySpan<byte> json)
	{
		var reader = new Utf8JsonReader(json, isFinalBlock: true, state: default);
		_ = reader.Read();

		if (reader.TokenType == JsonTokenType.Null)
		{
			return Pagination.Empty;
		}

		if (reader.TokenType != JsonTokenType.StartObject)
		{
			throw new JsonException($"The \"pagination\" of a paged JSON body must be an object; found a {reader.TokenType} value.");
		}

		int? totalCount = null;
		int pageSize = 0;
		int currentPage = 0;
		string? continuationToken = null;

		while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
		{
			Member member = Match(ref reader);
			_ = reader.Read();

			switch (member)
			{
				case Member.TotalCount:
					totalCount = reader.TokenType == JsonTokenType.Null ? null : ReadCount(ref reader, "totalCount");
					break;
				case Member.PageSize:
					pageSize = ReadCount(ref reader, "pageSize");
					break;
				case Member.CurrentPage:
					currentPage = ReadCount(ref reader, "currentPage");
					break;
				case Member.ContinuationToken:
					continuationToken = reader.TokenType switch
					{
						JsonTokenType.Null => null,
						JsonTokenType.String => reader.GetString(),
						_ => throw new JsonException(
							$"The pagination's \"continuationToken\" must be a string or null; found a {reader.TokenType} value.")
					};
					break;
				default:
					reader.Skip();
					break;
			}
		}

		return Pagination.Create(pageSize, currentPage, continuationToken, totalCount);
	}

	private static int ReadCount(ref Utf8JsonReader reader, string name) =>
		reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int value)
			? value
			: throw new JsonException(reader.TokenType == JsonTokenType.Number
				? $"The pagination's \"{name}\" must be a whole number that fits in 32 bits; found {Encoding.UTF8.GetString(reader.ValueSpan)}."
				: $"The pagination's \"{name}\" must be a whole number; found a {reader.TokenType} value.");

	/// <summary>The member the current property name stands for: the exact name first, then any casing.</summary>
	private static Member Match(ref Utf8JsonReader reader)
	{
		if (reader.ValueTextEquals("totalCount"u8))
		{
			return Member.TotalCount;
		}

		if (reader.ValueTextEquals("pageSize"u8))
		{
			return Member.PageSize;
		}

		if (reader.ValueTextEquals("currentPage"u8))
		{
			return Member.CurrentPage;
		}

		if (reader.ValueTextEquals("continuationToken"u8))
		{
			return Member.ContinuationToken;
		}

		string name = reader.GetString()!;
		return name.Equals("totalCount", StringComparison.OrdinalIgnoreCase) ? Member.TotalCount
			: name.Equals("pageSize", StringComparison.OrdinalIgnoreCase) ? Member.PageSize
			: name.Equals("currentPage", StringComparison.OrdinalIgnoreCase) ? Member.CurrentPage
			: name.Equals("continuationToken", StringComparison.OrdinalIgnoreCase) ? Member.ContinuationToken
			: Member.None;
	}

	private enum Member
	{
		None,
		TotalCount,
		PageSize,
		CurrentPage,
		ContinuationToken
	}
}
```

Remove the usings the file no longer needs (`System.Runtime.CompilerServices`, `System.Text.Encodings.Web`; IDE0005 fails the build otherwise). Update every caller found by the grep of **Files**: remove the options argument (`PaginationJson.Write(writer, pagination)` at `JsonSerializerExtensions.cs:238`; `PaginationJson.Read(json)` at each read site).

- [ ] **Step 4: Run the AsyncPaged and Rests tests**

`LIBS="System.AsyncPaged/System.AsyncPaged.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj" TESTS="System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj AspNetCore.AsyncPaged.Tests/AspNetCore.AsyncPaged.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: PASS, 0 warnings. A test asserting a policy-following name or a left-out member asserts the old behaviour: change its expected JSON to the contract.

- [ ] **Step 5: Documentation**

Run `grep -n -i "naming policy\|DefaultIgnoreCondition\|pagination" System.AsyncPaged/README.md AspNetCore.AsyncPaged/README.md` and, where the README describes the body, state the contract: `{"pagination":{"totalCount":…,"pageSize":…,"currentPage":…,"continuationToken":…},"items":[…]}`, the four pagination members always written in camelCase whatever the serializer options (the items follow the options), read back in any casing. Add the same sentence to the AsyncPaged paragraph of `CHANGELOG.md`.

- [ ] **Step 6: Commit, pull request, merge**

```bash
git add System.AsyncPaged AspNetCore.AsyncPaged System.AsyncPaged.Tests AspNetCore.AsyncPaged.Tests System.Rests CHANGELOG.md
git commit -m "System.AsyncPaged: the pagination of a paged body is a fixed contract — totalCount, pageSize, currentPage, continuationToken, always written in camelCase whatever the serializer options, read in any casing"
git push -u origin fix/pagination-contract
gh pr create --base master --title "AsyncPaged: fixed pagination wire contract" --body-file - <<'EOF'
The four pagination members are always written, in camelCase, whatever the items' naming policy or ignore condition: every client (any version, any options) reads them. Reading accepts any casing.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS4 — Dates read back, `Result` flags

Branch: `feat/net-date-converters`.

### Task 4.1: `DateOnlyJsonConverter` and `TimeOnlyJsonConverter`

**Files:**
- Create: `System.Net/DateOnlyJsonConverter.cs`, `System.Net/TimeOnlyJsonConverter.cs` (namespace `System`)
- Test: `System.Net.Tests/DateTimeJsonConverterTests.cs` (new)

**Interfaces:**
- Produces: `public sealed class DateOnlyJsonConverter(CultureInfo culture) : JsonConverter<DateOnly>` and `public sealed class TimeOnlyJsonConverter(CultureInfo culture) : JsonConverter<TimeOnly>`. Write ISO 8601 (`yyyy-MM-dd`; `HH:mm:ss.FFFFFFF`). Read ISO 8601 first, then the format of `culture`. Property names (dictionary keys) are handled the same way. `Nullable<T>` is covered by System.Text.Json through the converter of `T`.

- [ ] **Step 1: Write the failing tests**

`System.Net.Tests/DateTimeJsonConverterTests.cs`:

```csharp
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Net.Tests;

/// <summary>Dates and times written as ISO 8601 and read back from ISO 8601 or from the format of a given culture — the
/// format persisted by applications that wrote them with that culture.</summary>
public sealed class DateTimeJsonConverterTests
{
	private static readonly JsonSerializerOptions s_french = Options(CultureInfo.GetCultureInfo("fr-FR"));

	[Fact]
	public void Date_IsWrittenIso() =>
		Assert.Equal("\"1990-05-15\"", JsonSerializer.Serialize(new DateOnly(1990, 5, 15), s_french));

	[Theory]
	[InlineData("\"1990-05-15\"")]
	[InlineData("\"15/05/1990\"")]
	public void Date_IsReadFromIsoOrTheCulture(string json) =>
		Assert.Equal(new DateOnly(1990, 5, 15), JsonSerializer.Deserialize<DateOnly>(json, s_french));

	[Fact]
	public void Date_OfTheInvariantCulture_IsRead() =>
		Assert.Equal(new DateOnly(1990, 5, 15), JsonSerializer.Deserialize<DateOnly>("\"05/15/1990\"", Options(CultureInfo.InvariantCulture)));

	[Fact]
	public void Date_Unreadable_Throws() =>
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateOnly>("\"not a date\"", s_french));

	[Fact]
	public void NullableDate_RoundTrips()
	{
		Assert.Equal("null", JsonSerializer.Serialize<DateOnly?>(null, s_french));
		Assert.Equal(new DateOnly(1990, 5, 15), JsonSerializer.Deserialize<DateOnly?>("\"15/05/1990\"", s_french));
	}

	[Fact]
	public void DictionaryKey_RoundTrips()
	{
		var value = new Dictionary<DateOnly, int> { [new DateOnly(1990, 5, 15)] = 1 };

		string json = JsonSerializer.Serialize(value, s_french);

		Assert.Equal("""{"1990-05-15":1}""", json);
		Assert.Equal(value, JsonSerializer.Deserialize<Dictionary<DateOnly, int>>(json, s_french));
	}

	[Theory]
	[InlineData(10, 30, 0, 0, "\"10:30:00\"")]
	[InlineData(10, 30, 5, 250, "\"10:30:05.25\"")]
	public void Time_IsWrittenIso(int hour, int minute, int second, int millisecond, string expected) =>
		Assert.Equal(expected, JsonSerializer.Serialize(new TimeOnly(hour, minute, second, millisecond), s_french));

	[Theory]
	[InlineData("\"10:30:00\"")]
	[InlineData("\"10:30:00.0000000\"")]
	[InlineData("\"10:30\"")]
	public void Time_IsReadFromIsoOrTheCulture(string json) =>
		Assert.Equal(new TimeOnly(10, 30), JsonSerializer.Deserialize<TimeOnly>(json, s_french));

	private static JsonSerializerOptions Options(CultureInfo culture) => new()
	{
		TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
		Converters = { new DateOnlyJsonConverter(culture), new TimeOnlyJsonConverter(culture) },
	};
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `LIBS="" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~DateTimeJsonConverterTests"`
Expected: build error — `DateOnlyJsonConverter` not found.

- [ ] **Step 3: Implement**

`System.Net/DateOnlyJsonConverter.cs` (license header first):

```csharp
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System;

/// <summary>
/// Writes a <see cref="DateOnly"/> as ISO 8601 (<c>yyyy-MM-dd</c>, as System.Text.Json does) and reads it from ISO 8601 or
/// from the date format of <paramref name="culture"/>: the format of data persisted by an application that wrote dates
/// with that culture. Dictionary keys are read and written the same way; <see cref="Nullable{T}"/> is covered by
/// System.Text.Json through this converter.
/// </summary>
/// <param name="culture">The culture whose date format is read after ISO 8601: the culture the data was written with.</param>
/// <remarks>Register it on the options of the data to read (<c>options.Converters.Add(new DateOnlyJsonConverter(
/// CultureInfo.GetCultureInfo("fr-FR")))</c>). Keep HTTP input strict (System.Text.Json's own ISO reading) unless clients send
/// that format too.</remarks>
public sealed class DateOnlyJsonConverter(CultureInfo culture) : JsonConverter<DateOnly>
{
	private const string Iso = "yyyy-MM-dd";
	private readonly CultureInfo _culture = culture ?? throw new ArgumentNullException(nameof(culture));

	/// <inheritdoc/>
	public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.String
			? Parse(reader.GetString()!)
			: throw new JsonException($"A date is a JSON string; found a {reader.TokenType} value.");

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WriteStringValue(value.ToString(Iso, CultureInfo.InvariantCulture));
	}

	/// <inheritdoc/>
	public override DateOnly ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		Parse(reader.GetString()!);

	/// <inheritdoc/>
	public override void WriteAsPropertyName(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WritePropertyName(value.ToString(Iso, CultureInfo.InvariantCulture));
	}

	private DateOnly Parse(string value) =>
		DateOnly.TryParseExact(value, Iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
		|| DateOnly.TryParse(value, _culture, DateTimeStyles.None, out date)
			? date
			// The value is not repeated: it may be personal data.
			: throw new JsonException($"The value is neither an ISO 8601 date (yyyy-MM-dd) nor a date of the {CultureName(_culture)} format.");

	internal static string CultureName(CultureInfo culture) => culture.Name.Length == 0 ? "invariant" : culture.Name;
}
```

`System.Net/TimeOnlyJsonConverter.cs`:

```csharp
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System;

/// <summary>
/// Writes a <see cref="TimeOnly"/> as ISO 8601 (<c>HH:mm:ss</c>, with up to seven fraction digits when there is a
/// fraction) and reads it from ISO 8601 (<c>HH:mm</c>, <c>HH:mm:ss</c>, with or without fraction) or from the time
/// format of <paramref name="culture"/>. Dictionary keys are read and written the same way; <see cref="Nullable{T}"/> is
/// covered by System.Text.Json through this converter.
/// </summary>
/// <param name="culture">The culture whose time format is read after ISO 8601: the culture the data was written with.</param>
public sealed class TimeOnlyJsonConverter(CultureInfo culture) : JsonConverter<TimeOnly>
{
	private const string Iso = "HH:mm:ss.FFFFFFF";
	private static readonly string[] s_isoFormats = ["HH:mm:ss.FFFFFFF", "HH:mm:ss", "HH:mm"];
	private readonly CultureInfo _culture = culture ?? throw new ArgumentNullException(nameof(culture));

	/// <inheritdoc/>
	public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.String
			? Parse(reader.GetString()!)
			: throw new JsonException($"A time is a JSON string; found a {reader.TokenType} value.");

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WriteStringValue(value.ToString(Iso, CultureInfo.InvariantCulture));
	}

	/// <inheritdoc/>
	public override TimeOnly ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		Parse(reader.GetString()!);

	/// <inheritdoc/>
	public override void WriteAsPropertyName(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WritePropertyName(value.ToString(Iso, CultureInfo.InvariantCulture));
	}

	private TimeOnly Parse(string value) =>
		TimeOnly.TryParseExact(value, s_isoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time)
		|| TimeOnly.TryParse(value, _culture, DateTimeStyles.None, out time)
			? time
			: throw new JsonException($"The value is neither an ISO 8601 time (HH:mm:ss) nor a time of the {DateOnlyJsonConverter.CultureName(_culture)} format.");
}
```

- [ ] **Step 4: Run to verify they pass**

Same command as Step 2 with `LIBS="System.Net/System.Net.csproj"`. Expected: PASS. If `Time_IsWrittenIso` shows `"10:30:00."` for a whole second (the `.` is kept when every `F` is zero on this runtime), write `value.Ticks % TimeSpan.TicksPerSecond == 0 ? value.ToString("HH:mm:ss", …) : value.ToString(Iso, …)` in both `Write` methods instead, and rerun.

- [ ] **Step 5: Commit**

```bash
git add System.Net/DateOnlyJsonConverter.cs System.Net/TimeOnlyJsonConverter.cs System.Net.Tests/DateTimeJsonConverterTests.cs
git commit -m "System.Net: DateOnlyJsonConverter and TimeOnlyJsonConverter — write ISO 8601, read ISO 8601 or the format of a given culture (data persisted with that culture), dictionary keys included"
```

### Task 4.2: `Result` flags are not serialized

**Files:**
- Modify: `System.Net/Results/Result.cs:67-77`
- Test: `System.Net.Tests/ResultTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
	[Fact]
	public void Serialized_WithoutTheDerivedFlags()
	{
		string json = System.Text.Json.JsonSerializer.Serialize(new Result(), new System.Text.Json.JsonSerializerOptions
		{
			TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
		});

		Assert.DoesNotContain("IsSuccess", json, StringComparison.Ordinal);
		Assert.DoesNotContain("IsInformational", json, StringComparison.Ordinal);
		Assert.DoesNotContain("IsFailure", json, StringComparison.Ordinal);
	}
```

- [ ] **Step 2: Run to verify it fails**

`LIBS="" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~Serialized_WithoutTheDerivedFlags"` → FAIL.

- [ ] **Step 3: Implement**

Add `[JsonIgnore]` (`System.Text.Json.Serialization`) on `IsSuccess`, `IsInformational` and `IsFailure` in `Result.cs`, each with the remark `/// <remarks>Derived from <see cref="StatusCode"/>: not serialized.</remarks>`.

- [ ] **Step 4: Run to verify it passes**

`LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Net/Results/Result.cs System.Net.Tests/ResultTests.cs
git commit -m "System.Net: Result.IsSuccess, IsInformational and IsFailure are not serialized (derived from StatusCode)"
```

### Task 4.3: Documentation, verification, pull request

- [ ] **Step 1: Documentation**

`System.Net/README.md`: add a "Dates and times persisted with a culture" section with the `DateOnlyJsonConverter`/`TimeOnlyJsonConverter` registration example of Task 4.1's remarks, the reading order (ISO 8601, then the given culture), and the advice to register them on the options of the persisted data (an event store's `IJsonSerializerContext`) and keep HTTP input strict. Add both types to the README's main-types table and a sentence to the Xpandables.Net paragraph of `CHANGELOG.md`.

- [ ] **Step 2: Verify**

`LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` and `bash .superpowers/sdd/release-1012/aot.sh` → both exit 0.

- [ ] **Step 3: Commit, pull request, merge**

```bash
git add System.Net/README.md CHANGELOG.md
git commit -m "Docs (Net): reading dates and times persisted with a culture"
git push -u origin feat/net-date-converters
gh pr create --base master --title "Net: date/time converters for persisted data, Result flags not serialized" --body-file - <<'EOF'
- `DateOnlyJsonConverter` / `TimeOnlyJsonConverter`: write ISO 8601, read ISO 8601 or a given culture's format.
- `[JsonIgnore]` on `Result.IsSuccess/IsInformational/IsFailure`.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS5 — Validation messages, replacement, missing validators

Branch: `feat/validation-messages`.

### Task 5.1: `IValidationMessageProvider`

**Files:**
- Create: `System.Validations/IValidationMessageProvider.cs`
- Modify: `System.Validations/GeneratedValidation.cs` (`Validate`)
- Test: `System.Validations.Tests/GeneratedValidationTests.cs` (create if absent; otherwise add to the file testing `GeneratedValidation`: `grep -ln GeneratedValidation System.Validations.Tests/*.cs`)

**Interfaces:**
- Produces: `public interface IValidationMessageProvider { string? GetMessage(ValidationAttribute attribute, ValidationContext context); }` in `System.ComponentModel.DataAnnotations`. Consulted by the generated attribute validators for a failed attribute that has no message of its own (`ErrorMessage` and `ErrorMessageResourceType` both null); `null` keeps the attribute's message.

- [ ] **Step 1: Write the failing tests**

```csharp
using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>The message provider replaces the framework's messages of attributes that have none of their own.</summary>
public sealed class GeneratedValidationMessageTests
{
	private sealed class French : IValidationMessageProvider
	{
		public string? GetMessage(ValidationAttribute attribute, ValidationContext context) => attribute switch
		{
			RangeAttribute range => $"Le champ {context.DisplayName} doit être compris entre {range.Minimum} et {range.Maximum}.",
			RequiredAttribute => $"Le champ {context.DisplayName} est requis.",
			_ => null,
		};
	}

	[Fact]
	public void AttributeWithoutMessage_UsesTheProvider()
	{
		using ServiceProvider services = new ServiceCollection().AddSingleton<IValidationMessageProvider, French>().BuildServiceProvider();
		ICollection<ValidationResult>? errors = null;

		GeneratedValidation.Validate(500, GeneratedValidation.CreateContext(new object(), "PageSize", "PageSize", services), [new RangeAttribute(1, 100)], ref errors);

		ValidationResult error = Assert.Single(errors!);
		Assert.Equal("Le champ PageSize doit être compris entre 1 et 100.", error.ErrorMessage);
		Assert.Equal(["PageSize"], error.MemberNames);
	}

	[Fact]
	public void AttributeWithItsOwnMessage_KeepsIt()
	{
		using ServiceProvider services = new ServiceCollection().AddSingleton<IValidationMessageProvider, French>().BuildServiceProvider();
		ICollection<ValidationResult>? errors = null;

		GeneratedValidation.Validate(500, GeneratedValidation.CreateContext(new object(), "PageSize", "PageSize", services), [new RangeAttribute(1, 100) { ErrorMessage = "Trop grand." }], ref errors);

		Assert.Equal("Trop grand.", Assert.Single(errors!).ErrorMessage);
	}

	[Fact]
	public void WithoutAProvider_TheFrameworkMessageStays()
	{
		ICollection<ValidationResult>? errors = null;

		GeneratedValidation.Validate(null, GeneratedValidation.CreateContext(new object(), "Name", "Name", services: null), [new RequiredAttribute()], ref errors);

		Assert.Equal("The Name field is required.", Assert.Single(errors!).ErrorMessage);
	}
}
```

- [ ] **Step 2: Run to verify they fail**

`LIBS="" TESTS="System.Validations.Tests/System.Validations.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~GeneratedValidationMessageTests"` → build error, `IValidationMessageProvider` not found.

- [ ] **Step 3: Implement**

`System.Validations/IValidationMessageProvider.cs`:

```csharp
namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Provides the messages of the generated attribute validators: register one (<c>services.AddSingleton&lt;
/// IValidationMessageProvider, MyMessages&gt;()</c>) to localize the framework's messages, which .NET ships in English only.
/// </summary>
/// <remarks>It is asked for each failed attribute that has no message of its own (<see cref="ValidationAttribute.ErrorMessage"/>
/// and <see cref="ValidationAttribute.ErrorMessageResourceType"/> both <see langword="null"/>); an attribute with its own
/// message keeps it. It is resolved from the <see cref="ValidationContext"/>'s services, the request's scope.
/// Hand-written validators write their own messages.</remarks>
public interface IValidationMessageProvider
{
	/// <summary>Gets the message of a failed attribute.</summary>
	/// <param name="attribute">The attribute that failed (its arguments: <see cref="RangeAttribute.Minimum"/>, …).</param>
	/// <param name="context">The context of the validation (<see cref="ValidationContext.DisplayName"/>, <see cref="ValidationContext.MemberName"/>).</param>
	/// <returns>The message, or <see langword="null"/> to keep the attribute's.</returns>
	string? GetMessage(ValidationAttribute attribute, ValidationContext context);
}
```

In `GeneratedValidation.Validate`, route both failures through a helper:

```csharp
		if (required?.GetValidationResult(value, context) is { } missing)
		{
			(errors ??= new List<ValidationResult>()).Add(Localized(missing, required, context));
			return;
		}

		foreach (ValidationAttribute attribute in attributes)
		{
			if (!ReferenceEquals(attribute, required) && attribute.GetValidationResult(value, context) is { } failure)
			{
				(errors ??= new List<ValidationResult>()).Add(Localized(failure, attribute, context));
			}
		}
```

```csharp
	// The provider's message for an attribute without its own; the provider is resolved on failure only.
	private static ValidationResult Localized(ValidationResult failure, ValidationAttribute attribute, ValidationContext context) =>
		attribute.ErrorMessage is null
		&& attribute.ErrorMessageResourceType is null
		&& context.GetService(typeof(IValidationMessageProvider)) is IValidationMessageProvider provider
		&& provider.GetMessage(attribute, context) is { } message
			? new ValidationResult(message, failure.MemberNames)
			: failure;
```

- [ ] **Step 4: Run to verify they pass**

`LIBS="System.Validations/System.Validations.csproj" TESTS="System.Validations.Tests/System.Validations.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Validations/IValidationMessageProvider.cs System.Validations/GeneratedValidation.cs System.Validations.Tests
git commit -m "System.Validations: IValidationMessageProvider gives the messages of the generated attribute validators for attributes without a message of their own"
```

### Task 5.2: `[ReplacesAttributeValidation]`

**Files:**
- Create: `System.Validations/ReplacesAttributeValidationAttribute.cs`
- Modify: `System.Generators/ValidatorGenerator.Model.cs` (`ValidatorClassModel`), `ValidatorGenerator.Parser.cs` (validator branch), `ValidatorGenerator.Emitter.cs` (`EmitRegistration`)
- Test: `System.Generators.Tests/ValidatorGeneratorTests.cs`

**Interfaces:**
- Produces: `[AttributeUsage(AttributeTargets.Class, Inherited = false)] public sealed class ReplacesAttributeValidationAttribute : Attribute` (namespace `System.ComponentModel.DataAnnotations`). `ValidatorClassModel(string Argument, string Implementation, EquatableArray<string> SuppressedIds, bool ReplacesAttributes)`. `AddX{Assembly}Validators()` does not register the generated attribute validator of a type that has a validator marked with the attribute.

- [ ] **Step 1: Write the failing test**

Mirror `Registration_RegistersEveryValidatorAndAttributeValidator` (line 182 of `ValidatorGeneratorTests.cs`, which shows the `Run(...)` helper, `Usings` and how `run.Output` is asserted):

```csharp
	[Fact]
	public void ReplacingValidator_TheAttributeValidatorIsNotRegistered()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Range(1, 9)] public int Rank { get; set; }
			}

			[ReplacesAttributeValidation]
			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.Contains("AddXValidator<global::App.Order, global::App.OrderRules>", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.", run.Output, StringComparison.Ordinal);
	}
```

The generator tests compile against the real Xpandables.Validations assembly (check `References()` of the test class); the attribute exists once Step 3 is done.

- [ ] **Step 2: Run to verify it fails**

`LIBS="" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ReplacingValidator"` → build error (attribute missing), then FAIL once Step 3's attribute exists and before the generator change.

- [ ] **Step 3: Implement**

`System.Validations/ReplacesAttributeValidationAttribute.cs`:

```csharp
namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Marks a validator that replaces the generated attribute validator of the type it validates: <c>AddX{Assembly}Validators()</c>
/// registers this validator and not the attribute one, so each rule is checked — and reported — once. The attributes stay
/// on the type for what else reads them (OpenAPI, model metadata); the validator checks what they declare itself.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ReplacesAttributeValidationAttribute : Attribute;
```

`ValidatorGenerator.Model.cs`:

```csharp
	private sealed record ValidatorClassModel(string Argument, string Implementation, EquatableArray<string> SuppressedIds, bool ReplacesAttributes);
```

`ValidatorGenerator.Parser.cs`: add the constant `private const string ReplacesAttributeValidationName = "System.ComponentModel.DataAnnotations.ReplacesAttributeValidationAttribute";` and, in the `else` branch that adds validators:

```csharp
						string implementation = type.ToDisplayString(NameFormat);
						bool replaces = type.GetAttributes().Any(static attribute =>
							attribute.AttributeClass?.ToDisplayString() == ReplacesAttributeValidationName);
						foreach (INamedTypeSymbol contract in contracts)
						{
							validators.Add(new ValidatorClassModel(
								contract.TypeArguments[0].ToDisplayString(NameFormat),
								implementation,
								Usage.SuppressedIds(type).Items.Concat(Usage.SuppressedIds(contract.TypeArguments[0]).Items).ToEquatableArray(),
								replaces));
						}
```

`ValidatorGenerator.Emitter.cs` `EmitRegistration`, before `registrations`:

```csharp
			// A type whose validator replaces the attribute rules keeps that validator only.
			HashSet<string> replaced = [.. types.SelectMany(static type => type.Validators.Items)
				.Where(static validator => validator.ReplacesAttributes)
				.Select(static validator => validator.Argument)];
```

and in `registrations`, the generated validator is added only when `!replaced.Contains(validated.FullName)`:

```csharp
					.Concat(type.Validated is { } validated && !replaced.Contains(validated.FullName)
						? [new ValidatorClassModel(validated.FullName, $"global::System.ComponentModel.DataAnnotations.Generated.{validated.ClassName}", validated.SuppressedIds, false)]
						: []))
```

Every other `new ValidatorClassModel(...)` call gets the extra `false` argument (the compiler lists them).

- [ ] **Step 4: Run to verify it passes**

`LIBS="System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ValidatorGeneratorTests"` → PASS.

- [ ] **Step 5: Commit**

```bash
git add System.Validations/ReplacesAttributeValidationAttribute.cs System.Generators/ValidatorGenerator.Model.cs System.Generators/ValidatorGenerator.Parser.cs System.Generators/ValidatorGenerator.Emitter.cs System.Generators.Tests/ValidatorGeneratorTests.cs
git commit -m "System.Validations: [ReplacesAttributeValidation] — a validator that replaces the generated attribute validator of its type, which AddX{Assembly}Validators() then does not register"
```

### Task 5.3: XVA004 — a validated type without any validator

**Files:**
- Modify: `System.Generators/ValidatorGenerator.cs` (descriptor), `ValidatorGenerator.Model.cs` (`TypeModel`), `ValidatorGenerator.Parser.cs`, `ValidatorGenerator.Emitter.cs`, `System.Generators/AnalyzerReleases.Unshipped.md`
- Test: `System.Generators.Tests/ValidatorGeneratorTests.cs`

**Interfaces:**
- Produces: diagnostic `XVA004`, Error, "'{0}' implements IRequiresValidation but has no validation rule and no validator in this assembly: each request of this type fails with InvalidOperationException. Add DataAnnotations attributes or a validator, or suppress XVA004 when its validator lives in another assembly." `TypeModel(ValidatedTypeModel? Validated, EquatableArray<ValidatorClassModel> Validators, EquatableArray<DiagnosticInfo> Diagnostics, UnvalidatedModel? Unvalidated)`, `private sealed record UnvalidatedModel(string FullName, DiagnosticInfo Diagnostic);`.

- [ ] **Step 1: Write the failing tests**

```csharp
	[Fact]
	public void ValidatedTypeWithoutRulesOrValidator_ReportsXVA004()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;
			""", "App");

		Diagnostic diagnostic = Assert.Single(run.Result.Diagnostics, d => d.Id == "XVA004");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("Order", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.Contains(diagnostic.Location.SourceTree, run.Compilation.SyntaxTrees);
	}

	[Fact]
	public void ValidatedTypeWithAValidator_DoesNotReportXVA004()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation;

			public sealed class OrderRules : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		Assert.DoesNotContain(run.Result.Diagnostics, d => d.Id == "XVA004");
	}
```

`TypeWithoutRules_GetsNothing` (line 81) declares a validated type without rules or validator: it now expects exactly one XVA004 and no generated validator — update its assertions accordingly, and keep the "nothing generated" assertion.

- [ ] **Step 2: Run to verify they fail**

`LIBS="" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~XVA004"` → FAIL.

- [ ] **Step 3: Implement**

`ValidatorGenerator.cs`:

```csharp
	private static readonly DiagnosticDescriptor NoValidator = new(
		"XVA004",
		"Validated type without validator",
		"'{0}' implements IRequiresValidation but has no validation rule and no validator in this assembly: each request of this type fails with InvalidOperationException. Add DataAnnotations attributes or a validator, or suppress XVA004 when its validator lives in another assembly.",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);
```

`ValidatorGenerator.Model.cs`: add `private sealed record UnvalidatedModel(string FullName, DiagnosticInfo Diagnostic);` and the `UnvalidatedModel? Unvalidated` parameter at the end of `TypeModel`.

`ValidatorGenerator.Parser.cs`, where `validated = Validated(...)` is assigned:

```csharp
				else
				{
					validated = Validated(type, compilation, known, diagnostics, cancellationToken);

					// No rule at all (an unbuildable one is XVA003): the registration step reports it unless a validator of
					// the assembly validates it.
					if (validated is null && !HasRules(type, known))
					{
						unvalidated = new UnvalidatedModel(type.ToDisplayString(NameFormat), DiagnosticInfo.Create(NoValidator, location, name));
					}
				}
```

with `UnvalidatedModel? unvalidated = null;` declared next to `validated`; the final return becomes:

```csharp
			return validated is null && unvalidated is null && validators.Count == 0 && diagnostics.Count == 0
				? null
				: new TypeModel(validated, validators.ToEquatableArray(), diagnostics.ToEquatableArray(), unvalidated);
```

`ValidatorGenerator.Emitter.cs` `EmitRegistration`, right after the `HasContracts` check:

```csharp
			HashSet<string> validatedByAValidator = [.. types.SelectMany(static type => type.Validators.Items).Select(static validator => validator.Argument)];
			foreach (TypeModel type in types)
			{
				if (type.Unvalidated is { } unvalidated && !validatedByAValidator.Contains(unvalidated.FullName))
				{
					context.ReportDiagnostic(unvalidated.Diagnostic.ToDiagnostic());
				}
			}
```

`AnalyzerReleases.Unshipped.md`: add `XVA004 | Usage | Error | Validated type without validator` in id order.

- [ ] **Step 4: Run the generator tests**

`LIBS="System.Generators/System.Generators.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings. A test of `ValidatorGeneratorTests` that declares a validated type with neither rules nor a registered validator (a private, generic or constructor-less validator is not registered) and asserts that there is no diagnostic at all now also gets XVA004: add that expectation to it; tests filtering on another id are unaffected.

- [ ] **Step 5: Build every project with validated types**

`LIBS="AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.Mvc/AspNetCore.Mvc.csproj AotProbe/AotProbe.csproj AotProbe.Web/AotProbe.Web.csproj AspNetCore.Benchmarks/AspNetCore.Benchmarks.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj System.Validations.Tests/System.Validations.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh`
Expected: 0 errors. For each XVA004: a test type that deliberately has no validator (it tests the run-time `InvalidOperationException`) gets `#pragma warning disable XVA004` / `#pragma warning restore XVA004` around its declaration with the comment `// No validator on purpose: the test checks the run-time guard behind XVA004.`; any other type gets its validator or attributes.

- [ ] **Step 6: Commit**

```bash
git add System.Generators System.Generators.Tests AspNetCore.Net.Tests AspNetCore.Mvc.Tests System.Validations.Tests System.Handlers.Tests AotProbe AotProbe.Web AspNetCore.Benchmarks
git commit -m "System.Generators: XVA004 (error) — a type implementing IRequiresValidation with no rule and no validator in its assembly, which would fail each request at run time"
```

### Task 5.4: No `async` frame when nothing is validated

**Files:**
- Modify: `AspNetCore.Net/Http/ResultEndpointValidator.cs:36-90`

- [ ] **Step 1: Implement**

Split `ValidateAsync`: the public method is synchronous up to the count, the rest moves to `ValidateCoreAsync`:

```csharp
	public ValueTask<object?> ValidateAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate nextDelegate)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(nextDelegate);

		// The usual endpoint has one argument to validate, or none: found without collecting anything.
		IList<object?> values = context.Arguments;
		int first = -1;
		int count = 0;
		for (int index = 0; index < values.Count; index++)
		{
			if (values[index] is IRequiresValidation)
			{
				first = count++ == 0 ? index : first;
			}
		}

		// Nothing to validate: the endpoint's own task, without a state machine of this filter.
		return count == 0 ? nextDelegate(context) : ValidateCoreAsync(context, nextDelegate, first, count);
	}

	private async ValueTask<object?> ValidateCoreAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate nextDelegate,
		int first,
		int count)
	{
		IList<object?> values = context.Arguments;
		// … the body of the former method from "// The validators receive RequestAborted" to its end, unchanged …
	}
```

Keep the former XML documentation on `ValidateAsync`.

- [ ] **Step 2: Run the AspNetCore tests**

`LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 3: Commit**

```bash
git add AspNetCore.Net/Http/ResultEndpointValidator.cs
git commit -m "AspNetCore.Net: the validation filter returns the endpoint's task directly when no argument is validated"
```

### Task 5.5: Documentation, verification, pull request

- [ ] **Step 1: Documentation**

`System.Validations/README.md`:
- Composite section: "A validator marked `[ReplacesAttributeValidation]` replaces the generated attribute validator of its type: the attributes stay for OpenAPI and model metadata, the validator checks what they declare, each rule is reported once."
- Generated validators section: a "Messages" paragraph with the `IValidationMessageProvider` example of Task 5.1 (a `switch` on the attribute type, `context.DisplayName`), the rule (attributes without their own message only), and the registration `services.AddSingleton<IValidationMessageProvider, MyMessages>()`.
- The "no validator is a configuration error" paragraph: "XVA004 reports it at compile time; the run-time `InvalidOperationException` stays for a type validated in another assembly whose validator was not registered."
- Diagnostics table: `XVA004 | Error | A type implementing IRequiresValidation has no rule and no validator in its assembly (suppress it when its validator lives in another assembly).`
- Main types: `IValidationMessageProvider`, `ReplacesAttributeValidationAttribute`.
`System.Generators/README.md` diagnostics table: the XVA004 row. `CHANGELOG.md` Xpandables.Validations paragraph: the three features.

- [ ] **Step 2: Verify**

Run Task 5.3 Step 5's command again plus `LIBS="System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` and `bash .superpowers/sdd/release-1012/aot.sh` → all exit 0.

- [ ] **Step 3: Commit, pull request, merge**

```bash
git add System.Validations/README.md System.Generators/README.md CHANGELOG.md
git commit -m "Docs (Validations): message provider, replacing validators, XVA004"
git push -u origin feat/validation-messages
gh pr create --base master --title "Validations: message provider, [ReplacesAttributeValidation], XVA004" --body-file - <<'EOF'
- `IValidationMessageProvider`: localized messages for generated attribute validators.
- `[ReplacesAttributeValidation]`: a hand-written validator replaces the generated one (one message per rule).
- XVA004 (error): a validated type with no rule and no validator.
- The validation filter has no async frame when nothing is validated.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS6 — Stored procedures, output parameters, several result sets

Branch: `feat/data-commands-procedures`. Read the spec first: `docs/superpowers/specs/2026-11-09-system-data-commands-and-procedures-design.md`. Every rule below comes from it.

### Task 6.1: `SqlParameter.Configure`

**Files:**
- Modify: `System.Data/IDataSqlBuilder.cs` (`SqlParameter`), `System.Data/SqlParameterBinder.cs:113-175` (`Apply`)
- Test: `System.Data.Tests/SqlParameterBinderTests.cs` (create if absent; else the file testing the binder: `grep -ln "SqlParameterBinder" System.Data.Tests/*.cs`)

**Interfaces:**
- Produces: `public Action<DbParameter>? Configure { get; init; }` on `SqlParameter`, applied by the binder after every other setting, for scalar and collection parameters.

- [ ] **Step 1: Write the failing test**

```csharp
	[Fact]
	public void Configure_RunsAfterTheBindersOwnSettings()
	{
		using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
		using DbCommand command = connection.CreateCommand();
		DbType? seen = null;

		SqlParameterBinder.Apply(command, [new SqlParameter
		{
			Name = "p",
			Value = 3,
			Configure = parameter =>
			{
				seen = parameter.DbType;
				parameter.Size = 42;
			}
		}], SqlDialect.SQLite);

		Assert.Equal(DbType.Int32, seen);
		Assert.Equal(42, command.Parameters[0].Size);
	}
```

(`SqlParameterBinder.Apply(DbCommand, IReadOnlyList<SqlParameter>, SqlDialect)` is internal; the test project already sees internals if other tests call it — check `InternalsVisibleTo` in `System.Data/System.Data.csproj`; if not, test through `repository.ExecuteAsync(DataCommand.Text(...))` in Task 6.6 instead and skip this step's test.)

- [ ] **Step 2: Run to verify it fails**

`LIBS="" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~Configure_RunsAfterTheBindersOwnSettings"` → build error, no `Configure`.

- [ ] **Step 3: Implement**

In `SqlParameter` (after `Scale`):

```csharp
	/// <summary>
	/// Gets an action applied to the provider's parameter after every other setting: for what a <see cref="DbType"/>
	/// cannot express — an Oracle ref cursor (<c>p =&gt; ((OracleParameter)p).OracleDbType = OracleDbType.RefCursor</c>), a
	/// provider-specific type or option. The application references its provider; nothing is resolved by reflection.
	/// </summary>
	public Action<DbParameter>? Configure { get; init; }
```

In `SqlParameterBinder.Apply(TTarget, in SqlParameter, …)`: in the collection branch, call `param.Configure?.Invoke(dbParam);` after `ApplyCollection(dbParam, param);`; in the scalar branch, call it after the `Scale` block and before `target.Add(dbParam);`.

- [ ] **Step 4: Run to verify it passes** — same command, PASS.

- [ ] **Step 5: Commit**

```bash
git add System.Data/IDataSqlBuilder.cs System.Data/SqlParameterBinder.cs System.Data.Tests
git commit -m "System.Data: SqlParameter.Configure — an action applied to the provider's parameter after the binder's settings (Oracle ref cursors, provider-specific types)"
```

### Task 6.2: `DataCommand`

**Files:**
- Create: `System.Data/DataCommand.cs`
- Test: `System.Data.Tests/DataCommandTests.cs`

**Interfaces:**
- Produces: `public sealed class DataCommand` with `static DataCommand Text(string sql, params IEnumerable<SqlParameter> parameters)`, `static DataCommand Procedure(string name, params IEnumerable<SqlParameter> parameters)`, `string CommandText`, `CommandType CommandType`, `IReadOnlyList<SqlParameter> Parameters`, `internal bool HasOutputs`, `internal static string Bare(string name)`.

- [ ] **Step 1: Write the failing tests**

```csharp
namespace System.Data.Tests;

/// <summary>A hand-written command is checked when it is created.</summary>
public sealed class DataCommandTests
{
	[Theory]
	[InlineData("")]
	[InlineData("  ")]
	public void Empty_Throws(string text)
	{
		Assert.Throws<ArgumentException>(() => DataCommand.Text(text));
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure(text));
	}

	[Fact]
	public void DuplicateNames_IgnoringPrefixAndCase_Throw() =>
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure("p",
			new SqlParameter { Name = "@Total", Value = 1 },
			new SqlParameter { Name = "total", Value = 2 }));

	[Fact]
	public void TwoReturnValues_Throw() =>
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure("p",
			new SqlParameter { Name = "a", Direction = ParameterDirection.ReturnValue, Type = typeof(int) },
			new SqlParameter { Name = "b", Direction = ParameterDirection.ReturnValue, Type = typeof(int) }));

	[Fact]
	public void OutputWithoutType_Throws() =>
		Assert.Throws<ArgumentException>(() => DataCommand.Procedure("p",
			new SqlParameter { Name = "total", Direction = ParameterDirection.Output }));

	[Fact]
	public void InputOutputWithAValue_NeedsNoType()
	{
		DataCommand command = DataCommand.Procedure("dbo.P", new SqlParameter { Name = "n", Value = 3, Direction = ParameterDirection.InputOutput });

		Assert.Equal(CommandType.StoredProcedure, command.CommandType);
		Assert.Equal("dbo.P", command.CommandText);
		Assert.True(command.HasOutputs);
	}

	[Fact]
	public void Text_KeepsItsParameters()
	{
		DataCommand command = DataCommand.Text("SELECT @a", new SqlParameter { Name = "a", Value = 1 });

		Assert.Equal(CommandType.Text, command.CommandType);
		Assert.Single(command.Parameters);
		Assert.False(command.HasOutputs);
	}
}
```

(`HasOutputs` is internal: the System.Data tests see internals — same check as Task 6.1. If they do not, drop the two `HasOutputs` assertions.)

- [ ] **Step 2: Run to verify they fail** — `LIBS="" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~DataCommandTests"` → build error.

- [ ] **Step 3: Implement**

`System.Data/DataCommand.cs`:

```csharp
namespace System.Data;

/// <summary>
/// A hand-written command — SQL text or a stored procedure — and its parameters, for
/// <see cref="IDataRepository{TData}.ExecuteAsync(DataCommand, CancellationToken)"/>,
/// <see cref="IDataRepository{TData}.QueryMultipleAsync(DataCommand, CancellationToken)"/> and
/// <see cref="IDataRepository{TData}.QueryRawAsync{TResult}(DataCommand, CancellationToken)"/>.
/// </summary>
/// <remarks>Checked when it is created: the text is not blank; parameter names are unique, ignoring case and a leading
/// <c>@</c>, <c>:</c> or <c>?</c> (output values are read back by name); at most one <see cref="ParameterDirection.ReturnValue"/>;
/// an output or return value — or an input-output without a value — has a <see cref="SqlParameter.Type"/> or a
/// <see cref="SqlParameter.Configure"/>, without which the provider guesses its type (SQL Server: <c>nvarchar</c>) and the
/// value fails to convert.</remarks>
public sealed class DataCommand
{
	private DataCommand(string commandText, CommandType commandType, SqlParameter[] parameters, bool hasOutputs)
	{
		CommandText = commandText;
		CommandType = commandType;
		Parameters = parameters;
		HasOutputs = hasOutputs;
	}

	/// <summary>Gets the SQL, or the name of the procedure as the database knows it (<c>dbo.GetOrders</c>).</summary>
	public string CommandText { get; }

	/// <summary>Gets <see cref="CommandType.Text"/> or <see cref="CommandType.StoredProcedure"/>.</summary>
	public CommandType CommandType { get; }

	/// <summary>Gets the parameters, in the order they are bound.</summary>
	public IReadOnlyList<SqlParameter> Parameters { get; }

	/// <summary>Gets whether a parameter is not <see cref="ParameterDirection.Input"/>: its value comes back.</summary>
	internal bool HasOutputs { get; }

	/// <summary>A command of SQL text.</summary>
	/// <param name="sql">The SQL; values are parameters, never concatenated into it.</param>
	/// <param name="parameters">The parameters.</param>
	/// <returns>The command.</returns>
	/// <exception cref="ArgumentException">See the remarks of <see cref="DataCommand"/>.</exception>
	public static DataCommand Text(string sql, params IEnumerable<SqlParameter> parameters) =>
		Create(sql, CommandType.Text, parameters, nameof(sql));

	/// <summary>A call to a stored procedure, by name.</summary>
	/// <param name="name">The procedure's name, schema-qualified as the database expects.</param>
	/// <param name="parameters">The parameters; their names are the procedure's.</param>
	/// <returns>The command.</returns>
	/// <exception cref="ArgumentException">See the remarks of <see cref="DataCommand"/>.</exception>
	public static DataCommand Procedure(string name, params IEnumerable<SqlParameter> parameters) =>
		Create(name, CommandType.StoredProcedure, parameters, nameof(name));

	/// <summary>A parameter name without its prefix.</summary>
	internal static string Bare(string name) => name.TrimStart('@', ':', '?');

	private static DataCommand Create(string text, CommandType commandType, IEnumerable<SqlParameter> parameters, string argument)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text, argument);
		ArgumentNullException.ThrowIfNull(parameters);

		SqlParameter[] list = [.. parameters];
		HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
		bool returnValue = false;
		bool outputs = false;
		foreach (SqlParameter parameter in list)
		{
			string name = Bare(parameter.Name);
			if (!names.Add(name))
			{
				throw new ArgumentException($"The parameter '{name}' is given twice: output values are read back by name.", nameof(parameters));
			}

			if (parameter.Direction is ParameterDirection.Input)
			{
				continue;
			}

			outputs = true;
			if (parameter.Direction is ParameterDirection.ReturnValue)
			{
				returnValue = !returnValue
					? true
					: throw new ArgumentException("A command has at most one return value.", nameof(parameters));
			}

			if (parameter.Type is null && parameter.Configure is null
				&& (parameter.Direction is not ParameterDirection.InputOutput || parameter.Value is null))
			{
				throw new ArgumentException(
					$"The parameter '{name}' comes back without a Type: the provider would guess its type and its value would not convert. Set Type (or Configure).",
					nameof(parameters));
			}
		}

		return new DataCommand(text, commandType, list, outputs);
	}
}
```

- [ ] **Step 4: Run to verify they pass** → PASS.

- [ ] **Step 5: Commit**

```bash
git add System.Data/DataCommand.cs System.Data.Tests/DataCommandTests.cs
git commit -m "System.Data: DataCommand — SQL text or a stored procedure and its parameters, checked when created (names, return value, output types)"
```

### Task 6.3: `DataCommandContext.CommandType`, logging and telemetry

**Files:**
- Modify: `System.Data/IDataCommandInterceptor.cs` (`DataCommandContext`), `System.Data/DataTelemetry.cs` (`StartCommand`), `System.Data/DataLoggingCommandInterceptor.cs`
- Test: `System.Data.Tests` — the existing telemetry test file (`grep -ln "DataTelemetry\|ActivityListener" System.Data.Tests/*.cs`) and logging test file (`grep -ln DataLoggingCommandInterceptor System.Data.Tests/*.cs`)

**Interfaces:**
- Produces: `DataCommandContext(string CommandText, IReadOnlyList<SqlParameter> Parameters, DataCommandOperationType OperationType, string? EntityTypeName = null, CommandType CommandType = CommandType.Text)`. Telemetry: for a procedure, tag `db.stored_procedure.name` = `CommandText`. Logging: `CommandText` is logged as `StoredProcedure <name>` for a procedure.

- [ ] **Step 1: Write the failing tests**

In the telemetry test file, mirroring its existing listener setup:

```csharp
	[Fact]
	public void Procedure_IsTaggedWithItsName()
	{
		// Use the file's existing ActivityListener helper to capture the started activity.
		var context = new DataCommandContext("dbo.GetOrders", [], DataCommandOperationType.Reader, "Order", CommandType.StoredProcedure);

		using Activity? activity = DataTelemetry.StartCommand(context, SqlDialect.SqlServer, recordCommandText: false);

		Assert.Equal("dbo.GetOrders", activity!.GetTagItem("db.stored_procedure.name"));
	}
```

In the logging test file, mirroring its capturing logger: a procedure context logs a message containing `StoredProcedure dbo.GetOrders`.

- [ ] **Step 2: Run to verify they fail** → build error (no 5th parameter).

- [ ] **Step 3: Implement**

`DataCommandContext`:

```csharp
/// <param name="CommandType">Whether <paramref name="CommandText"/> is SQL or the name of a stored procedure.</param>
public readonly record struct DataCommandContext(
	string CommandText,
	IReadOnlyList<SqlParameter> Parameters,
	DataCommandOperationType OperationType,
	string? EntityTypeName = null,
	CommandType CommandType = CommandType.Text);
```

`DataTelemetry.StartCommand`, after the `tags` initializer:

```csharp
			if (context.CommandType is CommandType.StoredProcedure)
			{
				tags["db.stored_procedure.name"] = context.CommandText;
			}
```

`DataLoggingCommandInterceptor`: at each of the four places passing `context.CommandText` to a log method, pass `Text(context)` instead, with:

```csharp
	// A procedure is named as such; SQL text is logged as is (no allocation).
	private static string Text(in DataCommandContext context) =>
		context.CommandType is CommandType.StoredProcedure ? $"StoredProcedure {context.CommandText}" : context.CommandText;
```

- [ ] **Step 4: Run** — `LIBS="System.Data/System.Data.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Data/IDataCommandInterceptor.cs System.Data/DataTelemetry.cs System.Data/DataLoggingCommandInterceptor.cs System.Data.Tests
git commit -m "System.Data: DataCommandContext.CommandType; a procedure is tagged db.stored_procedure.name and logged as StoredProcedure <name>"
```

### Task 6.4: Commands from a `DataCommand`; procedures and pending savepoints

**Files:**
- Modify: `System.Data/DataRepository.cs` (`PrepareRawCommand`, `PrepareRawRead`, new helpers)

**Interfaces:**
- Produces (private, used by Tasks 6.5–6.8):
  - `(DbCommand Command, DataCommandContext Context) PrepareRawCommand(DataCommand command, DataCommandOperationType operationType)` — sets `CommandType`, binds the parameters; for SQL text prefixes the pending savepoint statements (`WithPending`), for a procedure leaves them waiting.
  - `ValueTask SendPendingBeforeProcedureAsync(DataCommand command, CancellationToken cancellationToken)` — for a procedure on a `DataConnectionScope`: opens the connection, then sends the waiting savepoint statements on their own.
  - `void ThrowIfUnsupported(DataCommand command)` — a procedure on SQLite: `NotSupportedException("SQLite has no stored procedures: run the SQL with DataCommand.Text.")`.
  - `static DataCommand SingleResultCommand(string sql, IEnumerable<SqlParameter>? parameters)` — `DataCommand.Text` for the `string` overloads; a parameter that is not `Input` throws `ArgumentException` (parameter name `parameters`): "A parameter that is not Input has a value this call cannot give back: use ExecuteAsync(DataCommand) or QueryMultipleAsync(DataCommand)."

- [ ] **Step 1: Implement**

Replace `PrepareRawCommand(string, IEnumerable<SqlParameter>?, …)` and `PrepareRawRead` (lines 1353-1396) with:

```csharp
	/// <summary>
	/// Creates the command of a <see cref="DataCommand"/> and binds its parameters. SQL text carries the savepoint statements
	/// waiting before it; a procedure's text is its name alone, so they wait for <see cref="SendPendingBeforeProcedureAsync"/>.
	/// </summary>
	private (DbCommand Command, DataCommandContext Context) PrepareRawCommand(DataCommand command, DataCommandOperationType operationType)
	{
		DataConnectionScope? scope = ConnectionScope as DataConnectionScope;
		DbCommand dbCommand = scope?.NewCommand() ?? ConnectionScope.CreateCommand();
		try
		{
			dbCommand.CommandType = command.CommandType;
			dbCommand.CommandText = command.CommandText;
			ApplyParameters(dbCommand, command.Parameters);
			if (scope is not null && command.CommandType is CommandType.Text)
			{
				dbCommand.CommandText = scope.WithPending(command.CommandText);
			}
		}
		catch
		{
			// A parameter that cannot be bound fails the call before the command is handed out: it is released here.
			dbCommand.Dispose();
			throw;
		}

		return (dbCommand, new DataCommandContext(command.CommandText, command.Parameters, operationType, _entityTypeName, command.CommandType));
	}

	/// <summary>Sends the savepoint statements waiting, on their own, before a procedure (whose text cannot carry them).</summary>
	private async ValueTask SendPendingBeforeProcedureAsync(DataCommand command, CancellationToken cancellationToken)
	{
		if (command.CommandType is CommandType.StoredProcedure && ConnectionScope is DataConnectionScope scope)
		{
			await scope.EnsureOpenAsync(cancellationToken).ConfigureAwait(false);
			await scope.SendPendingAsync(cancellationToken).ConfigureAwait(false);
		}
	}

	private void ThrowIfUnsupported(DataCommand command)
	{
		if (command.CommandType is CommandType.StoredProcedure && ConnectionScope.Dialect is SqlDialect.SQLite)
		{
			throw new NotSupportedException("SQLite has no stored procedures: run the SQL with DataCommand.Text.");
		}
	}

	/// <summary>The command of a <c>string</c> overload: SQL text whose parameters are all inputs, the only values such an
	/// overload can give back being rows or a count.</summary>
	private static DataCommand SingleResultCommand(string sql, IEnumerable<SqlParameter>? parameters)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sql);
		SqlParameter[] list = [.. parameters ?? []];
		foreach (SqlParameter parameter in list)
		{
			if (parameter.Direction is not ParameterDirection.Input)
			{
				throw new ArgumentException(
					"A parameter that is not Input has a value this call cannot give back: use ExecuteAsync(DataCommand) or QueryMultipleAsync(DataCommand).",
					nameof(parameters));
			}
		}

		return DataCommand.Text(sql, list);
	}
```

Until Tasks 6.5 and 6.6 rewrite them, the `string` members build their command with `SingleResultCommand`:
- `ExecuteAsync(string, …)`: `(DbCommand command, DataCommandContext context) = PrepareRawCommand(SingleResultCommand(sql, parameters), DataCommandOperationType.NonQuery);` (the rest unchanged);
- the three `QueryRawAsync(string, …)`: each `() => PrepareRawRead(sql, parameters, X)` becomes
  `() => { (DbCommand c, DataCommandContext ctx) = PrepareRawCommand(SingleResultCommand(sql, parameters), DataCommandOperationType.Reader); return (c, ctx, X); }`
  with the same mapper expression `X` as before (`_sqlMapper.CreateRowMapper<TResult>`, `_ => mapper`, the selector lambda).

- [ ] **Step 2: Build and run the System.Data tests**

`LIBS="System.Data/System.Data.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings (behaviour unchanged for SQL text).

- [ ] **Step 3: Commit**

```bash
git add System.Data/DataRepository.cs
git commit -m "System.Data: raw commands are built from a DataCommand; a procedure's waiting savepoint statements are sent on their own before it"
```

### Task 6.5: Single-result reads fail loudly

**Files:**
- Modify: `System.Data/DataRepository.cs` (`ReadRowsAsync`, the three `QueryRawAsync`), `System.Data/IDataRepository.cs` (their XML docs)
- Test: `System.Data.Tests/RawSqlResultSetTests.cs` (new; SQLite in memory — copy the repository construction of an existing SQLite repository test, e.g. the one used by `DataQuerySourceTests`)

**Interfaces:**
- Produces: `ReadRowsAsync<T>(prepare, behavior, DataCommand? raw, cancellationToken)` — when `raw` is not null: sends a procedure's pending savepoints, and after the last row throws `InvalidOperationException` if a further result set with columns follows (result sets without columns are skipped). `QueryRawAsync` (all `string` overloads) throws `ArgumentException` when called with a parameter that is not `Input`.

- [ ] **Step 1: Write the failing tests**

```csharp
namespace System.Data.Tests;

/// <summary>A raw query reads one result set: a second one, or an output parameter, fails instead of being lost.</summary>
public sealed class RawSqlResultSetTests
{
	public sealed record Number(long Value);

	[Fact]
	public async Task TrailingResultSet_Throws()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number _ in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
			{
			}
		});

		Assert.Contains("QueryMultipleAsync", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task EarlyBreak_DoesNotCheckTheTrailingSets()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await foreach (Number number in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
		{
			Assert.Equal(1, number.Value);
			break;
		}
	}

	[Fact]
	public async Task TrailingStatementWithoutColumns_IsNotAResultSet()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		List<Number> rows = [];
		await foreach (Number number in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; CREATE TABLE T (Id INTEGER)"))
		{
			rows.Add(number);
		}

		Assert.Single(rows);
	}

	[Fact]
	public void OutputParameter_IsRefused() =>
		Assert.Throws<ArgumentException>(() => SqliteRepositoryFixture.Unopened().QueryRawAsync<Number>(
			"SELECT 1 AS Value",
			[new SqlParameter { Name = "o", Direction = ParameterDirection.Output, Type = typeof(int) }]));

	[Fact]
	public void Procedure_OnSqlite_IsNotSupported() =>
		Assert.Throws<NotSupportedException>(() => SqliteRepositoryFixture.Unopened().QueryRawAsync<Number>(DataCommand.Procedure("p")));
}
```

Create `SqliteRepositoryFixture` in the same file, built like the existing SQLite repository tests of `System.Data.Tests` build their `DataRepository<T>` (shared in-memory connection, `DataConnectionScope` with `SqlDialect.SQLite`, the generated `IDataSqlServiceAccessor`): `static Task<SqliteRepositoryFixture> CreateAsync()`, `static DataRepository<Number> Unopened()`, property `DataRepository<Number> Repository`, `IAsyncDisposable`. If an equivalent fixture already exists, use it.

- [ ] **Step 2: Run to verify they fail**

`LIBS="" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~RawSqlResultSetTests"` → build error: `QueryRawAsync(DataCommand)` does not exist yet (Step 3 adds it). With only the overload added, `TrailingResultSet_Throws` still fails until `ReadRowsAsync` checks the trailing sets.

- [ ] **Step 3: Implement**

`ReadRowsAsync` gains `DataCommand? raw` before the token:

```csharp
	private async IAsyncEnumerable<T> ReadRowsAsync<T>(
		Func<(DbCommand Command, DataCommandContext Context, Func<DbDataReader, Func<DbDataReader, T>> Mapper)> prepare,
		CommandBehavior behavior,
		DataCommand? raw,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		ThrowIfDisposed();
		(DbCommand command, DataCommandContext context, Func<DbDataReader, Func<DbDataReader, T>> mapper) = prepare();
		await using (command.ConfigureAwait(false))
		{
			if (raw is not null)
			{
				await SendPendingBeforeProcedureAsync(raw, cancellationToken).ConfigureAwait(false);
			}

			(DbDataReader reader, CommandObservation observation) = await ExecuteReaderObservedAsync(command, context, behavior, cancellationToken)
				.ConfigureAwait(false);
			try
			{
				Func<DbDataReader, T>? map = null;
				while (true)
				{
					T item;
					try
					{
						if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
						{
							break;
						}

						map ??= mapper(reader);
						item = map(reader);
					}
					catch (Exception exception)
					{
						await observation.FailAsync(exception).ConfigureAwait(false);
						throw;
					}

					yield return item;
				}

				// Hand-written SQL may return more than the one result set this read gives back: a further one would be lost.
				if (raw is not null)
				{
					InvalidOperationException? lost = null;
					try
					{
						if (await HasFurtherResultSetAsync(reader, cancellationToken).ConfigureAwait(false))
						{
							lost = new InvalidOperationException(
								"The command returned more than one result set: read them with QueryMultipleAsync(DataCommand), or the rows of the others are lost.");
						}
					}
					catch (Exception exception)
					{
						await observation.FailAsync(exception).ConfigureAwait(false);
						throw;
					}

					if (lost is not null)
					{
						await observation.FailAsync(lost).ConfigureAwait(false);
						throw lost;
					}
				}
			}
			finally
			{
				await CloseReaderAsync(reader, observation).ConfigureAwait(false);
			}
		}
	}

	/// <summary>Whether a result set with columns follows; those without columns (a statement's count, MySQL's status) are skipped.</summary>
	private static async ValueTask<bool> HasFurtherResultSetAsync(DbDataReader reader, CancellationToken cancellationToken)
	{
		while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
		{
			if (reader.FieldCount > 0)
			{
				return true;
			}
		}

		return false;
	}
```

Every existing call of `ReadRowsAsync` passes `raw: null`. The raw reads:

```csharp
	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryRawAsync<TResult>(
		string sql,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		return QueryRawAsync<TResult>(SingleResultCommand(sql, parameters), cancellationToken);
	}

	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryRawAsync<TResult>(
		string sql,
		Func<DbDataReader, TResult> mapper,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		return QueryRawAsync(SingleResultCommand(sql, parameters), mapper, cancellationToken);
	}

	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryRawAsync<TResult>(
		string sql,
		Expression<Func<TData, TResult>> selector,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		DataCommand command = SingleResultCommand(sql, parameters);
		ArgumentNullException.ThrowIfNull(selector);

		// The SQL is the caller's: its columns are the entity's, so the selector always runs on the materialised entity.
		Func<TData, TResult> project = SelectorCompiler.Client<TData, TResult>(selector) ?? (entity => (TResult)(object)entity);

		return ReadRawAsync<TResult>(command, reader =>
		{
			Func<DbDataReader, TData> read = _sqlMapper.CreateRowMapper<TData>(reader);
			return row => project(read(row));
		}, cancellationToken);
	}

	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryRawAsync<TResult>(DataCommand command, CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		ThrowIfNotASingleResultCommand(command);
		return ReadRawAsync(command, _sqlMapper.CreateRowMapper<TResult>, cancellationToken);
	}

	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryRawAsync<TResult>(
		DataCommand command,
		Func<DbDataReader, TResult> mapper,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		ThrowIfNotASingleResultCommand(command);
		ArgumentNullException.ThrowIfNull(mapper);
		return ReadRawAsync<TResult>(command, _ => mapper, cancellationToken);
	}

	private IAsyncEnumerable<T> ReadRawAsync<T>(DataCommand command, Func<DbDataReader, Func<DbDataReader, T>> mapper, CancellationToken cancellationToken) =>
		ReadRowsAsync(
			() =>
			{
				(DbCommand dbCommand, DataCommandContext context) = PrepareRawCommand(command, DataCommandOperationType.Reader);
				return (dbCommand, context, mapper);
			},
			CommandBehavior.Default,
			command,
			cancellationToken);

	private void ThrowIfNotASingleResultCommand(DataCommand command)
	{
		ArgumentNullException.ThrowIfNull(command);
		ThrowIfUnsupported(command);
		if (command.HasOutputs)
		{
			throw new ArgumentException(
				"A parameter that is not Input has a value this call cannot give back: use ExecuteAsync(DataCommand) or QueryMultipleAsync(DataCommand).",
				nameof(command));
		}
	}
```

`IDataRepository.cs`: add the two `DataCommand` overloads (XML from the spec: "Reads the one result set of a hand-written command…; a further result set with columns throws `InvalidOperationException` after the last row (a consumer that stops early stops the check); a parameter that is not `Input` throws `ArgumentException`; a procedure on SQLite throws `NotSupportedException`"), and add the same single-result rule to the remarks of the three `string` overloads.

- [ ] **Step 4: Run** — `LIBS="System.Data/System.Data.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings. `ForwardingRepository` (`System.Data.Tests/CompiledDataUpdateTests.cs:330`) forwards the two new members to `inner`.

- [ ] **Step 5: Commit**

```bash
git add System.Data/DataRepository.cs System.Data/IDataRepository.cs System.Data.Tests
git commit -m "System.Data: a raw query reads one result set and fails on a further one with columns; output parameters are refused by the single-result reads; QueryRawAsync(DataCommand)"
```

### Task 6.6: `ExecuteAsync(DataCommand)` and `DataCommandResult`

Owner decision (2026-11-09): `DataCommandResult` has a public constructor, so an application can return one from a test
double of `IDataRepository<T>`.

**Files:**
- Create: `System.Data/DataCommandResult.cs`
- Modify: `System.Data/DataRepository.cs` (`ExecuteAsync`), `System.Data/IDataRepository.cs`
- Test: `System.Data.Tests/RawSqlResultSetTests.cs`

**Interfaces:**
- Produces: `public sealed class DataCommandResult { public DataCommandResult(int rowsAffected, IReadOnlyDictionary<string, object?>? outputs = null); public int RowsAffected { get; } public T? GetOutput<T>(string name); internal static DataCommandResult Read(DbCommand command, IReadOnlyList<SqlParameter> parameters, int rowsAffected); }`. `Task<DataCommandResult> ExecuteAsync(DataCommand command, CancellationToken cancellationToken = default)` on `IDataRepository<TData>`. `ExecuteAsync(string, …)` refuses outputs and returns `RowsAffected`.

- [ ] **Step 1: Write the failing tests**

```csharp
	[Fact]
	public async Task Execute_ReturnsTheRowsAffected()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();
		await fixture.Repository.ExecuteAsync("CREATE TABLE T (Id INTEGER)");

		DataCommandResult result = await fixture.Repository.ExecuteAsync(DataCommand.Text(
			"INSERT INTO T (Id) VALUES (@a), (@b)",
			new SqlParameter { Name = "a", Value = 1 },
			new SqlParameter { Name = "b", Value = 2 }));

		Assert.Equal(2, result.RowsAffected);
	}

	[Fact]
	public void GetOutput_ConvertsMatchesNamesAndReadsNullAsDefault()
	{
		var result = new DataCommandResult(-1, new Dictionary<string, object?> { ["@total"] = 42, ["note"] = DBNull.Value });

		Assert.Equal(-1, result.RowsAffected);
		Assert.Equal(42L, result.GetOutput<long>("Total"));
		Assert.Equal(42, result.GetOutput<int>(":TOTAL"));
		Assert.Null(result.GetOutput<string>("@note"));
	}

	[Fact]
	public void GetOutput_OfAnUnknownName_Throws()
	{
		var result = new DataCommandResult(0);

		Assert.Throws<ArgumentException>(() => result.GetOutput<int>("missing"));
	}

	[Fact]
	public void Constructor_RefusesTheSameNameTwice() =>
		Assert.Throws<ArgumentException>(() => new DataCommandResult(0, new Dictionary<string, object?> { ["@a"] = 1, ["A"] = 2 }));

	[Fact]
	public void Execute_String_RefusesAnOutput() =>
		Assert.Throws<ArgumentException>(() => SqliteRepositoryFixture.Unopened().ExecuteAsync(
			"UPDATE T SET Id = 1",
			[new SqlParameter { Name = "o", Direction = ParameterDirection.Output, Type = typeof(int) }]).GetAwaiter().GetResult());
```

SQLite has no output parameters: the outputs read from a real command are tested on the other databases (Task 6.9).

- [ ] **Step 2: Run to verify they fail**

`LIBS="" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~RawSqlResultSetTests"` → build error: `DataCommandResult` does not exist.

- [ ] **Step 3: Implement**

`System.Data/DataCommandResult.cs` (license header first):

```csharp
using System.Data.Common;

namespace System.Data;

/// <summary>
/// What a <see cref="DataCommand"/> gives back besides rows: the rows it affected, and its output parameters and return
/// value, read by name.
/// </summary>
/// <remarks>Built by the repository; an application builds one to return it from a test double of
/// <see cref="IDataRepository{TData}"/>.</remarks>
public sealed class DataCommandResult
{
	private static readonly Dictionary<string, object?> s_none = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, object?> _outputs;

	/// <summary>Initializes a result.</summary>
	/// <param name="rowsAffected">The rows affected; <c>-1</c> when the provider does not report them.</param>
	/// <param name="outputs">The output parameters and the return value, by name — with or without its prefix (<c>@</c>,
	/// <c>:</c>, <c>?</c>), in any casing; <see cref="DBNull"/> is read as <see langword="null"/>. <see langword="null"/>
	/// for none.</param>
	/// <exception cref="ArgumentException">A name is blank, or two names are the same once their prefix is removed.</exception>
	public DataCommandResult(int rowsAffected, IReadOnlyDictionary<string, object?>? outputs = null)
	{
		RowsAffected = rowsAffected;
		if (outputs is null || outputs.Count == 0)
		{
			_outputs = s_none;
			return;
		}

		_outputs = new Dictionary<string, object?>(outputs.Count, StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, object?> output in outputs)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(output.Key, nameof(outputs));
			string name = DataCommand.Bare(output.Key);
			if (!_outputs.TryAdd(name, output.Value is DBNull ? null : output.Value))
			{
				throw new ArgumentException($"The output '{name}' is given twice.", nameof(outputs));
			}
		}
	}

	private DataCommandResult(int rowsAffected, Dictionary<string, object?> outputs)
	{
		RowsAffected = rowsAffected;
		_outputs = outputs;
	}

	/// <summary>Gets the rows affected, as the provider reports them; <c>-1</c> when it does not (<c>SET NOCOUNT ON</c>, a
	/// <c>SELECT</c>).</summary>
	public int RowsAffected { get; }

	/// <summary>Gets the value of an output, input-output or return-value parameter.</summary>
	/// <typeparam name="T">The type to read it as; a provider value is converted as a column's would be.</typeparam>
	/// <param name="name">The parameter's name, with or without its prefix, in any casing.</param>
	/// <returns>The value; <see langword="default"/> for <c>NULL</c>.</returns>
	/// <exception cref="ArgumentException">No output has that name (an input parameter has no value to read back).</exception>
	public T? GetOutput<T>(string name)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		string bare = DataCommand.Bare(name);
		return _outputs.TryGetValue(bare, out object? value)
			? DataScalarConverter.Convert<T>(value)
			: throw new ArgumentException($"The command has no output parameter '{bare}' (an input parameter has no value to read back).", nameof(name));
	}

	/// <summary>The result of a command that has run, its reader (if any) closed: the values of the parameters that are not
	/// inputs, by index — the binder adds one provider parameter per <see cref="SqlParameter"/>, in order.</summary>
	internal static DataCommandResult Read(DbCommand command, IReadOnlyList<SqlParameter> parameters, int rowsAffected)
	{
		Dictionary<string, object?>? outputs = null;
		for (int index = 0; index < parameters.Count; index++)
		{
			if (parameters[index].Direction is not ParameterDirection.Input)
			{
				object? value = command.Parameters[index].Value;
				(outputs ??= new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase))[DataCommand.Bare(parameters[index].Name)] =
					value is DBNull ? null : value;
			}
		}

		return new DataCommandResult(rowsAffected, outputs ?? s_none);
	}
}
```

`DataRepository.cs`:

```csharp
	/// <inheritdoc />
	public virtual async Task<int> ExecuteAsync(
		string sql,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		DataCommandResult result = await ExecuteAsync(SingleResultCommand(sql, parameters), cancellationToken).ConfigureAwait(false);
		return result.RowsAffected;
	}

	/// <inheritdoc />
	public virtual async Task<DataCommandResult> ExecuteAsync(DataCommand command, CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		ArgumentNullException.ThrowIfNull(command);
		ThrowIfUnsupported(command);

		(DbCommand dbCommand, DataCommandContext context) = PrepareRawCommand(command, DataCommandOperationType.NonQuery);
		await using (dbCommand.ConfigureAwait(false))
		{
			await SendPendingBeforeProcedureAsync(command, cancellationToken).ConfigureAwait(false);
			int affected = await ExecuteNonQueryInterceptedAsync(dbCommand, context, cancellationToken).ConfigureAwait(false);
			return DataCommandResult.Read(dbCommand, command.Parameters, affected);
		}
	}
```

`IDataRepository.cs`: the new member, documented per the spec ("Runs a hand-written command — SQL text or a stored procedure — with `ExecuteNonQuery`: rows it returns are not read (use `QueryMultipleAsync`); gives back the rows affected and the output parameters"); the `string` overload's remarks state it refuses a parameter that is not `Input`. `ForwardingRepository` forwards it.

- [ ] **Step 4: Run** — `LIBS="System.Data/System.Data.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Data/DataCommandResult.cs System.Data/DataRepository.cs System.Data/IDataRepository.cs System.Data.Tests
git commit -m "System.Data: ExecuteAsync(DataCommand) gives back the rows affected and the output parameters and return value (DataCommandResult, public constructor for test doubles)"
```

### Task 6.7: `QueryMultipleAsync` and `DataResultSets`

**Files:**
- Create: `System.Data/DataResultSets.cs`
- Modify: `System.Data/DataRepository.cs` (`QueryMultipleAsync`, `CommandObservation.EndAsync`), `System.Data/IDataRepository.cs`
- Test: `System.Data.Tests/RawSqlResultSetTests.cs`

**Interfaces:**
- Produces: `public sealed class DataResultSets : IAsyncDisposable` with `public static DataResultSets FromMemory(DataCommandResult result, params IEnumerable[] resultSets)` (owner decision 2026-11-09: an application builds one for a test double), `Task<IReadOnlyList<T>> ReadAsync<T>(CancellationToken = default)`, `Task<IReadOnlyList<T>> ReadAsync<T>(Func<DbDataReader, T> map, CancellationToken = default)`, `Task<DataCommandResult> CompleteAsync(CancellationToken = default)`, `ValueTask DisposeAsync()`; internal constructor `(DbCommand command, DbDataReader reader, IReadOnlyList<SqlParameter> parameters, IDataSqlMapper mapper, Func<Exception?, ValueTask> end)`. `Task<DataResultSets> QueryMultipleAsync(DataCommand command, CancellationToken cancellationToken = default)` on `IDataRepository<TData>`.

- [ ] **Step 1: Write the failing tests**

```csharp
	[Fact]
	public async Task Multiple_ReadsEachResultSetInOrder()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text(
			"SELECT 1 AS Value UNION ALL SELECT 2; CREATE TABLE Skipped (Id INTEGER); SELECT 3 AS Value"));

		Assert.Equal([1L, 2L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		Assert.Equal([3L], (await sets.ReadAsync(reader => new Number(reader.GetInt64(0)))).Select(n => n.Value));
		await Assert.ThrowsAsync<InvalidOperationException>(() => sets.ReadAsync<Number>());
		DataCommandResult result = await sets.CompleteAsync();
		Assert.True(result.RowsAffected >= -1);
	}

	[Fact]
	public async Task CompleteTooEarly_ThenRead_DoesNotSkipTheSet()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));
		Assert.Equal([1L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		await Assert.ThrowsAsync<InvalidOperationException>(() => sets.CompleteAsync());

		Assert.Equal([2L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		_ = await sets.CompleteAsync();
	}

	[Fact]
	public async Task Complete_WithAnUnreadResultSet_Throws()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));
		_ = await sets.ReadAsync<Number>();

		await Assert.ThrowsAsync<InvalidOperationException>(() => sets.CompleteAsync());
	}

	[Fact]
	public async Task Dispose_WithoutComplete_DoesNotThrow()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));

		await sets.DisposeAsync();
		await Assert.ThrowsAsync<ObjectDisposedException>(() => sets.ReadAsync<Number>());
	}

	[Fact]
	public async Task ReadFailure_ThenDispose_ReportsOneFailure()
	{
		var interceptor = new CountingInterceptor();
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync(interceptor);

		DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 'not a number' AS Value"));
		await Assert.ThrowsAnyAsync<Exception>(() => sets.ReadAsync(reader => new Number(reader.GetInt64(0))));
		await sets.DisposeAsync();

		Assert.Equal(1, interceptor.Failed);
		Assert.Equal(0, interceptor.Executed);
	}

	[Fact]
	public async Task FromMemory_ReadsTheGivenSets_ThenTheResult()
	{
		var result = new DataCommandResult(-1, new Dictionary<string, object?> { ["total"] = 2 });

		await using DataResultSets sets = DataResultSets.FromMemory(result, new[] { new Number(5) }, new[] { new Number(10), new Number(20) });

		Assert.Equal([5L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		// In memory the rows are already the type asked for: the mapper is not called.
		Assert.Equal([10L, 20L], (await sets.ReadAsync<Number>(_ => throw new InvalidOperationException("not called"))).Select(n => n.Value));
		await Assert.ThrowsAsync<InvalidOperationException>(() => sets.ReadAsync<Number>());
		Assert.Equal(2, (await sets.CompleteAsync()).GetOutput<int>("total"));
	}

	[Fact]
	public async Task FromMemory_UnreadSet_FailsComplete()
	{
		await using DataResultSets sets = DataResultSets.FromMemory(new DataCommandResult(0), new[] { new Number(1) });

		await Assert.ThrowsAsync<InvalidOperationException>(() => sets.CompleteAsync());
	}
```

`CountingInterceptor` (in the test file): a `DataCommandInterceptor` subclass overriding `CommandExecutedAsync` and `CommandFailedAsync` to increment `Executed`/`Failed` (see `IDataCommandInterceptor` for the exact signatures); `SqliteRepositoryFixture.CreateAsync(IDataCommandInterceptor? interceptor = null)` passes it to the repository constructor.

- [ ] **Step 2: Run to verify they fail** → build error.

- [ ] **Step 3: Implement**

`System.Data/DataResultSets.cs`:

```csharp
using System.Collections;
using System.Data.Common;

namespace System.Data;

/// <summary>
/// The result sets of one <see cref="DataCommand"/>, read in order, then its output parameters: from
/// <see cref="IDataRepository{TData}.QueryMultipleAsync(DataCommand, CancellationToken)"/>, or built in memory with
/// <see cref="FromMemory"/> for a test double.
/// </summary>
/// <remarks>
/// <para><see cref="ReadAsync{T}(CancellationToken)"/> reads the next result set with columns; one without columns (a
/// statement's count, MySQL's status) is skipped. <see cref="CompleteAsync"/> checks that no result set is left — one would
/// be lost — closes the reader and gives back the output parameters, which a provider fills only then.</para>
/// <para>The connection is busy until it is disposed: another command on the same connection fails on a provider without
/// multiple active result sets. Dispose it (<c>await using</c>); without <see cref="CompleteAsync"/> nothing is checked.</para>
/// </remarks>
public sealed class DataResultSets : IAsyncDisposable
{
	// A command's result sets: the reader, its command, the parameters to read back, the mapper and the observation's end.
	private readonly DbCommand? _command;
	private readonly DbDataReader? _reader;
	private readonly IReadOnlyList<SqlParameter> _parameters = [];
	private readonly IDataSqlMapper? _mapper;
	private readonly Func<Exception?, ValueTask>? _end;

	// Result sets built in memory (FromMemory): the rows of each, and the result CompleteAsync gives back.
	private readonly IEnumerable[]? _memory;
	private readonly DataCommandResult? _memoryResult;

	private int _read;
	private bool _onUnreadSet = true; // the reader starts on the first result set
	private bool _closed;

	internal DataResultSets(DbCommand command, DbDataReader reader, IReadOnlyList<SqlParameter> parameters, IDataSqlMapper mapper, Func<Exception?, ValueTask> end)
	{
		_command = command;
		_reader = reader;
		_parameters = parameters;
		_mapper = mapper;
		_end = end;
	}

	private DataResultSets(DataCommandResult result, IEnumerable[] resultSets)
	{
		_memoryResult = result;
		_memory = resultSets;
	}

	/// <summary>
	/// Result sets held in memory, for a test double of <see cref="IDataRepository{TData}"/>: each
	/// <see cref="ReadAsync{T}(CancellationToken)"/> gives back the next set's rows, each one already a <c>T</c> (the mapper of
	/// <see cref="ReadAsync{T}(Func{DbDataReader, T}, CancellationToken)"/> is not called), and <see cref="CompleteAsync"/>
	/// gives back <paramref name="result"/> once every set was read.
	/// </summary>
	/// <param name="result">The rows affected and the output parameters <see cref="CompleteAsync"/> gives back.</param>
	/// <param name="resultSets">The rows of each result set, in order.</param>
	/// <returns>The result sets.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="result"/>, <paramref name="resultSets"/> or one of the sets is
	/// <see langword="null"/>.</exception>
	public static DataResultSets FromMemory(DataCommandResult result, params IEnumerable[] resultSets)
	{
		ArgumentNullException.ThrowIfNull(result);
		ArgumentNullException.ThrowIfNull(resultSets);
		foreach (IEnumerable set in resultSets)
		{
			ArgumentNullException.ThrowIfNull(set, nameof(resultSets));
		}

		return new DataResultSets(result, [.. resultSets]);
	}

	/// <summary>Reads the next result set, each row mapped as <c>QueryRawAsync&lt;T&gt;</c> maps it.</summary>
	/// <exception cref="InvalidOperationException">No result set is left.</exception>
	public Task<IReadOnlyList<T>> ReadAsync<T>(CancellationToken cancellationToken = default) =>
		_memory is not null ? ReadMemory<T>() : ReadSetAsync(_mapper!.CreateRowMapper<T>, cancellationToken);

	/// <summary>Reads the next result set, each row mapped by <paramref name="map"/>, which gets the reader on the row and must
	/// not keep it.</summary>
	/// <exception cref="InvalidOperationException">No result set is left.</exception>
	public Task<IReadOnlyList<T>> ReadAsync<T>(Func<DbDataReader, T> map, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(map);
		return _memory is not null ? ReadMemory<T>() : ReadSetAsync(_ => map, cancellationToken);
	}

	/// <summary>Checks that every result set was read, closes the reader and gives back the rows affected and the output
	/// parameters.</summary>
	/// <exception cref="InvalidOperationException">A result set with columns was not read.</exception>
	public async Task<DataCommandResult> CompleteAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(_closed, this);

		if (_memory is not null)
		{
			if (_read < _memory.Length)
			{
				throw new InvalidOperationException(
					$"The command returned a result set after the {_read} read: read it with ReadAsync, or its rows are lost.");
			}

			_closed = true;
			return _memoryResult!;
		}

		bool unread;
		try
		{
			unread = await MoveToNextSetAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		// The caller's mistake, not the command's failure: the set stays current, to be read.
		if (unread)
		{
			throw new InvalidOperationException(
				$"The command returned a result set after the {_read} read: read it with ReadAsync, or its rows are lost.");
		}

		DataCommandResult result;
		try
		{
			int affected = _reader!.RecordsAffected;
			await _reader.DisposeAsync().ConfigureAwait(false);
			result = DataCommandResult.Read(_command!, _parameters, affected);
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		await CloseAsync(failure: null).ConfigureAwait(false);
		return result;
	}

	/// <inheritdoc/>
	public ValueTask DisposeAsync()
	{
		if (_memory is not null)
		{
			_closed = true;
			return default;
		}

		return _closed ? default : CloseAsync(failure: null);
	}

	// The next in-memory set: its rows, each a T.
	private Task<IReadOnlyList<T>> ReadMemory<T>()
	{
		ObjectDisposedException.ThrowIf(_closed, this);
		if (_read >= _memory!.Length)
		{
			throw new InvalidOperationException($"The command returned {_read} result set(s): there is no result set {_read + 1}.");
		}

		List<T> rows = [];
		foreach (object? row in _memory[_read])
		{
			rows.Add((T)row!);
		}

		_read++;
		return Task.FromResult<IReadOnlyList<T>>(rows);
	}

	private async Task<IReadOnlyList<T>> ReadSetAsync<T>(Func<DbDataReader, Func<DbDataReader, T>> mapperFor, CancellationToken cancellationToken)
	{
		ObjectDisposedException.ThrowIf(_closed, this);
		bool found;
		try
		{
			found = await MoveToNextSetAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		if (!found)
		{
			throw new InvalidOperationException($"The command returned {_read} result set(s): there is no result set {_read + 1}.");
		}

		List<T> rows = [];
		try
		{
			Func<DbDataReader, T>? map = null;
			while (await _reader.ReadAsync(cancellationToken).ConfigureAwait(false))
			{
				map ??= mapperFor(_reader);
				rows.Add(map(_reader));
			}
		}
		catch (Exception exception)
		{
			await CloseAsync(exception).ConfigureAwait(false);
			throw;
		}

		_onUnreadSet = false;
		_read++;
		return rows;
	}

	// The current set when it has not been read (the first one, or one CompleteAsync found), else the next one reached with
	// NextResult; sets without columns are skipped. Leaves the reader on the set found, unread.
	private async ValueTask<bool> MoveToNextSetAsync(CancellationToken cancellationToken)
	{
		bool has = _onUnreadSet || await _reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
		while (has && _reader.FieldCount == 0)
		{
			has = await _reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
		}

		_onUnreadSet = has;
		return has;
	}

	// Closes once: the reader, the command, then the command's one observation — the failure that closed it, else a failure
	// of the closing itself (rethrown), else a success.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A failure while closing is reported to the observation, then rethrown unless an earlier failure is already being thrown.")]
	private async ValueTask CloseAsync(Exception? failure)
	{
		if (_closed)
		{
			return;
		}

		_closed = true;
		Exception? closing = null;
		try
		{
			await _reader.DisposeAsync().ConfigureAwait(false);
			await _command.DisposeAsync().ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			closing = exception;
		}

		await _end(failure ?? closing).ConfigureAwait(false);
		if (failure is null && closing is not null)
		{
			Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(closing);
		}
	}
}
```

A first `ReadAsync` reads the first set with columns: a first set without columns (a statement before the `SELECT`) is skipped.

The reader-path members (`ReadSetAsync`, `MoveToNextSetAsync`, `CloseAsync`) run only for a command's result sets: they use the nullable fields with `!` (`_reader!`, `_command!`, `_end!`), which the nullable analysis requires (warnings are errors).

`DataRepository.cs` — in `CommandObservation`, add:

```csharp
		/// <summary>Ends the observation: a success without a row count, or <paramref name="failure"/>.</summary>
		public ValueTask EndAsync(Exception? failure) =>
			failure is null ? SucceedAsync(rowsAffected: null, CancellationToken.None) : FailAsync(failure);
```

and the member:

```csharp
	/// <inheritdoc />
	public virtual async Task<DataResultSets> QueryMultipleAsync(DataCommand command, CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		ArgumentNullException.ThrowIfNull(command);
		ThrowIfUnsupported(command);

		(DbCommand dbCommand, DataCommandContext context) = PrepareRawCommand(command, DataCommandOperationType.Reader);
		try
		{
			await SendPendingBeforeProcedureAsync(command, cancellationToken).ConfigureAwait(false);
			(DbDataReader reader, CommandObservation observation) = await ExecuteReaderObservedAsync(dbCommand, context, CommandBehavior.Default, cancellationToken)
				.ConfigureAwait(false);
			return new DataResultSets(dbCommand, reader, command.Parameters, _sqlMapper, observation.EndAsync);
		}
		catch
		{
			await dbCommand.DisposeAsync().ConfigureAwait(false);
			throw;
		}
	}
```

`IDataRepository.cs`: the member with the spec's documentation (opens the reader before it returns; the command runs when awaited). `ForwardingRepository` forwards it.

- [ ] **Step 4: Run** → PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Data/DataResultSets.cs System.Data/DataRepository.cs System.Data/IDataRepository.cs System.Data.Tests
git commit -m "System.Data: QueryMultipleAsync(DataCommand) — every result set read in order (DataResultSets), then the output parameters; an unread result set fails CompleteAsync"
```

### Task 6.8: Methods dedicated to stored procedures

The `DataCommand` members serve SQL text and procedures alike; these name the common case. Each is the same call as
its `DataCommand` counterpart with `DataCommand.Procedure(name, parameters)`, with the same rules (checks of
`DataCommand`, single result set, outputs refused by the streamed reads, `NotSupportedException` on SQLite).

**Files:**
- Modify: `System.Data/IDataRepository.cs`, `System.Data/DataRepository.cs`, `System.Data.Tests/CompiledDataUpdateTests.cs` (`ForwardingRepository`)
- Test: `System.Data.Tests/RawSqlResultSetTests.cs`

**Interfaces:**
- Consumes: `ExecuteAsync(DataCommand, CancellationToken)` (Task 6.6), `QueryMultipleAsync(DataCommand, CancellationToken)` (Task 6.7), `QueryRawAsync<TResult>(DataCommand, …)` (Task 6.5), `DataCommand.Procedure` (Task 6.2).
- Produces, on `IDataRepository<TData>` and as `public virtual` members of `DataRepository<TData>`:

```csharp
Task<DataCommandResult> ExecuteProcedureAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

Task<DataResultSets> QueryProcedureMultipleAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(string name, Func<DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);
```

They are interface members implemented by the class, not default interface members: a default member is reachable only
through the interface, and a variable typed `DataRepository<T>` (or a subclass) could not call it.

- [ ] **Step 1: Write the failing tests**

SQLite has no procedures, so the unit tests check the rules shared with the `DataCommand` members; the database behaviour
is covered by Task 6.9.

```csharp
	[Fact]
	public void ProcedureMethods_OnSqlite_AreNotSupported()
	{
		DataRepository<Number> repository = SqliteRepositoryFixture.Unopened();

		Assert.Throws<NotSupportedException>(() => repository.QueryProcedureAsync<Number>("p"));
		Assert.Throws<NotSupportedException>(() => repository.QueryProcedureAsync("p", reader => new Number(reader.GetInt64(0))));
		Assert.Throws<NotSupportedException>(() => repository.ExecuteProcedureAsync("p").GetAwaiter().GetResult());
		Assert.Throws<NotSupportedException>(() => repository.QueryProcedureMultipleAsync("p").GetAwaiter().GetResult());
	}

	[Fact]
	public void ProcedureMethods_CheckTheirArguments()
	{
		DataRepository<Number> repository = SqliteRepositoryFixture.Unopened();

		Assert.Throws<ArgumentException>(() => repository.QueryProcedureAsync<Number>(" "));
		Assert.Throws<ArgumentException>(() => repository.ExecuteProcedureAsync("").GetAwaiter().GetResult());
		Assert.Throws<ArgumentException>(() => repository.QueryProcedureMultipleAsync("p",
			[new SqlParameter { Name = "a", Value = 1 }, new SqlParameter { Name = "@A", Value = 2 }]).GetAwaiter().GetResult());
	}

	[Fact]
	public void QueryProcedure_RefusesAnOutput() =>
		Assert.Throws<ArgumentException>(() => SqliteRepositoryFixture.Unopened().QueryProcedureAsync<Number>(
			"p",
			[new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) }]));
```

In `QueryProcedure_RefusesAnOutput` the output is checked before the dialect: `ThrowIfNotASingleResultCommand` runs the
output check first (see Step 3), so the test passes on SQLite.

- [ ] **Step 2: Run to verify they fail**

`LIBS="" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ProcedureMethods|FullyQualifiedName~QueryProcedure"` → build error: the methods do not exist.

- [ ] **Step 3: Implement**

`DataRepository.cs`, after `QueryMultipleAsync`:

```csharp
	/// <inheritdoc />
	public virtual Task<DataCommandResult> ExecuteProcedureAsync(
		string name,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default) =>
		ExecuteAsync(DataCommand.Procedure(name, parameters ?? []), cancellationToken);

	/// <inheritdoc />
	public virtual Task<DataResultSets> QueryProcedureMultipleAsync(
		string name,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default) =>
		QueryMultipleAsync(DataCommand.Procedure(name, parameters ?? []), cancellationToken);

	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(
		string name,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default) =>
		QueryRawAsync<TResult>(DataCommand.Procedure(name, parameters ?? []), cancellationToken);

	/// <inheritdoc />
	public virtual IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(
		string name,
		Func<DbDataReader, TResult> mapper,
		IEnumerable<SqlParameter>? parameters = null,
		CancellationToken cancellationToken = default) =>
		QueryRawAsync(DataCommand.Procedure(name, parameters ?? []), mapper, cancellationToken);
```

`ExecuteAsync` and `QueryMultipleAsync` are `async` methods: a `NotSupportedException` or `ArgumentException` raised
inside them reaches the caller through the returned task, which the tests above read with `GetAwaiter().GetResult()`.
`DataCommand.Procedure` itself throws synchronously for a blank name or duplicate parameters, before any task exists:
both are covered by `Assert.Throws`.

In `ThrowIfNotASingleResultCommand` (Task 6.5), check the outputs before the dialect, so a misuse is reported as such
on every database:

```csharp
	private void ThrowIfNotASingleResultCommand(DataCommand command)
	{
		ArgumentNullException.ThrowIfNull(command);
		if (command.HasOutputs)
		{
			throw new ArgumentException(
				"A parameter that is not Input has a value this call cannot give back: use ExecuteAsync(DataCommand) or QueryMultipleAsync(DataCommand).",
				nameof(command));
		}

		ThrowIfUnsupported(command);
	}
```

`IDataRepository.cs`, after `QueryMultipleAsync`, the four members with this documentation (adapt the summary to each):

```csharp
	/// <summary>
	/// Runs the stored procedure <paramref name="name"/> with <c>ExecuteNonQuery</c> and gives back the rows it affected, its
	/// output parameters and its return value: <c>ExecuteAsync(DataCommand.Procedure(name, parameters))</c>.
	/// </summary>
	/// <param name="name">The procedure's name, schema-qualified as the database expects (<c>dbo.CloseOrder</c>).</param>
	/// <param name="parameters">Its parameters; their names are the procedure's. An output or a return value has a
	/// <see cref="SqlParameter.Type"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The rows affected and the outputs, read with <see cref="DataCommandResult.GetOutput{T}(string)"/>.</returns>
	/// <remarks>Rows the procedure returns are not read: use <see cref="QueryProcedureMultipleAsync"/>.</remarks>
	/// <exception cref="ArgumentException">A blank name, or parameters <see cref="DataCommand"/> refuses.</exception>
	/// <exception cref="NotSupportedException">The database is SQLite, which has no stored procedures.</exception>
	Task<DataCommandResult> ExecuteProcedureAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);
```

- `QueryProcedureMultipleAsync`: "Calls the stored procedure and reads its result sets in order, then its output parameters: `QueryMultipleAsync(DataCommand.Procedure(name, parameters))`." Returns `DataResultSets`; same exceptions.
- `QueryProcedureAsync<TResult>` (both): "Reads the one result set of the stored procedure, each row mapped as `QueryRawAsync<TResult>` maps it (or by `mapper`): `QueryRawAsync(DataCommand.Procedure(name, parameters))`." Remarks: "A further result set with columns throws `InvalidOperationException` after the last row; a parameter that is not `Input` throws `ArgumentException` (use `ExecuteProcedureAsync` or `QueryProcedureMultipleAsync`). The arguments are checked when the method is called; the procedure runs when the sequence is enumerated."

`ForwardingRepository` (`System.Data.Tests/CompiledDataUpdateTests.cs:330`) forwards the four members to `inner`.

- [ ] **Step 4: Run** — `LIBS="System.Data/System.Data.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Data/IDataRepository.cs System.Data/DataRepository.cs System.Data.Tests
git commit -m "System.Data: ExecuteProcedureAsync, QueryProcedureAsync and QueryProcedureMultipleAsync — the DataCommand members for a stored procedure called by name"
```

### Task 6.9: Integration tests on the real databases

**Files:**
- Create: `System.Data.IntegrationTests/ProcedureTests.cs`
- Read first: `System.Data.IntegrationTests/MultipleResultsTests.cs` and `Support/DatabaseFixture.cs` (how a test gets a repository per database and runs setup SQL).

**Interfaces:**
- Consumes: `DataCommand`, `ExecuteAsync(DataCommand)`, `QueryMultipleAsync`, `QueryRawAsync(DataCommand)`, `SqlParameter.Configure`.

- [ ] **Step 1: Write the tests**

One test class following `MultipleResultsTests`' structure (same fixture, same per-dialect `[Theory]`/member data pattern). Setup SQL per database, run through the fixture's raw execution before each test:

SQL Server:

```sql
CREATE OR ALTER PROCEDURE dbo.XpCustomer @id INT, @total INT OUTPUT AS
BEGIN
  SET NOCOUNT ON;
  SELECT @id AS Value;
  SELECT 10 AS Value UNION ALL SELECT 20;
  SET @total = 2;
  RETURN 7;
END
```

MySQL:

```sql
DROP PROCEDURE IF EXISTS XpCustomer;
CREATE PROCEDURE XpCustomer(IN id INT, OUT total INT)
BEGIN
  SELECT id AS Value;
  SELECT 10 AS Value UNION ALL SELECT 20;
  SET total = 2;
END
```

Oracle (implicit results, then a ref cursor):

```sql
CREATE OR REPLACE PROCEDURE XpCustomer(id IN NUMBER, total OUT NUMBER) AS
  c1 SYS_REFCURSOR; c2 SYS_REFCURSOR;
BEGIN
  OPEN c1 FOR SELECT id AS Value FROM DUAL; DBMS_SQL.RETURN_RESULT(c1);
  OPEN c2 FOR SELECT 10 AS Value FROM DUAL UNION ALL SELECT 20 FROM DUAL; DBMS_SQL.RETURN_RESULT(c2);
  total := 2;
END;
```

```sql
CREATE OR REPLACE PROCEDURE XpCursor(rows OUT SYS_REFCURSOR) AS
BEGIN
  OPEN rows FOR SELECT 10 AS Value FROM DUAL UNION ALL SELECT 20 FROM DUAL;
END;
```

PostgreSQL:

```sql
CREATE OR REPLACE PROCEDURE xp_total(INOUT total INT) LANGUAGE plpgsql AS $$ BEGIN total := total + 1; END $$;
CREATE OR REPLACE FUNCTION xp_rows(n INT) RETURNS TABLE(value INT) LANGUAGE sql AS $$ SELECT generate_series(1, n) $$;
```

Tests (each against its database):

```csharp
	// SQL Server and MySQL: two result sets, an output, (SQL Server) a return value.
	[Theory]
	[MemberData(nameof(ProcedureDialects))] // SqlServer, MySql
	public async Task Procedure_ReadsBothSets_ThenTheOutputs(SqlDialect dialect)
	{
		DataRepository<Number> repository = /* fixture repository for dialect */;
		var parameters = new List<SqlParameter>
		{
			new() { Name = "id", Value = 5 },
			new() { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) },
		};
		if (dialect is SqlDialect.SqlServer)
		{
			parameters.Add(new() { Name = "ret", Direction = ParameterDirection.ReturnValue, Type = typeof(int) });
		}

		await using DataResultSets sets = await repository.QueryProcedureMultipleAsync(dialect is SqlDialect.SqlServer ? "dbo.XpCustomer" : "XpCustomer", parameters);

		Assert.Equal([5], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		Assert.Equal([10, 20], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		DataCommandResult result = await sets.CompleteAsync();
		Assert.Equal(2, result.GetOutput<int>("total"));
		if (dialect is SqlDialect.SqlServer)
		{
			Assert.Equal(7, result.GetOutput<int>("ret"));
			Assert.Equal(-1, result.RowsAffected);
		}
	}

	[Fact] // Oracle: implicit results and an output
	public async Task Oracle_ImplicitResults_ThenTheOutput() { /* XpCustomer as above, parameter names id/total */ }

	[Fact] // Oracle: a ref cursor output read as a result set
	public async Task Oracle_RefCursor_IsAResultSet()
	{
		// new SqlParameter { Name = "rows", Direction = ParameterDirection.Output,
		//     Configure = p => ((Oracle.ManagedDataAccess.Client.OracleParameter)p).OracleDbType = Oracle.ManagedDataAccess.Client.OracleDbType.RefCursor }
		// QueryProcedureMultipleAsync("XpCursor", [that]) → ReadAsync<Number>() = [10, 20]; CompleteAsync().
	}

	[Fact] // Oracle: an anonymous block with an output bind
	public async Task Oracle_AnonymousBlock_Output()
	{
		// ExecuteAsync(DataCommand.Text("BEGIN :total := 41 + 1; END;", new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) }))
		// → GetOutput<int>("total") == 42.
	}

	[Fact] // PostgreSQL: INOUT through ExecuteAsync, rows through a function
	public async Task PostgreSql_ProcedureInOut_AndFunctionRows()
	{
		// ExecuteProcedureAsync("xp_total", [new SqlParameter { Name = "total", Value = 1, Direction = ParameterDirection.InputOutput, Type = typeof(int) }])
		// → GetOutput<int>("total") == 2.
		// QueryRawAsync<Number>(DataCommand.Text("SELECT value AS \"Value\" FROM xp_rows(@n)", new SqlParameter { Name = "n", Value = 3 })) → [1, 2, 3].
	}

	[Fact] // SQL Server: one result set streamed by name; a second one fails after the rows; ExecuteProcedureAsync gives the outputs
	public async Task SqlServer_ProcedureMethods()
	{
		// Setup: CREATE OR ALTER PROCEDURE dbo.XpRows @n INT AS BEGIN SET NOCOUNT ON; SELECT TOP (@n) v AS Value FROM (VALUES (1), (2), (3)) AS t(v) ORDER BY v; END
		// QueryProcedureAsync<Number>("dbo.XpRows", [new SqlParameter { Name = "n", Value = 3 }]) → [1, 2, 3].
		// QueryProcedureAsync("dbo.XpRows", reader => reader.GetInt32(0), [new SqlParameter { Name = "n", Value = 2 }]) → [1, 2].
		// Enumerating QueryProcedureAsync<Number>("dbo.XpCustomer", [id = 5]) to the end → InvalidOperationException (two result sets).
		// ExecuteProcedureAsync("dbo.XpCustomer", [id = 5, total Output int, ret ReturnValue int]) → GetOutput<int>("total") == 2,
		//   GetOutput<int>("ret") == 7 (its rows are not read).
	}

	[Theory] // every database: a two-set text through QueryRawAsync throws after the rows
	[MemberData(nameof(AllDialects))]
	public async Task RawQuery_TwoSets_Throws(SqlDialect dialect) { /* "SELECT 1 AS Value; SELECT 2 AS Value" (Oracle: skip — ODP.NET runs one statement per command) */ }

	[Fact] // SQL Server: a procedure inside a deferred savepoint is rolled back with it
	public async Task SqlServer_ProcedureInsideASavepoint_IsRolledBackWithIt() { /* follow DeferredSavepointTests: open a transaction, set a savepoint, ExecuteAsync(DataCommand.Procedure) that inserts a row, roll back to the savepoint, assert the row is gone */ }
```

Each commented body is written out in full, in the style of `MultipleResultsTests` (the comments above state exactly what each does; `Number` is a record with an `int Value` column type matching each database's integer type — use `long` where the provider returns `Int64`, as `MultipleResultsTests` does).

- [ ] **Step 2: Run the integration tests**

`P=System.Data.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh "FullyQualifiedName~ProcedureTests"`
Expected: PASS. Settle the three points of the spec's "To verify during implementation" here:
- Npgsql: if `CommandType.StoredProcedure` cannot bind `INOUT` by name, document in the README that PostgreSQL procedure parameters are positional (in declaration order) and keep the test with the parameters in that order.
- ODP.NET: if implicit results or the ref cursor do not surface through `NextResult`, the Oracle README paragraph states what does, and the corresponding test asserts it.
- MySqlConnector: if reading the procedure's metadata needs a privilege the test user lacks, grant it in the fixture's setup and state the privilege in the README.

Then the whole project: `P=System.Data.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh` → PASS (146 previous tests + the new ones).

- [ ] **Step 3: Commit**

```bash
git add System.Data.IntegrationTests/ProcedureTests.cs
git commit -m "System.Data.IntegrationTests: stored procedures, outputs and several result sets on SQL Server, MySQL, Oracle and PostgreSQL"
```

### Task 6.10: No observation object when nothing observes

**Files:**
- Modify: `System.Data/DataRepository.cs` (`StartObservingAsync`, `CommandObservation`), `System.Data/DataTelemetry.cs`
- Test: `System.Data.Tests` — the telemetry test file

**Interfaces:**
- Produces: `internal static bool DataTelemetry.IsObserved => Source.HasListeners() || Duration.Enabled;`. With the no-op interceptor (`_interceptor.GetType() == typeof(DataCommandInterceptor)`) and no telemetry listener, `StartObservingAsync` returns the shared `CommandObservation.None`.

- [ ] **Step 1: Write the failing test**

A test that a command run with the default interceptor and a telemetry listener attached is still recorded (the guard must not skip a listened command): in the telemetry test file, with its listener helper attached, run one `ExecuteAsync` on a SQLite repository built without interceptor and assert one activity was recorded. Then a second test with no listener attached runs a command and succeeds (the shared observation is a no-op).

- [ ] **Step 2: Implement**

`DataTelemetry`:

```csharp
	/// <summary>Whether a span or the duration histogram has a listener: a command is observed only then.</summary>
	internal static bool IsObserved => Source.HasListeners() || Duration.Enabled;
```

`DataRepository.StartObservingAsync`:

```csharp
	private async ValueTask<CommandObservation> StartObservingAsync(DataCommandContext context, CancellationToken cancellationToken)
	{
		await ConnectionScope.EnsureOpenAsync(cancellationToken).ConfigureAwait(false);

		// Nothing observes: the no-op interceptor and no telemetry listener. The shared observation does nothing.
		if (_interceptor.GetType() == typeof(DataCommandInterceptor) && !DataTelemetry.IsObserved)
		{
			return CommandObservation.None;
		}

		await NotifyExecutingAsync(context, cancellationToken).ConfigureAwait(false);

		bool recordCommandText = _interceptor is DataCommandInterceptorChain { Telemetry.RecordCommandText: true };
		return new CommandObservation(this, context, DataTelemetry.StartCommand(context, ConnectionScope.Dialect, recordCommandText), Stopwatch.GetTimestamp());
	}
```

`CommandObservation` (a private nested class with a primary constructor and `private int _ended;`): add

```csharp
		/// <summary>The observation of a command nothing observes: already ended, so its callbacks return at once.</summary>
		public static readonly CommandObservation None = Ended();

		private static CommandObservation Ended()
		{
			var observation = new CommandObservation(null!, default, null, 0);
			observation._ended = 1;
			return observation;
		}
```

Its `SucceedAsync`/`FailAsync` exchange `_ended` with 1, find 1, and do nothing; the shared instance is never ended differently.

- [ ] **Step 3: Run** — `LIBS="System.Data/System.Data.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS.

- [ ] **Step 4: Commit**

```bash
git add System.Data/DataRepository.cs System.Data/DataTelemetry.cs System.Data.Tests
git commit -m "System.Data: no observation object per command when nothing observes (the no-op interceptor and no telemetry listener)"
```

### Task 6.11: AOT probe, documentation, verification, pull request

**Files:**
- Modify: `AotProbe/Program.cs` (`ExerciseDataSqliteAsync`), `System.Data/README.md`, `CHANGELOG.md`

- [ ] **Step 1: AOT probe**

In `ExerciseDataSqliteAsync`, after its existing raw-SQL checks, using the probe's repository and `Require` helper:

```csharp
		await using (DataResultSets sets = await repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Id; SELECT 2 AS Id")).ConfigureAwait(false))
		{
			Require((await sets.ReadAsync(reader => reader.GetInt64(0)).ConfigureAwait(false)).Single() == 1, "multiple: first set");
			Require((await sets.ReadAsync(reader => reader.GetInt64(0)).ConfigureAwait(false)).Single() == 2, "multiple: second set");
			_ = await sets.CompleteAsync().ConfigureAwait(false);
		}

		DataCommandResult executed = await repository.ExecuteAsync(DataCommand.Text("CREATE TABLE ProbeCommand (Id INTEGER)")).ConfigureAwait(false);
		Require(executed.RowsAffected >= -1, "execute: data command");

		// SQLite has no procedures: the dedicated methods are reached and refuse the call.
		bool refused = false;
		try
		{
			_ = await repository.ExecuteProcedureAsync("probe").ConfigureAwait(false);
		}
		catch (NotSupportedException)
		{
			refused = true;
		}

		Require(refused, "procedure: not supported on SQLite");
```

- [ ] **Step 2: README**

`System.Data/README.md`, under "Repository Operations", a section "Stored procedures, output parameters and several result sets" containing: the methods dedicated to procedures first — `ExecuteProcedureAsync`, `QueryProcedureAsync<T>` (with and without mapper), `QueryProcedureMultipleAsync` — with the SQL Server examples of Task 6.9, then the `DataCommand` members they stand for, which also take SQL text (an Oracle anonymous block with an output, several `SELECT`s); `DataCommand.Text`/`Procedure` and the creation checks; `ExecuteAsync(DataCommand)` with an output and a return value (SQL Server example of Task 6.9); `QueryMultipleAsync` (the example of the spec); `QueryRawAsync(DataCommand)`; the single-result rule of every `QueryRawAsync` (a further result set throws after the last row; outputs refused) and of `ExecuteAsync(string)`; `SqlParameter.Configure` with the Oracle ref cursor example; the provider table of the spec, completed with what Task 6.9 settled (Npgsql parameters, ODP.NET implicit results and ref cursors, MySQL metadata privilege); SQLite (`NotSupportedException` for a procedure, several statements through `QueryMultipleAsync`); the busy connection while `DataResultSets` is open. Main types table: `DataCommand`, `DataCommandResult`, `DataResultSets`. `CHANGELOG.md`, Xpandables.Data paragraph: one sentence for these features.

- [ ] **Step 3: Verify**

```bash
LIBS="System.Data/System.Data.csproj System.Events/System.Events.csproj System.EntityFramework/System.EntityFramework.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj System.Events.Tests/System.Events.Tests.csproj System.EntityFramework.Tests/System.EntityFramework.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh
P=System.Data.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh
P=System.Events.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh
bash .superpowers/sdd/release-1012/aot.sh
```

Expected: every command exits 0.

- [ ] **Step 4: Commit, pull request, merge**

```bash
git add AotProbe/Program.cs System.Data/README.md CHANGELOG.md
git commit -m "Docs (Data): stored procedures, output parameters, several result sets; AOT probe covers QueryMultipleAsync and ExecuteAsync(DataCommand)"
git push -u origin feat/data-commands-procedures
gh pr create --base master --title "Data: stored procedures, output parameters and several result sets" --body-file - <<'EOF'
Implements docs/superpowers/specs/2026-11-09-system-data-commands-and-procedures-design.md:
- `DataCommand` (text or procedure), `ExecuteAsync(DataCommand)` → `DataCommandResult`, `QueryMultipleAsync` → `DataResultSets`, `QueryRawAsync(DataCommand)`.
- Methods dedicated to procedures: `ExecuteProcedureAsync`, `QueryProcedureAsync<T>`, `QueryProcedureMultipleAsync`.
- Single-result reads fail on a further result set and refuse outputs; nothing is lost silently.
- `SqlParameter.Configure`; procedures logged and traced by name; pending savepoints sent before a procedure.
- No observation object when nothing observes.
- Integration tests on SQL Server, MySQL, Oracle, PostgreSQL; AOT probe.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS7 — Residuals and housekeeping

Branch: `chore/residuals`.

### Task 7.1: `SetStatus` takes the time from the caller

**Files:**
- Modify: `System.Events/Data/IDataEvent.cs:76`, `System.Events/Data/DataEvent.cs:73-80`, `DataEventInbox.cs:37`, `DataEventOutbox.cs:36`, `InboxStore.cs:303`, `OutboxStore.cs:101`, `System.Events.Tests/EventStoreSqlServerRaceTests.cs:127`
- Test: `System.Events.Tests` — add to the file testing data events (`grep -ln "DataEventOutbox\|DataEvent" System.Events.Tests/*.cs | head -1`)

**Interfaces:**
- Produces: `void SetStatus(string status, DateTime now);` — `DeletedOn = status == DELETED ? now : null`.

- [ ] **Step 1: Write the failing test**

```csharp
	[Fact]
	public void SetStatus_Deleted_StampsTheGivenTime()
	{
		var row = new DataEventOutbox { /* the required members, as the file's other tests set them */ };
		var now = new DateTime(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);

		row.SetStatus(nameof(EventStatus.DELETED), now);

		Assert.Equal(now, row.DeletedOn);
		row.SetStatus(nameof(EventStatus.PENDING), now);
		Assert.Null(row.DeletedOn);
	}
```

- [ ] **Step 2: Implement**

`IDataEvent.SetStatus(string status, DateTime now)` with doc "`now`: the time a deletion is stamped with (`DeletedOn`), from the store's clock". `DataEvent`:

```csharp
	/// <inheritdoc />
	public void SetStatus(string status, DateTime now)
	{
		Status = status;
		DeletedOn = status == nameof(EventStatus.DELETED) ? now : null;
	}
```

The two constructors keep calling `SetStatus`, with a time that is never stamped: `public DataEventInbox() => SetStatus(nameof(EventStatus.PROCESSING), default); // not a deletion: no time is stamped` and the same in `DataEventOutbox` with `PENDING`. `InboxStore.cs:303` and `OutboxStore.cs:101` pass the store's current time (the `now` already computed in that method from the injected clock; if none is in scope, `_clock.GetUtcNow().UtcDateTime`). The race test passes `DateTime.UtcNow`.

- [ ] **Step 3: Run** — `LIBS="System.Events/System.Events.csproj" TESTS="System.Events.Tests/System.Events.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 4: Commit**

```bash
git add System.Events System.Events.Tests
git commit -m "System.Events: IDataEvent.SetStatus takes the time of a deletion from the caller (the store's clock), never the system clock"
```

### Task 7.2: The factory enumerator's `Strategy`, documented and pinned

**Files:**
- Modify: `System.AsyncPaged/AsyncPagedEnumerable.cs:864`
- Test: `System.AsyncPaged.Tests/FactoryViewTests.cs`

- [ ] **Step 1: Write the test that pins the behaviour**

```csharp
	[Fact]
	public async Task Strategy_IsTheOverrideOrManual_UntilTheFirstMove_ThenTheSequences()
	{
		IAsyncPagedEnumerable<int> paged = AsyncPagedEnumerable.Create(
			_ => ValueTask.FromResult<IAsyncPagedEnumerable<int>>(new[] { 1, 2 }.ToAsyncPagedEnumerable(PaginationStrategy.ItemAware)));

		await using IAsyncPagedEnumerator<int> enumerator = paged.GetAsyncEnumerator();

		Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
		Assert.True(await enumerator.MoveNextAsync());
		Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
	}
```

Use the factory overload and the in-memory paged source the other tests of `FactoryViewTests.cs` use (the names above are those of the public API; adjust to the exact ones in that file).

- [ ] **Step 2: Document**

On the enumerator's `Strategy` (line 864):

```csharp
		/// <summary>The strategy of the sequence the factory produced; before the first <see cref="MoveNextAsync"/> creates it,
		/// the strategy given to the view, else <see cref="PaginationStrategy.Manual"/>.</summary>
```

- [ ] **Step 3: Run** — `LIBS="System.AsyncPaged/System.AsyncPaged.csproj" TESTS="System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~FactoryViewTests"` → PASS.

- [ ] **Step 4: Commit**

```bash
git add System.AsyncPaged/AsyncPagedEnumerable.cs System.AsyncPaged.Tests/FactoryViewTests.cs
git commit -m "System.AsyncPaged: the factory enumerator's Strategy before and after the sequence is created, documented and pinned"
```

### Task 7.3: Two comments

**Files:**
- Modify: `System.Handlers/RequestPipelineCache.cs` (both `RunAsync` overloads, before the pre-behavior loop), `System.Data/IDataConnectionFactory.cs:41-44`

- [ ] **Step 1: Write them**

`RequestPipelineCache.cs`, above each `for (int i = 0; i < stages.PreCount; i++)` loop:

```csharp
		// Inlined rather than PipelineServices.RunPreBehaviorsAsync: the send path keeps one state machine.
```

`IDataConnectionFactory.ConnectionString` remarks: copy the sentence about normalisation from `System.Data/DataConnectionFactory.cs:113-114`.

- [ ] **Step 2: Build** — `LIBS="System.Handlers/System.Handlers.csproj System.Data/System.Data.csproj" TESTS="" bash .superpowers/sdd/release-1012/green.sh` → 0 warnings.

- [ ] **Step 3: Commit**

```bash
git add System.Handlers/RequestPipelineCache.cs System.Data/IDataConnectionFactory.cs
git commit -m "Comments: the inlined pre-behavior loop of the request pipeline; IDataConnectionFactory.ConnectionString may be normalised"
```

### Task 7.4: Tabs in the AsyncPaged tests

**Files:**
- Modify: `System.AsyncPaged.Tests/AsyncPagedDisposalTests.cs`, `BclParityExtensionsTests.cs`, `CursorOptionsTests.cs`, `CursorTokenConverterTests.cs`, `JsonPagedChunkedReadTests.cs`, `OrderedAsyncPagedEnumerableTests.cs`, `OrderingExtensionsTests.cs`, `PagedJsonRoundTripTests.cs`, `PaginationTests.cs`

- [ ] **Step 1: Convert leading indentation (4 spaces → 1 tab), nothing else**

```bash
cd System.AsyncPaged.Tests
for f in AsyncPagedDisposalTests BclParityExtensionsTests CursorOptionsTests CursorTokenConverterTests JsonPagedChunkedReadTests OrderedAsyncPagedEnumerableTests OrderingExtensionsTests PagedJsonRoundTripTests PaginationTests; do
  perl -0pi -e 's/^((?: {4})+)/"\t" x (length($1)\/4)/gme' "$f.cs"
done
cd ..
grep -c "^    " System.AsyncPaged.Tests/{AsyncPagedDisposalTests,PaginationTests}.cs
```

Expected: `0` for each file (raw string literals whose content must keep spaces: check `git diff --stat` and `git diff` on any `"""` block, and restore that block if its content changed).

- [ ] **Step 2: Run** — `LIBS="" TESTS="System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS.

- [ ] **Step 3: Commit**

```bash
git add System.AsyncPaged.Tests
git commit -m "System.AsyncPaged.Tests: tab indentation in the nine files still indented with spaces"
```

### Task 7.5: Close the resolved backlog

**Files:**
- Delete: every file of `docs/superpowers/backlog/` except `2026-10-03-release-workflow.md` (deleted by WS8).

- [ ] **Step 1: Check each file is resolved**

The triage of 2026-11-09 found every item FIXED, OBSOLETE, kept on purpose (listed in this plan's "Kept on purpose") or fixed by WS1–WS7. Re-run `git log --oneline -1` to be on the merged master, then delete:

```bash
git rm docs/superpowers/backlog/2026-09-29-system-data-d3d.md docs/superpowers/backlog/2026-09-29-system-events-e2.md docs/superpowers/backlog/2026-09-30-system-rests-r2.md docs/superpowers/backlog/2026-10-02-deferred-minors.md docs/superpowers/backlog/2026-10-02-first-release-defects.md docs/superpowers/backlog/2026-10-04-events-performance.md docs/superpowers/backlog/2026-10-04-handlers-performance.md docs/superpowers/backlog/2026-10-05-aspnetcore-performance.md docs/superpowers/backlog/2026-10-05-data-sqlserver-performance.md docs/superpowers/backlog/2026-10-05-net-performance.md docs/superpowers/backlog/2026-10-05-rests-performance.md
```

- [ ] **Step 2: Verify, commit, pull request, merge**

```bash
LIBS="System.Events/System.Events.csproj System.AsyncPaged/System.AsyncPaged.csproj System.Handlers/System.Handlers.csproj System.Data/System.Data.csproj" TESTS="System.Events.Tests/System.Events.Tests.csproj System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh
git commit -m "Docs: the resolved backlog files are closed (every item fixed, obsolete or kept by decision; git keeps them)"
git push -u origin chore/residuals
gh pr create --base master --title "Residuals: SetStatus clock, Strategy doc, comments, tabs, backlog closed" --body-file - <<'EOF'
- `IDataEvent.SetStatus(status, now)`: deletions stamped with the store's clock.
- Factory enumerator `Strategy` documented and pinned.
- Comments (request pipeline, connection string); tabs in nine AsyncPaged test files.
- Resolved backlog files removed.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

---

## WS8 — Release pipeline

Branch: `ci/release-workflow`.

### Task 8.1: CI is reusable and current

**Files:**
- Modify: `.github/workflows/CI.yml`

- [ ] **Step 1: Verify the action versions before writing them**

```bash
for r in actions/checkout:v7 actions/setup-dotnet:v6 actions/upload-artifact:v7 actions/download-artifact:v8; do gh api repos/${r%%:*}/git/ref/tags/${r##*:} --jq .ref; done
```

Expected: four `refs/tags/vN` lines (checked 2026-11-09: checkout v7.0.1, setup-dotnet v6.1.0, upload-artifact v7.0.2, download-artifact v8.0.2). Use the major tags printed.

- [ ] **Step 2: Edit CI.yml**

- Triggers: `push: branches: [master]`, `pull_request:`, and `workflow_call:` (so Release reuses it).
- `actions/checkout@v7` and `actions/setup-dotnet@v6` with `global-json-file: global.json` (replacing `dotnet-version: 10.0.x`) in both jobs.
- Build job: `dotnet build Xpandables.Net.slnx --configuration Release --no-restore -p:GeneratePackageOnBuild=false`, test step `dotnet test Xpandables.Net.slnx --configuration Release --no-build` (Docker is available on `ubuntu-latest` for the Testcontainers projects).
- AOT job: both publish commands get `-p:GeneratePackageOnBuild=false`; the rest unchanged.

- [ ] **Step 3: Validate the YAML**

`docker run --rm -v "C:/Users/Kamersoft/Software/Xpandables.Net:/repo" -w /repo rhysd/actionlint:latest -color` (MSYS_NO_PATHCONV=1) → no error.

- [ ] **Step 4: Commit**

```bash
git add .github/workflows/CI.yml
git commit -m "CI: master and pull requests, reusable by the release (workflow_call), SDK from global.json, current actions, no package written by the build"
```

### Task 8.2: Release workflow

**Files:**
- Modify (rewrite): `.github/workflows/Release.yml`
- Delete: `docs/superpowers/backlog/2026-10-03-release-workflow.md`

- [ ] **Step 1: Write the workflow**

```yaml
name: Release

# Run by the owner: Actions → Release → Run workflow (dry run first). The version is <Version> of Directory.Build.props.
on:
  workflow_dispatch:
    inputs:
      dry_run:
        description: "Dry run: build, test, pack and upload the packages as an artifact; no tag, no release, no push"
        type: boolean
        default: true

permissions:
  contents: write

jobs:
  ci:
    uses: ./.github/workflows/CI.yml

  release:
    needs: ci
    runs-on: ubuntu-latest
    environment: nuget
    steps:
      - uses: actions/checkout@v7
        with:
          fetch-depth: 0

      - uses: actions/setup-dotnet@v6
        with:
          global-json-file: global.json

      - name: Version
        id: version
        run: |
          version=$(dotnet msbuild Directory.Build.props -getProperty:Version 2>/dev/null || true)
          if [ -z "$version" ]; then version=$(dotnet msbuild System.Net/System.Net.csproj -getProperty:Version); fi
          echo "version=$version" >> "$GITHUB_OUTPUT"
          echo "Version $version"
          if git rev-parse -q --verify "refs/tags/v$version" >/dev/null; then
            echo "::error::Tag v$version already exists: raise <Version> in Directory.Build.props."
            exit 1
          fi
          if ! grep -q "^## v$version\$" CHANGELOG.md; then
            echo "::error::CHANGELOG.md has no '## v$version' section."
            exit 1
          fi

      - name: Pack
        run: |
          dotnet pack Xpandables.Net.slnx -c Release -p:GeneratePackageOnBuild=false -o ./artifacts
          version=${{ steps.version.outputs.version }}
          ls ./artifacts
          count=$(ls ./artifacts/*.nupkg | wc -l)
          if [ "$count" -ne 12 ]; then echo "::error::Expected 12 packages, found $count."; exit 1; fi
          if ls ./artifacts/*.nupkg | grep -v "\.$version\.nupkg\$"; then echo "::error::A package is not version $version."; exit 1; fi

      - name: Release notes
        run: |
          awk -v v="## v${{ steps.version.outputs.version }}" '$0==v{on=1;next} /^## v/{if(on)exit} on' CHANGELOG.md > release-notes.md
          test -s release-notes.md

      - uses: actions/upload-artifact@v7
        with:
          name: packages-${{ steps.version.outputs.version }}
          path: |
            artifacts/*.nupkg
            artifacts/*.snupkg

      - name: Push to NuGet
        if: ${{ !inputs.dry_run }}
        run: dotnet nuget push "./artifacts/*.nupkg" --source https://api.nuget.org/v3/index.json --api-key "${{ secrets.NUGET_API_KEY }}" --skip-duplicate

      - name: Tag and GitHub release
        if: ${{ !inputs.dry_run }}
        env:
          GH_TOKEN: ${{ secrets.GITHUB_TOKEN }}
        run: |
          version=${{ steps.version.outputs.version }}
          gh release create "v$version" ./artifacts/*.nupkg ./artifacts/*.snupkg --target "$GITHUB_SHA" --title "v$version" --notes-file release-notes.md
```

The package count (12) is the number of `.nupkg` WS9's local pack produces; if a package is added or removed before the release, update it. The GitHub Packages push and the downstream `repository_dispatch` of the old workflow are not carried over (nothing consumes them: `DOWNSTREAM_REPOS`/`GH_PACKAGES_TOKEN` are not referenced elsewhere — confirm with `gh secret list` and note the result in the PR).

- [ ] **Step 2: Validate the YAML** — same actionlint command → no error.

- [ ] **Step 3: Commit, pull request, merge**

```bash
git rm docs/superpowers/backlog/2026-10-03-release-workflow.md
git add .github/workflows/Release.yml
git commit -m "Release: run by hand after CI and the AOT gate; version from Directory.Build.props, refused when its tag exists or CHANGELOG lacks it; 12 packages checked, uploaded, pushed with their symbols; tag and GitHub release with the CHANGELOG section"
git push -u origin ci/release-workflow
gh pr create --base master --title "Release workflow that can publish" --body-file - <<'EOF'
- CI reusable (`workflow_call`), master + PRs, SDK from global.json, current actions.
- Release: manual (dry run by default), needs CI + AOT, version from Directory.Build.props, tag/CHANGELOG checks, pack check, NuGet push (+ snupkg), `gh release create` with the CHANGELOG section. Protected by the `nuget` environment.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

### Task 8.3: Owner steps on GitHub (not automated)

- [ ] **Step 1: Ask the owner** to, in the repository settings:
  1. enable GitHub Actions (Settings → Actions → General → "Allow all actions" or the policy they choose) — today `"enabled": false`;
  2. create the environment `nuget` with a required reviewer (themself);
  3. check that the secret `NUGET_API_KEY` exists and is valid for the `Xpandables.*` package ids.
- [ ] **Step 2: First CI run** — once Actions is enabled, re-run CI on `master` (`gh workflow run CI.yml --ref master`, with the owner's agreement) and fix anything it reports in a branch of its own, until it is green.

---

## WS9 — 10.1.2: local packages, Kamersoft validation, public release

Branch: `chore/version-10.1.2`.

### Task 9.1: Version and documents

**Files:**
- Modify: `Directory.Build.props:27`, `CHANGELOG.md:1,3`, `System.Generators/README.md:53`, `Samples/Directory.Packages.props:8-10`, `Samples/README.md:5`, `Samples/docs/api-web.md:1`

- [ ] **Step 1: Set 10.1.2**

```bash
sed -i 's#<Version>10.1.1</Version>#<Version>10.1.2</Version>#' Directory.Build.props
sed -i '1s/v10.1.1/v10.1.2/; 3s/version 10.1.1/version 10.1.2/' CHANGELOG.md
sed -i 's/Version="10.1.1" PrivateAssets/Version="10.1.2" PrivateAssets/' System.Generators/README.md
sed -i '/Xpandables\./s/Version="10.1.1"/Version="10.1.2"/' Samples/Directory.Packages.props
sed -i '5s/Xpandables 10.1.1/Xpandables 10.1.2/' Samples/README.md
sed -i '1s/Xpandables 10.1.1/Xpandables 10.1.2/' Samples/docs/api-web.md
grep -rn "10\.1\.1" --include=*.md --include=*.props --include=*.csproj . | grep -v "docs/superpowers\|\.superpowers\|/obj/\|/bin/\|Samples/.packages\|Samples/docs/api-rests.md"
```

Expected: the last command prints nothing.

- [ ] **Step 2: CHANGELOG read-through**

Read `CHANGELOG.md` whole: every package paragraph describes what the package provides now (WS1–WS7 sentences included), nothing describes a change from an earlier version.

### Task 9.2: Full verification

- [ ] **Step 1: Every library and test project**

```bash
LIBS="$(git ls-files '*.csproj' | grep -vE 'Tests|Benchmarks|AotProbe|Samples' | tr '\n' ' ')" TESTS="$(git ls-files '*Tests.csproj' | grep -v IntegrationTests | tr '\n' ' ')" bash .superpowers/sdd/release-1012/green.sh
P=System.Data.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh
P=System.Events.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh
bash .superpowers/sdd/release-1012/aot.sh
```

Expected: every library `0 Warning(s) 0 Error(s)`, every test project `Passed!`, both integration projects `Passed!`, both probes published without warning and run with `EXIT 0`.

- [ ] **Step 2: Commit, pull request, merge**

```bash
git add Directory.Build.props CHANGELOG.md System.Generators/README.md Samples/Directory.Packages.props Samples/README.md Samples/docs/api-web.md
git commit -m "Version 10.1.2"
git push -u origin chore/version-10.1.2
gh pr create --base master --title "Version 10.1.2" --body-file - <<'EOF'
Version 10.1.2 for the Kamersoft validation: every library builds with 0 warnings, unit and integration tests pass, both AOT probes publish and run clean.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
EOF
gh pr merge --merge --delete-branch
git switch master && git pull --ff-only
```

### Task 9.3: Local packages and the Kamersoft checklist

- [ ] **Step 1: Pack**

`bash .superpowers/sdd/release-1012/pack.sh`
Expected: 23 "Successfully created" lines (12 `.nupkg`, 11 `.snupkg`), all `10.1.2`. Check: `unzip -p /c/Users/Kamersoft/Software/Nugets/Xpandables.Events.10.1.2.nupkg Xpandables.Events.nuspec | grep 'version="10.1.2"'` and `unzip -l /c/Users/Kamersoft/Software/Nugets/Xpandables.Generators.10.1.2.nupkg | grep analyzers/dotnet/cs` (two DLLs).

- [ ] **Step 2: Give the owner the Kamersoft checklist**

Report to the owner, for the migration to 10.1.2:
1. Build: XDQ004 is now an error — apply "Assign the result" (Fix All in solution); a void helper on a by-value builder must return the builder.
2. Validation: mark route validators that re-check the attributes with `[ReplacesAttributeValidation]`; register an `IValidationMessageProvider` mapping the `DataAnnotations.VALIDATION_FIELD_*` resources; fix every XVA004 (or suppress it for a type validated in another assembly, with its validator registered).
3. Events: register `new DateOnlyJsonConverter(culture)` / `new TimeOnlyJsonConverter(culture)` on the event serializer options with the culture the production servers ran before 2026-08-28; test reading an old event.
4. Rests: `PlatformService.LongRestClient` — give it a name, `ConfigureXRestClientOptions(name, o => o.Timeout = …)` (or `InfiniteTimeSpan`) and `HttpClient.Timeout`; resolve named clients keyed.
5. Data: if 10.0.15 code set `UseRelationalNullSemantics = true`, its equivalent is `NullSemantics.CSharp` (the old flag was named backwards).
6. HTTP: the pagination contract is fixed; the 10.0.15 app and CRM read it whatever the server's JSON options. Problem details are unchanged on the wire; a result 401 carries no `WWW-Authenticate` (the authentication handler's job).

- [ ] **Step 3: Wait for the owner's validation**

Nothing is published until the owner confirms the Kamersoft application works on 10.1.2. A defect found there goes into a fix branch; the version is raised (10.1.3) for the next local round.

### Task 9.4: Public release (owner)

- [ ] **Step 1:** The owner runs Actions → Release with `dry_run: true`, downloads the `packages-10.1.2` artifact and checks it.
- [ ] **Step 2:** The owner runs it again with `dry_run: false` and approves the `nuget` environment: the packages are pushed, `v10.1.2` is tagged and released with the CHANGELOG section.
- [ ] **Step 3:** Update the memory `release-local-first`: the first public release is out.

---

## Self-review (done when this plan was written)

- **Coverage:** every row of "Findings" has a task (F1 WS1; F2–F7 WS2; F8 WS3; F9–F10 WS4; F11–F14 WS5; F15–F16 WS6; F17–F21, F23 WS7; F22 WS8); the spec's sections (API, behaviour, documentation, tests, to-verify) map to Tasks 6.1–6.11.
- **Placeholders:** the integration tests of Task 6.9 give each test's exact SQL, calls and assertions and point at the fixture to copy; the two test helpers (`SqliteRepositoryFixture`, `CountingInterceptor`) are specified by their members and the existing tests they copy.
- **Type consistency:** `DataCommand.Bare`, `HasOutputs`, `DataCommandResult(int, IReadOnlyDictionary<string, object?>?)` (public), `DataCommandResult.Read(DbCommand, IReadOnlyList<SqlParameter>, int)`, `DataResultSets(DbCommand, DbDataReader, IReadOnlyList<SqlParameter>, IDataSqlMapper, Func<Exception?, ValueTask>)` (internal), `DataResultSets.FromMemory(DataCommandResult, params IEnumerable[])`, `CommandObservation.EndAsync(Exception?)`, `ReadRowsAsync(prepare, behavior, DataCommand? raw, token)`, `ExecuteProcedureAsync(name, parameters?, token)` / `QueryProcedureAsync<T>(name, [mapper,] parameters?, token)` / `QueryProcedureMultipleAsync(name, parameters?, token)`, `PaginationJson.Write(writer, pagination)` / `Read(json)`, `ValidatorClassModel(…, bool ReplacesAttributes)`, `TypeModel(…, UnvalidatedModel? Unvalidated)` are used with the same names and shapes in every task.
- **Review Focus:** each of the five lines has its test in the owning task (1.2, 4.1, 2.2, 6.5, 6.7).
