# Breaking changes

## 10.1.0

10.1.0 is assembled lot by lot; this section grows with each one. The steps to upgrade a database and an
application are in [MIGRATION.md](MIGRATION.md).

### Event tables: new key and columns

| Table | Change |
|---|---|
| `EventInbox` | Primary key `(KeyId, Consumer)` instead of `KeyId`; the unique index on the pair is dropped. |
| `EventOutbox` | New column `OrderingKey` (256 characters, nullable) and index `(OrderingKey, Sequence)`. |
| `EventSnapshot` | New column `StreamVersion` (nullable) and index `(OwnerId, Sequence DESC)`. |
| SQL Server defaults | Tables `EventDomain`, `EventInbox`, `EventOutbox`, `EventSnapshot` (were `DomainEvents`, `InboxEvents`, `OutboxEvents`, `SnapshotEvents`). |
| SQLite | Scripts rewritten: `Sequence` is the `INTEGER PRIMARY KEY AUTOINCREMENT`, `KeyId` unique, no schema. |

**Why.** A second consumer of one event violated the inbox key and never ran. Strict per-aggregate
delivery needs the ordering key where the claim can see it. A snapshot must record the version it was
taken at. The SQL Server defaults named tables no store reads, and the SQLite schema could not store an
event at all.

**Migration.** Run `GetCreateAllTablesScript` of your dialect again: the PostgreSQL and SQL Server
scripts upgrade 10.0 tables in place and can be run at every start. SQLite never had a working event
schema: drop the old tables and create them. See [MIGRATION.md](MIGRATION.md) for the SQL if you manage
the schema yourself, and for SQL Server databases created with the old default names.

### Snapshots are stored as their memento

`SnapshotEvent.Memento` is no longer serialized through `IMemento`: a snapshot stores the memento's
registered name and its own JSON. `ISnapshotEvent` gains `StreamVersion`; `SnapshotEvent.StreamVersion`
is required; `IDataEventSnapshot` gains `StreamVersion`. The store restores the aggregate's identity and
version; an aggregate opts in by implementing `IOriginator<TMemento>`.

**Why.** Through the empty interface every memento was written as `{}` and reading it back failed: no
snapshot could ever be restored.

**Migration.** Implement `IOriginator<TMemento>` with a concrete memento type (a `record` works), and
register memento types — `AddXEventTypes` does it for the assemblies it scans. `Restore` no longer needs
to set `StreamId` or `StreamVersion` on an `Aggregate`. Snapshots written by 10.0 are ignored and
replaced; nothing to migrate. A custom `IDataEventSnapshot` adds a nullable `StreamVersion`; a custom
`ISnapshotEvent` adds `StreamVersion`.

### Outbox: attempts, claims and ordering

- An attempt is counted when an event is claimed; `FailAsync` no longer increments `AttemptCount`, and
  `ReleaseAsync` gives the attempt back.
- `IOutboxStore` gains `ClaimAsync` and `ReleaseAsync` (with default implementations over
  `DequeueAsync` and `FailAsync`); `CompletedOutboxEvent` and `FailedOutboxEvent` gain `ClaimId`.
- A released or new event with a future `NextAttemptOn` is not claimed before it, whatever its status.
- `IDataEventOutbox` gains `OrderingKey` (and the `OrderingKeyMaxLength` constant); `IIntegrationEvent`
  gains `OrderingKey` (default `null`; `IntegrationEvent<TDomainEvent>` returns the stream of its domain
  event). An event whose key is longer than 256 characters is rejected by `EnqueueAsync`.
- `SchedulerOptions` validates that `ClaimTimeoutMs` exceeds `EventProcessingTimeout`.

**Why.** An event that crashed its worker was never failed and so retried forever; a stale worker could
overwrite the outcome of the one that took over; the events of one aggregate could be delivered out of
order.

**Migration.** Custom `IOutboxStore` implementations keep working through the default members; implement
`ClaimAsync` to fence by claim. A custom `IDataEventOutbox` adds `OrderingKey`. Override
`IntegrationEvent.OrderingKey` to order events by another key, or return `null` to opt out.

### Inbox: deferred deliveries throw

`InboxReceiveResult`, `CompletedInboxEvent` and `FailedInboxEvent` gain `ClaimId`. When the inbox
reports an event in progress on another worker, or waiting for its retry, the inbox decorator throws
`EventDeferredException` instead of returning. `AddXEventConsumerInboxBehavior` no longer rewrites the
consumer registrations; the inbox applies at dispatch to consumers implementing `IInboxConsumer`.

**Why.** The delivery used to be acknowledged although the consumer had not run, and the event was lost
for it.

**Migration.** The built-in scheduler releases a deferred event and delivers it again. Code that calls
the inbox directly should treat `EventDeferredException` as "deliver again later", not as a failure.

### Publishing

- Subscribers and consumers run one after another; every one runs even when another fails. A single
  failure is rethrown as thrown; several are reported as an `AggregateException`.
- `CompositeEventPublisher` runs its publishers one after another, with the same failure rule.
- Publishing a collection of events publishes them in order, stops at the first failure and rethrows it
  as thrown; it no longer wraps it in an `InvalidOperationException`.
- Consumers of a base type or of an interface receive derived events.
- `EventRegistryMode.Default` uses `StaticEventConsumerRegistry`. `IEventConsumerRegistry` gains
  `GetWrappers` (default implementation: the exact-type lookup).

**Why.** Consumers sharing a scope ran concurrently on its services; the first failure hid the others and
kept the next consumers from running; a consumer of `IIntegrationEvent` was never called.

**Migration.** Code catching `InvalidOperationException` around a collection publish catches the
consumer's exception, or `AggregateException` for a single publish with several failures. A consumer
registered for an interface now also receives the events implementing it: check that this is intended.

### Registration

- `IIntegrationEvent<TDomainEvent>` is covariant (`out`) and declares `DomainEvent`.
- `EventNameAttribute` derives from `TypeRegistryNameAttribute`.
- `CacheTypeResolver` registers every type under `GetRegisteredName` (its declared name when it has
  one); it skips compiler-generated types and open generic definitions; a simple name shared by two
  types without a declared name becomes ambiguous rather than failing the scan.
- `AddXEventConsumers` registers consumers that are not sealed, closes generic consumers over the
  scanned events, and registers each consumer once. A generic consumer of another shape throws
  `NotSupportedException`. `AddXEventConsumer<TEvent, TConsumer>(null)` registers a consumer type once.

**Why.** Events with a declared name could not be read back after a whole-assembly scan, which also
threw on compiler-generated types; non-sealed consumers were skipped silently; scanning twice ran every
consumer twice.

**Migration.** A custom `IIntegrationEvent<TDomainEvent>` implements `DomainEvent`. Resolving an
ambiguous simple name now fails with both types named: give one a `[RegisteredTypeName]`.

### Event store

- A soft-deleted stream is hidden from `ReadStreamAsync`, `ReadAllStreamsAsync`, `StreamExistsAsync`,
  `GetLatestSnapshotAsync` and the subscriptions; appending to it continues after the hidden events.
  Deleting a stream deletes (or soft-deletes) its snapshots.
- `ReadAllStreamsRequest.MaxCount = 0` reads without limit.
- `EnvelopeResult.StreamVersion` of a snapshot is the stream version it was taken at.
- Subscriptions read through scopes of their own: an `EventStore` built without an
  `IServiceScopeFactory` (new constructor overload) cannot subscribe. A failing subscription reports to
  `OnError`, or rethrows from `DisposeAsync`.
- `ExpectedVersion == null` appends after the current version; a conflict throws
  `StreamConcurrencyException` (an `InvalidOperationException`).

**Why.** Soft deletion changed a status that nothing read; subscriptions used the creating request's
connection after it ended and failed silently.

**Migration.** Resolve `IEventStore` from the container, or pass an `IServiceScopeFactory`, to
subscribe. Handle `OnError` on long-lived subscriptions.

### System.Data

- `DataSqlBuilderBase` gains `protected virtual BuildJoinParameterBindings`; the parameters of a join's
  `ON` predicate and of a joined predicate are bound by position when the types match.
- `LiteDataSqlBuilder` no longer qualifies table names with the `[Table]` schema.

**Why.** Both sides of a self-join were bound to the same table, producing wrong SQL without an error;
SQLite has no schemas.

**Migration.** None, unless a custom builder overrides `AppendJoins` and relied on the type-based binding.

### System.Data: registrations, providers and inserts

- A registration that makes a choice replaces the previous one: `AddXDataConnection*` and
  `AddXDataConnectionFactory` now keep the **last** connection factory (they kept the first), like the SQL
  builders. The other `Add*` methods no longer add duplicates.
- `DataRepository<T>` throws `InvalidOperationException` when its connection scope and SQL builder are of
  different dialects, and `ArgumentNullException` (not `NullReferenceException`) for a null accessor.
- `DataConnectionFactoryProvider` throws `InvalidOperationException` for a connection string without
  `Provider=` when no provider name is passed; it used to assume SQL Server.
- `SqlParameterTypeMapperFactory.GetMapper` throws `ArgumentOutOfRangeException` for an unknown dialect.
- A PostgreSQL `DateTime` parameter no longer carries `DbType.DateTime`; a parameter whose CLR type the dialect
  does not map no longer carries `DbType.Object`.
- `MyDataSqlBuilder.BuildInsertWithIdentity` emits `; SELECT LAST_INSERT_ID();` instead of `RETURNING`;
  `OracleDataSqlBuilder.BuildInsertWithIdentity` adds a typed output parameter; `OracleDataSqlBuilder`
  overrides `BuildInsertBatch` with `INSERT ALL`.
- `IDataSqlBuilder` gains `BuildInsertBatches` (default implementation) and `DataSqlBuilderBase` gains
  `protected virtual int MaxParametersPerStatement`; `InsertAsync(IEnumerable<T>)` may run several statements,
  in a transaction it opens when none is active.

**Why.** A SQL Server connection registered first kept serving SQL written by the PostgreSQL builder registered
after it; a PostgreSQL connection string was silently given the SqlClient factory; `DbType.DateTime` is
`timestamptz` for Npgsql, which rejects local and unspecified values; `DbType.Object` is `sql_variant` on SQL
Server; MySQL has no `RETURNING`; Oracle's key never came back; a batch above 2 100 parameters failed on SQL
Server.

**Migration.** Register one connection factory, or the one you want last. Add `Provider=<invariant name>` to
configuration connection strings. A custom builder overriding `BuildInsertBatch` can override
`MaxParametersPerStatement`.

### System.Data: connections

- A `DataConnectionScope` from `DataConnectionScopeFactory.CreateScope`, `CreateScopeAsync` or
  `AddXDataConnectionScope` leases a connection per command: session state (`SET` options, temporary tables,
  `sp_setapprole`) does not survive from one command to the next outside a transaction. `CreateOpenScope` and
  `CreateOpenScopeAsync`, and a scope created over a `DbConnection`, still pin one connection.
- Inside a transaction, a command started while another command or an open reader holds the transaction's
  connection throws `InvalidOperationException`. On SQLite, or on SQL Server with MARS, such overlapping commands
  used to run.
- `IDataConnectionScope` gains `LeaseAsync` and `Lease`, and `IDataConnectionFactory` gains `DataSource`, all with
  default implementations. A custom scope keeps working on its one connection.
- `AddXDataUnitOfWork` registers a scoped `IDataConnectionScope`, and the unit of work no longer owns it: it is
  the one injected repositories use, and the container disposes it. `DataUnitOfWork` gains a second constructor,
  taking the scope: a registration by type (`AddScoped<IDataUnitOfWork, DataUnitOfWork>()`) is ambiguous once a
  scope is registered, and `new DataUnitOfWork(null!, ...)` no longer compiles.
- Repositories are registered as Scoped by default instead of Transient, and a singleton registration throws
  `ArgumentException`.
- `DataConnectionFactory` is `IDisposable` and `IAsyncDisposable` (it disposes its data source);
  `DataConnectionFactoryProvider` no longer drops its factories on a configuration reload.

**Why.** A scope held one connection from its first command to the end of the request — through rendering,
HTTP calls, and the scheduler's whole batch — so a pool was exhausted by requests that were not using it, and
one scope could not run two commands at once. The unit of work opened a scope of its own, so a repository
injected in the same request was outside its transaction. A singleton repository kept the connection scope of
the first request for the application's lifetime.

**Migration.** Wrap statements that rely on session state in a transaction, or create the scope with
`pinConnection: true` (`new DataConnectionScopeFactory(factory, pinConnection: true)`). Finish reading a query
before the next command of the same transaction. Register the unit of work with `AddXDataUnitOfWork()`. Register
repositories as Scoped or Transient.

### System.Data: mapping and SQL

- A successful command is logged at `Debug` by default (`DataCommandInterceptorOptions.ExecutedLogLevel`); it was
  `Information`.
- On PostgreSQL a set is always `= ANY(@p)`, one array parameter; `UseCollectionParameters` and
  `CollectionParameterThreshold` no longer apply there.
- The SQL of a client-side selector selects only the columns it reads (for an entity created without constructor
  arguments): a custom `IDataSqlMapper` receives only those.
- A null column read into a non-nullable constructor parameter gives it its default instead of throwing.
- Under native AOT, predicates over two different joined entities combined by two calls throw
  `NotSupportedException`; write them as one lambda.
- `QueryFirst*` and `QuerySingle*` add a limit (`LIMIT`, `TOP`, `FETCH FIRST`) to a query built with `DataQuery`.
- A builder that overrides `BuildSelect` or `BuildCount` overrides `BuildSelectAndCount` too; one that overrides
  `BuildSetClause` sees a compiled query's constant UPDATE translated once per set of properties.

**Why.** Logging every command at `Information` buried everything else; an `IN` list's text changed with the size
of the set, so PostgreSQL planned it again for every size; reading every column for a selector that uses two
wasted the transfer; the null argument threw from inside a compiled factory; the combination of predicates built a
delegate type at run time, which native AOT cannot.

**Migration.** Set `ExecutedLogLevel = LogLevel.Information` to keep the previous logs. Write predicates over
several joined entities as one lambda (`Where<A, B>`). Override `BuildSelectAndCount` in a builder overriding
`BuildSelect` or `BuildCount`.

### Handlers: authorization, cancellation and behaviors

- A request that names `IAuthorizedRequest.PolicyName` is refused unless an `IPipelinePolicyEvaluator` is
  registered and satisfied. The authorization behaviors take an optional `IPipelinePolicyEvaluator`.
- An authenticated caller who lacks the roles or the policy gets `ForbiddenAccessException` (derives from
  `UnauthorizedAccessException`; 403). Only an unauthenticated caller gets `UnauthorizedAccessException`
  (401).
- The exception behaviors no longer hand the caller's own cancellation to `IRequestHandlerException`.
- `StreamExceptionBehavior` and `PagedExceptionBehavior` without an exception handler return the handler's
  sequence unchanged: a failure while building it surfaces at dispatch, not at enumeration.
- Pre-behaviors run for stream and paged requests — when the sequence or its pagination is first requested.
  A stream or paged policy is also evaluated then.
- `HandlerOptions.Default` orders `StreamExceptionBehavior`/`PagedExceptionBehavior` (0),
  `StreamAuthorizationBehavior`/`PagedAuthorizationBehavior` (1), `ValidationBehavior` (3) and
  `DataUnitOfWorkBehavior` (4).
- `AddXRequestHandlers` registers every handler interface of a class; both scanners register an open generic
  class as an open generic, and throw `NotSupportedException` for a shape the container cannot express.

**Why.** A declared policy was ignored — any authenticated caller passed; a 401 asks the client to
authenticate again when the caller is authenticated but not allowed; a handled cancellation looked like a
normal response; the stream and paged behaviors swallowed the consumer's token and the original stack trace.

**Migration.** Register an evaluator — `AddXAuthorizationPolicyEvaluator()` in ASP.NET Core — or remove
`PolicyName`. Catch `UnauthorizedAccessException` to handle both refusals, `ForbiddenAccessException` for the
403 only. Move work that must precede a stream request out of pre-behaviors if it must run at dispatch.

### Rests: configuration errors, statuses, retries and headers

- `SendAsync` throws `RestConfigurationException` (an `InvalidOperationException`) for configuration errors;
  it no longer returns them as failures (`405`, `500`).
- The caller's cancellation throws `OperationCanceledException` instead of returning `504`; transport
  failures return `503` or `502` instead of `500`.
- Only idempotent methods are retried (`RestRetryOptions.RetryableMethods`).
- `Accept-Language` is no longer sent unless `AddXRestAcceptLanguage()` is registered.
- A request implementing a location interface without the matching `Location` flag, or declaring
  `Path`/`Header`/`Cookie`/`BasicAuth` without the interface, or a body interface that does not serve its
  `BodyFormat`, throws `RestConfigurationException`.
- `ToRestResponse…` moves the result and the owned resources to the converted response; dispose that one.

**Why.** A programming error reported as an HTTP status sent callers looking for a server problem; a cancelled
request looked like a gateway timeout; retrying a POST after a timeout can apply it twice; the forced header
used the formatting culture of the calling thread; a disagreeing `Location` silently dropped values (a path
went out with its `{placeholders}`).

**Migration.** Catch `OperationCanceledException` where cancellation matters; add a method to
`RetryableMethods` for idempotent POST endpoints; call `AddXRestAcceptLanguage()` to keep the header; fix the
`Location`/`BodyFormat` a `RestConfigurationException` names.

### AsyncPaged

- `AsyncPagedEnumerable.WithStrategy` and `AsyncPagedFactoryEnumerable.WithStrategy` return views that share
  the source, the pagination and the lifetime; disposing a view disposes the source.
- Asking the pagination of a paged JSON sequence whose `pagination` follows `items` buffers the items read past.

**Why.** A view re-read its source (or re-ran its factory: a policy or pre-behavior ran twice).

**Migration.** None, unless code relied on a view being independent of the instance it came from.

### AspNetCore.Net

- The endpoint validator returns an `IResult` for a failure (not a `Result`), and throws
  `InvalidOperationException` for an argument that requires validation and has no validator.
- `HttpContextExtensions.GetContentType()` returns the content type declared for the response's status, or
  null; `ResultHeaderWriter` sets a content type only for a success with a body.
- `DataUnitOfWorkBehavior` rolls back a failed `Result` and joins an active transaction.
- `AddXMinimalEndpointRoutes` calls each route's `AddServices` (on an instance built with its parameterless
  constructor); `UseXMinimalEndpointRoutes` calls `UseServices` before `AddRoutes`.
- `AddXResultEndpointValidator()`, `AddXResultHeaderWriter()` keep existing registrations; the generic
  overloads replace them.
- `AddXControllerResultMvcOptions()` no longer sets `EnableEndpointRouting = false`; `ControllerResultFilter`
  writes failures as problem details and bodiless successes as status-only results.

**Why.** Failures passed validation, successes carried the problem content type, failed commands were
committed, route services were never registered, application registrations were overwritten, and MVC routing
was switched to legacy mode for the whole application.

**Migration.** A route whose `AddServices` throws now fails at registration. Set `EnableEndpointRouting = false`
yourself if you use `UseMvc`.

### Validations and results

- `IValidatorProvider.TryGetValidator` and `IValidatorFactory.CreateValidator<T>` return every validator of the
  type (a `CompositeValidator<T>` when there are several), not only the first custom one.
- `CompositeValidator<T>` without any validator throws `InvalidOperationException` instead of reporting
  success.
- `AddXValidatorProvider()` and `AddXValidatorFactory()` register their defaults only when none is registered.
- Validation errors that name no member are kept under `ValidationResultExtensions.ObjectLevelKey` (`$`).
- `Exception.ToResult()` treats a process without an environment variable as Production.

**Why.** DataAnnotations were skipped on the endpoint path as soon as a custom validator existed; a type left
without validators passed unvalidated; member-less errors vanished; exception messages reached clients of
unconfigured containers.

**Migration.** Register a validator for every `IRequiresValidation` type (explicitly under AOT). Read
object-level errors under `$`.

- The `Specification<TSource>` constructors that combine two specifications throw `ArgumentNullException` for a
  null operand instead of `NullReferenceException`.

### Generators

- The types `HandlerSourceGenerator` emits are `internal`, and their names end with the assembly name:
  `ServiceCollectionGeneratedHandlerExtensions_MyApp`, `GeneratedMediator_MyApp`,
  `GeneratedMediatorRegistration_MyApp`. `AddXHandlersGenerated()` and `AddMediator()` keep their names.
- `AddMediator()` replaces a mediator registered before it, and registers what `AddXMediator()` registers.
- The generated mediator no longer throws for a request type it has no case for: it dispatches it through the
  registered handlers.
- Abstract, open generic and private nested handler types are not registered.
- A `[DataQueryArgs]` type implements `IDataQueryArgs<TSelf>` (with a `System.Data` of 10.1 or later); a type
  with more than 64 public properties no longer compiles (XDQ004).

**Why.** Two assemblies running the generator emitted the same public types, and an application referencing
both did not compile. The generated mediator ran pipelines without the request scope. Open generic and abstract
handlers produced code that did not compile.

**Migration.** An assembly that called another assembly's `AddXHandlersGenerated()` exposes its own public
method calling it. Call `AddMediator()` after any other mediator registration you want it to replace.

### AspNetCore.Net: validation problem details

- `ResultExtensions.ToProblemDetails` returns an `HttpValidationProblemDetails` for a 4xx result, not MVC's
  `ValidationProblemDetails`. The JSON is the same.

**Why.** ASP.NET Core serializes problem details with source-generated metadata that covers
`HttpValidationProblemDetails` only: in a trimmed or native AOT application, writing a 4xx failure threw.

**Migration.** Test for `HttpValidationProblemDetails` where code tested for `ValidationProblemDetails`.

## 10.0.15

### `IDataSpecification` and friends renamed to `IDataQuery`

| Before | After |
|---|---|
| `IDataSpecification<TData, TResult>` | `IDataQuery<TData, TResult>` |
| `DataSpecification<TData, TResult>` | `DataQuery<TData, TResult>` |
| `DataSpecification.For<T>()` | `DataQuery.For<T>()` |
| `DataSpecificationBuilder<TData>` | `DataQueryBuilder<TData>` |
| `IJoinSpecification` | `IJoinClause` |
| `OrderSpecification` | `OrderClause` |

Parameters named `specification` on `IDataRepository<TData>` and `IDataSqlBuilder` are now named
`query`; named arguments must follow.

**Why.** The Specification pattern names a composable predicate — `IsSatisfiedBy`, `And`, `Or` —
which is exactly what `ISpecification<T>` in `System.Validations` is. `IDataSpecification` carried a
projection, joins, grouping, ordering and paging: a query object. Two "Specification"s with two
meanings in one solution invited confusion; the query object now says what it is.

**Migration.** A find-and-replace of the identifiers above is sufficient; no behaviour changed.

### `Xpandables.Handlers.Generators` is now `Xpandables.Generators`

The analyzer package was renamed; it now carries every Xpandables source generator (handlers
registration and mediator, `[DataQueryArgs]` argument types).

**Migration.** Replace the package reference:

```xml
<PackageReference Include="Xpandables.Generators" Version="..." PrivateAssets="all" />
```

The generated code, hint names and `AddXHandlersGenerated()` are unchanged.

### `DataQuery.For<T>(string source)` is now `For<T>(DataQuerySource source)`

| Before | After |
|---|---|
| `For<T>("vw_Active")` | `For<T>(DataQuerySource.Table("vw_Active"))` |
| `For<T>("reporting.vw_Active")` (never worked: quoted as one name) | `For<T>(DataQuerySource.Table("vw_Active", schema: "reporting"))` |
| `For<T>("dbo.GetOrders(" + id + ")")` (never worked, and unparameterised) | `For<T>(DataQuerySource.Raw($"dbo.GetOrders({id})"))` |
| `For<T>("SELECT * FROM Products WHERE Region = 'EU'")` | `For<T>(DataQuerySource.Subquery($"SELECT * FROM Products WHERE Region = {region}"))` |
| — | `For<T>(DataQuerySource.Subquery(innerQuery))` |

`IDataQuery.Source` is a `DataQuerySource?` rather than a `string?`, and custom
`DataSqlBuilderBase` subclasses that rendered the FROM clause themselves call `source.Render(this,
parameters)`.

**Why.** A string cannot say whether it is a name, a function call or a query, so the builder
guessed from the text and quoted everything that did not contain `SELECT` — producing invalid SQL
for a function, a schema-qualified name or a table hint, and a false positive for a view named
`SelectedItems`. It also inserted the caller's text unparameterised, which is why the API carried an
SQL-injection warning. Each `DataQuerySource` factory states the intent, and the two that accept
text take a `FormattableString` whose values become parameters.

### `DataSqlBuilderBase.AppendPaging` takes rendered operands

`protected abstract void AppendPaging(StringBuilder sql, int? skip, int? take)` became
`AppendPaging(StringBuilder sql, string? skip, string? take)`. Each operand is either the literal
(`"20"`) or a parameter reference (`"@p2"`) when a compiled query supplies the value at execution
time; `IsZeroPagingValue(operand)` replaces the `skip.Value > 0` test.

**Why.** Paging values of a compiled query are bound per execution, so the SQL has to carry a
placeholder there. Rendering in the base class keeps the placeholder logic in one place; a dialect
only splices the operand into its clause.

**Migration.** Change the override's parameter types, replace `skip.Value` / `take.Value` by the
strings, and `skip.Value > 0` by `!IsZeroPagingValue(skip)`. The five built-in dialects are updated.

## 11.1.0

### Paged LINQ operators dropped the `Paged` suffix

Every operator on `IAsyncPagedEnumerable<T>` in `System.Linq` was renamed to its BCL name:
`SelectPaged` → `Select`, `WherePaged` → `Where`, `OrderByPaged` → `OrderBy`, and so on for the whole
set. The `PagedAsync` suffix is gone too — asynchronous selectors are now overloads of the same name,
exactly as in `System.Linq.AsyncEnumerable`.

**Why.** With a suffix, the natural call — `source.Where(...)` — bound to the BCL operator and returned
`IAsyncEnumerable<T>`, silently dropping the pagination metadata. Nothing warned about it; you had to
remember the suffix at every call. Sharing the BCL names makes the paged overload win on the receiver
conversion, so a chain stays paged by default and the failure mode disappears.

**What to do.** Delete the suffix at every call site:

```csharp
// before
var result = source.WherePaged(x => x.Active).SelectPaged(x => x.Name);

// after — same behaviour, still IAsyncPagedEnumerable<T>
var result = source.Where(x => x.Active).Select(x => x.Name);
```

### `Cast` and `OfType` take one type argument

`CastPaged<TSource, TResult>()` and `OfTypePaged<TSource, TResult>()` became `Cast<TResult>()` and
`OfType<TResult>()`, matching the BCL. The source element type is no longer written out — it binds
through the covariance of `IAsyncPagedEnumerable<T>`.

```csharp
// before
var ints = source.CastPaged<object, int>();

// after
var ints = source.Cast<int>();
```

### Three non-BCL overloads were removed

They collided with the BCL-shaped overloads under lambda type inference, making ordinary calls
ambiguous rather than merely different:

| Removed | Use instead |
| --- | --- |
| `Select(Func<T, ValueTask<TResult>>)` | `Select(Func<T, CancellationToken, ValueTask<TResult>>)` |
| `SelectMany(Func<T, CancellationToken, IAsyncEnumerable<TCollection>>)` | `SelectMany(Func<T, IAsyncEnumerable<TCollection>>)` |
| `SelectMany(Func<T, CancellationToken, IAsyncEnumerable<TCollection>>, Func<T, TCollection, TResult>)` | `SelectMany(Func<T, IAsyncEnumerable<TCollection>>, Func<T, TCollection, TResult>)` |

```csharp
// before
var names = source.SelectPagedAsync(async x => await LoadNameAsync(x));

// after — the token is now an explicit parameter
var names = source.Select(async (Order x, CancellationToken ct) => await LoadNameAsync(x, ct));
```

### `OrderBy` and `OrderByDescending` return `IOrderedAsyncPagedEnumerable<T>`

The return type narrowed from `IAsyncPagedEnumerable<T>` so that `ThenBy`/`ThenByDescending` can
compose. Assignments to `IAsyncPagedEnumerable<T>` keep working; explicit `var` declarations now infer
the ordered interface.

Ordering is also **stable** now. It previously used `List<T>.Sort`, which is unstable, so elements with
equal keys could come back in any order. Equal keys now keep their source order — which is what makes a
subordinate `ThenBy` key refine the ordering rather than replace it.

## 11.0.0

Package validation reports **no public API breaks** between 10.0.10 and 11.0.0: every entry below is a
behavioural change behind an unchanged signature. Source and binary compatibility are preserved.

### A column holding a serialized collection or object no longer maps to a composite property

`DataSqlMapper` used to do two things to make a composite target work:

- split a text column on commas to fill a collection property, and
- deserialize any value that merely *started* with `{` or `[` into the target type, inside a `catch { }`.

Both silently corrupted ordinary text. A `Description` column reading `Red, green` became a two-element
collection; a comment beginning `{` was fed to a deserializer and, when that failed, swallowed.

Such a conversion now throws `InvalidCastException` with a message naming the source and target types and
pointing at the fix.

**What to do.** Map the column to a `string` property and deserialize it yourself:

```csharp
// before — relied on the implicit split/deserialize
public IReadOnlyList<string> Tags { get; set; }

// after — explicit, and it cannot misread a text column
public string TagsJson { get; set; }
public IReadOnlyList<string> Tags => JsonSerializer.Deserialize<List<string>>(TagsJson) ?? [];
```

### Pipeline behaviors of equal order now run in registration order

`RequestPipelineCache`, `StreamPipelineCache` and `StreamPagedPipelineCache` sorted behaviors with
`Array.Sort(T[], Comparison<T>)`, which is an unstable introsort. Behaviors sharing an order — including
every behavior with no configured order at all, which all compared equal at `int.MaxValue` — were left in
an arbitrary sequence that depended on how many were registered.

Ordering is now stable: behaviors sharing an order keep the order they were registered in.

**What to do.** Nothing, unless a pipeline depended on the previous arbitrary sequence. If two behaviors
must run in a particular relative order, give them explicit `Order` values in `HandlerOptions` rather than
relying on either the old behaviour or the new one.

### A null builder throws `ArgumentNullException` instead of `NullReferenceException`

The fluent `RestRequestBuilder` extension methods now validate their `builder` and `parameters` arguments.
Code that passed null and caught `NullReferenceException` must catch `ArgumentNullException` instead.

### `System.AsyncPaged` no longer exposes internals to `Xpandables.Data`

`InternalExtensions` — a 758-line near-copy of `ObjectExtensions` from `System.Net` — was dead inside
`System.AsyncPaged` after the cursor rework, surviving only to serve `System.Data` through
`InternalsVisibleTo("Xpandables.Data")`. Both the file and the `InternalsVisibleTo` are gone;
`Xpandables.AsyncPaged` has no internal consumers and takes no new dependency.

This is only observable to a fork that relied on that back-channel.

### Behavioural notes that are not breaking changes

- `DataSqlMapper` now resolves constructors, ordinals and property setters once per reader instead of once
  per row, and invalidates that plan when the reader's column shape changes (`NextResult`, or a provider
  such as Npgsql reusing one reader object across commands). Results are unchanged.
- The pipeline caches skip building the behavior chain entirely when no behaviors are registered, and skip
  the `HandlerOptions` lookup when nothing can be reordered.
