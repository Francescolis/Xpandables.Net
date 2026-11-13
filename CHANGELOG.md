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
