# Xpandables 11.0.1 — Native AOT minimal API cheat sheet

Source of truth: `AotProbe.Web/Program.cs` (published Native AOT in CI, zero IL2xxx/IL3xxx/generator warnings) plus the
library sources/READMEs. Signatures below are copied from source. Items marked **[ASP.NET]** are plain ASP.NET Core,
not from this repo (not verified by the probe).

---

## 0. Packages, project file, usings

Packages (generators flow with them, no separate install): `Xpandables.AspNetCore.Net` (brings Xpandables.Net,
Handlers, Validations, Data, Events, AsyncPaged transitively), `Xpandables.AspNetCore.AsyncPaged`.
**[ASP.NET]** `Microsoft.AspNetCore.Authentication.JwtBearer`.

```xml
<PropertyGroup>
  <TargetFramework>net11.0</TargetFramework>
  <PublishAot>true</PublishAot>                 <!-- also turns on the Request Delegate Generator (RDG) -->
  <InvariantGlobalization>true</InvariantGlobalization>
  <ImplicitUsings>enable</ImplicitUsings>
  <Nullable>enable</Nullable>
  <TrimmerSingleWarn>false</TrimmerSingleWarn>  <!-- one warning per call site -->
</PropertyGroup>
```

| Namespace | What you use from it |
|---|---|
| `System.Results` | `Result`, `Result<TValue>`, `MergeStrategy`, `ResultException`, `ResultExtensions` (With*, Map, Bind…) |
| `System.Handlers` | `IMediator`, `IRequest`, `IRequest<T>`, `IRequestHandler<,>`, `IStreamPagedRequest<T>` |
| `System.Handlers.Generated` | generated `AddX{Assembly}Handlers(...)` (**must be imported**) |
| `System.ComponentModel.DataAnnotations` | `IRequiresValidation`, `Validator<T>`, `IValidator<T>`, `MultipleValidationException` |
| `System.Data` | `IRequiresDataUnitOfWork`, `IDataUnitOfWork` |
| `System.Collections.Generic` | `IAsyncPagedEnumerable<T>`, `Pagination`, `AsyncPagedEnumerable`, `ToAsyncPagedEnumerable` |
| `System.Collections` | `ElementCollection`, `ElementEntry` |
| `System` | `TextCryptography`, `MemoryAwareCache<,>`, `ICorrelationContextAccessor`, `CorrelationContext` |
| `System.Optionals` | `Optional<T>`, `Optional`, `OptionalJsonConverterFactory` |
| `Microsoft.AspNetCore.Routing` | `IMinimalEndpointRoute`, `MinimalEndpointRoute` |
| `Microsoft.AspNetCore` | `EventContextOptions` (not an implicit using) |
| `Microsoft.Extensions.DependencyInjection` | every `AddX*`/`WithX*`, generated `AddX{Assembly}Validators`, `AddXMinimalEndpointRoutesGenerated` |

---

## 1. Program.cs bootstrap (AOT)

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;
using System.Handlers.Generated;              // AddX{Assembly}Handlers
using System.Net;
using System.Results;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore;                   // EventContextOptions
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);

builder.Services
    .AddXJsonSerializerOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default))
    .AddXResultMiddleware()                   // ResultMiddleware (singleton)
    .AddXResultProblemDetails()               // AddProblemDetails() + result-aware IProblemDetailsService
    .AddXResultEndpointValidator()            // IResultEndpointValidator (+ validator provider, header writer)
    .AddXSocialApiValidators()                // GENERATED for assembly "Social.Api"
    .AddXMediator()                           // IMediator (scoped), IRequestProvider, HandlerOptions.Default
    .AddXSocialApiHandlers()                  // GENERATED
    .AddXMinimalEndpointRoutesGenerated()     // GENERATED: every IMinimalEndpointRoute, transient
    .AddXEventContextAccessor()               // ICorrelationContextAccessor (Xpandables.Events, transitive)
    .AddXEventContextMiddleware()             // EventContextMiddleware (singleton)
    .Configure<EventContextOptions>(o => o.CorrelationIdHeaderName = "X-Correlation-Id"); // default; "traceparent" is refused

builder.Services.AddSingleton(TimeProvider.System);   // validators/handlers take TimeProvider
// IDataUnitOfWork is REQUIRED by the DataUnitOfWork behavior, e.g. (System.Data):
// DbProviderFactories.RegisterFactory("Npgsql", NpgsqlFactory.Instance);
// builder.Services.AddXData(data => data.UsePostgreSql(connectionString).AddRepository<UserRow>());

// [ASP.NET] JWT bearer (HS256 key must be >= 32 bytes)
byte[] jwtKey = Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!);
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;           // keep "sub" as "sub" (else it becomes ClaimTypes.NameIdentifier)
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = false,
            IssuerSigningKey = new SymmetricSecurityKey(jwtKey),
        };
    });
builder.Services.AddAuthorization();

WebApplication app = builder.Build();
app.UseXResultMiddleware();                   // first: turns exceptions into problem details
app.UseXEventContextMiddleware();             // early: correlation scope for everything downstream
app.UseAuthentication();
app.UseAuthorization();
app.UseXMinimalEndpointRoutes();              // maps every registered IMinimalEndpointRoute
await app.RunAsync();
```

Exact signatures (`AspNetCoreServiceCollectionExtensions`, namespace `Microsoft.Extensions.DependencyInjection`):

```csharp
public static IServiceCollection AddXJsonSerializerOptions(this IServiceCollection services, Action<AspNetCore.Http.Json.JsonOptions>? configureOptions = null)
public static IServiceCollection AddXResultMiddleware(this IServiceCollection services)
public static IServiceCollection AddXResultProblemDetails(this IServiceCollection services)
public static IServiceCollection AddXResultEndpointValidator(this IServiceCollection services)
public static IServiceCollection AddXEventContextMiddleware(this IServiceCollection services)
public static IApplicationBuilder UseXResultMiddleware(this IApplicationBuilder builder)   // throws if AddXResultMiddleware missing
public static WebApplication UseXMinimalEndpointRoutes(this WebApplication application)
public static WebApplication UseXEventContextMiddleware(this WebApplication app)          // throws if not registered
public static TBuilder WithXResultSupport<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
public static TBuilder WithXValidationSupport<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
// System.Handlers (HandlerServiceCollectionExtensions):
public static IServiceCollection AddXMediator(this IServiceCollection services)
// System.Events (IEventExtensions):
public static IServiceCollection AddXEventContextAccessor(this IServiceCollection services)
```

`AddXJsonSerializerOptions` adds `ElementCollectionContext` + `ElementEntryContext` to the HTTP JSON resolver chain,
runs your callback, then registers `JsonSerializerOptions` and `IJsonSerializerContext` (TryAdd singletons). The
`IJsonSerializerContext` is what `AspNetCore.AsyncPaged` serializes through — so it is required for paged endpoints.

### Generated method names — what they depend on

| Generated | Class / namespace | Name depends on |
|---|---|---|
| `AddX{Assembly}Handlers(this IServiceCollection services)` | `{Assembly}HandlerRegistrations`, `System.Handlers.Generated` (public) | assembly name |
| `AddX{Assembly}Validators(this IServiceCollection services)` | `{Assembly}ValidatorRegistrations`, `Microsoft.Extensions.DependencyInjection` (public) | assembly name |
| `AddXMinimalEndpointRoutesGenerated(this IServiceCollection)` | `GeneratedEndpointRouteExtensions`, `Microsoft.Extensions.DependencyInjection` (internal) | fixed |
| `AddXServicesGenerated()` / `UseXServicesGenerated(Async)()` | IAddService / IUseService runners (internal) | fixed |

`{Assembly}` = assembly name as identifier: dots dropped, each segment capitalized, other non-identifier chars removed,
`_` before a leading digit. `Shop.Orders` → `AddXShopOrdersHandlers`; `My.App-2` → `MyApp2`; `AotProbe.Web` →
`AddXAotProbeWebHandlers` / `AddXAotProbeWebValidators` (as in the probe). Collisions (`My.App` vs `MyApp`) → `XGN001`.
`AddX{Assembly}Handlers` is emitted only when the assembly has a handler/behavior (or, in the web host, a referenced
library has a marked request); `AddX{Assembly}Validators` always in an executable.

Built-in behaviors follow the markers: a request implementing `IRequiresValidation` gets the validation behavior,
`IRequiresDataUnitOfWork` the unit-of-work behavior, `IIdempotentRequest` with `IRequiresDataUnitOfWork` the
idempotency behavior and its `Idempotency-Key` setter (in an assembly that references Xpandables.AspNetCore.Net;
an application without it that handles such a request, or references a library registering handlers for one, is
error `XHG005`).

---

## 2. Requests, handlers, mediator, unit of work

```csharp
// System.Handlers — contracts (copied)
public interface IRequest : IRequestBase { }
public interface IRequest<out TResponse> : IRequestBase;
public interface IStreamPagedRequest<out TResponse> : IRequestBase;

public interface IRequestHandler<TRequest> where TRequest : class, IRequest
{ ValueTask HandleAsync(TRequest request, CancellationToken cancellationToken = default); }

public interface IRequestHandler<in TRequest, TResponse> where TRequest : class, IRequest<TResponse>
{ ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default); }

public interface IStreamPagedRequestHandler<in TRequest, TResponse> where TRequest : class, IStreamPagedRequest<TResponse>
{ IAsyncPagedEnumerable<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default); }

public interface IMediator
{
    ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : class, IRequest;
    ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default) where TRequest : class, IRequest<TResponse>;
    ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default); // untyped, exact runtime type lookup
    IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default) where TRequest : class, IStreamPagedRequest<TResponse>;
    // + CreateStreamAsync<TRequest,TResponse>, CreateStreamAsync<TResponse>, CreateStreamPagedAsync<TResponse>
}

// Markers
namespace System.ComponentModel.DataAnnotations { public interface IRequiresValidation; }
namespace System.Data { public interface IRequiresDataUnitOfWork; }
```

Request returning a `Result<T>` (validated + transactional):

```csharp
public sealed record RegisterAccount : IRequest<Result<AccountDto>>, IRequiresValidation, IRequiresDataUnitOfWork
{
    [Required, StringLength(100, MinimumLength = 1)] public string? Name { get; init; }
    [Required, EmailAddress] public string? Email { get; init; }
    [Required, MinimumAge(18)] public DateOnly? BirthDate { get; init; }
    [Required, StringLength(200, MinimumLength = 8)] public string? Password { get; init; }
}

public sealed class RegisterAccountHandler(IAccountStore store, TimeProvider clock)
    : IRequestHandler<RegisterAccount, Result<AccountDto>>
{
    public async ValueTask<Result<AccountDto>> HandleAsync(RegisterAccount request, CancellationToken cancellationToken = default)
    {
        if (await store.EmailExistsAsync(request.Email!, cancellationToken).ConfigureAwait(false))
        {
            return Result.Conflict<AccountDto>("Email", "The e-mail is already registered.");
        }

        string hash = TextCryptography.HashPassword(request.Password!, iterations: 100_000);
        AccountDto account = await store.AddAsync(request.Name!, request.Email!, request.BirthDate!.Value, hash, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);

        Result<AccountDto> created = Result.Created(account);
        created.WithLocation(new Uri($"/accounts/{account.Id}", UriKind.Relative)); // WithLocation returns Result: call it as a statement
        return created;
    }
}

// Void request
public sealed record DeleteAccount(Guid AccountId) : IRequest, IRequiresDataUnitOfWork;
public sealed class DeleteAccountHandler : IRequestHandler<DeleteAccount>
{
    public ValueTask HandleAsync(DeleteAccount request, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}
```

Sending (typed dispatch, as in the probe):

```csharp
Result<AccountDto> r = await mediator.SendAsync<RegisterAccount, Result<AccountDto>>(request, ct).ConfigureAwait(false);
await mediator.SendAsync(new DeleteAccount(id), ct).ConfigureAwait(false);   // void: TRequest inferred
```

Behaviors (`AddX{Assembly}Handlers()` closes them per request from the request's markers;
default order: Exception 0, Authorization 10, Idempotency 15, Validation 20, Caching 30, pre-behaviors 35,
DataUnitOfWork 40 — outermost first):

- **Validation** (`ValidationBehavior<TRequest,TResponse>`, `ValidationBehavior<TRequest>`, `PagedValidationBehavior`…
  in `System.Handlers`): runs `ICompositeValidator<TRequest>` (generated attribute validator + your validators). Failure
  **throws `MultipleValidationException`** before the handler → `ResultMiddleware` answers 400 problem details. No
  validator registered → `InvalidOperationException`. Paged requests are validated on first use.
- **DataUnitOfWork** (copied core of `DataUnitOfWorkBehavior<TRequest, TResponse>(IDataUnitOfWork unitOfWork)`):

```csharp
IDataTransaction transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
await using (transaction.ConfigureAwait(false))
{
    TResponse response = await nextHandler().ConfigureAwait(false);
    if (response is System.Results.Result { IsSuccess: false }) { return response; }  // failed Result => not committed => rolled back on dispose
    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    return response;
}
```

  A thrown exception also rolls back. Requires a registered `IDataUnitOfWork` (`AddXData(...)` or
  `AddXDataUnitOfWork()`); nested units join the active transaction. Stream requests get none (warning `XHG004`).
  The probe proves: a rejected (invalid) request never reaches the unit of work.



---

## 3. Validation

Contracts (copied):

```csharp
public abstract class Validator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument> : IValidator<TArgument>
    where TArgument : class, IRequiresValidation
{
    public virtual int Order => 0;                                                      // lower runs first
    public abstract IReadOnlyCollection<ValidationResult> Validate(TArgument instance);
    public virtual ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(TArgument instance, CancellationToken cancellationToken = default);
}
```

**Generated attribute validators.** Any non-abstract class/record implementing `IRequiresValidation` with
DataAnnotations rules on public properties / the type / `IValidatableObject` gets an `internal sealed` validator in
`System.ComponentModel.DataAnnotations.Generated` (`Order = int.MinValue`, runs first), with
`Validator.TryValidateObject(..., validateAllProperties: true)` semantics, no reflection. Registered by
`AddX{Assembly}Validators()` together with every `IValidator<T>` class of the assembly (public ctor required).

- Any `ValidationAttribute` whose constructor/named args can be rebuilt as C# works, including your own (tests cover
  `Required`, `StringLength`, `EmailAddress`, `Range`, `Length`, `AllowedValues`, `DeniedValues`, `RegularExpression`,
  `Compare`). Not rebuildable (inaccessible ctor/type) → **error `XVA003`**.
- `[Compare(...)]` and `[Range(typeof(decimal), "0", "9")]` keep their IL2026 trim warning in generated code (suppress
  with `<NoWarn>`); they still work.
- `[Required]` checked first per property; when it fails nothing else for that property. Type-level attributes only if
  no property failed; `IValidatableObject.Validate` only if nothing failed. Nested objects not recursed.
- **Positional record parameters: write `[property: Required]`**, else the attribute targets the parameter and is ignored.
- The `ValidationContext` carries the request's scoped `IServiceProvider` → a custom attribute may call
  `validationContext.GetService(typeof(TimeProvider))`.
- A type that is `IRequiresValidation` with **no** validator at all → build error `XVA004` for a type of your project, else
  `InvalidOperationException` (never silently passes).
- `IValidationMessageProvider` (registered as a service) supplies the message of each failed attribute without a message
  of its own, for localization.
- `[ReplacesAttributeValidation]` on a validator class replaces the generated attribute validator of its type, so each
  rule is reported once.

**Custom attribute: age >= 18 by `TimeProvider`**

```csharp
[AttributeUsage(AttributeTargets.Property)]
public sealed class MinimumAgeAttribute(int years) : ValidationAttribute
{
    public int Years { get; } = years;

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is not DateOnly birthDate) { return ValidationResult.Success; }   // [Required] handles null

        TimeProvider clock = validationContext.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        return birthDate.AddYears(Years) <= today
            ? ValidationResult.Success
            : new ValidationResult($"Must be at least {Years} years old.",
                validationContext.MemberName is { } member ? [member] : null);
    }
}
```

**Or a validator class (constructor injection; built transient in the request scope):**

```csharp
public sealed class RegisterAccountAgeValidator(TimeProvider clock) : Validator<RegisterAccount>
{
    public override IReadOnlyCollection<ValidationResult> Validate(RegisterAccount instance)
    {
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return instance.BirthDate is { } birth && birth.AddYears(18) > today
            ? [new ValidationResult("Must be at least 18 years old.", [nameof(RegisterAccount.BirthDate)])]
            : [];
    }
    // override ValidateAsync for async rules (DB uniqueness); honour the token
}
```

Both run (composite, in `Order`); errors are merged. Manual registration if needed:
`services.AddXValidator<RegisterAccount, RegisterAccountAgeValidator>()` (idempotent).

**Two entry points, same 400:**

1. Endpoint argument: `.WithXValidationSupport()` → `ResultEndpointValidationFilter` validates every
   `IRequiresValidation` argument (runtime-type lookup, scoped validators, `HttpContext.RequestAborted`) before the
   handler; failure written as problem details, handler not run. Status: first non-400 status of any failure, else 400.
2. Mediator: `IRequiresValidation` → `ValidationBehavior` → `MultipleValidationException` → `ResultMiddleware`
   → 400.

Use one, not both, for a body that is also the mediator request (otherwise it validates twice).

Wire shape (`Content-Type: application/problem+json`, `Cache-Control: no-cache, no-store, must-revalidate`):

```json
{
  "type": "https://httpstatuses.io/400",
  "title": "Bad Request",
  "status": 400,
  "detail": "…status text…",
  "instance": "/accounts",
  "errors": { "birthDate": ["Must be at least 18 years old."], "email": ["The Email field is not a valid e-mail address."] }
}
```

The title and detail are the status texts of `IHttpStatusCodeExtension` (register your own to translate them).
Error keys are the JSON names of the members (camelCase by default; a `[JsonPropertyName]` wins), `$` for object-level errors. Any 4xx
`Result` carrying errors becomes `HttpValidationProblemDetails` (with `errors`); a 4xx without errors or a 5xx is plain
`ProblemDetails`. `instance` = request path (no query), `type` = `https://httpstatuses.io/{status}`. In Development a
4xx's exception is listed under `errors.exception`.

---

## 4. Endpoints (`IMinimalEndpointRoute`)

```csharp
namespace Microsoft.AspNetCore.Routing;
public interface IMinimalEndpointRoute { void AddRoutes(IEndpointRouteBuilder app); }
public abstract class MinimalEndpointRoute : IMinimalEndpointRoute { public abstract void AddRoutes(IEndpointRouteBuilder app); }
```

Rules (generator `ServiceRegistrationGenerator`):
- Every concrete, non-generic route class (public or internal; not private/file-local/struct/`[Obsolete]`; public
  ctor) is registered once as transient `IMinimalEndpointRoute` → warning `XSR002` otherwise. Make shared bases abstract.
- Routes are built in a scope disposed right after mapping: **constructor takes singletons only**; per-request
  services are lambda parameters.
- RDG: pass a lambda or method group **directly** to `Map*` (a delegate held in a variable → `RDG002`, reflection
  fallback, breaks AOT). Works inside `AddRoutes`, also on `MapGroup` builders.

```csharp
internal sealed class AccountRoutes(TimeProvider clock) : IMinimalEndpointRoute   // singletons only in ctor
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        // public: body validated by the filter, sent through the mediator (no Validation behavior needed then)
        app.MapPost("/accounts", async (RegisterAccount request, IMediator mediator, CancellationToken ct) =>
                await mediator.SendAsync<RegisterAccount, Result<AccountDto>>(request, ct).ConfigureAwait(false))
           .WithXValidationSupport()
           .WithXResultSupport()
           .Produces201Created<AccountDto>().Produces400BadRequest().Produces409Conflict();

        RouteGroupBuilder me = app.MapGroup("/me").RequireAuthorization().WithXResultSupport();  // [ASP.NET] RequireAuthorization

        me.MapGet("/", async (ClaimsPrincipal user, IAccountStore store, CancellationToken ct) =>
        {
            Guid id = Guid.Parse(user.FindFirst("sub")!.Value);    // MapInboundClaims = false; else ClaimTypes.NameIdentifier
            AccountDto? account = await store.FindAsync(id, ct).ConfigureAwait(false);
            return account is null ? Result.NotFound<AccountDto>("id", "No such account.") : Result.Success(account);
        });

        me.MapDelete("/", async (ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        {
            await mediator.SendAsync(new DeleteAccount(Guid.Parse(user.FindFirst("sub")!.Value)), ct).ConfigureAwait(false);
            return Result.NoContent();                                     // 204, no body
        });

        app.MapGet("/time", () => Result.Success(clock.GetUtcNow())).WithXResultSupport();
    }
}
```

`ResultEndpointFilter` (from `WithXResultSupport()`, endpoint or group):
- success → status + `Location` (successes only, escaped/IDN) + result headers, then the **value** (or no body when
  none). `string` value → `text/plain; charset=utf-8`; other values → JSON (`application/json`).
- failure → problem details via `IProblemDetailsService` (falls back to `TypedResults.Problem`), returns `Results.Empty`.
- any non-`Result` return value passes through unchanged (so a paged endpoint can live in the same group).
- OpenAPI metadata rewritten: `Result<T>` endpoint described as returning `T`, `Result` as no body.
- Headers with non-token names or non-visible-ASCII values are dropped. No `WWW-Authenticate` written for 401.

Mapping cheat list:

| Want | Return |
|---|---|
| 200 + JSON | `Result.Success(dto)` or implicit `Result<T> r = dto;` |
| 201 + Location + body | `Result<T> c = Result.Created(dto); c.WithLocation(new Uri($"/x/{id}", UriKind.Relative)); return c;` |
| 201 no body | `Result.Created()` |
| 204 | `Result.NoContent()` / `Result.NoContent<T>()` |
| 404 (with `errors`) | `Result.NotFound<T>("id", "No such user.")` |
| 404 (plain problem) | `Result.Failure<T>(HttpStatusCode.NotFound)` |
| 409 | `Result.Conflict<T>("Email", "Already registered.")` |
| 401 / 403 | `Result.Unauthorized<T>()` / `Result.Forbidden<T>()` |

Mixed `Result` / `Result<T>` branches in one lambda need an explicit lambda return type:
`async Task<Result<AccountDto>> (Guid id, IMediator m, CancellationToken ct) => ...`.

OpenAPI helpers (`Microsoft.Extensions.DependencyInjection`): `Accepts<TRequest>()`, `Produces200OK<T>()`,
`Produces201Created<T>()` (RouteHandlerBuilder); `Produces200OK()`, `Produces400BadRequest()`,
`Produces401Unauthorized()`, `Produces404NotFound()`, `Produces405MethodNotAllowed()`, `Produces409Conflict()`,
`Produces500InternalServerError()` (any `IEndpointConventionBuilder`).

**[ASP.NET] Issuing a token** (`Microsoft.IdentityModel.JsonWebTokens`):

```csharp
string token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = issuer,
    Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, accountId.ToString())]),
    Expires = clock.GetUtcNow().AddHours(1).UtcDateTime,
    SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwtKey), SecurityAlgorithms.HmacSha256),
});
```

401/403 produced by the auth middleware (not a `Result`) have no problem-details body unless you add one
(**[ASP.NET]** `UseStatusCodePages()` with `AddProblemDetails`).

`ResultMiddleware` exception → status map: the registered `IExceptionStatusMapper` first; then `ResultException` → its
result, `BadHttpRequestException` → its status (error keyed by parameter), `ValidationException`/
`MultipleValidationException` 400, `AuthenticationException` 401, `UnauthorizedAccessException`/`SecurityException` 403,
`DBConcurrencyException`/`EventStreamConcurrencyException` 409, `TimeoutException` 504, `HttpRequestException` 502 (504 on a
timeout), other (`ArgumentException`, `KeyNotFoundException`, ...) → 500. Client-aborted cancellations are not answered.
Exception messages reach the body only in Development.

---

## 5. Paged streamed lists

```csharp
namespace System.Collections.Generic;
// IAsyncPagedEnumerable<T> : IAsyncEnumerable<T>, IAsyncDisposable — GetPaginationAsync(ct), WithStrategy(strategy)

public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, PaginationStrategy strategy = PaginationStrategy.Manual) // counts by MATERIALIZING the source
public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, Func<CancellationToken, ValueTask<Pagination>> paginationFactory, PaginationStrategy strategy = PaginationStrategy.Manual)
public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, Pagination pagination)
public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IAsyncEnumerable<TSource> source, int totalCount)
public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source, PaginationStrategy strategy = PaginationStrategy.Manual, CursorOptions<TSource>? cursorOptions = null)

// AsyncPagedEnumerable (static factory)
public static IAsyncPagedEnumerable<T> Create<T>(IAsyncEnumerable<T> source, Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default, PaginationStrategy strategy = PaginationStrategy.Manual)
public static IAsyncPagedEnumerable<T> Create<T>(IQueryable<T> query, Func<IQueryable<T>, CancellationToken, ValueTask<long>> totalCountAsync, CursorOptions<T>? cursorOptions = null, PaginationStrategy strategy = PaginationStrategy.Manual)
public static IAsyncPagedEnumerable<T> Create<T>(Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory)
public static IAsyncPagedEnumerable<T> Empty<T>(Pagination? pagination = null)

// Pagination (readonly record struct, 1-based pages, 0 = none)
public static Pagination Create(int pageSize, int currentPage, string? continuationToken = null, int? totalCount = null)
public static Pagination FromSkipTake(int? skip, int? take, long? totalCount)
// Pagination.FromTotalCount(n), Pagination.Empty, NextPage(token), WithTotalCount(n)
```

The pagination factory runs lazily, once (cached; failures retried). Without a factory the source is materialized to be
counted — fine for small lists, **pass a pagination/factory for database results**.

Endpoint (AspNetCore.AsyncPaged; namespace `Microsoft.Extensions.DependencyInjection`):

```csharp
public static RouteHandlerBuilder WithXAsyncPagedSupport<TResult>(this RouteHandlerBuilder builder)
public static TBuilder WithXAsyncPagedSupport<TBuilder, TResult>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
// Microsoft.AspNetCore.Http.AsyncPagedExtensions:
public static IResult ToResult<TResult>(this IAsyncPagedEnumerable<TResult> enumerable, IJsonSerializerContext jsonSerializerContext)
```

```csharp
// Mediator paged request
public sealed record ListUsers([property: Range(1, 100)] int PageSize, string? After)
    : IStreamPagedRequest<UserDto>, IRequiresValidation;

public sealed class ListUsersHandler(IUserQueries users) : IStreamPagedRequestHandler<ListUsers, UserDto>
{
    public IAsyncPagedEnumerable<UserDto> HandleAsync(ListUsers request, CancellationToken cancellationToken = default) =>
        users.StreamAsync(request.PageSize, request.After, cancellationToken)                      // IAsyncEnumerable<UserDto>
             .ToAsyncPagedEnumerable(ct => users.PaginationAsync(request.PageSize, request.After, ct)); // ValueTask<Pagination>
}

// Route — return the sequence directly; the filter turns it into a streamed AsyncPagedResult<UserDto>
app.MapGet("/users", (int pageSize, string? after, IMediator mediator, CancellationToken ct) =>
        mediator.CreateStreamPagedAsync<ListUsers, UserDto>(new ListUsers(pageSize, after), ct))
   .RequireAuthorization()
   .WithXAsyncPagedSupport<UserDto>();

// Probe form (in-memory):  app.MapGet("/paged-orders", () => Orders().ToAsyncPagedEnumerable()).WithXAsyncPagedSupport<Order>();
// Group form:              app.MapGroup("/me").WithXAsyncPagedSupport<RouteGroupBuilder, UserDto>();
```

Wire (`application/json; charset=utf-8` unless the endpoint declares one, which then gets `charset=utf-8`; chunked;
flushed every 16 KB and whenever the sequence waits; sequence disposed afterwards). `pagination` holds four members
named by your options' naming policy, camelCase without one (Web defaults → camelCase, like the items):

```json
{
  "pagination": { "totalCount": 135, "pageSize": 20, "currentPage": 1, "continuationToken": null },
  "items": [ { "id": "…", "name": "Ada" } ]
}
```

Failure before the first flush → rethrown to `ResultMiddleware` (mapped status + problem details); after it → connection
aborted (never a truncated page that looks complete). Missing `JsonTypeInfo<T>` → `InvalidOperationException` (500).

AOT JSON entries: `[JsonSerializable(typeof(UserDto))]` **and** `[JsonSerializable(typeof(IAsyncPagedEnumerable<UserDto>))]`
(RDG resolves every declared return type at startup; one missing fails **every** endpoint).

---

## 6. Result API (`System.Results`)

```csharp
public partial class Result : IEquatable<Result>
{
    public bool IsSuccess { get; }  public bool IsFailure { get; }  public bool IsInformational { get; }
    public HttpStatusCode StatusCode { get; init; }            // OK by default
    public string? Title { get; init; }  public string? Detail { get; init; }  public Uri? Location { get; init; }
    public ElementCollection Errors { get; init; }  public ElementCollection Headers { get; init; }  public ElementCollection Extensions { get; init; }
    [JsonIgnore] public Exception? Exception { get; internal set; }
    public object? GetObjectValue();
    public bool TryGetValue<TValue>(out TValue? value);
    public Result Merge(Result other);  public Result Merge(Result other, MergeStrategy strategy);
    public Result<TValue> ToResult<TValue>(object? value = null);  // copies status/title/detail/location/collections/exception
    public ResultException ToResultException();                     // failure only
}
public class Result<TValue> : Result, IEquatable<Result<TValue>>
{
    [MaybeNull, AllowNull] public new TValue Value { get; init; }
    public static implicit operator Result<TValue>(TValue? value) => value is null ? Result.NotFound<TValue>() : Result.Success(value);
}
```

Factories (copied signatures, `ResultMethods.cs`):

```csharp
public static Result Success(HttpStatusCode statusCode = HttpStatusCode.OK)
public static Result<TValue> Success<TValue>(TValue? value, HttpStatusCode statusCode = HttpStatusCode.OK)
public static Result Created()                          public static Result<TValue> Created<TValue>(TValue value)
public static Result NoContent()                        public static Result<TValue> NoContent<TValue>()
public static Result Accepted()                         public static Result<TValue> Accepted<TValue>()
public static Result Failure(HttpStatusCode statusCode = HttpStatusCode.BadRequest)
public static Result<TValue> Failure<TValue>(HttpStatusCode statusCode = HttpStatusCode.BadRequest)
public static Result<TValue> NotFound<TValue>()              // 404, no error (what null converts to)
public static Result NotFound(string key, string message)    public static Result<TValue> NotFound<TValue>(string key, string message)  // 404 + error
public static Result Conflict(string key, string message)    public static Result<TValue> Conflict<TValue>(string key, string message)  // 409 + error
public static Result InternalServerError(Exception exception) public static Result<TValue> InternalServerError<TValue>(Exception exception)
public static Result Unauthorized()  Forbidden()  UnprocessableEntity()  ServiceUnavailable()   // each also <TValue>
```

Fluent builders — **mutate and return the same instance**; all return `Result` (non-generic) except the four
`Result<TValue>` overloads marked (T):

```csharp
WithStatusCode(HttpStatusCode)  WithTitle(string)  WithDetail(string)  WithLocation(Uri)  WithValue(object)
WithHeader(string key, string value)        WithHeaders(ElementCollection)
WithExtension(string key, string value)     WithExtensions(ElementCollection)
WithError(string key, string error) (T)     WithError(ElementEntry) (T)   WithErrors(ElementCollection) (T)
WithException(Exception) (T)                // a second exception aggregates
```

Because `WithHeader`/`WithExtension`/`WithLocation` return `Result`, keep a typed variable:

```csharp
Result<FriendshipDto> conflict = Result.Conflict<FriendshipDto>("version", "The friendship changed concurrently.");
conflict.WithHeader("Retry-After", "0").WithExtension("retryable", "true");   // extension values are strings on the wire
return conflict;
// → 409, header Retry-After: 0, body { …, "errors": { "version": [...] }, "retryable": "true" }
```

Composition: `Match(ok, fail)`, `Switch(ok, fail)`, `Map`, `Bind`, LINQ `Select`/`SelectMany` (delegates receive
`TValue?`; failures propagate converted). Conversions: `ex.ToResult()` (exception → mapped failure),
`validationResults.ToResult()` (400 "One or more validation errors occurred."), `Func<T>.Try()`,
`task.TryAsync()`. Errors/headers/extensions keys are case-insensitive; `Add` to an existing key appends values.

---

## 7. Correlation, MemoryAwareCache, TextCryptography

**Correlation (`X-Correlation-Id`)**

```csharp
// registration: see §1 (AddXEventContextAccessor + AddXEventContextMiddleware + Configure<EventContextOptions>)
public sealed record EventContextOptions   // namespace Microsoft.AspNetCore
{
    public string CorrelationIdHeaderName { get; set; } = "X-Correlation-Id";   // null, white space and "traceparent" throw ArgumentException
    public string CausationIdHeaderName { get; set; } = "X-Causation-Id";
}
public interface ICorrelationContextAccessor { CorrelationContext Current { get; } }        // namespace System
public readonly record struct CorrelationContext { public string? CorrelationId { get; init; } public string? CausationId { get; init; } }

app.MapGet("/whoami", (ICorrelationContextAccessor ctx) => Result.Success(ctx.Current.CorrelationId ?? ""));
```

Per request: correlation = first value of the header, else the trace id of `Activity.Current` (32 hex), else a new GUID (`N`);
always **echoed** in the response under the same header. Causation = header or null (not echoed). Values > 100 chars or outside visible ASCII are ignored.
`accessor.BeginScope(new CorrelationContext { … })` (extension, requires `AsyncLocalCorrelationContextAccessor`) opens a
scope manually (background work). Without Xpandables.Events: `services.AddSingleton<AsyncLocalCorrelationContextAccessor>()`
+ `services.AddSingleton<ICorrelationContextAccessor>(sp => sp.GetRequiredService<AsyncLocalCorrelationContextAccessor>())`.

**MemoryAwareCache** (`System`; values held by **weak reference** — collected when nothing else references them, so
it is a GC-friendly memo, not a store; do not keep must-survive state such as a revoked-token set in it):

```csharp
public sealed class MemoryAwareCache<TKey, TValue> : IDisposable where TKey : notnull where TValue : class
public MemoryAwareCache(TimeProvider? timeProvider = null)                               // sweeps collected entries every 5 min
public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge)                        // zero/negative interval: no sweep; maxAge checked on every read
public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge, TimeProvider timeProvider)
public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)    // one factory run per key; a throwing factory stores nothing
public TValue AddOrUpdate(TKey key, TValue value)
public bool TryGetValue(TKey key, out TValue? value)            // a read never returns an entry older than maxAge; the sweep removes expired ones
public void Clear();  public void Dispose();

builder.Services.AddSingleton(sp => new MemoryAwareCache<Guid, UserDto>(
    TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), sp.GetRequiredService<TimeProvider>()));
UserDto dto = cache.GetOrAdd(id, key => LoadUser(key));
```

**TextCryptography** (`System`, static):

```csharp
public const int DefaultPasswordIterations = 600_000;
public const int MinPasswordIterations = 100_000;
public static string HashPassword(string password, int iterations = DefaultPasswordIterations) // 100 000..10 000 000, else ArgumentOutOfRange; an empty password → ArgumentException
public static bool VerifyPassword(string password, string passwordHash)                          // constant time; FormatException on a malformed hash
public static EncryptedValue Encrypt(string value, string key)                                   // AES-256-GCM, PBKDF2 key
public static string Decrypt(EncryptedValue encrypted, string key)                                // CryptographicException on wrong key/tamper
public static string GenerateSalt(int length = 32)

string hash = TextCryptography.HashPassword(password, iterations: 100_000); // "pbkdf2-sha256$100000$<salt>$<hash>"
bool ok = TextCryptography.VerifyPassword(password, hash);                   // reads the count from the hash
```

Each hash/verify costs the full iteration count (CPU-bound, synchronous): under load gate it (e.g. a
`SemaphoreSlim(Environment.ProcessorCount)`) so it does not starve other requests.

---

## 8. JSON source generation for AOT

The app context must list (copy of the probe's pattern):

```csharp
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
// 1. every request body type
[JsonSerializable(typeof(RegisterAccount))]
[JsonSerializable(typeof(TokenRequest))]
// 2. every value written in a success (the T of each Result<T>)
[JsonSerializable(typeof(AccountDto))]
[JsonSerializable(typeof(TokenResponse))]
// 3. every Result / Result<T> an endpoint DECLARES as its return type (also inside Task<>/ValueTask<>):
//    the RDG asks for that metadata when it builds the endpoint, even though the filter never serializes a Result
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Result<AccountDto>))]
[JsonSerializable(typeof(Result<TokenResponse>))]
[JsonSerializable(typeof(Result<DateTimeOffset>))]
// 4. each paged endpoint: the item type AND the declared IAsyncPagedEnumerable<T>
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(IAsyncPagedEnumerable<UserDto>))]
internal sealed partial class AppJsonContext : JsonSerializerContext;
```

Insert it first in the HTTP chain: `AddXJsonSerializerOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default))`.

Not needed in your context: `ProblemDetails`/`HttpValidationProblemDetails` (ASP.NET source-generates them),
`ElementCollection`/`ElementEntry` (added by `AddXJsonSerializerOptions`), `Pagination` (written without metadata),
`string` values (written as text). `DateOnly`/`TimeOnly` are native. `Optional<T>` in payloads: add
`OptionalJsonConverterFactory` (e.g. `o.SerializerOptions.Converters.Add(new OptionalJsonConverterFactory())`, or
`[JsonSourceGenerationOptions(Converters = [typeof(OptionalJsonConverterFactory)])]`); converters for each named
`Optional<X>` are generated (module initializer); unnamed closed forms need `OptionalJsonConverters.Register<X>()`.

Symptoms: a missing declared-return-type entry fails **all** endpoints at startup; a missing value type fails that
response (500).

---

## 9. Gotchas checklist

- `using System.Handlers.Generated;` or `AddX{Assembly}Handlers` won't resolve. The name follows the **assembly name**
  (`<AssemblyName>` / project file name), not the root namespace.
- `IRequiresValidation` type with no attributes and no validator class in its assembly → build error `XVA004`. The
  run-time `InvalidOperationException` applies when `AddX{Assembly}Validators()` of the type's own assembly is not
  called, when `XVA004` is suppressed, and for generic or inaccessible validated types.
- Record positional attributes: `[property: Required]`.
- Endpoint validation needs `AddXResultEndpointValidator()` + `.WithXValidationSupport()`; mediator validation needs
  `IRequiresValidation` on the request + `UseXResultMiddleware()` (exception → 400).
- `DataUnitOfWork` needs an `IDataUnitOfWork` registration; a failed `Result` is not committed.
- Route class ctor: singletons only. Scoped services → handler lambda parameters.
- `WithHeader`/`WithExtension`/`WithLocation`/`WithTitle` return `Result` — don't return their value from a lambda
  declared/inferred as `Result<T>`; use a typed variable.
- Lambdas must be inline in `Map*` (RDG002 otherwise).
- Paged: `ToAsyncPagedEnumerable()` with no args materializes the whole source to count it.
- `CreateSlimBuilder` omits regex route constraints and HTTPS config; `{id:guid}` is fine.
- Publish: `dotnet publish -r linux-x64 -c Release -p:TrimmerSingleWarn=false`; gate = zero IL2xxx/IL3xxx/X* warnings.

