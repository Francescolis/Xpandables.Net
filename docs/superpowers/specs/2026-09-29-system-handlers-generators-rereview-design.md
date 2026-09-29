# System.Handlers (Xpandables.Handlers) re-review — generators — design

## Goal

Align Xpandables.Handlers with the rule applied to Xpandables.Data, Xpandables.Net and Xpandables.AsyncPaged: the
library references and flows Xpandables.Generators, registration is generated at compile time, and no public member
depends on reflection (no assembly scanning, no `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`). Remove the
`DeferredPagedEnumerable<T>` workaround now that `AsyncPagedEnumerable.Create(factory)` shares one factory call across
its views.

## Ground rules

- Version stays `10.1.0`; public API and behavior changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG
  (`### Xpandables.Handlers — generators re-review`) and MIGRATION.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`.
- Generators: gated, value-equatable models, a tracking name per step.

## Survey (2026-09-29)

Mediator dispatch is already AOT-safe: the untyped overloads look up closed resolvers (`RequestResolver<TRequest,
TResponse>` and its stream/paged siblings) by `request.GetType()`; the pipeline caches and `PipelineOrdering` use no
reflection that trimming or Native AOT breaks. Open, per the pending-adjustments row of
`System.Handlers/DependencyInjection/HandlerServiceCollectionExtensions.cs:319-671`:

- `AddXRequestHandlers(params IEnumerable<Assembly>)` and `AddXPipelineBehaviors(params IEnumerable<Assembly>)` scan
  assemblies (`GetTypes`, `MakeGenericType`) and carry `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]`;
- `AddXAuthorizationBehavior()`, `AddXCachingBehavior()` and `AddXExceptionBehavior()` register the built-ins as open
  generics and carry `[RequiresDynamicCode]`;
- `System.Handlers.csproj` does not reference System.Generators: an application must add Xpandables.Generators itself to
  get `AddX{Assembly}Handlers(HandlerBehaviors)`.

`DeferredPagedEnumerable<T>` (134 lines) duplicates `AsyncPagedFactoryEnumerable<T>`; its callers are
`StreamPagedPipelineCache<TRequest, TResponse>.ComposeAfterPreBehaviors` and `PagedAuthorizationBehavior<TRequest,
TResponse>.HandleAsync` (policy check). No project outside System.Handlers calls the members removed below.

## Decisions (owner, 2026-09-29)

| # | Question | Decision |
|---|---|---|
| H1 | Replace `DeferredPagedEnumerable<T>` by `AsyncPagedEnumerable.Create(factory)`, accepting that a failed composition is not cached (the next use re-runs the pre-behaviors or the policy check)? | Yes: delete the class |
| H2 | Scanning and open-generic built-ins (owner rule 2026-09-28, pending-adjustments) | Remove them; the closed overloads and the generated registration remain |

## Section 1 — Generator flow, reflection removal, paged defer

- **Flow.** `System.Handlers.csproj` references `..\System.Generators\System.Generators.csproj` with
  `OutputItemType="Analyzer" Private="false" PrivateAssets="none"` (as System.Net and System.Data; the output assembly
  stays referenced so that pack writes the dependency). The Xpandables.Handlers nuspec lists `Xpandables.Generators`
  `10.1.0`.
- **Self-gate.** `HandlerSourceGenerator`'s parser returns no model when `System.Handlers.IRequestHandler`1` is declared
  by the compilation being built (its containing assembly is the compilation's own). System.Handlers' own build then
  emits no registration class and reports no XHG diagnostic (its open built-in behaviors would otherwise raise XHG002, an
  error under `TreatWarningsAsErrors`). Every other generator that now runs in System.Handlers is gated on an attribute
  or on an executable output; System.Handlers must build with 0 warnings.
- **Removed** (public, breaking):
  - `HandlerServiceCollectionExtensions.AddXRequestHandlers(IServiceCollection, params IEnumerable<Assembly>)`;
  - `HandlerServiceCollectionExtensions.AddXPipelineBehaviors(IServiceCollection, params IEnumerable<Assembly>)`;
  - `HandlerServiceCollectionExtensions.AddXAuthorizationBehavior(IServiceCollection)`;
  - `HandlerServiceCollectionExtensions.AddXCachingBehavior(IServiceCollection)`;
  - `HandlerServiceCollectionExtensions.AddXExceptionBehavior(IServiceCollection)`;
  - with the private scanning helpers (`Scan`, `ScanRule`, the per-type registration) and `OpenBuiltInMessage`.
  Kept: the closed built-in overloads (`AddXExceptionBehavior<TRequest>()`, `AddXExceptionBehavior<TRequest,
  TResponse>()`, `AddXStreamExceptionBehavior<,>()`, `AddXStreamPagedExceptionBehavior<,>()` and the authorization and
  caching equivalents), the explicit `AddXRequestHandler<…>`/`AddXPipelineBehavior<…>` family, and the generated
  `AddX{Assembly}Handlers(HandlerBehaviors)`. Xpandables.Handlers has no member with `[RequiresUnreferencedCode]` or
  `[RequiresDynamicCode]` afterwards.
- **Paged defer.** `DeferredPagedEnumerable<T>` is deleted. Its two callers return
  `AsyncPagedEnumerable.Create(async _ => { …; return compose(); }, PaginationStrategy.None)`: the body is unchanged (it
  keeps using the request's captured token), and `PaginationStrategy.None` keeps what an enumerator reports before the
  pipeline exists. A successful composition runs once and is shared by every `WithStrategy` view; a composition that
  throws is not cached, so the next pagination request or enumeration runs the pre-behaviors (or the policy check)
  again (H1).

## Section 2 — Tests, docs

- Tests (each change RED first):
  - generator: `ContractsAssembly_GetsNothing` — a compilation declaring the `System.Handlers` contracts and an open
    behavior gets no output and no diagnostic;
  - `Parity_ScanningAndGeneratedRegistration_RegisterTheSameServices` compares the generator with scanning, which no
    longer exists: it becomes a test of the generated registration of `EveryShape` plus the open `Logging<,>` behavior
    against an explicit expected set of closed registrations;
  - the System.Handlers public-API snapshot changes by exactly the five removed methods;
  - tests of the removed methods are deleted (`ServiceCollectionExtensionsTests` null-guard/registration/chaining cases
    of the five, the scanning cases of `RegistrationTests`); tests that used the open built-ins only to build a pipeline
    (`PipelineIntegrationTests`, `PipelineOrderingTests`, `HandlerOptionsRegistrationTests`, `RegistrationTests`) switch
    to the closed overloads or to the generated registration and keep their scenarios;
  - paged defer: the existing paged pre-behavior and paged policy tests stay green; new: a pre-behavior that throws runs
    again on the second use of the result; two `WithStrategy` views of one result run the pre-behaviors once.
- Flow check: packing Xpandables.Handlers writes `<dependency id="Xpandables.Generators" version="10.1.0" … />`.
- Docs: System.Handlers README (the scanning and open-generic section becomes the generated registration, which now
  comes with the package, and the closed overloads); System.Generators README (the scanning comment at line 49 goes);
  BREAKING-CHANGES (the five removed methods; a failed paged composition re-runs its pre-behaviors); MIGRATION (scanning
  and open-generic calls, before/after); CHANGELOG; the pending-adjustments row is marked fixed.

## Verification

System.Generators and System.Handlers build with 0 warnings; System.Generators.Tests, System.Handlers.Tests and
System.AsyncPaged.Tests pass (Docker); System.Data, System.Net and System.Events build as before and AspNetCore.* fail
only on their already-recorded pending-adjustments rows; the nuspec carries the Xpandables.Generators dependency; one
final review on the most capable model.

## Out of scope

- Mediator dispatch, the pipeline caches and `PipelineOrdering` (already AOT-safe; no measured performance issue).
- The AspNetCore.Net and AotProbe pending-adjustments rows (other projects).
- System.Events (next re-review).
