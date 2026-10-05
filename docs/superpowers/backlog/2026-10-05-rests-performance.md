# System.Rests: performance against HttpClient, findings and resolution plan

Measured with `System.Rests.Benchmarks` (BenchmarkDotNet 0.15.8, .NET 10, Docker linux-x64, one launch). The library's
client (`AddXRestClient`, the composers, as its README registers them) and a native `HttpClient` from the same
`IHttpClientFactory` send through the same in-memory handler, which answers at once with canned JSON: the network is out
of the measurement, what remains is the client side. The native call does the minimal equivalent work (the same `Accept`
header, the body as UTF-8 bytes with a `Content-Length`, the JSON read with the source-generated `JsonTypeInfo`).
Reports: `.superpowers/sdd/rests-benchmarks/baseline-*.md`, `anatomy-AnatomyBenchmarks.md`.

Every attribute and every value or body interface is exercised through the request the `RestRequestGenerator`
completes; the setup sends each request once natively and once through the library and checks that the server receives
the same method, path, headers, cookie, authorization, content type and body. All 14 match, except one difference
reported below (F7).

## Measurements

### Processes (`RestSendBenchmarks`)

| Process | HttpClient | System.Rests | Ratio |
|---|---|---|---|
| GET an object, path parameter (attribute request) | 1.30 µs, 2.3 KB | 2.94 µs, 5.7 KB | 2.27x |
| GET an object, `RestRequestBuilder` request | | 2.91 µs, 5.6 KB | 2.25x |
| GET an object, resilience client | | 3.51 µs, 6.2 KB | 2.71x |
| GET a list of 100, query string | 25.3 µs, 32.8 KB | 27.4 µs, 36.4 KB | 1.08x |
| POST a JSON body, an object back | 1.46 µs, 2.6 KB | 3.17 µs, 5.8 KB | 2.17x |
| A streamed array of 100 | 31.7 µs, 26.9 KB | 34.6 µs, 28.8 KB | 1.09x |
| A 404 with problem details | 1.28 µs, 2.3 KB | 3.09 µs, 6.4 KB | 2.41x |

### Every attribute and interface (`RestAttributeBenchmarks`, a 204 answer)

| Request | HttpClient | System.Rests | Ratio |
|---|---|---|---|
| PUT, path and JSON body | 856 ns, 2.1 KB | 2,014 ns, 4.3 KB | 2.35x |
| DELETE, path | 713 ns, 1.7 KB | 1,760 ns, 3.9 KB | 2.47x |
| PATCH, path and JSON Patch body | 747 ns, 2.0 KB | 2,233 ns, 5.4 KB | 2.99x |
| HEAD / OPTIONS / TRACE / CONNECT | 641-718 ns, 1.4-1.7 KB | 1,585-1,646 ns, 3.5 KB | 2.25-2.47x |
| Headers / cookie / basic authentication | 758-769 ns, 1.7-1.8 KB | 1,676-1,823 ns, 3.6-4.1 KB | 2.18-2.38x |
| Byte array / stream body | 748-774 ns, 2.0 KB | 1,708-1,711 ns, 3.8-3.9 KB | 2.21-2.28x |
| Form URL-encoded / multipart body | 996-1,225 ns, 2.1-3.2 KB | 1,806-2,151 ns, 3.9-5.0 KB | 1.76-1.84x |

The library adds about 0.9 to 1.7 µs and 1.8 to 3.4 KB per request, whatever the request: on a small exchange that is
twice the native call, on a body of 100 elements less than a tenth. (The native PATCH sends prepared bytes while the
library writes the operations: its baseline is made to write them too during the plan.)

## Anatomy (`AnatomyBenchmarks`, no HTTP)

| Step | Time | Allocated |
|---|---|---|
| The request message built by hand (`new HttpRequestMessage`, the `Accept` header) | 96 ns | 472 B |
| The same message built by `RestRequestFactory` (a GET with a path parameter) | 558 ns | 1,056 B |
| A 200 JSON response read by hand (`ReadFromJsonAsync`) | 550 ns | 824 B |
| The same response composed by `RestResponseFactory` | 997 ns | 2,064 B |
| `Result.Success(value)` alone | 86 ns | 688 B |
| `Result.Success(value)`, then `ToRestResponse<T>()` | 306 ns | 2,104 B |
| The client's timeout source (`CreateLinkedTokenSource`, `CancelAfter`) | 65 ns | 144 B |
| The composers and interceptors resolved for a request (four `GetServices`) | 95 ns | 184 B |

For a GET of an object the library's extra 1.64 µs and 3.4 KB are: the request factory 0.46 µs and 0.6 KB, the response
factory 0.45 µs and 1.2 KB, the typed copy of the result 0.22 µs and 1.4 KB, the timeout source and the resolutions
0.16 µs, the rest in the client's own frames.

## Findings

| # | Process | Finding | Measured cost |
|---|---|---|---|
| F1 | Every request | `RestRequestFactory` re-does per request what is fixed per request type: the `Accept` header parsed (`TryParseAdd`, RestRequestFactory.cs:131), the content type parsed with its charset (`RestComposition.MediaType`, RestStringComposer.cs:61-62, again in RestRequestFactory.cs:139-142), the location rules checked (15-20 type tests, RestLocationValidation.cs:53-112), the composers sorted (insertion sort, RestOrdering.cs:66-84) and each `CanCompose` asked twice (RestComposition.cs:25-32); the URI is parsed two or three times (RestRequestFactory.cs:119, RestPathStringComposer.cs:58, RestQueryStringComposer.cs:56), and a built GET runs the query composer with no query (RestRequestDefinitionTypes.cs:143-147) | 462 ns and 584 B more than the message built by hand |
| F2 | Every response | `RestResponseFactory` scans the composers in registration order (a result is found fourth, a stream fifth, RestResponseFactory.cs:49-56) and the winner checks again (RestResponses.cs:59-68); `HasNoContent` is read about four times and `ResultType` about four; `HasBinaryContent` runs ten `Contains` scans on every JSON response (RestResponses.cs:43-56); a buffered body is buffered again (`LoadIntoBufferAsync`, RestResponseResultComposer.cs:49); the response headers are copied into one collection, then merged into the result's (RestResponses.cs:31, Result.cs:480-486) | 447 ns and 1.24 KB more than the JSON read by hand |
| F3 | Typed responses | `ToRestResponse<T>()` copies the result: `Result.ToResult<T>()` builds a `Result<T>` whose three collections are created, discarded, and replaced by copies of the original's (RestResponse.cs:173-181, Result.cs:308-323) | 220 ns and 1.4 KB per typed response |
| F4 | Failures | The failure composer decodes the body to a string, then the problem-details parser copies it again, parses it from the string, scans its properties case-insensitively for each missing key and builds four collections it discards (RestResponseFailureComposer.cs:51-59, System.Net ResultExtensions.cs:310-522, JsonPayloadParser.cs:19, 115-133); the exception message is concatenated with up to 4,096 characters of the body twice (RestResponseFailureComposer.cs:62-67) | 3.09 µs and 6.4 KB against 1.28 µs and 2.3 KB |
| F5 | Resilience client | With neither retry nor circuit breaker (the defaults), the resilience pipeline holds one strategy, a per-attempt timeout equal to the client's own total timeout (`AttemptTimeout` = `Timeout` / 1, IRestsExtensions.cs:127, RestClientOptions.cs:50-67): a second timer for the same limit, and the handler's per-request context | 0.57 µs and 0.5 KB per request |
| F6 | JSON Patch | The composer writes the operations through a new `MemoryStream` and `Utf8JsonWriter` per request, then copies the stream (RestPatchComposer.cs) | part of the PATCH's 2.99x |
| F7 | JSON Patch | A JSON Patch body is sent as `application/json-patch+json` without `charset=utf-8`, while a JSON body gets `application/json; charset=utf-8`: the two JSON bodies are not labelled alike | (consistency) |
| F8 | Every request | The client's timeout source is linked to the caller's token even when that token can never be cancelled; the composers are re-sorted although the container hands back the same array of singletons | 65 ns + part of 95 ns |

Not findings: the generated `Build` returns one static attribute per request type, the attribute provider is a cast,
logging is source-generated and costs nothing when disabled, JSON bodies go straight to UTF-8 and responses are read
from the UTF-8 stream, large bodies cost what they cost natively (1.07-1.11x).

The cost of `Result` itself is System.Net's: each `Result` creates its three `ElementCollection`s (`Errors`, `Headers`,
`Extensions`, four objects each) when it is constructed (Result.cs:119-130), 570 of its 688 bytes, empty on almost every
response; and the problem-details parsing of F4 is System.Net's `ResultExtensions`.

## Resolution plan

Every change is in System.Rests, except D1, which asks for a System.Net change, as the null literals of System.Data
were (its own PR first). Each step is measured with the benchmark that showed it and kept only if it gains.

### Decisions for the owner

- **D1: `Result` creates its collections when first used (System.Net), and parses problem details from UTF-8.** `Errors`,
  `Headers` and `Extensions` become lazily created (an empty, shared read-only view until something is added), and
  `ResultExtensions.ToResult` reads a problem-details body from its bytes with `Utf8JsonReader`/`JsonDocument.Parse` on
  UTF-8, without the string copies, the case-insensitive rescans and the discarded collections. Gain: about 570 B and
  60 ns per result on every call of every library returning results (System.Rests, System.Handlers, AspNetCore), and
  most of F4. Cost: a change of System.Net's `Result` internals, with its own tests and its own PR, before System.Rests.
  Recommended: yes.
- **D2 (F7): label a JSON Patch body like a JSON body.** Either `application/json-patch+json; charset=utf-8` (as JSON
  bodies are), or no charset on either. RFC 8259 defines no `charset` for JSON and a compliant server ignores it.
  Recommended: add the charset to the JSON Patch body, the smaller change, consistent with what JSON bodies send today.

### Steps (System.Rests)

1. **F1: a request plan per request type and attribute.** On the first send of a request type, the factory validates the
   location rules, parses the `Accept` header and the content type, and keeps them; later sends add the validated values
   (`TryAddWithoutValidation`) and skip the checks. The URI is built as text and parsed once; a built GET with no query
   skips the query composer. The composers are sorted once per array the container returns, and a composer that runs
   is not asked again. Tests: every request of the attribute benchmark reaches the server unchanged (the existing
   composition tests and the benchmark's check); an invalid `Accept` or content type still throws
   `RestConfigurationException` on the first send; a custom composer that answers per instance is still asked per send.
2. **F3: typed results without a copy.** The result composer creates the `Result<TResult>` of an `IRestRequestResult<TResult>`
   through a member of that generic interface (no reflection, AOT-safe), and `ToRestResponse<T>()` returns it as is when
   it is already a `Result<T>`; any other case keeps the conversion. Tests: a typed response is the composed result
   itself; a conversion to another type still works.
3. **F2: the response composed in one pass.** The composer is chosen by the request's kind (result, stream, paged, none)
   and the response's status before the scan, `HasNoContent` and `ResultType` are read once, the binary check reads the
   media type once against a frozen set, the buffered body is not buffered again, and the response headers are copied
   once, into the result. Tests: the existing response composition tests; a binary, a text, an empty and a failure
   response each composed as before.
4. **F4 (System.Rests part): the failure body read once.** The failure composer hands the bytes to the problem-details
   parser (after D1) and builds the exception message with one interpolation. Tests: a problem-details body, a plain
   text body and an HTML error page give the same failure result and message as before.
5. **F5: the resilience client adds a per-attempt timeout only when it limits something.** No per-attempt timeout when
   there is no retry and no `PerAttemptTimeout` (the client's `Timeout` already bounds the call); with nothing left to
   add, no resilience handler. Tests: the resilience tests; a retried request still times out per attempt.
6. **F6: JSON Patch written to a pooled buffer**, then copied once into the content. Test: the operations written as before.
7. **D2**, as decided. Test: the content type of a JSON Patch body.
8. **F8: a timeout source linked only when the caller's token can be cancelled** (otherwise a plain source with the
   delay). Test: a caller's cancellation still cancels the send; the timeout still answers 408.
9. The benchmark's native PATCH writes its operations per call; final benchmark (three launches), results appended here.

Expected: a small exchange from about 2.2x to about 1.4x the native call, and 1.5 to 2 KB less per request; a 404 from
2.4x to about 1.5x; the resilience client without retry at the plain client's cost.

## Results

BenchmarkDotNet 0.15.8, three launches, .NET 10 in the SDK container, the same in-memory handler for both clients. The send
benchmarks were measured again after the review fixes; the GET object category a third time, its first measure after
the fixes being noisy (StdDev 0.24 µs): the library's GET is 2.04-2.08 µs in the two quiet runs, against a native
1.35-1.37 µs.

| Process | Native | System.Rests before | System.Rests after |
|---|---|---|---|
| GET an object | 1.35 µs, 2.33 KB | 2.94 µs (2.27x), 5.73 KB | 2.07 µs (about 1.5x), 3.18 KB |
| GET, built request | | 2.91 µs (2.25x) | 2.06 µs (about 1.5x), 3.00 KB |
| GET, resilience client | | 3.51 µs (2.71x) | 2.35 µs (about 1.7x), 3.48 KB |
| POST a JSON body | 1.48 µs, 2.63 KB | 3.17 µs (2.17x), 5.75 KB | 2.18 µs (1.47x), 3.16 KB |
| 404 with problem details | 1.30-1.47 µs, 2.31 KB | 3.09 µs (2.41x), 6.42 KB | 1.88-1.93 µs (1.32-1.45x), 3.42 KB |
| A list of 100 | 26.5 µs, 32.8 KB | 1.08x | 1.02-1.06x, 33.9 KB |
| A stream of 100 | 32.2-32.7 µs, 26.9 KB | 1.09x | 0.98-1.02x, 27.6 KB |

Every attribute and body interface, generated request against the same request on `HttpClient` (the setup checks that
the server receives the same method, path, headers, content type and body from both):

| Request | Before | After (time, memory) |
|---|---|---|
| PUT path and JSON body | | 1.88x, 1.41x |
| DELETE path | | 1.75x, 1.52x |
| PATCH path and JSON Patch body (native writes its operations per call) | 2.99x | 1.60x, 1.16x |
| HEAD / OPTIONS / TRACE / CONNECT | | 1.60-1.77x, 1.35-1.64x |
| Headers / cookie / basic authentication | | 1.57-1.76x, 1.33-1.63x |
| Byte array / stream / form / multipart bodies | | 1.39-1.60x, 1.19-1.29x |

Before, the attribute requests ranged from 1.76x to 2.99x; after, from 1.39x to 1.88x, each about 0.45 µs and 0.6 KB
above the native request (the request and response factories, the result and the response object).

The anatomy (no HTTP): the request factory 276 ns and 608 B (558 ns and 1,056 B before), the response factory 820 ns
and 1,200 B (997 ns and 2,064 B before), `Result.Success` 88 B (688 B before), a typed copy 304 B (2,104 B before).

What remains above the native call is the library's own work, each part measured: the request and response contexts,
the `RestRequest` and `RestResponse` objects, the `Result` with the response headers copied into it (the native call
reads none), and for the resilience client the resilience handler's per-request context (about 300 B, ruled: the
handler stays, its options being read when the pipeline is built, after registration).

