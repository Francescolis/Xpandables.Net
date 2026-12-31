## v11.0.3

One fix; the other packages are republished unchanged. The public API is unchanged.

### Xpandables.AspNetCore.Net

- **A result is never sent raw.** `ResultEndpointFilter` looked twice at the endpoint's completion. An endpoint that
  completed between the two looks was taken for a failed one and its `Result` was handed to ASP.NET Core as it was: a
  `200` whose body is the serialized result, for a failure (a `404` read as a success) as for a success (the value
  inside an envelope). Rare, under load, and present since 11.0.0: upgrade every API that uses the filter.

## v11.0.2

Fixes from the review of `IAsyncPagedEnumerable` and the packages around it. The public API is unchanged (package
validation and the API snapshots); one new analyzer warning, `XDQ007`.

### Xpandables.AsyncPaged

- **A failure before the first flush no longer sends part of a page.** `JsonSerializer.SerializeAsyncPaged` to a
  `PipeWriter` advanced the pipe in 4 KB segments before its 16 KB flush: an item failing after them left part of the
  body in the pipe (on Kestrel a `500` followed by a truncated page, which breaks the HTTP framing). The serializer now
  writes into memory leased from the pipe and advances it only at a flush point; a failure before the first flush
  leaves the pipe as it was. Allocations are equal or lower.
- **Page detection.** A `Skip` below a `Select` before the `Take` (`Skip(o).Select(f).Take(n)`) is the page: the
  continuation token advances instead of looping on the same page, and keyset paging refuses that `Skip`. The page is
  seen only through a closed list of operators that keep the rows (non-indexed `Select`, `Cast`, and EF Core's
  `AsNoTracking`, `AsNoTrackingWithIdentityResolution`, `AsTracking`, `Include`, `ThenInclude`, `TagWith`,
  `TagWithCallSite`, `AsSplitQuery`, `AsSingleQuery`, `IgnoreQueryFilters`, `IgnoreAutoIncludes`); any other operator
  ends the search.
- **EF Core: the pagination asked during the enumeration.** The total was counted while the page's reader held the
  connection, which fails on PostgreSQL (`A command is already in progress`) and on SQL Server without MARS. The rest
  of the page is now read into a pooled array, the reader closed, then the count runs; the enumeration goes on in
  order. The pagination asked first (as `AsyncPagedResult` does) and the enumeration alone are unchanged. The same
  applies to a `totalCountAsync` given to `AsyncPagedEnumerable.Create` over an asynchronous query provider.
- `Take(-1)` is an empty page instead of a failing `GetPaginationAsync`.
- A disposed factory enumerator throws `ObjectDisposedException` instead of calling the factory again.
- Enum cursor keys are parsed case-sensitively: members differing only by case are distinct positions (no endless
  paging).
- Windowing: `WindowedSum` over `int`/`long` accumulates in `long`/`Int128` and throws only when a window's own sum
  does not fit; over `double`, a `NaN` or an infinity only affects the windows that contain it. `Window`,
  `WindowedSum`, `WindowedAverage`, `WindowedMin` and `WindowedMax` no longer allocate `windowSize` slots upfront
  (`Window(int.MaxValue)` over 3 items threw `OutOfMemoryException`).
- `PagedJsonLines.ReadPagination` reads the token of a relative next link (`</orders?continuationToken=…>`).

### Xpandables.AspNetCore.AsyncPaged

- `AsyncPagedResult` aborts the connection when the body writer holds unflushed bytes at a failure, instead of
  checking `HasStarted` alone.
- The next link is appended to the `Link` values the application set instead of replacing them; a `400` or `500`
  answer removes only that next link.
- `Accept: application/json; charset=utf-8` (or any parameter other than `q`) is recognised as JSON.

### Xpandables.Data

- **One command for the page and its total.** When the pagination of a `QueryPagedAsync` sequence is asked before its
  enumeration (the order of `AsyncPagedResult`), a `COUNT` was sent, then the page computed its `COUNT(*) OVER()`
  column for nothing. The pagination now opens the page's reader and reads its first row, whose column carries the
  total; the reader stays open on that row, nothing buffered, and the enumeration continues from it. Like any read in
  progress, it holds the scope until the sequence is enumerated or disposed (`XDQ007` warns of a sequence left so).
  An empty first page has a total of 0 without a `COUNT`.
- A total over an aggregate or a `HAVING` without `GROUP BY` is counted as a derived table: the same before and after
  the enumeration.
- The token given to `QueryPagedAsync` also cancels the pagination's `COUNT`.
- A `ForUpdateSkipLocked` page counts apart (PostgreSQL rejects `FOR UPDATE` with a window function).
- A pagination waiting on an enumeration the scope refused no longer sends a `COUNT` while another read holds the
  connection.

### Xpandables.Handlers

- `PagedExceptionBehavior` also recovers a failure of the source's `GetPaginationAsync` (`Pagination.FromTotalCount(1)`
  with the recovered item); a cancellation is never recovered.
- A request type that is both a stream and a paged request keeps both handlers: `RequestFactory` returns the delegate
  of the kind asked.

### Xpandables.Rests

- A `200` JSON Lines response without a body to a paged stream request is an empty sequence with the pagination of its
  headers, instead of `null`.

### Xpandables.Sagas

- `SagaStore.QueryAsync` breaks ties on equal `CreatedOn` values by the instance id: no instance skipped or repeated
  across pages.

### Xpandables.Generators

- `XDQ007` (warning, `PagedSequenceDisposalAnalyzer`): the pagination of an `IDataRepository.QueryPagedAsync` sequence
  is read and the sequence is neither enumerated, disposed nor handed on, or `GetPaginationAsync` is called on the call
  itself. The code fix declares the sequence with `await using`.

### Repository

- New benchmarks: `System.EntityFramework.Benchmarks` (EF Core paging against plain `CountAsync` + `ToListAsync`) and
  `QueryPagedBenchmarks` in `System.Data.Benchmarks` (`QueryPagedAsync` with the pagination asked first, during and
  after the enumeration). Every change of this release was measured against 11.0.1 with the repository's benchmarks:
  no regression in time or allocations.

## v11.0.1

Every package is republished, unchanged in behaviour and API, from the public repository
[Francescolis/Xpandables.Net](https://github.com/Francescolis/Xpandables.Net). Use 11.0.1 instead of 11.0.0.

- **Source Link.** The symbols of 11.0.0 point to a commit of the former private repository, which no debugger can
  fetch. The symbols of 11.0.1 point to the public repository: "Go to Definition" and stepping into the libraries show
  their sources.
- **License headers.** The source files name Kamersoft as the copyright holder.

## v11.0.0

The Xpandables.Net libraries for .NET 11. Every package is published at version 11.0.0, targets `net11.0` only (an
application on .NET 10 stays on 10.1.3) and is built with the .NET 11 SDK and C# 15. Each package README is the
reference for its API; this entry lists what changed since 10.1.3.

### Every package

- **Runtime async.** The libraries are compiled with .NET 11 runtime async (`runtime-async=on`): the runtime, not the
  compiler, suspends and resumes their async methods — no state-machine classes, real call stacks while debugging and
  profiling. Nothing changes in the API or in the behaviour.
- **Browser applications.** The Mono runtime of Blazor WebAssembly cannot execute runtime-async methods, so the packages
  usable in a browser — Xpandables.Net, Xpandables.AsyncPaged, Xpandables.Handlers, Xpandables.Rests and
  Xpandables.Validations — also carry a build without runtime async under `runtimes/browser-wasm/lib/net11.0/`, which
  NuGet selects for a `browser-wasm` application. A browser application that references the library *projects* rather
  than the packages builds them with `-p:UseRuntimeAsync=false`.
- **Dependencies.** The Microsoft packages move to 11.0.0. The `Microsoft.Extensions.*` abstractions that .NET 11 ships
  in the shared framework (Configuration, DependencyInjection, Logging and Caching abstractions, Options) are no longer
  package dependencies.

### Xpandables.AsyncPaged

- The paged LINQ operators follow `System.Linq.AsyncEnumerable` of .NET 11: `FullJoin` (in `OuterJoinExtensions`, with
  `LeftJoin` and `RightJoin`) and the tuple-returning `Join`, `GroupJoin`, `LeftJoin` and `RightJoin` overloads — 12
  new paged overloads, generated as the others are.
- JSON Lines: `PagedJsonLines` (the media type `application/jsonl`, the `X-Total-Count`, `X-Page-Size` and
  `X-Current-Page` headers, `ReadPagination`), `HttpResponseMessage.ReadFromJsonAsAsyncPagedEnumerable` (reads a paged
  response in either form), `HttpContent.ReadFromJsonLinesAsAsyncPagedEnumerable` / `ReadFromJsonLinesAsAsyncEnumerable`
  and `JsonSerializer.DeserializeAsyncPagedLines`, through the .NET 11 top-level values of `System.Text.Json`.

### Xpandables.AspNetCore.AsyncPaged

- `AsyncPagedResult` negotiates on `Accept`: a client that asks for `application/jsonl` (or `application/x-ndjson`) gets
  the items one per line, the pagination known when the response starts in headers (`X-Total-Count`, `X-Page-Size`,
  `X-Current-Page`, `Link`). The paged JSON object is unchanged for every other client.
- Every answer of `AsyncPagedResult` carries `Vary: Accept`.

### Xpandables.AspNetCore.Net

- A request whose parameter binding fails (a route, query or header value that does not parse, a missing required
  parameter) is answered with problem details by `ResultEndpointFilter` instead of an empty 400: .NET 11 runs the
  endpoint filters then, when `RouteHandlerOptions.ThrowOnBadRequest` is `false`. `ResultEndpointValidationFilter` and
  `IdempotencyKeyEndpointFilter` pass such a request on without reading its partly bound arguments.

### Xpandables.Validations and Xpandables.Generators

- Asynchronous validation: for a type with an `AsyncValidationAttribute` or implementing `IAsyncValidatableObject`, the
  generated validator implements `ValidateAsync` with the semantics of `Validator.TryValidateObjectAsync` (synchronous
  attributes before asynchronous ones, `IAsyncValidatableObject.ValidateAsync` in place of `Validate`). The mediator's
  `ValidationBehavior` and the endpoint validation run these rules with the request's token. New helpers for the
  generated code: `GeneratedValidation.ValidateAsync` and `ValidateObjectAsync`.
- An `IValidationMessageProvider` holding templates lets the attribute fill its own placeholders with the .NET 11
  `ValidationAttribute.FormatMessage`.

### Xpandables.Rests

- `RestAttribute.ContentEncoding` (`RestSettings.ContentEncoding`: `None`, `GZip`, `Brotli`, `Zstandard`) sends the request
  body compressed with the .NET 11 compressed contents; a retry replays it and the body log shows it uncompressed.
- JSON Lines: `RestSettings.ContentType.JsonLines`; a paged stream request that asks for it reads the items one per line
  and the pagination of the response headers; a stream request reads a JSON Lines answer as well.
- **Breaking:** `IRestStreamPagedDeserializer.DeserializeAsAsyncPagedEnumerable` and its typed form take the
  `HttpResponseMessage` instead of its `HttpContent` (the pagination of a JSON Lines answer is in the response headers).
  The requests completed by the RestRequestGenerator are unaffected; a hand-written implementation changes its
  parameter.

### Xpandables.Events

- **Fix:** `HostedScheduler` stopped after its disposal (a host stopped twice, as in tests) no longer throws
  `ObjectDisposedException`: the stop only awaits the end of the loop, a second `Dispose` does nothing, and the loop
  holds its run token instead of reading the disposed source; starting a disposed scheduler throws
  `ObjectDisposedException`.

### Xpandables.AspNetCore.Net (status texts)

- **Fix:** a validation failure reported by the endpoint validation filter (`WithXValidationSupport()`) takes its title
  and detail from the registered `IHttpStatusCodeExtension`, as a `ValidationException` thrown by the endpoint already
  did: the title was the fixed "One or more validation errors occurred." and the detail the default 400 text, so a
  translated application answered them in English. Without registered texts, the title is now the 400 title
  ("Bad Request").

### Behaviour changes of .NET 11 to know

- An application hosting `HostedScheduler` or `EventRetentionService`: when a `BackgroundService` fails, the host's
  `RunAsync`/`StopAsync` now fail with its exception (the process exits with a failure code).
- An application generating its OpenAPI document with `Microsoft.AspNetCore.OpenApi` gets OpenAPI 3.2 by default; keep
  3.1 (`options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1`) for client generators that do not read 3.2 yet
  (openapi-generator, its Dart generators included).

### Sagas

Distributed sagas, designed in [RFC 0001](docs/rfc/0001-xpandables-sagas.md): two new packages, operations endpoints in
Xpandables.AspNetCore.Net and a registration generator. No breaking change to the other packages.

### Xpandables.Sagas (new)

- `Saga<TData>` and its fluent builder: steps (`Step`, reusable `SagaStep<TData>`), parallel groups joined on every
  branch (`Parallel`), explicit state machines (`During/On/When/Then/TransitionTo`), observed events (`Observe`,
  `CorrelateBy`), start events with idempotent business keys, deadlines and published outcomes.
- Compensation in reverse order with optional confirmation, the step in flight compensated when its outcome is unknown,
  late successes compensated again, pivot and retriable steps; timeouts and business retries as scheduled outbox
  messages; `ISagaFailurePolicy`.
- The engine applies each message in the inbox's transaction (events unit of work): instance, history, correlation keys
  and outgoing messages commit with the inbox receipt; optimistic concurrency; the relay is signalled after the commit.
- ADO.NET store (`SagaStore`) and scripts for SQL Server, PostgreSQL and SQLite (`SagaTableScriptProviders`);
  `ISagaManager` (cancel, retry), `ISagaAuditStore` and `ISagaAuditSink`, `SagaHealthCheck` (failed, overdue, orphan
  instances), retention through `EventRetentionService`, OpenTelemetry (`Xpandables.Sagas`: spans, counters, durations,
  instance gauges), `SagaTestHarness<TSaga, TData>`; Native AOT compatible.

### Xpandables.AspNetCore.Sagas (new)

- `MapXSagaOperations(policy)`: list, count and read instances, their history, the definitions and their Mermaid
  diagram; cancel and retry with the operator recorded. An authorization policy is required.

### Xpandables.AspNetCore.Net (operations endpoints)

- `MapXEventOperations(policy)`: the outbox and inbox dead letters over HTTP (counts, parked outbox events, suspended
  inbox receipts: list, requeue one or all, purge), behind a required authorization policy.

### Xpandables.Generators (saga registration)

- `SagaRegistrationGenerator`: `AddX{Assembly}Sagas()` registers every saga of an assembly; `XSG001` reports a saga
  that generated code cannot register.

### Samples and tooling (sagas)

- `Samples/Marketplace.Api`: an order saga over PostgreSQL, Native AOT, exported with OpenTelemetry.
- `Samples/observability`: Prometheus (OTLP receiver), Grafana dashboards and alert rules, the Aspire dashboard; a test
  checks that the dashboards and the rules query only emitted metrics.
- AotProbe: `sagas-sqlite` and `sagas-operations` stages; the `data-sqlite` stage uses `IAsyncStartupValidator`.
- READMEs: the .NET badge shows 11.0.

## v10.1.3

First release of the Xpandables.Net libraries for .NET 10. Every package below is published at version 10.1.3 under
the Apache-2.0 license. Each package README is the reference for its API; this entry summarises what each one provides.

Every library except Xpandables.EntityFramework and Xpandables.AspNetCore.Mvc is trimming and Native AOT compatible
(Xpandables.Generators is a build-time analyzer package): registrations, record metadata, JSON converters and REST
request plumbing are written at compile time by Xpandables.Generators, which flows with the libraries that need it.
None of these libraries falls back to reflection.

### Xpandables.Net

- `Result` and `Result<TValue>`: operation outcomes carrying an `HttpStatusCode`, title, detail, location, errors,
  headers, extensions and an exception; named factories (`Success`, `Created`, `Failure`, `NotFound`, `Conflict`, …),
  a fluent `With*` builder, `Match`, `Switch`, `Map`, `Bind` and LINQ query syntax, `TryGetValue`, structural equality,
  `Merge` with a `MergeStrategy`, `Try`/`TryAsync`, and conversion from exceptions, DataAnnotations validation results
  and problem-details messages.
- `ElementCollection` and `ElementEntry`: a thread-safe, insertion-ordered, case-insensitive multi-value collection with
  content-based equality and JSON serialization.
- `Optional<T>` with generated JSON converters, `State<TContext>` / `StateContext<TState>` state machines,
  `CorrelationContext` with its `AsyncLocal` accessor, `RequestScopeAccessor`, and `XTryDecorate` service decorators.
- `HttpStatusCode` extensions (`IsSuccess`, `IsFailure`, `Title`, `Detail`, `EnsureSuccess`/`EnsureFailure`,
  `GetException`), exception extensions (`GetHttpStatusCode`, `GetElementEntries`, `GetFullExceptionMessage`) and the
  mapping between status codes and exceptions in both directions.
- Utilities: `Disposable`/`DisposableAsync`, `MimeTypes`, `MemoryAwareCache<TKey, TValue>`, `TextCryptography`
  (AES-256-GCM encryption with a passphrase, PBKDF2-HMAC-SHA256 password hashing), random text generation, string
  formatting helpers, `DateOnlyJsonConverter` and `TimeOnlyJsonConverter` (ISO 8601 out; ISO 8601 or a given culture in,
  for data persisted with that culture).
- Source-generated JSON contexts (`ElementCollectionContext`, `ElementEntryContext`) and
  `AddXJsonSerializerContext`.
- Compile-time service discovery: `AddXServicesGenerated` for `IAddService` implementations and
  `AddX{Assembly}CacheTypes` for the `ICacheTypeResolver` name-to-type map and the `EventTypeRegistry` (`[CacheType]`,
  `[EventName]`): each project adds its own types, `internal` ones included, and the resolver and the registry merge
  every project's contribution; `XCT001` and `XCT003` are checked across projects.

### Xpandables.Generators

- One analyzer package holding every Roslyn incremental generator of the libraries: handler registration and mediator
  dispatch, event-consumer registration, `[DataRecord]` metadata, `[DataValue]` value objects, `[DataQueryArgs]`
  argument types, compiled-query and compiled-update overloads, repository registration, service and cache-type
  registration, minimal endpoint routes, REST request completion, DataAnnotations validators, `Optional<T>` JSON
  converters and the paged LINQ operators of Xpandables.AsyncPaged.
- Build-time diagnostics for every shape the generated code cannot handle (`XCT`, `XDQ`, `XDR`, `XDV`, `XEC`, `XGN`,
  `XHG`, `XOJ`, `XPG`, `XRR`, `XSR` and `XVA` families), and a "Make partial" code fix for REST requests (`XRR005`).
- `XVA004` (error), checked in an application that validates (it declares a validator, references a project that
  does, or references Xpandables.AspNetCore.Net), across the projects it references: an `IRequiresValidation` type with
  no rule and no validator in the application nor in a referenced project, which would throw
  `InvalidOperationException` at each validation. A contracts project whose validators live in a project that
  references it builds without it, and so does a client that shares the contracts only to send the requests. The
  MSBuild property `XpandablesValidationCheck` (`true` or `false`) forces the check either way.
- Analyzers for the data queries: a discarded `DataQueryBuilder<T>` result (`XDQ004`, an error: any call returning
  the builder, including an extension, a helper, an awaited helper or `?.`), with an "Assign the result" code fix and
  Fix All, offered when the receiver at the root of the chain is an assignable local, field, settable property or
  `ref`/`out` parameter of the builder's type (not for a by-value parameter, a helper call, an await or a value-type
  receiver); and in the factory of a compiled query or update an argument it evaluates, which would hold its
  placeholder for ever (`XDQ005`), and a value that changes between calls, such as `DateTime.UtcNow`, which would be
  fixed (`XDQ006`).

### Xpandables.Handlers

- A mediator (`IMediator`) dispatching four request shapes: void requests, requests with a response, streams and paged
  streams.
- Pipelines of pre-behaviors, behaviors, post-behaviors and exception handlers per shape; built-in exception,
  authorization (`IAuthorizedRequest`, `IPipelinePrincipalAccessor`, `IPipelinePolicyEvaluator`) and caching
  (`ICacheableRequest`) behaviors.
- Closed-type registration methods (`AddXMediator`, `AddXRequestHandler`, `AddXPipelineBehavior`, …) and the generated
  `AddX{Assembly}Handlers(HandlerBehaviors)` that registers every handler and behavior of an assembly.
- Traces and metrics: a `handle {RequestName}` span (`Xpandables.Handlers`) and the `xpandables.handlers.duration`
  histogram for each sent request; nothing is recorded or allocated unless something listens.

### Xpandables.Validations

- `IValidator<T>`, `Validator<T>`, `ICompositeValidator<T>` and `IValidatorProvider` on top of
  `System.ComponentModel.DataAnnotations`.
- The DataAnnotations rules of `IRequiresValidation` types validated by generated code, registered with the generated
  `AddX{Assembly}Validators()`.
- `IValidationMessageProvider`: the messages of the failed attributes of generated validators, for localization.
- `[ReplacesAttributeValidation]`: a hand-written validator that replaces the generated attribute validator of its type,
  so each rule is reported once, also when it is declared in a project that references the type's project
  (`AddXReplacingValidator<T, TValidator>()` removes the attribute validator whichever project registers first).
- `[ValidatorResolvedAtRuntime]`: a validated type whose validator a custom `IValidatorProvider` supplies at run time,
  which `XVA004` does not report.
- The specification pattern: `ISpecification<T>`, `Specification<T>`, factory methods and combinators.

### Xpandables.AsyncPaged

- `IAsyncPagedEnumerable<T>` and `IAsyncPagedEnumerator<T>`: async sequences carrying pagination metadata, with offset
  paging and keyset paging (`CursorOptions<T>`: key and tie-breaker, filter after the applied position, look-ahead row,
  token from the last row, or from the look-ahead row for an inclusive cursor; expressions for query providers,
  delegates in memory). One opaque continuation token (`ContinuationToken`, versioned binary in base64url) for both,
  optionally signed (`ICursorTokenProtector`, `HmacCursorTokenProtector`); `Pagination.FromRequest` validates a page
  request against `PaginationLimits`. An `IQueryable<T>` is counted synchronously only in memory (otherwise
  asynchronously or not at all, `PaginationOptions.SkipTotal`); a source without a pagination factory streams with an
  unknown total. The `pagination` of a paged JSON body is a fixed contract: `totalCount`, `pageSize`, `currentPage` and
  `continuationToken` are always written in camelCase whatever the serializer options (the items follow them), and read
  back in any casing.
- Paged LINQ operators aligned with `System.Linq.AsyncEnumerable`: filtering, projection, partitioning, ordering, joins,
  grouping, set operations, aggregation and windowing; a projection keeps the source's total and token, any other
  operator reports the page size and current page only.
- JSON streaming to a `PipeWriter` or `Stream` and from a `PipeReader`, `Stream` or `HttpContent`, read with a bounded
  header (`PagedJsonReaderOptions`) that skips unknown root properties, and `IQueryable<T>` pagination normalization.

### Xpandables.Data

- Provider-aware ADO.NET data access for SQL Server, PostgreSQL, MySQL, Oracle and SQLite, with one SQL translator
  (`DataSqlBuilder`) and an extensible `SqlDialectDefinition` per database.
- `DataQuery`: filtering, projection, joins, grouping, HAVING, ordering, paging, distinct queries and custom sources
  (tables, views, functions, derived tables, subqueries), every value bound as a parameter; compiled queries with
  `[DataQueryArgs]` argument types, and compiled updates (`DataUpdater.Compile`) that keep their `UPDATE` statement.
- `[DataRecord]` entities and `[DataValue]` value objects read and written by generated code.
- `IDataRepository<TData>` (query, paged query, raw SQL, insert with identity retrieval, batch insert, update and
  delete by query or entity, optimistic concurrency), `IDataUnitOfWork`, transactions with nesting, savepoints,
  `TransactionScope` enlistment and post-commit callbacks.
- `AddXData` registration per database (keyed for several databases), command interceptors, and OpenTelemetry spans and
  metrics (`Xpandables.Data`).
- Stored procedures, output and return-value parameters and several result sets: `DataCommand`,
  `ExecuteAsync(DataCommand)`, `QueryMultipleAsync`, `ExecuteProcedureAsync`, `QueryProcedureAsync` and
  `QueryProcedureMultipleAsync`, with `DataBuilder.ConfigureCommands` for provider settings such as Oracle `BindByName`.

### Xpandables.Events

- In-process publish/subscribe (`IEventPublisher`, `IEventSubscriber`, `IEventConsumer<TEvent>`) with generated consumer
  registration (`AddX{Assembly}EventConsumers()`).
- Event sourcing: an ADO.NET event store with streams (append with optimistic concurrency, read, subscribe, snapshot,
  delete, truncate), aggregates and `AggregateStore<TAggregate>`, aggregate state machines.
- Outbox and inbox stores for integration events with idempotent inbox consumers, a hosted scheduler with retries,
  parking, concurrency limits, a circuit breaker and a health check.
- Scheduled integration events: an event with a `NotBefore` is written with the command that causes it and delivered
  once that time is reached; the hosted scheduler runs at the next due time, read after each run, instead of waiting
  for its tick.
- SQL scripts for the event tables on SQL Server, PostgreSQL and SQLite.
- Traces and metrics (`Xpandables.Events`): append, relay, publish, consume and subscription spans; outbox and inbox
  counters, the outbox lag and the outbox rows. Event and outbox rows keep the W3C trace context they were written
  under, so a delivery continues the request's trace; consumers and subscription callbacks run under the event's
  correlation, with the event as the cause; per-event failures are logged with `CorrelationId`, `EventId` and
  `EventName`.

### Xpandables.EntityFramework

- `DataContext`, a `DbContext` that stamps `IEntity` timestamps and soft-deletes removed entities behind a named query
  filter.
- `Entity<TKey>`, `IEntityRepository`/`EntityRepository` and `IEntityUnitOfWork<TContext>` with synchronous and
  asynchronous transactions, external transaction enlistment and execution-strategy support.
- `ToAsyncPagedEnumerable` over an EF Core query (`Microsoft.EntityFrameworkCore`): `()`, `(strategy)`,
  `(cursorOptions)`, `(cursorOptions, strategy)` and `(cursorOptions, options)`, which count the total with
  `LongCountAsync` unless `PaginationOptions.SkipTotal` is set; `PaginationOptions.Protector` signs the continuation token.
- `AddXDataContext` and the repository and unit-of-work registrations. Not Native AOT compatible: EF Core compiles
  queries at run time; Xpandables.Data is the AOT-compatible alternative.

### Xpandables.Rests

- An attribute-based REST client (`IRestClient`): requests declared as types with `[RestGet]`, `[RestPost]`,
  `[RestPut]`, `[RestPatch]`, `[RestDelete]` (and `[RestHead]`, `[RestOptions]`, `[RestTrace]`, `[RestConnect]`),
  completed by generated code, or built in code with `RestRequestBuilder`.
- Request composers (path, query, headers, cookies, basic auth, string, bytes, stream, form, multipart, JSON Patch) and
  response composers producing `RestResponse` / `RestResponse<TResult>` with a `Result`.
- JSON Patch (RFC 6902), streamed and paged streamed responses, interceptors, `Accept-Language` propagation, and
  resilience (retry with exponential back-off for idempotent methods, `Retry-After`, circuit breaker, per-attempt
  timeout for retried methods) through `AddXRestClientWithResilience`.
- `RestClientOptions.Timeout` accepts `Timeout.InfiniteTimeSpan`; a named client's options start from the options every
  client shares, then take its own configuration; named clients are registered keyed by their name only.
- A failure body is read once, as bytes, and stays readable for response interceptors; problem details are parsed from
  UTF-8 (`ToResult(ReadOnlySpan<byte>)` in Xpandables.Net), a non-UTF-8 charset is honoured and the exception message
  carries a bounded excerpt.

### Xpandables.AspNetCore.Net

- Minimal API integration of results: `ResultMiddleware`, `ResultEndpointFilter` (`WithXResultSupport()`), result
  headers and problem details.
- Endpoint validation of `IRequiresValidation` arguments (`WithXValidationSupport()`), `EventContextMiddleware` for
  correlation, modular routes (`IMinimalEndpointRoute`, generated `AddXMinimalEndpointRoutesGenerated()`), and
  `IUseService` startup hooks (generated `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()`).
- Handler pipeline pieces for ASP.NET Core: the validation and data unit-of-work behaviors
  (`HandlerBehaviors.Validation`, `HandlerBehaviors.DataUnitOfWork`), an `HttpContext` principal accessor and an
  `IAuthorizationService` policy evaluator.
- Failures written by `ResultMiddleware`, `ResultEndpointFilter` and the MVC result filter are logged in a scope
  carrying the request's `CorrelationId`.

### Xpandables.AspNetCore.AsyncPaged

- `AsyncPagedResult<TResult>`, an `IResult` that streams an `IAsyncPagedEnumerable<TResult>` as JSON to the response
  `PipeWriter`, links the next page (`Link: <…>; rel="next"`, `AsyncPagedLinkOptions`) and answers 400 to a continuation
  token or a page size the client got wrong.
- `AsyncPagedEndpointFilter<TResult>` (`WithXAsyncPagedSupport<TResult>()`) that wraps endpoint results returning a
  paged sequence in the streaming result and declares the `AsyncPagedEnvelope<TResult>` response to OpenAPI;
  `AddXAsyncPaged()` registers a continuation-token protector over ASP.NET Core Data Protection and `PaginationLimits`.

### Xpandables.AspNetCore.Mvc

- ASP.NET Core MVC integration of results: `ControllerResultFilter`, `ControllerResultValidationFilterAttribute`,
  `ControllerResultMvcOptions` (registered with `AddXControllerResultMvcOptions()`), and conversions between
  `ModelStateDictionary`, `Result` and `IActionResult`. Not Native AOT compatible, as ASP.NET Core MVC is not.
