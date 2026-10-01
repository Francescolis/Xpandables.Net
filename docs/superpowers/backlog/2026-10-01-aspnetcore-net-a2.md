# AspNetCore.Net (Xpandables.AspNetCore.Net) — A2 backlog

A1 (2026-10-01, spec `docs/superpowers/specs/2026-10-01-aspnetcore-net-a1-design.md`) made Xpandables.AspNetCore.Net
build on the 10.1.0 libraries, flow Xpandables.Generators with no reflection left, ported the archived fixes and moved
MVC to Xpandables.AspNetCore.Mvc. A2 is the owner's second part: the remaining correctness and performance findings, and
AspNetCore.AsyncPaged. Every finding is fixed, minors included.

## Correctness

- An exception handled by `UseExceptionHandler` is answered 500: `ResultProblemDetailsService.IsPopulated` counts
  `Status` as populated, so the result's status never replaces it.
- The documented middleware setup without a header writer or a problem-details service: check every failure path writes
  a complete response (and test it).
- Every `OperationCanceledException` is rethrown by the middleware, including one not caused by the request being
  aborted.
- `EventContextMiddleware` copies an unbounded `X-Correlation-Id` / causation header onto every event; the event tables
  hold 100 characters, so a longer header fails every append (pending-adjustments row, Xpandables.Events E2a): cap or
  reject.
- `Merge` of validation results keeps 400 over a validator's 403/404.
- Non-ASCII header values written by `ResultHeaderWriter`.
- Development detection: the host's `IWebHostEnvironment` versus the environment variable, used in different places.
- `BadHttpRequestException` details are echoed to the client.
- `UseXMinimalEndpointRoutes` disposes its scope after mapping, while routes resolved from it may hold scoped services.
- `EventContextMiddleware` subscribes to `IOptionsMonitor.OnChange` per request.
- Member-less validation errors (P4): a `ValidationResult` without member names is dropped from the problem details.
  Needs System.Net's `ObjectLevelKey` (archive e118430e, not on master); then port the archive test
  `ValidationResultWithoutMembers_IsKeptInTheErrors` and restore the body assertion of
  `Validator_FailureWithoutMemberErrors_StopsTheEndpoint`.
- `exception.ToResult()` uses the System.Net 10.1.0 status mapping (403 for `UnauthorizedAccessException`, 499 for
  cancellation): review the middleware and problem-details expectations and their tests (pending-adjustments row).

## Found by the A1 final review (declined there, ruled for A2)

- OpenAPI: the metadata the Request Delegate Generator infers describes `Result<T>`, while the body is the unwrapped
  `T` (or problem details): describe the unwrapped value and the failure statuses.
- `ResultHeaderWriter` echoes the request `Host` in the `WWW-Authenticate` realm of a 401.
- System.Validations (its own review): `ValidatorFactory.CreateValidator(Type)` scans the resolvers linearly and
  `ValidatorResolver.Resolve` allocates a list per call; the assembly-scanning `AddXValidators` is still the only
  reflection path of the library.

## Performance and duplication

- The exception → `Result` mapping is duplicated between the middleware and the problem-details service, and
  `HttpStatusCodeExtension` allocates per request.

## Tests

- Missing middleware, endpoint filter and validator tests for the paths above.

## AspNetCore.AsyncPaged

- `AsyncPagedResult`: `JsonSerializer.SerializeAsyncPaged` flushes after each `FlushStrategy` batch, so a late failure
  finds `Response.HasStarted` and the client gets a truncated body; review the `catch` block, its comment and the tests
  (pending-adjustments row).
- `AddXAsyncPaged…` doc promises pagination headers that are never written (pending-adjustments row).
- Its own review: AOT by generation, correctness, performance.
