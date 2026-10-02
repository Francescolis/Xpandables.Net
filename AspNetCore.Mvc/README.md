# Xpandables.AspNetCore.Mvc

ASP.NET Core MVC integration of the Xpandables results, split from Xpandables.AspNetCore.Net in 10.1.0.

**Not Native AOT compatible**: ASP.NET Core MVC is not supported with Native AOT. Minimal APIs with
Xpandables.AspNetCore.Net are.

```bash
dotnet add package Xpandables.AspNetCore.Mvc
```

```csharp
builder.Services.AddControllers();
builder.Services.AddXControllerResultMvcOptions();
```

| Type | Role |
|---|---|
| `ControllerResultMvcOptions` | Adds `ControllerResultFilter` to `MvcOptions`, and makes `[ApiController]`'s invalid-model response (`ApiBehaviorOptions.InvalidModelStateResponseFactory`) a `Result`. Endpoint routing and content negotiation stay the application's. |
| `ControllerResultFilter` | Writes a `Result` returned by an action: a failure as problem details with its status, a success with a value as its value, a success without a value as its status alone. |
| `ControllerResultValidationFilterAttribute` | Turns an invalid model state into a failure result. Not registered globally: apply `[ControllerResultValidationFilter]` to the controllers or actions that should answer that way (a view controller re-renders its form instead). |
| `ControllerResultServiceCollectionExtensions` | `AddXControllerResultMvcOptions()`: registers `ControllerResultMvcOptions`; calling it again adds nothing more. |
| `MvcResultExtensions` | `ModelStateDictionary.ToResult()`, `Result.ToModelStateDictionary()`, `Result.ToActionResult()`, `HttpContext.GetMvcJsonSerializerOptions()`. |

## One error format

Every failure is written by `ControllerResultFilter` as problem details with its status: a `Result` an action returns,
an invalid model (through `[ControllerResultValidationFilter]`, or `[ApiController]`'s automatic 400, which the
parameterless `ControllerBase.ValidationProblem()` also returns), alike. Like the minimal API path, the problem details
carry a `traceId` and go through `ProblemDetailsOptions.CustomizeProblemDetails`. A validation failure is MVC's
`ValidationProblemDetails` (JSON and XML), whose `errors` are keyed by member, by JSON path for a body that failed to
deserialize (`$.items[0].id`), and `$` for the model level (`ValidationResultExtensions.ObjectLevelKey`, the key of every
Xpandables failure). `ValidationProblem(modelState)`, `ValidationProblem(detail: …)` and `BadRequest(ModelState)` keep
MVC's own format.

To keep MVC's own `[ApiController]` response, set the factory after `AddXControllerResultMvcOptions()`:

```csharp
builder.Services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
    new BadRequestObjectResult(context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>()
        .CreateValidationProblemDetails(context.HttpContext, context.ModelState))
    {
        ContentTypes = { "application/problem+json", "application/problem+xml" }
    });
```

`ModelState.ToResult()` keys MVC's model level (the empty key) and System.Text.Json's root (`$`) under `$`, and gives
an error without a message — a binding exception — or with a blank one MVC's own text, "The input was not valid."
(never the exception's message). `Result.ToModelStateDictionary()` puts `$` back under the empty key, where a view's validation summary shows
model-level errors.

`Result.ToActionResult()` returns an `ObjectResult` carrying the result: `ControllerResultFilter` turns it into the
response, so register `AddXControllerResultMvcOptions()`; without the filter, the `Result` itself is serialized.

The namespaces are unchanged from Xpandables.AspNetCore.Net: add the package and keep your `using`s. The static
classes are new (`MvcResultExtensions`, `ControllerResultServiceCollectionExtensions`): only a call written through the
class name changes.
