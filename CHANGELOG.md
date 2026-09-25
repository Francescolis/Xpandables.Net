## v10.1.0 - Unreleased

10.1.0 is assembled lot by lot; this entry grows with each one. Breaking changes are listed with their
reason and migration in [BREAKING-CHANGES.md](BREAKING-CHANGES.md#1010), and the steps to upgrade in
[MIGRATION.md](MIGRATION.md). Every fix below ships with a regression test that fails on 10.0.16; the
database-backed ones run against PostgreSQL, SQL Server and SQLite.

### Xpandables.Events — appending events

- **Fixed** an append that failed and was retried on the same aggregate reporting success with nothing
  written: the uncommitted events were removed before the transaction committed. They now stay on the
  aggregate until the commit (`GetUncommittedEvents`, then `MarkEventsAsCommitted`).
- **Fixed** `AggregateStore` opening its own transaction inside one the caller had already begun (a
  unit-of-work pipeline behavior): it now joins it and leaves commit and rollback to its owner. A rollback
  never uses the caller's token, and a failing rollback no longer hides the original exception.
- **Fixed** integration events added by domain event handlers being lost: the pending integration events
  are drained after the domain events are published, in both `AppendAsync` overloads, and an empty batch
  is no longer enqueued.
- **Fixed** `ExpectedVersion == null` numbering the new events from 0, which collided with any existing
  stream; it now appends after the current version.
- **Fixed** `AppendResult.FirstAssignedStreamVersion` and `LastAssignedStreamVersion` being swapped.
- **Fixed** a concurrency conflict surfacing as a raw provider exception. It is a
  `StreamConcurrencyException` (an `InvalidOperationException`) carrying the stream, the expected and the
  actual version, on every provider — including inside a transaction on SQL Server and SQLite.
- **Changed** the version check reads one value instead of every column of every event of the stream.
- **Fixed** a domain event handler's exception reaching the caller wrapped in a
  `TargetInvocationException`: `Aggregate.On<TEvent>(Action<TEvent>)` registers a typed call, and the
  untyped overloads unwrap the exception.

### Xpandables.Events — inbox

- **Fixed** the second consumer of an event never running: the inbox key was the event alone, so its
  entry violated the key. The key is `(KeyId, Consumer)`; the built-in scripts upgrade an existing table.
- **Fixed** an entry left in progress by a crashed worker being reported as "processing" forever, and the
  delivery then acknowledged without the consumer running. An expired claim is taken over, and counts as
  an attempt.
- **Fixed** concurrent redeliveries of a failed entry all being accepted, running the consumer several
  times: a claim is a conditional update, and exactly one delivery wins.
- **Fixed** a worker whose claim expired overwriting the outcome recorded by the worker that took over:
  completion and failure are fenced by `ClaimId`.
- **Changed** an event another worker is processing, or whose retry is not due, is **deferred**: the
  decorator throws `EventDeferredException`, so the outbox keeps the event and delivers it again, instead
  of marking it processed although the consumer had not run.
- **Fixed** the inbox decorator applying only to consumers registered before
  `AddXEventConsumerInboxBehavior`: it is now decided at dispatch.

### Xpandables.Events — outbox and scheduler

- **Fixed** an event whose processing brings the process down being retried forever: an attempt is
  counted when the event is claimed, not when it fails. An event whose last claim expired is recorded as
  failed instead of reading as in progress.
- **Added** `IOutboxStore.ClaimAsync`, which returns the claim with the events (`OutboxClaim`), and
  `ReleaseAsync` (`ReleasedOutboxEvent`), which hands events back unprocessed without spending an
  attempt. `CompletedOutboxEvent` and `FailedOutboxEvent` carry the `ClaimId`; a stale worker can no
  longer complete or fail an event another worker holds. Both members have default implementations.
- **Added** strict ordering: events sharing an `IIntegrationEvent.OrderingKey` — by default the stream of
  the domain event an integration event is built from — are delivered one after another in outbox order.
  An event is not claimed while an earlier one of its key is pending, in progress or waiting for its
  retry; an event that exhausted its attempts no longer holds its key back. The key is stored in a new
  `OrderingKey` column (at most 256 characters).
- **Fixed** concurrent claims failing the scheduler's run when SQL Server picked one as a deadlock victim
  (reproduced in 3 of 4 runs): a claim is attempted again, outside a caller's transaction.
- **Fixed** a deferred delivery, or one interrupted by a shutdown, being recorded as a failure: the
  scheduler releases it (`SchedulerOptions.DeferredRetryDelayMs`, 5 s; immediately on shutdown) without
  spending an attempt or weighing on the circuit breaker.
- **Fixed** raising `MaxConcurrentProcessors` at run time throwing `SemaphoreFullException`, and lowering
  it while busy having no effect.
- **Fixed** the events of one aggregate running concurrently, in either order, in parallel batches:
  batches are formed by ordering key, and after a failure the later events of the key are held back.
- **Added** `SchedulerOptions.ClaimTimeoutMs` (5 min, validated to exceed `EventProcessingTimeout`): the
  scheduler does not start an event that could still be running when its claim expires, and hands the
  rest of the batch back.

### Xpandables.Events — publishing

- **Fixed** consumers of a base event type or of an interface (`IEventConsumer<IIntegrationEvent>`)
  never being invoked: consumers are looked up for the event's type, its base types and its interfaces
  (`IEventConsumerRegistry.GetWrappers`), the most specific first.
- **Fixed** the first failing consumer keeping the next ones from running, and only one failure being
  reported: every handler runs, a single failure is rethrown as thrown, several as an
  `AggregateException`.
- **Changed** subscribers and consumers run one after another: they share the scope's services. A
  subscriber throwing synchronously no longer leaves the others unobserved, and no trace line is written
  per event.
- **Fixed** `CompositeEventPublisher` leaving the publishers it had started unobserved when one threw
  synchronously, and skipping the next ones.
- **Changed** publishing a collection of events publishes them in order and stops at the first failure,
  rethrown as thrown (it was rewrapped in an `InvalidOperationException`).
- **Changed** the static registry is the default: consumer wrappers are indexed once instead of being
  resolved and scanned on every publish.

### Xpandables.Events — event store

- **Fixed** a soft-deleted stream still being returned by every read, the existence check, the
  subscriptions and the snapshot lookup. It is hidden everywhere and records when it was deleted.
- **Fixed** a deleted stream's snapshots being left behind, and the aggregate restored from them.
- **Fixed** `ReadAllStreamsRequest.MaxCount = 0`, documented as "no limit", reading nothing.
- **Fixed** subscriptions polling through the connection of the request that created them, from a
  background task, and stopping silently once that request ended. Each poll uses its own scope.
- **Fixed** the all-streams subscription skipping for good an event whose transaction committed after a
  later position had been read: it waits for the gap (`SubscribeToAllStreamsRequest.GapTimeout`, 10 s).
- **Added** `OnError` on the subscription requests: a failing subscription reports its failure (or
  rethrows it on dispose) instead of ending silently. Transient database failures are retried. Disposing
  twice no longer throws.

### Xpandables.Events — snapshots

- **Fixed** snapshots never being restorable: the memento, declared as the empty `IMemento` interface,
  was serialized as `{}`. A snapshot now stores the memento's name (`[MementoName]`, or its type name)
  and its own JSON, with the stream version it was taken at (new `StreamVersion` column).
- **Added** `IOriginator<TMemento>`: an aggregate opts in with a typed memento. The store restores the
  aggregate's identity and version itself.
- **Fixed** no snapshot being taken when an append stepped over a multiple of `SnapshotFrequency`
  without landing on it, and a frequency of 0 dividing by zero.
- **Changed** aggregates that are not originators never look a snapshot up. A snapshot that cannot be
  read (written by 10.0, or whose memento type no longer resolves) is ignored and replaced by the next.

### Xpandables.Events — registration

- **Fixed** events declaring `[EventName]` being unreadable after a whole-assembly
  `AddXCacheTypeResolver` scan, which registered them under their CLR name.
- **Fixed** `AddXEventConsumers` skipping consumers that are not sealed, registering generic consumers
  as open generic services that were never invoked, and registering every consumer again on a second
  call. Generic consumers are closed over the scanned events they accept.
- **Fixed** `IntegrationEventEnricher` ignoring the correlation of the wrapped domain event
  (`IIntegrationEvent<out TDomainEvent>` is now covariant and exposes `DomainEvent`).
- **Fixed** the SQL Server scripts creating tables named `DomainEvents`, `InboxEvents`, `OutboxEvents`
  and `SnapshotEvents`, which no store reads.
- **Fixed** the SQLite event stores: the dialect qualified table names with a schema SQLite does not
  have, and `Sequence` was never generated. The SQLite scripts are rewritten.

### Xpandables.Net — type registry

- **Fixed** a whole-assembly `CacheTypeResolver` scan throwing at startup on compiler-generated types
  (every `<>c__DisplayClass`). They are skipped, as are open generic definitions.
- **Changed** two types that merely share a simple name make that name ambiguous (resolving it fails and
  names both) instead of failing the whole scan; two types declaring the same name still throw.
- **Added** `TypeRegistryNameAttribute` (the base of `EventNameAttribute` and `MementoNameAttribute`),
  `RegisteredTypeNameAttribute` for any other type, and `CacheTypeResolver.GetRegisteredName`.
- **Added** `IOriginator<TMemento>` and `MementoNameAttribute` (`System.States`).

### Xpandables.Data

- **Fixed** a table joined to itself binding both sides of the `ON` predicate to the same table
  (`ON t0.Key = t0.Key`), silently; and a predicate over the joined side being rejected as ambiguous.
- **Added** `DbException.IsTransientFailure()`: deadlock victims and serialization failures on every
  provider (Microsoft.Data.SqlClient reports neither `IsTransient` nor a SQLSTATE).
- **Fixed** SQLite table names being qualified with a schema.
- **Fixed** a batch insert failing once its rows × columns exceeded the provider's parameter limit
  (2 100 on SQL Server): `InsertAsync(IEnumerable<T>)` splits it (`IDataSqlBuilder.BuildInsertBatches`) and
  runs the statements in one transaction. Oracle batches use `INSERT ALL`; the multi-row `VALUES` failed
  before Oracle 23ai.
- **Fixed** `InsertAsync<TIdentity>`: always failing on Oracle (the `RETURNING … INTO` parameter was an
  untyped input, and the scalar read returned nothing), failing on MySQL (`RETURNING`, which only MariaDB
  has; now `LAST_INSERT_ID()`), and throwing `InvalidCastException` when the provider widens the key
  (SQLite's `long` for an `int`).
- **Fixed** a `NULL` sent without the type of its column (a null `byte[]` as text, refused by SQL Server for
  `varbinary`); a wrapped identifier sent as `DbType.Object` (`sql_variant`); PostgreSQL `DateTime` forced to
  `timestamptz` (Npgsql rejected any non-UTC value); an unknown dialect silently mapped as SQL Server.
- **Fixed** wrapped identifiers (a type with an implicit conversion to `Guid`, `int`…) being writable but not
  readable: they are read back through their conversion.
- **Fixed** the mapper keeping every client-side selector — and its compiled delegate — alive for as long as
  the reader object, which Npgsql reuses per physical connection.
- **Fixed** `BuildSelect`/`BuildInsert`… throwing in a trimmed application where `NullabilityInfoContext` is
  disabled: nullability is then treated as unknown (nullable).
- **Fixed** the connection factory provider serving the factory of an old connection string, and assuming
  SQL Server for a connection string without `Provider=` (it now reports it).
- **Fixed** synchronous `BeginTransaction` failing on a scope whose connection was not open yet (every
  unit of work's first transaction); disposal racing an open (`ObjectDisposedException` from the internal
  lock, or a caller left waiting) and double disposal of scopes, units of work, transactions and
  repositories.
- **Fixed** the keyed `AddXDataRepositoryKeyed<TRepository, TImplementation>(key)` registering without its
  key, and the scope-factory overloads leaking one pooled connection per resolution (the scope is now
  released with the container scope).
- **Changed** registrations: a method that makes a choice replaces the previous one (the last connection
  factory wins, as the last SQL builder already did); a method that adds a default keeps what is registered;
  no method registers a service twice. A repository whose scope and SQL builder disagree on the dialect is
  rejected at construction.

### Xpandables.Handlers

- **Fixed** `IAuthorizedRequest.PolicyName` never being evaluated. The authorization behaviors evaluate it
  through the new `IPipelinePolicyEvaluator`; a request that names a policy is refused when no evaluator is
  registered.
- **Changed** an authenticated caller who lacks a role or a policy is refused with the new
  `ForbiddenAccessException` (403, derives from `UnauthorizedAccessException`); an unauthenticated caller
  still gets `UnauthorizedAccessException` (401).
- **Fixed** pre-behaviors never running for stream and paged requests.
- **Fixed** the caller's cancellation being handed to exception handlers as a failure (a handler could turn
  it into a normal response). A cancellation the caller did not request remains a failure.
- **Fixed** the stream and paged exception behaviors: the consumer's cancellation token (`WithCancellation`)
  never reached the handler, the inner paged sequence was never disposed, and a failure lost its stack
  trace. Without an exception handler they now return the handler's sequence unchanged.
- **Fixed** the default order ignoring the stream and paged exception and authorization behaviors, and
  added `ValidationBehavior` (3) and `DataUnitOfWorkBehavior` (4), so that a request is validated before its
  transaction opens.
- **Fixed** `AddXRequestHandlers` registering only one handler interface per class, and the scanners closing
  a sealed open generic behavior over its own type parameters, which failed when the provider was built. It
  is registered as an open generic; a shape the container cannot express is rejected at registration.

### Xpandables.Rests

- **Changed** configuration errors — no JSON metadata for a body or result type, a `Location`/`BodyFormat`
  that disagrees with the request's interfaces, an invalid path, a missing `[Rest*]` attribute — throw the new
  `RestConfigurationException` from `SendAsync` instead of returning a failure (a missing body type used to
  come back as `405 Method Not Allowed`).
- **Changed** the caller's cancellation is rethrown instead of returned as `504`; a transport failure is
  `503` (the server could not be reached) or `502` (the exchange failed) instead of `500`, with the
  `HttpRequestException` attached. The client timeout remains `408`.
- **Changed** retries apply to idempotent methods only (`RestRetryOptions.RetryableMethods`: GET, HEAD,
  OPTIONS, TRACE, PUT, DELETE); POST and PATCH are sent once.
- **Changed** `Accept-Language` is no longer sent by default; `AddXRestAcceptLanguage()` sends the caller's
  `CurrentUICulture`.
- **Fixed** a binary response body (`Stream`) returned already closed; conversions (`ToRestResponse…`)
  dropping the resources a response owns (a converted streaming response leaked its connection) or disposing
  its value twice.
- **Fixed** request interceptors writing into a message that was then replaced (their headers were never
  sent), a request without parameters or body failing with "No request builder found", and the request
  message not being disposed when a composer failed.
- **Fixed** `DefaultJsonSerializerContext.ResolveJsonTypeInfo` letting `NotSupportedException` escape instead
  of its documented `InvalidOperationException`.

### Xpandables.AsyncPaged

- **Fixed** the paged JSON reader consuming the items when the pagination was requested first — a top-level
  array, a body without `pagination`, `pagination` after `items`, or a request mid-enumeration — and taking a
  `pagination` property nested in an item for the page's. One parser now serves both, and only root
  properties are recognised.
- **Fixed** a single-shot source (a channel, a network stream) read a second time to count it: the pagination
  of a source without a pagination factory reuses a completed enumeration's count, joins one in progress, or
  reads the source once and replays it.
- **Fixed** `WithStrategy` views re-reading their source, or re-running their factory; they share it.
- **Fixed** disposal racing waiters (a caller left waiting, or `ObjectDisposedException` from the internal
  lock), torn reads of the cached pagination, and a synchronous `Dispose` not releasing a source that is only
  `IAsyncDisposable`.

### Xpandables.AspNetCore.Net

- **Fixed** the endpoint validator letting a failure without per-member errors through, and replacing the
  status of a `ResultException` (409) with 400; its failure is a complete response whatever the order of
  `WithXValidationSupport()` and `WithXResultSupport()` (it used to be serialized raw with 200). An argument
  that requires validation and has no validator now fails.
- **Fixed** successful responses sent as `application/problem+json`: the content type is the one declared for
  the response's status, and a response without a body gets none.
- **Fixed** `DataUnitOfWorkBehavior` committing a failed `Result` and failing inside an active transaction
  (it now joins it). **Added** `AddXDataUnitOfWorkBehavior()` and `AddXValidationBehavior()`.
- **Fixed** `IMinimalEndpointRoute.AddServices` and `UseServices` never being called; **added** the
  `AddXMinimalEndpointRoutes(configuration, …)` overload.
- **Fixed** `ResultMiddleware` requiring an `IResultHeaderWriter` registration (it threw on the error path),
  throwing when no problem details writer accepts the request, and sending exception messages in production
  when no environment variable is set (it now uses `IWebHostEnvironment`).
- **Fixed** `AddXResultEndpointValidator()` and `AddXResultHeaderWriter()` replacing registrations made by the
  application; `AddXControllerResultMvcOptions()` disabling endpoint routing for the whole application; MVC
  failures serialized as the `Result` envelope instead of problem details.
- **Added** `AuthorizationServicePolicyEvaluator` / `AddXAuthorizationPolicyEvaluator()` (policies through
  `IAuthorizationService`, the request as the resource) and `HttpContextPrincipalAccessor` /
  `AddXHttpContextPrincipalAccessor()`.

### Xpandables.Validations

- **Fixed** the endpoint path running a single validator: the provider and the factory return every validator
  of the type (a `CompositeValidator`), so DataAnnotations and custom validators all run, as through the
  mediator.
- **Changed** a type that requires validation and has no validator fails (`InvalidOperationException`) instead
  of passing unvalidated — the usual outcome in a trimmed or AOT application.
- **Fixed** `AddXValidatorProvider()` and `AddXValidatorFactory()` replacing the application's registrations
  (their documentation said they did not), and `AddXValidators` breaking on an open generic argument type.
- **Fixed** `Specification<T>` compiling its expression on every evaluation.

### Xpandables.Net — results

- **Fixed** validation errors that name no member being dropped: they are kept under
  `ValidationResultExtensions.ObjectLevelKey` (`$`).
- **Fixed** `Exception.ToResult()` treating a process without `DOTNET_ENVIRONMENT`/`ASPNETCORE_ENVIRONMENT` as
  Development and putting the exception message in the title.
- **Added** `ForbiddenAccessException`, mapped to `403 Forbidden`.

### Xpandables.Generators

- **Changed** a `[DataQueryArgs]` type implements `IDataQueryArgs<TSelf>`: the generator emits its placeholder
  and slot names as static members and registers it with `DataQueryArgs.Register<TArgs>()`. Generic code reads
  the contract directly (`TArgs.CreatePlaceholder()`), and `DataQueryArgs.CreatePlaceholder<TArgs>()` reads a
  static field instead of a dictionary. Against a `System.Data` older than 10.1 the generator still emits the
  previous registration.
- **Added** XDQ004: a `[DataQueryArgs]` type with more than 64 public properties is a compile error. It used to
  throw from the module initializer, before `Main`.
- **Fixed** both generators re-running their whole pipeline on every edit: their models are value-equatable,
  and diagnostics are reported apart from the source. Caching is covered by tests.
- **Fixed** `HandlerSourceGenerator` emitting the same public types in every assembly that ran it, so an
  application referencing a library that also used it no longer compiled. The generated types are `internal`
  and their names carry the assembly name (`ServiceCollectionGeneratedHandlerExtensions_MyApp`); the extension
  methods keep their names.
- **Fixed** the generated mediator dispatching without the request scope: handlers and behaviors saw no
  `RequestScopeAccessor.Current`, and streams lost it after the first element. It dispatches through
  `MediatorDispatch`, the paths of the built-in mediator.
- **Fixed** the generated mediator throwing for a request type it did not generate a case for (a handler
  registered by hand or from another assembly): it falls back to the registered handlers. A case matches the
  exact request type and response type, so a derived request no longer reaches its base type's handler.
- **Fixed** uncompilable output for an abstract, open generic or private nested handler: such types are not
  registered (assembly scanning still closes open generics). Handlers declared as records are registered, a
  `partial` handler once.
- **Fixed** pre-behaviors and exception handlers of stream and paged requests not being registered.
- **Changed** `AddMediator()` registers the services of `AddXMediator()` too, and replaces a mediator registered
  before.
- **Changed** HNR001's message no longer ends with a period (RS1032).

### Xpandables.Data — native AOT

- **Added** `IDataQueryArgs<TSelf>` and `DataQueryArgs.Register<TArgs>()` (see Xpandables.Generators).
- **Changed** `[RequiresDynamicCode]` removed from `DataSqlMapper`, `IDataSqlMapper`, `DataRepository`,
  `DataUnitOfWork`, `DataUnitOfWorkFactory`, the SQL builders, `DataSqlBuilderFactory` and
  `AddXDataSqlBuilderFactory`: their only dynamic operation is `Expression.Compile`, which interprets the
  expression under native AOT. `[RequiresUnreferencedCode]` stays where rows are mapped reflectively. The SQL
  builders, the connection scope and scalar mapping are now reachable from a warning-free AOT application.

### Xpandables.Events — native AOT

- **Changed** `[RequiresDynamicCode]` removed from `EventStore`, `InboxStore`, `AddXEventStore`,
  `AddXInboxStore` and `AddXEventConverters`. It stays on `OutboxStore`, `AddXOutboxStore` and
  `AddXAllEventStores`: claiming events filters over a joined outbox row, whose predicate type is built at run
  time. The messages of the remaining annotations now name the actual reason.

### Xpandables.Handlers

- **Added** `MediatorDispatch`, the scoped dispatch paths shared by the built-in and the generated mediator.
- **Changed** `AddXRequestHandlerException<TRequest, TResponse, THandler>()` accepts stream and paged requests,
  as `IRequestHandlerException<TRequest, TResponse>` does.

### Xpandables.AspNetCore.Net

- **Fixed** failures not being written in a trimmed or native AOT application: `ToProblemDetails` created MVC's
  `ValidationProblemDetails`, for which ASP.NET Core has no source-generated metadata, and writing any 4xx
  problem threw. It creates `HttpValidationProblemDetails`, the type MVC's derives from.
- **Changed** `ResultEndpointFilter` renders the exception or errors of a failure only when the failure is
  logged.

### Xpandables.Validations

- **Fixed** the `Specification<TSource>` constructors that combine two specifications throwing
  `NullReferenceException` for a null operand; they throw `ArgumentNullException`.

### All libraries

- **Added** the feature switch `Xpandables.<Library>.ReflectionFallback.IsSupported` in Data, Events, Handlers,
  Rests, Validations, Net and AspNetCore.Net, set from the MSBuild property `Xpandables<Library>ReflectionFallback`
  by the package's `build` props. It is enabled by default, native AOT included; each reflection path moves
  behind it in the release that ships the generator replacing it. No path consults it yet.
- **Changed** every suppressed analyzer warning states why it is safe; suppressions of warnings the analyzers no
  longer report were removed.

### Build

- **Changed** the AOT gate fails on every trim (`IL2xxx`) and AOT (`IL3xxx`) warning, not five chosen codes, and
  on generator warnings. `AotProbe` gains four stages run by the native binary: SQL builder, connection scope and
  scalar mapping on SQLite; the event tables and outbox entity on SQLite; a request sent through `IRestClient`;
  the result middleware and endpoint validator on a `DefaultHttpContext`.

### Xpandables.Data — connections

- **Changed** a connection scope over a data source holds no connection between commands. Each command leases
  one (`IDataConnectionScope.LeaseAsync` and `Lease`, which return a `DataConnectionLease`) and gives it back
  when it completes; a query keeps its lease until its reader is disposed. The scope pins one connection while a
  transaction is active, once `Connection`, `CreateCommand()` or `EnsureOpenAsync` is used, when it is created
  with `pinConnection`, and for a private SQLite in-memory database. A request no longer holds a pool slot through
  work that is not the database's, and independent commands of one scope may run concurrently (`Task.WhenAll`)
  outside a transaction. Inside one, an overlapping command throws `InvalidOperationException` instead of a
  provider error. The new members of `IDataConnectionScope` have default implementations.
- **Added** `IDataConnectionFactory.DataSource`, the `DbDataSource` scopes lease from; its default
  implementation creates connections through `CreateConnection`. `DataConnectionFactory` returns the provider's
  (`DbProviderFactory.CreateDataSource`) and disposes it with itself; `DataConnectionScope` gains a constructor
  over a `DbDataSource`, and `DataConnectionScopeFactory` one taking `pinConnection`.
- **Added** `AddXDataSource(name, dialect)`, which registers a named database over the `DbDataSource` the
  application registered under the same key (`AddNpgsqlDataSource(..., serviceKey: "main")`): a connection
  scope per container scope, its SQL services and its unit of work, keyed by the name. `AddXDataRepository<TData>(name)`
  registers a scoped repository on it.
- **Changed** `AddXDataUnitOfWork` registers a scoped `IDataConnectionScope` and runs `DataUnitOfWork` on it,
  through the new constructor `DataUnitOfWork(IDataConnectionScope, IDataSqlServiceAccessor, IDataCommandInterceptor?)`:
  a repository injected in a request and one from `GetRepository` share the connection scope, and so its
  transaction. A unit of work created by `DataUnitOfWorkFactory` still owns the scope it creates.
- **Changed** repositories are registered as **Scoped** by default (they were Transient), and a singleton
  registration throws `ArgumentException` in every overload, assembly scanning included: a singleton outlived the
  connection scope of the request it ran on.
- **Fixed** the total of a paged query being unknown (`TotalCount == null`) when asked while its rows were read.
  Outside a transaction the count leases a connection of its own; on a pinned connection the enumeration counts
  first, with the rows in one `DbBatch` when the provider supports batching (PostgreSQL, SQL Server), before
  opening its reader otherwise.
- **Changed** `DataConnectionScopeFactory.CreateScope` and `CreateScopeAsync` return a leasing scope;
  `CreateOpenScope` and `CreateOpenScopeAsync` still return a scope pinned to the connection they opened.
- **Changed** `DataConnectionFactoryProvider` keeps a factory, and the pool of its data source, across
  configuration reloads while its connection string is unchanged (a changed one gets a new factory, as before),
  and disposes its factories with itself. **Fixed** two connection strings differing only in case (a password)
  sharing one factory.
- **Measured** (`ConnectionLeaseBenchmarks`, PostgreSQL 17 in a container, 64 concurrent requests of two
  commands each): with 20 ms of other work between the commands and a pool of 8 connections, the requests
  complete in 47 ms instead of 248 ms. With no other work, a lease per command pays Npgsql's pool reset
  (`DISCARD ALL`) per command instead of per request: 41 ms instead of 24 ms on a pool of 8, 13 ms instead of 11 ms
  on a pool of 64. With `No Reset On Close=true` the lease is as fast or faster in every case (16 ms instead of
  19 ms, 10 ms against 10 ms).
- `AotProbe` gains the `data-leases` stage: a transaction on one pinned connection that refuses an overlapping
  lease, and concurrent counts on leases of their own, from the provider's data source.

### Xpandables.Data — mapping and SQL

- **Changed** the joined `Where`, `OrWhere` and `WhereNot` overloads no longer require dynamic code: predicates are
  combined into a lambda of the delegate type of the predicate naming every joined entity. Predicates over two
  different joined entities (`Where<A>` then `Where<B>`) still combine where dynamic code is supported, and throw
  `NotSupportedException` naming the one-lambda form (`Where<A, B>`) under native AOT.
- **Changed** a row is materialised by a plan compiled once per result type and result-set shape, shared by every
  reader of that shape: value columns of the member's type are read with the reader's typed getter (no boxing),
  references once, and no dictionary or column name is looked up per row. `IDataSqlMapper.CreateMaterializer`
  resolves the plan once per reader, which the repository now does; its default implementation maps row by row.
  The mapper's caches are bounded.
- **Changed** a client-side selector is compiled once per structure: selectors that differ only in the values they
  capture — a query rebuilt per call — share one compiled delegate. Its SQL selects only the columns the selector
  reads, when the entity is created without constructor arguments.
- **Changed** wrapper types (strongly-typed identifiers) are converted through a compiled delegate, reading and
  writing, instead of `MethodInfo.Invoke` per value.
- **Changed** a null column read into a non-nullable constructor parameter gives it its default; it threw
  `NullReferenceException`.
- **Changed** an INSERT's table, columns, getters and statement are resolved once per entity type and builder
  (`DataSqlBuilderBase.GetInsertShape`), instead of `GetProperty`, `GetCustomAttribute` and `GetValue` per call.
- **Added** `IDataSqlBuilder.BuildSelectAndCount` (`SqlPagedQueryResult`): the SELECT and COUNT of a paged query
  from one translation. `QueryPagedAsync` and compiled queries use it; a compiled query builds both when it first
  meets a builder.
- **Changed** a compiled query's UPDATE whose updater sets constant values is translated once per set of updated
  properties; each execution binds its values.
- **Changed** PostgreSQL always binds a set as one array parameter (`= ANY(@p)`), whatever its size:
  `UseCollectionParameters` and `CollectionParameterThreshold` no longer apply to it. **Added** a compiled query may
  take the set as an argument on PostgreSQL (`args.Ids.Contains(e.Id)`); the other dialects still refuse it.
- **Changed** `QueryFirstAsync` and `QueryFirstOrDefaultAsync` read one row in their SQL, `QuerySingleAsync` and
  `QuerySingleOrDefaultAsync` two; a query limited to one row runs with `CommandBehavior.SingleRow`.
- **Added** `DataCommandInterceptorOptions.ExecutedLogLevel`. **Changed** a successful command is logged at `Debug` by
  default (it was `Information`); a slow one stays a warning, and nothing is formatted at a level the logger does
  not write. **Fixed** the interceptor's messages, whose dashes were replacement characters.
- **Changed** the SQL builders reuse one `StringBuilder` per thread.
- **Measured** (`RepositoryBenchmarks`, over `FakeDataSource`, whose reader boxes as providers do; before → after,
  same session): 1 000 entities 194 → 64 µs and 195 → 67 KB; a server projection 155 → 57 µs; a client projection
  in a query rebuilt per call 565 → 102 µs; a page of 20 with its total 179 → 67 µs; an `IN` over 10 values
  92 → 40 µs; an insert 3.2 → 1.1 µs and 4.2 → 1.6 KB. The per-row `MapToResult` of 100 entities: 18.1 → 10.8 µs
  on a provider reader, 32.6 → 28.8 µs on a `DataTableReader`.
- `AotProbe` gains the `data-joins` stage: the outbox claim's filter over a joined row, and the refused
  combination of predicates over two different joined entities, in the native binary.

### Xpandables.Events — native AOT, continued

- **Changed** `[RequiresDynamicCode]` removed from `OutboxStore`, `AddXOutboxStore` and `AddXAllEventStores`: the
  claim's filter over a joined row no longer builds a delegate type at run time.

## v10.0.16 - 2026-09-24

Security and corruption fixes. No public API is removed or changed; the behaviour changes are listed
with each fix. Every fix ships with a regression test that fails on 10.0.15.

### Xpandables.Rests — requests built with `RestRequestBuilder` are safe to share

- **Fixed** one caller's credentials being sent on another caller's request. A definition built by
  `RestRequestBuilder` stored the path, authentication header and headers its factories computed in
  its own fields during attribute building, and the composers read them back after the interceptors
  had awaited. A definition kept in a static field and sent concurrently therefore carried another
  send's bearer token (reproduced: 1 999 of 2 000 concurrent sends). The definition is now
  immutable; `RestClient` resolves a per-send snapshot, and each factory runs exactly once per send.
- **Fixed** a built definition changing when its builder, or a collection passed to it, was modified
  after `Build()`. The definition owns a copy of the builder state and hands out read-only views.
- **Fixed** failure results carrying `HttpClient.DefaultRequestHeaders`, typically including the
  `Authorization` header, which a result header writer could then send to a browser.
- **Fixed** request-dependent services resolved from the root provider. `RestClient` now receives the
  services of the scope that resolved it (new constructor, used by the container) and passes them to
  attribute builders (`IRestAttributeProvider.GetRestAttribute(request, serviceProvider)`), to
  composers and interceptors (resolved per send, `RestRequestContext.Services`,
  `RestResponseContext.Services`) and to stream deserializers (new `CreateDeserializer(type,
  serviceProvider)` / `TryGetDeserializer(type, serviceProvider)` overloads). The default
  `RestRequestFactory` and `RestResponseFactory` registrations no longer capture transient
  interceptors in a singleton. The new interface members have default implementations.

### Xpandables.Net — `ElementCollection` storage is never shared implicitly

- **Fixed** `ElementCollection.Empty` being one process-wide mutable instance, which `Copy()` of an
  empty collection and several APIs (`ToErrors()`, validation and exception extensions, the JSON
  converter for `null`) handed out. The first caller to add to it wrote into every later "empty"
  collection — headers and errors of unrelated requests — and concurrent adds corrupted it.
  `Empty` and `Copy()` now return a new collection. Same fix for `ConcurrentElementCollection.Empty`.
- **Fixed** `ElementCollection.Equals` returning `true` for collections of different sizes, and
  `GetHashCode` depending on insertion order and key casing while `Equals` did not.
- **Fixed** `ToDictionary()` and the conversion to `ReadOnlyDictionary` producing case-sensitive
  dictionaries from a case-insensitive collection, and `FromDictionary` storing keys that differ only
  in case twice.
- **Fixed** `Result.ToResult<TValue>()` sharing its headers, errors and extensions with the source
  result.
- **Changed** adding to `default(ElementCollection)` throws `InvalidOperationException` with an
  explanation instead of `NullReferenceException`.
- **Changed** `ConcurrentElementCollection` compares keys case-insensitively, like
  `ElementCollection`, merges values with the same rule (no duplicate values), compares and hashes
  by content rather than enumeration order, and enumerates without taking every lock.

### Xpandables.Handlers — pipeline ordering never mutates the container's array

- **Fixed** behaviors silently dropped or run twice. Pipeline ordering sorted in place the array
  returned by `GetServices`, which the container shares within a scope (and across scopes for
  singletons); concurrent first dispatches interleaved their sorts (reproduced: 199 of 200 cold
  runs), and the corrupted order stayed cached. The array is no longer modified; a sorted copy is
  used only when the registration order differs from the configured order.
- **Fixed** transient behaviors constructed twice per dispatch with containers that do not return an
  array from `GetServices`.
- **Fixed** a cached response being served to callers the authorization behavior would have refused.
  `HandlerOptions.Default` ordered `CachingBehavior` (1) before `AuthorizationBehavior` (2); a cache
  hit returns without running the rest of the pipeline, so once an authorized caller had filled the
  cache, an anonymous caller, or one without the required role, received the same response unchecked.
  The default order is now `ExceptionBehavior` (0), `AuthorizationBehavior` (1), `CachingBehavior`
  (2). Applications that register their own `HandlerOptions` keep their order and should check it.

### Xpandables.Data — compiled queries under concurrency

- **Fixed** a compiled query crashing (`NullReferenceException`) or executing an empty statement when
  several threads ran it for the first time. The cached statement was a nullable struct written
  through `??=`, which is not atomic; it is now published as an immutable reference. The cached
  parameter list is read-only, and the per-builder plan lookup no longer allocates a closure.

### Xpandables.Validations — validators are built in the caller's scope

- **Fixed** `ValidatorFactory` registered as a singleton, so validators were resolved from the root:
  a validator depending on a scoped service was built outside the request (or rejected by scope
  validation), and disposable transient validators were kept by the root until shutdown. The factory
  is now scoped, as its documentation already stated.
- **Fixed** `AddXValidators` registering the default validator, the resolvers and the scanned
  validators again on each call; a validator could run twice.

### Build

- **Changed** packages are generated on build in the `Release` configuration only, so a `Debug`
  build or test run never overwrites the packages in the output folder.

## v10.0.15 - 2026-09-12

### Xpandables.Data — compiled queries and a clearer name for the query object

- **Renamed** `IDataSpecification` → `IDataQuery`, `DataSpecification` → `DataQuery`,
  `DataSpecificationBuilder` → `DataQueryBuilder`, `IJoinSpecification` → `IJoinClause` and
  `OrderSpecification` → `OrderClause`. The type describes a full query (projection, joins, grouping,
  ordering, paging), not a predicate; the *Specification* name now belongs only to
  `System.Validations`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** compiled queries: `DataQuery.Compile(...)` runs the fluent factory once, property reads
  off the argument type — your own `IDataQueryArgs` record, or a ready-made `DataQueryArgs<T1..T8>`
  holder — become SQL parameter placeholders, and `Bind(...)` fills them at execution time. An `int` slot also drives `Skip`, `Take`, `Top` and `Page`, which are then
  parameterised rather than inlined. The SQL is produced once per `IDataSqlBuilder`; the repository
  skips translation entirely. `BuildSelect` drops from 2.5 µs / 6 KB to about 100 ns / 0.5 KB per call.
- **Replaced** `DataQuery.For<T>(string source)` by `For<T>(DataQuerySource)`. The string overload
  guessed the source's nature from its text — `Contains("SELECT")` — and quoted everything else as
  an identifier, so `For<T>("dbo.GetOrders()")` produced `FROM [dbo.GetOrders()]`. `DataQuerySource`
  states the kind: `Table(name, schema)` is quoted by the dialect, `Raw($"…")` and `Subquery($"…")`
  keep their text and turn interpolated values into parameters, `Subquery(IDataQuery)` translates a
  nested query with shared parameters. The SQL-injection caveat on the source is gone with the
  unparameterised path. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `QuoteIdentifier` in the five dialects to escape the closing quote character inside a
  name (`a]b` → `[a]]b]`) instead of only trimming outer quotes.
- **Changed** `DataSqlBuilderBase.AppendPaging` to receive rendered operands (`string?`) instead of
  `int?`, so a dialect emits a parameter reference and a literal the same way. Custom dialects must
  update the override. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `SqlParameter.ArgumentIndex`, `ArgumentTransform` and `IsArgument`; applying an unbound
  placeholder to a command throws.
- **Improved** the mapper: a client-side selector is now compiled once per expression instance and
  shared across readers, instead of once per `QueryAsync`. Materialising 100 rows through an
  untranslatable selector drops from 203 µs to 22 µs when the query is compiled or held in a static
  field.
- **Renamed** the `Xpandables.Handlers.Generators` package to `Xpandables.Generators`: one analyzer
  package now carries every Xpandables source generator. Generators have no runtime dependency and
  react only to the types of their own library, so a single package costs nothing for libraries a
  project does not use. Update the package reference; the generated code is unchanged.
- **Added** `[DataQueryArgs]` and the `DataQueryArgsGenerator` in `Xpandables.Generators`: a
  `partial` argument type gets its `IDataQueryArgs` implementation, `ReadSlots()` and a registration
  of its slot order with a constructor-based placeholder factory, all generated at build time, with
  diagnostics XDQ001–XDQ003 for shapes that could not work. The library discovers nothing about an
  argument type at run time — no reflection, no `GetUninitializedObject`, no compiled lambda — so
  Native AOT behaves exactly like the JIT. A type written without the generator is registered with
  `DataQueryArgs.Register<T>(placeholder, slotNames)`; an unregistered type is rejected by `Compile`.
- **Added** the `System.Data.Benchmarks` project (BenchmarkDotNet) behind these numbers.

## v11.1.0 - 2026-08-10

### Xpandables.AsyncPaged — paged LINQ now shadows the BCL names

- **Renamed** every `IAsyncPagedEnumerable<T>` operator to its `System.Linq.AsyncEnumerable` name,
  dropping the `Paged`/`PagedAsync` suffix. The paged overload wins on the receiver conversion, so
  `source.Where(...).Select(...)` stays paged instead of silently degrading to `IAsyncEnumerable<T>`.
- **Added** `IOrderedAsyncPagedEnumerable<T>` with `ThenBy` and `ThenByDescending`. Multi-key ordering
  applies all keys in a single **stable** sort; previously it was unstable and `ThenBy` was unreachable.
- **Added** the operators that had no paged counterpart: `Order`, `OrderDescending`, `ExceptBy`,
  `IntersectBy`, `UnionBy`, `LeftJoin`, `RightJoin`, `CountBy`, `AggregateBy`, `Index`, `Shuffle`,
  and `Take(Range)`.
- **Completed** overload parity with the BCL — indexed and cancellation-aware asynchronous selectors
  for `Select`, `Where`, `TakeWhile`, `SkipWhile`, `SelectMany`, `DistinctBy`, `GroupBy`, `Join`,
  `GroupJoin`, `LeftJoin`, `RightJoin`, `AggregateBy`, and the three-sequence `Zip`.
- **Removed** three non-BCL overloads that became ambiguous under lambda inference, and narrowed
  `Cast`/`OfType` to a single type argument. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).

## v10.0.1 - 2026-02-20

﻿# 📦 Xpandables.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Results.svg)](https://www.nuget.org/packages/Xpandables.Results)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Results.svg)](https://www.nuget.org/packages/Xpandables.Results)

**A comprehensive, modular .NET library for building modern, scalable applications with clean architecture patterns**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Documentation](#-documentation) • [Architecture](#-architecture) • [Contributing](#-contributing)

---

## 📋 Overview

**Xpandables.Net** is a powerful, production-ready library ecosystem designed to accelerate .NET application development while promoting best practices, clean architecture, and maintainable code. Built with **.NET 10** and leveraging the latest C# language features, it provides a rich set of tools for enterprise-grade applications.

### 💡 Philosophy

- **🧩 Modular Design**: Pick only what you need - each package is independently versioned and maintained
- **⚡ Performance First**: Built for high-performance scenarios with AOT compatibility
- **🔒 Type Safety**: Leverage strong typing to catch errors at compile time
- **✅ Testability**: Designed with unit testing and integration testing in mind
- **📖 Well Documented**: Comprehensive XML documentation for IntelliSense support

---

## 🎯 Key Features

### Core Capabilities

| Feature | Description | Package |
|---------|-------------|---------|
| ✅ **Result Pattern** | Robust error handling with HTTP-aware result types | [Xpandables.Results](./System.Results/README.md) |
| 🎁 **Optional Values** | Null-safe optional value handling (like Rust's Option) | [Xpandables.Optionals](./System.Optionals/README.md) |
| 📡 **Mediator Pattern** | CQRS and request/response pipeline implementation | [Xpandables.Results.Tasks](./System.Results.Tasks/README.md) |
| 🔗 **Pipeline Decorators** | Validation, transaction, and event decorators | [Xpandables.Results.Pipelines](./System.Results.Pipelines/README.md) |
| ✔️ **Validation** | Flexible validation framework with specifications | [Xpandables.Validation](./System.Validation/README.md) |
| 💾 **Repository Abstractions** | Generic repository and unit of work interfaces | [Xpandables.Entities](./System.Entities/README.md) |
| 🗃️ **EF Core Repository** | Entity Framework Core repository with DataContext | [Xpandables.Entities.EntityFramework](./System.Entities.EntityFramework/README.md) |
| 🛢️ **ADO.NET Data Access** | ADO.NET repository with SQL builders and connection management | [Xpandables.Data](./System.Data/README.md) |
| 🌐 **REST Client** | Type-safe, attribute-based HTTP client | [Xpandables.Rests](./System.Rests/README.md) |
| 📝 **Event Sourcing** | Complete event sourcing with W3C trace context support | [Xpandables.Events](./System.Events/README.md) |
| 🗄️ **Event Store** | ADO.NET event store with outbox/inbox pattern | [Xpandables.Events.Data](./System.Events.Data/README.md) |
| 🔄 **Async Paging** | Asynchronous enumerable extensions and pagination | [Xpandables.AsyncPaged](./System.AsyncPaged/README.md) |
| 🌐 **W3C Trace Context** | Distributed tracing with traceparent header support | [AspNetCore.Events](./AspNetCore.Events/README.md) |

---

## 🚀 Getting Started

### Prerequisites

- **.NET 10 SDK** or later
- **Visual Studio 2026 (or later)** or **JetBrains Rider 2025.3+** (recommended)
- Basic understanding of C# and async/await patterns

### Installation

Install the packages you need via NuGet Package Manager:

```bash
# Core operation result handling
dotnet add package Xpandables.Results

# Optional value handling
dotnet add package Xpandables.Optionals

# Mediator and pipeline support
dotnet add package Xpandables.Results.Tasks

# Pipeline decorators
dotnet add package Xpandables.Results.Pipelines

# Validation framework
dotnet add package Xpandables.Validation

# Repository abstractions
dotnet add package Xpandables.Entities

# EF Core repository implementation
dotnet add package Xpandables.Entities.EntityFramework

# ADO.NET data access
dotnet add package Xpandables.Data

# REST client
dotnet add package Xpandables.Rests

# Event sourcing
dotnet add package Xpandables.Events
dotnet add package Xpandables.Events.Data

# Async paging
dotnet add package Xpandables.AsyncPaged
dotnet add package Xpandables.AsyncPaged.Linq
dotnet add package Xpandables.AsyncPaged.Json

# ASP.NET Core integration
dotnet add package Xpandables.AspNetCore.Net
dotnet add package Xpandables.AspNetCore.AsyncPaged
dotnet add package Xpandables.AspNetCore.Events
dotnet add package Xpandables.AspNetCore.Results
dotnet add package Xpandables.AspNetCore.Composition
```

### Quick Example

```csharp
using System.Results;
using System.Results.Requests;
using System.Optionals;

// Define a request
public sealed record GetUserQuery(Guid UserId) : IRequest<User>;

// Handle the request
public sealed class GetUserHandler : IRequestHandler<GetUserQuery, User>
{
    private readonly IUserRepository _repository;
    
    public GetUserHandler(IUserRepository repository) 
        => _repository = repository;
    
    public async Task<Result<User>> HandleAsync(
        GetUserQuery request, 
        CancellationToken cancellationToken)
    {
        // Fetch user with Optional to handle null cases
        Optional<User> user = await _repository
            .FindByIdAsync(request.UserId, cancellationToken);
        
        return user
            .Bind(u => Result.Success(u).Build())
            .Empty(() => Result
                .NotFound<User>("userId", "User not found"));
    }
}
```

---

## 📚 Documentation

### Package Documentation

Each package has detailed documentation with examples and API references:

#### Foundation Packages
- 🔧 [**Xpandables.Primitives**](./System.Primitives/README.md) - Core primitives and utilities
- ✅ [**Xpandables.Results**](./System.Results/README.md) - Result pattern handling with request/handler pattern
- 🎁 [**Xpandables.Optionals**](./System.Optionals/README.md) - Null-safe optional value types

#### Application Layer
- 📡 [**Xpandables.Results.Tasks**](./System.Results.Tasks/README.md) - Mediator pattern and request dispatching
- 🔗 [**Xpandables.Results.Pipelines**](./System.Results.Pipelines/README.md) - Pipeline decorators for validation, transactions, events
- ✔️ [**Xpandables.Validation**](./System.Validation/README.md) - Specification pattern and rule validators
- 🧩 [**Xpandables.Composition**](./System.Composition/README.md) - MEF-based service composition

#### Data Access
- 💾 [**Xpandables.Entities**](./System.Entities/README.md) - Repository and Unit of Work abstractions
- 🗃️ [**Xpandables.Entities.EntityFramework**](./System.Entities.EntityFramework/README.md) - EF Core repository with DataContext
- 🛢️ [**Xpandables.Data**](./System.Data/README.md) - ADO.NET repository with SQL builders

#### Event Handling
- 📝 [**Xpandables.Events**](./System.Events/README.md) - Event sourcing and domain events
- 🗄️ [**Xpandables.Events.Data**](./System.Events.Data/README.md) - ADO.NET event store with outbox/inbox pattern

#### HTTP & REST
- 🌐 [**Xpandables.Rests**](./System.Rests/README.md) - Type-safe REST client with attribute-based routing

#### Async & Utilities
- 🔄 [**Xpandables.AsyncPaged**](./System.AsyncPaged/README.md) - Async paged collections
- 🔄 [**Xpandables.AsyncPaged.Linq**](./System.AsyncPaged.Linq/README.md) - LINQ extensions for async paging
- 📄 [**Xpandables.AsyncPaged.Json**](./System.AsyncPaged.Json/README.md) - JSON serialization for paged data

#### ASP.NET Core Integration
- 🌐 [**Xpandables.AspNetCore.Net**](./AspNetCore.Net/README.md) - ASP.NET Core minimal API with endpoint routing
- 📄 [**Xpandables.AspNetCore.AsyncPaged**](./AspNetCore.AsyncPaged/README.md) - Async paged response formatters
- 🌐 [**Xpandables.AspNetCore.Events**](./AspNetCore.Events/README.md) - W3C trace context middleware
- ✅ [**Xpandables.AspNetCore.Results**](./AspNetCore.Results/README.md) - Result type HTTP integrations
- 🔌 [**Xpandables.AspNetCore.Composition**](./AspNetCore.Composition/README.md) - MEF-based service composition

---

## 🏗️ Architecture

Xpandables.Net follows clean architecture principles with clear separation of concerns:

```
┌─────────────────────────────────────────┐
│         Presentation Layer              │
│  (AspNetCore.Net, AspNetCore.Events,    │
│   AspNetCore.AsyncPaged,                │
│   AspNetCore.Results)                   │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│         Application Layer               │
│  (Xpandables.Results, Xpandables.Results.Tasks, │
│   Xpandables.Results.Pipelines,         │
│   Xpandables.Composition)               │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│           Domain Layer                  │
│ (Xpandables.Events, Xpandables.Optionals,       │
│  Xpandables.Primitives, Xpandables.Validation,  │
│  Xpandables.AsyncPaged)                 │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│       Infrastructure Layer              │
│  (Xpandables.Entities.EntityFramework,  │
│   Xpandables.Data, Xpandables.Events.   │
│   Data, Xpandables.Rests,               │
│   Xpandables.AsyncPaged.Linq)           │
└─────────────────────────────────────────┘
```

### Design Patterns Implemented

- 📂 **Repository Pattern** - Abstraction over data access
- 🔄 **Unit of Work** - Transaction management
- 📡 **Mediator Pattern** - Decoupled request handling
- 🎨 **Decorator Pattern** - Pipeline behaviors
- 📋 **Specification Pattern** - Business rule encapsulation
- 📝 **Event Sourcing** - Event-driven architecture
- 🔀 **CQRS** - Command Query Responsibility Segregation
- ✅ **Result Pattern** - Functional error handling

---

## 💎 Highlights

### 1. Operation Results - Railway Oriented Programming

```csharp
using System.Results;

public async Task<Result<Order>> CreateOrderAsync(CreateOrderRequest request)
{
    // Validate
    if (string.IsNullOrEmpty(request.CustomerId))
        return Result.Failure<Order>("customerId", "Customer ID is required");

    // Create order
    var order = new Order { CustomerId = request.CustomerId };
    await _repository.AddAsync(order);

    return Result.Created(order)
        .WithLocation($"/api/orders/{order.Id}");
}
```

### 2. Type-Safe REST Client

```csharp
using System.Rests;

[RestPost("/api/users")]
public sealed record CreateUserRequest(string Name, string Email) 
    : IRestRequest<User>, IRestString;

var response = await _restClient.SendAsync(
    new CreateUserRequest("John", "john@example.com"));
    
var user = response.Result;
```

### 3. Fluent Validation with Specifications

```csharp
using System.ComponentModel.DataAnnotations;

// Create specifications using factory methods
var nameSpec = Specification.IsNotNull<User, string>(u => u.Name);
var emailSpec = Specification.Contains<User>(u => u.Email, "@");
var ageSpec = Specification.GreaterThan<User, int>(u => u.Age, 18);

// Combine specifications
var validUser = Specification.All(nameSpec, emailSpec, ageSpec);

// Check if satisfied
if (validUser.IsSatisfiedBy(user))
{
    Console.WriteLine("User meets all criteria");
}

// Use in LINQ queries
var activeAdults = users.Where(validUser.Expression.Compile());
```

### 4. Event Sourcing with Aggregates

```csharp
using System.Events.Aggregates;

public sealed class OrderAggregate : Aggregate
{
    public string OrderNumber { get; private set; } = string.Empty;
    public decimal TotalAmount { get; private set; }

    public static OrderAggregate Create(string orderNumber, decimal amount)
    {
        var aggregate = new OrderAggregate();
        aggregate.AppendEvent(new OrderCreatedEvent
        {
            OrderNumber = orderNumber,
            Amount = amount
        });
        return aggregate;
    }

    public void AddItem(string productId, decimal price)
    {
        AppendEvent(new ItemAddedEvent { ProductId = productId, Price = price });
    }

    // Event handlers (called automatically)
    private void On(OrderCreatedEvent evt)
    {
        OrderNumber = evt.OrderNumber;
        TotalAmount = evt.Amount;
    }

    private void On(ItemAddedEvent evt)
    {
        TotalAmount += evt.Price;
    }
}

// Usage
var order = OrderAggregate.Create("ORD-001", 100m);
order.AddItem("PROD-1", 25m);
await _aggregateStore.SaveAsync(order);
```

### 5. W3C Trace Context for Distributed Tracing

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Register event context with W3C trace support
builder.Services.AddXEventContext();
builder.Services.AddXEventContextMiddleware();

var app = builder.Build();

// Middleware reads traceparent header (W3C format) and establishes EventContext
app.UseXEventContextMiddleware();

app.MapPost("/api/orders", async (
    CreateOrderRequest request,
    IEventContextAccessor context,
    CancellationToken ct) =>
{
    // CorrelationId is automatically populated from traceparent header
    // or Activity.Current.Id, or generated as GUID string
    var correlationId = context.Current.CorrelationId; // W3C trace ID string

    // Events inherit correlation/causation for distributed tracing
    var order = OrderAggregate.Create(request.OrderNumber, request.Amount);
    await orderStore.SaveAsync(order, ct);

    return Results.Created($"/api/orders/{order.StreamId}", order);
});

app.Run();
```

---

## 🧪 Testing

The library includes comprehensive unit tests demonstrating usage patterns:

```bash
# Run all tests
dotnet test

# Run specific test project
dotnet test Xpandables.Net.UnitTests
```

---

## 📦 All Packages

| Package | Description |
|---------|-------------|
| **Xpandables.Results** | Result pattern types with request/handler pattern |
| **Xpandables.Results.Tasks** | Mediator for dispatching requests to handlers |
| **Xpandables.Results.Pipelines** | Pipeline decorators (validation, transactions, events) |
| **Xpandables.Optionals** | Null-safe optional value handling |
| **Xpandables.Primitives** | Core primitives and utilities |
| **Xpandables.Validation** | Specification pattern and rule validators |
| **Xpandables.Composition** | MEF-based service composition |
| **Xpandables.Events** | Domain events and event sourcing with W3C trace IDs |
| **Xpandables.Events.Data** | ADO.NET event store with outbox/inbox pattern |
| **Xpandables.Entities** | Repository and Unit of Work abstractions |
| **Xpandables.Entities.EntityFramework** | EF Core repository with DataContext |
| **Xpandables.Data** | ADO.NET repository with SQL builders and connection management |
| **Xpandables.Rests** | Type-safe REST client |
| **Xpandables.AsyncPaged** | Async paged collections |
| **Xpandables.AsyncPaged.Linq** | LINQ extensions for async paging |
| **Xpandables.AsyncPaged.Json** | JSON serialization for paged data |
| **Xpandables.AspNetCore.Net** | ASP.NET Core minimal API integrations |
| **Xpandables.AspNetCore.AsyncPaged** | ASP.NET Core async paged response formatters |
| **Xpandables.AspNetCore.Events** | W3C trace context middleware for event correlation |
| **Xpandables.AspNetCore.Results** | ASP.NET Core result type integrations |
| **Xpandables.AspNetCore.Composition** | MEF-based ASP.NET Core service composition |

---

## 🤝 Contributing

Contributions are welcome! Please feel free to submit a Pull Request. For major changes, please open an issue first to discuss what you would like to change.

### Development Setup

1. Clone the repository
   ```bash
   git clone https://github.com/Francescolis/Xpandables.Net.git
   ```

2. Open in Visual Studio 2026 (or later) or Rider 2025.3+

3. Build the solution
   ```bash
   dotnet build
   ```

4. Run tests
   ```bash
   dotnet test
   ```

---

## 📄 License

This project is licensed under the **Apache License 2.0** - see the [LICENSE](LICENSE) file for details.

```
Copyright © Kamersoft 2025
Licensed under the Apache License, Version 2.0
```

---

## 👤 Author

**Francescolis**
- GitHub: [@Francescolis](https://github.com/Francescolis)
- Company: Kamersoft

---

## 💬 Support

If you find this library useful, please consider:
- ⭐ Starring the repository
- 🐛 Reporting issues
- 💡 Suggesting new features
- 📝 Improving documentation

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>

