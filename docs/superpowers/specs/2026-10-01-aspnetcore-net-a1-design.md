# AspNetCore.Net A1 — build on 10.1.0, AOT by generation, archived work (design)

Date: 2026-10-01. Branch: `review/aspnetcore-net-a1`. Owner decisions taken while brainstorming are marked **(owner)**.

## Goal

Xpandables.AspNetCore.Net builds on the 10.1.0 libraries, flows Xpandables.Generators, and is Native AOT compliant by
source generation: no reflection, no `RequiresUnreferencedCode` / `RequiresDynamicCode` / `RequiresAssemblyFiles`, no
reflection fallback or feature switch, no `[Obsolete]`. The archived work of `archive/10.1.0-wip` on this library is
ported, adapted to master. The review is cut in two **(owner)**: A1 (this spec) is the build, AOT by generation, the
archive, the MVC split and the AOT gate; A2 is the remaining correctness/performance pass and AspNetCore.AsyncPaged,
recorded in a backlog file at the end of A1.

## Constraints

- Native AOT by source generation; no reflection fallback; no feature switches; no `[Obsolete]`; no
  `UnconditionalSuppressMessage`; no `Justification = "<Pending>"`.
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Changes outside AspNetCore.Net are allowed where the design needs them: System.Generators (§3, §4), System.Handlers
  (`HandlerBehaviors`, §4), AotProbe and CI (§6), the new MVC projects (§2).
- Tests run in the .NET SDK container; every library builds at 0 warnings.
- Every final-review finding is fixed, minors included.

## 1. Build on 10.1.0

- Version 10.0.15 → 10.1.0. AspNetCore.Net references and flows Xpandables.Generators as Xpandables.Net does (analyzer
  reference, package dependency written).
- Removed (they do not compile or need reflection):
  - `UseXServiceExports()`, `UseXServiceExports(Action<ExportOptions>)`, `UseXServiceExportsAsync(CancellationToken)`,
    `UseXServiceExportsAsync(Action<ExportOptions>, CancellationToken)`, `IUseServiceExport`, `UseServiceExport` (MEF);
  - `UseXServices(params IEnumerable<Assembly>)` (assembly scanning) — replaced by the generated
    `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()` (Xpandables.Generators), which run the `IUseService`
    implementations in ascending `Order`;
  - `GetJsonSerializerOptionsOrDefault` and `GetMvcJsonSerializerOptionsOrDefault` (`JsonSerializerOptions.Default`).
- JSON metadata: `AddXJsonSerializerOptions` inserts `ResultJsonContext.Default`, `ElementCollectionContext.Default` and
  `ElementEntryContext.Default` in the HTTP JSON options' resolver chain and registers `IJsonSerializerContext` as a
  `DefaultJsonSerializerContext` over those options. The application adds its own context for its payload types (the
  README says so). The stale `PrimitiveJsonContext` doc mention goes.
- The AspNetCore.Net.Tests doubles `TestTransaction` implement `IDataTransaction.OnCommitted` (pending row 29).
- No `Requires*` attribute is left in AspNetCore.Net; with them gone, any remaining reflection fails the build.

## 2. MVC moves to its own package **(owner)**

ASP.NET Core MVC is not supported with Native AOT.

- New projects `AspNetCore.Mvc` (package `Xpandables.AspNetCore.Mvc`, namespace kept) and `AspNetCore.Mvc.Tests`,
  excluded from `IsAotCompatible` like System.EntityFramework, referencing AspNetCore.Net.
- Moved there: `Mvc/ControllerResultMvcOptions`, `Mvc/Filters/*`, `AddXControllerResultMvcOptions`,
  `ResultExtensions.ToActionResult`, the `ModelStateDictionary` helpers (`ToResult`, `ToModelStateDictionary`),
  `GetMvcJsonSerializerOptions`, and their tests.
- Archive fixes ported there (130574d2): `ControllerResultMvcOptions` no longer forces `EnableEndpointRouting = false`;
  `ControllerResultFilter` writes a failure as an `ObjectResult(ProblemDetails)` with its status
  (`application/problem+json`), a success without a value as a `StatusCodeResult` (no body in a 204), and no longer
  caches a header writer per instance.
- AspNetCore.Net keeps no reference to MVC types.

## 3. Generated endpoint route registration **(owner)**

- `IMinimalEndpointRoute` keeps `AddRoutes(WebApplication)` only; `AddServices(...)` and `UseServices(...)` (never
  called) are removed, and `MinimalEndpointRoute` follows. A route that needs services also implements `IAddService` /
  `IUseService`, run by the generated `AddXServicesGenerated` / `UseXServicesGenerated`.
- `ServiceRegistrationGenerator` gets a third contract family, `Microsoft.AspNetCore.Routing.IMinimalEndpointRoute`
  (matched by metadata name). In an executable it emits

  ```csharp
  public static IServiceCollection AddXMinimalEndpointRoutesGenerated(this IServiceCollection services)
  {
      services.AddTransient<global::Microsoft.AspNetCore.Routing.IMinimalEndpointRoute, global::App.OrdersRoute>();
      ...
      return services;
  }
  ```

  with the family's existing rules: discovery in the compilation and in referenced Xpandables assemblies, abstract,
  generic and file-local types excluded (with the existing diagnostics), deterministic ordinal order, entry point in
  executables only. Constructor injection works (generic `AddTransient<TService, TImpl>`).
- `AddXMinimalEndpointRoutes(params Assembly[])` (scanning) is removed. `UseXMinimalEndpointRoutes(app)` stays the
  mapping step.

## 4. Behaviors registered by generation **(owner)**

- `HandlerBehaviors` gains `Validation = 8` and `DataUnitOfWork = 16`.
- `HandlerSourceGenerator` emits, in `AddX{Assembly}Handlers(services, behaviors)`, closed registrations of
  `System.Handlers.ValidationBehavior<TRequest, TResponse>` for each request implementing
  `System.ComponentModel.DataAnnotations.IRequiresValidation` and of
  `System.Handlers.DataUnitOfWorkBehavior<TRequest, TResponse>` for each request implementing
  `System.Data.IRequiresDataUnitOfWork`,
  when the flag is set — matched by metadata name, and only when the behavior type exists in the compilation (the
  application references AspNetCore.Net). Requests whose shape the behavior's constraints exclude (stream requests) are
  skipped, as for Authorization and Caching.
- No open-generic registration of these behaviors exists or is added (pending row 21).

## 5. Archived work ported (130574d2, 7d6c8d9d, 23d170e9 justifications)

- `ResultFailureWriter` and `ResultFailureHttpResult` (new): one path writes a failure — the registered
  `IResultHeaderWriter` or a default `ResultHeaderWriter`, then `IProblemDetailsService.TryWriteAsync`, then
  `TypedResults.Problem` as JSON when no writer accepts the request. `ResultEndpointFilter` uses it; the header writer is
  optional and runs on success only.
- `ResultEndpointValidator`: a failure without member errors stops the endpoint; a `ResultException`'s status is kept;
  it returns a `ResultFailureHttpResult` (the outcome no longer depends on filter order); an `IRequiresValidation`
  argument without a validator throws `InvalidOperationException` naming an explicit `IValidator<T>` registration (not
  the scanning `AddXValidators`).
- `ResultExtensions.ToProblemDetails` builds `HttpValidationProblemDetails` from the result's errors (no
  `ModelStateDictionary`); `ResultProblemDetailsService.IsPopulated` tests `HttpValidationProblemDetails`: a 4xx can be
  written under AOT.
- `HttpContextExtensions.GetContentType` returns the content type the endpoint declares for the current status, or
  null; `GetEncoding` tolerates null. `ResultHeaderWriter` sets a content type only for a success with a value, and only
  as declared.
- `ResultMiddleware` writes through `ResultFailureWriter`; the exception message reaches the problem title only when
  `IWebHostEnvironment.IsDevelopment()`.
- `DataUnitOfWorkBehavior`: a failed `Result` is not committed (the transaction is disposed, which rolls it back);
  the explicit rollback after a failed commit goes, so the commit exception is never replaced (pending rows 24, 26).
  The archive's "skip when a transaction is active" is not ported: System.Data joins nested transactions and a
  participant's rollback vetoes the outer commit.
- `HttpContextPrincipalAccessor` (`IPipelinePrincipalAccessor` over `IHttpContextAccessor`) and
  `AuthorizationServicePolicyEvaluator` (`IPipelinePolicyEvaluator.EvaluateAsync` over `IAuthorizationService`), with
  `AddXHttpContextPrincipalAccessor()` and `AddXAuthorizationPolicyEvaluator()` (TryAdd) (pending rows 19, 20).
- DI defaults: `AddXResultHeaderWriter()` and `AddXResultEndpointValidator()` use TryAdd; their generic overloads
  `Replace`. The validator factory keeps master's singleton lifetime.
- `ResultEndpointFilter`: the CA1873 suppression gets its archived justification, and the failure log message is built
  only when the log level is enabled.
- The archive's AspNetCore tests are ported, adapted to master (`OnCommitted`, `EvaluateAsync`, closed and generated
  registrations, `UnauthorizedAccessException` for 403).
- Not ported: `ReflectionFallback` and its props (feature switch), the archive's `Activator.CreateInstance` route
  registration, its open-generic behavior registrations.

## 6. AOT gate

- AotProbe gains an `aspnetcore` stage: `WebApplication.CreateSlimBuilder`, the Request Delegate Generator enabled, a
  route registered by `AddXMinimalEndpointRoutesGenerated`, `UseXServicesGenerated`, one endpoint with
  `WithXResultSupport` and `WithXValidationSupport`, invoked in process for a success, a validation failure (400
  problem details) and a 404.
- A package probe (`flow.sh`) publishes it Native AOT from the packed libraries: 0 IL2xxx/IL3xxx, run succeeds.
- CI (`.github/workflows/CI.yml`): the AOT gate fails on every IL2xxx/IL3xxx warning (today five codes).

## 7. Documentation and closing

- AspNetCore.Net README (the generated entry points, JSON metadata, behaviors flags, MVC package) and a README for
  Xpandables.AspNetCore.Mvc.
- BREAKING-CHANGES, MIGRATION, CHANGELOG.
- `docs/superpowers/pending-adjustments.md`: rows 11-14, 19-21, 24, 26, 29 closed.
- Backlog `docs/superpowers/backlog/2026-10-01-aspnetcore-net-a2.md` with the remaining findings: exceptions mapped to
  500 under `UseExceptionHandler` (`IsPopulated` counts `Status`); the documented middleware setup without header writer
  or problem-details service; every `OperationCanceledException` rethrown; unbounded correlation/causation headers
  (row 27); `Merge` keeping 400 over a validator's 403/404; non-ASCII header values; duplicated exception→Result
  mapping and per-request `HttpStatusCodeExtension` allocations; host versus environment-variable development detection;
  `BadHttpRequestException` details echoed; `UseXMinimalEndpointRoutes` disposing its scope after mapping;
  `EventContextMiddleware` subscribing `OnChange` per request; missing middleware/filter/validator tests; rows 9, 10,
  15, 17, 27; AspNetCore.AsyncPaged.
- Memory updated; final whole-branch review (Opus, read-only); every finding fixed; the owner chooses the merge.

## Out of scope

- System.Validations (its scanning `AddXValidators`, archive 808dba44): its own review.
- A2 items listed above.
