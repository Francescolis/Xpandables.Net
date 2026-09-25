# Pending adjustments

Breakages in other libraries of the repository caused by the System.Net (Xpandables.Net) 10.1.0 review. The
review does not edit other projects: each row below is fixed during the review of the library that owns the
location, and the row is removed in that same change.

| Project | Location | API | Replacement |
|---|---|---|---|
| AspNetCore.Net | AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:60-64 | `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter` (doc sample, `// Culture-aware converters`) | Delete the five lines; System.Text.Json handles `DateOnly`/`TimeOnly` natively |
| System.Rests | System.Rests/RestSettings.cs:225 | Doc remark naming a non-existent `System.MimeTypes` namespace | `System.Net.Mime.MediaTypeNames` |
| System.Rests.Tests | System.Rests.Tests/RestMimeTests.cs:1-186 | `MimeTypes.GetMimeType` (whole test class) | Delete the class; test `FileExtensionContentTypeProvider` instead if System.Rests needs extension lookup |
| System.Rests | System.Rests/RestClient.cs:219 | `exception.GetHttpStatusCode()` (behaviour change) | Review: caller-cancelled requests now yield 499 (was 504), `IOException` 500 (was 409), `HttpRequestException` with a `StatusCode` yields that code (was 500); adjust expectations and tests |
| System.Handlers | System.Handlers/AuthorizationBehavior.cs:75, 116, 157, 198 | `UnauthorizedAccessException` for an unauthenticated user now maps to 403 (was 401) | Throw `AuthenticationException` for the unauthenticated case (401) at each of the four sites; the missing-role throws at :84, 125, 166, 207 stay `UnauthorizedAccessException` (403); update `System.Handlers.UnitTests/AuthorizationBehaviorTests.cs:8-25`, `System.Handlers.Tests/AuthorizationBehaviorTests.cs:28-45` and `System.Handlers.Tests/PipelineIntegrationTests.cs:87-96` |
| System.Events | System.Events/Domain/Aggregate.cs:280 | `UnauthorizedAccessException` now maps to 403 (was 401) | Confirm 403 is intended (unauthorized event); no code change if so |
| AspNetCore.Net | AspNetCore.Net/Http/ResultMiddleware.cs:85, AspNetCore.Net/Http/ResultProblemDetailsService.cs:64 | `exception.ToResult()` uses the new `GetHttpStatusCode` mapping | Review status expectations (403 for `UnauthorizedAccessException`, 499 for cancellation) in middleware and its tests |
| System.Rests | System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs:103 | `ElementCollection.Empty` (removed) | `[]` — `_resolvedHeaders ?? _state.Headers ?? []` |
