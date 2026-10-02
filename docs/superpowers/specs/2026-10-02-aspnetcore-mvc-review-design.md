# AspNetCore.Mvc review — design

The review of Xpandables.AspNetCore.Mvc. A1 created the package from the MVC code of AspNetCore.Net, and it has never had
its own review.

- **Size:** about 340 lines, plus 21 tests.
- **Archive:** `archive/10.1.0-wip` holds nothing new for it (A1 already ported it).
- **AOT:** the package is not AOT-compatible (MVC is not), which A1 ruled.
- **Standing rules:** no `[Obsolete]`; breaking changes are free but documented in BREAKING-CHANGES, MIGRATION and
  CHANGELOG; every finding, minors included, is fixed.

## Owner rulings (2026-10-02)

- **Content negotiation is the application's.** `ControllerResultMvcOptions` stops setting `RespectBrowserAcceptHeader`
  and `ReturnHttpNotAcceptable`. This is the same reasoning that made A1 stop disabling endpoint routing.
- **One error format, `[ApiController]` included.** MVC's automatic 400 for an invalid model goes through the same
  `Result` → problem details conversion as every other failure.

## Changes

### 1. Registration and options

`ControllerResultMvcOptions` implements both `IConfigureOptions<MvcOptions>` and `IConfigureOptions<ApiBehaviorOptions>`:

- **`MvcOptions`:** adds `ControllerResultValidationFilterAttribute`, and `ControllerResultFilter` at order
  `int.MinValue`. It sets nothing else.
- **`ApiBehaviorOptions`:** `InvalidModelStateResponseFactory` returns
  `new BadRequestObjectResult(context.ModelState.ToResult())`. The always-run `ControllerResultFilter` turns it into
  problem details: status 400, with the errors keyed by member and `$` for the model level.

`AddXControllerResultMvcOptions()` registers both interfaces with `TryAddEnumerable`, so a second call adds no second
filter.

### 2. `MvcResultExtensions`

- **`ModelStateDictionary.ToResult(statusCode)`:**
  - It walks the entries once (it used to look each key up twice).
  - An entry with errors becomes an `ElementEntry` under its key; the empty key, MVC's model level, becomes
    `ValidationResultExtensions.ObjectLevelKey` (`$`).
  - An error whose `ErrorMessage` is empty (a binding exception) becomes MVC's own text, "The input was not valid."
    It was dropped from the problem details, so the failure was answered with no reason. The exception message is never
    used: it can carry server details.
- **`Result.ToModelStateDictionary(isDevelopment)`:** an error under `$` is added under the empty key, so a view's
  validation summary shows it with the model-level errors. Otherwise the method is unchanged.
- **`ToActionResult()`:** its documentation says the returned `ObjectResult` carries the `Result` and becomes a response
  through `ControllerResultFilter` (`AddXControllerResultMvcOptions()`); without the filter, the envelope is serialized.
  The stale remark about a replaced switch goes.
- **XML docs:** the empty `<param name="result">` of `ToModelStateDictionary` is filled.

### 3. Tests (AspNetCore.Mvc.Tests)

- **Model state:**
  - a model-level error comes out under `$`, and `$` goes back under `""`;
  - an error without a message gets "The input was not valid.".
- **Registration:**
  - a second call registers one filter of each kind;
  - the `MvcOptions` negotiation settings keep their defaults.
- **`[ApiController]`:** `ApiBehaviorOptions.InvalidModelStateResponseFactory` builds the `Result` response, and running
  `ControllerResultFilter` over it gives a 400 `ProblemDetails` with the errors.
- **Guards:** a public API snapshot (`PublicApi/Xpandables.AspNetCore.Mvc.approved.txt`) and `NoObsoleteMemberTests`, as
  for the other libraries.

### 4. Documentation

- **README:** registration, the `[ApiController]` unification, the `$` key, the fallback message, and the `ToActionResult`
  requirement. The negotiation sentence goes.
- **BREAKING-CHANGES.md:**
  - negotiation is no longer forced;
  - `[ApiController]` 400 responses are unified;
  - the model-level key becomes `$`;
  - a message-less error gets the fallback text;
  - double registration is no longer additive.
- **MIGRATION.md:**
  - set `RespectBrowserAcceptHeader` / `ReturnHttpNotAcceptable` yourself if you relied on 406;
  - read model-level errors under `$`;
  - restore MVC's own response with `services.Configure<ApiBehaviorOptions>(…)` after the call if you want it.
- **CHANGELOG.md:** one entry.

## Verification

Docker `green.sh` for AspNetCore.Mvc and AspNetCore.Mvc.Tests, plus AspNetCore.Net.Tests (shared code), with 0 warnings
and all tests passing. Then one final Opus review of the whole branch, read-only, and every finding is fixed.
