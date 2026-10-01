# System.Rests R2 — correctness, performance, duplication (design)

Date: 2026-10-01. Branch: `review/system-rests-r2`. Backlog: `docs/superpowers/backlog/2026-09-30-system-rests-r2.md`.
Owner decisions taken while brainstorming are marked **(owner)**.

## Goal

R1 made Xpandables.Rests build on 10.1.0 with generation instead of reflection. R2 fixes what three read-only review
passes (correctness, performance, duplication, run on master `a679926f`) found, and takes the archived tag
`archive/10.1.0-wip` into account **(owner)**: its only non-reflection change Rests still lacks is the paged JSON parser
of `99f1a3e3` (section 1) and the suppression justifications of `23d170e9` (section 8); the reflection-fallback switch of
`23d170e9` stays excluded. `d85b246c` and `61996b58` were ported in R1.

## Constraints

- Native AOT by source generation; no reflection, no `MakeGenericType`, no `RequiresUnreferencedCode` /
  `RequiresDynamicCode`, no `UnconditionalSuppressMessage`; no `[Obsolete]` (replaced members are removed).
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Changes outside System.Rests are allowed where the root cause lives there **(owner)**: System.AsyncPaged (section 1)
  and System.Net (section 2).
- Every fix is test first (red, then green). Tests run in the .NET SDK container; the libraries build at 0 warnings.
- Every final-review finding is fixed, minors included.

## 0. Baseline

The branch starts from master `a679926f`. Generators, AsyncPaged, System.Net and Rests tests are run first to record a
green baseline.

## 1. System.AsyncPaged — one paged JSON parser (archive `99f1a3e3`) **(owner)**

Defect (F1): `JsonDeserializerExtensions.PaginationFactory` reads ahead on the reader state the item iterator also uses.

- Body `{"items":[…],"pagination":{…}}` with `GetPaginationAsync()` called before enumerating: the items are skipped,
  the enumeration yields nothing.
- Pagination asked during enumeration of a body larger than one pipe read, pagination after the items: the remaining
  items are consumed and the iterator then deserializes `}` and throws `JsonException`.

Fix: port the `PagedJsonParser` of `99f1a3e3` (its `JsonDeserializerExtensions.cs` part only): one pump under one gate
produces both the items and the pagination; items read while looking for the pagination are queued for the iterator;
`pagination` and `items` are recognised only as root properties. The split-buffer rewind fixes made on master since
(`10a99673`, `28b81110` and the commits they build on) stay covered: their tests must still pass on the ported parser.

Bare root array **(owner)**: a body whose root is an array, read without `topLevelValues: true` (the Rests paged path),
is an explicit failure: the enumeration throws `JsonException` stating that a paged body must be an object with an
`items` array. It no longer yields zero items silently.

Tests: pagination first with items first; pagination mid-enumeration on a body over 4 KB with pagination last;
pagination before items in both call orders; nested `pagination`/`items` ignored; root array → `JsonException`;
the existing AsyncPaged suite unchanged and green.

## 2. System.Net — response headers without parsing **(owner)**

`HttpHeadersExtensions.ToElementCollection` enumerates `headers.NonValidated` (struct enumerator, raw values) instead
of the validated view, which parses every header of every response. Each header keeps all its values, in order.
Test: a response with a multi-value header and an unparseable header value yields both, unchanged.

## 3. Client, DI and interceptors

- DI (backlog, confirmed): the parameterless `AddXRestAttributeProvider()`, `AddXRestRequestFactory()` and
  `AddXRestResponseFactory()` use `TryAddSingleton`; the `<TCustom>` overloads keep `AddSingleton`, so an explicit
  custom registration wins whatever the call order. One private `AddXRestDefaults()` replaces the repeated chains and
  every `AddXRestClient*` overload registers the same defaults (today `AddXRestClient<TService, TClient>` adds none).
- Interceptor abort (backlog) **(owner)**: the client answers 499 (`OperationCanceledException.GetHttpStatusCode()`),
  logged at Debug, not 408 at Error. The request interceptor loop stops at the first abort (today later interceptors
  still run and each is logged as the one that short-circuited). `RestResponseContext.IsAborted` is init-only and
  always false in the response factory: the dead branch and the member go; the `IRestRequestInterceptor` /
  `IRestResponseInterceptor` docs describe the real order and contract.
- Polly rejections: `TimeoutRejectedException` → 504 Gateway Timeout, `BrokenCircuitException` → 503 Service
  Unavailable (today 500, as if the server had answered).
- Retry-After: the retry delay generator returns the response's `Retry-After` (delta, or date minus now) when present;
  jitter applies only to the computed back-off. `DelayGenerator` is assigned only when it adds something.
- `RestResponseExtensions.ToRestResponseValidated` keeps its type check and then returns `ToRestResponse<TResult>()`,
  which transfers ownership (HTTP response, timeout source) and keeps headers, location and extensions.

## 4. Response composition

- Unreadable JSON on a 2xx (F2) **(owner)**: the result composer returns 502 Bad Gateway with the `JsonException`
  attached; `IsSuccess` is false.
- No content (F4): the no-content composer also matches `StatusCode == NoContent` (a 204 read with
  `ResponseHeadersRead` has no `Content-Length`); a 204 or empty body on a stream request is an empty sequence, on a
  plain request no value (today `""` in the general branch).
- Transport buffering: every send uses `HttpCompletionOption.ResponseHeadersRead`; composers read the body under the
  send's timeout token; `LoadIntoBufferAsync` runs only when response-body logging will log. A binary response is a
  view of the network stream, not of an in-memory copy.
- The result composer deserializes from `ReadAsStreamAsync` with `JsonSerializer.DeserializeAsync(stream, typeInfo)`;
  no intermediate string.
- The failure composer caps the body copied into the exception message at `MaxLoggedBodyLength`.
- One internal helper builds a `RestResponse` from an `HttpResponseMessage` and a `Result` (11 copies today); the
  "not a success" guard is shared; the stream and paged-stream composers share one body and return a synchronous
  `ValueTask` (no `Task.Yield`); the composer lookup is a `foreach` (no closure).

## 5. Request composition

- PATCH values (F3): `RestPatchComposer` writes the operations with `Utf8JsonWriter`; `op`, `path`, `from` as strings
  and `value` through `IJsonSerializerContext` (`RestJsonMetadata`) for the value's runtime type, so `int`, `bool`,
  arrays and user types serialize under AOT (with metadata registered by the application, as for bodies).
  `[RestPatch]` defaults its content type to `application/json-patch+json`. The unused `Collection<IPatchOperation>`
  entry of `PatchOperationJsonContext`, the double `is IRestPatch` test and the cast-and-throw lookup go.
- Content headers (F5): headers such as `Content-Language` or `Content-Disposition` given through `IRestHeader` are
  applied to the content once the body exists (today dropped, the header composer runs before any body).
- Media types (F6): `Accept` with lists or parameters is added with `ParseAdd`; a `ContentType` with parameters is
  parsed with `MediaTypeHeaderValue.Parse`; a malformed value is a `RestConfigurationException`, not a 400 result.
- Cookies (F12): values are escaped with `Uri.EscapeDataString`.
- JSON bodies: `JsonSerializer.SerializeToUtf8Bytes` into a `ByteArrayContent` with the content type and `utf-8`
  charset (no UTF-16 string, keeps `Content-Length` for retries).
- Shared internals: `EnsureCanCompose` and `SetBody` (multipart part or message body, 5 copies today); one
  location table in `RestLocationValidation`, used by `RestRequestFactory.HasParts` and the composers (the header
  composer stops using `HasFlag`); the base path and `Uri` computed once per send; placeholders replaced with
  `OrdinalIgnoreCase`; header values added without boxing `StringValues`; `HttpMethod.Connect`; the `Accept` header
  and the secured-request option without per-send parsing or boxing.

## 6. Definitions and the attribute

- `RestRequestDefinition.Resolve` (backlog): a definition without path, authentication or header factory returns
  itself; one with factories shares the source's read-only views and only allocates the resolved values.
- `RestAttribute` is immutable **(owner)**: `Location`, `BodyFormat`, `ContentType`, `Accept`, `IsSecured`, `Scheme`
  become `init` (named attribute arguments still bind; a generator test proves it). The generated
  `IRestAttributeBuilder.Build` returns a `private static readonly` instance; a definition without factories builds
  its attribute once. An interceptor can no longer change `context.Attribute`.
- `IRestHeader.GetHeaders()` returns `IReadOnlyCollection<ElementEntry>`; a definition freezes its headers once and
  hands out that snapshot (no copy per send; the R1 isolation guarantee holds: nothing handed out can change the
  definition).
- Composer and interceptor ordering: one stable insertion sort, no LINQ; no allocation when there is no interceptor.

## 7. Body logging

Request and response bodies are read for logging only when the logger is enabled at the configured level; at most
`MaxLoggedBodyLength + 1` characters are read; request bodies without `Content-Length` (streams, chunked) are not read.

## 8. API cleanup (breaking) **(owner)**

- `DataFormat` removed: `RestSettings.DataFormat`, `RestSettings.ContentType.DataFormats`, `RestAttribute.DataFormat`,
  and the never-written `RestBuilderState.DataFormat` / `BodyFormat` (the setting never changed what was sent).
- `RestSettings.ContentType`: the 20 constants duplicating `System.Net.Mime.MediaTypeNames` are removed; `Apng`,
  `JsonHeader`, `XmlHeader` stay; the library uses `MediaTypeNames`.
- `RestLogLevel` removed: `RestClientOptions.LogLevel` is a `Microsoft.Extensions.Logging.LogLevel`.
- `RestRequestBuilder` parameters `url` / `urlFactory` → `path` / `pathFactory`; `GlobalSuppressions.cs` (CA1054)
  deleted.
- `RestResponseContext` sealed. `ResultType` removed from `IRestStreamDeserializer<T>` and
  `IRestStreamPagedDeserializer<T>` (duplicate of `IRestRequestStream<T>.ResultType`; the generator stops emitting it).
- `HttpClientRequestQueryStringExtensions` and `RestPathStringComposer.AddPathString` move to one public static
  `RestUriExtensions`.
- Suppressions with `Justification = "<Pending>"`: justified (CA1711 on `IRestRequestStream`, `IRestRequestStream<T>`,
  `IRestStream`; CA2000 in `RestPatchComposer` and `RestResponseNoContentComposer`; CA1813 on `RestAttribute`; CA1720
  on `BodyFormat.String`), with wording taken from `23d170e9` where it is accurate; removed where the rule cannot fire
  (CA1711 on `IRestRequestResult` and `IRestRequestStreamPaged`, CA1000 on the non-generic `RestPathStringComposer`,
  CA1034 ×3 in `RestSettings`, which is in `NoWarn`). No `<Pending>` remains.
- `RestSettings.Operation` / `Patch` docs use `<inheritdoc>`; the stale "ElementCollection is a struct" comment goes.

## 9. Verification and closing

- README: only real members (`RestResponse.Result`…), the actual PATCH builder and stream APIs, a working anchor.
- AotProbe: a PATCH with an `int` value and a paged stream read, published Native AOT with 0 warnings (flow.sh).
- Green: AsyncPaged, System.Net, Generators, Rests; libraries at 0 warnings.
- BREAKING-CHANGES, MIGRATION, CHANGELOG; the R2 backlog file closed; memory updated.
- One final whole-branch review (Opus, read-only); every finding fixed; the owner chooses the merge.

## Out of scope

- AspNetCore.Net's build break (`ExportOptions`), offered as a separate task.
- XML body support: `DataFormat` is removed rather than implemented.
