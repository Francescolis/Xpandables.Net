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
public sealed record CreateUserRequest(string Name, string Email)
    : IRestRequestResult<User>, IRestString;

// GET with query string
[RestGet("/api/users")]
public sealed record GetUsersRequest(int? Page = null, int? PageSize = null)
    : IRestRequestResult<User[]>, IRestQueryString;

// GET with path parameters
[RestGet("/api/users/{userId}")]
public sealed record GetUserRequest(Guid UserId)
    : IRestRequestResult<User>, IRestPathString;

// DELETE
[RestDelete("/api/users/{userId}")]
public sealed record DeleteUserRequest(Guid UserId)
    : IRestRequest, IRestPathString;

// PATCH with JSON Patch (RFC 6902)
[RestPatch("/api/users/{userId}")]
public sealed record PatchUserRequest(Guid UserId)
    : IRestRequestResult<User>, IRestPathString, IRestPatch;

// Authentication
[RestGet("/api/admin/users")]
public sealed record GetAdminUsersRequest()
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

---

## 📨 Sending Requests

```csharp
using System.Rests;

IRestClient client = ...;

// Send and get typed response
RestResponse<User> response = (RestResponse<User>)await client.SendAsync(
    new CreateUserRequest("John", "john@example.com"));

if (response.IsSuccess)
{
    User user = response.Result;
    Console.WriteLine($"Created user {user.Id}");
}
else
{
    Console.WriteLine($"Error: {response.StatusCode}");
    foreach (var error in response.Headers)
        Console.WriteLine($"{error.Key}: {error.Value}");
}
```

---

## 📋 Response Handling

```csharp
// The client returns RestResponse. Convert it after sending a typed request.
RestResponse response = await client.SendAsync(request);
RestResponse<User> typed = response.ToRestResponse<User>();

// Access result (only available for typed responses)
User? user = typed.Result.Value;

// Check success/failure
bool ok = response.IsSuccess;
bool failed = response.IsFailure;

// Access HTTP details
HttpStatusCode status = response.StatusCode;
var headers = response.Headers;
string? reason = response.ReasonPhrase;

// Convert between generic and non-generic
RestResponse nonGeneric = response.ToRestResponse();
RestResponse<User> back = nonGeneric.ToRestResponse<User>();
```

---

## 🔧 Request Composer Pipeline

The request is built by a pipeline of composers, each handling a specific aspect:

| Composer | Order | Handles |
|----------|-------|---------|
| `RestPathStringComposer` | 10 | URL path `{key}` replacement |
| `RestQueryStringComposer` | 20 | Query string parameters |
| `RestHeaderComposer` | 30 | Custom HTTP headers |
| `RestCookieComposer` | 40 | Cookies |
| `RestBasicAuthComposer` | 50 | Basic authentication |
| `RestStringComposer` | 100 | JSON body content |
| `RestByteArrayComposer` | 100 | Byte array body |
| `RestStreamComposer` | 100 | Stream body |
| `RestFormUrlEncodedComposer` | 100 | Form URL-encoded body |
| `RestMultipartComposer` | 100 | Multipart form data |
| `RestPatchComposer` | 100 | JSON Patch content |

Response composers handle deserialization:

| Composer | Handles |
|----------|---------|
| `RestResponseNoContentComposer` | 204 No Content, empty responses |
| `RestResponseContentComposer` | Success with content (no typed result) |
| `RestResponseResultComposer` | Typed JSON deserialization |
| `RestResponseFailureComposer` | Non-success status codes |
| `RestResponseStreamComposer` | Streaming responses |
| `RestResponseStreamPagedComposer` | Paged streaming responses |

---

## 📝 JSON Patch (RFC 6902)

```csharp
using System.Rests;

// Define a patch request
[RestPatch("/api/users/{userId}")]
public sealed record PatchUserRequest(Guid UserId)
    : RestContentPatch<PatchUserRequest>, IRestRequestResult<User>, IRestPathString
{
    protected override Collection<IPatchOperation> BuildPatchOperations() =>
    [
        Patch.Replace("/name", "Jane"),
        Patch.Test("/version", 2),
        Patch.Add("/roles", "admin"),
    ];
}

// Or build operations inline
var request = new PatchUserRequest(userId);
request.PatchOperations.Add(Patch.Remove("/email"));
```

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
public sealed record StreamEventsRequest(DateTime? From = null)
    : IRestRequestStream<Event>;

await foreach (var evt in response.StreamAsync())
{
    ProcessEvent(evt);
}

// Paged stream response
[RestGet("/api/events/paged")]
public sealed record PagedEventsRequest(int? PageSize = null)
    : IRestRequestStreamPaged<Event>;

await foreach (var page in response.StreamPagedAsync())
{
    foreach (var evt in page)
        ProcessEvent(evt);
}
```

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

// Register request/response builders
builder.Services.AddXRestRequestFactory();
builder.Services.AddXRestResponseFactory();

// Register interceptors
builder.Services.AddXRestRequestInterceptor<MyRequestInterceptor>();
builder.Services.AddXRestResponseInterceptor<MyResponseInterceptor>();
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
  code. Requests deriving from it inherit that builder; one declaring its own attribute re-implements it (the most
  derived attribute wins). A request that implements `Build` itself keeps it.
- an `IRestRequestStream<T>` / `IRestRequestStreamPaged<T>` implements `IRestStreamDeserializer<T>` /
  `IRestStreamPagedDeserializer<T>`, whose default members read the elements with the `JsonTypeInfo<T>` of your
  `IJsonSerializerContext` (generic requests included). To read them differently, implement the interface on the request.

Declare those requests `partial`, and the types containing them: the analyzer reports XRR005 as you type, and the
"Make partial" code fix adds the modifier.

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
| XRR004 | Error: several `[Rest…]` attributes on the request: keep one. |
| XRR005 | Error: the request, or a type containing it, is not `partial`. Code fix: "Make partial". |

### Cancellation and failures

A cancellation of your own token propagates as `OperationCanceledException`. A timeout (`RestClientOptions.Timeout`)
returns a failed `RestResponse` with 408; any other failure a failed `RestResponse` whose status comes from the
exception (`IOException` 500, `HttpRequestException` its own status code).

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Rests` | `IRestClient`, `RestClient`, `RestResponse`, `RestResponse<TResult>`, `IRestRequest`, `IRestRequestResult<T>`, `IRestRequestStream<T>`, `IRestRequestStreamPaged<T>`, `RestAttribute`, `RestPostAttribute`, `RestGetAttribute`, `RestPutAttribute`, `RestDeleteAttribute`, `RestPatchAttribute`, `IPatchOperation`, `PatchOperation`, `RestSettings`, `RestAuthorizationHandler`, `RestClientOptions`, `RestRetryOptions`, `RestCircuitBreakerOptions` |
| `System.Rests.RequestBuilders` | `RestPathStringComposer`, `RestQueryStringComposer`, `RestHeaderComposer`, `RestCookieComposer`, `RestBasicAuthComposer`, `RestStringComposer`, `RestByteArrayComposer`, `RestStreamComposer`, `RestFormUrlEncodedComposer`, `RestMultipartComposer`, `RestPatchComposer` |
| `System.Rests.ResponseBuilders` | `RestResponseNoContentComposer`, `RestResponseContentComposer`, `RestResponseResultComposer`, `RestResponseFailureComposer`, `RestResponseStreamComposer`, `RestResponseStreamPagedComposer` |
| `Microsoft.Extensions.DependencyInjection` | `IRestsExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
