# AspNetCore.Net A1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.AspNetCore.Net builds on 10.1.0, is Native AOT compliant by source generation, carries the archived fixes, and moves MVC to its own package.

**Architecture:** Reflection paths are deleted and replaced by generated code: `UseXServicesGenerated` (exists), a new generated route registration (`ServiceRegistrationGenerator`), generated closed registrations of the Validation and DataUnitOfWork behaviors (`HandlerSourceGenerator`). The archived AspNetCore.Net sources (`archive/10.1.0-wip`, which master never changed since) are checked out file by file and adapted to master's APIs. MVC moves to `AspNetCore.Mvc` (not AOT). A web probe published Native AOT from the packages proves it.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs + Request Delegate Generator, Roslyn incremental generators, xUnit 2.9, Docker `mcr.microsoft.com/dotnet/sdk:10.0`.

**Spec:** `docs/superpowers/specs/2026-10-01-aspnetcore-net-a1-design.md`

## Global Constraints

- Native AOT by source generation; no reflection fallback; no feature switches; no `[Obsolete]`; no `UnconditionalSuppressMessage`; no `Justification = "<Pending>"`.
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Outside AspNetCore.Net only: System.Generators (§3, §4), System.Handlers `HandlerBehaviors` (§4), AotProbe and CI (§6), the new `AspNetCore.Mvc` / `AspNetCore.Mvc.Tests` projects (§2).
- Tests run in the .NET SDK container (`$W/green.sh`); every library builds at 0 warnings.
- Every final-review finding is fixed, minors included. No `git push`. Commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- A route class with constructor dependencies, registered by `AddXMinimalEndpointRoutesGenerated()`: resolved by DI and mapped (Task 7 probe route takes a dependency).
- A request `IRequest<int>` implementing both `IRequiresValidation` and `IRequiresDataUnitOfWork`: both behaviors registered closed and executed in a Native AOT app (Task 5 test + Task 7 probe).
- A handler returning a failed `Result` whose transaction commit would throw: the commit is never attempted and nothing is masked; a commit that throws surfaces its own exception (Task 2 test `UnitOfWork_CommitFailure_SurfacesTheCommitException`).
- A 404 failure written with no reflection-based JSON metadata: `application/problem+json` body, no `errors` member requirement (archive test `ResultMiddleware_WithoutReflectionJsonMetadata_WritesTheProblem`, Task 2).
- An application on JIT using both packages: `AddXControllerResultMvcOptions()` from Xpandables.AspNetCore.Mvc still registers the filters, endpoint routing stays on (Task 3 test).

## Rulings taken while planning (ledgered at Task 0)

- P1 — `IMinimalEndpointRoute.AddRoutes` takes `IEndpointRouteBuilder` (as on master), not `WebApplication` as the spec's prose says.
- P2 — The closed behavior registrations live in a new AspNetCore.Net class `Microsoft.Extensions.DependencyInjection.AspNetCoreBehaviorServiceCollectionExtensions` (`AddXValidationBehavior<TRequest, TResponse>()`, `AddXDataUnitOfWorkBehavior<TRequest, TResponse>()`); the generator emits calls to them and detects them by metadata name. Only response requests (`IRequest<TResponse>`, reference-type request) get them: the behaviors' constraints.
- P3 — `AddXResultEndpointValidator()` registers the validator provider (scoped) and factory (singleton) with TryAdd, keeping master's lifetimes; System.Validations' own `AddXValidatorProvider/Factory` stay as they are (their review).
- P4 — The archive test `ValidationResultWithoutMembers_IsKeptInTheErrors` needs System.Net's `ObjectLevelKey` (archive e118430e, not on master): not ported; recorded in the A2 backlog.
- P5 — The DateOnly/TimeOnly lines of the `AddXJsonSerializerOptions` doc sample (pending row 9) go with that doc's rewrite in Task 6.
- P6 — The unit-of-work rollback is the transaction's disposal (`DataTransaction.DisposeAsync` rolls back an uncommitted transaction); the archive tests asserting an explicit `RollbackAsync` assert "not committed, disposed" instead.

---

### Task 0: Workspace and baseline

- [ ] **Step 1**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-10-01-aspnetcore-net-a1; mkdir -p $W
sed -e "s#2026-09-30-system-data-d4-finalisation#2026-10-01-aspnetcore-net-a1#" \
    -e 's#^TESTS=.*#TESTS="${TESTS-System.Generators.Tests/System.Generators.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.AsyncPaged.Tests/AspNetCore.AsyncPaged.Tests.csproj}"#' \
    -e 's#^LIBS=.*#LIBS="${LIBS-System.Generators/System.Generators.csproj System.Handlers/System.Handlers.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj}"#' \
    .superpowers/sdd/2026-09-30-system-data-d4-finalisation/green.sh > $W/green.sh
printf '# SDD ledger — plan: docs/superpowers/plans/2026-10-01-aspnetcore-net-a1.md\n' > $W/progress.md
```

(If `.superpowers/sdd/2026-09-30-system-data-d4-finalisation/green.sh` is gone, recreate `green.sh` from its content in `docs/superpowers/plans/2026-10-01-system-rests-r2.md` Task 0, which quotes the same script.)

- [ ] **Step 2: Baseline** — `bash $W/green.sh`. Expected: Generators and Handlers 0 warnings, Generators tests pass (218); AspNetCore.Net fails with `CS0246 'ExportOptions'` (×2), so AspNetCore.AsyncPaged and both test projects fail with it too. Ledger the baseline and the rulings P1–P6 as `Task 0: Ruling: …`.

---

### Task 1: Build on 10.1.0 (spec §1)

**Files:**
- Modify: `AspNetCore.Net/AspNetCore.Net.csproj`, `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:304-462`, `AspNetCore.Net.Tests/DataUnitOfWorkBehaviorTests.cs`, `AspNetCore.Net.Tests/BehaviorIntegrationTests.cs`
- Delete: `AspNetCore.Net/Builder/IUseServiceExport.cs`, `AspNetCore.Net/Builder/UseServiceExport.cs`
- Create: `AspNetCore.Net.Tests/NoReflectionTests.cs`

- [ ] **Step 1: Guard test** — `AspNetCore.Net.Tests/NoReflectionTests.cs`:

```csharp
using System.Runtime.CompilerServices;

namespace AspNetCore.Net.Tests;

/// <summary>Xpandables.AspNetCore.Net is AOT by generation (A1): the tokens below never appear in its sources.</summary>
public sealed class NoReflectionTests
{
	[Theory]
	[InlineData("ExportOptions")]
	[InlineData("IUseServiceExport")]
	[InlineData("UseXServices(")]
	public void LibrarySources_DoNotContain(string token)
	{
		string library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "AspNetCore.Net"));
		string separator = Path.DirectorySeparatorChar.ToString();
		string[] offenders = [.. Directory.EnumerateFiles(library, "*.cs", SearchOption.AllDirectories)
			.Where(path => !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
				&& !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
			.Where(path => File.ReadLines(path).Any(line =>
				!line.TrimStart().StartsWith("//", StringComparison.Ordinal) && line.Contains(token, StringComparison.Ordinal)))
			.Select(Path.GetFileName)!];

		Assert.True(Directory.Exists(library), library);
		Assert.True(offenders.Length == 0, $"{token} in {string.Join(", ", offenders)}");
	}

	private static string ThisFile([CallerFilePath] string path = "") => path;
}
```

- [ ] **Step 2: RED** — `bash $W/green.sh` → Expected: AspNetCore.Net still fails with `CS0246 'ExportOptions'` (the guard cannot even run).

- [ ] **Step 3: Implement**
  - `AspNetCore.Net.csproj`: `Version`, `AssemblyVersion` (`10.1.0.0`), `FileVersion` (`10.1.0.0`), `PackageVersion` → 10.1.0; add, next to the other project references,
    `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" />`
    (copy the exact element `System.Net/System.Net.csproj` uses, so the package dependency on Xpandables.Generators is written).
  - `ServiceCollectionExtensions.cs`: delete the four `UseXServiceExports*` methods (lines ~304-407, including their docs and `Requires*` attributes) and `UseXServices(this WebApplication, params IEnumerable<Assembly>)` (~409-462); remove `using System.Composition;` and any using left unused.
  - Delete `Builder/IUseServiceExport.cs` and `Builder/UseServiceExport.cs`.
  - `IUseService` doc (`Builder/IUseService.cs`): "Run by the generated `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` (Xpandables.Generators), in ascending `Order`; an implementation needs a public parameterless constructor and resolves what it needs from `application.Services`."
  - Test doubles `TestTransaction` (`DataUnitOfWorkBehaviorTests.cs:~161`, `BehaviorIntegrationTests.cs:~226`): implement `void OnCommitted(Action callback)`: keep the callbacks in a `List<Action>`, run them in `Commit`/`CommitAsync`, clear them in `Rollback`/`RollbackAsync`.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → AspNetCore.Net, AspNetCore.AsyncPaged 0 warnings; the three test projects pass (record the AspNetCore.Net.Tests and AspNetCore.AsyncPaged.Tests counts: the first run on 10.1.0). A failing pre-existing test is a finding: ledger it; fix it in the task that owns the code (Task 2 for Http/Behaviors) or now if it is a compile-level adaptation.

- [ ] **Step 5: Commit** — `git add -A AspNetCore.Net AspNetCore.Net.Tests && git commit -m "AspNetCore.Net builds on 10.1.0 and flows the generators; MEF and assembly scanning of IUseService removed (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 2: Archived fixes ported (spec §5)

**Files:**
- Checkout from `archive/10.1.0-wip`: `AspNetCore.Net/Http/{HttpContextExtensions,ResultEndpointFilter,ResultEndpointValidator,ResultFailureWriter,ResultHeaderWriter,ResultMiddleware,ResultExtensions,ResultProblemDetailsService}.cs`, `AspNetCore.Net/Behaviors/{DataUnitOfWorkBehavior,HttpContextPrincipalAccessor,AuthorizationServicePolicyEvaluator}.cs`, `AspNetCore.Net.Tests/{AspNetCoreCorrectnessTests,AuthorizationPolicyEvaluatorTests,HttpContextPrincipalAccessorTests,BehaviorIntegrationTests,DataUnitOfWorkBehaviorTests,ResultHeaderWriterTests,ResultExtensionsTests}.cs`, `AspNetCore.AsyncPaged.Tests/AsyncPagedResultTests.cs`
- Modify: `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs` (DI pieces only, never checked out whole)

**Interfaces:** Produces `ResultFailureWriter`, `ResultFailureHttpResult` (archive), `HttpContextPrincipalAccessor`, `AuthorizationServicePolicyEvaluator`, `AddXHttpContextPrincipalAccessor()`, `AddXAuthorizationPolicyEvaluator()`.

- [ ] **Step 1: Tests first** — check out the archive tests (they reference the archived types, so they fail to compile until step 3):

```bash
git checkout archive/10.1.0-wip -- AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs AspNetCore.Net.Tests/AuthorizationPolicyEvaluatorTests.cs \
  AspNetCore.Net.Tests/HttpContextPrincipalAccessorTests.cs AspNetCore.Net.Tests/BehaviorIntegrationTests.cs \
  AspNetCore.Net.Tests/DataUnitOfWorkBehaviorTests.cs AspNetCore.Net.Tests/ResultHeaderWriterTests.cs \
  AspNetCore.Net.Tests/ResultExtensionsTests.cs AspNetCore.AsyncPaged.Tests/AsyncPagedResultTests.cs
git reset -q HEAD -- AspNetCore.Net.Tests AspNetCore.AsyncPaged.Tests   # keep them as working-tree changes
```

  Adapt them to master (the archive predates master's System.Handlers / System.Data / System.Net reviews):
  - every `TrackingTransaction` / `TestTransaction` double implements `OnCommitted(Action)` (as in Task 1) and records `Disposed` in `Dispose`/`DisposeAsync`;
  - `UnitOfWork_FailedResult_IsRolledBack` → assert `!transaction.Committed && transaction.Disposed` (P6); delete `UnitOfWork_InsideAnActiveTransaction_JoinsIt` (master joins nested transactions in System.Data);
  - delete `BehaviorRegistrations_AreAvailable` (Task 5 replaces open-generic registrations), `AddXMinimalEndpointRoutes_CallsTheRoutesAddServices`, `AddXMinimalEndpointRoutes_WithConfiguration_PassesIt`, `UseXMinimalEndpointRoutes_CallsTheRoutesUseServices` (Task 4 replaces them), `ValidationResultWithoutMembers_IsKeptInTheErrors` (P4), `AddXResultEndpointValidator_KeepsAValidatorProviderRegisteredEarlier` stays (P3 makes it pass);
  - the MVC tests `ControllerResultMvcOptions_LeavesEndpointRoutingOn`, `ControllerResultFilter_Failure_IsAProblemDetails`, `ControllerResultFilter_SuccessWithoutValue_SendsNoEnvelope` stay here until Task 3 moves them;
  - `AuthorizationPolicyEvaluatorTests`: `ForbiddenAccessException` → `UnauthorizedAccessException`; `AuthorizeAsync(...)` → `EvaluateAsync(principal, policyName, request, cancellationToken)`; `AddXAuthorizationBehavior()` → `AddXAuthorizationBehavior<TRequest, TResponse>()` for the test's request;
  - add the Review Focus test to `AspNetCoreCorrectnessTests`:

```csharp
	[Fact] // Review Focus 3: a failed commit surfaces its own exception
	public async Task UnitOfWork_CommitFailure_SurfacesTheCommitException()
	{
		var transaction = new TrackingTransaction { CommitException = new InvalidOperationException("commit failed") };
		var behavior = new DataUnitOfWorkBehavior<UnitOfWorkRequest, Result>(new TrackingUnitOfWork(transaction));

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			behavior.HandleAsync(new UnitOfWorkRequest(), () => ValueTask.FromResult(Result.Success()), default).AsTask());

		Assert.Equal("commit failed", exception.Message);
		Assert.True(transaction.Disposed);
	}
```

    (`TrackingTransaction.CommitException`: when set, `CommitAsync` throws it; use the request/handler shapes the archive file already declares for its unit-of-work tests — `UnitOfWorkRequest` stands for that type, and `HandleAsync`'s delegate type is the one `IPipelineBehavior<,>` declares on master.)

- [ ] **Step 2: RED** — `bash $W/green.sh` → Expected: AspNetCore.Net.Tests fails to compile (`ResultFailureWriter`, `HttpContextPrincipalAccessor`, `AuthorizationServicePolicyEvaluator`, `AddXHttpContextPrincipalAccessor` … missing).

- [ ] **Step 3: Implement**
  - `git checkout archive/10.1.0-wip -- AspNetCore.Net/Http/HttpContextExtensions.cs AspNetCore.Net/Http/ResultEndpointFilter.cs AspNetCore.Net/Http/ResultEndpointValidator.cs AspNetCore.Net/Http/ResultFailureWriter.cs AspNetCore.Net/Http/ResultHeaderWriter.cs AspNetCore.Net/Http/ResultMiddleware.cs AspNetCore.Net/Http/ResultExtensions.cs AspNetCore.Net/Http/ResultProblemDetailsService.cs AspNetCore.Net/Behaviors/DataUnitOfWorkBehavior.cs AspNetCore.Net/Behaviors/HttpContextPrincipalAccessor.cs AspNetCore.Net/Behaviors/AuthorizationServicePolicyEvaluator.cs`, then `git reset -q HEAD -- AspNetCore.Net`.
  - Adaptations:
    - `HttpContextExtensions.cs`: delete `GetJsonSerializerOptionsOrDefault` and `GetMvcJsonSerializerOptionsOrDefault` (`JsonSerializerOptions.Default`, `Requires*`); `GetEncoding` tolerates a null content type: `MediaTypeHeaderValue.TryParse(context.GetContentType(), out MediaTypeHeaderValue? mediaType) && mediaType.Encoding is { } encoding ? encoding : Encoding.UTF8`.
    - `AuthorizationServicePolicyEvaluator.cs`: implement master's member

```csharp
	/// <inheritdoc/>
	public async ValueTask<bool> EvaluateAsync(ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(principal);
		ArgumentException.ThrowIfNullOrWhiteSpace(policyName);
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();

		AuthorizationResult result = await authorizationService.AuthorizeAsync(principal, request, policyName).ConfigureAwait(false);
		return result.Succeeded;
	}
```

      (keep the archive's class shape and docs; remove its `AuthorizeAsync`).
    - `ResultEndpointValidator.cs`: the "no validator" message becomes `$"The argument of type '{type.Name}' requires validation, but no validator is registered for it: register an IValidator<{type.Name}> (for example services.AddScoped<IValidator<{type.Name}>, {type.Name}Validator>())."`.
    - `DataUnitOfWorkBehavior.cs`: replace the archive body (it skips the transaction when one is active and rolls back explicitly) with

```csharp
	/// <inheritdoc/>
	/// <remarks>A failed <see cref="Result"/> is not committed: the transaction is disposed uncommitted, which rolls it
	/// back. A commit that throws is not followed by a rollback that could replace its exception: the disposal releases the
	/// transaction. Inside an active transaction System.Data joins it, and this rollback vetoes the outer commit.</remarks>
	public async ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(next);

		if (unitOfWork is null)
		{
			return await next().ConfigureAwait(false);
		}

		await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

		TResponse response = await next().ConfigureAwait(false);
		if (response is Result { IsSuccess: false })
		{
			return response;
		}

		await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
		return response;
	}
```

      (use the exact `HandleAsync` signature and delegate type of master's `IPipelineBehavior<TRequest, TResponse>`, and the `BeginTransactionAsync` overload master's `IDataUnitOfWork` exposes; keep the class's existing constraints and ctor).
  - `ServiceCollectionExtensions.cs` (edit, do not check out):

```csharp
	/// <summary>Registers <see cref="System.Handlers.HttpContextPrincipalAccessor"/> as the pipeline's principal accessor
	/// (the authorization behaviors read <c>HttpContext.User</c>), unless one is registered.</summary>
	public static IServiceCollection AddXHttpContextPrincipalAccessor(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.AddHttpContextAccessor();
		services.TryAddSingleton<System.Handlers.IPipelinePrincipalAccessor, System.Handlers.HttpContextPrincipalAccessor>();
		return services;
	}

	/// <summary>Registers <see cref="System.Handlers.AuthorizationServicePolicyEvaluator"/> (ASP.NET Core authorization
	/// policies) as the pipeline's policy evaluator, unless one is registered.</summary>
	public static IServiceCollection AddXAuthorizationPolicyEvaluator(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<System.Handlers.IPipelinePolicyEvaluator, System.Handlers.AuthorizationServicePolicyEvaluator>();
		return services;
	}
```

    `AddXResultHeaderWriter()` → `services.TryAddScoped<IResultHeaderWriter, ResultHeaderWriter>()`; `AddXResultHeaderWriter<T>()` → `services.Replace(ServiceDescriptor.Scoped<IResultHeaderWriter, T>())`; `AddXResultEndpointValidator()` →

```csharp
		ArgumentNullException.ThrowIfNull(services);
		// Defaults only: a validator, provider, factory or header writer registered before or after is kept.
		services.TryAddScoped<IResultEndpointValidator, ResultEndpointValidator>();
		services.TryAddScoped<IValidatorProvider, ValidatorProvider>();
		services.TryAddSingleton<IValidatorFactory, ValidatorFactory>();
		return services.AddXResultHeaderWriter();
```

    and `AddXResultEndpointValidator<T>()` → `services.Replace(ServiceDescriptor.Scoped<IResultEndpointValidator, T>())`.
  - Extend `NoReflectionTests` with `[InlineData("JsonSerializerOptions.Default")]` and `[InlineData("Justification = \"<Pending>\"")]`.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings. A ported test that fails because master's dependency behaves differently is ledgered with the adaptation made.

- [ ] **Step 5: Commit** — `git add -A AspNetCore.Net AspNetCore.Net.Tests AspNetCore.AsyncPaged.Tests && git commit -m "Port the archived AspNetCore.Net fixes: one failure writer, validator independent of filter order, declared content types, unit of work, principal accessor and policy evaluator (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 3: MVC moves to Xpandables.AspNetCore.Mvc (spec §2)

**Files:**
- Create: `AspNetCore.Mvc/AspNetCore.Mvc.csproj`, `AspNetCore.Mvc/MvcServiceCollectionExtensions.cs`, `AspNetCore.Mvc/MvcResultExtensions.cs`, `AspNetCore.Mvc/README.md`; `AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj`, `AspNetCore.Mvc.Tests/ControllerResultTests.cs`
- Move (git mv): `AspNetCore.Net/Mvc/ControllerResultMvcOptions.cs`, `AspNetCore.Net/Mvc/Filters/ControllerResultFilter.cs`, `AspNetCore.Net/Mvc/Filters/ControllerResultValidationFilterAttribute.cs` → `AspNetCore.Mvc/…`
- Modify: `AspNetCore.Net/Http/ResultExtensions.cs` (MVC members out), `AspNetCore.Net/Http/HttpContextExtensions.cs` (`GetMvcJsonSerializerOptions` out), `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs` (`AddXControllerResultMvcOptions` out), `Directory.Build.props` (IsAotCompatible exclusion), `Xpandables.Net.slnx`, `.github/workflows/CI.yml` (pack/test lists if they enumerate projects)

- [ ] **Step 1: Tests** — `AspNetCore.Mvc.Tests` (copy `AspNetCore.Net.Tests.csproj`, replace its project reference by `..\AspNetCore.Mvc\AspNetCore.Mvc.csproj`). Move the three MVC tests out of `AspNetCoreCorrectnessTests` into `ControllerResultTests.cs`, plus:

```csharp
	[Fact] // Review Focus 5: JIT app using both packages
	public void AddXControllerResultMvcOptions_RegistersTheFilters_EndpointRoutingStaysOn()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		MvcOptions options = provider.GetRequiredService<IOptions<MvcOptions>>().Value;

		Assert.True(options.EnableEndpointRouting);
		Assert.Contains(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultFilter" }
			|| filter.GetType().Name.Contains("ControllerResult", StringComparison.Ordinal));
	}
```

  Add to `AspNetCore.Net.Tests/NoReflectionTests`: `[InlineData("Microsoft.AspNetCore.Mvc.ModelBinding")]`, `[InlineData("IActionResult")]`, `[InlineData("MvcOptions")]`, `[InlineData("Mvc.JsonOptions")]`.

- [ ] **Step 2: RED** — `bash $W/green.sh` (add `AspNetCore.Mvc/AspNetCore.Mvc.csproj` to LIBS and `AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj` to TESTS in `green.sh`) → Expected: AspNetCore.Mvc missing (project not found) and the four new guard cases fail.

- [ ] **Step 3: Implement**
  - `AspNetCore.Mvc.csproj`: copy `AspNetCore.Net.csproj` and change `AssemblyName`/`PackageId`/`RootNamespace`/`Title`/`Description` to `Xpandables.AspNetCore.Mvc` ("ASP.NET Core MVC integration of Xpandables results: controller result filters and options; not Native AOT compatible, as ASP.NET Core MVC"); project references: only `..\AspNetCore.Net\AspNetCore.Net.csproj`; keep `FrameworkReference Microsoft.AspNetCore.App`, version 10.1.0.
  - `Directory.Build.props`: add `And '$(MSBuildProjectName)' != 'AspNetCore.Mvc'` to the `IsAotCompatible` condition and a comment line "AspNetCore.Mvc — ASP.NET Core MVC is not supported with Native AOT."
  - `git mv` the three MVC files; their namespaces stay. Move into `AspNetCore.Mvc/MvcResultExtensions.cs` (namespace of the original, `public static class MvcResultExtensions`) the `ModelStateDictionary.ToResult(...)`, `Result.ToModelStateDictionary(...)` and `Result.ToActionResult()` members of `ResultExtensions` (verbatim), and `HttpContext.GetMvcJsonSerializerOptions()` from `HttpContextExtensions`. Move `AddXControllerResultMvcOptions` into `AspNetCore.Mvc/MvcServiceCollectionExtensions.cs` (`namespace Microsoft.Extensions.DependencyInjection; public static class MvcServiceCollectionExtensions`). Remove the now-unused MVC usings from AspNetCore.Net.
  - `Xpandables.Net.slnx`: add both projects next to AspNetCore.Net.
  - `.github/workflows/CI.yml`: if a step enumerates projects to pack or test, add the two.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings (AspNetCore.Mvc builds without IsAotCompatible; AspNetCore.Net has no MVC token left).

- [ ] **Step 5: Commit** — `git add -A AspNetCore.Net AspNetCore.Net.Tests AspNetCore.Mvc AspNetCore.Mvc.Tests Directory.Build.props Xpandables.Net.slnx .github && git commit -m "Move MVC support to Xpandables.AspNetCore.Mvc; AspNetCore.Net has no MVC dependency (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 4: Generated endpoint route registration (spec §3)

**Files:**
- Modify: `System.Generators/ServiceRegistrationGenerator.cs`, `AspNetCore.Net/Routing/IMinimalEndpointRoute.cs`, `AspNetCore.Net/Routing/MinimalEndpointRoute.cs`, `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs` (`AddXMinimalEndpointRoutes` removed), `AspNetCore.Net.Tests/MinimalEndpointRouteTests.cs`
- Test: `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`

**Interfaces:** Produces the generated `public static IServiceCollection AddXMinimalEndpointRoutesGenerated(this IServiceCollection services)` in `internal static class Microsoft.Extensions.DependencyInjection.GeneratedEndpointRouteExtensions`, hint `Services.EndpointRoutes.g.cs`.

- [ ] **Step 1: Failing generator tests** — in `ServiceRegistrationGeneratorTests.cs` add the stub and tests:

```csharp
	/// <summary>The AspNetCore.Net route contract the generated registration binds to.</summary>
	private const string RouteStubs = """
		namespace Microsoft.AspNetCore.Routing
		{
			public interface IEndpointRouteBuilder { }

			public interface IMinimalEndpointRoute
			{
				void AddRoutes(IEndpointRouteBuilder app);
			}
		}
		""";

	private const string EndpointRoutesHint = "Services.EndpointRoutes.g.cs";

	[Fact]
	public void EndpointRoutes_AreRegistered_WithConstructorInjection_InExecutables()
	{
		const string source = """
			using Microsoft.AspNetCore.Routing;

			namespace App;

			public sealed class Clock { }

			public sealed class OrdersRoute(Clock clock) : IMinimalEndpointRoute
			{
				public void AddRoutes(IEndpointRouteBuilder app) => _ = clock;
			}

			internal sealed class AdminRoute : IMinimalEndpointRoute
			{
				public void AddRoutes(IEndpointRouteBuilder app) { }
			}

			public abstract class BaseRoute : IMinimalEndpointRoute
			{
				public abstract void AddRoutes(IEndpointRouteBuilder app);
			}

			public sealed class GenericRoute<T> : IMinimalEndpointRoute
			{
				public void AddRoutes(IEndpointRouteBuilder app) { }
			}
			""";

		(GeneratorDriverRunResult result, Compilation output) = RunExecutable(RouteStubs, source);
		string generated = GetSource(result, EndpointRoutesHint);

		Assert.Contains("AddXMinimalEndpointRoutesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)", generated, StringComparison.Ordinal);
		Assert.Contains("AddTransient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, global::App.OrdersRoute>(services);", generated, StringComparison.Ordinal);
		Assert.Contains("AddTransient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, global::App.AdminRoute>(services);", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("BaseRoute", generated, StringComparison.Ordinal);
		Assert.DoesNotContain("GenericRoute", generated, StringComparison.Ordinal);
		Assert.Empty(result.Diagnostics.Where(diagnostic => diagnostic.Id == "XSR001"));
		AssertCompiles(result, output);
	}

	[Fact]
	public void EndpointRoutes_LibraryWithoutRoutes_EmitsNothing()
	{
		(GeneratorDriverRunResult result, _) = Run(RouteStubs, "namespace Lib; public sealed class Nothing { }");

		Assert.DoesNotContain(result.GeneratedTrees, tree => tree.FilePath.EndsWith(EndpointRoutesHint, StringComparison.Ordinal));
	}
```

  `RunExecutable(params string[] sources)`: like the file's `Run`, with `OutputKind.ConsoleApplication` (reuse the existing compilation helper the file uses at ~line 1185 and add a `static void Main() { }` source if the compilation needs an entry point). The generated call is the extension method in static form (`global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<TService, TImplementation>(services)`) so the assertion text matches; assert on the substring shown.

- [ ] **Step 2: RED** — `TESTS=System.Generators.Tests/System.Generators.Tests.csproj bash $W/green.sh "FullyQualifiedName~EndpointRoutes"` → Expected: FAIL (hint not generated).

- [ ] **Step 3: Implement**
  - `ServiceRegistrationGenerator.cs`:
    - `private const string EndpointRouteMetadataName = "Microsoft.AspNetCore.Routing.IMinimalEndpointRoute";` `KnownTypes.EndpointRoute = compilation.GetTypeByMetadataName(EndpointRouteMetadataName)`; include it in `Any`.
    - `ServiceKind.EndpointRoute`.
    - `Classify`, after the `known.Services` loop: `if (known.EndpointRoute is { } route && type.TypeKind == TypeKind.Class && Implements(type, route)) { types.Add(new ServiceTypeInfo(fullName, type.Name, ServiceKind.EndpointRoute)); }` (no parameterless-constructor requirement: DI builds it).
    - `Execute`: `if (known.EndpointRoute is not null && (executable || all.Any(static t => t.Kind == ServiceKind.EndpointRoute))) { context.AddSource("Services.EndpointRoutes.g.cs", EmitEndpointRoutes(all)); }`
    - `EmitEndpointRoutes`:

```csharp
	private static string EmitEndpointRoutes(ServiceTypeInfo[] all)
	{
		var sb = new StringBuilder();
		sb.Append("""
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the <c>IMinimalEndpointRoute</c> implementations discovered at compile time.</summary>
internal static class GeneratedEndpointRouteExtensions
{
    /// <summary>Registers every discovered <c>IMinimalEndpointRoute</c> as a transient service; <c>UseXMinimalEndpointRoutes</c> maps them.</summary>
    public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXMinimalEndpointRoutesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        global::System.ArgumentNullException.ThrowIfNull(services);


""");
		foreach (ServiceTypeInfo route in all.Where(static t => t.Kind == ServiceKind.EndpointRoute))
		{
			sb.Append("        global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddTransient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, ")
				.Append(route.FullyQualifiedName).AppendLine(">(services);");
		}

		sb.Append("""
        return services;
    }
}

""");
		return sb.ToString();
	}
```

  - `IMinimalEndpointRoute`: keep `void AddRoutes(IEndpointRouteBuilder app)` only; doc: "Registered by the generated `AddXMinimalEndpointRoutesGenerated()` (constructor injection works) and mapped by `UseXMinimalEndpointRoutes()`. A route needing its own services also implements `IAddService` / `IUseService`." `MinimalEndpointRoute`: remove the `AddServices`/`UseServices` virtuals.
  - `ServiceCollectionExtensions.cs`: delete `AddXMinimalEndpointRoutes(this IServiceCollection, params IEnumerable<Assembly>)`; `UseXMinimalEndpointRoutes` docs name the generated registration.
  - `MinimalEndpointRouteTests.cs`: delete the `AddServices`/`UseServices` tests and the test double's overrides.
  - `NoReflectionTests`: add `"GetTypes()"`, `"Assembly.GetCallingAssembly"`, `"Activator.CreateInstance"`, `"RequiresUnreferencedCode"`, `"RequiresDynamicCode"`, `"RequiresAssemblyFiles"`, `"MakeGenericType"`, `"[Obsolete"`.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings.

- [ ] **Step 5: Commit** — `git add -A System.Generators System.Generators.Tests AspNetCore.Net AspNetCore.Net.Tests && git commit -m "Endpoint routes registered by generated code; AddXMinimalEndpointRoutes scanning removed (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 5: Validation and unit-of-work behaviors registered by generation (spec §4)

**Files:**
- Modify: `System.Handlers/HandlerBehaviors.cs`, `System.Generators/HandlerSourceGenerator.cs`, `.Parser.cs`, `.Model.cs`, `.Emitter.cs`
- Create: `AspNetCore.Net/DependencyInjection/AspNetCoreBehaviorServiceCollectionExtensions.cs`
- Test: `System.Generators.Tests/HandlerSourceGeneratorTests.cs`, `AspNetCore.Net.Tests/BehaviorRegistrationTests.cs`

**Interfaces:** Produces `HandlerBehaviors.Validation = 8`, `HandlerBehaviors.DataUnitOfWork = 16`; `AspNetCoreBehaviorServiceCollectionExtensions.AddXValidationBehavior<TRequest, TResponse>(IServiceCollection)` and `.AddXDataUnitOfWorkBehavior<TRequest, TResponse>(IServiceCollection)`.

- [ ] **Step 1: Failing tests**
  - Generator (`HandlerSourceGeneratorTests.cs`), with source stubs for the AspNetCore.Net surface:

```csharp
	private const string AspNetCoreBehaviorStubs = """
		namespace System.ComponentModel.DataAnnotations { public interface IRequiresValidation { } }

		namespace Microsoft.Extensions.DependencyInjection
		{
			public static class AspNetCoreBehaviorServiceCollectionExtensions
			{
				public static IServiceCollection AddXValidationBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest<TResponse>, System.ComponentModel.DataAnnotations.IRequiresValidation => services;
				public static IServiceCollection AddXDataUnitOfWorkBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest<TResponse>, System.Data.IRequiresDataUnitOfWork => services;
			}
		}
		""";

	[Fact]
	public void ValidationAndUnitOfWork_EmittedClosed_WhenAspNetCoreNetIsReferenced()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Marked2
			{
				public sealed record Both : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed record Plain : IRequest<int>;
				public sealed record Numbers : IStreamRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation;

				public sealed class BothHandler : IRequestHandler<Both, int> { public ValueTask<int> HandleAsync(Both request, CancellationToken cancellationToken = default) => new(1); }
				public sealed class PlainHandler : IRequestHandler<Plain, int> { public ValueTask<int> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new(2); }
				public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
				{
					public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
				}
			}
			""";

		GeneratorRun run = Run(source, "Marked2");

		Assert.Empty(run.Errors);
		Assert.Contains("if ((behaviors & global::System.Handlers.HandlerBehaviors.Validation) != 0)", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXValidationBehavior<global::Marked2.Both, int>(services)", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXDataUnitOfWorkBehavior<global::Marked2.Both, int>(services)", run.Output);
		Assert.DoesNotContain("AddXValidationBehavior<global::Marked2.Plain", run.Output);
		Assert.DoesNotContain("AddXValidationBehavior<global::Marked2.Numbers", run.Output);
	}

	[Fact]
	public void ValidationAndUnitOfWork_NotEmitted_WithoutAspNetCoreNet()
	{
		const string source = Usings + """
			namespace System.ComponentModel.DataAnnotations { public interface IRequiresValidation { } }
			namespace Marked3
			{
				public sealed record Both : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation;
				public sealed class BothHandler : IRequestHandler<Both, int> { public ValueTask<int> HandleAsync(Both request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = Run(source, "Marked3");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("AddXValidationBehavior", run.Output);
	}
```

    (If `Usings` already declares a file-scoped namespace, wrap the stubs/requests in block namespaces as above; the test file's existing `Usings` constant must allow block namespaces — adapt it locally if not.)
  - Runtime (`AspNetCore.Net.Tests/BehaviorRegistrationTests.cs`, Review Focus 2):

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;

using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Net.Tests;

public sealed class BehaviorRegistrationTests
{
	[Fact]
	public void ClosedRegistrations_ResolveBothBehaviors_ForAValueTypeResponse()
	{
		var services = new ServiceCollection();
		services.AddXValidationBehavior<ValidatedCommand, int>()
			.AddXDataUnitOfWorkBehavior<ValidatedCommand, int>()
			.AddXDataUnitOfWorkBehavior<ValidatedCommand, int>();
		using ServiceProvider provider = services.BuildServiceProvider();

		IPipelineBehavior<ValidatedCommand, int>[] behaviors = [.. provider.GetServices<IPipelineBehavior<ValidatedCommand, int>>()];

		Assert.Equal(2, behaviors.Length);
		Assert.Contains(behaviors, behavior => behavior is ValidationBehavior<ValidatedCommand, int>);
		Assert.Contains(behaviors, behavior => behavior is DataUnitOfWorkBehavior<ValidatedCommand, int>);
	}

	public sealed record ValidatedCommand : IRequest<int>, IRequiresValidation, IRequiresDataUnitOfWork;
}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~ValidationAndUnitOfWork|FullyQualifiedName~BehaviorRegistrationTests"` → Expected: the generator test fails (no Validation branch); the runtime test fails to compile (`AddXValidationBehavior` missing).

- [ ] **Step 3: Implement**
  - `HandlerBehaviors`: `/// <summary>The validation behavior (Xpandables.AspNetCore.Net), for the response requests implementing IRequiresValidation.</summary> Validation = 8,` and `/// <summary>The unit-of-work behavior (Xpandables.AspNetCore.Net), for the response requests implementing IRequiresDataUnitOfWork.</summary> DataUnitOfWork = 16,`.
  - `AspNetCoreBehaviorServiceCollectionExtensions.cs` (license header):

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Handlers;

using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Closed, Native AOT safe registrations of the AspNetCore.Net pipeline behaviors. The generated
/// <c>AddX{Assembly}Handlers(services, HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork)</c> calls them for
/// each request implementing <see cref="IRequiresValidation"/> / <see cref="IRequiresDataUnitOfWork"/>.
/// </summary>
public static class AspNetCoreBehaviorServiceCollectionExtensions
{
	/// <summary>Adds the validation behavior, and the composite validator it uses, for <typeparamref name="TRequest"/>.</summary>
	public static IServiceCollection AddXValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddScoped<ICompositeValidator<TRequest>, CompositeValidator<TRequest>>();
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, ValidationBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the unit-of-work behavior for <typeparamref name="TRequest"/>.</summary>
	public static IServiceCollection AddXDataUnitOfWorkBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IRequiresDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, DataUnitOfWorkBehavior<TRequest, TResponse>>());
		return services;
	}
}
```

    (match `ValidationBehavior`'s and `CompositeValidator`'s `DynamicallyAccessedMembers` annotations on `TRequest` exactly; the build's IL2091 tells if one is missing).
  - Generator:
    - `HandlerSourceGenerator.cs`: add `IncrementalValueProvider<BuiltInAvailability> availability = context.CompilationProvider.Select(static (c, _) => new BuiltInAvailability(c.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.AspNetCoreBehaviorServiceCollectionExtensions") is not null));` and pass it to `Emitter.Emit` (combine with the existing inputs).
    - Model: `private sealed record BuiltInAvailability(bool AspNetCore);` `RequestModel` gains `bool IsValidated, bool IsTransactional` (after `IsCacheable`).
    - Parser `CreateRequest`: `ImplementsIn(requestType, "IRequiresValidation", "System.ComponentModel.DataAnnotations")`, `ImplementsIn(requestType, "IRequiresDataUnitOfWork", "System.Data")` with

```csharp
		private static bool ImplementsIn(ITypeSymbol type, string metadataName, string containingNamespace) =>
			type.AllInterfaces.Any(contract => contract.MetadataName == metadataName
				&& contract.ContainingNamespace.ToDisplayString() == containingNamespace);
```

    - Emitter `WriteBuiltIns(source, requests, availability)`: when `availability.AspNetCore`, after Caching,

```csharp
			const string AspNetCore = "global::Microsoft.Extensions.DependencyInjection.AspNetCoreBehaviorServiceCollectionExtensions";

			WriteBuiltIn(source, "Validation", all,
				static request => request.IsValidated && request.Shape == RequestShape.Response && !request.Request.IsValueType,
				static _ => "AddXValidationBehavior", AspNetCore);
			WriteBuiltIn(source, "DataUnitOfWork", all,
				static request => request.IsTransactional && request.Shape == RequestShape.Response && !request.Request.IsValueType,
				static _ => "AddXDataUnitOfWorkBehavior", AspNetCore);
```

      with `WriteBuiltIn(..., string extensions = Extensions)` passing it to `Call(method, request, implementation: null, extensions)` and `Call` writing `$"{extensions}.{method}<…>(services);"`.
    - Update the generator's XML doc (`HandlerSourceGenerator.cs:35-37`) to name the two new flags.

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings; also `TESTS=System.Handlers.Tests/System.Handlers.Tests.csproj LIBS=System.Handlers/System.Handlers.csproj bash $W/green.sh` (the enum changed).

- [ ] **Step 5: Commit** — `git add -A System.Handlers System.Generators System.Generators.Tests AspNetCore.Net AspNetCore.Net.Tests && git commit -m "Validation and unit-of-work behaviors registered closed by the handler generator (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 6: JSON metadata registered by the library (spec §1)

**Files:** Modify `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:39-85`. Test: `AspNetCore.Net.Tests/ServiceCollectionExtensionsTests.cs`.

- [ ] **Step 1: Failing test**

```csharp
	[Fact] // A1: the library's own contracts are serializable under AOT without the app listing them
	public void AddXJsonSerializerOptions_InsertsTheLibraryContexts_AndRegistersTheSerializerContext()
	{
		var services = new ServiceCollection();
		services.AddXJsonSerializerOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		JsonSerializerOptions options = provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;

		Assert.Contains(ResultJsonContext.Default, options.TypeInfoResolverChain);
		Assert.Contains(ElementCollectionContext.Default, options.TypeInfoResolverChain);
		Assert.Contains(ElementEntryContext.Default, options.TypeInfoResolverChain);
		Assert.Same(options, provider.GetRequiredService<IJsonSerializerContext>().SerializerOptions);
		Assert.Same(options, provider.GetRequiredService<JsonSerializerOptions>());
	}
```

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~AddXJsonSerializerOptions_InsertsTheLibraryContexts"` → FAIL.

- [ ] **Step 3: Implement**

```csharp
	/// <summary>
	/// Configures the HTTP JSON options with the source-generated metadata of the library's own contracts
	/// (<see cref="ResultJsonContext"/>, <see cref="ElementCollectionContext"/>, <see cref="ElementEntryContext"/>), then
	/// <paramref name="configureOptions"/>, and registers those options as <see cref="JsonSerializerOptions"/> and as an
	/// <see cref="IJsonSerializerContext"/>.
	/// </summary>
	/// <remarks>Native AOT has no reflection-based JSON: add your own source-generated context for your payload types,
	/// <c>services.AddXJsonSerializerOptions(o =&gt; o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default))</c>.
	/// System.Text.Json reads <see cref="DateOnly"/> and <see cref="TimeOnly"/> natively.</remarks>
	public static IServiceCollection AddXJsonSerializerOptions(this IServiceCollection services, Action<AspNetCore.Http.Json.JsonOptions>? configureOptions = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.ConfigureHttpJsonOptions(static options =>
		{
			IList<IJsonTypeInfoResolver> chain = options.SerializerOptions.TypeInfoResolverChain;
			foreach (IJsonTypeInfoResolver resolver in (IJsonTypeInfoResolver[])[ResultJsonContext.Default, ElementCollectionContext.Default, ElementEntryContext.Default])
			{
				if (!chain.Contains(resolver))
				{
					chain.Add(resolver);
				}
			}
		});

		if (configureOptions is not null)
		{
			services.ConfigureHttpJsonOptions(configureOptions);
		}

		services.TryAddSingleton(static provider =>
			provider.GetRequiredService<IOptions<AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions);
		services.TryAddSingleton<IJsonSerializerContext>(static provider =>
			new DefaultJsonSerializerContext(provider.GetRequiredService<JsonSerializerOptions>()));
		return services;
	}
```

  (namespaces of the contexts: `System.Results.ResultJsonContext`, `System.Collections.ElementCollectionContext`/`ElementEntryContext` — add the usings; `IJsonSerializerContext`/`DefaultJsonSerializerContext` live in `System`.)

- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass.

- [ ] **Step 5: Commit** — `git add AspNetCore.Net AspNetCore.Net.Tests && git commit -m "AddXJsonSerializerOptions adds the library's JSON metadata and registers IJsonSerializerContext (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 7: AOT gate (spec §6)

**Files:**
- Modify: `AotProbe/Program.cs` (aspnetcore stage), `.github/workflows/CI.yml` (gate pattern), `AotProbe/README.md`
- Create: `$W/flow.sh`, `$W/flow-probe/{Probe.csproj,NuGet.config,Program.cs}`

- [ ] **Step 1: AotProbe stage** — port `ExerciseAspNetCoreAsync` and its helpers from archive commit 7d6c8d9d: `git show 7d6c8d9d:AotProbe/Program.cs` — the method (shown in the archive between `private static async Task ExerciseAspNetCoreAsync()` and its closing brace), the types `ProbeEnvironment`, `ProbeValidatorProvider`, `ProbeValidatedArgument` (and anything they use), and the `await StageAsync("aspnetcore", ExerciseAspNetCoreAsync)` call in the stage list. Adapt it to master's Program.cs (its `Require`, usings).

- [ ] **Step 2: CI gate** — in `.github/workflows/CI.yml` replace the five-code check with the archive's (7d6c8d9d): step name "Assert no trim, AOT or generator warnings", `$pattern = 'warning (IL[23]\d{3}|X[A-Z]{2}\d{3}|HNR\d{3})\b'`, `$hits = Select-String -Path aot-publish.log -Pattern $pattern | Sort-Object -Property Line -Unique`, messages "trim/AOT/generator warning(s)". Update the AotProbe.csproj header comment ("zero IL2xxx/IL3xxx and generator warnings") and README accordingly.

- [ ] **Step 3: AotProbe publish** — `$W/aotprobe.sh` (docker, as `flow.sh` but publishing `AotProbe/AotProbe.csproj -c Release -r linux-x64 -p:GeneratePackageOnBuild=false` after `apt-get install clang zlib1g-dev`, then running `AotProbe`): Expected `publish rc=0`, no `warning (IL[23]\d{3}|X[A-Z]{2}\d{3})`, every stage OK including `aspnetcore`, `run rc=0`. (AotProbe builds again now that AspNetCore.Net builds.)

- [ ] **Step 4: Web probe from the packages** — `$W/flow-probe/Probe.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PublishAot>true</PublishAot>
    <TrimmerSingleWarn>false</TrimmerSingleWarn>
    <InvariantGlobalization>true</InvariantGlobalization>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    <NoWarn>$(NoWarn);NU1903</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Xpandables.AspNetCore.Net" Version="10.1.0" />
  </ItemGroup>
</Project>
```

  `NuGet.config` copied from `.superpowers/sdd/2026-09-30-system-data-d4-finalisation/flow-probe/NuGet.config`. `Program.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Routing;

WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5199");
builder.Services.AddXJsonSerializerOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ProbeJsonContext.Default));
builder.Services.AddSingleton<Greeter>();
builder.Services.AddXResultMiddleware().AddXResultProblemDetails().AddXResultEndpointValidator();
builder.Services.AddScoped<IValidator<Order>, OrderValidator>();
builder.Services.AddXMinimalEndpointRoutesGenerated();

WebApplication app = builder.Build();
app.UseXResultMiddleware();
app.UseXServicesGenerated();
app.UseXMinimalEndpointRoutes();
await app.StartAsync();

using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5199") };
HttpResponseMessage hello = await http.GetAsync("/hello/ada");
HttpResponseMessage invalid = await http.PostAsJsonAsync("/orders", new Order(""), ProbeJsonContext.Default.Order);
HttpResponseMessage missing = await http.GetAsync("/missing/42");

string helloBody = await hello.Content.ReadAsStringAsync();
string invalidType = invalid.Content.Headers.ContentType?.MediaType ?? "";
bool ok = hello.StatusCode == HttpStatusCode.OK && helloBody.Contains("ada", StringComparison.Ordinal)
	&& invalid.StatusCode == HttpStatusCode.BadRequest && invalidType == "application/problem+json"
	&& missing.StatusCode == HttpStatusCode.NotFound;
Console.WriteLine($"hello={hello.StatusCode} invalid={invalid.StatusCode}/{invalidType} missing={missing.StatusCode}");
await app.StopAsync();
return ok ? 0 : 1;

public sealed class Greeter { public string Greet(string name) => $"hello {name}"; }

public sealed record Order(string Name) : IRequiresValidation;

public sealed class OrderValidator : Validator<Order>
{
	public override IReadOnlyCollection<ValidationResult> Validate(Order instance) =>
		string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required.", [nameof(Order.Name)])] : [];
}

public sealed class ProbeRoutes(Greeter greeter) : IMinimalEndpointRoute
{
	public void AddRoutes(IEndpointRouteBuilder app)
	{
		app.MapGet("/hello/{name}", (string name) => Result.Success(greeter.Greet(name))).WithXResultSupport();
		app.MapPost("/orders", (Order order) => Result.Created(order)).WithXValidationSupport().WithXResultSupport();
		app.MapGet("/missing/{id}", (int id) => Result.Failure(HttpStatusCode.NotFound)).WithXResultSupport();
	}
}

[JsonSerializable(typeof(Order))]
[JsonSerializable(typeof(string))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;
```

  (`Validator<T>.Validate(T)` returns `IReadOnlyCollection<ValidationResult>` — System.Validations/Validator.cs:55; `Result.Success<TValue>(value)`, `Result.Created<TValue>(value)` and `Result.Failure(status)` — System.Net/Results/ResultMethods.cs.)
  `$W/flow.sh`: the D4 `flow.sh` with `W` set to this workspace, packing `System.AsyncPaged System.Generators System.Net System.Data System.Events System.Handlers System.Validations AspNetCore.Net` (every project AspNetCore.Net references transitively; add any the restore reports missing), checking `grep -i 'Xpandables.Generators' /src/AspNetCore.Net/obj/Release/Xpandables.AspNetCore.Net.10.1.0.nuspec`, publishing and running the probe.
- [ ] **Step 5: Run** — `bash $W/flow.sh` → Expected: `publish rc=0`, no `IL2xxx/IL3xxx` and no `X…`/`HNR` generator warning, `hello=OK invalid=BadRequest/application/problem+json missing=NotFound`, `run rc=0`. A warning from an Xpandables library is a finding: fix it test-first in the owning code and ledger it.
- [ ] **Step 6: Commit** — `git add AotProbe .github && git commit -m "AOT gate: an aspnetcore stage in AotProbe, and CI fails on every trim, AOT and generator warning (A1)" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

### Task 8: Documentation and closing (spec §7)

- [ ] **Step 1** — `AspNetCore.Net/README.md`: `IUseService` / `UseService` run by `UseXServicesGenerated()` (no `IUseServiceExport`, `UseXServiceExports`, `UseXServices(assemblies)`); routes registered by `AddXMinimalEndpointRoutesGenerated()` (constructor injection) and mapped by `UseXMinimalEndpointRoutes()`; `AddXJsonSerializerOptions` adds the library metadata, apps add theirs; `HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork`; `AddXHttpContextPrincipalAccessor()`, `AddXAuthorizationPolicyEvaluator()`; MVC is in Xpandables.AspNetCore.Mvc; failure rendering (problem details, content type, Development-only messages); Native AOT section. `AspNetCore.Mvc/README.md`: what it contains, "not Native AOT compatible (ASP.NET Core MVC is not)", `AddXControllerResultMvcOptions()`.
- [ ] **Step 2** — BREAKING-CHANGES / MIGRATION / CHANGELOG (10.1.0, "Xpandables.AspNetCore.Net, A1" and "Xpandables.AspNetCore.Mvc (new)"): every removed member (`UseXServiceExports*`, `IUseServiceExport`, `UseServiceExport`, `UseXServices(assemblies)`, `AddXMinimalEndpointRoutes(assemblies)`, `IMinimalEndpointRoute.AddServices/UseServices`, `Get…JsonSerializerOptionsOrDefault`), the MVC move (namespaces unchanged, add the package), the new entry points and flags, the behavior changes (failure rendering, validator returns a response, content types, Development-only messages, unit-of-work rollback of a failed `Result`), each with its replacement.
- [ ] **Step 3** — `docs/superpowers/pending-adjustments.md`: remove rows 9, 11, 12, 13, 14, 19, 20, 21, 24, 26, 29 (and any other row this branch fixed). Create `docs/superpowers/backlog/2026-10-01-aspnetcore-net-a2.md` with the spec §7 list plus P4 (`ObjectLevelKey` / member-less validation errors in System.Net).
- [ ] **Step 4** — memory `library-review-program.md`: A1 status line. `bash $W/green.sh` green.
- [ ] **Step 5: Commit** — `git add -A AspNetCore.Net AspNetCore.Mvc BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md docs && git commit -m "Document AspNetCore.Net A1 and Xpandables.AspNetCore.Mvc; A2 backlog" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"`

---

## After the tasks

Final whole-branch review (Opus, read-only: no git stash/checkout/switch/reset/clean/restore/commit/add), with this plan's Review Focus and the ledger's `Ruling:` lines; every finding fixed test-first, minors included; then the finishing menu — the owner chooses the merge.
