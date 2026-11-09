# System.Rests + local 10.1.0 packaging: cheat sheet

Sources: `System.Rests/*.cs`, `System.Rests/README.md`, `System.Rests.Tests`, `System.Generators/README.md`,
`System.Net/Results/*.cs`, `System.Net/Collections/ElementCollection.cs`, root `Directory.Build.props`,
`Directory.Packages.props`, `nuget.config`, `global.json`, `AotProbe*/*.csproj`, `.superpowers/sdd/net-benchmarks/aotprobe.sh`,
and the nuspecs inside `C:\Users\Kamersoft\Software\Nugets\*.10.1.0.nupkg`. Signatures below are copied from the source.

---

# PART A: System.Rests

Package `Xpandables.Rests`, assembly `Xpandables.Rests.dll`, namespace **`System.Rests`**.
DI extensions are in **`Microsoft.Extensions.DependencyInjection`** (`IRestsExtensions`, plus `NetServiceCollectionExtensions` from Xpandables.Net).
`Result` is in **`System.Results`**, `ElementCollection`/`ElementEntry` in **`System.Collections`**,
`Pagination`/`IAsyncPagedEnumerable<T>` in **`System.Collections.Generic`**, `IJsonSerializerContext` in **`System`**.

## A1. Core contracts (exact)

```csharp
public interface IRestClient
{
    HttpClient HttpClient { get; }   // owned by IHttpClientFactory: never dispose
    Task<RestResponse> SendAsync<TRestRequest>(TRestRequest request, CancellationToken cancellationToken = default)
        where TRestRequest : IRestRequest;
}

public interface IRestRequest
{
    string Name => GetType().Name;   // used in logs; a public `string Name` property on your request IMPLEMENTS it
    Type? ResultType => default;
}
public interface IRestRequestResult<TResult> : IRestRequestResult where TResult : notnull { /* ResultType => typeof(TResult) */ }
public interface IRestRequestStream<TResult> : IRestRequestStream where TResult : notnull { }        // IAsyncEnumerable<TResult?>
public interface IRestRequestStreamPaged<TResult> : IRestRequestStreamPaged where TResult : notnull { } // IAsyncPagedEnumerable<TResult?>
```

Value interfaces (`IRestRequestTypes.cs`), each `: IRestRequest`:

```csharp
public interface IRestPathString          { IDictionary<string, string> GetPathString(); }
public interface IRestQueryString         { IDictionary<string, string?>? GetQueryString(); }      // null values omitted
public interface IRestHeader              { IReadOnlyCollection<ElementEntry> GetHeaders(); string? GetHeaderModelName() => null; }
public interface IRestCookie              { IDictionary<string, object?> GetCookieHeaderValue(); }
public interface IRestBasicAuthentication { AuthenticationHeaderValue GetAuthenticationHeaderValue(); } // ANY scheme, e.g. Bearer
public interface IRestString              { object GetStringContent() => this; }  // JSON body; DEFAULT = the request itself
public interface IRestPatch               { Collection<IPatchOperation> PatchOperations { get; } }
public interface IRestByteArray           { ByteArrayContent GetByteArrayContent(); }
public interface IRestStream              { StreamContent GetStreamContent(); }
public interface IRestFormUrlEncoded      { FormUrlEncodedContent GetFormUrlEncodedContent(); }
public interface IRestMultipart           { MultipartFormDataContent GetMultipartContent(); }
```

## A2. Attributes (exact defaults from `RestAttribute.cs`)

```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = true)]
public class RestAttribute : Attribute
{
    public string Path { get; init; } = "/";
    public Location Location { get; init; } = Location.Body;          // RestSettings.Location ([Flags])
    public Method Method { get; init; } = Method.POST;
    public BodyFormat BodyFormat { get; init; } = BodyFormat.String;
    public string ContentType { get; init; } = MediaTypeNames.Application.Json;
    public string Accept { get; init; } = MediaTypeNames.Application.Json;
    public bool IsSecured { get; init; }
    public string Scheme { get; init; } = "Bearer";
}
```

| Attribute (ctor `(string path)`) | Method | Differs from defaults |
|---|---|---|
| `[RestPost]` | POST | **`IsSecured = true`** |
| `[RestGet]` | GET | **`Location = Location.Query`** |
| `[RestPut]` | PUT | **`IsSecured = true`** |
| `[RestDelete]` | DELETE | **`IsSecured = true`** |
| `[RestPatch]` | PATCH | `IsSecured = true`, `ContentType = application/json-patch+json` |
| `[RestHead]` / `[RestOptions]` / `[RestTrace]` / `[RestConnect]` | ... | none |

```csharp
public static class RestSettings
{
    public enum Method { GET, POST, PUT, DELETE, HEAD, PATCH, OPTIONS, TRACE, CONNECT }
    [Flags] public enum Location { Body = 1, Query = 2, Path = 4, Header = 8, Cookie = 16, BasicAuth = 32 }
    public enum BodyFormat { String, ByteArray, Multipart, Stream, FormUrlEncoded }
}
```

**Location rules** (checked once per request type, `RestConfigurationException` on mismatch):
- every implemented value interface needs its flag: `IRestPathString`->`Path`, `IRestQueryString`->`Query`,
  `IRestHeader`->`Header`, `IRestCookie`->`Cookie`, `IRestBasicAuthentication`->`BasicAuth`, body interface->`Body`;
- `Path`, `Header`, `Cookie`, `BasicAuth` flags need their interface; `Query`/`Body` may be present without one;
- at most one body interface.
- Setting `Location` REPLACES the attribute default: a GET with path + query + bearer is
  `Location = Location.Path | Location.Query | Location.BasicAuth`.

## A3. Defining requests (attribute + generator)

Requests must be `partial` (and every containing type). The `RestRequestGenerator` (Xpandables.Generators, flows with
the package) emits a partial implementing `IRestAttributeBuilder` (`RestAttribute Build(IServiceProvider)`, one static
instance per type) and, for stream requests, `IRestStreamDeserializer<T>` / `IRestStreamPagedDeserializer<T>`.
Not partial -> analyzer error **XRR005** (code fix "Make partial"). Others: XRR001 attribute not rebuildable,
XRR002 `file`-local type, XRR003 inaccessible stream element type, XRR004 several `[Rest...]` attributes.

```csharp
using System.Net.Http.Headers;
using System.Rests;
using System.Text.Json.Serialization;
using static System.Rests.RestSettings;

// Public endpoint: POST is secured by default -> turn it off, else "Authorization: Bearer" (no token) is sent.
[RestPost("/accounts", IsSecured = false)]
public sealed partial record RegisterRequest(RegisterBody Body) : IRestRequestResult<AccountDto>, IRestString
{
    public object GetStringContent() => Body;          // body = the DTO, not the request record
}

[RestPost("/auth/token", IsSecured = false)]
public sealed partial record TokenRequest(TokenBody Body) : IRestRequestResult<TokenDto>, IRestString
{
    public object GetStringContent() => Body;
}

// Bearer per request (per virtual user): IRestBasicAuthentication sends the header as given, whatever the scheme.
[RestGet("/users/{id}", Location = Location.Path | Location.BasicAuth)]
public sealed partial record GetUserRequest(Guid Id, string Token)
    : IRestRequestResult<UserDto>, IRestPathString, IRestBasicAuthentication
{
    public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = Id.ToString() };
    public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

// Path + no body, secured verb (POST default IsSecured=true; credentials already set -> sent as is).
[RestPost("/users/{id}/friend-request", Location = Location.Path | Location.BasicAuth)]
public sealed partial record SendFriendRequest(Guid Id, string Token)
    : IRestRequest, IRestPathString, IRestBasicAuthentication
{
    public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = Id.ToString() };
    public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}

// Query string + bearer; paged JSON body {"items":[...],"pagination":{...}}.
[RestGet("/users", Location = Location.Query | Location.BasicAuth)]
public sealed partial record ListUsersRequest(int PageSize, string? After, string Token)
    : IRestRequestStreamPaged<UserDto>, IRestQueryString, IRestBasicAuthentication
{
    public IDictionary<string, string?>? GetQueryString() => new Dictionary<string, string?>
    {
        ["pageSize"] = PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["after"] = After                                   // null -> omitted
    };
    public AuthenticationHeaderValue GetAuthenticationHeaderValue() => new("Bearer", Token);
}
// Path + JSON body + bearer: Location = Location.Path | Location.Body | Location.BasicAuth, plus IRestString.
```

Gotchas:
- `IRestString` default body is **the request itself** serialized with its runtime-type metadata: a `Token` property
  would be serialized into the body. Override `GetStringContent()` (as above) or mark it `[JsonIgnore]`.
- A body type without JSON metadata -> `RestConfigurationException` on first send (naming the type).
- A record parameter named `Name` implements `IRestRequest.Name` and its VALUE becomes the request name in logs.
- `{key}` replacement is case-insensitive and percent-encoded; query values are URL-encoded, null omitted.
- Path resolution: `HttpClient.BaseAddress` + relative path. A leading `/` resets to the base's root, so keep BaseAddress
  without a path segment (`http://api:8080/`).

## A4. Fluent builder (no type, no generator)

```csharp
public static class RestRequestBuilder   // namespace System.Rests
{
    public static RequestBuilder Create();                                                 // -> IRestRequest
    public static ResultRequestBuilder<TResult> Create<TResult>() where TResult : notnull; // -> IRestRequestResult<TResult>
    public static StreamRequestBuilder<TResult> CreateStream<TResult>() where TResult : notnull;
    public static StreamPagedRequestBuilder<TResult> CreateStreamPaged<TResult>() where TResult : notnull;
    // extension methods on TBuilder : RestRequestBuilderBase, each returns the builder:
    // Get/Post/Put/Delete/Patch/Head/Options/Trace/Connect(string path) | (Func<IServiceProvider, string> pathFactory)
    // WithPathParameter(string key, string value), WithPathParameters(IDictionary<string, string>)
    // WithQueryParameter(string key, string? value), WithQueryParameters(IDictionary<string, string?>)
    // WithHeaders(ElementCollection headers, string? modelName = null) | (Func<IServiceProvider, ElementCollection>, string? = null)
    // WithBody<TBuilder, TBody>(TBody body), WithContentType(string), WithAccept(string), WithScheme(string)
    // WithCookie(string key, object? value)
    // RequiresAuthentication(AuthenticationHeaderValue) | (Func<IServiceProvider, AuthenticationHeaderValue>) | (string scheme, string parameter)
    // RequiresAuthorization()   // secured, header filled by RestAuthorizationHandler
}
```

```csharp
IRestRequestResult<UserDto> req = RestRequestBuilder.Create<UserDto>()
    .Get("/users/{id}")
    .WithPathParameter("id", id.ToString())
    .RequiresAuthentication("Bearer", token)      // credentials with parameter: sent as is, handler not called
    .Build();                                     // immutable; InvalidOperationException if method/path missing

IRestRequest create = RestRequestBuilder.Create()
    .Post("/users/{id}/friend-request")
    .WithPathParameter("id", id.ToString())
    .RequiresAuthentication("Bearer", token)
    .Build();
```

Builder requests compute their location (GET/DELETE/HEAD/OPTIONS/TRACE -> Query) and are not location-checked.
A builder request is NOT secured unless `RequiresAuthentication`/`RequiresAuthorization` is called (unlike `[RestPost]`).

## A5. DI registration (exact signatures, `IRestsExtensions`)

```csharp
IHttpClientBuilder AddXRestClient(this IServiceCollection services, Action<IServiceProvider, HttpClient> configureClient);
IHttpClientBuilder AddXRestClient(this IServiceCollection services, string name, Action<IServiceProvider, HttpClient> configureClient);
IHttpClientBuilder AddXRestClient<TRestClient>([string name,] Action<IServiceProvider, HttpClient> configureClient) where TRestClient : class, IRestClient;
IHttpClientBuilder AddXRestClient<TRestClientService, TRestClient>([string name,] Action<IServiceProvider, HttpClient> configureClient)
    where TRestClientService : class, IRestClient where TRestClient : class, TRestClientService;
IHttpClientBuilder AddXRestClientWithResilience(...same four shapes...);   // + AddResilienceHandler("RestClientResilience", ...)
IServiceCollection ConfigureXRestClientOptions(this IServiceCollection services, Action<RestClientOptions> configure);   // ConfigureAll: every name, in registration order
IServiceCollection ConfigureXRestClientOptions(this IServiceCollection services, string name, Action<RestClientOptions> configure);   // one named client; its options start from the shared ones
IServiceCollection AddXRestRequestComposers(this IServiceCollection services);   // 11 composers, NOT added by AddXRestClient
IServiceCollection AddXRestResponseComposers(this IServiceCollection services);  // 6 composers, NOT added by AddXRestClient
IServiceCollection AddXRestRequestInterceptor<TInterceptor>(this IServiceCollection services);   // transient
IServiceCollection AddXRestResponseInterceptor<TInterceptor>(this IServiceCollection services);  // transient
IServiceCollection AddXRestAcceptLanguage(this IServiceCollection services);
IServiceCollection AddXRestAttributeProvider() / AddXRestRequestFactory() / AddXRestResponseFactory();  // added by AddXRestClient* when absent
// Xpandables.Net (NetServiceCollectionExtensions):
IServiceCollection AddXJsonSerializerContext(this IServiceCollection services);   // DefaultJsonSerializerContext(JsonSerializerOptions)
IServiceCollection AddXJsonSerializerContext<TJsonSerializerContext>(this IServiceCollection services) where TJsonSerializerContext : class, IJsonSerializerContext;
```

`AddXRestClient` = `AddHttpClient<IRestClient, RestClient>(configureClient)`: typed client, transient, handlers pooled.
The named overloads (`AddXRestClient(name, ...)`, `AddXRestClientWithResilience(name, ...)`) register the client keyed by `name` only, with no typed client: resolve it with `GetRequiredKeyedService<IRestClient>(name)` or `[FromKeyedServices(name)]`. `ConfigureXRestClientOptions(name, configure)` configures it; its options start from the shared ones (`ConfigureXRestClientOptions(configure)`, a `ConfigureAll` that runs for every name in registration order: register it first and make it assign values). A retried method of a named client that inherits a shared `Retry` shares `Timeout` between its attempts: set `PerAttemptTimeout`, or `Retry = null`, when one attempt may use the whole budget.
`RestClient` ctor (for custom clients):
`RestClient(IRestRequestFactory requestBuilder, IRestResponseFactory responseBuilder, HttpClient httpClient, IRestAttributeProvider attributeProvider, IServiceProvider serviceProvider, IOptions<RestClientOptions>? options = null, ILogger<RestClient>? logger = null)`.

### Console (load client) setup, copy-paste

```csharp
using System.Net;
using System.Rests;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RegisterBody))]
[JsonSerializable(typeof(TokenBody))]
[JsonSerializable(typeof(AccountDto))]
[JsonSerializable(typeof(TokenDto))]
[JsonSerializable(typeof(UserDto))]          // also the element type of stream / paged requests
internal sealed partial class LoadJsonContext : JsonSerializerContext;

var services = new ServiceCollection();
services.AddSingleton(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = LoadJsonContext.Default });
services.AddXJsonSerializerContext();       // IJsonSerializerContext over the JsonSerializerOptions singleton
services.AddXRestRequestComposers();
services.AddXRestResponseComposers();
services.ConfigureXRestClientOptions(o =>
{
    o.Timeout = TimeSpan.FromSeconds(120);   // whole send incl. retries (default 30 s) -> 408 on expiry
    o.EnableLogging = false;                 // default true: one Information entry per request + response
});
services
    .AddXRestClient((_, http) =>
    {
        http.BaseAddress = new Uri(Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:8080/");
        http.Timeout = TimeSpan.FromSeconds(120);   // HttpClient default 100 s, also maps to 408
    })
    .UseSocketsHttpHandler((handler, _) =>
    {
        handler.MaxConnectionsPerServer = 1024;           // default int.MaxValue: bound it to avoid port exhaustion
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
        handler.PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1);
        handler.ConnectTimeout = TimeSpan.FromSeconds(15);
        handler.EnableMultipleHttp2Connections = true;
    })
    .RemoveAllLoggers();                                   // drop IHttpClientFactory's per-request logging handlers

using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
IRestClient client = provider.GetRequiredService<IRestClient>();   // HttpClient is thread-safe: share across users
```

(`UseSocketsHttpHandler(Action<SocketsHttpHandler, IServiceProvider>)` and `RemoveAllLoggers()` verified in the
Microsoft.Extensions.Http 10 XML doc.) Without the composers or without `IJsonSerializerContext`, `SendAsync` throws `RestConfigurationException` before sending.
`AddHttpClient` calls `AddLogging()`/`AddOptions()` itself: no extra package for a bare `ServiceCollection`.

## A6. Options (exact, `RestClientOptions.cs`)

```csharp
public sealed class RestClientOptions
{
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);   // > 0 and <= ~49.7 days, or Timeout.InfiniteTimeSpan (no budget of its own)
    public TimeSpan? PerAttemptTimeout { get; set; }
    public TimeSpan AttemptTimeout { get; }   // PerAttemptTimeout, else Timeout / (MaxRetryAttempts + 1), min 1 s; infinite when Timeout is infinite and PerAttemptTimeout is not set
    public RestRetryOptions? Retry { get; set; }                // null = no retry
    public RestCircuitBreakerOptions? CircuitBreaker { get; set; }
    public bool EnableLogging { get; set; } = true;
    public LogLevel LogLevel { get; set; } = LogLevel.Information;
    public bool LogRequestBody { get; set; }
    public bool LogResponseBody { get; set; }
    public int MaxLoggedBodyLength { get; set; } = 4096;
}
public sealed class RestRetryOptions
{
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);   // caps Retry-After too
    public bool UseExponentialBackoff { get; set; } = true;
    public double JitterFactor { get; set; } = 0.2;
    public ImmutableArray<string> RetryableMethods { get; init; } = ["GET","HEAD","OPTIONS","TRACE","PUT","DELETE"];
    public ImmutableArray<int> RetryableStatusCodes { get; init; } = [408, 429, 500, 502, 503, 504];
}
public sealed class RestCircuitBreakerOptions
{
    public double FailureRatio { get; set; } = 0.1;
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);
    public int MinimumThroughput { get; set; } = 10;
}
```

Resilience only applies with `AddXRestClientWithResilience(...)`. Retry handles the status list and exceptions (never a
cancellation), only for `RetryableMethods` (POST/PATCH excluded by default), and honours the server's `Retry-After`
(delta or date, clamped to `MaxDelay`). A per-attempt timeout applies to a retried method (`AttemptTimeout`), `PerAttemptTimeout` to every method; it is added only when `Retry` or `PerAttemptTimeout` is set.
Rejections: open circuit -> 503, per-attempt timeout -> 504, overall timeout -> 408.
**409 is not retried** by the pipeline: an application-level "retry on concurrency 409" belongs in the load client (A8).
For a load test measuring the API, keep resilience off (plain `AddXRestClient`) so every failure is counted.

## A7. Sending and reading responses

```csharp
public sealed class RestResponse : Response          // Response : Disposable (always `using`)
{
    public required Result Result { get; init; }
    public RestResponse<TResult> ToRestResponse<TResult>();   // transfers ownership, keeps headers/extensions
    public RestResponse<object> ToRestResponse();
}
public sealed class RestResponse<TValue> : Response { public required Result<TValue> Result { get; init; } }
// Response: public required Version Version { get; init; }  public string? ReasonPhrase { get; init; }
public static RestResponse<TResult> ToRestResponseValidated<TResult>(this RestResponse response, bool throwOnMismatch = true);
```

`Result` (namespace `System.Results`, class): `bool IsSuccess`, `bool IsFailure`, `HttpStatusCode StatusCode`,
`string? Title`, `string? Detail`, `Uri? Location`, `ElementCollection Errors`, `ElementCollection Headers`,
`ElementCollection Extensions`, `bool HasHeaders/HasErrors/HasExtensions`, `Exception? Exception`,
`object? GetObjectValue()`, `bool TryGetValue<TValue>(out TValue? value)`. `Result<TValue> : Result` adds `TValue Value`.

```csharp
using RestResponse<TokenDto> r = (await client.SendAsync(new TokenRequest(body), ct)).ToRestResponse<TokenDto>();
if (r.Result.IsSuccess)
{
    string token = r.Result.Value!.AccessToken;
}
else
{
    int status = (int)r.Result.StatusCode;             // server status, or 408/499/502/503/504 raised by the client
    string? title = r.Result.Title;                    // problem details "title"
    string? detail = r.Result.Detail;                  // problem details "detail"
    ElementCollection errors = r.Result.Errors;        // problem details "errors" (validation)
    Exception? ex = r.Result.Exception;                // HttpRequestException(StatusCode) carrying <= MaxLoggedBodyLength chars of body
}
```

Outcomes (`SendAsync` never throws for an HTTP outcome):

| Situation | Result |
|---|---|
| 2xx + body, `IRestRequestResult<T>` | success, `T` deserialized; body not a `T` -> failure **502** with `JsonException` |
| 204 or empty body | success, no value |
| 2xx + body, plain `IRestRequest` | value = body `string` (or `Stream` for binary media types) |
| non-2xx | failure with that status; body parsed as problem details; headers copied |
| client `Timeout` / `HttpClient.Timeout` / `ConnectTimeout` | **408**, `TimeoutException` |
| unreachable (DNS, connect, TLS) | **503**, `HttpRequestException` |
| failed after reaching server | **502** |
| interceptor `IsAborted = true` | **499**, `OperationCanceledException` |
| caller token cancelled | **throws** `OperationCanceledException` |
| misconfiguration | **throws** `RestConfigurationException` |

Problem details parsing (`string.ToResult()` in Xpandables.Net): known members `type`, `title`, `status`, `detail`,
`instance` (-> `Location`), `errors` (-> `Errors`); **every other member becomes an `Extensions` entry**: strings as is,
numbers/booleans/objects as raw JSON text (`"retryable": true` -> `"true"`), arrays as multiple values.
The status of the failure is always the HTTP status (`WithStatusCode(response.StatusCode)`).

Paged / streamed:

```csharp
using RestResponse resp = await client.SendAsync(new ListUsersRequest(20, after, token), ct);
if (resp.Result.GetObjectValue() is IAsyncPagedEnumerable<UserDto?> page)
{
    await foreach (UserDto? u in page.WithCancellation(ct)) { /* ... */ }   // enumerate BEFORE disposing resp
    Pagination p = await page.GetPaginationAsync(ct);   // TotalCount, PageSize, CurrentPage, ContinuationToken
}
```

A paged body must be an object `{"items":[...],"pagination":{...}}` (either order); an array root throws `JsonException`
on enumeration; an empty body is an empty page; a 204 has no value (test the pattern). Only the element type needs JSON metadata.

## A8. Response headers (Retry-After) and a 409 retry loop

`Result.Headers` holds the HTTP **response headers** (not content headers), copied as raw strings, case-insensitive keys.
Failures raised by the client (timeout, transport, abort) carry **no** headers.

```csharp
// ElementCollection (System.Collections) lookups:
//   string? TryGetStringEntry(string key)    StringValues TryGetStringValues(string key)
//   bool TryGetEntry(string key, out ElementEntry? entry)    bool ContainsKey(string key)    ElementEntry? this[string key]
static TimeSpan? RetryAfter(Result result) =>
    result.Headers.TryGetStringEntry("Retry-After") is { } v
        ? int.TryParse(v, out int s) ? TimeSpan.FromSeconds(s)
          : DateTimeOffset.TryParse(v, out DateTimeOffset d) ? d - DateTimeOffset.UtcNow : null
        : null;

static bool IsRetryable(Result result) =>
    result.StatusCode == HttpStatusCode.Conflict
    && result.Extensions.TryGetStringEntry("retryable") is "true";

async Task<RestResponse> SendWithConcurrencyRetry<TReq>(IRestClient client, Func<TReq> make, CancellationToken ct)
    where TReq : IRestRequest
{
    for (int attempt = 0; ; attempt++)
    {
        RestResponse resp = await client.SendAsync(make(), ct);
        if (attempt >= 5 || !IsRetryable(resp.Result)) return resp;   // caller disposes
        TimeSpan wait = RetryAfter(resp.Result) ?? TimeSpan.Zero;
        resp.Dispose();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
    }
}
```

## A9. Authentication options

1. **Per request (recommended for many users)**: `IRestBasicAuthentication` + `Location.BasicAuth`, or builder
   `RequiresAuthentication("Bearer", token)`. A header with a parameter is kept; the request is not passed to any handler.
2. **Secured + handler**: `IsSecured = true` (default on POST/PUT/DELETE/PATCH) and no credentials -> the message is
   flagged and given `Authorization: <Scheme>` without parameter; a `RestAuthorizationHandler` fills it in:

```csharp
public abstract class RestAuthorizationHandler : HttpClientHandler
{
    protected abstract Task ApplySecurityAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}
public sealed class BearerTokenHandler : RestAuthorizationHandler
{
    private readonly ITokenProvider _tokens;
    public BearerTokenHandler(ITokenProvider tokens)
    {
        _tokens = tokens;
        MaxConnectionsPerServer = 1024;   // it IS the primary handler (HttpClientHandler)
    }
    protected override async Task ApplySecurityAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _tokens.GetTokenAsync(cancellationToken));
}
services.AddTransient<BearerTokenHandler>();
services.AddXRestClient((_, c) => c.BaseAddress = new Uri("http://api:8080/")).ConfigurePrimaryHttpMessageHandler<BearerTokenHandler>();
```

   It is an `HttpClientHandler` used as **primary** handler, created/pooled by `IHttpClientFactory` outside the caller
   scope, so it cannot know "which virtual user": unsuitable for a multi-user load test. It also replaces
   `UseSocketsHttpHandler`; set `MaxConnectionsPerServer` on it instead (or via
   `ConfigurePrimaryHttpMessageHandler((h, _) => ((HttpClientHandler)h).MaxConnectionsPerServer = 1024)` after it).
3. **Custom header**: `IRestHeader` + `Location.Header` (`ElementEntry(key, value)`), or a request interceptor:

```csharp
public sealed class CorrelationInterceptor : IRestRequestInterceptor
{
    public int Order => 0;
    public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
    {
        context.Message.Headers.TryAddWithoutValidation("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        return ValueTask.CompletedTask;
    }
}
services.AddXRestRequestInterceptor<CorrelationInterceptor>();
```

`RestRequestContext`: `RestAttribute Attribute`, `IRestRequest Request`, `HttpRequestMessage Message`, `bool IsAborted`,
`IServiceProvider? Services`. Interceptors are transient and resolved per request from the caller's services.
Pitfall: a `[RestPost]`/`[RestPut]`/`[RestDelete]` without credentials and without a handler is sent with a bare
`Authorization: Bearer` -> set `IsSecured = false` on public endpoints.

## A10. JSON / AOT checklist

- One source-generated `JsonSerializerContext` listing every body type, result type, stream/paged element type and
  non-primitive patch value; register `JsonSerializerOptions` (with `TypeInfoResolver` or `TypeInfoResolverChain`) as a
  singleton, then `AddXJsonSerializerContext()`. `DefaultJsonSerializerContext` throws if the options have no resolver.
- Use `JsonSerializerDefaults.Web` (camelCase, case-insensitive) to match ASP.NET Core APIs; the tests do
  `new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = MyContext.Default }`.
- Library types you serialize yourself: `ElementCollectionContext.Default`, `ElementEntryContext.Default`,
  `OptionalJsonContext.Default`, `PatchOperationJsonContext.Default` (add to the chain when needed).
- Requests `partial`; the generator runs from the package (analyzer in `analyzers/dotnet/cs`). Needs SDK >= 10.0.400
  (Roslyn 5.9); older SDK -> CS8032 and nothing generated (requests then fail at send with `RestConfigurationException`).
- Nothing in Rests uses reflection; `PublishAot=true` on the client is supported (AotProbe exercises Rests).

---

# PART B: packaging and consumption of the local 10.1.0 packages

## B1. Package ids (`<PackageId>` in each csproj) and their Xpandables dependencies (from the 10.1.0 nuspecs)

| Project | PackageId | Xpandables deps (nuspec) | Brings Generators |
|---|---|---|---|
| System.Generators | `Xpandables.Generators` | none (analyzer-only: `analyzers/dotnet/cs/Xpandables.Generators.dll` + `.CodeFixes.dll`) | itself |
| System.Net | `Xpandables.Net` | Generators (`include="All"`) | yes, direct |
| System.AsyncPaged | `Xpandables.AsyncPaged` | none (its Generators ref is `PrivateAssets="all"`) | **no** |
| System.Rests | `Xpandables.Rests` | AsyncPaged, Net, Generators(All); MS.Extensions.Http, .Http.Resilience | yes, direct |
| System.Handlers | `Xpandables.Handlers` | AsyncPaged, Net, Generators(All) | yes |
| System.Data | `Xpandables.Data` | AsyncPaged, Generators(All) | yes |
| System.Events | `Xpandables.Events` | Data, Net, Generators(All) | yes |
| System.Validations | `Xpandables.Validations` | Generators(All) | yes |
| AspNetCore.Net | `Xpandables.AspNetCore.Net` | Data, Events, Handlers, Validations, Generators(All) | yes |
| AspNetCore.AsyncPaged | `Xpandables.AspNetCore.AsyncPaged` | AspNetCore.Net | yes, transitively |
| AspNetCore.Mvc | `Xpandables.AspNetCore.Mvc` | AspNetCore.Net (not AOT) | yes, transitively |
| System.EntityFramework | `Xpandables.EntityFramework` | none (EF Core only; not AOT) | **no** |

Verified by restoring scratch projects against the local folder and resolving analyzers
(`dotnet msbuild -t:ResolveLockFileAnalyzers -getItem:Analyzer`): `Xpandables.Rests` and
`Xpandables.AspNetCore.AsyncPaged` (through the `exclude="Build,Analyzers"` edge to AspNetCore.Net) both get
`Xpandables.Generators.dll` + `.CodeFixes.dll`; `Xpandables.AsyncPaged` and `Xpandables.EntityFramework` get none.
A project referencing only those two (or none) adds `<PackageReference Include="Xpandables.Generators" PrivateAssets="all" />`.

**What a consumer adds**: only the top-level packages. Load client: `Xpandables.Rests` (brings Net, AsyncPaged,
Generators, M.E.Http, M.E.Http.Resilience, M.E.DependencyInjection). API: `Xpandables.AspNetCore.Net` +
`Xpandables.AspNetCore.AsyncPaged` (+ `Xpandables.Rests` only if it calls out). Shared contracts project needing only
`[JsonSerializable]` DTOs: no Xpandables package, or `Xpandables.Rests` if the request records live there (then it gets
the generator; the requests must be `partial`).

## B2. How the nupkgs are produced (root `Directory.Build.props`)

- `XpandablesShipped` = true for every project whose name does NOT end with `.Tests`, `.IntegrationTests`,
  `.Benchmarks` and does NOT start with `AotProbe`. **A `Samples/Social.Api` or `Social.LoadTest` project would be
  "shipped".**
- Shipped => `Version 10.1.0`, Company/Authors, `GenerateDocumentationFile`, `SignAssembly` with `Xpandables.Net.snk`,
  `EnforceCodeStyleInBuild`, `AnalysisMode All`, `WarningLevel 9999`, `CheckForOverflowUnderflow`,
  **`TreatWarningsAsErrors true`**, NoWarn CA1034;CA1812;CS1106, package metadata, `IncludeSymbols` (snupkg),
  `EnablePackageValidation`, **`PackageOutputPath $(MSBuildThisFileDirectory)..\Nugets`**,
  `IsAotCompatible true` (except Generators, Generators.CodeFixes, EntityFramework, AspNetCore.Mvc),
  **`GeneratePackageOnBuild true` on Release** (unless set).
- Every project: `ImplicitUsings enable`, `Nullable enable`, `LangVersion latest`.
- `Directory.Build.targets`: packs `Xpandables.Net.png` and `README.md` for shipped packable projects.
- `Directory.Packages.props`: `ManagePackageVersionsCentrally=true`; versions e.g. Microsoft.Extensions.* 10.0.12,
  Microsoft.Extensions.Http.Resilience 10.10.0, Microsoft.Data.Sqlite 10.0.12, Npgsql 10.0.3.
- `nuget.config` (root): `<clear />`, only nuget.org, **packageSourceMapping `*` -> nuget.org**.
- `global.json`: SDK `10.0.401`, `rollForward latestFeature`, `allowPrerelease false` (the CLI finds it walking up,
  so it applies to Samples too; that is desirable: generators need SDK >= 10.0.400).
- `.editorconfig` (root = true) also applies to Samples `.cs` files (naming rules at warning level).

**Current state (checked)**: `C:\Users\Kamersoft\Software\Nugets\Xpandables.*.10.1.0.nupkg` are dated 2026-10-03 00:53,
before today's commits (package bumps 34720ead, `HashPassword(password, iterations)` 99209bdd): e.g. the packed
`Xpandables.Net.xml` has no `DefaultPasswordIterations`, and nuspecs still say Microsoft.Extensions 10.0.11.
**Re-pack before the Samples consume them.** The global cache `~/.nuget/packages/xpandables.*` currently holds only
10.0.11-10.0.15 (no 10.1.0 yet).

Re-pack (in the SDK container, per the repo's Docker rule; mount the Nugets folder because PackageOutputPath is
`/src/../Nugets` inside the container):

```bash
MSYS_NO_PATHCONV=1 docker run --rm \
  -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v "C:/Users/Kamersoft/Software/Nugets:/nugets" \
  -v xnet-nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet pack Xpandables.Net.slnx -c Release -o /nugets -p:GeneratePackageOnBuild=false
```

(`Xpandables.Net.slnx` excludes AotProbe*; tests and CodeFixes are `IsPackable=false`.)
Same version, new bits => **stale cache**: after every re-pack, delete `xpandables.*/10.1.0` from every packages folder
that restored them (`dotnet nuget locals global-packages --clear`, or remove the folders, or the Docker volume used by
the samples), otherwise restore silently reuses the old 10.1.0. Simplest: give the samples their own packages folder
(`<RestorePackagesPath>` in `Samples/Directory.Build.props`, or `NUGET_PACKAGES`) and clear only that.

## B3. Isolating `Samples/` from the library settings

MSBuild imports only the **nearest** `Directory.Build.props`, `Directory.Build.targets` and `Directory.Packages.props`
walking up from the project; a file in `Samples/` stops the walk (it does not chain unless it imports the parent).
NuGet configs, by contrast, are **merged** from every folder up to the drive root (closest wins; `<clear />` drops
what was inherited).

Without isolation a sample project would: be signed with the library snk, compile with `TreatWarningsAsErrors` +
`AnalysisMode All`, be versioned 10.1.0, **pack itself into `..\Nugets` on every Release build** (and Native AOT
publish refuses `GeneratePackageOnBuild`), require versionless `PackageReference`s (central management, NU1008 if a
Version is written), and fail restore with **NU1100** because the root source mapping sends `Xpandables.*` to nuget.org
(reproduced in a scratch copy of the layout).

`Samples/Directory.Build.props` (standalone, no import of the parent):

```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <GeneratePackageOnBuild>false</GeneratePackageOnBuild>
    <InvariantGlobalization>true</InvariantGlobalization>
    <!-- optional: own cache so a re-packed 10.1.0 is never shadowed by an old copy -->
    <RestorePackagesPath>$(MSBuildThisFileDirectory).packages</RestorePackagesPath>
  </PropertyGroup>
</Project>
```

`Samples/Directory.Build.targets`: `<Project />` (stops the root targets; the root one is inert anyway since
`XpandablesShipped` is not defined here, but an empty file makes the boundary explicit).

`Samples/Directory.Packages.props`:

```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="Xpandables.Net" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Rests" Version="10.1.0" />
    <PackageVersion Include="Xpandables.AspNetCore.Net" Version="10.1.0" />
    <PackageVersion Include="Xpandables.AspNetCore.AsyncPaged" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Data" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Events" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Handlers" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Validations" Version="10.1.0" />
    <PackageVersion Include="Xpandables.Generators" Version="10.1.0" />
    <PackageVersion Include="Npgsql" Version="10.0.3" />                          <!-- as in the root props -->
    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.0.12" />  <!-- not in the root props: check the latest 10.0.x -->
  </ItemGroup>
</Project>
```

(Or set `ManagePackageVersionsCentrally` to false there and put versions on each `PackageReference`.) Transitive
packages resolve from the nuspec versions; only directly referenced ids need a `PackageVersion`.

`Samples/nuget.config` (verified: restores under a parent carrying the root config; without it -> NU1100):

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="xpandables-local" value="../../Nugets" />   <!-- relative to this file: C:\Users\Kamersoft\Software\Nugets -->
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="xpandables-local"><package pattern="Xpandables.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
```

Consumer csproj (load client):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <PublishAot>true</PublishAot>                 <!-- optional for the client -->
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Xpandables.Rests" />
    <ProjectReference Include="..\Social.Contracts\Social.Contracts.csproj" />
  </ItemGroup>
</Project>
```

In Docker the relative source must still resolve: mount the parent so the layout is kept, e.g.
`-v C:/Users/Kamersoft/Software:/work -w /work/Xpandables.Net/Samples`; for `docker build`/compose, the Nugets folder
is outside a `Samples/` build context: pass it as an extra context (`additional_contexts: nugets: ../../Nugets`, then
`COPY --from=nugets . /nugets` and point a container-side nuget.config at `/nugets`) or copy the nupkgs into the context.
Host note: Smart App Control blocks freshly built unsigned DLLs on this machine (tests could not run on the host since
2026-09-28); expect to build and run the samples, load client included, in the SDK container too.

## B4. How the AOT probes opt out (reference)

`AotProbe/AotProbe.csproj` (console) and `AotProbe.Web/AotProbe.Web.csproj` (`Microsoft.NET.Sdk.Web`):
- opt out of "shipped" **by name**: the prefix `AotProbe` is excluded in `XpandablesShipped`, so no signing, no
  warnings-as-errors, no version/package metadata; they still inherit ImplicitUsings/Nullable/LangVersion, central
  package management (`<PackageReference Include="Microsoft.Data.Sqlite" />` without Version) and `.editorconfig`;
- set explicitly: `IsPackable=false`, `GeneratePackageOnBuild=false` ("Native AOT publishing refuses
  GeneratePackageOnBuild"), `PublishAot=true`, `TrimmerSingleWarn=false`, `EnableAotAnalyzer/EnableTrimAnalyzer=true`
  (+ `EnableSingleFileAnalyzer` for the console), `TreatWarningsAsErrors=false`, `InvariantGlobalization=true`;
- reference the libraries as **ProjectReference**, the generator as
  `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`;
- not in `Xpandables.Net.slnx` (published per RID, not built with the solution).
The Samples differ on purpose: PackageReference to the nupkgs, so packaging and generator delivery are tested.

## B5. Native AOT publish in Docker (`.superpowers/sdd/net-benchmarks/aotprobe.sh`)

```bash
MSYS_NO_PATHCONV=1 docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
apt-get update -qq >/dev/null && apt-get install -y -qq clang zlib1g-dev >/dev/null 2>&1 || exit 2
dotnet publish \$p/\$p.csproj -r linux-x64 -c Release -p:TrimmerSingleWarn=false -p:GeneratePackageOnBuild=false \
  --artifacts-path /artifacts-aot > log 2>&1
grep -E 'warning (IL[23][0-9]{3}|X[A-Z]{2}[0-9]{3}|HNR[0-9]{3})' log | sort -u      # gate: must print nothing
bin=\$(find /artifacts-aot/publish/\$p -maxdepth 2 -type f -name \$p -perm -u+x | head -1); \"\$bin\""
```

- Image `mcr.microsoft.com/dotnet/sdk:10.0`; ILCompiler needs `clang` and `zlib1g-dev` (apt) for linux-x64.
- `MSYS_NO_PATHCONV=1` stops Git Bash rewriting `/src` paths. The repo scripts add `-v xnet-nuget:/root/.nuget/packages`
  (cache volume: remember B2's stale-10.1.0 issue) and `--artifacts-path` so container output never lands in `bin/obj`.
- Gate pattern: trim `IL2xxx`, AOT `IL3xxx`, generator ids `X??nnn` (XRR001-005 etc.), `HNRnnn`.
- Runtime image for the published binary: `mcr.microsoft.com/dotnet/runtime-deps:10.0`.
- A failed publish emits no analysis (reads as clean): check the publish exit code, as the script does.
