# Pending adjustments

Breakages in other libraries of the repository caused by the System.Net (Xpandables.Net) 10.1.0 review. The
review does not edit other projects: each row below is fixed during the review of the library that owns the
location, and the row is removed in that same change.

| Project | Location | API | Replacement |
|---|---|---|---|
| AspNetCore.Net | AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:60-64 | `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter` (doc sample, `// Culture-aware converters`) | Delete the five lines; System.Text.Json handles `DateOnly`/`TimeOnly` natively |
| System.Rests | System.Rests/RestSettings.cs:225 | Doc remark naming a non-existent `System.MimeTypes` namespace | `System.Net.Mime.MediaTypeNames` |
| System.Rests | System.Rests/RestClient.cs:219 | `exception.GetHttpStatusCode()` (behaviour change) | Review: caller-cancelled requests now yield 499 (was 504), `IOException` 500 (was 409), `HttpRequestException` with a `StatusCode` yields that code (was 500); adjust expectations and tests |
| System.Handlers | System.Handlers/AuthorizationBehavior.cs:75, 116, 157, 198 | `UnauthorizedAccessException` for an unauthenticated user now maps to 403 (was 401) | Throw `AuthenticationException` for the unauthenticated case (401) at each of the four sites; the missing-role throws at :84, 125, 166, 207 stay `UnauthorizedAccessException` (403); update `System.Handlers.UnitTests/AuthorizationBehaviorTests.cs:8-25`, `System.Handlers.Tests/AuthorizationBehaviorTests.cs:28-45` and `System.Handlers.Tests/PipelineIntegrationTests.cs:87-96` |
| System.Events | System.Events/Domain/Aggregate.cs:280 | `UnauthorizedAccessException` now maps to 403 (was 401) | Confirm 403 is intended (unauthorized event); no code change if so |
| AspNetCore.Net | AspNetCore.Net/Http/ResultMiddleware.cs:85, AspNetCore.Net/Http/ResultProblemDetailsService.cs:64 | `exception.ToResult()` uses the new `GetHttpStatusCode` mapping | Review status expectations (403 for `UnauthorizedAccessException`, 499 for cancellation) in middleware and its tests |
| System.Rests | System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs:103 | `ElementCollection.Empty` (removed) | `[]` — `_resolvedHeaders ?? _state.Headers ?? []` |
| System.Events | System.Events/DependencyInjection/IEventExtensions.cs:96-112 | `AddXEventTypes(params IEnumerable<Assembly>)` calls removed `CacheTypeResolver.RegisterAssemblies(predicate, nameSelector, assemblies)` (:106) and removed `AddXCacheTypeResolver()` (:111) | Remove `AddXEventTypes`; consumers call `services.AddXCacheTypesGenerated()` (Xpandables.Generators discovers concrete `IEvent` types, name = `[EventName]` else `Type.Name`) |
| System.Events | System.Events/DependencyInjection/IEventExtensions.cs:86 | doc `<see cref="CacheTypeResolver.RegisterAssemblies(Predicate{Type}, IEnumerable{Assembly})"/>` (unresolvable cref, CS1574) | Drop the sentence or refer to `AddXCacheTypesGenerated()` |
| System.Events | System.Events/EventNameAttribute.cs:29-31 | doc "the type registry keeps whichever was registered first" | Two types sharing a name are now build error `XCT001` from the generator |
| System.Events.Tests | System.Events.Tests/EventNameTests.cs:74,88 | `CacheTypeResolver.RegisterAssemblies(...)` (duplicate-name and re-registration tests) | Delete; duplicate names are covered by the generator's `XCT001` tests |
| System.Events.Tests | System.Events.Tests/EventNameTests.cs:96 | `new CacheTypeResolver()` | `new CacheTypeResolver(new Dictionary<string, Type> { [nameof(PlainEvent)] = typeof(PlainEvent) })` |
| AspNetCore.Net | AspNetCore.Net/Builder/IUseServiceExport.cs:17-32 | `IUseServiceExport : IUseService` (MEF contract, `[Export]`) | Delete; implement `IUseService`, run by generated `UseXServicesGenerated(this WebApplication)` |
| AspNetCore.Net | AspNetCore.Net/Builder/UseServiceExport.cs:25 | `UseServiceExport : UseService, IUseServiceExport` | Delete; derive from `UseService` |
| AspNetCore.Net | AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:304-407 | `UseXServiceExports()`, `UseXServiceExports(Action<ExportOptions>)`, `UseXServiceExportsAsync(CancellationToken)`, `UseXServiceExportsAsync(Action<ExportOptions>, CancellationToken)` — use removed `ExportOptions` and `ServiceExportExtensions.ApplyServiceExports` / `ApplyServiceExportsAsync` | `UseXServicesGenerated(this WebApplication)` / `UseXServicesGeneratedAsync(this WebApplication, CancellationToken)` (Xpandables.Generators) |
| AspNetCore.Net | AspNetCore.Net/README.md:214,234,257,271 | `IUseServiceExport`, `UseServiceExport`, `UseXServiceExports()` | `IUseService`, `UseService`, `UseXServicesGenerated()` |
