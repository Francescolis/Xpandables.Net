# AspNetCore.Net and AspNetCore.Mvc: performance against ASP.NET Core alone, findings and resolution plan

Measured with `AspNetCore.Benchmarks` (BenchmarkDotNet 0.15.8, .NET 10, Docker linux-x64, one launch). Each side is its
own web application, built with `WebApplication.CreateSlimBuilder` (production environment, no logging provider), and
each request runs through the application's real pipeline (routing, middleware, endpoint filters, MVC filters, model
binding and validation, serialization) with an in-memory `HttpContext` and a request scope, as the server would: the
network and the server are out of the measurement, what remains is the application side.

- **Native minimal API**: `TypedResults.Ok/Created/Problem`, ASP.NET Core's own validation (`AddValidation()`, the
  source-generated validation of the DataAnnotations rules), `AddProblemDetails()` and `UseExceptionHandler()`.
- **AspNetCore.Net**: the same endpoints returning `Result`, registered as its README shows (`AddXJsonSerializerOptions`,
  `AddXResultMiddleware`, `AddXResultProblemDetails`, `AddXResultEndpointValidator`, the generated validators,
  `UseXResultMiddleware`, `WithXValidationSupport`, `WithXResultSupport`), and a third application adding the event-context
  middleware.
- **Native MVC**: an `[ApiController]` returning `ActionResult<T>`, `Created`, `Problem`, with `[ApiController]`'s own
  invalid-model answer. **AspNetCore.Mvc**: the same controller returning `Result`, with `AddXControllerResultMvcOptions()`.

The setup sends every request once to both sides and checks the status, content type and location, and the body of every
success (byte for byte); a failure's body is problem details on both sides, filled differently (see F8).
Reports: `.superpowers/sdd/aspnetcore-benchmarks/baseline-*.md`, `anatomy-AnatomyBenchmarks.md`.

## Measurements

### Minimal API (`MinimalApiBenchmarks`)

| Process | ASP.NET Core | AspNetCore.Net | Ratio |
|---|---|---|---|
| GET a value | 1.30 µs, 2.44 KB | 1.75 µs, 2.98 KB | 1.34x |
| GET a value, event-context middleware | | 1.87 µs, 3.17 KB | 1.44x |
| POST a valid body (validated), 201 with its location | 3.56 µs, 4.64 KB | 3.94 µs, 5.32 KB | 1.11x |
| POST an invalid body, 400 | 4.72 µs, 6.32 KB | 6.27 µs, 8.99 KB | 1.33x |
| A failure, 404 problem details | 1.76 µs, 3.15 KB | 2.62 µs, 4.41 KB | 1.49x |
| An unhandled exception, 500 problem details | 5.35 µs, 4.00 KB | 10.27 µs, 7.36 KB | 1.92x |

### MVC (`MvcBenchmarks`)

| Process | MVC | AspNetCore.Mvc | Ratio |
|---|---|---|---|
| GET a value | 3.87 µs, 5.44 KB | 4.14 µs, 6.23 KB | 1.07x |
| POST a valid body, 201 with its location | 6.77 µs, 8.74 KB | 7.04 µs, 9.58 KB | 1.04x |
| POST an invalid body, 400 (`[ApiController]`) | 8.82 µs, 11.09 KB | 10.44 µs, 14.72 KB | 1.18x |
| A failure, 404 problem details | 3.68 µs, 4.60 KB | 4.72 µs, 6.52 KB | 1.28x |

### Anatomy (`AnatomyBenchmarks`, each step alone)

| Step | Library | By hand |
|---|---|---|
| The header writer of a success (`Result.Success(value)` included, 88 B) | 94 ns, 360 B | the status alone: 3 ns |
| The problem details of a 404 | 131 ns, 472 B | 16 ns, 144 B |
| The problem details of an invalid body (two errors) | 308 ns, 1,048 B | 96 ns, 648 B |
| MVC's model state as a `Result` (two errors) | 458 ns, 1,872 B | |
| An exception as a `Result` | 155 ns, 872 B | |
| The endpoint validator on a valid argument | 242 ns, 792 B | the validator alone: 164 ns, 488 B |

## Findings

| # | Process | Finding | Measured cost |
|---|---|---|---|
| F1 | Every result | `ResultHeaderWriter` reads `result.Headers` to write the result's headers, which creates the collection the result creates when first used (System.Net, 4 objects), on every result, empty on almost all (ResultHeaderWriter.cs:43, 167-174); `ResultEndpointFilter` awaits the endpoint in an async method even when it completes synchronously, the usual case (ResultEndpointFilter.cs:48) | part of 94 ns and 270 B per result, and the filter's state machine |
| F2 | Every result | The default `IResultHeaderWriter` is registered scoped (`AddXResultHeaderWriter`, ServiceCollectionExtensions.cs): a new stateless writer per request, and the request scope's bookkeeping, to write headers | an instance and a scope entry per request |
| F3 | Exceptions | An exception thrown by a result endpoint is rethrown by `ResultEndpointFilter`'s async frame before it reaches `ResultMiddleware`: a rethrow captures and appends a stack trace; `Exception.ToResult` (System.Net) allocates a list, a stack and a set to look for JSON errors in the messages (ExceptionExtensions.cs:70-75) | 4.9 µs and 3.4 KB above `UseExceptionHandler()` |
| F4 | Every failure | `ToProblemDetails` resolves the host environment and the status texts from the request services on each call, twice per failure (`ResultFailureWriter` then `ResultProblemDetailsService`); copies the result's extensions into a new dictionary even when there are none (replacing the one `ProblemDetails` already holds); formats `https://httpstatuses.io/{status}` per failure; builds the errors with LINQ and a new array per key (ResultExtensions.cs:93-110, 135-170); `ResultFailureWriter` resolves the header writer a second time | 404: 131 ns and 472 B against 16 ns and 144 B |
| F5 | Validation | `ResultEndpointValidator` allocates two lists per request (the arguments to validate, then their validators) and resolves itself and the validator provider (scoped) per request (ResultEndpointValidator.cs:36-60, 178-218) | 78 ns and 304 B above the validator |
| F6 | Event context | `EventContextMiddleware` is registered transient: built and released per request by the middleware factory, its two dependencies being singletons (ServiceCollectionExtensions.cs, `AddXEventContextMiddleware`) | 0.13 µs and 0.19 KB per request |
| F7 | MVC failures | `ControllerResultFilter` builds the problem details through AspNetCore.Net (an `HttpValidationProblemDetails` with its errors), then copies them into MVC's `ValidationProblemDetails` (a second object, a second errors dictionary, the extensions copied) (ControllerResultFilter.cs:80-100); `ModelState.ToResult` collects the errors into a dictionary of lists, then a LINQ projection, then arrays, then the result's collection (MvcResultExtensions.cs:40-70) | invalid body: 1.6 µs and 3.6 KB above MVC; 404: 1.0 µs and 1.9 KB |
| F8 | Problem details (correctness) | A failure of any 4xx is written as validation problem details (`HttpValidationProblemDetails`), so a 404 without errors carries `"errors":{}` and the detail "Please refer to the errors property for additional details" (System.Net's default 4xx detail); an invalid body's title is "one or more validation errors occurred." in lower case on the minimal API path (System.Net), "Bad Request" on the MVC path; a 500's detail reads "Please refer to the errors/or contact administrator for additional details" | (correctness) |

Not findings: the result filter is the library's design (an endpoint returns a `Result`, the filter writes it): its
invocation context and the boxing of the endpoint's arguments are what any endpoint filter costs. The header writer sets
the content type the endpoint declares for a success with a value; the JSON writers then set their own for a value that
is not a string, but the writer is public and the cost is small. Logging is source-generated and costs nothing when
disabled. A POST that validates and creates is 1.04-1.11x: the binding, the validation and the serialization dominate,
and both sides do them.

## Resolution plan

Every change is in AspNetCore.Net and AspNetCore.Mvc, except D1, which asks for System.Net changes, as the null literals
of System.Data and the lazy collections of `Result` were (its own PR first). Each step is measured with the benchmark that
showed it and kept only if it gains.

### Decisions for the owner

- **D1 (System.Net, its own PR first): what AspNetCore.Net needs from `Result` and the problem texts.**
  - `Result` says whether its headers, errors and extensions hold entries without creating them (for example
    `HasHeaders`, `HasErrors`, `HasExtensions`), so that a writer reading an empty one creates nothing (F1, F4).
  - `Exception.ToResult` looks for JSON errors without the list, stack and set when the exception has no inner
    exception (F3).
  - The texts (F8): the title of a validation failure "One or more validation errors occurred." (as ASP.NET Core writes
    it); the default 4xx detail no longer refers to an `errors` member, which a failure without errors does not have
    (for example "The request could not be processed."), and the 5xx detail "An unexpected error occurred. Contact the
    administrator if it persists." The exact wording is yours.
  - Recommended: yes.
- **D2 (F8, AspNetCore.Net and AspNetCore.Mvc): validation problem details only for a failure carrying errors.** A
  failure without errors (a 404, a 409 without member errors) is written as plain `ProblemDetails`, without
  `"errors":{}`; a failure with errors, whatever its 4xx status, stays validation problem details. Recommended: yes.

### Steps

1. **F1: a result written without creating what it does not hold.** The header writer writes the result's headers only
   when it has some (after D1); `ResultEndpointFilter` returns the endpoint's value without a state machine when the
   endpoint completes synchronously. Tests: a success without headers allocates only what the response needs; headers,
   location and status written as before.
2. **F2: the default header writer is a singleton** (stateless); a writer the application registers keeps the lifetime
   it is registered with. README updated. Tests: the registration's lifetime; a custom writer still replaces it.
3. **F3: an exception reaches the result middleware without being rethrown by the result filter**: a faulted endpoint
   is returned to the pipeline as is, never awaited in the filter. Tests: an exception from a synchronous and from an
   asynchronous endpoint becomes the same 500 problem details; a cancellation by the client is still rethrown.
4. **F4: a failure's problem details built once from what the request holds.** The environment and the status texts
   read once per failure and passed along; the extensions copied only when there are some, into the dictionary the
   problem details already hold; the type URI of the common statuses kept as constants; the errors written without LINQ
   (a single message without a new array). The header writer resolved once per failure. Tests: the problem details of a
   404, a 400 with errors, a 409 with extensions, in development and not, unchanged (after D1/D2).
5. **F5: the endpoint validator validates as it finds the arguments**, without the lists; the validation filter
   resolves the validator once per request as now, the validator provider unchanged. Tests: one, two and no arguments
   to validate; a failure of each merged as before.
6. **F6: the default event-context middleware is a singleton**; a custom middleware keeps its registration. Tests: the
   correlation and causation identifiers read, the header written, as before.
7. **F7: MVC's validation problem details built directly.** AspNetCore.Net's conversion fills the problem details it is
   given (MVC passes its `ValidationProblemDetails`), so nothing is copied; `ModelState.ToResult` adds each key's
   messages to the result's collection directly. Tests: MVC's invalid-model answer, a 404 and a 409 with errors,
   unchanged (after D2).
8. **D2** as decided, on both paths. Tests: a 404 and a 409 without errors are plain problem details; a 404 with errors
   is validation problem details.
9. Final benchmark (three launches), results appended here.

Expected: a minimal API result from 1.34x to about 1.15x the native endpoint; a 404 from 1.49x to about 1.2x; an
invalid body from 1.33x to about 1.15x; an exception from 1.92x to about 1.4x; MVC's 404 from 1.28x and its invalid body
from 1.18x to about 1.1x.

## Results

BenchmarkDotNet 0.15.8, three launches, .NET 10 in the SDK container, the same applications as the baseline; the GET
category measured a second time (three launches), with the same ratios.

| Process | Native | Before | After |
|---|---|---|---|
| Minimal API: GET a value | 1.24 µs, 2.44 KB | 1.34x, 2.98 KB | 1.17-1.19x, 2.77 KB |
| Minimal API: POST a valid body, 201 | 3.45 µs, 4.64 KB | 1.11x, 5.32 KB | 1.00x, 4.52 KB |
| Minimal API: POST an invalid body, 400 | 4.61 µs, 6.32 KB | 1.33x, 8.99 KB | 1.16x, 7.42 KB |
| Minimal API: a failure, 404 | 1.71 µs, 3.15 KB | 1.49x, 4.41 KB | 1.19x, 3.48 KB |
| Minimal API: an unhandled exception, 500 | 5.12 µs, 4.00 KB | 1.92x, 7.36 KB | 1.22x, 4.34 KB |
| MVC: GET a value | 3.67 µs, 5.44 KB | 1.07x, 6.23 KB | 1.09x, 6.03 KB |
| MVC: POST a valid body, 201 | 6.39 µs, 8.74 KB | 1.04x, 9.58 KB | 1.06x, 9.38 KB |
| MVC: POST an invalid body, 400 | 8.47 µs, 11.09 KB | 1.18x, 14.72 KB | 1.12x, 12.36 KB |
| MVC: a failure, 404 | 3.67 µs, 4.60 KB | 1.28x, 6.52 KB | 1.11x, 5.39 KB |

The MVC GET and POST are within their noise (RatioSD 0.04-0.07); they allocate less than before.

The anatomy (each step alone): the header writer of a success 94 ns and 360 B to 49 ns and 160 B (`Result.Success`
included, 88 B); the problem details of a 404 131 ns and 472 B to 39 ns and 144 B (the problem details alone: 144 B); of
an invalid body 308 ns and 1,048 B to 156 ns and 576 B (less than building them by hand, 648 B); MVC's model state as a
result 458 ns and 1,872 B to 156 ns and 696 B; an exception as a result 155 ns and 872 B to 18 ns and 88 B; the endpoint
validator on a valid argument 242 ns and 792 B to 167 ns and 552 B (the validator alone 162 ns and 488 B).

The event-context middleware adds 0.26 µs and 0.15 KB to a GET (0.13 µs and 0.19 KB in the baseline). Measured again
with the middleware registered transient, as before, it adds the same 0.26 µs: its cost is its correlation scope
(`ICorrelationContextAccessor.BeginScope`, an async-local value set and restored, System.Net), not its lifetime; the
singleton defaults take 0.09 µs off every library GET (1.61 to 1.51 µs, the same run's native 1.27-1.30 µs).

What remains above the native endpoint is the library's own work: the result and its value, the endpoint filter's
invocation (its context, the boxed arguments), and on a failure the result's problem details, which carry `instance` and
`type` and pass through the problem details service.

