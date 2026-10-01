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
| `ControllerResultMvcOptions` | Adds the result filters to `MvcOptions` (endpoint routing stays on). It also sets `RespectBrowserAcceptHeader` and `ReturnHttpNotAcceptable` for the whole application: a request whose `Accept` header no formatter serves gets 406. |
| `ControllerResultFilter` | Writes a `Result` returned by an action: a failure as problem details with its status, a success with a value as its value, a success without a value as its status alone. |
| `ControllerResultValidationFilterAttribute` | Turns an invalid model state into a failure result. |
| `ControllerResultServiceCollectionExtensions` | `AddXControllerResultMvcOptions()`. |
| `MvcResultExtensions` | `ModelStateDictionary.ToResult()`, `Result.ToModelStateDictionary()`, `Result.ToActionResult()`, `HttpContext.GetMvcJsonSerializerOptions()`. |

The namespaces are unchanged from Xpandables.AspNetCore.Net: add the package and keep your `using`s. The static
classes are new (`MvcResultExtensions`, `ControllerResultServiceCollectionExtensions`): only a call written through the
class name changes.
