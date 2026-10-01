# 📦 System.Rests

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Rests.svg)](https://www.nuget.org/packages/Xpandables.Rests)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Rests.svg)](https://www.nuget.org/packages/Xpandables.Rests)

**Declarative, type-safe REST client with attribute-based routing, composable request/response pipelines, and resilience policies**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Defining Requests](#-defining-requests) • [Sending Requests](#-sending-requests) • [Response Handling](#-response-handling) • [Request Composer Pipeline](#-request-composer-pipeline) • [JSON Patch](#-json-patch) • [Streaming & Paged Responses](#-streaming--paged-responses) • [Resilience](#-resilience) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.Rests** provides an extensible, AOT-compatible REST client built on `System.Net.Http` and `Microsoft.Extensions.Http`. Define API requests as records with attributes (`[RestPost]`, `[RestGet]`, etc.), and the library composes `HttpRequestMessage` through a pipeline of composers (path, query, header, cookie, auth, body) and deserializes `HttpResponseMessage` into `RestResponse<TResult>` through a parallel response composer pipeline. Includes JSON Patch (RFC 6902), streaming, paged streaming, configurable resilience (retry with exponential backoff, circuit breaker), and full DI integration.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Rests
```

---

## 📝 Defining Requests

Requests are records implementing marker interfaces that declare how they should be serialized:

```csharp
using System.Rests;

// POST with JSON body
[RestPost("/api/users")]
public sealed partial record CreateUserRequest(string Name, string Email)
    : IRestRequestResult<User>, IRestString;

// GET with query string
[RestGet("/api/users")]
public sealed partial record GetUsersRequest(int? Page = null, int? PageSize = null)
    : IRestRequestResult<User[]>, IRestQueryString;

// GET with path parameters
[RestGet("/api/users/{userId}", Location = RestSettings.Location.Path)]
public sealed partial record GetUserRequest(Guid UserId)
    : IRestRequestResult<User>, IRestPathString;

// DELETE
[RestDelete("/api/users/{userId}", Location = RestSettings.Location.Path)]
public sealed partial record DeleteUserRequest(Guid UserId)
    : IRestRequest, IRestPathString;

// PATCH with JSON Patch (RFC 6902)
[RestPatch("/api/users/{userId}", Location = RestSettings.Location.Path | RestSettings.Location.Body)]
public sealed partial record PatchUserRequest(Guid UserId)
    : IRestRequestResult<User>, IRestPathString, IRestPatch;

// Authentication
[RestGet("/api/admin/users", Location = RestSettings.Location.BasicAuth)]
public sealed partial record GetAdminUsersRequest()
    : IRestRequestResult<User[]>, IRestBasicAuthentication;
```

### Available attributes

| Attribute | Method | Defaults |
|-----------|--------|----------|
| `[RestPost]` | POST | `IsSecured=true` |
| `[RestGet]` | GET | `Location=Query` |
| `[RestPut]` | PUT | `IsSecured=true` |
| `[RestDelete]` | DELETE | `IsSecured=true` |
| `[RestPatch]` | PATCH | `IsSecured=true` |
| `[RestHead]` | HEAD | |
| `[RestOptions]` | OPTIONS | |
| `[RestTrace]` | TRACE | |
| `[RestConnect]` | CONNECT | |

### Marker interfaces

| Interface | Purpose |
|-----------|---------|
| `IRestString` | Body serialized as JSON string |
| `IRestByteArray` | Body as byte array |
| `IRestStream` | Body as stream |
| `IRestFormUrlEncoded` | Body as form URL-encoded |
| `IRestMultipart` | Body as multipart form data |
| `IRestQueryString` | Parameters appended as query string |
| `IRestPathString` | `{key}` placeholders replaced in URL path |
| `IRestHeader` | Custom headers |
| `IRestCookie` | Cookies |
| `IRestBasicAuthentication` | Basic auth header |
| `IRestPatch` | JSON Patch operations |

The attribute's `Location` (and, for a body, its `BodyFormat`) must agree with the interfaces the request
implements: every interface above needs its location flag (`IRestPathString` → `Path`, `IRestHeader` →
`Header`, a body interface → `Body` with a `BodyFormat` it serves), and `Path`, `Header`, `Cookie` and
`BasicAuth` need their interface. A disagreement throws `RestConfigurationException` instead of silently
dropping the values. A request with no parameters and no body (`[RestGet("/health")] partial record Ping :
IRestRequest`) is sent as is.

---

## 📨 Sending Requests

```csharp
using System.Rests;

IRestClient client = ...;

// Send, then convert to the typed response
using RestResponse<User> response = (await client.SendAsync(
    new CreateUserRequest("John", "john@example.com"))).ToRestResponse<User>();

if (response.Result.IsSuccess)
{
    User user = response.Result.Value!;
    Console.WriteLine($"Created user {user.Id}");
}
else
{
    Console.WriteLine($"Error: {response.Result.StatusCode}");
}
```

### Failures

| What happened | What `SendAsync` does |
|---|---|
| The server answered with an error status | Failure result with that status |
| The client timed out (`RestClientOptions.Timeout`) | Failure result, `408 Request Timeout` |
| The server could not be reached (DNS, connection, TLS, proxy) | Failure result, `503 Service Unavailable`, with the `HttpRequestException` |
| The exchange failed after the server was reached | Failure result, `502 Bad Gateway`, with the `HttpRequestException` |
| The caller cancelled | Throws `OperationCanceledException` |
| The application is misconfigured (no JSON metadata for a body or result type, a `Location` that disagrees with the request, no stream deserializer…) | Throws `RestConfigurationException` |

A failure raised by the client carries its exception (`Result.Exception`), so it can be told apart from the
same status returned by the server.

---

## 📋 Response Handling

```csharp
// The client returns RestResponse. Convert it after sending a typed request.
RestResponse response = await client.SendAsync(request);
RestResponse<User> typed = response.ToRestResponse<User>();

// Access result (only available for typed responses)
User? user = typed.Result.Value;

// Check success/failure: the outcome is the Result
bool ok = response.Result.IsSuccess;
HttpStatusCode status = response.Result.StatusCode;
ElementCollection headers = response.Result.Headers;
Exception? error = response.Result.Exception;
string? reason = response.ReasonPhrase;

// Convert between generic and non-generic
RestResponse nonGeneric = response.ToRestResponse();
RestResponse<User> back = nonGeneric.ToRestResponse<User>();
```

A conversion hands over what the response owns — its result value and, for a streaming or binary response,
the HTTP response behind it — to the converted response. Dispose the converted response; the original no
longer releases anything. A binary body (`application/octet-stream`, images, PDF…) is returned as a
`Stream` that stays readable until the response is disposed. Every response is read with
`HttpCompletionOption.ResponseHeadersRead`: a binary download is not held in memory before you read it. A text, JSON or
error body, which its composer reads whole, is buffered once within `HttpClient.MaxResponseContentBufferSize`.

| Situation | Result |
|---|---|
| `204 No Content`, or an empty body | Success without a value (`GetObjectValue()` is `null`); a paged request whose body is empty enumerates nothing; a stream request whose empty body has no `Content-Length` throws `JsonException` on enumeration |
| A `2xx` whose body is not the declared result (`IRestRequestResult<T>`) | `502 Bad Gateway`, with the `JsonException` |
| A request interceptor sets `IsAborted` | `499` with an `OperationCanceledException`; nothing is sent, later interceptors do not run |
| A per-attempt timeout of the resilience pipeline / an open circuit | `504` / `503` |
| The server could not be reached / the exchange failed | `503` / `502`, with the `HttpRequestException` |
| The client timeout (`RestClientOptions.Timeout`) | `408`, with a `TimeoutException` |
| Your own token is cancelled | `OperationCanceledException` is thrown |
| A misconfigured request (no JSON metadata, a `Location` that disagrees with the request, an invalid path, `Accept` or content type) | `RestConfigurationException` is thrown |

---

## 🔧 Request Composer Pipeline

The request is built by a pipeline of composers, each handling a specific aspect:

| Composer | Order | Handles |
|----------|-------|---------|
| `RestPathStringComposer` | 10 | URL path `{key}` replacement |
| `RestQueryStringComposer` | 20 | Query string parameters |
| `RestCookieComposer` | 40 | Cookies |
| `RestBasicAuthComposer` | 50 | Basic authentication |
| `RestStringComposer` | 100 | JSON body content |
| `RestByteArrayComposer` | 100 | Byte array body |
| `RestStreamComposer` | 100 | Stream body |
| `RestFormUrlEncodedComposer` | 100 | Form URL-encoded body |
| `RestMultipartComposer` | 100 | Multipart form data |
| `RestPatchComposer` | 100 | JSON Patch content |
| `RestHeaderComposer` | 110 | Custom HTTP headers; a content header (`Content-Language`…) goes to the body |

Composers and interceptors run in ascending `Order`, in registration order among equals. JSON bodies are sent as UTF-8
bytes with their `Content-Length`; cookie values are percent-encoded; an `Accept` list with qualities and a content
type with parameters (`application/json; charset=utf-8`) are accepted. Media types come from
`System.Net.Mime.MediaTypeNames`; `RestSettings.ContentType` only adds `Apng` and the `JsonHeader` / `XmlHeader` lists.
`IRestHeader.GetHeaders()` returns an `IReadOnlyCollection<ElementEntry>` (an `ElementCollection` is one).

Response composers handle deserialization:

| Composer | Handles |
|----------|---------|
| `RestResponseNoContentComposer` | 204 No Content, empty responses (no value) |
| `RestResponseContentComposer` | Success with content (no typed result) |
| `RestResponseResultComposer` | Typed JSON deserialization from the body bytes (502 when unreadable) |
| `RestResponseFailureComposer` | Non-success status codes (the exception message carries at most `MaxLoggedBodyLength` characters of the body) |
| `RestResponseStreamComposer` | Streaming responses |
| `RestResponseStreamPagedComposer` | Paged streaming responses |

---

## 📝 JSON Patch (RFC 6902)

```csharp
using System.Collections.ObjectModel;
using System.Rests;

using static System.Rests.RestSettings;

// Define a patch request: the operations are a property
[RestPatch("/api/users/{userId}", Location = RestSettings.Location.Path | RestSettings.Location.Body)]
public sealed partial class PatchUserRequest(Guid userId) : IRestPatch, IRestRequestResult<User>, IRestPathString
{
    public Collection<IPatchOperation> PatchOperations { get; } =
    [
        Patch.Replace("/name", "Jane"),
        Patch.Test("/version", 2),
        Patch.Add("/roles", new[] { "admin" }),
        Patch.Remove("/email"),
    ];

    public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["userId"] = userId.ToString() };
}

// Or derive from RestContentPatch<T>, which builds them from the record
[RestPatch("/api/users/{userId}", Location = RestSettings.Location.Path | RestSettings.Location.Body)]
public sealed partial record RenameUser(Guid UserId, string Name) : RestContentPatch<RenameUser>, IRestPathString
{
    public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["userId"] = UserId.ToString() };
}

var rename = new RenameUser(userId, "Jane") { PatchOperationsBuilder = r => [Patch.Replace("/name", r.Name)] };
```

The body is sent as `application/json-patch+json`. A value of any type is written: primitives (`string`, `char`, `bool`,
every number, `Guid`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`) directly, enums and any other type through the metadata of your `IJsonSerializerContext` (register it with
`[JsonSerializable]`, as for bodies; `RestConfigurationException` otherwise).

### Available operations

```csharp
Patch.Add(path, value)      // {"op": "add", "path": "...", "value": ...}
Patch.Remove(path)           // {"op": "remove", "path": "..."}
Patch.Replace(path, value)   // {"op": "replace", "path": "...", "value": ...}
Patch.Move(from, path)       // {"op": "move", "from": "...", "path": "..."}
Patch.Copy(from, path)       // {"op": "copy", "from": "...", "path": "..."}
Patch.Test(path, value)      // {"op": "test", "path": "...", "value": ...}
```

---

## 🌊 Streaming & Paged Responses

```csharp
// Stream response (one object at a time via JSON streaming)
[RestGet("/api/events/stream")]
public sealed partial record StreamEventsRequest(DateTime? From = null)
    : IRestRequestStream<Event>;

using RestResponse response = await client.SendAsync(new StreamEventsRequest());
var events = (IAsyncEnumerable<Event?>)response.Result.GetObjectValue()!;
await foreach (Event? evt in events)
{
    ProcessEvent(evt);
}

// Paged stream response
[RestGet("/api/events/paged")]
public sealed partial record PagedEventsRequest(int? PageSize = null)
    : IRestRequestStreamPaged<Event>;

using RestResponse paged = await client.SendAsync(new PagedEventsRequest());
var items = (IAsyncPagedEnumerable<Event?>)paged.Result.GetObjectValue()!;
Pagination pagination = await items.GetPaginationAsync(); // before, during or after the enumeration
await foreach (Event? evt in items)
{
    ProcessEvent(evt);
}
```

A paged body is an object: `{"items":[…],"pagination":{…}}`, in either order. A body whose root is an array is not a
paged body: its enumeration throws `JsonException`, as for a string, a number or `null` at the root; an empty body is an empty
page. A `204` or a body declared empty has no value at all: test for `null` before casting.

---

## 🛡️ Resilience

```csharp
// Configure client with retry and circuit breaker
builder.Services.AddXRestClientWithResilience<IMyApiClient, MyApiClient>(
    (sp, client) =>
    {
        client.BaseAddress = new Uri("https://api.example.com");
    });

// Configure options
builder.Services.ConfigureXRestClientOptions(options =>
{
    options.Timeout = TimeSpan.FromSeconds(30);
    options.Retry = new RestRetryOptions
    {
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromSeconds(1),
        UseExponentialBackoff = true,
        JitterFactor = 0.2
        // RetryableMethods defaults to GET, HEAD, OPTIONS, TRACE, PUT and DELETE
    };
    options.CircuitBreaker = new RestCircuitBreakerOptions
    {
        FailureRatio = 0.1,
        BreakDuration = TimeSpan.FromSeconds(30),
        SamplingDuration = TimeSpan.FromSeconds(30),
        MinimumThroughput = 10
    };
});
```

Only idempotent methods are retried by default (`RestRetryOptions.RetryableMethods`): a POST or PATCH
retried after a timeout or a `503` could be applied twice, since the first attempt may have reached the
server. Add a method to `RetryableMethods` only for endpoints known to be idempotent. A server's `Retry-After` is honoured
(capped at `MaxDelay`); the jitter applies to the computed back-off only.

Logging uses `RestClientOptions.LogLevel` (a `Microsoft.Extensions.Logging.LogLevel`, `Information` by default). Bodies are
logged only with `LogRequestBody` / `LogResponseBody`, only when the logger is enabled at that level, truncated to
`MaxLoggedBodyLength`; a request body of unknown length (a stream), a streamed response and a binary response are never
read for a log.

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;

// Register client with typed service
builder.Services.AddXRestClient<IMyApiClient, MyApiClient>(
    (sp, client) => client.BaseAddress = new Uri("https://api.example.com"));

// Register all default composers
builder.Services.AddXRestRequestComposers();
builder.Services.AddXRestResponseComposers();

// Register attribute provider
builder.Services.AddXRestAttributeProvider();

// Register the request/response factories (only when none is registered: a custom
// AddXRestRequestFactory<MyFactory>() wins whatever the order; every AddXRestClient* adds the defaults)
builder.Services.AddXRestRequestFactory();
builder.Services.AddXRestResponseFactory();

// Register interceptors (request interceptors write into the message that is sent)
builder.Services.AddXRestRequestInterceptor<MyRequestInterceptor>();
builder.Services.AddXRestResponseInterceptor<MyResponseInterceptor>();

// Send Accept-Language from CultureInfo.CurrentUICulture (not sent otherwise)
builder.Services.AddXRestAcceptLanguage();
```

The one-line default registration is also available when no custom client service is required:

```csharp
builder.Services
    .AddXRestAttributeProvider()
    .AddXRestRequestComposers()
    .AddXRestResponseComposers()
    .AddXRestClient((_, client) =>
        client.BaseAddress = new Uri("https://api.example.com"));
```

Use `AddXRestClientWithResilience(...)` instead of `AddXRestClient(...)` when retry, circuit-breaker, and timeout policies should be added. Configure those policies with `ConfigureXRestClientOptions` before registering the client.

### Requests completed by generation (Native AOT)

Nothing is read by reflection. Xpandables.Rests flows the Xpandables.Generators package, whose `RestRequestGenerator`
completes each request of your assembly in a generated `partial` declaration:

- a request declaring a `[Rest…]` attribute implements `IRestAttributeBuilder`: `Build` returns the attribute rebuilt as
  code, once: `RestAttribute` is immutable and the generated `Build` returns one shared instance. Requests deriving from
  it inherit that builder; one declaring its own attribute re-implements it (the most
  derived attribute wins, also over a `Build` its base implements). A request that implements `Build` itself, or
  overrides its base's, keeps it.
- an `IRestRequestStream<T>` / `IRestRequestStreamPaged<T>` implements `IRestStreamDeserializer<T>` /
  `IRestStreamPagedDeserializer<T>`, whose default members read the elements with the `JsonTypeInfo<T>` of your
  `IJsonSerializerContext` (generic requests included). To read them differently, implement the interface on the request.

Declare those requests `partial`, and the types containing them: the analyzer reports XRR005 as you type (in generated
code too), and the "Make partial" code fix adds the modifier. A build with `RunAnalyzers=false` skips that check while the
generator still runs: a request left non-partial then fails when it is sent (`RestConfigurationException`).

```csharp
[RestGet("/users/{id}", Location = RestSettings.Location.Path)]
public sealed partial class GetUser : IRestRequestResult<User>, IRestPathString
{
    public IDictionary<string, string> GetPathString() => new Dictionary<string, string> { ["id"] = "1" };
}
```

| Diagnostic | Meaning |
|---|---|
| XRR001 | Error: the attribute cannot be rebuilt by generated code (its type, constructor, a member or an argument type is not accessible from the request): make it accessible, or implement `IRestAttributeBuilder`. |
| XRR002 | Error: the request is `file`-local, and a generated partial declaration cannot complete it: make it internal or public. |
| XRR003 | Error: the element type of a stream request is not accessible from the request (an internal type of another assembly): implement `IRestStreamDeserializer<T>` on the request, or make the type accessible. |
| XRR004 | Error: several `[Rest…]` attributes on the request: keep one. |
| XRR005 | Error: the request, or a type containing it, is not `partial`. Code fix: "Make partial". |

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Rests` | `IRestClient`, `RestClient`, `RestUriExtensions`, `RestResponse`, `RestResponse<TResult>`, `IRestRequest`, `IRestRequestResult<T>`, `IRestRequestStream<T>`, `IRestRequestStreamPaged<T>`, `RestAttribute`, `RestPostAttribute`, `RestGetAttribute`, `RestPutAttribute`, `RestDeleteAttribute`, `RestPatchAttribute`, `IPatchOperation`, `PatchOperation`, `RestSettings`, `RestAuthorizationHandler`, `RestClientOptions`, `RestRetryOptions`, `RestCircuitBreakerOptions`, `RestConfigurationException`, `RestAcceptLanguageInterceptor` |
| `System.Rests.RequestBuilders` | `RestPathStringComposer`, `RestQueryStringComposer`, `RestHeaderComposer`, `RestCookieComposer`, `RestBasicAuthComposer`, `RestStringComposer`, `RestByteArrayComposer`, `RestStreamComposer`, `RestFormUrlEncodedComposer`, `RestMultipartComposer`, `RestPatchComposer` |
| `System.Rests.ResponseBuilders` | `RestResponseNoContentComposer`, `RestResponseContentComposer`, `RestResponseResultComposer`, `RestResponseFailureComposer`, `RestResponseStreamComposer`, `RestResponseStreamPagedComposer` |
| `Microsoft.Extensions.DependencyInjection` | `IRestsExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-systemrests)

</div>
