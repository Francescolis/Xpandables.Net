# AspNetCore.Net A2 and AspNetCore.AsyncPaged — design

Second part of the Xpandables.AspNetCore.Net review. A1 (`2026-10-01-aspnetcore-net-a1-design.md`) is merged.
A2 fixes every finding in `docs/superpowers/backlog/2026-10-01-aspnetcore-net-a2.md` and the AspNetCore.Net and
AspNetCore.AsyncPaged rows of `docs/superpowers/pending-adjustments.md`. It also reviews Xpandables.AspNetCore.AsyncPaged.
Every finding is fixed, including minors. Breaking changes are free and are documented in BREAKING-CHANGES, MIGRATION
and CHANGELOG. No `[Obsolete]`. The AotProbe Data and handler-behavior rows stay for roadmap step 6.

## Owner rulings (2026-10-02)

- A 401's `WWW-Authenticate` is the authentication handler's job: `ResultHeaderWriter` stops writing one.
- Development detection is explicit. `Exception.ToResult` in System.Net no longer reads environment variables.
  AspNetCore.Net asks the host (`IWebHostEnvironment`) through one helper.
- A correlation or causation header that the event tables cannot hold is rejected, not truncated.
- An `OperationCanceledException` that does not come from the request being aborted becomes 504 when it wraps a
  `TimeoutException`, and 500 otherwise. A request the client aborted is still rethrown, with nothing written.

## Changes

### 1. One exception → `Result` mapping (AspNetCore.Net)

A new internal static class, `HttpResultContext` in `Http/HttpResultContext.cs` (`HttpResults` would clash with the framework's `Microsoft.AspNetCore.Http.HttpResults` namespace), holds what the middleware and the problem-details
service share:

- `bool IsDevelopment(HttpContext)`: `RequestServices.GetService<IWebHostEnvironment>()?.IsDevelopment() ?? false`.
- `IHttpStatusCodeExtension StatusCodeExtension(HttpContext)`: the registered extension, or one static shared
  `HttpStatusCodeExtension`. Nothing is allocated per request.
- `Result ToResult(Exception, HttpContext)`:
  - A `TargetInvocationException` is unwrapped.
  - A `BadHttpRequestException` goes through `ToResult(context)`.
  - A `ResultException` gives its `Result`, unchanged.
  - Any other exception uses `exception.ToResult(status, isDevelopment ? exception.Message : null)`. The status is
    `GetHttpStatusCode()`, except that 499 (an `OperationCanceledException` the request did not cause) becomes 500.

`ResultMiddleware`, `ResultProblemDetailsService`, `ResultExtensions.ToResult(BadHttpRequestException, …)` and
`ToProblemDetails` all use it. `ToProblemDetails` no longer calls `GetRequiredService<IWebHostEnvironment>()`, which
threw when no host environment was registered.

### 2. System.Net `Exception.ToResult` (Xpandables.Net)

The static `s_isDevelopment` and `IsDevelopmentEnvironment` are removed. The title is now `reason ?? statusCode.Title`,
so an exception message reaches a result only when the caller passes it. The `Try` helpers therefore never put
`exception.Message` in a title. The exception itself stays on the result (`WithException`). The test for
`IsDevelopmentEnvironment` is removed, and a test pins the new title rule. This is a breaking change.

### 3. `ResultProblemDetailsService`

`IsPopulated` no longer counts `Status`. ASP.NET Core's exception handler supplies `Status = 500` with the exception,
and that used to be kept. Now, an exception with a bare problem details is mapped through `HttpResultContext.ToResult`. That
gives 404 for `KeyNotFoundException`, 403 for `UnauthorizedAccessException` and the `ResultException`'s own result.
`TargetInvocationException` and `BadHttpRequestException` are handled the same way as in the middleware.

### 4. `ResultMiddleware` and `ResultEndpointFilter`

`IProblemDetailsService` becomes an optional constructor parameter (`= null`) in both, so a host without
`AddXResultProblemDetails` can still resolve them. `ResultFailureWriter` already falls back to JSON problem details.

The middleware rethrows `OperationCanceledException` only `when (context.RequestAborted.IsCancellationRequested)`.
Any other cancellation is answered (see ruling 4).

### 5. Endpoint validation status (`ResultEndpointValidator.Combine`)

`Result.Merge` keeps the status of the first result; that general API does not change. When the validator merges
several failures, a status other than 400 now wins over 400. Between two statuses that are both not 400, the first
wins. A validator's 403 or 404 is therefore no longer hidden by an earlier attribute 400.

### 6. Member-less validation errors (System.Net)

Port archive e118430e. `ValidationResultExtensions.ObjectLevelKey = "$"` is added, along with the `ToEntries` helper.
A `ValidationResult` that names no member is kept under `$`. Restore the body assertion in
`Validator_FailureWithoutMemberErrors_StopsTheEndpoint`, and port `ValidationResultWithoutMembers_IsKeptInTheErrors`.

### 7. `ResultHeaderWriter`

- **Header values:** a value is written only if every character is `\t` or `' '..'~'`. Other values are dropped, the
  same way CR/LF are dropped today. Kestrel threw on non-ASCII values, which turned a handled result into a 500.
- **`Location`:**
  - An absolute URI is written as `AbsoluteUri`, with the host in its IDN form.
  - A relative URI has its non-ASCII and control characters percent-encoded as UTF-8.
  - `Uri.ToString()` was unescaped, and that is no longer used.
- **401:** the `WWW-Authenticate` block is removed (ruling 1). The `IAuthenticationSchemeProvider` lookup goes with it.

### 8. `BadHttpRequestException`

When the parameter name is parsed, the error message under that key is the framework message only in development.
Outside development it is the status's generic detail. The fallback branch already does this.

### 9. `EventContextMiddleware`

- The middleware keeps the `IOptionsMonitor` and reads `CurrentValue` on each request. It no longer subscribes with
  `OnChange` in the constructor; it is registered transient, so that subscription happened on every request. It no
  longer derives from `Disposable`. This is a breaking change.
- A header value, or the `Activity.Id` fallback, is used only if it is 1 to 100 characters long and every character
  is in `'!'..'~'`. 100 is the width of the `CorrelationId`/`CausationId` columns (Xpandables.Events E2a). Otherwise
  the correlation falls back to the activity id (when that is valid) and the causation is null. The same constant
  guards the response header echo.

### 10. OpenAPI metadata

`WithXResultSupport` also adds a `Finally` convention. It replaces each `IProducesResponseTypeMetadata` whose type is
`Result<T>` with the same status and content types for `T`. A `Result` (no value) gets the same status with no type.
The type is read with `IsGenericType`/`GetGenericTypeDefinition`/`GetGenericArguments`, which is AOT-safe. Failure
statuses depend on the endpoint, so the existing `Produces400BadRequest`… helpers declare them. The README says so.

### 11. `UseXMinimalEndpointRoutes`

There is no code change. The XML docs and the README state that routes are resolved in a scope that is disposed after
mapping. A handler must resolve its scoped services per request (as parameters), never capture them from the route's
constructor.

### 12. Documentation and tests

- The README's 499 claim is corrected. The middleware and problem-details tests cover 403, 404, 504, 500 for a
  non-request cancellation, and the rethrow for an aborted request. They also cover a host without
  `IWebHostEnvironment` and a host without `IProblemDetailsService`.

### 13. AspNetCore.AsyncPaged

- **Failed serialization in `AsyncPagedResult.ExecuteAsync`:**
  - An exception is handled unless `RequestAborted` is cancelled. This includes a non-request
    `OperationCanceledException`.
  - Before the response starts, the response is cleared and set to 500, then the exception is rethrown so the
    middleware writes the problem.
  - After the response has started, `httpContext.Abort()` is called and the exception is rethrown. The client sees a
    broken connection rather than a body that looks complete but is truncated. The comment states this.
- **Docs:**
  - `AsyncPagedExtensions.ToResult` no longer says the context is optional.
  - `WithXAsyncPagedSupport` no longer promises pagination headers. The pagination is in the JSON body.
- **Version:** bumped to 10.1.0 (Version, AssemblyVersion, FileVersion, PackageVersion).
- **README:** the samples are corrected so that `ToResult` takes an `IJsonSerializerContext`, not a `JsonTypeInfo`.
  The `WithXAsyncPagedSupport(builder => …)` overload, which does not exist, is removed.
- **AOT:** AotProbe.Web maps an `IAsyncPagedEnumerable<T>` endpoint with `WithXAsyncPagedSupport<T>()` and checks
  the streamed body. The publish produces 0 IL warnings.
- **Tests:**
  - Status 500 when a failure happens before the first flush.
  - The connection is aborted when a failure happens after the first flush.
  - The rethrow when the request is aborted.

### 14. Pending rows

Remove the AspNetCore.Net and AspNetCore.AsyncPaged rows from `pending-adjustments.md`, and delete the A2 backlog file.
The AotProbe rows stay.

## Verification

- Docker `green.sh` with System.Net, AspNetCore.Net, AspNetCore.AsyncPaged and AspNetCore.Mvc (and their tests): 0
  warnings, all tests pass.
- `aotprobe.sh AotProbe.Web`: 0 IL warnings, and all checks pass.
- One final Opus review of the whole branch, read-only. Every finding is fixed.
