# System.Rests R1 — build on 10.1.0, AOT by generation (design)

Date: 2026-09-30. Branch: `review/system-rests-r1`. Owner decisions taken while brainstorming are marked **(owner)**.

## Goal

Xpandables.Rests builds on the 10.1.0 libraries, flows Xpandables.Generators, and has no reflection left: request
metadata and stream deserializers are generated. The review is cut in two **(owner)**: R1 (this spec) is the build,
the pending rows and generation; R2 is read-only review passes over correctness, performance and duplication, then
their fixes, recorded in a backlog file at the end of R1.

## Constraints

- Native AOT by source generation; no reflection fallback; no `[Obsolete]`; no `UnconditionalSuppressMessage`.
- Breaking changes are free (10.1.0 unreleased) and documented (BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md).
- Tests run in the .NET SDK container; the build stays at 0 warnings.
- Every final-review finding is fixed, minors included (owner rule).

## 1. Build on 10.1.0 and the pending rows

- Version 10.0.15 → 10.1.0; Xpandables.Rests references and flows Xpandables.Generators as Xpandables.Events does
  (package dependency written, analyzer flows).
- `System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs:103`: `ElementCollection.Empty` → `[]`.
- `System.Rests/RestSettings.cs:225`: the `System.MimeTypes` remark → `System.Net.Mime.MediaTypeNames`.
- `RestClient` **(owner)**: the caller's cancellation (its own token) rethrows `OperationCanceledException`; a timeout
  still returns a 408 `RestResponse`; any other failure returns a failed `RestResponse` with `GetHttpStatusCode()`
  (`IOException` 500, `HttpRequestException` its own status code). Tests expecting the old codes are updated.
- System.Rests.Tests get a first green run on master before anything else changes.

## 2. Generation replaces reflection

- `RestRequestGenerator` (System.Generators) finds every non-abstract class or record implementing `IRestRequest`:
  - its `[Rest…]` attribute, on the type or a base type (as `GetCustomAttribute(inherit: true)`), is emitted as the same
    constructor call with the same arguments and named properties
    (`new RestGetAttribute("/users/{id}") { IsSecured = true }`); a request implementing `IRestAttributeBuilder` gets
    none (it keeps building its own at run time);
  - `IRestRequestStream<T>` / `IRestRequestStreamPaged<T>` emit the closed factory
    `sp => sp.GetService<IRestStreamDeserializer<T>>() ?? new DefaultRestStreamDeserializer<T>()` (paged alike), so a
    per-type override in DI wins and nothing is generic at run time;
  - a module initializer registers them in a new public registry, `RestRequests`, keyed by request type.
- **(owner) Automatic registry**: `RestRequests` runs a request type's module constructor once when it is first looked
  up (the `DataRecords`/`DataValues` probe), so requests of referenced assemblies need no call.
  `RestAttributeProvider` reads it instead of `GetCustomAttribute`; the deserializer factories find the closed factory
  of a result type through it. A request with neither a generated attribute nor `IRestAttributeBuilder` throws the
  same `InvalidOperationException` as today.
- Removed: the two scanning `AddXRestStreamDeserializers` overloads (`RequiresUnreferencedCode`/`RequiresDynamicCode`),
  the `IRestStreamDeserializerResolver` / `RestStreamDeserializerResolver<T>` (and paged) machinery with its
  open-generic DI registrations, and the reflection in `RestAttributeProvider`. The services that remain are
  registered by the regular `AddXRest…` methods.
- Diagnostics, reported at the type: XRR001 — the attribute cannot be rebuilt (inaccessible attribute type or a
  non-constant argument); XRR002 — the request type is not accessible to generated code. Such a request fails at run
  time with today's message.
- A guard test scans the Xpandables.Rests sources for `GetCustomAttribute`, `MakeGenericType`, `GetTypes()`,
  `GetInterfaces()`, `Assembly.GetCallingAssembly` and `[Obsolete`.

## 3. Verification and closing

- Generator tests: every method attribute with its argument and named properties; an inherited attribute; an
  `IRestAttributeBuilder` request (no attribute emitted); stream and paged factories; XRR001, XRR002; a request of a
  referenced assembly; the output compiles.
- Library tests: the existing suite adjusted; a request resolved through the registry without a scanning call; stream
  and paged responses through the generated factories; a per-type DI override wins; caller cancellation rethrows,
  timeout stays 408; the guard.
- AOT: a Native AOT publish of a small consumer (a request against a local `HttpMessageHandler` stub, a streamed
  response) with 0 IL warnings, and it runs.
- Green: Generators, Rests (0 build warnings), and the libraries it depends on.
- One final Opus review (read-only); every finding fixed test-first.
- BREAKING-CHANGES, MIGRATION, CHANGELOG, the Rests README; the three pending rows closed; the R2 backlog file; memory;
  the merge menu.

## Out of scope (R2)

Correctness, performance and duplication findings of the read-only review passes.
