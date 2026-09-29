# System.Handlers generators re-review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.Handlers flows Xpandables.Generators, has no reflection-based public member, and drops its `DeferredPagedEnumerable<T>` duplicate.

**Architecture:** The package references System.Generators as a flowing analyzer; `HandlerSourceGenerator` skips the assembly that declares the handler contracts. The assembly-scanning and open-generic built-in registrations are removed; the closed overloads and the generated `AddX{Assembly}Handlers(HandlerBehaviors)` remain. The two deferred paged compositions use `AsyncPagedEnumerable.Create(factory, PaginationStrategy.None)`.

**Tech Stack:** .NET 10, C# latest, Roslyn incremental generators, xUnit, Microsoft.Extensions.DependencyInjection.

**Spec:** `docs/superpowers/specs/2026-09-29-system-handlers-generators-rereview-design.md`

## Global Constraints

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Handlers — generators re-review`) and MIGRATION.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`.
- Generators: gated, value-equatable models, a tracking name per step.
- Libraries build with 0 warnings (`TreatWarningsAsErrors`); tests run in the `mcr.microsoft.com/dotnet/sdk:10.0` container (Smart App Control blocks local test DLLs).
- Files keep their encoding and line endings (UTF-8 BOM + CRLF for sources and docs): after a shell edit run `python $W/crlf.py <file>`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; nothing is pushed.

`$W` below is `.superpowers/sdd/2026-09-29-system-handlers-generators-rereview`.

## Review Focus

1. Disposing a paged result while its pre-behaviors are still running: callers awaiting it get `ObjectDisposedException` and a sequence produced afterwards is disposed (inherited from `AsyncPagedFactoryEnumerable`; pinned by System.AsyncPaged `FactoryViewTests.DisposedDuringFirstUse_WaitersFail_AndTheLateSequenceIsDisposed`, which Task 3 re-runs).
2. A project that references Xpandables.Generators directly and also gets it through Xpandables.Handlers (the repo's test projects do) runs each generator once — no duplicate hint names (pinned by the System.Handlers.Tests and System.Generators.Tests builds in Tasks 1–2).
3. The generators that now run while System.Handlers builds add nothing to its public surface (pinned by the public-API snapshot, Task 2) and no warning (pinned by the 0-warning library build, Task 1).
4. Cancelling the caller's token while the paged composition runs cancels the wait, not the pre-behaviors, which keep the request's token — as before (behavior unchanged; `DeferredPagedEnumerable` also composed under the request's token).
5. A denied paged policy is evaluated again on the next use of the result, and a paged pre-behavior that throws runs again (owner decision H1; pinned by Task 3's two RED tests).

---

### Task 0: Workspace and baseline

**Files:**
- Create: `$W/green.sh`, `$W/crlf.py`, `$W/progress.md` (git-ignored workspace)

- [ ] **Step 1: Create the workspace scripts**

Copy `.superpowers/sdd/2026-09-29-system-asyncpaged-generators-rereview/crlf.py` to `$W/crlf.py`. Copy that plan's `green.sh` to `$W/green.sh` and change three lines:

```bash
W=.superpowers/sdd/2026-09-29-system-handlers-generators-rereview
TESTS="${TESTS-System.Generators.Tests/System.Generators.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj}"
LIBS="${LIBS-System.Generators/System.Generators.csproj System.Handlers/System.Handlers.csproj}"
```

- [ ] **Step 2: Run the baseline**

Run: `bash $W/green.sh > $W/baseline.log 2>&1; tail -8 $W/baseline.log`
Expected: `System.Generators: 0 Warning(s) 0 Error(s)`, `System.Handlers: 0 Warning(s) 0 Error(s)`, Generators `Passed! … 153`, Handlers `Passed! … 198`. Record the counts in the ledger.

---

### Task 1: Flow the generator; skip the contracts assembly

**Files:**
- Modify: `System.Generators/HandlerSourceGenerator.Parser.cs:33-39`
- Modify: `System.Handlers/System.Handlers.csproj` (ProjectReference ItemGroup)
- Test: `System.Generators.Tests/HandlerSourceGeneratorTests.cs` (after `HandlerGenerator_WithoutContracts_EmitsNothing`)
- Create: `$W/flow.sh`

**Interfaces:**
- Produces: Xpandables.Handlers nuspec dependency `Xpandables.Generators` `10.1.0`; `HandlerSourceGenerator` emits nothing in the assembly declaring `System.Handlers.IRequestHandler`1`.

- [ ] **Step 1: Write the failing test**

Add to `HandlerSourceGeneratorTests`:

```csharp
	[Fact]
	public void ContractsAssembly_GetsNothing()
	{
		// The assembly that declares the handler contracts (Xpandables.Handlers itself) declares open built-in behaviors
		// and may declare requests: none of it is registered, and nothing is reported.
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Contracts",
			[CSharpSyntaxTree.ParseText("""
				using System.Threading;
				using System.Threading.Tasks;

				namespace System.Handlers
				{
					public interface IRequest<TResponse> { }
					public interface IRequestHandler<TRequest> { }
					public interface IRequestHandler<TRequest, TResponse> where TRequest : class, IRequest<TResponse>
					{
						ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
					}
					public delegate ValueTask<TResponse> RequestHandler<TResponse>();
					public interface IPipelineBehavior<TRequest, TResponse> where TRequest : class, IRequest<TResponse>
					{
						ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default);
					}
					public sealed class ExceptionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
						where TRequest : class, IRequest<TResponse>
					{
						public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
					}
					public sealed record Ping : IRequest<string>;
					public sealed class PingHandler : IRequestHandler<Ping, string>
					{
						public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("pong");
					}
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new HandlerSourceGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Empty(result.Diagnostics);
	}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `TESTS=System.Generators.Tests/System.Generators.Tests.csproj bash $W/green.sh "FullyQualifiedName~ContractsAssembly_GetsNothing"`
Expected: FAIL — `Assert.Empty() Failure: Collection was not empty` (a `ContractsHandlerRegistrations` source is generated for `PingHandler` and the open `ExceptionBehavior<,>`).

- [ ] **Step 3: Gate the parser**

In `HandlerSourceGenerator.Parser.Parse`, replace the contracts check:

```csharp
			// Without the handler contracts (Xpandables.Handlers not referenced) no class can be a handler; the assembly
			// that declares them (Xpandables.Handlers itself, whose open built-in behaviors are closed by the applications)
			// registers nothing: nothing to parse.
			Compilation compilation = context.SemanticModel.Compilation;
			if (compilation.GetTypeByMetadataName("System.Handlers.IRequestHandler`1") is not { } contracts
				|| SymbolEqualityComparer.Default.Equals(contracts.ContainingAssembly, compilation.Assembly))
			{
				return null;
			}
```

- [ ] **Step 4: Run it to verify it passes**

Run: `TESTS=System.Generators.Tests/System.Generators.Tests.csproj bash $W/green.sh "FullyQualifiedName~HandlerSourceGenerator"`
Expected: PASS, every `HandlerSourceGeneratorTests` test (including `HandlerGenerator_WithoutContracts_EmitsNothing`).

- [ ] **Step 5: Flow the generator from System.Handlers**

In `System.Handlers/System.Handlers.csproj`, add to the ItemGroup holding the System.AsyncPaged and System.Net project references:

```xml
    <!-- Flows to the applications (package dependency): the generated AddX{Assembly}Handlers(HandlerBehaviors)
         registers handlers and behaviors with closed types, so that the pipeline works under Native AOT. -->
    <ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" />
```

- [ ] **Step 6: Verify the libraries still build clean and the suites pass**

Run: `bash $W/green.sh`
Expected: `System.Handlers: 0 Warning(s) 0 Error(s)` (the generators now run in it and add nothing), Generators `Passed! … 154`, Handlers `Passed! … 198` (public-API snapshot unchanged).

- [ ] **Step 7: Verify the package dependency**

Create `$W/flow.sh`:

```bash
#!/bin/bash
# usage: flow.sh — packs System.Handlers and prints the nuspec dependency on the generators.
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-09-29-system-handlers-generators-rereview
MSYS_NO_PATHCONV=1 docker run --rm -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v xnet-nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet pack System.Handlers/System.Handlers.csproj -c Release -o /tmp/feed -p:GeneratePackageOnBuild=false > /src/$W/pack-System.Handlers.log 2>&1 || { echo pack failed; grep -E 'error' /src/$W/pack-System.Handlers.log | sort -u | head; exit 1; }
grep -i 'Xpandables.Generators' /src/System.Handlers/obj/Release/Xpandables.Handlers.10.1.0.nuspec
"
```

Run: `bash $W/flow.sh`
Expected: `<dependency id="Xpandables.Generators" version="10.1.0" … />`

- [ ] **Step 8: Commit**

```bash
git add System.Generators/HandlerSourceGenerator.Parser.cs System.Generators.Tests/HandlerSourceGeneratorTests.cs System.Handlers/System.Handlers.csproj
git commit -m "Flow the generators from Xpandables.Handlers; skip the contracts assembly (System.Handlers re-review)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: Remove assembly scanning and the open-generic built-ins

**Files:**
- Modify: `System.Handlers/DependencyInjection/HandlerServiceCollectionExtensions.cs` (remove `OpenBuiltInMessage`, the three parameterless built-ins, `AddXRequestHandlers`, `AddXPipelineBehaviors`, `ScanRule`, the rule arrays, `Scan` and the per-type registration method, and `using System.Reflection;` / `using System.Diagnostics.CodeAnalysis;` only if nothing else uses them)
- Modify: `System.Handlers.Tests/PublicApi/Xpandables.Handlers.approved.txt`
- Modify: `System.Handlers.Tests/RegistrationTests.cs`, `ServiceCollectionExtensionsTests.cs`, `PipelineIntegrationTests.cs`, `PipelineOrderingTests.cs`, `HandlerOptionsRegistrationTests.cs`
- Modify: `System.Generators.Tests/HandlerSourceGeneratorTests.cs` (`Parity_ScanningAndGeneratedRegistration_RegisterTheSameServices`)

**Interfaces:**
- Consumes: nothing from Task 1.
- Produces: `HandlerServiceCollectionExtensions` without `AddXRequestHandlers`, `AddXPipelineBehaviors`, `AddXAuthorizationBehavior(IServiceCollection)`, `AddXCachingBehavior(IServiceCollection)`, `AddXExceptionBehavior(IServiceCollection)`; no member of Xpandables.Handlers carries `RequiresUnreferencedCode`/`RequiresDynamicCode`.

- [ ] **Step 1: Write the failing tests**

In `RegistrationTests.cs`, replace `OpenGenericBuiltIns_AreRequiresDynamicCode` with:

```csharp
	[Fact]
	public void Library_HasNoTrimmingOrDynamicCodeRequirement()
	{
		const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

		string[] annotated = [.. typeof(IMediator).Assembly.GetTypes()
			.SelectMany(type => type.GetMethods(All).Cast<MemberInfo>().Concat(type.GetConstructors(All)))
			.Where(member => member.IsDefined(typeof(RequiresUnreferencedCodeAttribute)) || member.IsDefined(typeof(RequiresDynamicCodeAttribute)))
			.Select(member => $"{member.DeclaringType}.{member.Name}")];

		Assert.Empty(annotated);
	}
```

In `System.Handlers.Tests/PublicApi/Xpandables.Handlers.approved.txt`, delete the five removed members and the `RequiresDynamicCode`/`RequiresUnreferencedCode` attribute lines directly above each: the parameterless `AddXAuthorizationBehavior`, `AddXCachingBehavior`, `AddXExceptionBehavior`, and `AddXPipelineBehaviors`, `AddXRequestHandlers`. Then `python $W/crlf.py System.Handlers.Tests/PublicApi/Xpandables.Handlers.approved.txt`.

Check: `grep -c "Requires" System.Handlers.Tests/PublicApi/Xpandables.Handlers.approved.txt` → `0`.

- [ ] **Step 2: Run them to verify they fail**

Run: `TESTS=System.Handlers.Tests/System.Handlers.Tests.csproj bash $W/green.sh "FullyQualifiedName~Library_HasNoTrimmingOrDynamicCodeRequirement|FullyQualifiedName~PublicApi"`
Expected: both FAIL — `annotated` lists the five public methods and the two private scanning helpers; the snapshot differs by the five members.

- [ ] **Step 3: Remove the members**

In `HandlerServiceCollectionExtensions.cs` delete: `OpenBuiltInMessage`; `AddXAuthorizationBehavior(this IServiceCollection services)`; `AddXCachingBehavior(this IServiceCollection services)`; `AddXExceptionBehavior(this IServiceCollection services)`; `AddXRequestHandlers`; `AddXPipelineBehaviors`; the `ScanRule` record and the rule arrays; `Scan`; the per-type registration method below it. Keep every generic overload and `AddBuiltIn`. In the XML docs of the kept closed overloads, nothing refers to the removed methods; fix any `<see cref>` that does (the build fails on CS1574 otherwise).

- [ ] **Step 4: Migrate the tests that used the removed members**

`ServiceCollectionExtensionsTests.cs`: delete the fourteen tests of the removed members — `AddXAuthorizationBehavior_NullServices_ThrowsArgumentNullException`, `AddXAuthorizationBehavior_RegistersOpenGenericBehavior`, `AddXAuthorizationBehavior_ReturnsSameCollection`, the three `AddXCachingBehavior_*` and three `AddXExceptionBehavior_*` equivalents, and `AddXHandlers_NullServices_ThrowsArgumentNullException`, `AddXHandlers_WithAssembly_ScansAndRegistersHandlers`, `AddXHandlers_WithNoAssemblies_UsesCallingAssembly`, `AddXHandlers_ReturnsSameCollection`, `AddXHandlers_WithEmptyAssemblies_UsesCallingAssembly`.

`RegistrationTests.cs`:
- `BuiltIns_RegisteredTwice_RunOnce`: delete the two `services.AddXExceptionBehavior();` lines; the assertion becomes

```csharp
		// The closed registration, added twice, is added once.
		IPipelineBehavior<RegisteredQuery, string> behavior = Assert.Single(scope.ServiceProvider.GetServices<IPipelineBehavior<RegisteredQuery, string>>());
		Assert.IsType<ExceptionBehavior<RegisteredQuery, string>>(behavior);
```

- delete `Scanning_RegistersOpenGenericBehaviorsAsOpenGenerics`, `Scanning_RegistersNonSealedClassesAndEveryInterface`, `Scanning_Twice_DoesNotDuplicateBehaviors` and their fixtures `ScannedOpenBehavior<,>`, `ScannedQuery`, `ScannedTwoWayHandler`, `ScannedAbstractHandler`; add in their place:

```csharp
	[Fact]
	public void GeneratedRegistration_RegistersTheAssemblyHandlers()
	{
		var services = new ServiceCollection();

		services.AddXSystemHandlersTestsHandlers();

		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IRequestHandler<RegisteredQuery, string>) && descriptor.ImplementationType == typeof(RegisteredQueryHandler));
		Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.ContainsGenericParameters);
	}
```

(with `using System.Handlers.Generated;` at the top; the method is generated for this test assembly, `System.Handlers.Tests` → `AddXSystemHandlersTestsHandlers`).

`PipelineIntegrationTests.cs`:
- `BuildNoExceptionPipelineProvider`: `services.AddXCachingBehavior();` → `services.AddXCachingBehavior<FullPipelineRequest, string>();`; `services.AddXAuthorizationBehavior();` → `services.AddXAuthorizationBehavior<FullPipelineRequest, string>();`
- `BuildFullPipelineProvider`: the same two replacements, and `services.AddXExceptionBehavior();` → `services.AddXExceptionBehavior<FullPipelineRequest, string>();`
- `BuildCachingProvider`: `services.AddXCachingBehavior();` → `services.AddXCachingBehavior<CacheOnlyRequest, string>();`

`PipelineOrderingTests.cs`:
- `CachedResponse_IsNotServedToAnUnauthorizedCaller`: → `AddXExceptionBehavior<SecretQuery, string>()`, `AddXCachingBehavior<SecretQuery, string>()`, `AddXAuthorizationBehavior<SecretQuery, string>()` (same order).
- `StreamBuiltIns_AreOrderedExceptionFirst`: → `AddXStreamAuthorizationBehavior<SecretStream, int>()`, `AddXStreamExceptionBehavior<SecretStream, int>()` (same order).

`HandlerOptionsRegistrationTests.cs`: delete `AddXCachingBehavior_RegistersAMemoryCache` (the closed overloads' memory cache is asserted by `RegistrationTests.ClosedBuiltIns_RegisterClosedDescriptors`); fix the comment of `RegisteringTheSameHandlerTwice_StillResolves` to "Explicit registration plus what the generated registration adds."

If a request type lacks the interface a closed overload's constraint needs (CS0311), that test was relying on the open registration to skip it: register only the built-ins its type satisfies and ledger a ruling.

`System.Generators.Tests/HandlerSourceGeneratorTests.cs`: replace `Parity_ScanningAndGeneratedRegistration_RegisterTheSameServices` by

```csharp
	[Fact]
	public void GeneratedRegistration_RegistersEveryShapeAndClosesOpenBehaviors()
	{
		string source = EveryShape + """

			public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";
		GeneratorRun run = Run(source, "Parity");
		Assert.Empty(run.Errors);
		Assembly assembly = Load(run.Compilation);
		Type Shape(string name) => assembly.GetType($"Shapes.{name}", throwOnError: true)!;
		Type command = Shape("Command"), query = Shape("Query"), numbers = Shape("Numbers"), pages = Shape("Pages");

		var generated = new ServiceCollection();
		assembly.GetType("System.Handlers.Generated.ParityHandlerRegistrations", throwOnError: true)!
			.GetMethod("AddXParityHandlers")!
			.Invoke(null, [generated, HandlerBehaviors.None]);

		(Type Service, Type Implementation)[] expected =
		[
			(typeof(IRequestHandler<>).MakeGenericType(command), Shape("CommandHandler")),
			(typeof(IRequestHandler<,>).MakeGenericType(query, typeof(string)), Shape("QueryHandler")),
			(typeof(IStreamRequestHandler<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersHandler")),
			(typeof(IStreamPagedRequestHandler<,>).MakeGenericType(pages, typeof(int)), Shape("PagesHandler")),
			(typeof(IPipelineBehavior<>).MakeGenericType(command), Shape("CommandBehavior")),
			(typeof(IPipelineBehavior<,>).MakeGenericType(query, typeof(string)), Shape("QueryBehavior")),
			(typeof(IStreamPipelineBehavior<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersBehavior")),
			(typeof(IStreamPagedPipelineBehavior<,>).MakeGenericType(pages, typeof(int)), Shape("PagesBehavior")),
			(typeof(IPipelinePreBehavior<>).MakeGenericType(query), Shape("QueryPre")),
			(typeof(IPipelinePreBehavior<>).MakeGenericType(numbers), Shape("NumbersPre")),
			(typeof(IPipelinePreBehavior<>).MakeGenericType(pages), Shape("PagesPre")),
			(typeof(IPipelinePostBehavior<>).MakeGenericType(command), Shape("CommandPost")),
			(typeof(IPipelinePostBehavior<,>).MakeGenericType(query, typeof(string)), Shape("QueryPost")),
			(typeof(IStreamPipelinePostBehavior<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersPost")),
			(typeof(IStreamPagedPipelinePostBehavior<,>).MakeGenericType(pages, typeof(int)), Shape("PagesPost")),
			(typeof(IRequestHandlerException<>).MakeGenericType(command), Shape("CommandFailure")),
			(typeof(IRequestHandlerException<,>).MakeGenericType(query, typeof(string)), Shape("QueryFailure")),
			(typeof(IRequestHandlerException<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersFailure")),
			(typeof(IRequestHandlerException<,>).MakeGenericType(pages, typeof(int)), Shape("PagesFailure")),
			(typeof(IPipelineBehavior<,>).MakeGenericType(query, typeof(string)), Shape("Logging`2").MakeGenericType(query, typeof(string))),
		];

		Assert.All(expected, pair => Assert.Contains(generated, descriptor =>
			descriptor.ServiceType == pair.Service && descriptor.ImplementationType == pair.Implementation));
		Assert.DoesNotContain(generated, descriptor => descriptor.ServiceType.ContainsGenericParameters);
	}
```

This test replaces a comparison against the removed scanning; it asserts the generator's existing behavior (it passes before and after the removal).

- [ ] **Step 5: Run the suites to verify they pass**

Run: `bash $W/green.sh`
Expected: `System.Handlers: 0 Warning(s) 0 Error(s)`; Generators `Passed! … 154`; Handlers `Passed!` with 198 − 14 (ServiceCollectionExtensionsTests) − 3 (scanning) − 1 (HandlerOptionsRegistrationTests) − 3 (the `OpenGenericBuiltIns_AreRequiresDynamicCode` theory cases) + 2 (`Library_HasNoTrimmingOrDynamicCodeRequirement`, `GeneratedRegistration_RegistersTheAssemblyHandlers`) = 179 tests. A different count is ledgered with the reason.

- [ ] **Step 6: Commit**

```bash
git add System.Handlers System.Handlers.Tests System.Generators.Tests
git commit -m "Remove assembly scanning and the open-generic built-in registrations (System.Handlers re-review)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 3: Compose deferred paged results with AsyncPagedEnumerable.Create

**Files:**
- Delete: `System.Handlers/DeferredPagedEnumerable.cs`
- Modify: `System.Handlers/StreamPagedPipelineCache.cs` (`ComposeAfterPreBehaviors`)
- Modify: `System.Handlers/AuthorizationBehavior.cs` (`PagedAuthorizationBehavior<,>.HandleAsync`, end of file)
- Test: `System.Handlers.Tests/PipelineCoreTests.cs`, `System.Handlers.Tests/AuthorizationPolicyTests.cs`

**Interfaces:**
- Consumes: `System.Collections.Generic.AsyncPagedEnumerable.Create<T>(Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory, PaginationStrategy strategy = PaginationStrategy.Manual)` (Xpandables.AsyncPaged).

- [ ] **Step 1: Write the failing tests**

`PipelineCoreTests.cs`, after `PagedDispatch_WithPreBehaviors_AppliesTheViewStrategyToTheSource`:

```csharp
	[Fact]
	public async Task PagedDispatch_WithAFailingPreBehavior_RunsItAgainOnTheNextUse()
	{
		var log = new CoreLog();
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddXStreamPagedRequestHandler<CoreFailingPagedRequest, int, CoreFailingPagedHandler>();
		services.AddXPipelinePreBehavior<CoreFailingPagedRequest, CoreFailingPagedPreBehavior>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CoreFailingPagedRequest, int>(new CoreFailingPagedRequest());

		await Assert.ThrowsAsync<InvalidOperationException>(() => paged.GetPaginationAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(async () => await paged.ToListAsync());

		Assert.Equal(["PRE", "PRE"], log.Entries);
	}

	[Fact]
	public async Task PagedDispatch_WithPreBehaviors_TwoViews_RunThePreBehaviorsOnce()
	{
		var log = new CoreLog();
		await using ServiceProvider provider = BuildStreamProvider(log);

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CorePagedRequest, int>(new CorePagedRequest());
		_ = await paged.GetPaginationAsync();
		_ = await paged.WithStrategy(PaginationStrategy.PageAware).ToListAsync();

		Assert.Equal(1, log.Entries.Count(entry => entry == "PRE"));
	}
```

and, after `CorePagedPreBehavior`:

```csharp
public sealed record CoreFailingPagedRequest : IStreamPagedRequest<int>;

public sealed class CoreFailingPagedHandler : IStreamPagedRequestHandler<CoreFailingPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(CoreFailingPagedRequest request, CancellationToken cancellationToken = default) =>
		throw new NotSupportedException("The pre-behavior fails first.");
}

public sealed class CoreFailingPagedPreBehavior(CoreLog log) : IPipelinePreBehavior<CoreFailingPagedRequest>
{
	public ValueTask HandleAsync(CoreFailingPagedRequest request, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("PRE");
		throw new InvalidOperationException("Denied.");
	}
}
```

`AuthorizationPolicyTests.cs`: give `FakePolicyEvaluator` a call count — add `public int Calls { get; private set; }` and `Calls++;` as the first line of `EvaluateAsync` — and add:

```csharp
	[Fact]
	public async Task PagedPolicyDenied_IsEvaluatedAgainOnTheNextUse()
	{
		var evaluator = new FakePolicyEvaluator(result: false);
		IAsyncPagedEnumerable<int> paged = new PagedAuthorizationBehavior<PolicyPaged, int>(new FakePrincipalAccessor(Admin), evaluator)
			.HandleAsync(new PolicyPaged("P"), PagedItems);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => paged.GetPaginationAsync());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => paged.ToListAsync().AsTask());

		Assert.Equal(2, evaluator.Calls);
	}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `TESTS=System.Handlers.Tests/System.Handlers.Tests.csproj bash $W/green.sh "FullyQualifiedName~PipelineCoreTests|FullyQualifiedName~AuthorizationPolicyTests"`
Expected: `PagedDispatch_WithAFailingPreBehavior_RunsItAgainOnTheNextUse` FAILS (`log.Entries` is `["PRE"]`: the failed composition is cached) and `PagedPolicyDenied_IsEvaluatedAgainOnTheNextUse` FAILS (`Calls` is 1). `PagedDispatch_WithPreBehaviors_TwoViews_RunThePreBehaviorsOnce` passes (it pins the sharing both implementations provide).

- [ ] **Step 3: Replace the two callers and delete the class**

`StreamPagedPipelineCache.cs`:

```csharp
	private static IAsyncPagedEnumerable<TResponse> ComposeAfterPreBehaviors(
		IPipelinePreBehavior<TRequest>[] pre,
		Func<IAsyncPagedEnumerable<TResponse>> compose,
		TRequest request,
		CancellationToken ct) =>
		AsyncPagedEnumerable.Create<TResponse>(
			async _ =>
			{
				await PipelineServices.RunPreBehaviorsAsync(pre, request, ct).ConfigureAwait(false);
				return compose();
			},
			PaginationStrategy.None);
```

`AuthorizationBehavior.cs`, `PagedAuthorizationBehavior<,>.HandleAsync`:

```csharp
		return AsyncPagedEnumerable.Create<TResponse>(
			async _ =>
			{
				await AuthorizationGuard.EvaluatePolicyAsync(_policyEvaluator, principal, policyName, request, cancellationToken).ConfigureAwait(false);
				return nextHandler();
			},
			PaginationStrategy.None);
```

Delete `System.Handlers/DeferredPagedEnumerable.cs`. Update any comment still naming it (`grep -rn DeferredPagedEnumerable System.Handlers` → nothing).

- [ ] **Step 4: Run the suites to verify they pass**

Run: `TESTS="System.Handlers.Tests/System.Handlers.Tests.csproj System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj" LIBS=System.Handlers/System.Handlers.csproj bash $W/green.sh`
Expected: `System.Handlers: 0 Warning(s) 0 Error(s)`; Handlers `Passed! … 182`; AsyncPaged `Passed! … 2562` (includes `FactoryViewTests`).

- [ ] **Step 5: Commit**

```bash
git add -A System.Handlers System.Handlers.Tests
git commit -m "Compose deferred paged results with AsyncPagedEnumerable.Create (System.Handlers re-review)

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 4: Documentation

**Files:**
- Modify: `System.Handlers/README.md` (section around lines 260-280), `System.Generators/README.md:45-50`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `docs/superpowers/pending-adjustments.md:44`

- [ ] **Step 1: README of System.Handlers**

Replace the paragraph that starts "`AddXExceptionBehavior()`, `AddXAuthorizationBehavior()` and `AddXCachingBehavior()` without type arguments register" and the scanning sample (`services.AddXRequestHandlers(…)`, `services.AddXPipelineBehaviors(…)`) by:

```markdown
Xpandables.Handlers brings Xpandables.Generators with it: every assembly that declares handlers or behaviors gets
`AddX{Assembly}Handlers(HandlerBehaviors)`, which registers them, and the built-ins you select, with closed types —
nothing is discovered at run time, so the pipeline works under trimming and Native AOT.

```csharp
builder.Services.AddXMediator();
builder.Services.AddXMyAppHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization);
```

To register a built-in for one request by hand, use its closed overload: `AddXExceptionBehavior<TRequest, TResponse>()`,
`AddXAuthorizationBehavior<TRequest, TResponse>()`, `AddXCachingBehavior<TRequest, TResponse>()` and their void, stream
and paged forms.
```

Keep the README's existing heading levels and emoji style; read the surrounding section first.

- [ ] **Step 2: README of System.Generators**

Delete the commented scanning line (`// builder.Services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);`) and any sentence around it that presents scanning as the alternative; state that Xpandables.Handlers brings the generator.

- [ ] **Step 3: BREAKING-CHANGES, MIGRATION, CHANGELOG, pending-adjustments**

BREAKING-CHANGES `## 10.1.0`, before the first Xpandables.Handlers entry:

```markdown
### Assembly scanning and open-generic built-in registrations removed (Xpandables.Handlers)

`AddXRequestHandlers(assemblies)`, `AddXPipelineBehaviors(assemblies)` and the parameterless `AddXExceptionBehavior()`,
`AddXAuthorizationBehavior()` and `AddXCachingBehavior()` are removed. Xpandables.Handlers now brings Xpandables.Generators:
each assembly declaring handlers gets `AddX{Assembly}Handlers(HandlerBehaviors)`.

**Why.** They discovered types or closed generics at run time (`[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`);
the library has no reflection path.

**Migration.** Call the generated `AddX{Assembly}Handlers(HandlerBehaviors.Exception | …)`, or the closed overloads
(`AddXExceptionBehavior<TRequest, TResponse>()` and the like) per request.

### A failed paged composition runs again on the next use (Xpandables.Handlers)

A paged request's pre-behaviors, and a paged authorization policy check, run on the first use of the result. When they
throw, the failure is no longer cached: the next pagination request or enumeration runs them again (and throws again).
A successful composition still runs once and is shared by every `WithStrategy` view.

**Why.** The paged result is now built by `AsyncPagedEnumerable.Create(factory)` instead of a Handlers-only duplicate.

**Migration.** None, unless a pre-behavior has a side effect that must not repeat after it throws.
```

MIGRATION (10.1.0 section for Xpandables.Handlers): a before/after block —

```csharp
// before
services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);
services.AddXPipelineBehaviors(typeof(GetOrderHandler).Assembly);
services.AddXExceptionBehavior();
services.AddXAuthorizationBehavior();

// after (the generator comes with Xpandables.Handlers)
services.AddXMyAppHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization);
```

CHANGELOG, a section above `### Xpandables.AsyncPaged — generators re-review`:

```markdown
### Xpandables.Handlers — generators re-review

- **Changed** Xpandables.Handlers depends on Xpandables.Generators: the generated `AddX{Assembly}Handlers(HandlerBehaviors)` comes with the package.
- **Removed** `AddXRequestHandlers(assemblies)`, `AddXPipelineBehaviors(assemblies)` and the parameterless `AddXExceptionBehavior()`, `AddXAuthorizationBehavior()`, `AddXCachingBehavior()`; no member requires unreferenced or dynamic code.
- **Changed** deferred paged results (pre-behaviors, paged policy check) are built by `AsyncPagedEnumerable.Create`; a failed composition runs again on the next use.
- **Changed** (Xpandables.Generators) `HandlerSourceGenerator` generates nothing in the assembly that declares the handler contracts.
```

pending-adjustments row of `System.Handlers/DependencyInjection/HandlerServiceCollectionExtensions.cs:319-671`: append **Fixed in the System.Handlers generators re-review (2026-09-29).** Row of `AsyncPagedFactoryEnumerable<T>.WithStrategy`: replace "System.Handlers uses its own `DeferredPagedEnumerable<T>` meanwhile" by "System.Handlers' `DeferredPagedEnumerable<T>` was removed in its re-review".

Run `python $W/crlf.py` on each edited file.

- [ ] **Step 4: Verify nothing still names the removed members outside the history docs**

Run: `grep -rn "AddXRequestHandlers\|AddXPipelineBehaviors\|DeferredPagedEnumerable" --include=*.cs --include=*.md . | grep -v "/obj/\|/bin/\|docs/superpowers/\(plans\|specs\)\|BREAKING-CHANGES\|MIGRATION\|CHANGELOG\|pending-adjustments"`
Expected: no output.

Run: `bash $W/green.sh`
Expected: as at the end of Task 3 for Handlers (182) and Generators (154), 0 warnings.

- [ ] **Step 5: Commit**

```bash
git add System.Handlers/README.md System.Generators/README.md BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md docs/superpowers/pending-adjustments.md
git commit -m "Document the System.Handlers generators re-review

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 5: Verify the dependents

- [ ] **Step 1: Build and test the dependents**

Run: `LIBS="System.Data/System.Data.csproj System.Net/System.Net.csproj System.Events/System.Events.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj" TESTS="System.Data.Tests/System.Data.Tests.csproj System.AsyncPaged.Tests/System.AsyncPaged.Tests.csproj" bash $W/green.sh > $W/dependents.log 2>&1; cat $W/dependents.log`
Expected: System.Data and System.Net `0 Warning(s) 0 Error(s)`; System.Data.Tests 1023/1023, System.AsyncPaged.Tests 2562/2562. System.Events, AspNetCore.Net and AspNetCore.AsyncPaged fail only with errors already recorded in `docs/superpowers/pending-adjustments.md` (e.g. `RegisterAssemblies`, `AddXCacheTypeResolver`, `ElementCollection.Empty`); any error naming a member removed in Task 2 is a new pending-adjustments row (ledger it).

- [ ] **Step 2: Ledger the result** (no commit unless a pending-adjustments row was added: then commit it as "Record the System.Handlers re-review breakages of <project>").
